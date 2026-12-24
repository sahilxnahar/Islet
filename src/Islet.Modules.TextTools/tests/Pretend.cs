// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Text;
using Islet.Core;

namespace Islet.Modules.TextTools.Tests;

/// <summary>A program with one field in it, and the ways that programs have of being difficult.</summary>
internal sealed class PretendWindow(int number, string text = "")
{
    internal Target Target { get; } = new(number, (uint)number * 10, (uint)number * 100);

    internal string Field { get; set; } = "field " + number;
    internal string Text { get; set; } = text;
    internal int From { get; set; }
    internal int Length { get; set; } = text.Length;
    internal bool IsPassword { get; set; }
    internal bool? Editable { get; set; } = true;
    internal bool Knows { get; set; } = true;

    /// <summary>False for one that has a selection and does not tell.</summary>
    internal bool Tells { get; set; } = true;
    internal bool Answers { get; set; } = true;
    internal bool IsAdministrator { get; set; }
    internal bool IsTerminal { get; set; }
    internal bool TakesPaste { get; set; } = true;
    internal bool CopiesWholeLine { get; set; }
    internal IReadOnlyList<string>? Several { get; set; }
    internal List<ScreenRect> Where { get; } = [new ScreenRect(100, 500, 300, 520)];
    internal Stack<string> Undo { get; } = new();
    internal string Selected => Text.Substring(From, Length);
}

/// <summary>Windows, with a clipboard and nobody's text in it.</summary>
internal sealed class PretendPc : IPc
{
    internal static readonly string[] Marks = ["ExcludeClipboardContentFromMonitorProcessing"];

    internal PretendWindow? Front { get; set; }
    internal List<PretendWindow> Windows { get; } = [];

    /// <summary>Whether a window comes back when it is asked to.</summary>
    internal bool ComesBack { get; set; } = true;
    internal bool KeysStayDown { get; set; }
    internal bool IsBusy { get; set; }
    internal KeepResult CanKeep { get; set; }
    internal bool CopyFails { get; set; }

    /// <summary>What is on the clipboard: kinds of content by number. 13 is text.</summary>
    internal Dictionary<uint, byte[]> Clip { get; private set; } = [];

    /// <summary>What a clipboard history that respects the marks would have kept.</summary>
    internal List<string> InHistory { get; } = [];
    internal int Asked, Copies, Pastes;

    /// <summary>Something that happens at a moment that matters.</summary>
    internal Action? WhenKeysAreUp, BeforePaste, AfterCopy, AfterPaste;

    public uint Sequence { get; private set; } = 100;

    internal PretendWindow Add(string text = "")
    {
        var window = new PretendWindow(Windows.Count + 1, text);
        Windows.Add(window);
        Front ??= window;
        return window;
    }

    internal void Put(string text, bool marked = false) => Put(new Dictionary<uint, byte[]> { [13] = Encoding.Unicode.GetBytes(text) }, marked);

    internal void Put(Dictionary<uint, byte[]> clip, bool marked)
    {
        Clip = clip;
        Sequence += 3;
        if (!marked && clip.TryGetValue(13, out var text)) InHistory.Add(Encoding.Unicode.GetString(text));
    }

    internal string? ClipText => Clip.TryGetValue(13, out var text) ? Encoding.Unicode.GetString(text) : null;

    public Target? InFront() => Front?.Target;

    public Target? From(IntPtr window) => Windows.Find(w => w.Target.Window == window)?.Target;

    public bool BringBack(Target target)
    {
        if (ComesBack) Front = Windows.Find(w => w.Target == target);
        return Front?.Target == target;
    }

    private PretendWindow Of(Target target) => Windows.Find(w => w.Target == target)!;

    public bool IsBeyondReach(Target target) => Of(target).IsAdministrator;

    public bool IsTerminal(Target target) => Of(target).IsTerminal;

