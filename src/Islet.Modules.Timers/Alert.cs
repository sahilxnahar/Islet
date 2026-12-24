// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.InteropServices;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Timers;

/// <summary>The sound, and whether this is a moment for one. A seam: the checks are silent.</summary>
internal interface IBell
{
    /// <summary>Whether Windows' Do Not Disturb is on.</summary>
    bool IsQuiet { get; }

    /// <param name="again">Over and over, until <see cref="Stop"/>.</param>
    void Ring(bool again);

    void Stop();
}

/// <summary>One of Windows' own alarm sounds, played by Windows on a thread of its own.</summary>
internal sealed partial class WindowsBell : IBell
{
    private const uint Async = 0x0001;
    private const uint NoDefault = 0x0002;
    private const uint Loop = 0x0008;
    private const uint Alias = 0x00010000;
    private const uint IsFile = 0x00020000;

    private bool _ringing;

    internal static string SoundFile =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", "Alarm01.wav");

    public bool IsQuiet => Quiet.IsOn();

    public void Ring(bool again)
    {
        var how = Async | (again ? Loop : 0);
        _ringing = File.Exists(SoundFile)
            ? PlaySound(SoundFile, IntPtr.Zero, how | IsFile | NoDefault)
            : PlaySound("SystemExclamation", IntPtr.Zero, how | Alias);

        if (!_ringing) Log.Write("timers: the sound could not be played");
    }

    public void Stop()
    {
        // Only a sound of our own: this call stops whatever this process is playing.
        if (_ringing) _ = PlaySound(null, IntPtr.Zero, 0);
        _ringing = false;
    }

    [LibraryImport("winmm.dll", EntryPoint = "PlaySoundW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PlaySound(string? sound, IntPtr module, uint how);
}
