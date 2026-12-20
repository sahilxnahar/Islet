// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Runtime.InteropServices;

namespace Islet.Core.Audio;

/// <summary>Why the watcher is telling us something.</summary>
public enum AudioChange
{
    /// <summary>A device appeared, or came back from unplugged or disabled.</summary>
    Arrived = 0,

    /// <summary>A device went away, was unplugged or was disabled.</summary>
    Left = 1,

    /// <summary>
    /// The default changed and the set of devices did not. Somebody — the user in
    /// the Sound flyout, another program, or us — picked a different one.
    /// </summary>
    DefaultChanged = 2,
}

/// <summary>What happened, as the watcher saw it.</summary>
/// <param name="Change">Arrived, left, or only the default moved.</param>
/// <param name="DeviceId">The device it happened to. Null when Windows did not say.</param>
/// <param name="Direction">Output or input.</param>
/// <param name="At">
/// When the callback ran, from <see cref="System.Diagnostics.Stopwatch.GetTimestamp"/>.
/// Carried because the duck wants to know how long it had, and a timestamp taken
/// later in the queue would be measuring the queue.
/// </param>
public sealed record AudioDeviceEvent(
    AudioChange Change,
    string? DeviceId,
    AudioDirection Direction,
    long At);

/// <summary>
/// Tells you when sound devices come and go.
///
/// <para><b>Why not poll.</b> A timer that lists the devices every second finds
/// an unplug up to a second after it happened, which is far too late to do
/// anything about the sound that is already coming out of the speakers, and it
/// costs a COM round trip a second for ever. <c>IMMNotificationClient</c> is
/// pushed from the audio engine the moment the endpoint changes state.</para>
///
/// <para><b>The thread rule.</b> Windows calls the client on an engine thread and
/// waits for it to return. Doing real work there stalls the audio engine, and
/// the engine's own graph change is in flight at that moment. So the callbacks
/// here do one thing: stamp the time and hand the event to a queue. Everything
/// else — listing devices, switching, touching a window — happens on the pump
/// thread afterwards. The timestamp is taken in the callback so that work done
/// later cannot be mistaken for latency Windows caused.</para>
/// </summary>
public sealed class AudioDeviceWatcher : IDisposable
{
    private const int DeviceStateActive = 0x1;

    private readonly Client _client;
    private readonly Lock _gate = new();
    private AudioEndpoints.IMMDeviceEnumeratorFull? _enumerator;
    private bool _registered;

    /// <summary>
    /// Raised for every change. Runs on a thread pool thread, never the caller's
    /// and never the audio engine's — marshal to the UI yourself.
    /// </summary>
    public event EventHandler<AudioDeviceEvent>? Changed;

    public AudioDeviceWatcher() => _client = new Client(this);

    /// <summary>True once Windows has accepted the registration.</summary>
    public bool IsWatching
    {
        get { lock (_gate) return _registered; }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_registered) return;

            _enumerator = AudioEndpoints.Enumerator();
            if (_enumerator is null) return;

            var hr = _enumerator.RegisterEndpointNotificationCallback(_client);
            if (hr != CoreAudio.SOk)
            {
                Log.Write($"audio: could not watch for device changes: 0x{hr:X8}");
                Marshal.ReleaseComObject(_enumerator);
                _enumerator = null;
                return;
            }

            _registered = true;
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (!_registered || _enumerator is null) return;

            try
            {
                _enumerator.UnregisterEndpointNotificationCallback(_client);
            }
            catch (COMException ex)
            {
                Log.Write($"audio: unregistering the device watcher failed: 0x{ex.HResult:X8}");
            }

