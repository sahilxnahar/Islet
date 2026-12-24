// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Core;
using Islet.Core.Audio;

namespace Islet.Modules.Capture.Recording;

/// <summary>Where sound comes from. The checks have one that makes it up.</summary>
internal interface ISoundSource : IDisposable
{
    /// <summary>
    /// Hands over everything that has come since last time: when it was taken, in units of
    /// 100 nanoseconds by the performance counter, and the samples, left and right in turn at 48 kHz.
    /// </summary>
    void Collect(SoundTaker take);
}

internal delegate void SoundTaker(long time, ReadOnlySpan<float> sound);

/// <summary>
/// What the speakers are playing, or what the microphone hears.
///
/// The microphone is opened by making one of these and closed by disposing of it, and one is
/// only ever made for a recording that asked for it.
/// </summary>
internal sealed partial class SoundSource : ISoundSource
{
    private const int Loopback = 0x00020000;
    private const int ConvertForUs = unchecked((int)0x80000000);
    private const int ConvertWell = 0x08000000;
    private const int Silent = 2;

    /// <summary>Kept by Windows until it is collected, so a busy moment loses nothing.</summary>
    private const long Buffer = 10_000_000;

    private static readonly Guid DeviceList = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IidDeviceList = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
    private static readonly Guid IidClient = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
    private static readonly Guid IidCapture = new("C8ADBD64-E71E-48a0-A4DE-185C395CD317");

    private readonly bool _microphone;
    private IAudioClient? _client;
    private IAudioCaptureClient? _capture;
    private string? _device;
    private long _lookedAt;
    private float[] _sound = [];

    private SoundSource(bool microphone) => _microphone = microphone;

    /// <summary>Null, with the reason in the log, when there is no such device or Windows will not allow it.</summary>
    internal static SoundSource? Open(bool microphone)
    {
        var source = new SoundSource(microphone);
        if (source.Connect()) return source;
        source.Dispose();
        return null;
    }

    private bool Connect()
    {
        var direction = _microphone ? AudioDirection.Input : AudioDirection.Output;
        _device = AudioEndpoints.DefaultId(direction);
        if (_device is null) return Refused("there is none", 0);

        object? client = null, capture = null;
        try
        {
            var result = OpenClient(_microphone ? 1 : 0, out client);
            if (result < 0 || client is null) return Refused("it could not be opened", result);

            var format = new WaveFormat
            {
                Tag = 3, Channels = 2, SamplesPerSecond = Mp4Writer.SoundRate, BytesPerSecond = Mp4Writer.SoundRate * 8, BlockAlign = 8, BitsPerSample = 32,
            };
            var flags = ConvertForUs | ConvertWell | (_microphone ? 0 : Loopback);
            result = ((IAudioClient)client).Initialize(0, flags, Buffer, 0, in format, IntPtr.Zero);
            if (result < 0) return Refused("it would not start", result);

            result = ((IAudioClient)client).GetService(in IidCapture, out capture);
            if (result < 0) return Refused("it would not be listened to", result);

            result = ((IAudioClient)client).Start();
            if (result < 0) return Refused("it would not start", result);

            (_client, _capture) = ((IAudioClient)client, (IAudioCaptureClient)capture);
            client = capture = null;
            return true;
        }
        finally
        {
            MediaFoundation.Release(capture);
            MediaFoundation.Release(client);
        }
    }

