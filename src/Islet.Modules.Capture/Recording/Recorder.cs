// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.Capture.Recording;

internal enum RecordingQuality
{
    Small = 0,
    Balanced = 1,
    High = 2,
}

internal enum StopReason
{
    Asked = 0,
    DiskNearlyFull,
    SourceGone,
    Locked,
    Sleeping,
    Leaving,
    Failed,
}

internal sealed record RecordingPlan(RecordingTarget Target, string Folder)
{
    internal int Fps { get; init; } = 30;

    internal bool ShowPointer { get; init; } = true;

    internal RecordingQuality Quality { get; init; } = RecordingQuality.Balanced;

    internal bool SystemSound { get; init; }

    internal bool Microphone { get; init; }

    internal bool AllowHardware { get; init; } = true;

    /// <summary>For the checks, which fill a disk by saying so.</summary>
    internal Func<string, long?> SpaceLeft { get; init; } = RecordingFile.SpaceLeft;

    /// <summary>For the checks, which make their own sound.</summary>
    internal Func<bool, ISoundSource?> OpenSound { get; init; } = SoundSource.Open;
}

/// <param name="Path">Null when nothing was recorded.</param>
/// <param name="Reason">Why it ended.</param>
internal sealed record RecordingResult(string? Path, StopReason Reason, TimeSpan Length)
{
    internal long Pictures { get; init; }

    /// <summary>Left out because this thread did not get its turn in time.</summary>
    internal long Missed { get; init; }

    /// <summary>Left out because the encoder was behind.</summary>
    internal long Refused { get; init; }

    internal int Changes { get; init; }

    internal bool UsedHardware { get; init; }

    /// <summary>How long before it was put in the film a picture was on the screen, usually.</summary>
    internal TimeSpan PictureAge { get; init; }

    /// <summary>How far, in samples, the first sound was from its place at the end.</summary>
    internal double SoundLate { get; init; }
}

internal enum RecorderState
{
    Opening = 0,

    /// <summary>Everything is open but the sound, and nothing is recorded yet.</summary>
    Ready,
    Recording,
    Saving,
    Done,
}

/// <summary>
/// One recording, on a thread of its own, from the first picture to the file being closed.
///
/// One thread does all of it in turn: takes the newest picture, collects the sound, hands
/// both to the encoder and waits until the next is due. So nothing in here is shared, and
/// when the thread ends everything it opened is closed, the microphone included.
/// </summary>
internal sealed class Recorder : IDisposable
{
    /// <summary>Enough to close the file, and for Windows to go on working.</summary>
    internal const long LeastSpace = 500L << 20;

    /// <summary>There has to be this much to begin.</summary>
    internal const long SpaceToBegin = 1L << 30;

    /// <summary>
    /// Sound is written this far behind the picture. A packet comes a few hundredths of a
    /// second after it was heard, and later when the computer is busy.
    /// </summary>
    private const long SoundMargin = RecordingClock.Second / 4;

    private readonly RecordingPlan _plan;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _done = new(false);
    private readonly ManualResetEventSlim _go = new(false);

    private volatile RecorderState _state;
    private volatile bool _stop;
    private volatile bool _pause;
    private volatile bool _hurry;
    private int _reason;
    private long _film;

    internal Recorder(RecordingPlan plan)
    {
        _plan = plan;
        _thread = new Thread(Run) { IsBackground = false, Name = "Islet recording", Priority = ThreadPriority.AboveNormal };
        _thread.SetApartmentState(ApartmentState.MTA);
    }

    /// <summary>On the recording's own thread, once, when the file is closed.</summary>
    internal event Action<RecordingResult>? Finished;

    /// <summary>What was asked for and could not be had. On the recording's own thread.</summary>
    internal event Action<string>? WentWithout;

    internal RecordingResult? Result { get; private set; }

    internal TimeSpan Length => TimeSpan.FromTicks(Interlocked.Read(ref _film));

    internal bool IsPaused => _pause;

    internal RecorderState State => _state;

    internal bool IsDone => _done.IsSet;

    /// <summary>
    /// Opens the source and the encoder, which can take the graphics card two seconds. That
    /// is as long as most of a countdown, so it is done during one.
    /// </summary>
    internal void Open() => _thread.Start();

    /// <summary>Begins to record, as soon as everything is open.</summary>
    internal void Begin() => _go.Set();

    internal void Pause() => _pause = true;

    internal void Resume() => _pause = false;

    /// <summary>Returns at once. The first reason given is the one that is kept.</summary>
    internal void Stop(StopReason reason = StopReason.Asked)
    {
        if (!_stop) Interlocked.CompareExchange(ref _reason, (int)reason, (int)StopReason.Asked);
        if (reason is StopReason.Leaving or StopReason.Sleeping) _hurry = true;
        _stop = true;
        _go.Set();
    }

    internal bool Wait(int milliseconds) => _done.Wait(milliseconds);

    /// <summary>The performance counter, in the units pictures and sound are stamped with.</summary>
    internal static long Now => (long)(Stopwatch.GetTimestamp() * (RecordingClock.Second / (double)Stopwatch.Frequency));