    public Field? Ask(Target target)
    {
        Asked++;
        var window = Of(target);
        if (!window.Answers) return null;
        if (window.IsPassword) return new Field(window.Field, true, [], null, true, []);
        IReadOnlyList<string> texts = !window.Tells || window.Length == 0 ? [] : window.Several ?? [window.Selected];
        return new Field(window.Field, false, texts, window.Editable, window.Knows, texts.Count == 0 ? [] : window.Where);
    }

    public ScreenRect? Caret(Target target) => null;

    public bool KeysAreUp()
    {
        WhenKeysAreUp?.Invoke();
        return !KeysStayDown;
    }

    public bool PressCopy()
    {
        Copies++;
        if (Front is not { } window) return true;
        if (window.IsPassword) throw new InvalidOperationException("A copy was pressed in a password box");
        _wholeLine = window is { Length: 0, CopiesWholeLine: true };
        if (window.Length > 0) Put(window.Selected);
        else if (_wholeLine) Put(window.Text + "\r\n");
        AfterCopy?.Invoke();
        return true;
    }

    private bool _wholeLine;

    public bool WaitForCopy(uint before) => Sequence != before;

    public bool PressPaste()
    {
        Pastes++;
        if (Front is not { TakesPaste: true } window || ClipText is not { } text) return true;
        window.Undo.Push(window.Text);
        window.Text = window.Text[..window.From] + text + window.Text[(window.From + window.Length)..];
        (window.From, window.Length) = (window.From + text.Length, 0);
        _taken = true;
        return true;
    }

    private bool _taken;

    public KeepResult Keep(out Kept? kept)
    {
        kept = null;
        if (IsBusy) return KeepResult.Busy;
        if (CanKeep == KeepResult.Kept) kept = new Kept([.. Clip.Select(c => (c.Key, c.Value))], []);
        return CanKeep;
    }

    public bool Swap(Kept kept, out string? text)
    {
        text = _wholeLine ? null : ClipText;

        // In one go, so a history finds only what is there afterwards.
        if (InHistory.Count > 0) InHistory.RemoveAt(InHistory.Count - 1);
        Put(kept.Formats.ToDictionary(f => f.Format, f => f.Data), marked: true);
        return true;
    }

    public Offered Offer(string text, Kept kept, Func<bool> paste)
    {
        if (IsBusy) return Offered.NotOffered;
        Put(text, marked: true);
        var ours = Sequence;
        _taken = false;
        BeforePaste?.Invoke();
        var pressed = paste();
        AfterPaste?.Invoke();
        if (Sequence == ours) Put(kept.Formats.ToDictionary(f => f.Format, f => f.Data), marked: true);
        return !pressed ? Offered.NotOffered : _taken ? Offered.Taken : Offered.NotTaken;
    }

    public void LetGo(Kept kept)
    {
    }

    public bool Copy(string text)
    {
        if (CopyFails) return false;
        Put(text);
        return true;
    }

    public void Wait(int milliseconds)
    {
    }
}

/// <summary>Says nothing, and remembers what it was asked to say. A sentence ends when a check says so.</summary>
internal sealed class PretendSpeaker : ISpeaker
{
    internal List<(string Text, Voice Voice, double Speed)> Said { get; } = [];
    internal bool IsPaused { get; private set; }
    internal bool IsOpen { get; private set; } = true;
    private Action<bool>? _done;

    public void Say(string sentence, Voice voice, double speed, Action<bool> done)
    {
        if (IsPaused) throw new InvalidOperationException("Told to speak while it was paused");
        Said.Add((sentence, voice, speed));
        _done = done;
    }

    internal void Finish(bool good = true) => _done!(good);

    /// <summary>The end of a sentence that was stopped can still arrive afterwards.</summary>
    internal Action<bool> Late => _done!;

    public void Pause() => IsPaused = true;

    public void Resume() => IsPaused = false;

    public void Dispose() => IsOpen = false;
}
