// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using Islet.Dictation.Worker;

namespace Islet.Modules.Dictation.Harness;

/// <summary>
/// The code that listens, without anybody to listen to. Windows can hand a program the sound
/// that the program itself is making, through the same interface as a microphone. So the
/// harness plays a recording, too quietly to be heard, and the module's own code picks it up.
/// </summary>
internal static partial class Program
{
    private const int Quieter = 60;

    private static void Sound(string clip)
    {
        // As far as Windows lets anybody go without the microphone listening: it is opened
        // and let go again, and never started.
        using (var real = new Microphone())
        {
            var opened = Stopwatch.GetTimestamp();
            var result = real.Connect(out var client, out var capture);
            var took = Stopwatch.GetElapsedTime(opened);
            Check("the real microphone gives sound the way the model wants it (never started)", result >= 0, $"0x{result:X8} in {took.TotalMilliseconds:0} ms");
            Check("Windows keeps a second of it, if Islet is held up", Kept(client) >= Frames.SampleRate, $"{Kept(client)} samples");
            Marshal.Release(capture);
            Marshal.Release(client);
        }

        using (var own = new Microphone { Instead = (Own, 0x00020000) })
        {
            _ = own.Connect(out var client, out var capture);
            Console.WriteLine($"      of its own sound Windows keeps {Kept(client)} samples");
            Marshal.Release(capture);
            Marshal.Release(client);
        }

        var sound = Clip(clip);
        using var player = new SoundPlayer(Wave([.. sound.Select(s => (short)(s / Quieter))]));
        player.Load();

        var heard = new List<short>();
        var problem = MicrophoneProblem.None;
        _ = timeBeginPeriod(1);
        using var microphone = new Microphone { Instead = (Own, 0x00020000), Every = TimeSpan.FromMilliseconds(2) };
        microphone.Open(more =>
        {
            lock (heard) heard.AddRange(more);
        }, why => problem = why);
        Thread.Sleep(300);
        player.PlaySync();
        var closing = Stopwatch.GetTimestamp();
        microphone.Close();
        var closed = Stopwatch.GetElapsedTime(closing);
        var count = heard.Count;
        Thread.Sleep(500);
        Check("its own sound came through", problem == MicrophoneProblem.None && heard.Exists(s => s != 0), $"{problem}, {count / 16000.0:0.0} s of {sound.Length / 16000.0:0.0}");
        Check("nothing more comes once it is closed", heard.Count == count, $"closed in {closed.TotalMilliseconds:0} ms");

        // Loud again, for the engine to be tried on.
        var file = Path.Combine(Path.GetTempPath(), "islet-dictation-own-sound.wav");
        using (var to = File.Create(file)) Wave([.. heard.Select(s => (short)Math.Clamp(s * Quieter, short.MinValue, short.MaxValue))]).CopyTo(to);
        Console.WriteLine($"  {file}");
    }

    private static unsafe int Kept(IntPtr client)
    {
        uint frames;
        return ((delegate* unmanaged<IntPtr, uint*, int>)(*(void***)client)[4])(client, &frames) < 0 ? -1 : (int)frames;
    }

    private static MemoryStream Wave(short[] sound)
    {
        var stream = new MemoryStream();
        var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + (sound.Length * 2));
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(Frames.SampleRate);
        writer.Write(Frames.SampleRate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(sound.Length * 2);
        foreach (var sample in sound) writer.Write(sample);
        stream.Position = 0;
        return stream;
    }

    /// <summary>What this process plays, and nobody else.</summary>
    private static unsafe (int Result, IntPtr Client) Own()
    {
        var which = stackalloc int[3] { 1, Environment.ProcessId, 0 };
        var parameters = stackalloc byte[24];
        new Span<byte>(parameters, 24).Clear();
        *(ushort*)parameters = 65;
        *(uint*)(parameters + 8) = 12;
        *(IntPtr*)(parameters + 16) = (IntPtr)which;

        var done = new Done();
        var iid = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
        var result = ActivateAudioInterfaceAsync("VAD\\Process_Loopback", in iid, (IntPtr)parameters, done, out _);
        if (result < 0) return (result, IntPtr.Zero);
        done.Wait.WaitOne(5000);
        return (done.Result, done.Client);
    }

    [LibraryImport("winmm.dll")]
    private static partial uint timeBeginPeriod(uint milliseconds);

    [ComVisible(true)]
    private sealed class Done : ICompletionHandler, IAgileObject
    {
        internal ManualResetEvent Wait { get; } = new(false);

        internal int Result { get; private set; } = -1;

        internal IntPtr Client { get; private set; }

        public void ActivateCompleted(IAsyncOperation operation)
        {
            operation.GetActivateResult(out var result, out var client);
            (Result, Client) = (result, client);
            Wait.Set();
        }
    }

    [ComImport]
    [Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAgileObject;

    [ComImport]
    [Guid("41D949AB-9862-444A-80F6-C261334DA5EB")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICompletionHandler
    {
        void ActivateCompleted(IAsyncOperation operation);
    }

    [ComImport]
    [Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAsyncOperation
    {
        void GetActivateResult(out int result, out IntPtr client);
    }

    [DllImport("Mmdevapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int ActivateAudioInterfaceAsync(string device, in Guid iid, IntPtr parameters, ICompletionHandler handler, out IAsyncOperation operation);
}
