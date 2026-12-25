// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using Islet.Core;
using Islet.Dictation.Worker;

namespace Islet.Modules.Dictation.Tests;

internal sealed class PretendSpeaker : ISpeech
{
    private TaskCompletionSource<string>? _answer;

    internal string Text { get; set; } = "The quick brown fox";

    internal string? Fault { get; set; }

    /// <summary>Holds the answer back until it is let go.</summary>
    internal bool Slow { get; set; }

    internal int Begun { get; private set; }

    internal int Heard { get; private set; }

    internal int Cancelled { get; private set; }

    internal string? Language { get; private set; }

    public void Begin(string language) => (Begun, Heard, Language) = (Begun + 1, 0, language);

    public void Hear(short[] sound) => Heard += sound.Length;

    public Task<string> EndAsync()
    {
        _answer = new TaskCompletionSource<string>();
        if (!Slow) Answer();
        return _answer.Task;
    }

    internal void Answer()
    {
        if (Fault is null) _answer!.TrySetResult(Text);
        else _answer!.TrySetException(new SpeechException(Fault));
    }

    public void Cancel() => Cancelled++;

    public void Dispose()
    {
    }
}

/// <summary>It hears nobody. It also remembers whether it was ever open when nothing said so.</summary>
internal sealed class PretendMicrophone : IMicrophone
{
    private Action<short[]>? _heard;
    private Action<MicrophoneProblem>? _failed;

    internal Func<bool> IsShown { get; set; } = static () => true;

    internal bool IsOpen { get; private set; }

    internal bool WasHidden { get; private set; }

    internal int Opened { get; private set; }

    public void Open(Action<short[]> heard, Action<MicrophoneProblem> failed)
    {
        (_heard, _failed, IsOpen) = (heard, failed, true);
        Opened++;
        WasHidden |= !IsShown();
    }

    public void Close() => IsOpen = false;

    internal void Say(double seconds, short loud = 3000)
    {
        if (!IsOpen) return;
        var sound = new short[(int)(seconds * Frames.SampleRate)];
        Array.Fill(sound, loud);
        _heard!(sound);
    }

    internal void Fail(MicrophoneProblem problem) => _failed!(problem);
}

internal sealed class PretendDesk : IDesk
{
    internal static readonly Target Window = new(100, 1, 2);

    internal Target? Front { get; set; } = Window;

    internal bool Password { get; set; }

    internal Delivery Answer { get; set; } = Delivery.Typed;

    internal bool KeyIsDown { get; set; }

    internal TaskCompletionSource<Delivery>? Typing { get; set; }

    internal List<(Target Target, string Text)> Typed { get; } = [];

    internal List<string> Copied { get; } = [];

    internal CancellationToken Stop { get; private set; }

    public Target? InFront() => Front;

    public Target? From(IntPtr window) => new Target(window, 7, 8);

    public Task<bool> IsPasswordAsync(Target target) => Task.FromResult(Password);

    public Task<Delivery> TypeAsync(Target target, string text, CancellationToken stop)
    {
        Stop = stop;
        if (Answer == Delivery.Typed) Typed.Add((target, text));
        return Typing?.Task ?? Task.FromResult(Answer);
    }

    public bool IsDown(uint key) => KeyIsDown;

    public bool Copy(string text)
    {
        Copied.Add(text);
        return true;
    }
}

/// <summary>A dictation with everything around it pretended, on one thread.</summary>
internal sealed class Rig
{
    private readonly Queue<Action> _posted = new();

    internal Rig()
    {
        Dictation = new Dictation(Speech, Microphone, Desk, Options, action =>
        {
            lock (_posted) _posted.Enqueue(action);
        }) { Now = () => Time };
        Microphone.IsShown = () => Dictation.Stage == Stage.Listening;
    }

    internal PretendSpeaker Speech { get; } = new();

    internal PretendMicrophone Microphone { get; } = new();

    internal PretendDesk Desk { get; } = new();

    internal DictationOptions Options { get; } = new();

    internal Dictation Dictation { get; }

    internal TimeSpan Time { get; private set; } = TimeSpan.FromHours(3);

    internal Stage Stage => Dictation.Stage;

    /// <summary>Everything that was waiting for its turn on the thread.</summary>
    internal Rig Settle()
    {
        while (true)
        {
            Action next;
            lock (_posted)
            {
                if (_posted.Count == 0) return this;
                next = _posted.Dequeue();
            }

            next();
        }
    }

    internal Rig Pass(double seconds)
    {
        Time += TimeSpan.FromSeconds(seconds);
        Dictation.Tick();
        return Settle();
    }

    /// <summary>Pressed, three seconds of speech, and pressed again.</summary>
    internal Rig Dictate()
    {
        Dictation.Press();
        Settle();
        Microphone.Say(3);
        Pass(3);
        Dictation.Press();
        return Settle();
    }
}

