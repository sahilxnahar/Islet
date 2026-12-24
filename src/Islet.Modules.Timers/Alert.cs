// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.InteropServices;
using Islet.Core;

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

/// <summary>
/// Whether Do Not Disturb is on, whoever switched it on: the person, a schedule, a game, or
/// Islet's own focus timer.
///
/// The two questions the Dynamic Island asks, in the same order and for the reasons given in
/// its <c>QuietMoment</c>, which is internal there. Through raw interfaces because the
/// friendly ones are 24 MB.
/// </summary>
internal static partial class Quiet
{
    internal static bool IsOn() => (InForce() ?? Chosen()) is true;

    /// <summary>What is in force. Windows 11 22H2 and later.</summary>
    internal static bool? InForce()
    {
        const string manager = "Windows.UI.Notifications.ToastNotificationManager";

        if (WindowsCreateString(manager, manager.Length, out var name) != 0) return null;

        IntPtr factory = IntPtr.Zero, user = IntPtr.Zero, modes = IntPtr.Zero;
        try
        {
            var statics = new Guid("d6f5f569-d40d-407c-8989-88cab42cfd14");
            if (RoGetActivationFactory(name, ref statics, out factory) != 0) return null;

            // Slot 6 is the first method after IInspectable's six, on both of these.
            if (Method<GetPointer>(factory, 6)(factory, out user) != 0 || user == IntPtr.Zero) return null;

            var forUser3 = new Guid("3efcb176-6cc1-56dc-973b-251f7aacb1c5");
            if (Marshal.QueryInterface(user, in forUser3, out modes) != 0) return null;

            return Method<GetInt>(modes, 6)(modes, out var mode) == 0 ? mode != 0 : null;
        }
        finally
        {
            if (modes != IntPtr.Zero) _ = Marshal.Release(modes);
            if (user != IntPtr.Zero) _ = Marshal.Release(user);
            if (factory != IntPtr.Zero) _ = Marshal.Release(factory);
            _ = WindowsDeleteString(name);
        }
    }

    /// <summary>What the person last chose, on a Windows that cannot say what is in force.</summary>
    internal static bool? Chosen()
    {
        object? settings = null;
        try
        {
            settings = new QuietHoursSettings();
            var profile = ((IQuietHoursSettings)settings).GetUserSelectedProfile();
            return string.IsNullOrEmpty(profile) ? null : profile != "Microsoft.QuietHoursProfile.Unrestricted";
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException or NotImplementedException)
        {
            return null;
        }
        finally
        {
            if (settings is not null) _ = Marshal.ReleaseComObject(settings);
        }
    }

    private static T Method<T>(IntPtr instance, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size));

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetPointer(IntPtr self, out IntPtr value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetInt(IntPtr self, out int value);

    [ComImport, Guid("6bff4732-81ec-4ffb-ae67-b6c1bc29631f")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IQuietHoursSettings
    {
        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetUserSelectedProfile();
    }

    [ComImport, Guid("f53321fa-34f8-4b7f-b9a3-361877cb94cf")]
    private class QuietHoursSettings;

    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int WindowsCreateString(string text, int length, out IntPtr result);

    [LibraryImport("combase.dll")]
    private static partial int WindowsDeleteString(IntPtr text);

    [LibraryImport("combase.dll")]
    private static partial int RoGetActivationFactory(IntPtr name, ref Guid iid, out IntPtr factory);
}