    private void Run()
    {
        var path = RecordingFile.NewPath(_plan.Folder, DateTime.Now);
        var unfinished = path + RecordingFile.Unfinished;
        var result = new RecordingResult(null, StopReason.Failed, TimeSpan.Zero);
        _state = RecorderState.Opening;

        Listen(true);
        try
        {
            result = Record(unfinished);
        }
        catch (Exception ex)
        {
            // Whatever it was, what has been written so far can be played.
            Log.Write($"capture: the recording failed ({ex.GetType().Name} 0x{ex.HResult:X8})");
            result = result with { Length = Length };
        }
        finally
        {
            Listen(false);
        }

        _state = RecorderState.Saving;
        try
        {
            if (Length > TimeSpan.Zero) result = result with { Path = RecordingFile.Finish(unfinished, path, () => _hurry, result.Pictures) };
            else RecordingFile.Discard(unfinished);
        }
        catch (Exception ex)
        {
            // There is nobody above this to catch it, and Islet would go with it.
            Log.Write($"capture: a recording could not be given its name ({ex.GetType().Name})");
        }

        Result = result;
        _state = RecorderState.Done;
        _done.Set();
        Finished?.Invoke(result);
    }

    private RecordingResult Record(string path)
    {
        MediaFoundation.Check(MediaFoundation.MFStartup(MediaFoundation.Version, MediaFoundation.Lite));
        try
        {
            using var device = GraphicsDevice.Create() ?? throw new InvalidOperationException("no graphics device");
            using var source = ScreenSource.Open(device, _plan.Target, _plan.ShowPointer) ?? throw new InvalidOperationException("nothing to record");

            // The first picture comes when Windows next draws, which it does for a new capture.
            for (var tries = 0; !source.Refresh(); tries++)
            {
                if (_stop) return new RecordingResult(null, (StopReason)_reason, TimeSpan.Zero);
                if (source.IsGone || tries > 300) throw new InvalidOperationException("no picture came");
                Thread.Sleep(10);
            }

            Directory.CreateDirectory(_plan.Folder);
            var format = FilmFormat.For(source.Width, source.Height, _plan.Fps, _plan.Quality, _plan.SystemSound || _plan.Microphone);
            using var writer = Mp4Writer.Open(path, format, device, _plan.AllowHardware);

            _state = RecorderState.Ready;
            _go.Wait();
            if (_stop) return new RecordingResult(null, (StopReason)_reason, TimeSpan.Zero);

            // Nobody has been taking them, so the ones that are waiting are old and there has
            // been no room for a new one.
            source.Refresh();
            var old = source.Arrived;
            for (var tries = 0; source.Arrived == old && tries < 5; tries++)
            {
                Thread.Sleep(10);
                source.Refresh();
            }

            // Last, so that the microphone is open while it is being recorded and not before.
            using var system = _plan.SystemSound ? OpenSound(false) : null;
            using var microphone = _plan.Microphone ? OpenSound(true) : null;
            _state = RecorderState.Recording;
            return Loop(source, writer, [.. ((ISoundSource?[])[system, microphone]).OfType<ISoundSource>()]);
        }
        finally
        {
            _ = MediaFoundation.MFShutdown();
        }
    }

    private ISoundSource? OpenSound(bool microphone)
    {
        var source = _plan.OpenSound(microphone);
        if (source is null)
        {
            WentWithout?.Invoke(microphone
                ? "The microphone could not be opened, so it is not in the recording. Windows' privacy settings may be keeping it from desktop apps."
                : "The computer's sound could not be opened, so it is not in the recording.");
        }

        return source;
    }

