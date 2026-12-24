// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Clipboard;

/// <summary>
/// Copy several things, then paste them one after another. What was collected is held here,
/// in memory, until it has been pasted or is cancelled, and is never written anywhere. (The
/// history keeps what it always keeps; this is a list of its own.)
///
/// It touches neither the clipboard nor the keyboard: both are handed in, so that the checks
/// can pretend. Everything happens on one thread.
/// </summary>
/// <param name="place">Puts one thing on the clipboard. False when another program has it.</param>
/// <param name="paste">Pastes into a window, and says afterwards whether it did.</param>
/// <param name="inFront">The window in front now.</param>
/// <param name="later">Does something after a while.</param>
/// <param name="clock">What time it is.</param>
internal sealed class PasteOrder(
    Func<ClipboardEntry, bool> place,
    Action<IntPtr, Action<bool>> paste,
    Func<IntPtr> inFront,
    Action<TimeSpan, Action> later,
    TimeProvider clock)
{
    internal const int Most = 50;

    /// <summary>Pictures are what fills it: a page of text is nothing beside one.</summary>
    internal const long MostBytes = 32 * 1024 * 1024;

    /// <summary>
    /// The least time between two pastes. A program reads the clipboard some time after it
    /// was told to paste, and one that finds the next thing there already would put that in
    /// twice and this one never.
    /// </summary>
    internal static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(300);

    /// <summary>How long it stays after the last one, for whoever wants to go back.</summary>
    internal static readonly TimeSpan Linger = TimeSpan.FromSeconds(4);

    /// <summary>Some programs put one copy on the clipboard in two goes. Nobody copies the same thing twice this fast.</summary>
    private static readonly TimeSpan SameCopy = TimeSpan.FromMilliseconds(500);

    private readonly List<ClipboardEntry> _things = [];
    private readonly Stack<int> _steps = new();
    private readonly Queue<IntPtr> _waiting = new();
    private long _bytes;
    private long _lastCopy;
    private bool _busy;

    /// <summary>Goes up when a list is dropped, so that what was still to come knows it is too late.</summary>
    private int _list;

    internal event Action? Changed;

    internal bool Collecting { get; private set; }

    internal int Count => _things.Count;

    /// <summary>How many are pasted.</summary>
    internal int At { get; private set; }

    internal int Left => Count - At;

    internal bool Ended => !Collecting && Count > 0 && Left == 0;

    internal bool IsOn => Collecting || Count > 0;

    /// <summary>What went wrong or was left out. Never what was copied.</summary>
    internal string Message { get; private set; } = string.Empty;

    /// <summary>Begins to collect, or stops. Stopping keeps what there is, and beginning again adds to it.</summary>
    internal void Toggle()
    {
        if (Collecting && Count == 0)
        {
            Cancel();
            return;
        }

        if (Ended) Drop();
        Collecting = !Collecting;
        Say(string.Empty);
    }

    /// <summary>Something was copied.</summary>
    internal void Take(ClipboardEntry copied)
    {
        if (!Collecting) return;

        var again = _things.Count > 0 && Same(_things[^1], copied) && clock.GetElapsedTime(_lastCopy) < SameCopy;
        _lastCopy = clock.GetTimestamp();
        if (again) return;

        var bytes = copied.PictureInMemory?.Length ?? (copied.Text?.Length ?? 0) * 2L;
        if (Count == Most || _bytes + bytes > MostBytes)
        {
            Say(Count == Most ? $"That is {Most}, which is as many as it holds. The last copy was left out." : "The last copy was left out. There is no room for more.");
            return;
        }

        // A copy of its own: the history may forget or change the one it has.
        _things.Add(new ClipboardEntry { Kind = copied.Kind, Text = copied.Text, PictureInMemory = copied.PictureInMemory });
        _bytes += bytes;
        Say(string.Empty);
    }

    /// <summary>Something was copied that is not for keeping. It is said, or the order would be wrong without a word.</summary>
    internal void LeaveOut(bool isPrivate)
    {
        if (!Collecting) return;
        Say(isPrivate
            ? "The last copy was left out. It is marked as private, or comes from an app you told Islet to ignore."
            : "The last copy was left out. Only text and pictures can be collected.");
    }

    /// <summary>Pastes the next one. The first ends the collecting: a copy made between two pastes is not part of the order.</summary>
    internal void Next(IntPtr target)
    {
        if (Count == 0) return;
        Collecting = false;

        if (_busy)
        {
            if (_waiting.Count < Left) _waiting.Enqueue(target);
            return;
        }

        if (Left == 0) return;
        Paste(_things[At], target, At + 1, string.Empty);
    }

    /// <summary>Pastes everything that is left in one go, a line for each.</summary>
    internal void All(IntPtr target)
    {
        if (Left == 0) return;
        Collecting = false;

        if (_busy)
        {
            // Straight after a single one. That one has to be in first.
            var list = _list;
            later(Gap, () =>
            {
                if (list == _list && inFront() == target) All(target);
            });
            return;
        }

        var left = _things.Skip(At).ToList();
        var texts = left.Where(static thing => thing.Text is not null).Select(static thing => thing.Text!.TrimEnd('\r', '\n')).ToList();
        if (texts.Count == 0)
        {
            Say("There are only pictures left, and those have no lines. Paste them one at a time.");
            return;
        }

        var pictures = left.Count - texts.Count;
        var all = new ClipboardEntry { Text = string.Join("\r\n", texts) };
        Paste(all, target, Count, pictures switch
        {
            0 => string.Empty,
            1 => "One picture was left out.",
            _ => $"{pictures} pictures were left out.",
        });
    }

    /// <summary>The next paste is the one before again. What was pasted stays where it is.</summary>
    internal void Back()
    {
        if (_busy && _waiting.Count > 0) _waiting.Clear();
        if (_steps.Count == 0) return;
        At = _steps.Pop();
        Say(string.Empty);
    }

    internal void Cancel()
    {
        Drop();
        Say(string.Empty);
    }

    private void Paste(ClipboardEntry thing, IntPtr target, int then, string message)
    {
        if (target == IntPtr.Zero)
        {
            Say("There is no window to paste into.");
            return;
        }

        if (!place(thing))
        {
            Say("Another program is using the clipboard. Try again.");
            return;
        }

        var list = _list;
        _busy = true;
        paste(target, pasted =>
        {
            if (list != _list) return;

            if (pasted)
            {
                _steps.Push(At);
                At = then;
            }
            else
            {
                _waiting.Clear();
                message = "Nothing was pasted. Click where it should go and try again.";
            }

            later(Gap, () => Ready(list));
            if (Ended) later(Linger, () => End(list, _steps.Count));
            Say(message);
        });
    }

    private void Ready(int list)
    {
        if (list != _list) return;
        _busy = false;
        if (!_waiting.TryDequeue(out var target)) return;

        // Pressed too fast is one thing, and pressed and then gone somewhere else another.
        if (inFront() == target) Next(target);
        else _waiting.Clear();
    }

    /// <summary>By itself, unless somebody went back meanwhile.</summary>
    private void End(int list, int steps)
    {
        if (list == _list && Ended && steps == _steps.Count) Cancel();
    }

    private void Drop()
    {
        _list++;
        _things.Clear();
        _steps.Clear();
        _waiting.Clear();
        _bytes = 0;
        _busy = false;
        At = 0;
        Collecting = false;
    }

    private void Say(string message)
    {
        Message = message;
        Changed?.Invoke();
    }

    private static bool Same(ClipboardEntry one, ClipboardEntry other) =>
        one.Kind == other.Kind && one.Text == other.Text
        && (one.PictureInMemory ?? []).AsSpan().SequenceEqual(other.PictureInMemory ?? []);
}
