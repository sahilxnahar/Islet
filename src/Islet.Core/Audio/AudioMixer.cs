// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Islet.Core.Audio;

/// <summary>One app's audio, as the mixer sees it.</summary>
public sealed record AudioSession(
    uint ProcessId,
    string Name,
    string? IconPath,
    float Volume,
    bool Muted,
    float Peak,
    bool IsSystemSounds);

/// <summary>
/// Per-application volume, through Core Audio.
///
/// ON BOOSTING PAST 100%, which is the feature people actually want and the one
/// Windows will not give you:
///
/// ISimpleAudioVolume takes a scalar from 0.0 to 1.0 and clamps it. There is no
/// value above 1.0 to pass, so no amount of cleverness at this layer produces
/// gain. Getting louder than source needs one of:
///
///   - an APO (Audio Processing Object) in the driver's effects chain — needs a
///     driver package and an administrator install;
///   - a virtual audio device the app renders into — again a driver;
///   - per-process loopback capture (ActivateAudioInterfaceAsync with
///     VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK, Windows 10 1803 and later),
///     amplifying the captured buffer and rendering it back while muting the
///     original. No driver, but it adds latency, doubles the audio path, and
///     goes wrong in ways that are audible.
///
/// None of those belong in a first version, and all three are worse than being
/// honest. So this class does 0-100% properly and the UI says why it stops there.
/// </summary>
public static class AudioMixer
{
    private static Guid _noEvent = Guid.Empty;

    /// <summary>
    /// Every app currently holding an audio session on the default output.
    /// Expired sessions are dropped; inactive ones are kept, because an app that
    /// is merely paused should not vanish from the mixer while you are reaching
    /// for its slider.
    /// </summary>
    public static IReadOnlyList<AudioSession> Sessions()
    {
        var found = new List<AudioSession>();

        try
        {
            var enumerator = (CoreAudio.IMMDeviceEnumerator)new CoreAudio.MMDeviceEnumerator();
            if (enumerator.GetDefaultAudioEndpoint(
                    CoreAudio.DataFlow.Render, CoreAudio.Role.Multimedia, out var device) != CoreAudio.SOk)
            {
                return found;
            }

            var managerId = typeof(CoreAudio.IAudioSessionManager2).GUID;
            if (device.Activate(ref managerId, 1 /* CLSCTX_INPROC_SERVER */, IntPtr.Zero, out var raw) != CoreAudio.SOk)
                return found;

            var manager = (CoreAudio.IAudioSessionManager2)raw;
            if (manager.GetSessionEnumerator(out var sessions) != CoreAudio.SOk) return found;
            if (sessions.GetCount(out var count) != CoreAudio.SOk) return found;

            for (var i = 0; i < count; i++)
            {
                if (sessions.GetSession(i, out var session) != CoreAudio.SOk) continue;

                try
                {
                    if (session.GetState(out var state) == CoreAudio.SOk &&
                        state == CoreAudio.SessionState.Expired)
                    {
                        continue;
                    }

                    session.GetProcessId(out var pid);

                    // IsSystemSoundsSession returns S_OK for yes, S_FALSE for no —
                    // both are "success", so a plain HRESULT check would call every
                    // session the system sounds one.
                    var isSystem = session.IsSystemSoundsSession() == CoreAudio.SOk;

                    var volume = 0f;
                    var muted = false;
                    if (session is CoreAudio.ISimpleAudioVolume sv)
                    {
                        sv.GetMasterVolume(out volume);
                        sv.GetMute(out muted);
                    }

                    var peak = 0f;
                    if (session is CoreAudio.IAudioMeterInformation meter) meter.GetPeakValue(out peak);

                    string? iconPath = null;
                    try { session.GetIconPath(out iconPath); } catch (COMException) { }

                    found.Add(new AudioSession(
                        pid, FriendlyName(session, pid, isSystem), iconPath, volume, muted, peak, isSystem));
                }
                finally
                {
                    Marshal.ReleaseComObject(session);
                }
            }

            Marshal.ReleaseComObject(manager);
            Marshal.ReleaseComObject(device);
        }
        catch (COMException ex)
        {
            Log.Write($"Audio mixer could not enumerate sessions: 0x{ex.HResult:X8}");
        }
        catch (InvalidCastException ex)
        {
            Log.Write($"Audio mixer interface mismatch: {ex.Message}");
        }

        return found;
    }

    /// <summary>
    /// What to call the app. The session's own display name is usually empty for
    /// ordinary apps, so the process's window title or executable name is what
    /// people will actually recognise.
    /// </summary>
    private static string FriendlyName(CoreAudio.IAudioSessionControl2 session, uint pid, bool isSystem)
    {
        if (isSystem) return "System sounds";

        try
        {
            if (session.GetDisplayName(out var display) == CoreAudio.SOk &&
                !string.IsNullOrWhiteSpace(display) &&
                !display.StartsWith('@'))
            {
                return display;
            }
        }
        catch (COMException) { }

        try
        {
            using var process = Process.GetProcessById((int)pid);
            var described = process.MainWindowTitle;
            return string.IsNullOrWhiteSpace(described) ? process.ProcessName : process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return "Process " + pid.ToString(System.Globalization.CultureInfo.CurrentCulture);
        }
    }

