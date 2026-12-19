// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Core;

public enum PowerSource
{
    Battery = 0,
    Mains = 1,
    Unknown = 2,
}

public readonly record struct BatteryStatus(
    bool HasBattery,
    PowerSource Source,
    int PercentRemaining,
    TimeSpan? TimeRemaining,
    bool IsCharging,
    bool IsSaverOn)
{
    public static BatteryStatus None { get; } =
        new(false, PowerSource.Unknown, 100, null, false, false);
}

/// <summary>
/// Battery and power, straight from Win32.
///
/// GetSystemPowerStatus rather than WinForms' SystemInformation.PowerStatus, which
/// wraps the same call but drags System.Windows.Forms into a library that otherwise
/// has no UI. It is cheap enough to poll once a second.
/// </summary>
public static partial class Power
{
    /// <summary>What GetSystemPowerStatus puts in BatteryFlag when it does not know.</summary>
    private const byte UnknownBatteryFlag = 255;

    /// <summary>
    /// Whether a BatteryFlag byte means charging.
    ///
    /// Its own method because the interesting case cannot be reached through
    /// <see cref="Read"/>: that asks Windows about this machine, and this machine
    /// has a battery that answers. 255 is not a set of flags, it is "the firmware
    /// cannot say" — and testing bit 3 against it says charging.
    /// </summary>
    internal static bool ChargingFrom(byte batteryFlag) =>
        batteryFlag != UnknownBatteryFlag && (batteryFlag & 8) != 0;
    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;        // 0 offline, 1 online, 255 unknown
        public byte BatteryFlag;         // bit flags; 128 = no battery, 8 = charging

        public byte BatteryLifePercent;  // 0-100, or 255 unknown
        public byte SystemStatusFlag;    // 1 = battery saver on
        public int BatteryLifeTime;      // seconds, or -1 unknown
        public int BatteryFullLifeTime;  // seconds, or -1 unknown
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemPowerStatus(out SystemPowerStatus status);

    public static BatteryStatus Read()
    {
        if (!GetSystemPowerStatus(out var s)) return BatteryStatus.None;

        // 128 is BATTERY_FLAG_NO_BATTERY: a desktop, or a VM.
        var hasBattery = (s.BatteryFlag & 128) == 0 && s.BatteryLifePercent != 255;

        var source = s.ACLineStatus switch
        {
            0 => PowerSource.Battery,
            1 => PowerSource.Mains,
            _ => PowerSource.Unknown,
        };

        return new BatteryStatus(
            HasBattery: hasBattery,
            Source: source,
            PercentRemaining: hasBattery ? Math.Clamp((int)s.BatteryLifePercent, 0, 100) : 100,
            TimeRemaining: s.BatteryLifeTime >= 0 ? TimeSpan.FromSeconds(s.BatteryLifeTime) : null,
            IsCharging: ChargingFrom(s.BatteryFlag),
            IsSaverOn: s.SystemStatusFlag == 1);
    }
}
