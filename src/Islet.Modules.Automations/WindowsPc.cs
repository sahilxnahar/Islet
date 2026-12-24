// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Islet.Core;
using Islet.Core.Audio;
using Microsoft.Win32;

namespace Islet.Modules.Automations;

/// <summary>
/// The real PC. Making one asks Windows for nothing. Each thing that is listened to is one
/// subscription that costs nothing until Windows calls, and is let go when no rule needs it.
/// </summary>
internal sealed partial class WindowsPc : IPc
{
    /// <summary>GUID_ACDC_POWER_SOURCE and GUID_BATTERY_PERCENTAGE_REMAINING.</summary>
    private static readonly Guid
        CableSetting = new("5d3e9a59-e9d5-4b00-a6bd-ff34ff516548"),
        BatterySetting = new("a7ad8041-b45a-4cae-87a3-eecbb468a9e1");

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly Apps _apps = new();

    /// <summary>Held in fields: Windows keeps only the pointers, and would call into collected delegates.</summary>
    private readonly PowerCallback _onCable, _onBattery;

    private DispatcherTimer? _timer;
    private Source _listening;
    private bool _disposed;

    private IntPtr _cable, _battery;
    private HwndSource? _shell;
    private uint _shellMessage;
    private bool _windowsLook;
    private AudioDeviceWatcher? _audio;

    /// <summary>
    /// Read on another thread when Windows says something changed there, because asking can take
    /// a moment.
    /// </summary>
    private IReadOnlyList<Thing>? _sound;
    private string? _wifi;

    internal WindowsPc()
    {
        _onCable = (_, _, _) => Say(Source.Cable);
        _onBattery = (_, _, _) => Say(Source.Battery);
    }

    public event Action<Source>? Changed;

    public event Action? Rang;

    // ---- how things are ----

    // Asked of Windows and not of Environment.TickCount64: newer .NET versions take the time
    // asleep out of that one, and here it has to be in.
    public TimeSpan Elapsed => TimeSpan.FromMilliseconds(GetTickCount64());

    public DateTime UtcNow => DateTime.UtcNow;

    public TimeZoneInfo Zone => TimeZoneInfo.Local;

    public TimeSpan Idle
    {
        get
        {
            var last = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
            if (!GetLastInputInfo(ref last)) return TimeSpan.Zero;

            // It keeps only the lower half of the count, which goes round every 49 days.
            var idle = unchecked((uint)GetTickCount64() - last.Time);

            // Used a moment after the count was read.
            return idle > uint.MaxValue / 2 ? TimeSpan.Zero : TimeSpan.FromMilliseconds(idle);
        }
    }

    public bool IsScreenHeldOn
    {
        get
        {
            const int systemExecutionState = 16;
            const uint displayRequired = 0x00000002;
            return CallNtPowerInformation(systemExecutionState, IntPtr.Zero, 0, out var state, sizeof(uint)) == 0 &&
                   (state & displayRequired) != 0;
        }
    }

    public BatteryStatus Power => Core.Power.Read();

    public IReadOnlyList<OpenApp> OpenApps() => _apps.Open();

    public OpenApp? Front() => _apps.Front();

    public bool IsRunning(string key) => Apps.IsRunning(key);

    public bool Belongs(IntPtr window, string key) => _apps.Belongs(window, key);

    public IntPtr WindowInFront(bool beneathIslet) => _apps.InFront(beneathIslet);

    public IReadOnlyList<Thing> Monitors => [.. Screens.All().Select(s => new Thing(s.Id, s.Label))];

    public IReadOnlyList<Thing> SoundDevices => _sound ?? ReadSound();

    public string Wifi => _wifi ?? WifiName.Read();

    private static List<Thing> ReadSound() =>
    [
        .. AudioEndpoints.List(AudioDirection.Output).Concat(AudioEndpoints.List(AudioDirection.Input)).Select(d => new Thing(d.Id, d.Name)),
    ];

    // ---- the one timer ----

    public void RingIn(TimeSpan? time)
    {
        _timer?.Stop();
        if (time is not { } wait || _disposed)
        {
            _timer = null;
            return;
        }

        if (_timer is null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher);
            _timer.Tick += OnTick;
        }