internal static partial class Checks
{
    private static void FlowChecks()
    {
        Console.WriteLine("From the shortcut to the text");

        var rig = new Rig();
        Check("to begin with nothing is open and nothing is running", !rig.Microphone.IsOpen && rig.Speech.Begun == 0 && !rig.Dictation.NeedsTick);
        rig.Dictation.Press();
        rig.Settle();
        Check("pressed, it listens, and says so before the microphone opens", rig.Stage == Stage.Listening && rig.Microphone is { IsOpen: true, WasHidden: false });
        Check("and the model is loaded meanwhile", rig.Speech.Begun == 1);
        rig.Microphone.Say(3);
        rig.Pass(3);
        Check("the bar moves", rig.Dictation.Level is > 0.2 and < 1);
        rig.Desk.Front = new Target(999, 9, 9);
        rig.Dictation.Press();
        Check("pressed again, the microphone closes before anything else happens", !rig.Microphone.IsOpen && rig.Speech.Heard == 48000);
        rig.Settle();
        Check("the text goes into the window that was in front at the beginning, with a space after it",
            rig.Desk.Typed.SequenceEqual([(PretendDesk.Window, "The quick brown fox ")]) && rig.Stage == Stage.Idle);
        rig.Options.SpaceAfter = false;
        rig.Options.Language = "hi-IN";
        rig.Speech.Text = "एक\nदो";
        rig.Dictate();
        Check("without the space for whoever does not want it, in the language that was chosen, and never with a new line",
            rig.Desk.Typed[^1].Text == "एक दो" && rig.Speech.Language == "hi-IN");
        rig.Dictation.Press(new Target(55, 5, 5));
        rig.Settle();
        rig.Microphone.Say(1);
        rig.Dictation.Finish();
        rig.Settle();
        Check("started from the palette, it goes to the window from before the palette", rig.Desk.Typed[^1].Target.Window == 55);

        rig = new Rig { Desk = { KeyIsDown = true } };
        rig.Dictation.Press(key: 0x44);
        rig.Settle().Microphone.Say(1);
        rig.Pass(1);
        Check("held, it goes on listening", rig.Stage == Stage.Listening);
        rig.Desk.KeyIsDown = false;
        rig.Pass(0.05);
        Check("let go, it finishes", rig.Stage == Stage.Idle && rig.Desk.Typed.Count == 1);

        rig = new Rig { Desk = { KeyIsDown = true } };
        rig.Dictation.Press(key: 0x44);
        rig.Pass(0.1);
        rig.Desk.KeyIsDown = false;
        rig.Pass(0.1).Pass(2);
        Check("only tapped, it goes on listening after the key is up", rig is { Stage: Stage.Listening, Microphone.IsOpen: true });
        rig.Microphone.Say(1);
        rig.Dictation.Press(key: 0x44);
        rig.Settle();
        Check("until it is tapped again", rig.Stage == Stage.Idle && rig.Desk.Typed.Count == 1);

        rig = new Rig();
        rig.Dictation.Press();
        rig.Microphone.Say(1);
        rig.Pass(299);
        Check("after nearly five minutes it still listens", rig.Stage == Stage.Listening);
        rig.Pass(2);
        Check("after five the microphone closes by itself, and what was said is typed", rig is { Stage: Stage.Idle, Microphone.IsOpen: false } && rig.Desk.Typed.Count == 1);

        rig = new Rig { Speech = { Slow = true } };
        rig.Dictate();
        rig.Dictation.Press();
        Check("pressed while it is thinking, nothing happens", rig is { Stage: Stage.Working, Microphone: { IsOpen: false, Opened: 1 } });
        rig.Speech.Answer();
        for (var i = 0; i < 1000 && rig.Desk.Typed.Count == 0; i++)
        {
            Thread.Sleep(5);
            rig.Settle();
        }

        Check("and the text still arrives", rig.Desk.Typed.Count == 1);
    }

