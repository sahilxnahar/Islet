// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Threading;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.Power;

/// <summary>
/// The real power plans. None of it needs administrator, and none of it loads WMI, which is
/// how the brightness slider reaches the same number and costs several megabytes.
/// </summary>
internal sealed partial class WindowsPlans : IPowerPlans
{
    private static readonly Guid Video = new("7516b95f-f776-4464-8c53-06167f40cc99");
    private static readonly Guid Brightness = new("aded5e82-b909-4619-9949-f5d71dac0bcb");
    private static readonly Guid ScreenOffAfter = new("3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e");
    private static readonly Guid Sleeping = new("238c9fa8-0aad-41ed-83f4-97be242c8f20");
    private static readonly Guid SleepAfter = new("29f6c1db-86da-48c5-9fdb-f2b67b1f44da");

    private const uint AccessScheme = 16;
    private const uint Success = 0;

    public Guid? Active => GameMode.ActivePlan;

    public Guid? Underneath => GameMode.PlanUnderneath;

    public bool SetUnderneath(Guid plan) => GameMode.SetPlanUnderneath(plan);

    public bool Exists(Guid plan) => ReadName(plan) is not null;

    public string NameOf(Guid plan) => ReadName(plan) ?? "a missing";

    /// <summary>
    /// The plans Windows lists, and Power saver when Windows has it and does not list it.
    /// Laptops with Modern Standby show only Balanced, and accept this one all the same.
    /// </summary>
    public IReadOnlyList<PowerPlan> All()
    {
        var plans = new List<PowerPlan>();

        for (uint index = 0; ; index++)
        {
            var size = (uint)Marshal.SizeOf<Guid>();
            if (PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, AccessScheme, index, out var id, ref size) != Success) break;
            plans.Add(new PowerPlan(id, NameOf(id)));
        }

        if (plans.TrueForAll(p => p.Id != PowerPlan.Saver) && ReadName(PowerPlan.Saver) is { } name)
            plans.Add(new PowerPlan(PowerPlan.Saver, name));

        return plans;
    }

    public (int? ScreenOff, int? Sleep) IdleOnBattery(Guid plan) =>
        (Seconds(plan, Video, ScreenOffAfter), Seconds(plan, Sleeping, SleepAfter));

    private static int? Seconds(Guid plan, Guid subgroup, Guid setting) =>
        PowerReadDCValueIndex(IntPtr.Zero, in plan, in subgroup, in setting, out var value) == Success && value <= int.MaxValue
            ? (int)value
            : null;

    public int? ReadBrightness(Guid plan, bool onMains)
    {
        uint value;
        var result = onMains
            ? PowerReadACValueIndex(IntPtr.Zero, in plan, in Video, in Brightness, out value)
            : PowerReadDCValueIndex(IntPtr.Zero, in plan, in Video, in Brightness, out value);
        return result == Success && value <= 100 ? (int)value : null;
    }

    public bool WriteBrightness(Guid plan, bool onMains, int percent)
    {
        var value = (uint)Math.Clamp(percent, 0, 100);
        var result = onMains
            ? PowerWriteACValueIndex(IntPtr.Zero, in plan, in Video, in Brightness, value)
            : PowerWriteDCValueIndex(IntPtr.Zero, in plan, in Video, in Brightness, value);

        if (result != Success) Log.Write($"Battery mode: brightness change refused, code {result}");
        return result == Success;
    }

    /// <summary>Selecting the plan that is already selected is how Windows is told to read it again.</summary>
    public void Refresh()
    {
        if (Active is { } plan) _ = PowerSetActiveScheme(IntPtr.Zero, in plan);
    }

    private static string? ReadName(Guid plan)
    {
        uint size = 0;
        if (PowerReadFriendlyName(IntPtr.Zero, in plan, IntPtr.Zero, IntPtr.Zero, null, ref size) != Success || size < 2) return null;

        var buffer = new byte[size];
        return PowerReadFriendlyName(IntPtr.Zero, in plan, IntPtr.Zero, IntPtr.Zero, buffer, ref size) == Success
            ? System.Text.Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0')
            : null;
    }

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerEnumerate(
        IntPtr root, IntPtr plan, IntPtr subgroup, uint access, uint index, out Guid buffer, ref uint size);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerReadFriendlyName(
        IntPtr root, in Guid plan, IntPtr subgroup, IntPtr setting, byte[]? buffer, ref uint size);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerReadACValueIndex(IntPtr root, in Guid plan, in Guid subgroup, in Guid setting, out uint value);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerReadDCValueIndex(IntPtr root, in Guid plan, in Guid subgroup, in Guid setting, out uint value);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerWriteACValueIndex(IntPtr root, in Guid plan, in Guid subgroup, in Guid setting, uint value);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerWriteDCValueIndex(IntPtr root, in Guid plan, in Guid subgroup, in Guid setting, uint value);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerSetActiveScheme(IntPtr root, in Guid plan);
}

