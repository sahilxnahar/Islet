// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.Automations;

/// <summary>Opens a program, a file or a folder. A seam: the checks open nothing.</summary>
internal interface IOpener
{
    /// <param name="done">Null when Windows took it, otherwise why not, as a sentence. On the thread that called.</param>
    void Open(string path, Action<string?> done);

    /// <summary>The same looking, without opening it.</summary>
    void Look(string path, Action<string?> done);
}

/// <summary>
/// The real one.
///
/// It is given a path and nothing else, so there is nothing for anything to be added to: no
/// arguments and no verb. It never starts anything as administrator. When Islet itself runs as
/// administrator, whatever it started would too, so then it starts nothing.
/// </summary>
/// <param name="start">What does the starting. The checks pass one that only listens.</param>
/// <param name="isElevated">Whether Islet is running as administrator.</param>
internal sealed partial class Opener(Action<ProcessStartInfo>? start = null, bool? isElevated = null) : IOpener
{
    private const int NotFound = 2, NoPath = 3, Denied = 5, NeedsElevation = 740, NoProgram = 1155, Cancelled = 1223;

    private const string Gone = "It is no longer there.";
    internal const string AsAdministrator = "It asks to run as administrator, and a rule never starts anything that way.";
    internal const string IsletIsElevated = "Islet is running as administrator, and so would whatever it opened. A rule never starts anything that way.";
    internal const string Installs = "It installs something or changes how Windows is set up, and a rule never does that.";

    /// <summary>Opening one of these ends in a question about administrator, or in a change to Windows.</summary>
    private static readonly HashSet<string> Installers = new(StringComparer.OrdinalIgnoreCase)
    {
        ".msi", ".msp", ".msu", ".msix", ".msixbundle", ".appx", ".appxbundle", ".appinstaller", ".reg", ".inf", ".cpl", ".application",
    };

    private readonly Action<ProcessStartInfo> _start = start ?? (info => Process.Start(info)?.Dispose());
    private readonly bool _isElevated = isElevated ?? Environment.IsPrivilegedProcess;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;

