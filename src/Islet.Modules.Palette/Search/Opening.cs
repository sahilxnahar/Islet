// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Palette.Search;

/// <summary>
/// Starting what was found. All of it runs on a thread of its own, because a file on a
/// drive that has gone to sleep, or Windows' question about an administrator, can take
/// as long as it likes.
///
/// Nothing here says a name in the log or lets an exception out, since the one Windows
/// gives has the whole path in it.
/// </summary>
internal static class Opening
{
    private const int NotFound = 2, NoPath = 3, Denied = 5, Cancelled = 1223, NoProgram = 1155;

    /// <summary>What does the starting. Replaced by the checks, which must not start anything.</summary>
    internal static Action<ProcessStartInfo> Start { get; set; } = info => Process.Start(info)?.Dispose();

    /// <summary>What shows a file in its folder. Also replaced by the checks.</summary>
    internal static Func<string, bool> Reveal { get; set; } = Selected;

    public static CommandOutcome App(string id, bool asAdministrator) => Go(new ProcessStartInfo("shell:AppsFolder\\" + id)
    {
        UseShellExecute = true,

        // Windows puts its own question to the person, and starts it or does not.
        Verb = asAdministrator ? "runas" : string.Empty,
    });

    public static CommandOutcome File(FoundFile file)
    {
        if (!StillThere(file)) return CommandOutcome.Say(Gone);

        return Go(new ProcessStartInfo(file.Path)
        {
            UseShellExecute = true,
            WorkingDirectory = file.IsFolder ? string.Empty : Path.GetDirectoryName(file.Path) ?? string.Empty,
        });
    }

    public static CommandOutcome Folder(FoundFile file)
    {
        if (!StillThere(file)) return CommandOutcome.Say(Gone);
        return Reveal(file.Path) ? CommandOutcome.Done : CommandOutcome.Say("Windows could not show its folder.");
    }

    /// <summary>In the browser. Only ever given one that has been found to be a web address.</summary>
    public static CommandOutcome Address(Uri address) => Go(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true });

    /// <summary>The index can be a little behind the disk.</summary>
    private const string Gone = "That is no longer there.";

    private static bool StillThere(FoundFile file) =>
        file.IsFolder ? Directory.Exists(file.Path) : System.IO.File.Exists(file.Path);

    private static CommandOutcome Go(ProcessStartInfo info)
    {
        try
        {
            Start(info);
            return CommandOutcome.Done;
        }
        catch (Win32Exception ex)
        {
            if (ex.NativeErrorCode == Cancelled) return CommandOutcome.Done;

            Log.Write($"Palette: Windows would not open something that was found (error {ex.NativeErrorCode})");
            return CommandOutcome.Say(ex.NativeErrorCode switch
            {
                NotFound or NoPath => Gone,
                Denied => "Windows would not allow that.",
                NoProgram => "No program is set to open that kind of file.",
                _ => $"Windows could not open it (error {ex.NativeErrorCode}).",
            });
        }
        catch (Exception ex)
        {
            Log.Write($"Palette: could not open something that was found ({ex.GetType().Name})");
            return CommandOutcome.Say("Windows could not open it.");
        }
    }

    private static bool Selected(string path)
    {
        if (Native.SHParseDisplayName(path, IntPtr.Zero, out var list, 0, out _) != 0) return false;

        try
        {
            return Native.SHOpenFolderAndSelectItems(list, 0, IntPtr.Zero, 0) == 0;
        }
        finally
        {
            Native.CoTaskMemFree(list);
        }
    }

    // ---- what runs ----

    /// <summary>
    /// Besides the ones Windows calls dangerous, whose list leaves out some that run on
    /// any computer with the right thing installed.
    /// </summary>
    private static readonly HashSet<string> Runs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".com", ".scr", ".pif", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta",
        ".msi", ".msp", ".msix", ".msixbundle", ".appx", ".appxbundle", ".appinstaller", ".application", ".appref-ms", ".msc", ".cpl",
        ".reg", ".inf", ".jar", ".py", ".pyw", ".rb", ".pl", ".sh", ".ahk", ".chm", ".url", ".settingcontent-ms", ".diagcab", ".gadget",
    };

    public static bool IsProgram(string path)
    {
        // Windows drops these from the end of a name, so they cannot be used to hide one.
        var extension = Path.GetExtension(path.TrimEnd(' ', '.'));
        return extension.Length > 0 && (Runs.Contains(extension) || Native.AssocIsDangerous(extension));
    }

    /// <summary>
    /// What to ask before opening a file, or null when it only gets shown. On a worker
    /// thread: a shortcut has to be opened to see where it goes.
    /// </summary>
    /// <param name="targetOf">Where a shortcut goes, or null when that cannot be told.</param>
    public static string? Question(FoundFile file, Func<string, string?>? targetOf = null)
    {
        if (file.IsFolder) return null;

        if (file.Name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            var target = (targetOf ?? TargetOf)(file.Path);
            if (target is null) return $"Open {Short(file.Shown)}? It is a shortcut, and where it goes cannot be seen.";

            // A shortcut to a shortcut is not followed any further than this.
            return IsProgram(target) || target.TrimEnd(' ', '.').EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
                ? $"Run {Short(file.Shown)}? It is a shortcut to a program, found among your files."
                : null;
        }

        return IsProgram(file.Name) ? $"Run {Short(file.Shown)}? It can run code, and was found among your files." : null;
    }

    /// <summary>There is one line for the question, and the ending of the name is what matters in it.</summary>
    private static string Short(string name) => name.Length <= 40 ? name : $"{name[..26]}…{name[^12..]}";

    private static string? TargetOf(string path)
    {
        try
        {
            if (Native.SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(Native.IShellItem2).GUID, out var item) != 0 || item is null)
                return null;

            var found = item.GetString(Native.LinkTarget, out var target) == 0 && !string.IsNullOrEmpty(target) ? target : null;
            Marshal.ReleaseComObject(item);
            return found;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }
}
