// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;
using Islet.Dictation.Worker;

namespace Islet.Modules.Dictation;

internal enum Stage
{
    Idle,

    /// <summary>The microphone is open.</summary>
    Listening,

    /// <summary>It is closed, and the text is on its way.</summary>
    Working,

    /// <summary>There is text that could not be typed.</summary>
    Kept,

    /// <summary>There is no text, and a reason.</summary>
    Trouble,
}

/// <summary>
/// One dictation after another, from the shortcut to the text. Everything here happens on
/// one thread, the one it was made on, apart from the sound arriving.
/// </summary>
internal sealed class Dictation(ISpeech speech, IMicrophone microphone, IDesk desk, DictationOptions options, Action<Action> post) : IDisposable
{
    /// <summary>Held for less than this, the shortcut was pressed, and is pressed again to finish.</summary>
    internal static readonly TimeSpan HoldAfter = TimeSpan.FromMilliseconds(400);

    /// <summary>Nobody dictates for longer without a pause, and a forgotten microphone must close.</summary>
    internal static readonly TimeSpan Longest = TimeSpan.FromMinutes(5);

    /// <summary>How long the last text can still be copied for.</summary>
    internal static readonly TimeSpan Remembers = TimeSpan.FromMinutes(10);

    internal static readonly TimeSpan TroubleShown = TimeSpan.FromSeconds(10);

    /// <summary>A cough. The model makes a word out of it.</summary>
    private const int TooShort = Frames.SampleRate * 4 / 10;

    /// <summary>Quieter than any room: the microphone is muted, or a cover is over it.</summary>
    private const int Muted = 8;

    private Target? _target;
    private uint _key;
    private bool _held;
    private int _turn;
    private int _samples;
    private int _peak;
    private int _loudest;
    private TimeSpan _began;
    private TimeSpan _said;
    private CancellationTokenSource? _typing;

    /// <summary>A clock that only goes forward. Replaced by the checks.</summary>
    internal Func<TimeSpan> Now { get; init; } = static () => TimeSpan.FromMilliseconds(Environment.TickCount64);

    internal Stage Stage { get; private set; }

    /// <summary>Why the text was kept, or what went wrong.</summary>
    internal string Message { get; private set; } = "";

    /// <summary>What was said last, for a while. In memory only.</summary>
    internal string Text { get; private set; } = "";

    internal TimeSpan Elapsed => Now() - _began;

    /// <summary>0 to 1, for the bar that shows that something is heard.</summary>
    internal double Level => Math.Min(1, Math.Sqrt(Volatile.Read(ref _peak) / 32768.0) * 1.4);

    /// <summary>Opening a microphone takes about a fifth of a second. A word said before this is true is lost.</summary>
    internal bool Hears => Volatile.Read(ref _samples) > 0;

    /// <summary>The stage has changed.</summary>
    internal event Action? Changed;

    // ---- the shortcut ----

    /// <summary>Starts, or finishes what was started.</summary>
    /// <param name="target">The window to type into. Null for the one in front.</param>
    /// <param name="key">The key that was pressed, to see whether it is held. 0 for none.</param>
    internal void Press(Target? target = null, uint key = 0)
    {
        if (Stage == Stage.Working) return;
        if (Stage == Stage.Listening)
        {
            Finish();
            return;
        }

        var turn = ++_turn;
        _target = target ?? desk.InFront();
        (_key, _held, _began) = (key, key != 0, Now());
        (_samples, _peak, _loudest) = (0, 0, 0);
        Text = "";

        // The window first and the microphone after, so that it is never open unseen.
        Go(Stage.Listening);
        speech.Begin(options.Language);
        microphone.Open(Hear, problem => post(() =>
        {
            if (turn == _turn && Stage == Stage.Listening) Lost(problem);
        }));

        if (_target is { } window) _ = LookAsync(window, turn);
    }

    private void Hear(short[] sound)
    {
        var peak = 0;
        foreach (var sample in sound) peak = Math.Max(peak, Math.Abs((int)sample));
        Volatile.Write(ref _peak, peak);
        _loudest = Math.Max(_loudest, peak);
        _samples += sound.Length;
        speech.Hear(sound);
    }

    /// <summary>A password should not even be turned into text.</summary>
    private async Task LookAsync(Target target, int turn)
    {
        var password = await desk.IsPasswordAsync(target).ConfigureAwait(false);
        if (!password) return;
        post(() =>
        {
            if (turn != _turn || Stage != Stage.Listening) return;
            Throw();
            Fail("That is a password box, so Islet stopped listening. Nothing was kept.");
        });
    }

    /// <summary>Several times a second while the microphone is open, and now and then after.</summary>
    internal void Tick()
    {
        switch (Stage)
        {
            case Stage.Listening when _held && !desk.IsDown(_key):
                _held = false;
                if (Elapsed >= HoldAfter) Finish();
                break;
            case Stage.Listening when Elapsed >= Longest:
                Finish();
                break;
            case Stage.Trouble when Now() - _said >= TroubleShown:
                Dismiss();
                break;
            case Stage.Idle or Stage.Kept when Text.Length > 0 && Now() - _said >= Remembers:
                Text = "";
                Go(Stage.Idle);
                break;
        }
    }

    /// <summary>Whether <see cref="Tick"/> still has something to wait for.</summary>
    internal bool NeedsTick => Stage is Stage.Listening or Stage.Trouble || Text.Length > 0;

