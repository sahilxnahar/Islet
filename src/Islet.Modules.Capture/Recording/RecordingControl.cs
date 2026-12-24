// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Capture.Recording;

/// <summary>
/// One recording from the moment its area is known: the countdown, the bar, the ring and the
/// recorder behind them. Everything is on the user interface's thread but the recorder.
/// Between recordings it holds nothing.
/// </summary>
internal sealed class RecordingControl : IDisposable
{
    private readonly CaptureOptions _options;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;

    private Recorder? _recorder;
    private RecordingBar? _bar;
    private RecordingRing? _ring;
    private Countdown? _countdown;
    private DispatcherTimer? _tick;
    private string? _warning;

    internal RecordingControl(CaptureOptions options) => _options = options;

    /// <summary>From the countdown until the file is closed.</summary>
    internal bool IsBusy => _recorder is not null;

    internal bool IsPaused => _recorder is { IsPaused: true };

    internal RecordingBar? Bar => _bar;

    /// <summary>Asks where to save. Replaced by the checks, which open no dialogs.</summary>
    internal Func<Window?, string?> PickFolder { get; set; } = owner => Capturer.AskForFolder(owner, "Where screen recordings are saved");

    /// <summary>Changes the plan before it is begun. For the checks.</summary>
    internal Func<RecordingPlan, RecordingPlan> Adjust { get; set; } = static plan => plan;

    /// <summary>Where it goes. Asked for before anything is chosen, because afterwards is too late.</summary>
    internal bool HasFolder()
    {
        if (_options.RecordingFolder.Length > 0 && Directory.Exists(_options.RecordingFolder)) return HasRoom();
        if (PickFolder(null) is not { } chosen) return false;

        _options.RecordingFolder = chosen;
        _options.Save();
        return HasRoom();
    }

    private bool HasRoom()
    {
        if (RecordingFile.SpaceLeft(_options.RecordingFolder) is not { } left || left >= Recorder.SpaceToBegin) return true;
        Notice.Show("There is too little room to record.", "The disk with the recordings folder has less than 1 GB free.");
        return false;
    }

    internal void Begin(RecordingTarget target, string? warning = null)
    {
        if (IsBusy) return;

        _warning = warning;
        var plan = Adjust(new RecordingPlan(target, _options.RecordingFolder)
        {
            Fps = _options.RecordingRate, Quality = _options.RecordingQuality, ShowPointer = _options.RecordingPointer,
            SystemSound = _options.RecordingSound, Microphone = _options.RecordingMicrophone,
        });

        var recorder = _recorder = new Recorder(plan);
        recorder.WentWithout += why => _dispatcher.BeginInvoke(() => OnWentWithout(recorder, why));
        recorder.Finished += result => _dispatcher.BeginInvoke(() => OnFinished(recorder, result));
        recorder.Open();

        var screen = ScreenSource.ScreenOf(target.Area);
        if (_options.RecordingCountdown)
        {
            _countdown = new Countdown(screen, 3, Go, "Recording");
            LeftOut.Of(_countdown);
            _countdown.Closed += (_, _) =>
            {
                // Closed early, by a click on it.
                if (_countdown is not { IsOver: false }) return;
                _countdown = null;
                Stop();
            };
            _countdown.Show();
            ShowRing(screen, target);
        }
        else
        {
            ShowRing(screen, target);
            Go();
        }

        void Go()
        {
            _countdown = null;
            _bar = new RecordingBar(screen, target.Area, TogglePause, () => Stop());
            _bar.SaySound(Heard(plan));
            _bar.Show();

            _tick = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(250) };
            _tick.Tick += (_, _) => ShowNow();
            _tick.Start();
            recorder.Begin();
        }
    }

    private void ShowRing(ScreenInfo? screen, RecordingTarget target)
    {
        if (screen is null || target.Window != IntPtr.Zero || target.Area == screen.Bounds) return;
        _ring = new RecordingRing(screen, target.Area.Within(screen.Bounds));
        _ring.Show();
    }

    internal static string Heard(RecordingPlan plan) => (plan.SystemSound, plan.Microphone) switch
    {
        (true, true) => "With the computer's sound and the microphone",
        (true, false) => "With the computer's sound",
        (false, true) => "With the microphone",
        _ => string.Empty,
    };

    private void ShowNow()
    {
        if (_recorder is { } recorder) _bar?.Show(recorder.State, recorder.IsPaused, recorder.Length);
    }

    internal void TogglePause()
    {
        if (_recorder is not { State: RecorderState.Recording } recorder) return;
        if (recorder.IsPaused) recorder.Resume();
        else recorder.Pause();
        ShowNow();
    }

    /// <summary>Returns at once. What there is to say comes when the file is closed.</summary>
    internal void Stop()
    {
        if (_recorder is null) return;

        var countdown = _countdown;
        _countdown = null;
        countdown?.Close();
        _recorder.Stop();
        ShowNow();
    }

    private void OnWentWithout(Recorder recorder, string why)
    {
        if (recorder == _recorder) _bar?.SaySound(why);
    }

    private void OnFinished(Recorder recorder, RecordingResult result)
    {
        if (recorder != _recorder) return;
        Clear();
        Say(result);
    }

    private void Clear()
    {
        _tick?.Stop();
        _countdown?.Close();
        _bar?.Close();
        _ring?.Close();
        _recorder?.Dispose();
        (_tick, _countdown, _bar, _ring, _recorder) = (null, null, null, null, null);
        Tidy.Soon();
    }

    private void Say(RecordingResult result)
    {
        var words = Words(result);
        if (words is null) return;

        var detail = words.Value.Detail;
        if (_warning is not null && result.Path is not null) detail = $"{detail} {_warning}".Trim();

        // Somebody who pressed Stop is looking. Somebody who did not may be in another room.
        var stay = result.Reason != StopReason.Asked;
        if (result.Path is not { } path) Notice.Show(words.Value.Text, detail, stay);
        else Notice.Show(words.Value.Text, detail, stay, ("Trim or GIF", () => EditWindow.Open(path)), ("Show in folder", () => Capturer.ShowInFolder(path)));
    }

    /// <summary>Null when there is nothing to say: it was called off before it began.</summary>
    internal static (string Text, string? Detail)? Words(RecordingResult result)
    {
        if (result.Path is null)
        {
            return result.Reason == StopReason.Failed
                ? ("It could not be recorded.", "Windows would not hand over the picture, or there was no encoder for it. The log has the number it gave.")
                : null;
        }

        var what = $"{Path.GetFileName(result.Path)}, {RecordingBar.Clock(result.Length)}.";
        return result.Reason switch
        {
            StopReason.Asked => ("Recording saved", what),
            StopReason.DiskNearlyFull => ("Recording stopped: the disk is nearly full", "It is saved up to there. " + what),
            StopReason.SourceGone => ("Recording stopped: the window or screen has gone", "It is saved up to there. " + what),
            StopReason.Locked => ("Recording stopped when the screen was locked", "It is saved up to there. " + what),
            StopReason.Sleeping => ("Recording stopped when the computer went to sleep", "It is saved up to there. " + what),
            StopReason.Leaving => ("Recording saved", what),
            _ => ("Recording stopped: something went wrong", "What was recorded until then is saved. " + what),
        };
    }

    /// <summary>Islet is closing, or the module was switched off. Waits until the file is whole.</summary>
    public void Dispose()
    {
        if (_recorder is not { } recorder) return;
        recorder.Stop(StopReason.Leaving);
        if (!recorder.Wait(8000)) Log.Write("capture: a recording was still being closed when Islet left. It is put right at the next start.");
        Clear();
    }
}
