// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.MenuBar;

/// <summary>
/// Reads the machine, once per tick, without making the tick expensive.
///
/// The readouts fall into two groups and they cost very different amounts. CPU,
/// memory, disk, network and the battery's headline figures are two or three
/// Win32 calls and are free enough to do on the UI thread at one-second intervals.
/// The thermal zone (a PDH query), the battery detail (an IOCTL), the fan speed (a
/// round trip to the elevated helper over a named pipe) and the Bluetooth
/// enumeration (SetupAPI) are each orders of magnitude dearer, and the pipe can
/// block for its whole connect timeout when the helper is not there.
///
/// So the dear ones run on a background thread, each on its own minimum interval,
/// and the UI thread reads whatever they last produced. A failed read keeps the
/// previous value rather than replacing it with null, which is what stops a
/// readout flickering off the bar and back on every time one sample is missed.
///
/// Nothing here is sampled unless something on the bar is asking for it: with
/// everything switched off but the clock, this does no work at all.
/// </summary>
internal sealed class MetricSampler
{
    private readonly Lock _gate = new();

    // Last good values from the dear sources, and when each was taken.
    private double? _cpuTempC;
    private DateTime _cpuTempAt = DateTime.MinValue;

    private BatteryReading? _battery;
    private DateTime _batteryAt = DateTime.MinValue;

    private FanReadings? _fans;
    private DateTime _fansAt = DateTime.MinValue;

    private PeripheralReading? _peripherals;
    private DateTime _peripheralsAt = DateTime.MinValue;

    private int _refreshing;
    private bool _stopped;

    /// <summary>
    /// How often each dear source is allowed to be read, however fast the bar
    /// ticks. A thermal zone that changes by a degree every few seconds does not
    /// need asking five times a second, and the Bluetooth enumeration walks the
    /// whole device tree.
    /// </summary>
    private static readonly TimeSpan CpuTempEvery = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan BatteryEvery = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan FansEvery = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PeripheralsEvery = TimeSpan.FromSeconds(60);

    /// <summary>After this long with no fresh reading, a value stops being shown.</summary>
    private static readonly TimeSpan Stale = TimeSpan.FromMinutes(5);

