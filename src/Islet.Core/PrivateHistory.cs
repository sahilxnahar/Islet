// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Core;

/// <summary>
/// A module that keeps things somebody would not want on a screen unasked, and can look
/// through them: what they copied.
///
/// Apart from <see cref="IOffersCommands"/> because the rule is the other way round. A
/// command may be shown to anybody at any moment, so it never has private text in it.
/// These have, so whoever asks for them shows them only when the person has said, just
/// then, that this is what they are looking for. They are not written down, not
/// remembered as used, and let go of as soon as they are off the screen.
/// </summary>
public interface IPrivateHistory : IModule
{
    /// <summary>How many things are kept. None while the module is off.</summary>
    int Kept { get; }

    /// <summary>
    /// The first ones that match, in the order to show them. When nothing is typed they
    /// all match. Called on the UI thread at every key, so it must be quick.
    /// </summary>
    IReadOnlyList<PrivateItem> Find(string typed, int most);
}

/// <summary>
/// One of the things kept, as much of it as a line on the screen needs.
///
/// A class and not a record, because a record's ToString is everything in it, and that is
/// what ends up in a log by accident.
/// </summary>
public sealed class PrivateItem
{
    /// <summary>Tells it from the others, and says nothing about it.</summary>
    public required string Key { get; init; }

    /// <summary>The beginning of it, on one line.</summary>
    public required string Title { get; init; }

    public string Subtitle { get; init; } = string.Empty;

    /// <summary>A Segoe Fluent Icons glyph.</summary>
    public string Glyph { get; init; } = "\uE8C8";

    /// <summary>
    /// For a picture, reads it as a PNG. Slow, so not for the UI thread, and null when it
    /// is not there any more.
    /// </summary>
    public Func<byte[]?>? Picture { get; init; }

    /// <summary>
    /// Puts it on the clipboard and pastes it into the window given. On the UI thread.
    /// Returns a short sentence to show, or null when what happened is plain to see.
    /// </summary>
    public required Func<IntPtr, string?> Paste { get; init; }

    /// <summary>Only puts it on the clipboard.</summary>
    public required Func<string?> Copy { get; init; }
}
