// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Buffers;
using System.IO;
using System.Runtime.InteropServices;

namespace Islet.Modules.Layouts;

internal enum SetItemKind
{
    App = 0,
    File = 1,
    Folder = 2,
    Address = 3,
}

/// <summary>
/// One thing a set opens. There is nowhere to put command-line arguments, on purpose:
/// the list can come from a backup or another person, and an argument is where an
/// ordinary program is told to do something else.
/// </summary>
internal sealed record SetItem
{
    public SetItemKind Kind { get; init; }

    /// <summary>
    /// For an app, its name in the Start menu's own list. Otherwise a path or an address.
    /// A path inside the user's own folder begins with <see cref="SetItems.Profile"/>.
    /// </summary>
    public string Target { get; init; } = "";

    /// <summary>
    /// What the Start menu called an app when it was added. Empty for the rest, which are
    /// named after what they really open, so that a file cannot call one thing another.
    /// </summary>
    public string AppName { get; init; } = "";
}

/// <summary>Things to open together, in order.</summary>
internal sealed record AppSet
{
    /// <summary>Goes into a shortcut's id, so it never changes, whatever the name does.</summary>
    public string Id { get; init; } = "";

    public string Name { get; init; } = "";

    public IReadOnlyList<SetItem> Items { get; init; } = [];

    /// <summary>The layout to restore once everything is open, or empty.</summary>
    public string LayoutId { get; init; } = "";
}

/// <summary>
/// What may be in a set, and what to call it. Asks no disk and no network, so it is safe
/// on a list that nobody has looked at yet: only naming a share is enough to make Windows
/// introduce itself to whoever runs it.
/// </summary>
internal static partial class SetItems
{
    /// <summary>Stands for the user's own folder, which has another name on another computer.</summary>
    internal const string Profile = "%USERPROFILE%";

    internal const int LongestTarget = 2000;

    private static readonly SearchValues<char> NotInAPath = SearchValues.Create("/:*?\"<>|");

    private static string ProfileFolder => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    internal static SetItem File(string path) => new() { Kind = SetItemKind.File, Target = Shorten(path) };

    internal static SetItem Folder(string path) => new() { Kind = SetItemKind.Folder, Target = Shorten(path) };

    internal static SetItem App(InstalledApp app) => new() { Kind = SetItemKind.App, Target = app.Id, AppName = app.Name };

    /// <summary>An address as somebody types it: "example.com" means https. Null when it is not one.</summary>
    internal static SetItem? Address(string typed)
    {
        var text = typed.Trim();
        if (text.Length == 0 || text.Any(char.IsWhiteSpace)) return null;
        if (!text.Contains("://", StringComparison.Ordinal)) text = "https://" + text;

        var item = new SetItem { Kind = SetItemKind.Address, Target = text };
        return Problem(item) is null ? item with { Target = new Uri(text).AbsoluteUri } : null;
    }

    /// <summary>What to call it, from what it is and not from anything the file says it is.</summary>
    internal static string NameOf(SetItem item)
    {
        switch (item.Kind)
        {
            case SetItemKind.App:
                return item.AppName.Length > 0 ? item.AppName : item.Target;

            case SetItemKind.Address:
                return Uri.TryCreate(item.Target, UriKind.Absolute, out var uri) && uri.Host.Length > 0
                    ? uri.IdnHost + (uri.AbsolutePath.Length > 1 ? uri.AbsolutePath : "")
                    : item.Target;

            default:
                var name = item.Target.TrimEnd('\\');
                name = name[(name.LastIndexOf('\\') + 1)..];
                return name.Length > 0 && name != Profile && name[^1] != ':' ? name : PathOf(item);
        }
    }

    internal static string PathOf(SetItem item) =>
        item.Target.Equals(Profile, StringComparison.OrdinalIgnoreCase) ||
        item.Target.StartsWith(Profile + @"\", StringComparison.OrdinalIgnoreCase)
            ? ProfileFolder + item.Target[Profile.Length..]
            : item.Target;

    /// <summary>
    /// Why this may not be opened, to follow "because", or null when it may be tried.
    /// Asked when an item is added and again each time a set is opened, because the file
    /// can have changed in between.
    /// </summary>
    internal static string? Problem(SetItem item)
    {
        if (item.Target.Length is 0 or > LongestTarget || item.Target.Any(char.IsControl))
            return "it does not say what to open";

        return item.Kind switch
        {
            // Whether the Start menu has it is asked when it is opened.
            SetItemKind.App => null,
            SetItemKind.Address => AddressProblem(item.Target),
            SetItemKind.File => PathProblem(PathOf(item)) ?? FileProblem(PathOf(item)),
            SetItemKind.Folder => PathProblem(PathOf(item)),
            _ => "this version of Islet does not know what it is",
        };
    }

    private static string? AddressProblem(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Host.Length == 0 ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return "only http and https addresses can be opened";
        }

        // Before an @ goes a password, or a name made to look like the site it is not.
        return uri.UserInfo.Length > 0 ? "an address with a user name in it is not opened" : null;
    }

    /// <summary>A whole path on a drive or a share, spelled the plain way.</summary>
    private static string? PathProblem(string path)
    {
        const string Not = "it is not the full path of a file or folder";

        var onDrive = path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\';
        var onShare = path.StartsWith(@"\\", StringComparison.Ordinal) && path.Length > 4 && path[2] is not ('?' or '.' or '\\');
        if (!onDrive && !onShare) return Not;

        // A second colon names a hidden stream inside a file.
        if (path.AsSpan(2).ContainsAny(NotInAPath)) return Not;

        // "..", and dots and spaces that Windows drops from the end of a name, all make a
        // path that reads as one thing and opens another.
        var parts = path.TrimEnd('\\').Split('\\').Skip(onShare ? 2 : 1);
        return parts.Any(p => p.Length == 0 || p[^1] is '.' or ' ') ? Not : null;
    }

    private static string? FileProblem(string path)
    {
        var extension = Path.GetExtension(path);

        if (extension.Length == 0) return "Windows opens files by the ending of the name, and this has none";
        if (extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
            return path[0] == '\\' ? "programs are only started from this computer's own drives" : null;

        if (Shortcuts.Contains(extension)) return "it is a shortcut, which can hide what it opens. Add what it points to instead";
        return Runs.Contains(extension) || AssocIsDangerous(extension)
            ? "it is a script or an installer, and a set only opens apps and documents"
            : null;
    }

    private static readonly HashSet<string> Shortcuts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".lnk", ".url", ".website", ".pif", ".appref-ms", ".library-ms", ".search-ms", ".searchconnector-ms", ".settingcontent-ms",
    };

    /// <summary>
    /// Besides the ones Windows calls dangerous, whose list leaves out some that run on
    /// any computer with the right thing installed.
    /// </summary>
    private static readonly HashSet<string> Runs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".com", ".scr", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta",
        ".msi", ".msp", ".msix", ".msixbundle", ".appx", ".appxbundle", ".appinstaller", ".application", ".msc", ".cpl",
        ".reg", ".inf", ".jar", ".py", ".pyw", ".rb", ".pl", ".sh", ".ahk", ".chm", ".diagcab", ".gadget",
    };

    private static string Shorten(string path)
    {
        var home = ProfileFolder;
        return home.Length > 3 && path.StartsWith(home, StringComparison.OrdinalIgnoreCase) &&
               (path.Length == home.Length || path[home.Length] == '\\')
            ? Profile + path[home.Length..]
            : path;
    }

    /// <summary>Windows' own list of the kinds of file that can do harm by being opened.</summary>
    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssocIsDangerous(string extension);
}