    /// <summary>
    /// One snapshot, on the calling thread. Cheap: everything dear in here is a
    /// field read, and the background refresh is kicked off but never waited on.
    /// </summary>
    internal MenuBarSample Sample(MenuBarOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var wanted = Wanted(options);
        StartRefresh(wanted);

        var now = DateTime.Now;
        var utc = DateTime.UtcNow;

        double? cpu = null;
        double? memoryPercent = null;
        ulong memoryBytes = 0;
        double? committedPercent = null;
        ulong committedBytes = 0;

        if (wanted.Cpu || wanted.Memory)
        {
            var stats = SystemStats.Read();
            if (wanted.Cpu) cpu = stats.CpuPercent;

            if (wanted.Memory)
            {
                if (options.Memory == MemoryBasis.Committed)
                {
                    if (ReadCommit(out var used, out var limit) && limit > 0)
                    {
                        committedBytes = used;
                        committedPercent = used * 100.0 / limit;
                    }
                }
                else if (stats.MemoryTotalBytes > 0)
                {
                    memoryBytes = stats.MemoryUsedBytes;
                    memoryPercent = stats.MemoryPercent;
                }
            }
        }

        double? diskUsed = null;
        ulong diskFree = 0;

        if (wanted.Disk)
        {
            var disk = DiskAndNetwork.Disk();
            if (disk.TotalBytes > 0)
            {
                diskUsed = disk.UsedPercent;
                diskFree = disk.FreeBytes;
            }
        }

        double? down = null;
        double? up = null;

        if (wanted.Network)
        {
            var net = DiskAndNetwork.Network();
            down = net.DownBytesPerSecond;
            up = net.UpBytesPerSecond;
        }

        double? gpuLoad = null;
        double? gpuTemp = null;

        if (wanted.Gpu)
        {
            // Already cached and refreshed on its own background thread inside
            // Core; reading it here never waits on nvidia-smi.
            var gpu = Temperatures.Gpu;
            gpuLoad = gpu?.UtilizationPercent;
            gpuTemp = gpu?.TemperatureCelsius;
        }

        int? batteryPercent = null;
        var charging = false;
        TimeSpan? batteryTime = null;

        if (wanted.Power)
        {
            var status = Power.Read();
            if (status.HasBattery)
            {
                batteryPercent = status.PercentRemaining;
                charging = status.IsCharging;
                batteryTime = status.TimeRemaining;
            }
        }

        double? cpuTempC;
        BatteryReading? battery;
        FanReadings? fans;
        PeripheralReading? peripherals;

        lock (_gate)
        {
            cpuTempC = Fresh(_cpuTempAt, utc) ? _cpuTempC : null;
            battery = Fresh(_batteryAt, utc) ? _battery : null;
            fans = Fresh(_fansAt, utc) ? _fans : null;
            peripherals = Fresh(_peripheralsAt, utc) ? _peripherals : null;
        }

        // The elevated helper's thermal zone is the same measurement as the
        // unelevated PDH one and is only reached for when PDH came back empty.
        cpuTempC ??= fans?.ThermalZoneC;

        var (watts, isCharge) = PowerDraw(battery);

        return new MenuBarSample
        {
            Now = now,

            CpuPercent = cpu,
            CpuTempC = cpuTempC,

            GpuPercent = gpuLoad,
            GpuTempC = gpuTemp,

            MemoryInUsePercent = memoryPercent,
            MemoryInUseBytes = memoryBytes,
            MemoryCommittedPercent = committedPercent,
            MemoryCommittedBytes = committedBytes,

            DiskUsedPercent = diskUsed,
            DiskFreeBytes = diskFree,

            NetDownBytesPerSecond = down,
            NetUpBytesPerSecond = up,

            FanRpm = FastestFan(fans),

            PowerWatts = watts,
            PowerIsCharge = isCharge,

            BatteryPercent = batteryPercent,
            BatteryCharging = charging,
            BatteryTime = batteryTime,
            BatteryTempC = battery?.TemperatureCelsius,

            PeripheralPercent = peripherals?.LowestBatteryPercent,
            PeripheralName = peripherals?.LowestBatteryName,

            DeviceCount = peripherals?.ConnectedCount,
        };
    }

    private static bool Fresh(DateTime takenUtc, DateTime nowUtc) =>
        takenUtc != DateTime.MinValue && nowUtc - takenUtc < Stale;

    /// <summary>
    /// Whole-system power, as measured by the only instrument a laptop reliably
    /// has: the battery's own charge or discharge rate. On mains with a full
    /// battery there is no current to measure and the answer is honestly nothing.
    /// </summary>
    private static (double? Watts, bool IsCharge) PowerDraw(BatteryReading? battery)
    {
        if (battery is null) return (null, false);

        if (battery.DischargeRateMilliwatts is { } discharge and > 0)
            return (discharge / 1000.0, false);

        if (battery.ChargeRateMilliwatts is { } charge and > 0)
            return (charge / 1000.0, true);

        return (null, false);
    }

    private static int? FastestFan(FanReadings? fans)
    {
        if (fans is null) return null;
        if (!fans.HasFans) return null;
        return Math.Max(fans.Fan1Rpm ?? 0, fans.Fan2Rpm ?? 0);
    }

    // ------------------------------------------------------------------
    // Which of the dear sources anything on the bar is actually asking for
    // ------------------------------------------------------------------

    private readonly record struct Needs(
        bool Cpu,
        bool CpuTemp,
        bool Gpu,
        bool Memory,
        bool Disk,
        bool Network,
        bool Power,
        bool BatteryDetail,
        bool Fans,
        bool Peripherals);

    private static Needs Wanted(MenuBarOptions o)
    {
        bool On(ReadoutKind kind) => o.For(kind).Enabled;

        return new Needs(
            Cpu: On(ReadoutKind.Cpu),
            CpuTemp: On(ReadoutKind.CpuTemp),
            Gpu: On(ReadoutKind.Gpu) || On(ReadoutKind.GpuTemp),
            Memory: On(ReadoutKind.Memory),
            Disk: On(ReadoutKind.Disk),
            Network: On(ReadoutKind.Network),
            Power: On(ReadoutKind.Battery) || On(ReadoutKind.BatteryTime),
            BatteryDetail: On(ReadoutKind.BatteryTemp) || On(ReadoutKind.Power),
            Fans: On(ReadoutKind.Fan) || On(ReadoutKind.CpuTemp),
            Peripherals: On(ReadoutKind.Peripheral) || On(ReadoutKind.Devices));
    }

