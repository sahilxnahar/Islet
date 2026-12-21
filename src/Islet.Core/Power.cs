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

    /// <summary>
    /// The one line a UI puts under the percentage — "Charging", "Plugged in",
    /// "About 2h 10m left", "On battery" — or an empty string when this machine has
    /// no battery and the whole tile should be absent.
    ///
    /// A pure function on purpose. This rule used to be written out twice, once in
    /// the island's code-behind and once in the dashboard's, and both copies lived
    /// where no headless check could reach them. The interesting cases are all ones
    /// this machine cannot produce: a desktop with no battery at all, a firmware
    /// that answers 255 for "I do not know", a battery discharging with no estimate
    /// yet. Here they are arguments.
    ///
    /// The order is the point. A machine with no battery that is nonetheless
    /// reporting <c>IsCharging</c> — which is what a 255 flag used to mean before
    /// <see cref="Power.ChargingFrom"/> guarded it — must not say "Charging", so
    /// the absence of a battery is asked about first and nothing else is consulted.
    /// </summary>
    public string Describe()
    {
        if (!HasBattery) return string.Empty;
        if (IsCharging) return "Charging";
        if (Source == PowerSource.Mains) return "Plugged in";

        // Windows reports no estimate for the first minutes on battery, and never on
        // some firmware. "On battery" is the whole truth then.
        return TimeRemaining is { } left && left > TimeSpan.Zero
            ? $"About {(int)left.TotalHours}h {left.Minutes}m left"
            : "On battery";
    }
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

    public static BatteryStatus Read() =>
        GetSystemPowerStatus(out var s)
            ? FromRaw(s.ACLineStatus, s.BatteryFlag, s.BatteryLifePercent, s.SystemStatusFlag, s.BatteryLifeTime)
            : BatteryStatus.None;

    /// <summary>
    /// The five bytes Windows answers with, turned into a status — separated from
    /// <see cref="Read"/> so that it can be asked about machines this one is not.
    ///
    /// Every interesting combination is unreachable here: a desktop sets bit 7 of
    /// the flag, a virtual machine and a firmware that cannot answer set the whole
    /// flag to 255, and this laptop does neither. Those three were the untested
    /// cases, and one of them — 255, which has bit 3 set and so once read as
    /// "charging" — had already shipped as a bug.
    /// </summary>
    internal static BatteryStatus FromRaw(
        byte acLineStatus, byte batteryFlag, byte lifePercent, byte statusFlag, int lifeTimeSeconds)
    {
        // 128 is BATTERY_FLAG_NO_BATTERY: a desktop, or a VM.
        var hasBattery = (batteryFlag & 128) == 0 && batteryFlag != UnknownBatteryFlag && lifePercent != 255;

        var source = acLineStatus switch
        {
            0 => PowerSource.Battery,
            1 => PowerSource.Mains,
            _ => PowerSource.Unknown,
        };

        return new BatteryStatus(
            HasBattery: hasBattery,
            Source: source,
            PercentRemaining: hasBattery ? Math.Clamp((int)lifePercent, 0, 100) : 100,
            // Gated on hasBattery as well as on the -1 marker: a machine that
            // reports no battery has nothing left to run on, and an estimate from
            // it would be a number with no referent.
            TimeRemaining: hasBattery && lifeTimeSeconds >= 0 ? TimeSpan.FromSeconds(lifeTimeSeconds) : null,
            IsCharging: ChargingFrom(batteryFlag),
            IsSaverOn: statusFlag == 1);
    }
}
