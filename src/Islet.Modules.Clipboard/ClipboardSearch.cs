// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Security.Cryptography;
using Islet.Core;

namespace Islet.Modules.Clipboard;

/// <summary>
/// Looking through the history from somewhere other than its own window, which today is
/// the command palette.
///
/// It looks through the entries this module holds already and hands over a line about
/// each of the few that are shown, so nothing is decrypted or kept a second time.
/// Whatever the watcher left out was never an entry, and so cannot be found.
/// </summary>
public sealed partial class ClipboardModule : IPrivateHistory
{
    /// <summary>
    /// Off means off. The settings page reads the history to be able to empty it, and
    /// that must not make it findable.
    /// </summary>
    private bool IsSearchable => _watcher is not null && _store is not null;

    public int Kept => IsSearchable ? _store!.Entries.Count : 0;

    public IReadOnlyList<PrivateItem> Find(string typed, int most)
    {
        ArgumentNullException.ThrowIfNull(typed);
        if (!IsSearchable) return [];

        var query = typed.Trim();

        // The order of the history window.
        return _store!.Entries
            .OrderByDescending(entry => entry.IsPinned)
            .ThenByDescending(entry => entry.CapturedUtc)
            .Where(entry => entry.Matches(query))
            .Take(most)
            .Select(Line)
            .ToList();
    }

    private PrivateItem Line(ClipboardEntry entry) => new()
    {
        Key = entry.Id,
        Title = entry.Preview,
        Subtitle = entry.IsPinned ? "Pinned · " + entry.Detail : entry.Detail,
        Glyph = entry.IsPinned ? "\uE718" : entry.IsImage ? "\uE8B9" : "\uE8C8",
        Picture = entry.IsImage ? () => PictureOf(entry) : null,
        Paste = target => PutBack(entry, target),
        Copy = () => PutBack(entry, target: null),
    };

    /// <param name="entry">What to put on the clipboard.</param>
    /// <param name="target">The window to paste it into, or null to leave it at that.</param>
    private string? PutBack(ClipboardEntry entry, IntPtr? target)
    {
        // Switched off, or forgotten, since the list was drawn.
        if (!IsSearchable || !_store!.Entries.Contains(entry)) return "That is not in the history any more.";
        if (!_watcher!.PutBack(entry)) return "It could not be put on the clipboard. Another program may be using it.";

        if (target is not { } window) return "Copied.";
        if (window == IntPtr.Zero) return "Copied. There was no window to paste it into.";

        return Paster.Into(window) ? null : "Copied. Windows would not go back to that window, so press Ctrl+V there.";
    }

    private static byte[]? PictureOf(ClipboardEntry entry)
    {
        try
        {
            return entry.FullImagePath is { } path && File.Exists(path) ? AtRest.Open(File.ReadAllBytes(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            Log.Write($"clipboard: a stored picture could not be read ({ex.GetType().Name})");
            return null;
        }
    }
}