    /// <summary>Sets one app's volume. <paramref name="level"/> is 0.0 to 1.0.</summary>
    public static bool SetVolume(uint processId, float level) =>
        WithSession(processId, sv =>
        {
            sv.SetMasterVolume(Math.Clamp(level, 0f, 1f), ref _noEvent);
            return true;
        });

    public static bool SetMute(uint processId, bool mute) =>
        WithSession(processId, sv =>
        {
            sv.SetMute(mute, ref _noEvent);
            return true;
        });

    private static bool WithSession(uint processId, Func<CoreAudio.ISimpleAudioVolume, bool> act)
    {
        try
        {
            var enumerator = (CoreAudio.IMMDeviceEnumerator)new CoreAudio.MMDeviceEnumerator();
            if (enumerator.GetDefaultAudioEndpoint(
                    CoreAudio.DataFlow.Render, CoreAudio.Role.Multimedia, out var device) != CoreAudio.SOk)
            {
                return false;
            }

            var managerId = typeof(CoreAudio.IAudioSessionManager2).GUID;
            if (device.Activate(ref managerId, 1, IntPtr.Zero, out var raw) != CoreAudio.SOk) return false;

            var manager = (CoreAudio.IAudioSessionManager2)raw;
            if (manager.GetSessionEnumerator(out var sessions) != CoreAudio.SOk) return false;
            if (sessions.GetCount(out var count) != CoreAudio.SOk) return false;

            for (var i = 0; i < count; i++)
            {
                if (sessions.GetSession(i, out var session) != CoreAudio.SOk) continue;

                try
                {
                    session.GetProcessId(out var pid);
                    if (pid != processId) continue;
                    if (session is CoreAudio.ISimpleAudioVolume sv) return act(sv);
                }
                finally
                {
                    Marshal.ReleaseComObject(session);
                }
            }
        }
        catch (COMException ex)
        {
            Log.Write($"Audio mixer could not reach session {processId}: 0x{ex.HResult:X8}");
        }

        return false;
    }

    // ---- the overall output device ----

    /// <summary>
    /// Whether this machine has a default output device at all.
    ///
    /// It usually does, and on the one machine this suite was developed on it
    /// always did. A server, a VM with no audio driver, an RDP session with sound
    /// redirection off, or a desktop whose only speakers were just unplugged all
    /// have none — and <see cref="MasterVolume"/> answers 0 for every one of them,
    /// which is the same answer it gives for a machine turned all the way down.
    /// A volume control that reads 0% and does nothing when dragged is the shape
    /// that gets reported as "the app is broken".
    ///
    /// Ask this before showing a master volume: 0 means something only when the
    /// answer here is true.
    /// </summary>
    public static bool HasOutput() => Endpoint() is not null;

    /// <summary>
    /// The master output level, 0 to 1 — or 0 when there is no output device.
    /// See <see cref="HasOutput"/>: those two zeroes are not the same zero.
    /// </summary>
    public static float MasterVolume()
    {
        var endpoint = Endpoint();
        if (endpoint is null) return 0;

        endpoint.GetMasterVolumeLevelScalar(out var level);
        return level;
    }

    public static void SetMasterVolume(float level) =>
        Endpoint()?.SetMasterVolumeLevelScalar(Math.Clamp(level, 0f, 1f), ref _noEvent);

    public static bool MasterMuted()
    {
        var endpoint = Endpoint();
        if (endpoint is null) return false;

        endpoint.GetMute(out var muted);
        return muted;
    }

    public static void SetMasterMute(bool mute) => Endpoint()?.SetMute(mute, ref _noEvent);

    private static CoreAudio.IAudioEndpointVolume? Endpoint()
    {
        try
        {
            var enumerator = (CoreAudio.IMMDeviceEnumerator)new CoreAudio.MMDeviceEnumerator();
            if (enumerator.GetDefaultAudioEndpoint(
                    CoreAudio.DataFlow.Render, CoreAudio.Role.Multimedia, out var device) != CoreAudio.SOk)
            {
                return null;
            }

            var id = typeof(CoreAudio.IAudioEndpointVolume).GUID;
            return device.Activate(ref id, 1, IntPtr.Zero, out var raw) == CoreAudio.SOk
                ? (CoreAudio.IAudioEndpointVolume)raw
                : null;
        }
        catch (COMException ex)
        {
            Log.Write($"Audio mixer could not reach the output device: 0x{ex.HResult:X8}");
            return null;
        }
    }
}