            Marshal.ReleaseComObject(_enumerator);
            _enumerator = null;
            _registered = false;
        }
    }

    public void Dispose()
    {
        Stop();
        GC.SuppressFinalize(this);
    }

    private void Raise(AudioDeviceEvent change)
    {
        var handler = Changed;
        if (handler is null) return;

        // Off the engine's thread before anything else happens. Queueing costs a
        // few microseconds; doing the work here costs the audio engine a stall at
        // the exact moment it is rebuilding its graph.
        ThreadPool.UnsafeQueueUserWorkItem(
            static state =>
            {
                try
                {
                    state.Handler(state.Sender, state.Change);
                }
                catch (Exception ex)
                {
                    // A throwing handler on a pool thread takes the process with it,
                    // and this one is reached from a COM callback, which makes the
                    // stack unhelpful. Swallow and say so.
                    Log.Write($"audio: a device-change handler threw: {ex}");
                }
            },
            (Handler: handler, Sender: (object)this, Change: change),
            preferLocal: false);
    }

    private static AudioDirection DirectionOf(CoreAudio.DataFlow flow) =>
        flow == CoreAudio.DataFlow.Capture ? AudioDirection.Input : AudioDirection.Output;

    /// <summary>
    /// Works out which way a device points when Windows tells us only its id —
    /// <c>OnDeviceStateChanged</c> and friends do not say. An id that no longer
    /// resolves is reported as an output, because that is the direction with
    /// something to do about it.
    /// </summary>
    private AudioDirection DirectionOf(string deviceId)
    {
        try
        {
            AudioEndpoints.IMMDeviceEnumeratorFull? enumerator;
            lock (_gate) enumerator = _enumerator;
            if (enumerator is null) return AudioDirection.Output;

            foreach (var direction in (ReadOnlySpan<AudioDirection>)[AudioDirection.Output, AudioDirection.Input])
            {
                var flow = direction == AudioDirection.Output
                    ? CoreAudio.DataFlow.Render
                    : CoreAudio.DataFlow.Capture;

                if (enumerator.EnumAudioEndpoints(flow, 0xF /* every state */, out var collection) != CoreAudio.SOk ||
                    collection is null)
                {
                    continue;
                }

                try
                {
                    if (collection.GetCount(out var count) != CoreAudio.SOk) continue;

                    for (var i = 0; i < count; i++)
                    {
                        if (collection.Item(i, out var device) != CoreAudio.SOk || device is null) continue;

                        try
                        {
                            if (device.GetId(out var id) == CoreAudio.SOk &&
                                string.Equals(id, deviceId, StringComparison.OrdinalIgnoreCase))
                            {
                                return direction;
                            }
                        }
                        finally
                        {
                            Marshal.ReleaseComObject(device);
                        }
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(collection);
                }
            }
        }
        catch (COMException)
        {
            // The device is already gone. Treat it as an output; see the summary.
        }

        return AudioDirection.Output;
    }

    /// <summary>
    /// The COM side, kept as a private class so that nothing outside can hold a
    /// reference Windows also holds — an over-released callback object is a
    /// crash inside the audio engine with no stack of ours in it.
    /// </summary>
    private sealed class Client(AudioDeviceWatcher owner) : AudioEndpoints.IMMNotificationClient
    {
        public int OnDeviceStateChanged(string deviceId, int newState)
        {
            var at = System.Diagnostics.Stopwatch.GetTimestamp();

            // ACTIVE is the only state sound can come out of. Everything else —
            // unplugged, disabled, not present — is the device leaving, and all
            // three happen when somebody pulls a jack out, depending on the driver.
            var change = (newState & DeviceStateActive) != 0 ? AudioChange.Arrived : AudioChange.Left;
            owner.Raise(new AudioDeviceEvent(change, deviceId, owner.DirectionOf(deviceId), at));
            return CoreAudio.SOk;
        }

        public int OnDeviceAdded(string deviceId)
        {
            var at = System.Diagnostics.Stopwatch.GetTimestamp();
            owner.Raise(new AudioDeviceEvent(AudioChange.Arrived, deviceId, owner.DirectionOf(deviceId), at));
            return CoreAudio.SOk;
        }

        public int OnDeviceRemoved(string deviceId)
        {
            var at = System.Diagnostics.Stopwatch.GetTimestamp();
            owner.Raise(new AudioDeviceEvent(AudioChange.Left, deviceId, owner.DirectionOf(deviceId), at));
            return CoreAudio.SOk;
        }

        public int OnDefaultDeviceChanged(CoreAudio.DataFlow flow, CoreAudio.Role role, string? defaultDeviceId)
        {
            var at = System.Diagnostics.Stopwatch.GetTimestamp();

            // Windows raises this once per role. Acting three times on one switch
            // would switch three times; Console is the role the Sound flyout sets
            // and the one worth listening to.
            if (role != CoreAudio.Role.Console) return CoreAudio.SOk;

            owner.Raise(new AudioDeviceEvent(
                AudioChange.DefaultChanged, defaultDeviceId, DirectionOf(flow), at));

            return CoreAudio.SOk;
        }

        public int OnPropertyValueChanged(string deviceId, AudioEndpoints.PropertyKey key) => CoreAudio.SOk;
    }

    /// <summary>
    /// Milliseconds between two <see cref="System.Diagnostics.Stopwatch"/> stamps,
    /// for the latency the duck reports.
    /// </summary>
    public static double MillisecondsSince(long timestamp)
    {
        var ticks = System.Diagnostics.Stopwatch.GetTimestamp() - timestamp;
        return ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
    }

    /// <summary>A line for the log: what the watcher is currently doing.</summary>
    public string Summary() => string.Create(
        CultureInfo.InvariantCulture,
        $"device watcher {(IsWatching ? "registered" : "not registered")}");
}
