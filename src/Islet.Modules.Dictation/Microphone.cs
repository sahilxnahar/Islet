// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Dictation.Worker;

namespace Islet.Modules.Dictation;

internal enum MicrophoneProblem
{
    None,

    /// <summary>There is none, or none is chosen in Windows.</summary>
    Missing,

    /// <summary>Windows' privacy settings do not let apps use it.</summary>
    NotAllowed,

    /// <summary>Another program has it to itself.</summary>
    Busy,

    /// <summary>It was unplugged, or Windows would not say what is wrong.</summary>
    Failed,
}

/// <summary>Where speech comes from. The checks have one that reads a file.</summary>
internal interface IMicrophone
{
    /// <summary>Opens it. Both are called on another thread, and never after <see cref="Close"/> has returned.</summary>
    void Open(Action<short[]> heard, Action<MicrophoneProblem> failed);

    /// <summary>Hands over the last of the sound and closes it before it returns.</summary>
    void Close();
}

/// <summary>
/// The microphone that is chosen in Windows. It is open between <see cref="Open"/> and
/// <see cref="Close"/>, and at no other time. What it hears goes to one method and is
/// written nowhere.
/// </summary>
internal sealed unsafe partial class Microphone : IMicrophone, IDisposable
{
    private const int ConvertForUs = unchecked((int)0x80000000);
    private const int ConvertWell = 0x08000000;
    private const uint Silent = 2;
    private const int AccessDenied = unchecked((int)0x80070005);
    private const int NotFound = unchecked((int)0x80070490);
    private const int InUse = unchecked((int)0x8889000A);

    /// <summary>A second, in units of 100 nanoseconds. Windows keeps that much if this is held up.</summary>
    private const long Buffer = 10_000_000;

    private static readonly Guid DeviceList = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IidDeviceList = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
    private static readonly Guid IidClient = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
    private static readonly Guid IidCapture = new("C8ADBD64-E71E-48a0-A4DE-185C395CD317");

    private ManualResetEventSlim? _close;
    private Thread? _thread;

    /// <summary>
    /// The harness gives it sound that the harness itself is making, so that all the rest of
    /// this can be tried without listening to anybody.
    /// </summary>
    internal (Func<(int Result, IntPtr Client)> Client, int Flags)? Instead { get; init; }

    /// <summary>
    /// How often to collect what was heard. Windows keeps a second of a microphone, and only
    /// a hundredth of the harness's own sound.
    /// </summary>
    internal TimeSpan Every { get; init; } = TimeSpan.FromMilliseconds(40);

