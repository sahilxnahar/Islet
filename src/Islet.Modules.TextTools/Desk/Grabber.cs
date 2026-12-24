// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.TextTools;

internal enum Trouble
{
    None,
    Nothing,
    NoWindow,
    NotInFront,
    Administrator,
    Password,
    NoAnswer,
    Terminal,
    ClipboardBusy,
    ClipboardFull,
    KeysHeld,
    TooLong,
    Moved,
    ReadOnly,
    Several,
    NotTaken,
}

/// <summary>The selected text, and enough about where it was to put something else in its place. In memory while the bar is there.</summary>
internal sealed record Picked(Target Target, string? Field, string Text, bool ByCopy, bool? Editable, bool Several, IReadOnlyList<ScreenRect> Where);

/// <summary>
/// Reads the selected text of whatever is in front, and puts other text in its place.
///
/// The program is asked first, the way a screen reader asks. Only when it cannot say is the
/// text copied, and then everything that was on the clipboard goes back. Never in a password
/// box, never when nobody knows whether it is one, and never by a guess about which window.
/// </summary>
internal sealed class Grabber(IPc pc)
{
    /// <summary>A long book. More than this is a file that somebody selected by accident.</summary>
    internal const int Longest = 500_000;

    // One at a time. Two copies in the middle of each other would put each other's text back.
    private readonly Lock _turn = new();

    /// <param name="window">For a window that was in front before Islet's own was. Zero for the one that is.</param>
    /// <param name="mayCopy">False when nobody asked for anything, and then no key is pressed.</param>
    internal Task<(Picked? Picked, Trouble Trouble)> ReadAsync(IntPtr window, bool mayCopy) => InTurn(() => Read(window, mayCopy));

    internal Task<Trouble> ReplaceAsync(Picked picked, string text) => InTurn(() => Replace(picked, text));

    private Task<T> InTurn<T>(Func<T> work) => Task.Run(() =>
    {
        lock (_turn) return work();
    });

    private (Picked? Picked, Trouble Trouble) Read(IntPtr window, bool mayCopy)
    {
        if ((window == IntPtr.Zero ? pc.InFront() : pc.From(window)) is not { } target) return (null, Trouble.NoWindow);
        if (pc.InFront() != target && !pc.BringBack(target)) return (null, Trouble.NotInFront);
        if (pc.IsBeyondReach(target)) return (null, Trouble.Administrator);

        var field = pc.Ask(target);
        if (field is null) return (null, Trouble.NoAnswer);
        if (field.IsPassword) return (null, Trouble.Password);
        if (pc.InFront() != target) return (null, Trouble.NotInFront);

        // What is pasted into a terminal is typed at its prompt, wherever the selection was.
        if (pc.IsTerminal(target)) field = field with { Editable = false };
        if (field.Where.Count == 0 && pc.Caret(target) is { } caret) field = field with { Where = [caret] };

        var text = string.Join('\n', field.Texts);
        if (text.Length > Longest) return (null, Trouble.TooLong);
        if (HasWords(text)) return (Told(target, field), Trouble.None);
        if (field.Knows || !mayCopy) return (null, Trouble.Nothing);
        return ReadByCopy(target, field);
    }

    private static Picked Told(Target target, Field field) =>
        new(target, field.Id, string.Join('\n', field.Texts), false, field.Editable, field.Texts.Count > 1, field.Where);

    /// <summary>A picture or an empty line is not something to do anything with.</summary>
    private static bool HasWords(string text) => text.Any(static c => !char.IsWhiteSpace(c) && c != '\uFFFC');

