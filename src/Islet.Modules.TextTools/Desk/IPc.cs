// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.TextTools;

/// <summary>The window that was in front, and whose it was.</summary>
internal readonly record struct Target(IntPtr Window, uint Thread, uint Process);

/// <summary>What the program in front says about the place the keyboard is in.</summary>
/// <param name="Id">Tells one field from another for as long as it is there.</param>
/// <param name="IsPassword">Then nothing else was asked, and the text least of all.</param>
/// <param name="Texts">The selected pieces. None when nothing is selected, or when it cannot say.</param>
/// <param name="Editable">Null when it does not say.</param>
/// <param name="Knows">It would have said if something were selected, so there is no need to try a copy.</param>
/// <param name="Where">The lines of the selection on the screen, in pixels.</param>
internal sealed record Field(string Id, bool IsPassword, IReadOnlyList<string> Texts, bool? Editable, bool Knows, IReadOnlyList<ScreenRect> Where);

/// <summary>What the clipboard held, byte for byte.</summary>
internal sealed record Kept(IReadOnlyList<(uint Format, byte[] Data)> Formats, IReadOnlyList<(uint Format, IntPtr Handle)> Pictures);

internal enum KeepResult
{
    Kept,
    Busy,

    /// <summary>There is something on it that cannot be put back, or too much of it.</summary>
    CannotPutBack,
}

/// <summary>What this module asks of Windows. The checks have one that makes it all up. Everything here may take a while, and is called off the UI thread.</summary>
internal interface IPc
{
    /// <summary>Null when it is the desktop or the taskbar.</summary>
    Target? InFront();

    Target? From(IntPtr window);

    /// <summary>Asks, and looks whether it happened.</summary>
    bool BringBack(Target target);

    /// <summary>It runs as administrator and Islet does not.</summary>
    bool IsBeyondReach(Target target);

    /// <summary>A terminal, where a copy that finds nothing selected may do something else.</summary>
    bool IsTerminal(Target target);

    /// <summary>Null when the program did not answer in time.</summary>
    Field? Ask(Target target);

    /// <summary>The text cursor, for a program that does not say where its selection is.</summary>
    ScreenRect? Caret(Target target);

    /// <summary>Waits until Control and the others are up. False when somebody goes on holding them.</summary>
    bool KeysAreUp();

    /// <summary>Ctrl+Insert, which is a copy like Ctrl+C and does not stop a program in a terminal.</summary>
    bool PressCopy();

    bool PressPaste();

    // ---- the clipboard ----

    uint Sequence { get; }

    /// <summary>Waits a moment for a program to copy something. False when none did.</summary>
    bool WaitForCopy(uint before);

    KeepResult Keep(out Kept? kept);

    /// <summary>
    /// Reads the text that was just copied and puts back what was there before, in one go, so
    /// that nobody can look in between. The text is null when there is none, or when a program
    /// copied a whole line because nothing was selected. False when the clipboard is in use.
    /// </summary>
    bool Swap(Kept kept, out string? text);

    /// <summary>
    /// Offers text for one paste, marked so that no history keeps it, does what it is given,
    /// and waits until the program in front has taken the text. Then it puts everything back,
    /// marked in the same way, unless somebody has copied something else since.
    /// </summary>
    Offered Offer(string text, Kept kept, Func<bool> paste);

    void LetGo(Kept kept);

    /// <summary>An ordinary copy, because somebody asked for one.</summary>
    bool Copy(string text);

    void Wait(int milliseconds);
}

internal enum Offered
{
    Taken,
    NotTaken,

    /// <summary>The paste was called off, or the clipboard could not be had. Nothing was pressed.</summary>
    NotOffered,
}