    private RecordingResult Loop(ScreenSource source, Mp4Writer writer, ISoundSource[] sounds)
    {
        using var timer = new PreciseTimer();
        var began = Now;
        var clock = new RecordingClock(began, _plan.Fps);
        var tracks = Array.ConvertAll(sounds, _ => new SoundTimeline());
        var mixer = new SoundMixer(tracks, writer);
        long refused = 0, pictures = 0, age = 0, looked = began, asked = began, resumed = began;
        var reason = StopReason.Asked;

        while (true)
        {
            timer.Until(clock.IsPaused ? Now + (RecordingClock.Second / 20) : Math.Min(clock.Due, Now + (RecordingClock.Second / 10)));
            var now = Now;

            if (_pause != clock.IsPaused)
            {
                // What was heard up to here belongs to the part before the pause.
                if (_pause)
                {
                    Collect();
                    clock.Pause(now);
                }
                else
                {
                    Discard();
                    clock.Resume(now);
                    resumed = now;
                }
            }

            if (clock.IsPaused) Discard();
            else Collect();

            if (now - looked > RecordingClock.Second)
            {
                looked = now;
                if (_plan.SpaceLeft(_plan.Folder) < LeastSpace) (reason, _stop) = (StopReason.DiskNearlyFull, true);
            }

            if (now - asked > RecordingClock.Second / 5)
            {
                asked = now;
                if (source.IsGone) (reason, _stop) = (StopReason.SourceGone, true);
            }

            if (_stop) break;

            if (clock.Take(now) is not { } picture) continue;

            var arrived = source.Arrived;
            source.Refresh();
            if (source.Arrived > arrived) age += (now - source.Shown.Ticks - age) / 16;
            if (writer.WritePicture(clock.TimeOf(picture), source)) pictures++;
            else refused++;

            Interlocked.Exchange(ref _film, clock.TimeOf(clock.Next));
            mixer.WriteUpTo(clock.Film(now) - SoundMargin);
        }

        mixer.WriteUpTo(clock.TimeOf(clock.Next));
        writer.Finish();

        return new RecordingResult(null, reason == StopReason.Asked ? (StopReason)_reason : reason, Length)
        {
            Pictures = pictures, Missed = clock.Missed, Refused = refused, Changes = source.Arrived, UsedHardware = writer.UsesHardware, PictureAge = TimeSpan.FromTicks(age),
            SoundLate = tracks.Length > 0 ? tracks[0].Late : 0,
        };

        void Collect()
        {
            for (var i = 0; i < sounds.Length; i++)
            {
                var track = tracks[i];
                sounds[i].Collect((time, sound) =>
                {
                    if (time >= resumed - (RecordingClock.Second / 50)) track.Add(clock.Film(time) * (double)Mp4Writer.SoundRate / RecordingClock.Second, sound);
                });
            }
        }

        void Discard()
        {
            foreach (var sound in sounds) sound.Collect(static (_, _) => { });
        }
    }

    // ---- the computer going away ----

    /// <summary>From this thread, which has no message loop, so that they arrive on Windows' own and not on the UI's.</summary>
    private void Listen(bool on)
    {
        if (on)
        {
            SystemEvents.SessionSwitch += OnSession;
            SystemEvents.PowerModeChanged += OnPower;
            SystemEvents.SessionEnding += OnEnding;
        }
        else
        {
            SystemEvents.SessionSwitch -= OnSession;
            SystemEvents.PowerModeChanged -= OnPower;
            SystemEvents.SessionEnding -= OnEnding;
        }
    }

    internal void OnSession(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect or SessionSwitchReason.SessionLogoff)
            Stop(StopReason.Locked);
    }

    /// <summary>Windows gives about two seconds before it sleeps whether anybody is ready or not.</summary>
    internal void OnPower(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Suspend) return;
        Stop(StopReason.Sleeping);
        if (Thread.CurrentThread != _thread) Wait(1800);
    }

    internal void OnEnding(object sender, SessionEndingEventArgs e)
    {
        Stop(StopReason.Leaving);
        if (Thread.CurrentThread != _thread) Wait(3000);
    }

    /// <summary>
    /// Stops it and waits until the file is closed. The two signals are left to the collector:
    /// Windows may be saying at this very moment that the computer is going to sleep.
    /// </summary>
    public void Dispose()
    {
        Stop(StopReason.Leaving);
        if (!_thread.ThreadState.HasFlag(System.Threading.ThreadState.Unstarted)) Wait(15000);
    }

    private sealed class SoundMixer(SoundTimeline[] tracks, Mp4Writer writer)
    {
        private const int Block = Mp4Writer.SoundRate / 50;

        private readonly float[] _mix = new float[Block * 2];
        private readonly short[] _out = new short[Block * 2];
        private long _at;

        internal void WriteUpTo(long film)
        {
            if (tracks.Length == 0) return;
            var end = film * Mp4Writer.SoundRate / RecordingClock.Second;

            while (_at + Block <= end)
            {
                Array.Clear(_mix);
                foreach (var track in tracks) track.MixInto(_at, _mix);
                SoundTimeline.ToSixteenBit(_mix, _out);
                writer.WriteSound(_at * RecordingClock.Second / Mp4Writer.SoundRate, _out, Block);
                _at += Block;
            }
        }
    }

    /// <summary>Sleep is only good to the nearest sixty-fourth of a second.</summary>
    private sealed class PreciseTimer : IDisposable
    {
        private readonly IntPtr _handle;

        internal PreciseTimer()
        {
            _handle = NativeMethods.CreateWaitableTimer(IntPtr.Zero, IntPtr.Zero, 2, 0x1F0003);
            if (_handle == IntPtr.Zero) _handle = NativeMethods.CreateWaitableTimer(IntPtr.Zero, IntPtr.Zero, 0, 0x1F0003);
        }

        internal void Until(long moment)
        {
            var wait = moment - Now;
            if (wait <= 0) return;
            if (_handle != IntPtr.Zero && NativeMethods.SetWaitableTimer(_handle, -wait, 0, IntPtr.Zero, IntPtr.Zero, false))
                _ = NativeMethods.WaitForSingleObject(_handle, 1000);
            else
                Thread.Sleep((int)(wait / 10_000));
        }

        public void Dispose()
        {
            if (_handle != IntPtr.Zero) NativeMethods.CloseHandle(_handle);
        }
    }
}
