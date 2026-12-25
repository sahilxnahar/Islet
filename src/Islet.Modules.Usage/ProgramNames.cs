// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using Islet.Core;

namespace Islet.Modules.Usage;

/// <summary>From the path of a program to the little that is written down about it.</summary>
internal sealed class ProgramNames
{
    internal const int LongestName = 60;

    /// <summary>Parts of Windows that come to the front without being something anybody uses.</summary>
    private static readonly HashSet<string> Never = new(StringComparer.OrdinalIgnoreCase)
    {
        "applicationframehost.exe", "lockapp.exe", "logonui.exe", "searchapp.exe", "searchhost.exe",
        "shellexperiencehost.exe", "shellhost.exe", "startmenuexperiencehost.exe", "textinputhost.exe",
    };

    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);

    internal static bool IsFrameHost(string path) =>
        Path.GetFileName(path).Equals("applicationframehost.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>Null for no path, which is a program Windows says nothing about, and for parts of Windows itself.</summary>
    internal ProgramId? Of(string path)
    {
        if (KeyOf(path) is not { } key || Never.Contains(key)) return null;

        // Read once from each program's file, the first time it is seen.
        if (!_names.TryGetValue(key, out var name)) _names[key] = name = Tidy(Description(path), key);
        return new ProgramId(key, name);
    }

    /// <summary>The file name alone, from a path or from what somebody typed.</summary>
    internal static string? KeyOf(string? text)
    {
        var name = (text ?? "").Trim().Trim('"').TrimEnd('\\', '/');
        name = name[(name.LastIndexOfAny(['\\', '/']) + 1)..].Trim();
        if (name.Length is 0 or > 200 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        return name.ToLowerInvariant();
    }

    internal static string Tidy(string? description, string key)
    {
        var name = new string([.. (description ?? "").Where(c => !char.IsControl(c))]).Trim();
        if (name.Length == 0)
        {
            name = Path.GetFileNameWithoutExtension(key);
            if (name.Length > 0) name = char.ToUpperInvariant(name[0]) + name[1..];
        }

        return name.Length <= LongestName ? name : name[..LongestName].TrimEnd() + "…";
    }

    private static string? Description(string path)
    {
        // Another computer may take seconds to answer, and everything waits for this.
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return null;

        try
        {
            return DescribedName.FromDescription(FileVersionInfo.GetVersionInfo(path).FileDescription);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
