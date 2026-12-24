// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.TextTools;

internal enum BarStage
{
    Hidden,

    /// <summary>Waiting for a program: to say what is selected, or to take the changed text. Nothing is on the screen.</summary>
    Working,
    Choosing,

    /// <summary>An answer, or what went wrong.</summary>
    Telling,
}

/// <summary>The keys the bar takes while it is there.</summary>
internal enum BarKey
{
    Next,
    Before,
    Up,
    Down,
    First,
    Last,
    Do,
    Close,
}

/// <summary>One button.</summary>
internal sealed record BarItem(string Name, string Sign, bool IsGlyph, Action Do);

/// <summary>
/// What the bar shows and what its keys and buttons do, without a window. On the UI thread,
/// except for what waits for other programs.
/// </summary>
internal sealed class BarControl(IPc pc, Grabber grabber, TextToolsOptions options, Action<string> open, Action<string> read)
{
    /// <summary>As many as the eye takes in at once.</summary>
    internal const int PerRow = 8;

    /// <summary>Longer than this and only the beginning is shown. All of it is copied.</summary>
    internal const int LongestShown = 4000;

    private int _turn;
    private string? _toCopy;

    internal BarStage Stage { get; private set; }

    /// <summary>It was asked for, so its keys are taken. False when it came by itself, and then only Escape is.</summary>
    internal bool HasKeys { get; private set; }

    internal IReadOnlyList<BarItem> Items { get; private set; } = [];

    internal int At { get; private set; }

    internal Picked? Picked { get; private set; }

    internal string Title { get; private set; } = "";

    /// <summary>Under the title: numbers, or the text that could not be put in place.</summary>
    internal string Detail { get; private set; } = "";

    internal bool IsTrouble { get; private set; }

    /// <summary>Null when it stays until somebody closes it.</summary>
    internal TimeSpan? GoesAfter { get; private set; }

    internal event Action? Changed;

    /// <summary>The shortcut. Pressed again, it closes the bar, or gives the keys to one that came by itself.</summary>
    internal Task SummonAsync(IntPtr window = 0)
    {
        if (Stage == BarStage.Choosing && !HasKeys)
        {
            (HasKeys, GoesAfter) = (true, null);
            Changed?.Invoke();
            return Task.CompletedTask;
        }

        if (Stage is BarStage.Choosing or BarStage.Telling)
        {
            Close();
            return Task.CompletedTask;
        }

        return Stage == BarStage.Working ? Task.CompletedTask : ShowAsync(window, asked: true, null);
    }

    /// <summary>Text was selected with the mouse, somewhere near here. Says nothing when there is nothing to show.</summary>
    internal Task OfferAsync(int x, int y) => Stage == BarStage.Hidden ? ShowAsync(IntPtr.Zero, asked: false, (x, y)) : Task.CompletedTask;

    private async Task ShowAsync(IntPtr window, bool asked, (int X, int Y)? near)
    {
        if (await PickAsync(window, asked).ConfigureAwait(true) is not { } picked) return;
        if (near is { } spot && !Placement.IsNear(picked.Where, spot.X, spot.Y))
        {
            // The mouse dragged something else, and what is selected was selected long ago.
            Close();
            return;
        }

        var items = new List<BarItem>();
        foreach (var action in options.Chosen)
        {
            if (action.Suits(picked.Text)) items.Add(new BarItem(action.Name(), action.Sign, action.IsGlyph, () => _ = DoAsync(action, picked)));
        }

        if (items.Count == 0)
        {
            if (asked) Tell(Tr("None of the actions you chose fits this text."), trouble: true);
            else Close();
            return;
        }

        (Picked, Items, At, HasKeys) = (picked, items, 0, asked);
        GoesAfter = asked ? null : TimeSpan.FromSeconds(6);
        Set(BarStage.Choosing);
    }

    /// <summary>One action without the bar, from the palette or an automation.</summary>
    internal async Task RunAsync(TextAction action, IntPtr window)
    {
        if (Stage == BarStage.Working) return;
        Close();
        if (await PickAsync(window, asked: true).ConfigureAwait(true) is not { } picked) return;
        if (action.Suits(picked.Text)) await DoAsync(action, picked).ConfigureAwait(true);
        else Tell(action.Kind == Kind.Change ? Tr("It is like that already.") : Tr("The selected text does not fit this action."), trouble: true);
    }

    private async Task<Picked?> PickAsync(IntPtr window, bool asked)
    {
        var turn = Begin();
        var (picked, trouble) = await grabber.ReadAsync(window, mayCopy: asked).ConfigureAwait(true);
        if (turn != _turn) return null;
        if (picked is not null) return picked;
        if (asked) Tell(Explain(trouble), trouble: true);
        else Close();
        return null;
    }

    private async Task DoAsync(TextAction action, Picked picked)
    {
        switch (action.Kind)
        {
            case Kind.Open:
                Close();
                open(action.Id switch
                {
                    "link" => Links.Page(picked.Text)!,
                    "email" => Links.MailTo(Links.Email(picked.Text)!),
                    _ => Links.Search(picked.Text, options.SearchWith),
                });
                break;

            case Kind.Read:
                Close();
                read(picked.Text);
                break;

            case Kind.Copy:
                await CopyAsync(TextOps.Plain(picked.Text)).ConfigureAwait(true);
                break;

            case Kind.Tell:
                var (words, characters, without, lines) = TextOps.Count(picked.Text);
                Picked = picked;
                Tell(
                    Plural(words, $"{words:n0} word", $"{words:n0} words"),
                    string.Join('\n',
                        Plural(characters, $"{characters:n0} character", $"{characters:n0} characters"),
                        Tr($"{without:n0} without spaces"),
                        Plural(lines, $"{lines:n0} line", $"{lines:n0} lines")),
                    keys: true);
                break;

            default:
                await ChangeAsync(action, picked).ConfigureAwait(true);
                break;
        }
    }