    private (Picked? Picked, Trouble Trouble) ReadByCopy(Target target, Field field)
    {
        if (pc.IsTerminal(target)) return (null, Trouble.Terminal);
        if (!pc.KeysAreUp()) return (null, Trouble.KeysHeld);
        if (Keep(out var kept) is var trouble && trouble != Trouble.None) return (null, trouble);

        string? text = null;
        var before = pc.Sequence;
        OwnCopies.Begin(before);
        try
        {
            // All that waiting was time enough to click on something else.
            var now = pc.Ask(target);
            if (now is null) return (null, Trouble.NoAnswer);
            if (now.IsPassword) return (null, Trouble.Password);
            if (pc.InFront() != target) return (null, Trouble.NotInFront);

            // A browser begins to say what is on its pages when it is asked for the first time.
            if (HasWords(string.Join('\n', now.Texts)) && now.Texts.Sum(static t => (long)t.Length) <= Longest) return (Told(target, now), Trouble.None);
            if (now.Id != field.Id) return (null, Trouble.NotInFront);

            if (!pc.PressCopy()) return (null, Trouble.Administrator);
            if (!pc.WaitForCopy(before)) return (null, Trouble.Nothing);
            if (!pc.Swap(kept!, out text))
            {
                Log.Write("text-tools: the clipboard could not be put back");
                return (null, Trouble.ClipboardBusy);
            }

            // A few copy the same thing twice over, one kind of it after another.
            for (var again = 0; again < 3; again++)
            {
                var ours = pc.Sequence;
                pc.Wait(40);
                if (pc.Sequence == ours || pc.InFront() != target) break;
                _ = pc.Swap(kept!, out _);
            }
        }
        finally
        {
            pc.LetGo(kept!);
            OwnCopies.End(pc.Sequence);
        }

        if (text is null || !HasWords(text)) return (null, Trouble.Nothing);
        if (text.Length > Longest) return (null, Trouble.TooLong);
        return (new Picked(target, field.Id, text, true, field.Editable, false, field.Where), Trouble.None);
    }

    private Trouble Keep(out Kept? kept) => pc.Keep(out kept) switch
    {
        KeepResult.Kept => Trouble.None,
        KeepResult.Busy => Trouble.ClipboardBusy,
        _ => Trouble.ClipboardFull,
    };

    /// <summary>
    /// By pasting over the selection, which is the one way that every program undoes in one
    /// step. The bar never took the keyboard, so the selection is still there; this makes sure.
    /// </summary>
    private Trouble Replace(Picked picked, string text)
    {
        if (picked.Several) return Trouble.Several;
        if (IsStill(picked) is var changed && changed != Trouble.None) return changed;
        if (!pc.KeysAreUp()) return Trouble.KeysHeld;
        if (Keep(out var kept) is var trouble && trouble != Trouble.None) return trouble;

        OwnCopies.Begin(pc.Sequence);
        try
        {
            var stopped = Trouble.None;
            var offered = pc.Offer(TextOps.Plain(text).Replace("\n", "\r\n", StringComparison.Ordinal), kept!, () =>
            {
                // The last look, with nothing but the key after it.
                stopped = IsStill(picked);
                return stopped == Trouble.None && pc.PressPaste();
            });

            if (stopped != Trouble.None) return stopped;
            if (offered == Offered.NotOffered) return Trouble.ClipboardBusy;
            if (offered == Offered.NotTaken) return Trouble.NotTaken;
        }
        finally
        {
            pc.LetGo(kept!);
            OwnCopies.End(pc.Sequence);
        }

        // Some take a paste and do nothing with it. One that can be asked is asked.
        if (picked.ByCopy || pc.Ask(picked.Target) is not { IsPassword: false } now || now.Id != picked.Field) return Trouble.None;
        return now.Texts.Count == 1 && now.Texts[0] == picked.Text && TextOps.Plain(text) != TextOps.Plain(picked.Text) ? Trouble.NotTaken : Trouble.None;
    }

    /// <summary>The same window, the same field, and the same text selected in it.</summary>
    private Trouble IsStill(Picked picked)
    {
        if (pc.InFront() != picked.Target) return Trouble.Moved;
        var now = pc.Ask(picked.Target);
        if (now is null) return Trouble.NoAnswer;
        if (now.IsPassword) return Trouble.Password;
        if (now.Id != picked.Field) return Trouble.Moved;
        if (!picked.ByCopy && string.Join('\n', now.Texts) != picked.Text) return Trouble.Moved;
        if (now.Editable is false || picked.Editable is false) return Trouble.ReadOnly;
        return pc.InFront() == picked.Target ? Trouble.None : Trouble.Moved;
    }
}

/// <summary>
/// Tells Islet's own clipboard history which changes of the clipboard were only passing
/// through, so that it neither keeps them nor forgets when to clear what was there before.
///
/// By a name that both of them know, because neither module may depend on the other. The
/// value is three numbers: the clipboard's count before, the count after, which is nought
/// while it goes on, and one when the clipboard holds again what it held before.
/// </summary>
internal static class OwnCopies
{
    internal const string Name = "Islet.Clipboard.PassingThrough";

    private static uint _before;

    internal static void Begin(uint before)
    {
        _before = before;
        AppContext.SetData(Name, new[] { before, 0u, 0u });
    }

    internal static void End(uint after) => AppContext.SetData(Name, new[] { _before, after, 1u });
}