    // ---- the end of it ----

    internal void Finish()
    {
        if (Stage != Stage.Listening) return;

        microphone.Close();
        if (_samples < TooShort)
        {
            Throw();
            Fail("That was too short to be a word. Hold the shortcut while you speak, or press it once to start and again to finish.");
            return;
        }

        if (_loudest < Muted)
        {
            Throw();
            Fail("The microphone heard nothing at all. It may be muted, or its cover may be closed.");
            return;
        }

        Go(Stage.Working);
        _ = WorkAsync(_turn);
    }

    private async Task WorkAsync(int turn)
    {
        var seconds = _samples / Frames.SampleRate;
        var (text, trouble) = ("", "");
        try
        {
            text = Desk.Tidy(await speech.EndAsync().ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (SpeechException ex)
        {
            Log.Write($"dictation: no text, {ex.Message}");
            trouble = Explain(ex.Message);
        }

        post(() => _ = DeliverAsync(turn, text, trouble, seconds));
    }

    private async Task DeliverAsync(int turn, string text, string trouble, int seconds)
    {
        if (turn != _turn || Stage != Stage.Working) return;
        if (text.Length == 0)
        {
            Fail(trouble.Length > 0 ? trouble : "No words were heard.");
            return;
        }

        (Text, _said) = (text, Now());
        var typing = _typing = new CancellationTokenSource();
        var typed = _target is { } target
            ? await desk.TypeAsync(target, options.SpaceAfter ? text + " " : text, typing.Token).ConfigureAwait(false)
            : Delivery.Nowhere;

        // How much, and never what.
        Log.Write($"dictation: {seconds} s of speech, {text.Length} characters, {typed}");
        post(() =>
        {
            if (turn != _turn || Stage != Stage.Working) return;
            _typing = null;
            Message = Explain(typed);
            if (typed == Delivery.Password) Text = "";
            Go(typed == Delivery.Typed ? Stage.Idle : typed == Delivery.Password ? Stage.Trouble : Stage.Kept);
        });
    }

    private void Lost(MicrophoneProblem problem)
    {
        Log.Write($"dictation: microphone, {problem}");

        // Unplugged in the middle. What was said before that is still worth having.
        if (_samples >= TooShort)
        {
            Finish();
            return;
        }

        Throw();
        Fail(problem switch
        {
            MicrophoneProblem.Missing => "Windows has no microphone to listen with.",
            MicrophoneProblem.NotAllowed => "Windows does not let desktop apps use the microphone. That is changed in Windows Settings, under Privacy & security, Microphone.",
            MicrophoneProblem.Busy => "Another program is keeping the microphone to itself.",
            _ => "The microphone stopped working.",
        });
    }

    /// <summary>Escape, the button, a locked computer or a closing Islet. Nothing of it is kept.</summary>
    internal void Cancel()
    {
        if (Stage is not (Stage.Listening or Stage.Working)) return;
        Throw();
        Text = "";
        Go(Stage.Idle);
    }

    private void Throw()
    {
        _turn++;
        _typing?.Cancel();
        _typing = null;
        microphone.Close();
        speech.Cancel();
    }

    /// <summary>Closes the window. The text can be copied from the palette for a little longer.</summary>
    internal void Dismiss()
    {
        if (Stage is Stage.Kept or Stage.Trouble) Go(Stage.Idle);
    }

    /// <summary>Ends the speech process now, so that its files are free.</summary>
    internal void LetEngineGo() => speech.Cancel();

    internal bool CopyLast() => Text.Length > 0 && desk.Copy(Text);

    /// <summary>For something that is wrong before anything has begun.</summary>
    internal void Refuse(string why)
    {
        if (Stage is Stage.Listening or Stage.Working) return;
        Fail(why);
    }

    private void Fail(string why)
    {
        (Message, Text, _said) = (why, "", Now());
        Go(Stage.Trouble);
    }

    private void Go(Stage stage)
    {
        Stage = stage;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        Throw();
        Text = "";
        speech.Dispose();
        if (Stage != Stage.Idle) Go(Stage.Idle);
    }

    private static string Explain(Delivery delivery) => delivery switch
    {
        Delivery.Nowhere => "There was no window to type into.",
        Delivery.Gone => "The window you started in has closed.",
        Delivery.NotInFront => "The window you started in could not be brought back to the front.",
        Delivery.Administrator => "That window runs as administrator, and Windows does not let Islet type into it.",
        Delivery.Interrupted => "Another window came to the front, so only the beginning was typed. This is all of it.",
        Delivery.Password => "The keyboard was in a password box, so nothing was typed and nothing was kept.",
        _ => "",
    };

    private static string Explain(string fault) => fault switch
    {
        Faults.Files => "The speech engine is not the one that was downloaded. Remove it on the Dictation page, and download it again.",
        Faults.Runtime => "The speech engine needs Microsoft's Visual C++ runtime, which is not on this computer.",
        Faults.Model => "The model could not be read. Remove it on the Dictation page, and download it again.",
        Faults.Memory => "There was not enough free memory. Closing something large may help.",
        SpeechException.TooSlow => "It took too long, so Islet gave up. What you said was not kept.",
        SpeechException.NoProgram => "A part of Islet is missing: Islet.Dictation.exe. Installing Islet again puts it back.",
        _ => "The speech engine stopped working, twice. What you said was not kept.",
    };
}
