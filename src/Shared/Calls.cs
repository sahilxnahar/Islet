// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Core;
using Islet.Core.Audio;

namespace Islet.Shared;

/// <param name="Process">Of the program, or of a part of it that does its sound.</param>
/// <param name="Key">Its file name, or null when Windows does not say.</param>
internal readonly record struct Sounding(uint Process, string? Key);

/// <summary>
/// Whether somebody is on a call, by which programs listen to a microphone and which play
/// something at this moment. Neither what is heard nor who it was is kept.
///
/// Windows also has a list in the registry, which its own microphone symbol went by. It is empty
/// on the newest Windows, so this asks the sound system itself. Focus guard and Eye breaks both
/// need to know, and link this file.
/// </summary>
internal static partial class Calls
{
    /// <summary>
    /// The program in front listening is enough. Another one has to play something as well, as the
    /// far end of a call does: dictation listens too, and is no call.
    /// </summary>
    internal static bool IsCall(IReadOnlyList<Sounding> listening, IReadOnlyList<Sounding> playing, string front) =>
        listening.Any(l => l.Process != Environment.ProcessId &&
                           (l.Key == front || playing.Any(p => p.Process == l.Process || (p.Key is not null && p.Key == l.Key))));

    internal static bool IsOn(string front, Func<uint, string?> keyOf)
    {
        // Mostly nobody is listening, and then the rest is not asked.
        var listening = Active(CoreAudio.DataFlow.Capture, keyOf);
        return listening.Count > 0 && IsCall(listening, Active(CoreAudio.DataFlow.Render, keyOf), front);
    }

    internal static List<Sounding> Listening(Func<uint, string?> keyOf) => Active(CoreAudio.DataFlow.Capture, keyOf);

    private static List<Sounding> Active(CoreAudio.DataFlow flow, Func<uint, string?> keyOf)
    {
        const int plugged = 1;
        var found = new List<Sounding>();
        object? enumerator = null;
        try
        {
            enumerator = new CoreAudio.MMDeviceEnumerator();
            if (((CoreAudio.IMMDeviceEnumerator)enumerator).EnumAudioEndpoints(flow, plugged, out var pointer) != CoreAudio.SOk || pointer == IntPtr.Zero) return found;
            var devices = (IDevices)Marshal.GetObjectForIUnknown(pointer);
            Marshal.Release(pointer);
            try
            {
                if (devices.GetCount(out var count) != CoreAudio.SOk) return found;
                for (var i = 0u; i < count; i++)
                {
                    if (devices.Item(i, out var device) != CoreAudio.SOk) continue;
                    try
                    {
                        Collect(device, found, keyOf);
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(device);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(devices);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // No sound system, or one that is starting again. Then nobody is on a call here either.
            Log.Write($"sound: could not ask who is using the microphone ({ex.GetType().Name})");
        }
        finally
        {
            if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
        }

        return found;
    }

    private static void Collect(CoreAudio.IMMDevice device, List<Sounding> into, Func<uint, string?> keyOf)
    {
        const int inThisProcess = 1;
        var id = typeof(CoreAudio.IAudioSessionManager2).GUID;
        if (device.Activate(ref id, inThisProcess, IntPtr.Zero, out var raw) != CoreAudio.SOk || raw is not CoreAudio.IAudioSessionManager2 manager) return;
        try
        {
            if (manager.GetSessionEnumerator(out var sessions) != CoreAudio.SOk) return;
            try
            {
                if (sessions.GetCount(out var count) != CoreAudio.SOk) return;
                for (var i = 0; i < count; i++)
                {
                    if (sessions.GetSession(i, out var session) != CoreAudio.SOk) continue;
                    try
                    {
                        if (session.GetState(out var state) == CoreAudio.SOk && state == CoreAudio.SessionState.Active &&
                            session.GetProcessId(out var process) >= 0 && process != 0) into.Add(new Sounding(process, keyOf(process)));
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
            Marshal.ReleaseComObject(raw);
        }
    }

    [ComImport]
    [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevices
    {
        [PreserveSig]
        int GetCount(out uint count);

        [PreserveSig]
        int Item(uint index, out CoreAudio.IMMDevice device);
    }
}