    /// <summary>A drive or a share and all that follows. Not an address, and not one of Windows' names for a device.</summary>
    internal static bool IsWholePath(string path) =>
        Path.IsPathFullyQualified(path) &&
        !path.StartsWith(@"\\?\", StringComparison.Ordinal) &&
        !path.StartsWith(@"\\.\", StringComparison.Ordinal) &&
        path.IndexOfAny(['"', '<', '>', '|']) < 0 &&
        !path.Any(char.IsControl);

    public void Open(string path, Action<string?> done) => OnItsOwnThread(() => OpenNow(path), done);

    public void Look(string path, Action<string?> done) => OnItsOwnThread(() => Problem(path), done);

    /// <summary>
    /// A drive that has gone to sleep or a share that is away can take half a minute, and the
    /// shell wants a thread of a kind the thread pool does not have.
    /// </summary>
    private void OnItsOwnThread(Func<string?> what, Action<string?> done)
    {
        var thread = new Thread(() =>
        {
            string? answer;
            try
            {
                answer = what();
            }
            catch (Exception ex)
            {
                // Out of a thread of its own it would end the whole app. The message has the path in it.
                Log.Write($"automations: something could not be opened ({ex.GetType().Name})");
                answer = "Windows could not open it.";
            }

            _dispatcher.BeginInvoke(() => done(answer));
        }) { IsBackground = true, Name = "Automations: open" };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>Why this will not be opened, or null.</summary>
    internal string? Problem(string path)
    {
        if (!IsWholePath(path)) return "That is not a whole path.";
        if (_isElevated) return IsletIsElevated;
        if (Directory.Exists(path)) return null;
        if (!File.Exists(path)) return Gone;

        // Windows drops these from the end of a name, so they cannot be used to hide one.
        var ending = Path.GetExtension(path.TrimEnd(' ', '.'));
        if (Installers.Contains(ending)) return Installs;

        var program = path;
        if (ending.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            if (Administrator.IsTickedIn(path)) return AsAdministrator;
            program = TargetOf(path);
            if (Installers.Contains(Path.GetExtension(program))) return Installs;
        }
        else if (!ending.Equals(".exe", StringComparison.OrdinalIgnoreCase))
        {
            program = OpensWith(ending);
        }

        return Administrator.IsAskedFor(program) ? AsAdministrator : null;
    }

    internal string? OpenNow(string path)
    {
        if (Problem(path) is { } problem) return problem;

        // The backslash matters. Without it Windows takes "Reports" for "Reports.exe" when
        // both are there.
        var isFolder = Directory.Exists(path);
        var what = isFolder ? path.TrimEnd('\\') + '\\' : path;

        try
        {
            // By the shell, so that Windows still warns about a program that was downloaded.
            _start(new ProcessStartInfo(what)
            {
                UseShellExecute = true,
                WorkingDirectory = isFolder ? "" : Path.GetDirectoryName(path) ?? "",
            });
            return null;
        }
        catch (Win32Exception ex)
        {
            Log.Write($"automations: Windows would not open something (error {ex.NativeErrorCode})");
            return ex.NativeErrorCode switch
            {
                NotFound or NoPath => Gone,
                Denied => "Windows would not allow it.",
                NeedsElevation => AsAdministrator,
                NoProgram => "No program is set to open that kind of file.",
                Cancelled => "It was cancelled.",
                _ => $"Windows could not open it (error {ex.NativeErrorCode}).",
            };
        }
    }

    private static string OpensWith(string ending)
    {
        const uint Executable = 2;
        var buffer = new char[1024];
        var length = (uint)buffer.Length;

        return ending.Length > 0 && AssocQueryString(0, Executable, ending, null, buffer, ref length) == 0 && length > 1
            ? new string(buffer, 0, (int)length - 1)
            : "";
    }

    /// <summary>The program a shortcut starts, or nothing for a shortcut to something else.</summary>
    private static string TargetOf(string shortcut)
    {
        object? link = null;
        try
        {
            link = new ShellLink();
            ((IPersistFile)link).Load(shortcut, 0);
            var target = new char[1024];
            ((IShellLink)link).GetPath(target, target.Length, IntPtr.Zero, 0);
            return new string(target, 0, Math.Max(0, Array.IndexOf(target, '\0')));
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or IOException or UnauthorizedAccessException)
        {
            return "";
        }
        finally
        {
            if (link is not null) Marshal.ReleaseComObject(link);
        }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    /// <summary>Only the first of its methods is ever called, so only the first is here.</summary>
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLink
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] char[] path, int length, IntPtr details, uint flags);
    }

    [LibraryImport("shlwapi.dll", EntryPoint = "AssocQueryStringW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int AssocQueryString(
        uint flags, uint what, string association, string? extra, [Out] char[] found, ref uint length);
}

/// <summary>
/// Whether starting a program would ask for administrator. Found out first, because by the
/// time Windows asks, its question is on the screen of somebody who did nothing.
///
/// The same questions as <c>Elevation</c> in the Layouts module, which is internal there.
/// </summary>
internal static partial class Administrator
{
    private const string Layers = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";

    internal static bool IsAskedFor(string program)
    {
        if (!File.Exists(program)) return false;
        if (IsSetIn(Registry.CurrentUser, program) || IsSetIn(Registry.LocalMachine, program)) return true;

        // With no manifest Windows goes by the name, and takes these for installers.
        return ManifestOf(program) is { } manifest
            ? Level().IsMatch(manifest)
            : InstallerName().IsMatch(Path.GetFileNameWithoutExtension(program));
    }

    /// <summary>"Run this program as an administrator", ticked in the program's properties.</summary>
    private static bool IsSetIn(RegistryKey root, string program)
    {
        try
        {
            using var key = root.OpenSubKey(Layers);
            return key?.GetValue(program) is string how && how.Contains("RUNASADMIN", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    /// <summary>The same, ticked in the properties of a shortcut. One bit near the start of the file.</summary>
    internal static bool IsTickedIn(string shortcut)
    {
        const int Flags = 20, RunAsUser = 0x2000;
        Span<byte> header = stackalloc byte[24];
        using var file = new FileStream(shortcut, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length &&
               (BitConverter.ToInt32(header[Flags..]) & RunAsUser) != 0;
    }

    /// <summary>The manifest inside a program. Its code is not loaded.</summary>
    private static string? ManifestOf(string program)
    {
        const uint AsDataFile = 0x02, AsImageResource = 0x20;
        const int First = 1, Manifest = 24;

        var module = LoadLibraryEx(program, IntPtr.Zero, AsDataFile | AsImageResource);
        if (module == IntPtr.Zero) return null;

        try
        {
            var found = FindResource(module, First, Manifest);
            if (found == IntPtr.Zero) return null;

            var size = SizeofResource(module, found);
            var data = LockResource(LoadResource(module, found));
            if (data == IntPtr.Zero || size == 0) return null;

            var bytes = new byte[size];
            Marshal.Copy(data, bytes, 0, bytes.Length);
            return (bytes.Length > 1 && (bytes[1] == 0 || bytes[0] == 0xFF) ? Encoding.Unicode : Encoding.UTF8).GetString(bytes);
        }
        finally
        {
            FreeLibrary(module);
        }
    }

    /// <summary>"highestAvailable" too: for anyone who is an administrator it is the same question.</summary>
    [GeneratedRegex(@"level\s*=\s*[""'](requireAdministrator|highestAvailable)[""']", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Level();

    [GeneratedRegex("install|setup|update|patch", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InstallerName();

    [LibraryImport("kernel32.dll", EntryPoint = "LoadLibraryExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FreeLibrary(IntPtr module);

    [LibraryImport("kernel32.dll", EntryPoint = "FindResourceW")]
    private static partial IntPtr FindResource(IntPtr module, IntPtr name, IntPtr type);

    [LibraryImport("kernel32.dll")]
    private static partial uint SizeofResource(IntPtr module, IntPtr resource);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr LoadResource(IntPtr module, IntPtr resource);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr LockResource(IntPtr resource);
}
