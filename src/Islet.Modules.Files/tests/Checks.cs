// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Islet.Modules.Files.Tests;

/// <summary>
/// Checks against real files, in a folder made for the run and removed after it.
///
/// Every path a check renames or removes comes from <see cref="Sandbox"/>. Nothing here
/// looks at, or could reach, a file it did not make. The Recycle Bin and the cloud files
/// need <c>--live</c>, because they leave the folder: see <see cref="LiveChecks"/>.
/// </summary>
internal static partial class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        // The parts share nothing, so run-checks.ps1 runs them side by side.
        switch (args.FirstOrDefault())
        {
            case "rename": RenameChecks.Run(); break;
            case "photo": PhotoChecks.Run(); break;
            case "duplicates": DuplicateChecks.Run(); break;
            case "in-use": InUseChecks.Run(); break;
            case "live": LiveChecks.Run(); break;
            case { } other when other.StartsWith("--", StringComparison.Ordinal): return Helpers.Run(args);
            default:
                Console.Error.WriteLine("one of: rename, photo, duplicates, in-use, live");
                return 2;
        }

        Console.WriteLine();
        Console.WriteLine($"{args[0]}: {(_failed == 0 ? $"all {_passed} checks passed." : $"{_passed} passed, {_failed} FAILED.")}");
        return _failed == 0 && _passed > 0 ? 0 : 1;
    }

    internal static void Section(string name) => Console.WriteLine($"\n{name}");

    internal static void Ok(string what, bool good, string? detail = null)
    {
        if (good) _passed++;
        else _failed++;
        Console.WriteLine(good ? $"  ok    {what}" : $"  FAIL  {what}{(detail is null ? "" : $"\n        {detail}")}");
    }

    internal static void Eq<T>(string what, T wanted, T got) =>
        Ok(what, EqualityComparer<T>.Default.Equals(wanted, got), $"wanted [{wanted}] got [{got}]");

    internal static void Skip(string what) => Console.WriteLine($"  skip  {what}");
}

/// <summary>A folder of this check's own, under TEMP, gone afterwards.</summary>
internal sealed partial class Sandbox : IDisposable
{
    internal Sandbox()
    {
        var made = Path.Combine(Path.GetTempPath(), "islet-files-checks-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(made);
        // TEMP can be a short name or a link; the module works with real paths.
        Root = Disk.RealFolder(made)!;
    }

    internal string Root { get; }

    internal string At(string name) => Path.Combine(Root, name);

    internal string File(string name, string? contents = null)
    {
        var path = At(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, contents ?? "contents of " + name);
        return path;
    }

    internal string Bytes(string name, byte[] contents)
    {
        var path = At(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllBytes(path, contents);
        return path;
    }

    /// <summary>Every file by its exact name, with what is in it, so that one line says who is who.</summary>
    internal string Picture(string folder = "") => string.Join(" | ",
        new DirectoryInfo(At(folder)).EnumerateFiles().OrderBy(f => f.Name, StringComparer.Ordinal)
            .Select(f => $"{f.Name}={System.IO.File.ReadAllText(f.FullName)}"));

    internal static bool HardLink(string link, string file) => CreateHardLink(link, file, IntPtr.Zero);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLink(string link, string file, IntPtr security);

    /// <summary>A junction, which unlike a symbolic link anybody may make.</summary>
    internal static void Junction(string link, string folder)
    {
        using var made = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{folder}\"")
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true,
        })!;
        made.WaitForExit();
    }

    public void Dispose()
    {
        Unlink(new DirectoryInfo(Root));
        Directory.Delete(Root, recursive: true);
    }

    /// <summary>Removes links as links, before the recursive delete gets the chance to go through one.</summary>
    private static void Unlink(DirectoryInfo folder)
    {
        foreach (var file in folder.EnumerateFiles().ToList()) file.Attributes = FileAttributes.Normal;
        foreach (var below in folder.EnumerateDirectories().ToList())
        {
            if ((below.Attributes & FileAttributes.ReparsePoint) != 0) below.Delete();
            else Unlink(below);
        }
    }
}