    public void Open(Action<short[]> heard, Action<MicrophoneProblem> failed)
    {
        Close();
        var close = _close = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            var problem = Listen(heard, close);
            if (problem != MicrophoneProblem.None && !close.IsSet) failed(problem);
        }) { IsBackground = true, Name = "Islet.Dictation.Microphone" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public void Close()
    {
        if (_thread is null) return;
        _close!.Set();
        _thread.Join();
        _close.Dispose();
        (_thread, _close) = (null, null);
    }

    public void Dispose() => Close();

    private MicrophoneProblem Listen(Action<short[]> heard, ManualResetEventSlim close)
    {
        IntPtr client = IntPtr.Zero, capture = IntPtr.Zero;
        var started = false;
        try
        {
            var result = Connect(out client, out capture);
            if (result < 0) return Why(result);

            // The moment it opens.
            result = ((delegate* unmanaged<IntPtr, int>)Method(client, 10))(client);
            if (result < 0) return Why(result);
            started = true;

            var last = false;
            while (true)
            {
                result = Collect(capture, heard);
                if (result < 0) return Why(result);
                if (last) return MicrophoneProblem.None;
                last = close.Wait(Every);
            }
        }
        finally
        {
            // The moment it closes.
            if (started) _ = ((delegate* unmanaged<IntPtr, int>)Method(client, 11))(client);
            if (capture != IntPtr.Zero) Marshal.Release(capture);
            if (client != IntPtr.Zero) Marshal.Release(client);
        }
    }

    /// <summary>Everything up to, but not including, listening. The harness goes this far with the real one.</summary>
    internal int Connect(out IntPtr client, out IntPtr capture)
    {
        (client, capture) = (IntPtr.Zero, IntPtr.Zero);
        (var result, client) = Instead?.Client() ?? OpenClient();
        if (result < 0) return result;

        // One channel at the rate the model wants. Windows does the converting.
        var format = new WaveFormat
        {
            Tag = 1, Channels = 1, SamplesPerSecond = Frames.SampleRate, BytesPerSecond = Frames.SampleRate * 2, BlockAlign = 2, BitsPerSample = 16,
        };
        result = ((delegate* unmanaged<IntPtr, int, int, long, long, WaveFormat*, IntPtr, int>)Method(client, 3))(
            client, 0, ConvertForUs | ConvertWell | (Instead?.Flags ?? 0), Buffer, 0, &format, IntPtr.Zero);
        if (result < 0) return result;

        var (iid, service) = (IidCapture, IntPtr.Zero);
        result = ((delegate* unmanaged<IntPtr, Guid*, IntPtr*, int>)Method(client, 14))(client, &iid, &service);
        capture = service;
        return result;
    }

    /// <summary>
    /// By hand, without .NET's wrappers. Windows has one list of devices for the whole
    /// program, .NET gives everybody who asks the same wrapper of it, and other parts of
    /// Islet have already asked with a declaration of their own.
    /// </summary>
    private static (int Result, IntPtr Client) OpenClient()
    {
        IntPtr devices = IntPtr.Zero, device = IntPtr.Zero, client = IntPtr.Zero;
        try
        {
            var result = CoCreateInstance(in DeviceList, IntPtr.Zero, 23, in IidDeviceList, out devices);
            if (result >= 0) result = ((delegate* unmanaged<IntPtr, int, int, IntPtr*, int>)Method(devices, 4))(devices, 1, 0, &device);
            var iid = IidClient;
            if (result >= 0) result = ((delegate* unmanaged<IntPtr, Guid*, int, IntPtr, IntPtr*, int>)Method(device, 3))(device, &iid, 23, IntPtr.Zero, &client);
            return (result, client);
        }
        finally
        {
            if (device != IntPtr.Zero) Marshal.Release(device);
            if (devices != IntPtr.Zero) Marshal.Release(devices);
        }
    }

    private static int Collect(IntPtr capture, Action<short[]> heard)
    {
        while (true)
        {
            uint size;
            var result = ((delegate* unmanaged<IntPtr, uint*, int>)Method(capture, 5))(capture, &size);
            if (result < 0 || size == 0) return result;

            short* data;
            uint flags;
            result = ((delegate* unmanaged<IntPtr, short**, uint*, uint*, ulong*, ulong*, int>)Method(capture, 3))(capture, &data, &size, &flags, null, null);
            if (result < 0) return result;

            var sound = new short[size];
            if ((flags & Silent) == 0) new ReadOnlySpan<short>(data, (int)size).CopyTo(sound);
            _ = ((delegate* unmanaged<IntPtr, uint, int>)Method(capture, 4))(capture, size);
            if (size > 0) heard(sound);
        }
    }

    private static MicrophoneProblem Why(int result) => result switch
    {
        AccessDenied => MicrophoneProblem.NotAllowed,
        NotFound => MicrophoneProblem.Missing,
        InUse => MicrophoneProblem.Busy,
        _ => MicrophoneProblem.Failed,
    };

    private static void* Method(IntPtr self, int slot) => (*(void***)self)[slot];

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public ushort Tag, Channels;
        public uint SamplesPerSecond, BytesPerSecond;
        public ushort BlockAlign, BitsPerSample, Extra;
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid kind, IntPtr outer, int context, in Guid iid, out IntPtr made);
}