    /// <summary>
    /// By hand up to the client. Windows has one list of devices for the whole program, .NET
    /// gives everybody who asks the same wrapper of it, and the rest of Islet has already
    /// asked. A second declaration of it here would get that one and could not use it.
    /// </summary>
    internal static int OpenClient(int direction, out object? client)
    {
        client = null;
        IntPtr devices = IntPtr.Zero, device = IntPtr.Zero, made = IntPtr.Zero;
        try
        {
            var result = CoCreateInstance(in DeviceList, IntPtr.Zero, 23, in IidDeviceList, out devices);
            if (result >= 0) result = GraphicsDevice.Method<DefaultDeviceFn>(devices, 4)(devices, direction, 0, out device);
            if (result >= 0) result = GraphicsDevice.Method<ActivateFn>(device, 3)(device, in IidClient, 23, IntPtr.Zero, out made);
            if (result >= 0) client = Marshal.GetObjectForIUnknown(made);
            return result;
        }
        finally
        {
            foreach (var pointer in (IntPtr[])[made, device, devices])
            {
                if (pointer != IntPtr.Zero) Marshal.Release(pointer);
            }
        }
    }

    private bool Refused(string why, int result)
    {
        Log.Write($"capture: {(_microphone ? "the microphone" : "the sound of the computer")} is not recorded: {why} (0x{result:X8})");
        return false;
    }

    public void Collect(SoundTaker take)
    {
        // Headphones were plugged in, or taken out. Asked once a second, while recording.
        var now = Environment.TickCount64;
        if (now - _lookedAt > 1000)
        {
            _lookedAt = now;
            if (_capture is null || AudioEndpoints.DefaultId(_microphone ? AudioDirection.Input : AudioDirection.Output) != _device)
            {
                Disconnect();
                Connect();
            }
        }

        while (_capture is not null)
        {
            var (data, flags, time) = (IntPtr.Zero, 0u, 0L);
            var result = _capture.GetNextPacketSize(out var size);
            if (result >= 0 && size == 0) return;
            if (result >= 0) result = _capture.GetBuffer(out data, out size, out flags, out _, out time);

            if (result < 0)
            {
                // The device has gone. The next look finds the one that took its place.
                Disconnect();
                return;
            }

            var length = (int)size * 2;
            if (_sound.Length < length) _sound = new float[length];
            if ((flags & Silent) != 0) Array.Clear(_sound, 0, length);
            else Marshal.Copy(data, _sound, 0, length);
            _ = _capture.ReleaseBuffer(size);

            take(time, _sound.AsSpan(0, length));
        }
    }

    private void Disconnect()
    {
        _ = _client?.Stop();
        MediaFoundation.Release(_capture);
        MediaFoundation.Release(_client);
        (_client, _capture) = (null, null);
    }

    public void Dispose() => Disconnect();

    // ---- Windows' part ----

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    internal struct WaveFormat
    {
        public ushort Tag, Channels;
        public uint SamplesPerSecond, BytesPerSecond;
        public ushort BlockAlign, BitsPerSample, Extra;
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid kind, IntPtr outer, int context, in Guid iid, out IntPtr made);

    private delegate int DefaultDeviceFn(IntPtr self, int direction, int role, out IntPtr device);

    private delegate int ActivateFn(IntPtr self, in Guid iid, int context, IntPtr parameters, out IntPtr made);

    [ComImport]
    [Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioClient
    {
        [PreserveSig]
        int Initialize(int mode, int flags, long buffer, long period, in WaveFormat format, IntPtr session);

        [PreserveSig]
        int GetBufferSize(out uint frames);

        [PreserveSig]
        int GetStreamLatency(out long latency);

        [PreserveSig]
        int GetCurrentPadding(out uint frames);

        [PreserveSig]
        int IsFormatSupported(int mode, in WaveFormat format, out IntPtr closest);

        [PreserveSig]
        int GetMixFormat(out IntPtr format);

        [PreserveSig]
        int GetDevicePeriod(out long usual, out long least);

        [PreserveSig]
        int Start();

        [PreserveSig]
        int Stop();

        [PreserveSig]
        int Reset();

        [PreserveSig]
        int SetEventHandle(IntPtr handle);

        [PreserveSig]
        int GetService(in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport]
    [Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioCaptureClient
    {
        [PreserveSig]
        int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong position, out long time);

        [PreserveSig]
        int ReleaseBuffer(uint frames);

        [PreserveSig]
        int GetNextPacketSize(out uint frames);
    }
}
