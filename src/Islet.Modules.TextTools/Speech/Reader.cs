// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.TextTools;

/// <summary>The voice itself. The checks have one that makes no sound.</summary>
internal interface ISpeaker : IDisposable
{
    /// <summary>Says one sentence, instead of anything it was saying. The answer comes on any thread, and is false when there was no sound.</summary>
    void Say(string sentence, Voice voice, double speed, Action<bool> done);

    void Pause();

    void Resume();
}

internal enum Reading
{
    Nothing,
    Reading,
    Paused,

    /// <summary>It could not read, or could not read all of it, and <see cref="Reader.Message"/> says why.</summary>
    Trouble,
}

/// <summary>
/// Reads text aloud, a sentence at a time. The speech engine is loaded when it starts and
/// let go of when it ends; the text is in memory for as long and no longer.
/// </summary>
internal sealed class Reader(Func<ISpeaker> open, Func<IReadOnlyList<Voice>> voices, TextToolsOptions options, Action<Action> post) : IDisposable
{
    private readonly List<(string Text, Voice Voice)> _lines = [];
    private ISpeaker? _speaker;
    private int _turn;

    internal Reading State { get; private set; }

    internal int At { get; private set; }

    internal int Count => _lines.Count;

    internal string Sentence => At < _lines.Count ? _lines[At].Text : "";

    internal string VoiceName => At < _lines.Count ? _lines[At].Voice.Described : "";

    internal string Message { get; private set; } = "";

    /// <summary>The trouble is a missing voice, so the way to add one is worth offering.</summary>
    internal bool NeedsVoice { get; private set; }

    internal event Action? Changed;

    internal void Start(string text)
    {
        Clear();
        var installed = voices();
        var missing = new List<string>();
        var left = 0;

        // The sentence before settles what "OK." is in.
        string? language = null;
        foreach (var sentence in Sentences.In(text))
        {
            var own = Tongue.Of(sentence);
            language = own ?? language;
            if (Voices.For(language, installed, options.Voices) is { } voice)
            {
                _lines.Add((sentence, voice));
                continue;
            }

            left++;
            if (language is not null && !missing.Contains(language)) missing.Add(language);
        }

        if (left > 0)
        {
            NeedsVoice = true;
            var languages = string.Join(", ", missing.Select(Voices.NameOf));
            Message = missing.Count == 0 ? Tr("There is no voice in this Windows.")
                : _lines.Count == 0 ? Tr($"Windows has no voice for {languages} yet.")
                : Plural(left, $"{left} sentence is left out, because Windows has no voice for {languages}.", $"{left} sentences are left out, because Windows has no voice for {languages}.");
        }

        if (_lines.Count == 0)
        {
            if (left == 0) Message = Tr("There are no words to read.");
            Set(Reading.Trouble);
            return;
        }

        try
        {
            _speaker = open();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            Islet.Core.Log.Write($"text-tools: the speech engine did not start ({ex.GetType().Name})");
            Fail();
            return;
        }

        Say();
    }

    private void Say()
    {
        var turn = ++_turn;
        var (text, voice) = _lines[At];
        State = Reading.Reading;
        _speaker!.Say(text, voice, options.Speed, good => post(() => Said(turn, good)));
        Changed?.Invoke();
    }

    private void Said(int turn, bool good)
    {
        // The end of a sentence that was skipped or stopped, arriving late.
        if (turn != _turn || State is Reading.Nothing or Reading.Trouble) return;
        if (!good)
        {
            Islet.Core.Log.Write("text-tools: Windows could not play the voice");
            Fail();
            return;
        }

        if (At + 1 < _lines.Count)
        {
            At++;
            if (State == Reading.Paused) Hold();
            else Say();
            return;
        }

        // What was left out is said again at the end, because during the reading nobody was looking.
        var left = Message;
        if (left.Length == 0)
        {
            Stop();
            return;
        }

        Clear();
        (Message, NeedsVoice) = (left, true);
        Set(Reading.Trouble);
    }

    /// <summary>Paused in the moment between two sentences: the next one waits.</summary>
    private bool _held;

    private void Hold()
    {
        _held = true;
        Changed?.Invoke();
    }

    internal void Pause()
    {
        if (State != Reading.Reading) return;
        _speaker!.Pause();
        Set(Reading.Paused);
    }

    internal void Resume()
    {
        if (State != Reading.Paused) return;
        _speaker!.Resume();
        if (_held)
        {
            _held = false;
            Say();
            return;
        }

        Set(Reading.Reading);
    }

    internal void Toggle()
    {
        if (State == Reading.Paused) Resume();
        else Pause();
    }

    /// <summary>One sentence on or back, and reading from there.</summary>
    internal void Step(int by)
    {
        if (State is not (Reading.Reading or Reading.Paused) || At + by < 0 || At + by >= _lines.Count) return;
        At += by;
        Again();
    }

    /// <summary>After a change of speed or voice, which the engine takes only at the start of a sentence.</summary>
    internal void Again()
    {
        if (State is not (Reading.Reading or Reading.Paused)) return;
        if (State == Reading.Paused) _speaker!.Resume();
        _held = false;
        Say();
    }

    /// <summary>Also closes the message about what went wrong.</summary>
    internal void Stop()
    {
        if (State == Reading.Nothing) return;
        Clear();
        Set(Reading.Nothing);
    }

    private void Fail()
    {
        Clear();
        Message = Tr("Windows could not play the voice. Is there something to hear it with?");
        Set(Reading.Trouble);
    }

    private void Clear()
    {
        _turn++;
        _speaker?.Dispose();
        _speaker = null;
        _lines.Clear();
        (At, Message, NeedsVoice, _held) = (0, "", false, false);
    }

    private void Set(Reading state)
    {
        State = state;
        Changed?.Invoke();
    }

    public void Dispose() => Clear();
}