    private static void EndingChecks()
    {
        Console.WriteLine("When it does not go to plan");

        var rig = new Rig();
        rig.Dictation.Press();
        rig.Microphone.Say(2);
        rig.Dictation.Cancel();
        rig.Settle();
        Check("Escape while speaking closes the microphone and forgets everything",
            rig is { Stage: Stage.Idle, Microphone.IsOpen: false, Speech.Cancelled: > 0, Dictation.Text: "" } && rig.Desk.Typed.Count == 0);

        rig = new Rig { Speech = { Slow = true } };
        rig.Dictate();
        rig.Dictation.Cancel();
        rig.Speech.Answer();
        Thread.Sleep(30);
        rig.Settle();
        Check("Escape while it is thinking: the text that comes after is not typed", rig is { Stage: Stage.Idle, Dictation.Text: "" } && rig.Desk.Typed.Count == 0);

        rig = new Rig { Desk = { Typing = new TaskCompletionSource<Delivery>() } };
        rig.Dictate();
        rig.Dictation.Cancel();
        Check("Escape while it is typing stops the typing", rig.Desk.Stop.IsCancellationRequested && rig.Stage == Stage.Idle);

        rig = new Rig { Desk = { Password = true } };
        rig.Dictation.Press();
        rig.Microphone.Say(1);
        rig.Settle();
        Check("in a password box it stops listening", rig is { Stage: Stage.Trouble, Microphone.IsOpen: false, Speech.Cancelled: > 0 } && rig.Dictation.Message.Contains("password", StringComparison.Ordinal));
        rig = new Rig { Desk = { Answer = Delivery.Password } };
        rig.Dictate();
        Check("moved to a password box since, nothing is typed and nothing is kept", rig is { Stage: Stage.Trouble, Dictation.Text: "" } && rig.Desk.Typed.Count == 0);

        foreach (var (answer, says) in new[]
        {
            (Delivery.Gone, "has closed"), (Delivery.NotInFront, "brought back"), (Delivery.Administrator, "administrator"), (Delivery.Interrupted, "only the beginning"),
        })
        {
            rig = new Rig { Desk = { Answer = answer } };
            rig.Dictate();
            Check($"{answer}: the text is kept, and it says why", rig is { Stage: Stage.Kept, Dictation.Text: "The quick brown fox" } && rig.Dictation.Message.Contains(says, StringComparison.Ordinal), rig.Dictation.Message);
        }

        rig = new Rig { Desk = { Front = null } };
        rig.Dictate();
        Check("with nowhere to type, the text is kept too", rig.Stage == Stage.Kept && rig.Desk.Typed.Count == 0 && rig.Dictation.CopyLast() && rig.Desk.Copied.Single() == "The quick brown fox");
        rig.Dictation.Dismiss();
        Check("the window closes, and the text can still be copied", rig.Stage == Stage.Idle && rig.Dictation.CopyLast());
        rig.Pass(599);
        Check("for nearly ten minutes", rig.Dictation is { Text.Length: > 0, NeedsTick: true });
        rig.Pass(2);
        Check("and then it is forgotten, and nothing is waiting any more", rig.Dictation is { Text: "", NeedsTick: false } && !rig.Dictation.CopyLast());

        rig = new Rig { Desk = { Answer = Delivery.Gone } };
        rig.Dictate();
        rig.Pass(601);
        Check("a kept text that nobody answers is forgotten with its window", rig is { Stage: Stage.Idle, Dictation.Text: "" });

        rig = new Rig();
        rig.Dictation.Press();
        rig.Microphone.Say(0.2);
        rig.Dictation.Finish();
        Check("too short to be a word: nothing is made of it", rig is { Stage: Stage.Trouble, Microphone.IsOpen: false } && rig.Desk.Typed.Count == 0);
        rig.Pass(11);
        Check("and the notice goes by itself", rig is { Stage: Stage.Idle, Dictation.NeedsTick: false });
        rig = new Rig();
        rig.Dictation.Press();
        rig.Microphone.Say(3, 2);
        rig.Dictation.Finish();
        Check("a muted microphone is said to be muted", rig.Stage == Stage.Trouble && rig.Dictation.Message.Contains("muted", StringComparison.Ordinal));
        rig = new Rig { Speech = { Text = "  " } };
        rig.Dictate();
        Check("no words: nothing is typed", rig.Stage == Stage.Trouble && rig.Desk.Typed.Count == 0 && rig.Dictation.Message == "No words were heard.");

        foreach (var problem in Enum.GetValues<MicrophoneProblem>().Where(p => p != MicrophoneProblem.None))
        {
            rig = new Rig();
            rig.Dictation.Press();
            rig.Microphone.Fail(problem);
            rig.Settle();
            Check($"microphone {problem}: it is closed, and the reason is shown", rig is { Stage: Stage.Trouble, Microphone.IsOpen: false } && rig.Dictation.Message.Length > 20);
        }

        rig = new Rig();
        rig.Dictation.Press();
        rig.Microphone.Say(4);
        rig.Microphone.Fail(MicrophoneProblem.Failed);
        rig.Settle();
        Check("unplugged after four seconds, those four are typed", rig.Desk.Typed.Count == 1 && !rig.Microphone.IsOpen);

        rig = new Rig();
        rig.Dictation.Press();
        rig.Dictation.Cancel();
        rig.Dictation.Press();
        var before = rig.Stage;
        rig.Microphone.Fail(MicrophoneProblem.Failed);
        rig.Dictation.Cancel();
        rig.Dictation.Press();
        rig.Settle();
        Check("what the last one had to say does not disturb this one", before == Stage.Listening && rig is { Stage: Stage.Listening, Microphone.IsOpen: true });
        rig.Dictation.Dispose();
        Check("switching it off in the middle closes the microphone", rig is { Stage: Stage.Idle, Microphone.IsOpen: false });

        foreach (var fault in new[] { Faults.Files, Faults.Runtime, Faults.Model, Faults.Memory, Faults.Engine, SpeechException.Crashed, SpeechException.TooSlow, SpeechException.NoProgram })
        {
            rig = new Rig { Speech = { Fault = fault } };
            rig.Dictate();
            Check($"engine, \"{fault}\": it says so in words", rig is { Stage: Stage.Trouble, Dictation.Text: "" } && rig.Dictation.Message.Length > 30 && !rig.Dictation.Message.Contains($"\"{fault}\"", StringComparison.Ordinal));
        }
    }
}
