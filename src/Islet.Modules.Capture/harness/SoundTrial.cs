// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Islet.Modules.Capture.Recording;
using static Islet.Modules.Capture.Recording.MediaFoundation;

namespace Islet.Modules.Capture.Harness;

/// <summary>
/// Whether sound and picture stay together. One recording has both: faint tones really played
/// and recorded as the computer's sound, and in the place of the microphone, which is never
/// opened, tones that are made up by a device whose clock is wrong on purpose. The picture has
/// a clock in it, so every tone can be found in the film and compared.
/// </summary>
internal static class SoundTrial
{
    private const int Real = 1000, MadeUp = 3000;

    internal static int Run(string[] args)
    {
        var seconds = RecordingTrial.Number(args, 0, 30);
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        if (!IsQuiet())
        {
            Console.WriteLine("Something is playing on this computer, so nothing is recorded.");
            return 2;
        }

        var window = new ClockWindow(1920, 1080);
        window.Show();
        Drawn.Wait(1500);

        try
        {
            var plan = new RecordingPlan(new RecordingTarget(LiveTrial.Handle(window), default), RecordingTrial.Folder)
            {
                ShowPointer = false, SystemSound = true, Microphone = true,
                OpenSound = microphone => microphone ? new WrongClock(300e-6) : SoundSource.Open(false),
            };

            var own = Process.GetCurrentProcess();
            using var recorder = new Recorder(plan);
            recorder.Open();
            recorder.Begin();
            while (recorder.State != RecorderState.Recording && !recorder.IsDone) Drawn.Wait(5);

            using var tones = new Tones();
            var first = RecordingTrial.Memory(own);
            var cost = RecordingTrial.Cost(own, seconds * 1000);
            tones.Stop();
            var last = RecordingTrial.Memory(own);
            recorder.Stop();
            while (!recorder.IsDone) Drawn.Wait(10);

            var result = recorder.Result!;
            Console.WriteLine($"{result.Reason}, {result.Length.TotalSeconds:0.0} s, pictures {result.Pictures}, missed {result.Missed}, refused {result.Refused}, processor {cost:0} per cent of one core, memory {first} to {last} MB; pictures were {result.PictureAge.TotalMilliseconds:0} ms old");
            if (result.Path is null) return 1;
            Compare(result.Path, tones.Heard);
            return 0;
        }
        finally
        {
            window.Close();
            RecordingTrial.Clear();
        }
    }

    private static void Compare(string path, List<long> played)
    {
        using var film = FilmReader.Open(path);
        var length = film.Length.TotalSeconds;

        // What has to be added to the time in the film for the time on the clock.
        var early = Offset(film, 0.5);
        var late = Offset(film, length - 3);
        Console.WriteLine($"film {length:0.000} s; the clock in the picture moved {late - early:0.0} ms against the film's from beginning to end");

        var sound = ReadSound(path);
        Console.WriteLine($"sound {sound.Length / 2 / 48000.0:0.000} s");

        // Made up exactly on every whole second.
        var off = Onsets(sound, MadeUp).Select(at => (at, off: Around(at + early, 1000))).ToList();
        Report("wrong clock (300 parts in a million fast)", off, length);

        var real = Near(Loudness(sound, Real), [.. played.Select(p => (p / 10000.0) - early)]);
        Console.WriteLine($"{played.Count} tones were really played");
        Report("really played", real, length);
    }

    private static void Report(string what, List<(double At, double Off)> found, double length)
    {
        var part = Math.Max(5, length / 6) * 1000;
        var first = found.Where(f => f.At < part).Select(f => f.Off).ToList();
        var last = found.Where(f => f.At > (length * 1000) - part).Select(f => f.Off).ToList();
        if (first.Count == 0 || last.Count == 0)
        {
            Console.WriteLine($"{what}: not found");
            return;
        }

        var (a, b) = (RecordingTrial.Middle(first), RecordingTrial.Middle(last));
        Console.WriteLine($"{what}: {found.Count} tones, {a:0.0} ms at the beginning, {b:0.0} ms at the end, drift {b - a:0.0} ms; all between {found.Min(f => f.Off):0.0} and {found.Max(f => f.Off):0.0} ms");
    }

    private static double Offset(FilmReader film, double at)
    {
        film.SeekTo(TimeSpan.FromSeconds(at));
        var offsets = new List<double>();
        while (offsets.Count < 60 && film.Next() is { } next)
            if (ClockWindow.Read(next.Picture) is { } drawn) offsets.Add(drawn - next.Time.TotalMilliseconds);
        return RecordingTrial.Middle(offsets);
    }

