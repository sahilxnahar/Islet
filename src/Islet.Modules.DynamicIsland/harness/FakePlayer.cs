// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Windows.Media;

namespace Islet.Modules.DynamicIsland.Harness;

/// <summary>
/// Makes this harness appear in the Windows media session list, so the island's
/// media row has something real to read.
///
/// <para>
/// There is no other way to test that row on a machine with nothing playing, and
/// nothing is playing on most machines most of the time — least of all on one where
/// somebody is running checks. What this publishes goes through the same system
/// media session as Spotify, Chrome and Groove, and the island cannot tell the
/// difference: it asks
/// <c>GlobalSystemMediaTransportControlsSessionManager.GetCurrentSession()</c> and
/// gets this.
/// </para>
///
/// <para>
/// It publishes a title, an artist and a timeline that moves. It publishes no
/// audio, which is the point: the row can be exercised without making a noise on
/// somebody's machine.
/// </para>
///
/// <para>
/// <b>The awkward part is getting hold of the controls at all.</b> A packaged app
/// calls <c>SystemMediaTransportControls.GetForCurrentView()</c>; an unpackaged
/// desktop program has to go through <c>ISystemMediaTransportControlsInterop</c>,
/// which hangs off the activation factory and wants a window handle. Two things
/// bite there, and both of them cost an afternoon if they are not written down:
/// </para>
/// <list type="bullet">
///   <item>
///     The .NET runtime refuses to marshal an <c>IInspectable</c>-derived interface
///     — <c>Marshal.GetObjectForIUnknown</c> throws <c>PlatformNotSupportedException</c>
///     on it — so the vtable has to be walked by hand. <c>GetForWindow</c> is slot
///     six: three for IUnknown, three more for IInspectable.
///   </item>
///   <item>
///     The IID it wants is <c>ISystemMediaTransportControls</c>, not the GUID on
///     the projected .NET class. Passing the latter returns <c>E_NOINTERFACE</c>
///     and looks like the machine not supporting any of this.
///   </item>
/// </list>
/// </summary>
internal sealed class FakePlayer
{
    private static readonly Guid InteropIid = new("ddb0472d-c911-4a1f-86d9-dc3d71a95f5a");
    private static readonly Guid ControlsIid = new("99FA3FF4-1742-42A6-902E-087D41F965EC");

    private Window? _window;
    private SystemMediaTransportControls? _controls;
    private DispatcherTimer? _timer;
    private DateTimeOffset _began;

    /// <summary>
    /// Starts publishing. Returns false, having said why, on a machine that will
    /// not give a desktop program the transport controls.
    /// </summary>
    internal bool Start(TimeSpan length)
    {
        // Offscreen and never activated: this is a handle for the interop call to
        // hang the session off, not something anybody should see.
        _window = new Window
        {
            Width = 200,
            Height = 80,
            Left = -4000,
            Top = -4000,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            Title = "Islet harness player",
        };

        _window.Show();

        var handle = new WindowInteropHelper(_window).Handle;
        if (handle == IntPtr.Zero) return false;

        const string RuntimeClass = "Windows.Media.SystemMediaTransportControls";

        var factoryIid = InteropIid;

        if (WindowsCreateString(RuntimeClass, (uint)RuntimeClass.Length, out var className) != 0) return false;

        try
        {
            if (RoGetActivationFactory(className, ref factoryIid, out var factory) != 0 ||
                factory == IntPtr.Zero)
            {
                return false;
            }

            IntPtr controls;
            var controlsIid = ControlsIid;

            unsafe
            {
                var vtable = *(IntPtr**)factory;
                var getForWindow =
                    (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, Guid*, IntPtr*, int>)vtable[6];

                IntPtr result;
                if (getForWindow(factory, handle, &controlsIid, &result) != 0) return false;
                controls = result;
            }

            if (controls == IntPtr.Zero) return false;

            _controls = WinRT.MarshalInspectable<SystemMediaTransportControls>.FromAbi(controls);
        }
        finally
        {
            _ = WindowsDeleteString(className);
        }

        _controls.IsEnabled = true;
        _controls.IsPlayEnabled = true;
        _controls.IsPauseEnabled = true;
        _controls.IsNextEnabled = true;
        _controls.IsPreviousEnabled = true;

        var updater = _controls.DisplayUpdater;
        updater.Type = MediaPlaybackType.Music;
        updater.MusicProperties.Title = "Islet probe track";
        updater.MusicProperties.Artist = "The Harness";
        updater.MusicProperties.AlbumTitle = "Nothing Is Playing";
        updater.Update();

        _controls.PlaybackStatus = MediaPlaybackStatus.Playing;
        _began = DateTimeOffset.Now;

        // Once a second, which is roughly how often a real player refreshes it. The
        // island does not depend on that: it adds the age of the stamp itself, and
        // that is the part worth watching in a run of this.
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };

        _timer.Tick += (_, _) => Publish(length);
        Publish(length);
        _timer.Start();

        return true;
    }

    /// <summary>Says it has paused, which is what stops the island's level bars.</summary>
    internal void Pause()
    {
        if (_controls is not null) _controls.PlaybackStatus = MediaPlaybackStatus.Paused;
    }

    internal void Resume()
    {
        if (_controls is not null) _controls.PlaybackStatus = MediaPlaybackStatus.Playing;
    }

    internal void Stop()
    {
        _timer?.Stop();

        if (_controls is not null)
        {
            _controls.PlaybackStatus = MediaPlaybackStatus.Stopped;
            _controls.IsEnabled = false;
            _controls = null;
        }

        _window?.Close();
        _window = null;
    }

    private void Publish(TimeSpan length)
    {
        if (_controls is null) return;

        var position = DateTimeOffset.Now - _began;
        if (position > length) position = length;

        _controls.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties
        {
            StartTime = TimeSpan.Zero,
            MinSeekTime = TimeSpan.Zero,
            Position = position,
            MaxSeekTime = length,
            EndTime = length,
        });
    }

    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string source, uint length, out IntPtr value);

    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(IntPtr value);

    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);
}