    // ------------------------------------------------------------------
    // The background half
    // ------------------------------------------------------------------

    private void StartRefresh(Needs wanted)
    {
        if (_stopped) return;

        // One refresh at a time. A tick that arrives while the previous one is
        // still talking to the pipe is dropped rather than queued, which is what
        // keeps a stuck helper from building a backlog of threads.
        if (Interlocked.CompareExchange(ref _refreshing, 1, 0) != 0) return;

        _ = Task.Run(() =>
        {
            try
            {
                RefreshSlow(wanted);
            }
            catch (Exception ex)
            {
                Log.Write("menu bar: sensor read failed — " + ex.Message);
            }
            finally
            {
                Interlocked.Exchange(ref _refreshing, 0);
            }
        });
    }

    private void RefreshSlow(Needs wanted)
    {
        var now = DateTime.UtcNow;

        // The attempt timestamps, not the last-good ones, set the cadence. A
        // machine with no thermal zone must not re-run the PDH query every tick
        // forever just because it has never once produced a value.
        if (wanted.CpuTemp && Due(ref _cpuTempTried, CpuTempEvery, now))
        {
            var zone = Temperatures.ReadCpuZone();

            // A read that came back empty leaves the previous value in place; the
            // staleness window is what eventually retires it.
            if (zone.Celsius is not null)
            {
                lock (_gate)
                {
                    _cpuTempC = zone.Celsius;
                    _cpuTempAt = now;
                }
            }
        }

        if (wanted.BatteryDetail && Due(ref _batteryTried, BatteryEvery, now))
        {
            var reading = Temperatures.ReadBattery();

            if (reading is not null)
            {
                lock (_gate)
                {
                    _battery = reading;
                    _batteryAt = now;
                }
            }
        }

        if (wanted.Fans && Due(ref _fansTried, FansEvery, now))
        {
            var reading = Sensors.IsRunning ? Sensors.Read() : null;

            if (reading is not null)
            {
                lock (_gate)
                {
                    _fans = reading;
                    _fansAt = now;
                }
            }
        }

        if (wanted.Peripherals && Due(ref _peripheralsTried, PeripheralsEvery, now))
        {
            var reading = Peripherals.Read();

            lock (_gate)
            {
                _peripherals = reading;
                _peripheralsAt = now;
            }
        }
    }

    private DateTime _cpuTempTried = DateTime.MinValue;
    private DateTime _batteryTried = DateTime.MinValue;
    private DateTime _fansTried = DateTime.MinValue;
    private DateTime _peripheralsTried = DateTime.MinValue;

    private static bool Due(ref DateTime lastAttempt, TimeSpan every, DateTime now)
    {
        if (now - lastAttempt < every) return false;

        lastAttempt = now;
        return true;
    }

    // ------------------------------------------------------------------
    // Commit charge
    // ------------------------------------------------------------------

    /// <summary>
    /// The commit charge and the commit limit.
    ///
    /// This duplicates one Win32 call that Islet.Core already makes, which is not
    /// ideal — but <c>SystemStats</c> returns physical memory only, and "what have
    /// my applications actually asked for" is a different question that it does
    /// not expose. One struct and one import is cheaper than a reading that is
    /// quietly the wrong one.
    /// </summary>
    private static bool ReadCommit(out ulong usedBytes, out ulong limitBytes)
    {
        var status = new MemoryStatusEx();
        status.Length = (uint)Marshal.SizeOf<MemoryStatusEx>();

        if (!GlobalMemoryStatusEx(ref status) || status.TotalPageFile == 0)
        {
            usedBytes = 0;
            limitBytes = 0;
            return false;
        }

        limitBytes = status.TotalPageFile;
        usedBytes = status.TotalPageFile - status.AvailPageFile;
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", EntryPoint = "GlobalMemoryStatusEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    /// <summary>No more background reads. Called when the window closes.</summary>
    internal void Stop() => _stopped = true;
}