    private async Task ChangeAsync(TextAction action, Picked picked)
    {
        // The bar goes first. It has the keyboard's keys, and the program in front needs them.
        var turn = Begin();
        var made = await Task.Run(() => action.Make!(picked.Text)).ConfigureAwait(true);
        var trouble = picked.Editable is false ? Trouble.ReadOnly : await grabber.ReplaceAsync(picked, made).ConfigureAwait(true);
        if (turn != _turn) return;
        if (trouble == Trouble.None)
        {
            Close();
            return;
        }

        Picked = picked;
        Tell(Explain(trouble, changing: true), made, copy: made, trouble: trouble != Trouble.ReadOnly, keys: true);
    }

    private async Task CopyAsync(string text)
    {
        var turn = Begin();
        var copied = await Task.Run(() => pc.Copy(text)).ConfigureAwait(true);
        if (turn != _turn) return;
        if (copied) Tell(Tr("Copied"), seconds: 1.5);
        else Tell(Explain(Trouble.ClipboardBusy), trouble: true);
    }

    internal void Press(BarKey key)
    {
        if (Stage is not (BarStage.Choosing or BarStage.Telling)) return;
        switch (key)
        {
            case BarKey.Close: Close(); break;
            case BarKey.Do: Do(At); break;
            case BarKey.Next: Go((At + 1) % Items.Count); break;
            case BarKey.Before: Go((At + Items.Count - 1) % Items.Count); break;
            case BarKey.Down: Go(Math.Min(At + PerRow, Items.Count - 1)); break;
            case BarKey.Up: Go(Math.Max(At - PerRow, 0)); break;
            case BarKey.First: Go(0); break;
            case BarKey.Last: Go(Items.Count - 1); break;
        }
    }

    /// <summary>Also for the mouse, which shows what a button is called by being over it.</summary>
    internal void Go(int at)
    {
        if (at == At || at < 0 || at >= Items.Count) return;
        At = at;
        Changed?.Invoke();
    }

    internal void Do(int at)
    {
        if (at >= 0 && at < Items.Count) Items[at].Do();
    }

    /// <summary>Also stops waiting for a program that has not answered yet.</summary>
    internal void Close()
    {
        _turn++;
        Forget();
        if (Stage != BarStage.Hidden) Set(BarStage.Hidden);
    }

    /// <summary>The mouse is over it, and somebody is reading.</summary>
    internal void Stay() => GoesAfter = null;

    private int Begin()
    {
        var turn = ++_turn;
        Forget();
        Set(BarStage.Working);
        return turn;
    }

    private void Tell(string title, string detail = "", string? copy = null, bool trouble = false, bool keys = false, double seconds = 5)
    {
        Forget(place: false);
        (Title, IsTrouble, HasKeys, _toCopy) = (title, trouble, keys, copy);
        Detail = detail.Length <= LongestShown ? detail : detail[..LongestShown] + "…";
        GoesAfter = keys ? null : TimeSpan.FromSeconds(seconds);

        var close = new BarItem(Tr("Close"), "", false, Close);
        Items = copy is null ? [close] : [new BarItem(Tr("Copy"), "", false, () => _ = CopyAsync(TextOps.Plain(_toCopy!))), close];
        Set(BarStage.Telling);
    }

    private void Forget(bool place = true)
    {
        if (place) Picked = null;
        (Items, At, Title, Detail, IsTrouble, HasKeys, GoesAfter, _toCopy) = ([], 0, "", "", false, false, null, null);
    }

    private void Set(BarStage stage)
    {
        Stage = stage;
        Changed?.Invoke();
    }

    internal static string Explain(Trouble trouble, bool changing = false) => trouble switch
    {
        Trouble.NoWindow => Tr("There is no window in front."),
        Trouble.NotInFront => Tr("The window in front changed. Select the text and try again."),
        Trouble.Administrator => Tr("This program runs as administrator, and Windows keeps Islet out of it."),
        Trouble.Password => Tr("This is a password box. Islet does not read those."),
        Trouble.NoAnswer => Tr("This program did not answer, so Islet left it alone."),
        Trouble.Terminal => Tr("This terminal does not say what is selected. Copy it there first."),
        Trouble.ClipboardBusy => Tr("Another program is using the clipboard. Try again."),
        Trouble.ClipboardFull => Tr("Islet could not have put back what is on the clipboard now, so it left it alone."),
        Trouble.KeysHeld => Tr("Let go of the keys and try again."),
        Trouble.TooLong => Tr("That is too much text."),
        Trouble.Moved => Tr("The selection changed in the meantime, so nothing was replaced."),
        Trouble.ReadOnly => Tr("This text cannot be changed where it is. Here is the new text."),
        Trouble.Several => Tr("Several pieces are selected, so nothing was replaced. Here is the new text."),
        Trouble.NotTaken => Tr("The program did not take the new text. Here it is."),
        _ => changing ? "" : Tr("No text is selected, or this program does not say."),
    };
}
