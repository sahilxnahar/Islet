// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Islet.Core.Audio;

/// <summary>
/// One running application that currently holds an audio session.
/// </summary>
/// <param name="ProcessId">
/// The process. Useful for talking to Windows right now and worthless for
/// remembering anything: it is reused within minutes of the process exiting.
/// </param>
/// <param name="EndpointId">The output the session is attached to.</param>
/// <param name="Executable">
/// The full path to the program, which is the only stable name an application
/// has. Null when the process cannot be opened — a protected or higher-integrity
/// process, typically. Those are exactly the processes Windows also refuses to
/// let us route, so a null here and a refusal later are the same fact arriving
/// twice.
/// </param>
/// <param name="Name">Something to put on a row. The process name, not a window title.</param>
public sealed record AudioAppSession(
    uint ProcessId,
    string EndpointId,
    string? Executable,
    string Name);

public static partial class AudioEndpoints
{
    /// <summary>
    /// Every application holding an audio session, across <b>every</b> active
    /// output — not just the default one.
    ///
    /// <para><b>Why not <see cref="AudioMixer.Sessions"/>.</b> The mixer asks the
    /// default endpoint for its sessions, which is right for a volume mixer: the
    /// sliders people want are the ones for what they can hear. It is wrong here,
    /// and wrong in a way that would have been hard to find. The moment an
    /// application is routed to another device its session moves to that device,
    /// so it disappears from the default endpoint's list — and a feature whose
    /// whole job is routing applications away from the default would lose sight
    /// of every application it had already moved. It could set a route and never
    /// clear one.</para>
    ///
    /// <para>The COM interfaces are the ones <see cref="CoreAudio"/> already
    /// declares for the mixer. This walks more devices with them; it does not
    /// declare a second set.</para>
    ///
    /// <para>Expired sessions are dropped and the system-sounds session is
    /// skipped, because neither is an application anybody can pair with a device.
    /// Inactive ones are kept: a paused media player is still the program you
    /// want to send to the speakers.</para>
    /// </summary>
    public static IReadOnlyList<AudioAppSession> AppSessions()
    {
        var found = new List<AudioAppSession>();

        try
        {
            var enumerator = Enumerator();
            if (enumerator is null) return found;

            if (enumerator.EnumAudioEndpoints(
                    CoreAudio.DataFlow.Render, DeviceStateActive, out var collection) != CoreAudio.SOk ||
                collection is null)
            {
                return found;
            }

            try
            {
                if (collection.GetCount(out var count) != CoreAudio.SOk) return found;

                for (var i = 0; i < count; i++)
                {
                    if (collection.Item(i, out var device) != CoreAudio.SOk || device is null) continue;

                    try
                    {
                        if (device.GetId(out var endpointId) != CoreAudio.SOk ||
                            string.IsNullOrEmpty(endpointId))
                        {
                            continue;
                        }

                        Collect(device, endpointId, found);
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
        catch (COMException ex)
        {
            Log.Write($"audio: could not list application sessions: 0x{ex.HResult:X8}");
        }
        catch (InvalidCastException ex)
        {
            Log.Write($"audio: session interface mismatch: {ex.Message}");
        }

        return found;
    }

    private static void Collect(CoreAudio.IMMDevice device, string endpointId, List<AudioAppSession> into)
    {
        var managerId = typeof(CoreAudio.IAudioSessionManager2).GUID;
        if (device.Activate(ref managerId, ClsCtxInprocServer, IntPtr.Zero, out var raw) != CoreAudio.SOk)
            return;

        if (raw is not CoreAudio.IAudioSessionManager2 manager) return;

        try
        {
            if (manager.GetSessionEnumerator(out var sessions) != CoreAudio.SOk || sessions is null) return;

            try
            {
                if (sessions.GetCount(out var count) != CoreAudio.SOk) return;

                for (var i = 0; i < count; i++)
                {
                    if (sessions.GetSession(i, out var session) != CoreAudio.SOk || session is null) continue;

                    try
                    {
                        if (session.GetState(out var state) == CoreAudio.SOk &&
                            state == CoreAudio.SessionState.Expired)
                        {
                            continue;
                        }

                        // S_FALSE is "no" and is also success, so a plain HRESULT
                        // check would call every session the system sounds one.
                        if (session.IsSystemSoundsSession() == CoreAudio.SOk) continue;

                        if (session.GetProcessId(out var pid) != CoreAudio.SOk || pid == 0) continue;

                        into.Add(new AudioAppSession(pid, endpointId, PathOf(pid), NameOf(pid)));
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(session);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(sessions);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(manager);
        }
    }

    /// <summary>
    /// The executable behind a process id, or null when we are not allowed to
    /// look. An elevated or protected process refuses, and so does a process that
    /// has exited between being listed and being asked.
    /// </summary>
    private static string? PathOf(uint pid)
    {
        try
        {
            using var process = Process.GetProcessById((int)pid);
            var path = process.MainModule?.FileName;
            return string.IsNullOrWhiteSpace(path) ? null : path;
        }
        catch (Exception ex) when (
            ex is ArgumentException or InvalidOperationException or
                System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return null;
        }
    }

    private static string NameOf(uint pid)
    {
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return "Process " + pid.ToString(CultureInfo.CurrentCulture);
        }
    }
}