    /// <summary>In and out over four milliseconds: a tone that begins at once is a click, which is every pitch.</summary>
    private static double Swell(double second) => 0.01 * Math.Clamp(Math.Min(second, 0.025 - second) / 0.004, 0, 1);

    private static double Around(double value, double whole)
    {
        var rest = value % whole;
        return rest > whole / 2 ? rest - whole : rest;
    }

    /// <summary>
    /// The tones that were played at known times. Somebody else's sound may be in the
    /// recording as well, so each is compared with its own neighbourhood, and the few that
    /// are drowned are left out.
    /// </summary>
    private static List<(double At, double Off)> Near(float[] loud, List<double> played)
    {
        var peaks = played.Select(Around).Where(p => p.Peak > 0).ToList();
        if (peaks.Count == 0) return [];
        var usual = RecordingTrial.Middle(peaks.Select(p => (double)p.Peak));
        return [.. peaks.Where(p => p.Peak > usual / 2 && p.Peak < usual * 2).Select(p => (p.At, p.Off))];

        (double At, double Off, float Peak) Around(double wanted)
        {
            var (from, to) = ((int)((wanted - 150) * 48), (int)((wanted + 150) * 48));
            if (from < 0 || to > loud.Length) return default;
            var peak = loud[from..to].Max();
            var i = from;
            while (loud[i] < peak / 2) i++;
            var at = (i - 48) / 48.0;
            return (at, at - wanted, peak);
        }
    }

    /// <summary>When a tone of one pitch begins, in milliseconds.</summary>
    private static List<double> Onsets(short[] sound, int pitch)
    {
        var loud = Loudness(sound, pitch);
        var most = loud.Order().ElementAt(loud.Length - (loud.Length / 2000) - 1);
        var found = new List<double>();
        for (var i = 96; i < loud.Length; i++)
        {
            if (loud[i] < most / 2) continue;
            found.Add((i - 48) / 48.0);
            i += 24000;
        }

        return found;
    }

    private static float[] Loudness(short[] sound, int pitch)
    {
        // Two milliseconds hold a whole number of waves of either pitch, so each is blind to the other.
        const int Width = 96;
        var frames = sound.Length / 2;
        var loud = new float[frames];
        double re = 0, im = 0;
        var turn = 2 * Math.PI * pitch / 48000;
        for (var i = 0; i < frames; i++)
        {
            re += sound[i * 2] * Math.Cos(turn * i);
            im += sound[i * 2] * Math.Sin(turn * i);
            if (i >= Width)
            {
                re -= sound[(i - Width) * 2] * Math.Cos(turn * (i - Width));
                im -= sound[(i - Width) * 2] * Math.Sin(turn * (i - Width));
            }

            loud[i] = (float)Math.Sqrt((re * re) + (im * im));
        }

        return loud;
    }

    private static short[] ReadSound(string path)
    {
        Check(MFStartup(MediaFoundation.Version, Lite));
        Check(MFCreateAttributes(out var settings, 1));
        Check(MFCreateSourceReaderFromURL(path, settings, out var reader));
        const uint FirstSound = 0xFFFFFFFD;
        reader.SetStreamSelection(AllStreams, false);
        reader.SetStreamSelection(FirstSound, true);
        Check(MFCreateMediaType(out var type));
        type.SetGuid(in MajorType, in Audio);
        type.SetGuid(in Subtype, in Pcm);
        type.SetUInt32(in BitsPerSample, 16);
        Check(reader.SetCurrentMediaType(FirstSound, IntPtr.Zero, type));

        var all = new List<short>();
        while (true)
        {
            Check(reader.ReadSample(FirstSound, 0, out _, out var flags, out var time, out var sample));
            if (sample is not null)
            {
                sample.ConvertToContiguousBuffer(out var buffer);
                buffer.Lock(out var data, out _, out var length);
                var part = new short[length / 2];
                Marshal.Copy(data, part, 0, part.Length);
                buffer.Unlock();
                Release(buffer);
                Release(sample);

                // Where it says it belongs, and not simply after the last.
                var at = (int)Math.Round(time * 48000 / 1e7) * 2;
                while (all.Count < at) all.Add(0);
                all.AddRange(part);
            }

            if ((flags & EndOfStream) != 0) break;
        }

        Release(reader);
        _ = MFShutdown();
        return [.. all];
    }

    private static bool IsQuiet()
    {
        using var source = SoundSource.Open(false);
        if (source is null) return false;
        var loud = false;
        for (var i = 0; i < 20; i++)
        {
            Drawn.Wait(50);
            source.Collect((_, sound) =>
            {
                foreach (var value in sound) loud |= Math.Abs(value) > 0.0005f;
            });
        }

        return !loud;
    }