        // A timer can wait 24 days at most, and none here is asked to.
        _timer.Interval = wait < TimeSpan.FromMilliseconds(1) ? TimeSpan.FromMilliseconds(1) : wait;
        _timer.Start();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        (sender as DispatcherTimer)?.Stop();
        if (!_disposed) Rang?.Invoke();
    }

    // ---- listening ----

    public void Listen(Source wanted)
    {
        if (_disposed) wanted = Source.None;
        var on = wanted & ~_listening;
        var off = _listening & ~wanted;
        _listening = wanted;

        if (on.HasFlag(Source.Cable)) _cable = Register(CableSetting, _onCable);
        if (off.HasFlag(Source.Cable)) Unregister(ref _cable);
        if (on.HasFlag(Source.Battery)) _battery = Register(BatterySetting, _onBattery);
        if (off.HasFlag(Source.Battery)) Unregister(ref _battery);

        if (on.HasFlag(Source.Windows)) FollowWindows();
        if (off.HasFlag(Source.Windows)) LeaveWindows();

        // Static events: a forgotten handler would keep all of this alive for good.
        if (on.HasFlag(Source.Unlock)) SystemEvents.SessionSwitch += OnSession;
        if (off.HasFlag(Source.Unlock)) SystemEvents.SessionSwitch -= OnSession;
        if (on.HasFlag(Source.Wake)) SystemEvents.PowerModeChanged += OnPowerMode;
        if (off.HasFlag(Source.Wake)) SystemEvents.PowerModeChanged -= OnPowerMode;
        if (on.HasFlag(Source.Clock)) SystemEvents.TimeChanged += OnTime;
        if (off.HasFlag(Source.Clock)) SystemEvents.TimeChanged -= OnTime;
        if (on.HasFlag(Source.Monitors)) SystemEvents.DisplaySettingsChanged += OnDisplays;
        if (off.HasFlag(Source.Monitors)) SystemEvents.DisplaySettingsChanged -= OnDisplays;

        if (on.HasFlag(Source.Sound))
        {
            _sound = ReadSound();
            _audio = new AudioDeviceWatcher();
            _audio.Changed += OnAudio;
            _audio.Start();
        }

        if (off.HasFlag(Source.Sound))
        {
            _audio?.Dispose();
            _audio = null;
            _sound = null;
        }

        if (on.HasFlag(Source.Wifi))
        {
            // Once here, because what is compared with later has to be known now.
            _wifi = WifiName.Read();
            NetworkChange.NetworkAddressChanged += OnNetwork;
        }

        if (off.HasFlag(Source.Wifi))
        {
            NetworkChange.NetworkAddressChanged -= OnNetwork;
            _wifi = null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        Listen(Source.None);
        RingIn(null);
        _disposed = true;
    }

    /// <summary>These come on threads of Windows' or .NET's own, so they only pass the word on.</summary>
    private uint Say(Source what)
    {
        _dispatcher.BeginInvoke(() =>
        {
            if (_listening.HasFlag(what)) Changed?.Invoke(what);
        });
        return 0;
    }

    private void OnSession(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionUnlock) Say(Source.Unlock);
    }

    private void OnPowerMode(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume) return;

        // The network and the clock as they are now, before anybody compares.
        if (_listening.HasFlag(Source.Wifi)) OnNetwork(this, EventArgs.Empty);
        Say(Source.Wake);
    }

    private void OnTime(object? sender, EventArgs e)
    {
        // .NET reads the time zone once and keeps it, so nine o'clock would otherwise stay nine
        // o'clock at home after a flight.
        TimeZoneInfo.ClearCachedData();
        Say(Source.Clock);
    }

    private void OnDisplays(object? sender, EventArgs e) => Say(Source.Monitors);

    private void OnAudio(object? sender, AudioDeviceEvent e)
    {
        if (e.Change != AudioChange.DefaultChanged) Later(ReadSound, devices => _sound = devices, Source.Sound);
    }

    private void OnNetwork(object? sender, EventArgs e) => Later(WifiName.Read, name => _wifi = name, Source.Wifi);

    /// <summary>Reads away from the UI thread, keeps the answer on it, and then says so.</summary>
    private void Later<T>(Func<T> read, Action<T> keep, Source what) => ThreadPool.QueueUserWorkItem(_ =>
    {
        T value;
        try
        {
            value = read();
        }
        catch (Exception ex)
        {
            // Off a pool thread it would end the whole app.
            Log.Write($"automations: a change could not be looked at ({ex.GetType().Name})");
            return;
        }

        _dispatcher.BeginInvoke(() =>
        {
            if (!_listening.HasFlag(what)) return;
            keep(value);
            Changed?.Invoke(what);
        });
    });

    // ---- power ----

    private static IntPtr Register(Guid setting, PowerCallback callback)
    {
        const uint deviceNotifyCallback = 2;
        var subscription = new Subscription { Callback = Marshal.GetFunctionPointerForDelegate(callback) };
        var result = PowerSettingRegisterNotification(in setting, deviceNotifyCallback, ref subscription, out var registration);
        if (result != 0) Log.Write($"automations: Windows would not say when the power changes, code {result}");
        return registration;
    }

    private static void Unregister(ref IntPtr registration)
    {
        if (registration != IntPtr.Zero) _ = PowerSettingUnregisterNotification(registration);
        registration = IntPtr.Zero;
    }

    // ---- windows ----

    /// <summary>
    /// The messages the taskbar lives on: a window opened, went, or came to the front. One hidden
    /// window hears them, so nothing is loaded into any other program, and there is no hook and no
    /// thread. The events that say when a *program* starts want administrator, and asking every
    /// second for a list of them would cost more than all of this.
    /// </summary>
    private void FollowWindows()
    {
        const int popup = unchecked((int)0x80000000), toolWindow = 0x80;

        _shell = new HwndSource(new HwndSourceParameters("Islet automations", 0, 0) { WindowStyle = popup, ExtendedWindowStyle = toolWindow });
        _shell.AddHook(OnShellMessage);
        _shellMessage = RegisterWindowMessage("SHELLHOOK");
        if (_shellMessage == 0 || !RegisterShellHookWindow(_shell.Handle))
            Log.Write("automations: Windows would not say when windows open and close");
    }

    private void LeaveWindows()
    {
        if (_shell is null) return;
        _ = DeregisterShellHookWindow(_shell.Handle);
        _shell.RemoveHook(OnShellMessage);
        _shell.Dispose();
        _shell = null;
    }

    private IntPtr OnShellMessage(IntPtr window, int message, IntPtr what, IntPtr about, ref bool handled)
    {
        const int created = 1, destroyed = 2, activated = 4, fullScreen = 0x8000;

        // Most of them are a title that changed, which is nobody's business here.
        if (message != (int)_shellMessage || ((int)(long)what & ~fullScreen) is not (created or destroyed or activated)) return IntPtr.Zero;

        // Several come together, and all of them are answered by one look.
        if (_windowsLook) return IntPtr.Zero;
        _windowsLook = true;
        _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _windowsLook = false;
            if (_listening.HasFlag(Source.Windows)) Changed?.Invoke(Source.Windows);
        });
        return IntPtr.Zero;
    }

    // ---- Windows ----

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput
    {
        public uint Size;
        public uint Time;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Subscription
    {
        public IntPtr Callback;
        public IntPtr Context;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint PowerCallback(IntPtr context, uint type, IntPtr setting);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerSettingRegisterNotification(
        in Guid setting, uint flags, ref Subscription recipient, out IntPtr registration);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerSettingUnregisterNotification(IntPtr registration);

    [LibraryImport("powrprof.dll")]
    private static partial uint CallNtPowerInformation(int level, IntPtr input, uint inputLength, out uint output, uint outputLength);

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterWindowMessage(string name);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterShellHookWindow(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeregisterShellHookWindow(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LastInput info);

    [LibraryImport("kernel32.dll")]
    private static partial ulong GetTickCount64();
}
