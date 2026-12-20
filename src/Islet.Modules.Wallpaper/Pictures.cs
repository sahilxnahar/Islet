// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Islet.Core;

namespace Islet.Modules.Wallpaper;

/// <summary>Finding pictures in a folder, and choosing which comes next.</summary>
public static class Pictures
{
    /// <summary>
    /// What the desktop will actually display. Deliberately short: .webp and
    /// .heic are readable by modern Windows in Explorer and NOT by the desktop
    /// wallpaper, so offering them would mean a rotation that silently skips
    /// half its pictures and looks broken.
    /// </summary>
    private static readonly string[] Usable = [".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".dib"];

    public static bool LooksUsable(string path) =>
        Usable.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Every usable picture directly in a folder, in a stable order, or an empty
    /// list when the folder is missing, unreadable or holds none. Not recursive:
    /// a Pictures folder with a hundred subfolders should not become a surprise
    /// slideshow of someone's scanned receipts.
    /// </summary>
    public static IReadOnlyList<string> In(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return [];

        try
        {
            if (!Directory.Exists(folder)) return [];

            return [.. Directory.EnumerateFiles(folder)
                .Where(LooksUsable)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"wallpaper: cannot read '{folder}' ({ex.GetType().Name})");
            return [];
        }
    }

    /// <summary>
    /// The picture after <paramref name="current"/>, wrapping at the end. A
    /// current picture that is not in the list — renamed, deleted, or never from
    /// here — starts again at the beginning rather than returning nothing.
    /// </summary>
    public static string? Next(IReadOnlyList<string> pictures, string? current)
    {
        if (pictures.Count == 0) return null;

        var at = current is null
            ? -1
            : IndexOf(pictures, current);

        return pictures[(at + 1) % pictures.Count];
    }

    private static int IndexOf(IReadOnlyList<string> pictures, string path)
    {
        for (var i = 0; i < pictures.Count; i++)
        {
            if (string.Equals(pictures[i], path, StringComparison.OrdinalIgnoreCase)) return i;
        }

        return -1;
    }
}