    /// <summary>
    /// A tone every two seconds, about as loud as a watch, in one long stream of silence, so
    /// that Windows can be asked exactly when each was heard.
    /// </summary>
    private sealed class Tones : IDisposable
    {
        private const int Every = 96000, Long = 1200, Room = 48000;

        private readonly SoundSource.IAudioClient _client;
        private readonly object _render, _clock;
        private readonly IntPtr _write, _time;
        private readonly DispatcherTimer _more = new(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(200) };
        private readonly Queue<long> _coming = [];
        private readonly ulong _rate;
        private long _written;

        internal Tones()
        {
            Check(SoundSource.OpenClient(0, out var client));
            _client = (SoundSource.IAudioClient)client!;
            var format = new SoundSource.WaveFormat { Tag = 3, Channels = 2, SamplesPerSecond = 48000, BytesPerSecond = 384000, BlockAlign = 8, BitsPerSample = 32 };
            Check(_client.Initialize(0, unchecked((int)0x88000000), 10_000_000, 0, in format, IntPtr.Zero));
            Check(_client.GetService(new Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), out _render));
            Check(_client.GetService(new Guid("CD63314F-3FBA-4a1b-812C-EF96358728E7"), out _clock));
            _write = Marshal.GetIUnknownForObject(_render);
            _time = Marshal.GetIUnknownForObject(_clock);
            Check(Marshal.QueryInterface(_write, new Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), out _write));
            Check(Marshal.QueryInterface(_time, new Guid("CD63314F-3FBA-4a1b-812C-EF96358728E7"), out _time));
            Check(GraphicsDevice.Method<FrequencyFn>(_time, 3)(_time, out _rate));
            Fill();
            Check(_client.Start());
            _more.Tick += (_, _) => Fill();
            _more.Start();
        }

        /// <summary>By the performance counter.</summary>
        internal List<long> Heard { get; } = [];

        private void Fill()
        {
            Check(GraphicsDevice.Method<PositionFn>(_time, 4)(_time, out var position, out var when));
            var at = position / (double)_rate * 48000;
            while (_coming.TryPeek(out var next) && next <= at)
            {
                Heard.Add((long)((long)when - ((at - next) / 48000 * 1e7)));
                _coming.Dequeue();
            }

            Check(_client.GetCurrentPadding(out var full));
            var frames = Room - (int)full - 2400;
            if (frames <= 0) return;
            Check(GraphicsDevice.Method<GetFn>(_write, 3)(_write, (uint)frames, out var data));
            var sound = new float[frames * 2];
            for (var i = 0; i < frames; i++)
            {
                var into = (int)((_written + i) % Every) - 48000;
                if (into == 0) _coming.Enqueue(_written + i);
                if (into is >= 0 and < Long) sound[i * 2] = sound[(i * 2) + 1] = (float)(Swell(into / 48000.0) * Math.Sin(2 * Math.PI * Real * into / 48000.0));
            }

            Marshal.Copy(sound, 0, data, sound.Length);
            Check(GraphicsDevice.Method<ReleaseFn>(_write, 4)(_write, (uint)frames, 0));
            _written += frames;
        }

        internal void Stop()
        {
            if (!_more.IsEnabled) return;
            _more.Stop();
            Fill();
            _ = _client.Stop();
        }

        public void Dispose()
        {
            Stop();
            Marshal.Release(_write);
            Marshal.Release(_time);
            Release(_render);
            Release(_clock);
            Release(_client);
        }

        private delegate int FrequencyFn(IntPtr self, out ulong rate);

        private delegate int PositionFn(IntPtr self, out ulong position, out ulong when);

        private delegate int GetFn(IntPtr self, uint frames, out IntPtr data);

        private delegate int ReleaseFn(IntPtr self, uint frames, uint flags);
    }

    /// <summary>Samples that come faster than they say, as they do from a real device, only worse.</summary>
    private sealed class WrongClock(double fast) : ISoundSource
    {
        private readonly long _began = Recorder.Now;
        private long _made;

        public void Collect(SoundTaker take)
        {
            const int Packet = 480;
            var rate = 48000 * (1 + fast);
            while (_began + ((_made + Packet) / rate * 1e7) < Recorder.Now)
            {
                var sound = new float[Packet * 2];
                for (var i = 0; i < Packet; i++)
                {
                    var second = ((_began / 1e7) + ((_made + i) / rate)) % 1;
                    if (second < 0.025) sound[i * 2] = sound[(i * 2) + 1] = (float)(Swell(second) * Math.Sin(2 * Math.PI * MadeUp * second));
                }

                take(_began + (long)(_made / rate * 1e7), sound);
                _made += Packet;
            }
        }

        public void Dispose()
        {
        }
    }
}
