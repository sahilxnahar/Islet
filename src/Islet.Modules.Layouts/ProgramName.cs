// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.RegularExpressions;

namespace Islet.Modules.Layouts;

/// <summary>
/// Whether two windows belong to the same program and are the same sort of window, in
/// spite of the parts of both names that change by themselves.
/// </summary>
internal static partial class ProgramName
{
    /// <summary>The program every older Store app's window belongs to, whichever app it is.</summary>
    private const string FrameHost = "ApplicationFrameHost.exe";

    /// <summary>
    /// A path with its version numbers taken out. A Store app lives in a folder named
    /// after its version and so do most programs that update themselves, so comparing
    /// paths as they stand loses the window at the next update.
    /// </summary>
    internal static string Stable(string path)
    {
        if (string.IsNullOrEmpty(path)) return string.Empty;

        var parts = path.Split('\\');
        for (var i = 0; i < parts.Length - 1; i++)
        {
            var package = PackageFolder().Match(parts[i]);
            if (package.Success) parts[i] = package.Groups[1].Value + "_" + package.Groups[2].Value;
            else if (VersionFolder().IsMatch(parts[i])) parts[i] = "*";
        }

        return string.Join('\\', parts).ToUpperInvariant();
    }

    internal static bool IsSame(SavedWindow a, SavedWindow b)
    {
        if (a.Program.Length == 0 || b.Program.Length == 0) return false;
        if (!string.Equals(Stable(a.Program), Stable(b.Program), StringComparison.Ordinal)) return false;

        // Where both windows have an application id it has to agree: a web app
        // installed from a browser is the browser's own program with an id of its own.
        if (a.AppId.Length > 0 && b.AppId.Length > 0)
            return string.Equals(a.AppId, b.AppId, StringComparison.OrdinalIgnoreCase);

        // Without one, two windows of the frame host may be any two apps at all.
        return !string.Equals(Path.GetFileName(a.Program), FrameHost, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A window class with the generated parts removed. WPF puts a new GUID in the name
    /// for every window, and Windows Forms and MFC put in values that differ per run.
    /// </summary>
    internal static string Kind(string windowClass)
    {
        if (windowClass.StartsWith("HwndWrapper[", StringComparison.Ordinal)) return "HwndWrapper";
        if (windowClass.StartsWith("Afx:", StringComparison.Ordinal)) return "Afx";

        var app = windowClass.IndexOf(".app.", StringComparison.Ordinal);
        return app > 0 && windowClass.StartsWith("WindowsForms", StringComparison.Ordinal)
            ? windowClass[..app]
            : windowClass;
    }

    /// <summary>Name_1.2.3.4_x64__publisher.</summary>
    [GeneratedRegex(@"^(.+)_\d+(?:\.\d+){1,3}_[^_]*_[^_]*_([a-z0-9]{13})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PackageFolder();

    /// <summary>1.2.3 or app-1.2.3. At least two numbers, so that "7" stays a name.</summary>
    [GeneratedRegex(@"^(?:app-|v)?\d+(?:\.\d+)+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VersionFolder();
}