/// <summary>
/// The real cable. Windows calls when the source changes, and once straight away; nothing is
/// asked in between.
///
/// <see cref="SystemEvents"/> would report the same change among others, such as every
/// percent of charge. It is used only for waking up, in case the cable moved during sleep.
/// </summary>
internal sealed partial class WindowsCable : ICable
{
    /// <summary>GUID_ACDC_POWER_SOURCE.</summary>
    private static readonly Guid SourceSetting = new("5d3e9a59-e9d5-4b00-a6bd-ff34ff516548");

    private const uint DeviceNotifyCallback = 2;

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;

    /// <summary>Held in a field: Windows keeps only the pointer, and would call into a collected delegate.</summary>
    private readonly PowerCallback _callback;

    private IntPtr _registration;
    private bool _listening;

    internal WindowsCable() => _callback = OnSource;

    public event Action? Changed;

    public bool HasBattery => Core.Power.Read().HasBattery;

    public PowerSource Read() => Core.Power.Read().Source;

    public void Listen()
    {
        if (_listening) return;
        _listening = true;

        var subscription = new Subscription { Callback = Marshal.GetFunctionPointerForDelegate(_callback) };
        var result = PowerSettingRegisterNotification(in SourceSetting, DeviceNotifyCallback, ref subscription, out _registration);
        if (result != 0) Log.Write($"Battery mode: Windows would not say when the cable changes, code {result}");

        SystemEvents.PowerModeChanged += OnPowerMode;
    }

    public void Dispose()
    {
        if (!_listening) return;
        _listening = false;

        SystemEvents.PowerModeChanged -= OnPowerMode;
        if (_registration != IntPtr.Zero) _ = PowerSettingUnregisterNotification(_registration);
        _registration = IntPtr.Zero;
    }

    /// <summary>On a thread of Windows' own, so it only passes the word on.</summary>
    private uint OnSource(IntPtr context, uint type, IntPtr setting)
    {
        Post();
        return 0;
    }

    private void OnPowerMode(object sender, PowerModeChangedEventArgs e)
    {
        // StatusChange as well when the registration above was refused, and only then.
        if (e.Mode == PowerModes.Resume || (e.Mode == PowerModes.StatusChange && _registration == IntPtr.Zero)) Post();
    }

    private void Post() => _dispatcher.BeginInvoke(() =>
    {
        if (_listening) Changed?.Invoke();
    });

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
}

/// <summary>The real clock.</summary>
internal sealed class WindowsClock : IWallClock
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private bool _listening;

    public event Action? Jumped;

    public DateTime UtcNow => DateTime.UtcNow;

    public TimeZoneInfo Zone => TimeZoneInfo.Local;

    public void Listen()
    {
        if (_listening) return;
        _listening = true;
        SystemEvents.TimeChanged += OnTime;
        SystemEvents.PowerModeChanged += OnPowerMode;
    }

    public void Dispose()
    {
        if (!_listening) return;
        _listening = false;
        SystemEvents.TimeChanged -= OnTime;
        SystemEvents.PowerModeChanged -= OnPowerMode;
    }

    private void OnTime(object? sender, EventArgs e) => Post();

    private void OnPowerMode(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) Post();
    }

    private void Post() => _dispatcher.BeginInvoke(() =>
    {
        if (!_listening) return;

        // .NET reads the time zone once and keeps it, so a flight would otherwise leave the
        // schedule on the old one until Islet was next started.
        TimeZoneInfo.ClearCachedData();
        Jumped?.Invoke();
    });
}

internal sealed partial class WindowsTheme : IWindowsTheme
{
    /// <summary>The program Light Switch runs as while it is switched on in PowerToys.</summary>
    private const string LightSwitch = "PowerToys.LightSwitchService";

    /// <summary>
    /// Then tells every window, which writing the setting does not do. Most programs change
    /// when they are told and never look for themselves, so without it the ones already open
    /// would stay as they were. Off this thread, because each window gets to answer.
    /// </summary>
    public void Set(bool dark)
    {
        if (!QuickActions.SetDarkMode(dark)) return;

        Task.Run(static () => SendMessageTimeout(
            Everybody, WmSettingChange, IntPtr.Zero, "ImmersiveColorSet", SmtoAbortIfHung, 200, out _));
    }

    private static readonly IntPtr Everybody = 0xFFFF;
    private const uint WmSettingChange = 0x001A;
    private const uint SmtoAbortIfHung = 0x0002;

    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr SendMessageTimeout(
        IntPtr window, uint message, IntPtr wParam, string lParam, uint flags, uint timeoutMs, out IntPtr result);

    public bool LightSwitchIsRunning
    {
        get
        {
            var found = Process.GetProcessesByName(LightSwitch);
            foreach (var process in found) process.Dispose();
            return found.Length > 0;
        }
    }
}
