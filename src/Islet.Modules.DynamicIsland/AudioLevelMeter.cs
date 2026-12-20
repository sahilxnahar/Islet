// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.DynamicIsland;

/// <summary>
/// How loud the speakers are right now, as one number between 0 and 1.
///
/// <para>
/// <b>Nothing is recorded and nothing is captured.</b> This is
/// <c>IAudioMeterInformation</c> on the default render endpoint: the audio engine
/// already computes a peak for every endpoint — it is what the moving green bar in
/// the volume mixer is — and this reads that number. There is no capture client, no
/// buffer, no sample data and no microphone anywhere in this file. A visualiser
/// that recorded what came out of the speakers in order to draw a picture would not
/// belong in this project, and this is the reason this is the API chosen rather
/// than WASAPI loopback capture, which would have given a spectrum and would have
/// meant holding the user's audio in memory.
/// </para>
///
/// <para>
/// It is one number for the whole machine, not per application. If a notification
/// chimes while music plays, the bars see the chime. That is honest: the bars say
/// how loud the speakers are, which is what they look like they say.
/// </para>
///
/// <para>
/// Measured on this machine: one <c>GetPeakValue</c> costs a median of 106 µs,
/// which is the cost of the call into the audio service rather than anything this
/// code does. At the island's 20 Hz that is 2.1 ms of CPU a second — about 0.2% of
/// one core — and it is spent only while the island is open and something is
/// actually playing. See README.md.
/// </para>
/// </summary>
internal sealed class AudioLevelMeter : IDisposable
{
    private IAudioMeterInformation? _meter;
    private bool _complained;

    /// <summary>
    /// The current peak, 0 to 1, or null when there is no meter to read.
    ///
    /// Null and zero are different answers and the caller needs both: zero means
    /// silence, null means this machine would not give a meter at all, and the bars
    /// should not be on screen pretending to be at rest.
    /// </summary>
    internal float? Read()
    {
        var meter = _meter ??= Open();
        if (meter is null) return null;

        try
        {
            if (meter.GetPeakValue(out var peak) != 0) return null;

            // A peak outside 0..1 is not something the API documents, but a wild
            // value would stretch the bars off the island rather than look wrong.
            return float.IsFinite(peak) ? Math.Clamp(peak, 0f, 1f) : 0f;
        }
        catch (COMException)
        {
            // The endpoint went away — unplugged, or the default output changed
            // under us. Drop it; the next read opens whatever is there now.
            Forget();
            return null;
        }
    }

    /// <summary>
    /// Throws away the endpoint, so the next read reopens the current default.
    ///
    /// Called when the default output device changes under a running meter. The COM
    /// object does not follow the default around and does not fail either: it goes
    /// on returning a valid zero from a device nothing is playing on, which looks
    /// exactly like silence. There is no event here to hang this on without taking
    /// a dependency on the audio module's notification client, so the window asks
    /// for it when the readings say something is wrong.
    /// </summary>
    internal void Forget()
    {
        if (_meter is not null) Marshal.FinalReleaseComObject(_meter);
        _meter = null;
    }

    public void Dispose() => Forget();

    private IAudioMeterInformation? Open()
    {
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"));
            if (type is null) return null;

            if (Activator.CreateInstance(type) is not IMMDeviceEnumerator enumerator) return null;

            try
            {
                // eRender, eConsole: the output the user hears, and the one whose
                // default moves when they plug in headphones.
                if (enumerator.GetDefaultAudioEndpoint(0, 0, out var device) != 0 || device is null)
                    return null;

                try
                {
                    var iid = typeof(IAudioMeterInformation).GUID;
                    const int ClsCtxInprocServer = 1;

                    if (device.Activate(ref iid, ClsCtxInprocServer, IntPtr.Zero, out var instance) != 0)
                        return null;

                    return instance as IAudioMeterInformation;
                }
                finally
                {
                    Marshal.FinalReleaseComObject(device);
                }
            }
            finally
            {
                Marshal.FinalReleaseComObject(enumerator);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or NotSupportedException)
        {
            // A machine with no audio endpoint at all — a server, a session with
            // audio redirected away, a driver mid-install. Said once, not once a
            // second for as long as the island is open.
            if (!_complained)
            {
                _complained = true;
                Log.Write($"island: no audio meter on this machine ({ex.GetType().Name}); the level bars stay off");
            }

            return null;
        }
    }

    // ------------------------------------------------------------------
    // The three Core Audio interfaces this needs, declared by hand.
    //
    // Islet.Core.Audio has fuller versions of the first two, but they belong to the
    // audio module and one of them is deliberately truncated — COM dispatches by
    // vtable slot, so borrowing a half-declared interface is how you end up calling
    // the wrong method and getting S_OK for it. Three interfaces and four methods
    // is cheaper than that coupling.

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        // Slot 1. Unused here, but it has to exist: dispatch is by position, so
        // deleting it would make GetDefaultAudioEndpoint call this instead.
        [PreserveSig]
        int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);

        [PreserveSig]
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? device);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object? instance);
    }

    [ComImport]
    [Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        [PreserveSig]
        int GetPeakValue(out float peak);
    }
}
