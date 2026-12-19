// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Islet.Core;

/// <summary>
/// One named temperature, with the story of where it came from.
///
/// <see cref="Celsius"/> is nullable and is null whenever the value is not
/// available — the sensor does not exist, the query failed, or the firmware
/// answered with its "unknown" sentinel. It is never zero-for-unknown: a laptop
/// at 0 °C is a thing that can happen, and a UI cannot tell a real reading from
/// a filled-in blank.
///
/// <see cref="NeedsAdministrator"/> lets the UI explain itself. A reading that is
/// missing because nobody elevated is a different story from one that is missing
/// because the hardware has no such sensor, and users deserve the difference.
/// </summary>
public sealed record TemperatureReading(
    string Name,
    double? Celsius,
    bool NeedsAdministrator,
    string Origin,
    double? WarningCelsius = null,
    double? CriticalCelsius = null)
{
    public bool HasValue => Celsius.HasValue;
}

/// <summary>
/// What nvidia-smi will tell us about the discrete GPU. Everything is nullable
/// because nvidia-smi answers "[N/A]" for anything the card does not instrument,
/// and on a laptop GPU that is a fair number of fields.
/// </summary>
public sealed record GpuReading(
    string? Name,
    double? TemperatureCelsius,
    double? UtilizationPercent,
    double? MemoryUsedMegabytes,
    double? MemoryTotalMegabytes,
    double? PowerWatts);

/// <summary>
/// The battery, as the ACPI battery driver describes it.
///
/// <see cref="TemperatureCelsius"/> is null on every machine whose battery does
/// not implement the BatteryTemperature information level — which, empirically,
/// is most of them, this HP Victus included. See Temperatures.md.
///
/// Rates are in milliwatts and are split in two rather than kept as one signed
/// number, because "charging at 0 mW" and "discharging at 0 mW" are both normal
/// and a UI wants to say which. At most one of them is non-null; both are null
/// when the firmware reports an unknown rate or the battery is simply idle.
/// </summary>
public sealed record BatteryReading(
    double? TemperatureCelsius,
    int? ChargeRateMilliwatts,
    int? DischargeRateMilliwatts,
    int? CycleCount,
    int? DesignCapacityMilliwattHours,
    int? FullChargeCapacityMilliwattHours,
    int? RemainingCapacityMilliwattHours,
    double? HealthPercent,
    double? ChargePercent,
    double? Volts,
    bool OnAcPower,
    bool Charging,
    bool Discharging);

/// <summary>
/// Every temperature this machine will give up without being asked for
/// administrator, plus the battery and GPU detail that comes along the way.
///
/// The four sources, and why each one is here:
///
///   GPU          nvidia-smi, a process. The richest source by far — temperature,
///                load, VRAM and power — and it needs no elevation. It also costs
///                well over a second on a cold start, so it is cached and refreshed
///                on a background thread and never on the UI path.
///
///   CPU zone     The ACPI thermal zone, read through PDH ("Thermal Zone
///                Information"). This is the same zone MSAcpi_ThermalZoneTemperature
///                exposes, but PDH hands it over unelevated. It is not a package
///                temperature from the on-die sensor, but on this board it tracks
///                CPU load from idle into the nineties, so it is the honest best
///                available answer without a kernel driver.
///
///   Storage      IOCTL_STORAGE_QUERY_PROPERTY / StorageDeviceTemperatureProperty.
///                The drive is opened with *zero* desired access, which asks for
///                metadata only and is what keeps this unelevated. Asking for
///                GENERIC_READ on a physical drive is what normally forces the UAC
///                prompt, and we do not need it.
///
///   Battery      IOCTL_BATTERY_QUERY_INFORMATION on the ACPI battery. Design and
///                full-charge capacity, cycle count and charge rate all come back
///                unelevated. Temperature is asked for and, on most hardware,
///                politely refused.
///
/// Nothing in this file elevates, spawns a helper, touches a kernel driver, or
/// talks to the network. The one source that does need administrator —
/// MSAcpi_ThermalZoneTemperature — is already served by Islet.Sensors.exe, and
/// <see cref="ReadAll"/> will fold its reading in if you hand it one.
/// </summary>
public static class Temperatures
{
    private static readonly Lock Gate = new();

    // nvidia-smi is a process launch. A cold start on this machine measured about
    // 1.7 seconds, a warm one about 50 ms. Either way it has no business running
    // on a once-a-second UI timer, so callers get a cached sample.
    private static readonly TimeSpan GpuMaxAge = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan GpuMaxAgeAfterFailure = TimeSpan.FromSeconds(30);

    private static GpuReading? _gpu;
    private static DateTime _gpuSampledAt = DateTime.MinValue;
    private static bool _gpuFailed;
    private static int _gpuRefreshing;

    /// <summary>
    /// The most recent GPU sample, or null if there has not been one yet.
    ///
    /// This never blocks and never waits on a process: it returns whatever is
    /// cached and, if that has gone stale, starts a background refresh that a
    /// later call picks up. Await <see cref="PrimeAsync"/> once at startup so the
    /// first thing the user sees is not an empty pill.
    /// </summary>
    public static GpuReading? Gpu
    {
        get
        {
            MaybeRefreshGpu();
            lock (Gate) return _gpu;
        }
    }

    /// <summary>True if nvidia-smi exists at all. False on an AMD or Intel-only machine.</summary>
    public static bool HasNvidiaGpu => NvidiaSmi.ExecutablePath is not null;

    /// <summary>
    /// Fetches a GPU sample and waits for it. Worth awaiting once at startup to
    /// absorb nvidia-smi's cold start; after that use <see cref="Gpu"/>.
    /// </summary>
    public static async Task<GpuReading?> PrimeAsync(CancellationToken token = default)
    {
        var sample = await NvidiaSmi.QueryAsync(token).ConfigureAwait(false);
        StoreGpu(sample);
        return sample;
    }

    private static void MaybeRefreshGpu()
    {
        if (NvidiaSmi.ExecutablePath is null) return;

        TimeSpan age;
        bool failed;
        lock (Gate)
        {
            age = DateTime.UtcNow - _gpuSampledAt;
            failed = _gpuFailed;
        }

        if (age < (failed ? GpuMaxAgeAfterFailure : GpuMaxAge)) return;

        // One refresh in flight at a time. If a sample is slow, the next UI tick
        // must not pile a second nvidia-smi on top of it.
        if (Interlocked.CompareExchange(ref _gpuRefreshing, 1, 0) != 0) return;

        _ = Task.Run(async () =>
        {
            try
            {
                StoreGpu(await NvidiaSmi.QueryAsync(CancellationToken.None).ConfigureAwait(false));
            }
            finally
            {
                Interlocked.Exchange(ref _gpuRefreshing, 0);
            }
        });
    }

    private static void StoreGpu(GpuReading? sample)
    {
        lock (Gate)
        {
            // The timestamp moves even on failure, so a machine where nvidia-smi
            // is broken backs off instead of spawning a process every few seconds.
            _gpu = sample;
            _gpuSampledAt = DateTime.UtcNow;
            _gpuFailed = sample is null;
        }
    }

    /// <summary>The ACPI thermal zone, unelevated, via PDH. Value is null if the counter is absent.</summary>
    public static TemperatureReading ReadCpuZone() => ThermalZone.Read();

    /// <summary>One reading per drive that answers the temperature query.</summary>
    public static IReadOnlyList<TemperatureReading> ReadStorage() => StorageTemperature.ReadAll();

    /// <summary>The battery, or null if this machine has none.</summary>
    public static BatteryReading? ReadBattery() => Battery.Read();

    /// <summary>
    /// Every temperature worth showing, in a stable order, each one labelled.
    ///
    /// Readings with no value are kept rather than dropped, so a UI can choose
    /// between hiding them and explaining them — in particular it can say "needs
    /// administrator" for the one source that does.
    ///
    /// Pass <paramref name="elevated"/> — a sample from Islet.Sensors.exe — to have
    /// the administrator-only ACPI zone folded in alongside the rest. Leave it null
    /// and that row reports itself as unavailable pending elevation.
    /// </summary>
    public static IReadOnlyList<TemperatureReading> ReadAll(FanReadings? elevated = null)
    {
        var readings = new List<TemperatureReading>(6);

        var gpu = Gpu;
        if (HasNvidiaGpu || gpu is not null)
        {
            readings.Add(new TemperatureReading(
                Name: gpu?.Name ?? "GPU",
                Celsius: gpu?.TemperatureCelsius,
                NeedsAdministrator: false,
                Origin: "nvidia-smi"));
        }

        readings.Add(ReadCpuZone());
        readings.AddRange(ReadStorage());

        var battery = ReadBattery();
        if (battery is not null)
        {
            readings.Add(new TemperatureReading(
                Name: "Battery",
                Celsius: battery.TemperatureCelsius,
                NeedsAdministrator: false,
                Origin: "IOCTL_BATTERY_QUERY_INFORMATION"));
        }

        readings.Add(new TemperatureReading(
            Name: "ACPI zone (elevated)",
            Celsius: elevated?.ThermalZoneC,
            NeedsAdministrator: true,
            Origin: "MSAcpi_ThermalZoneTemperature via Islet.Sensors.exe"));

        return readings;
    }
}

/// <summary>
/// nvidia-smi, treated as what it is: an external program that may be absent,
/// may be slow, may hang, and answers "[N/A]" for anything it does not know.
/// </summary>
internal static class NvidiaSmi
{
    private const int TimeoutMilliseconds = 4000;

    private const string Query =
        "--query-gpu=name,temperature.gpu,utilization.gpu,memory.used,memory.total,power.draw " +
        "--format=csv,noheader,nounits";

    /// <summary>
    /// Resolved once. The driver drops nvidia-smi.exe into System32, but the old
    /// NVSMI folder is checked too because some driver branches still put it there
    /// and nowhere else.
    /// </summary>
    internal static string? ExecutablePath { get; } = Locate();

    private static string? Locate()
    {
        var system32 = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System), "nvidia-smi.exe");
        if (File.Exists(system32)) return system32;

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var nvsmi = Path.Combine(programFiles, "NVIDIA Corporation", "NVSMI", "nvidia-smi.exe");
        return File.Exists(nvsmi) ? nvsmi : null;
    }

    internal static async Task<GpuReading?> QueryAsync(CancellationToken token)
    {
        var exe = ExecutablePath;
        if (exe is null) return null;

        var info = new ProcessStartInfo(exe, Query)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        try
        {
            using var process = Process.Start(info);
            if (process is null) return null;

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeoutMilliseconds);

            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);

            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // A wedged nvidia-smi would otherwise sit there holding a pipe.
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // Already gone.
                }

                Log.Write("nvidia-smi timed out");
                return null;
            }

            if (process.ExitCode != 0) return null;

            return Parse(await stdout.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            Log.Write($"nvidia-smi failed: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// One CSV line: name, temp, util, mem used, mem total, power. The GPU name is
    /// the only field that may legitimately contain no digits, and a machine with
    /// two NVIDIA GPUs produces two lines; we take the first.
    /// </summary>
    internal static GpuReading? Parse(string output)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;

        var line = output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault();
        if (line is null) return null;

        var fields = line.Split(',', StringSplitOptions.TrimEntries);
        if (fields.Length < 6) return null;

        var name = string.IsNullOrWhiteSpace(fields[0]) ? null : fields[0];

        return new GpuReading(
            Name: name,
            TemperatureCelsius: Number(fields[1]),
            UtilizationPercent: Number(fields[2]),
            MemoryUsedMegabytes: Number(fields[3]),
            MemoryTotalMegabytes: Number(fields[4]),
            PowerWatts: Number(fields[5]));
    }

    /// <summary>
    /// nvidia-smi writes "[N/A]", "[Not Supported]", "[Unknown Error]" and the
    /// bare "N/A" for fields it cannot answer. All of them become null; none of
    /// them become zero.
    /// </summary>
    private static double? Number(string field)
    {
        if (string.IsNullOrWhiteSpace(field)) return null;
        if (field.StartsWith('[')) return null;
        if (field.Equals("N/A", StringComparison.OrdinalIgnoreCase)) return null;

        return double.TryParse(field, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }
}

/// <summary>
/// The ACPI thermal zone, read through the performance-counter API.
///
/// This is the whole unelevated-CPU-temperature trick, and it is worth being
/// precise about what it is: MSAcpi_ThermalZoneTemperature in root\wmi exposes the
/// same zone and refuses to answer a non-administrator, but the performance
/// counter "Thermal Zone Information\High Precision Temperature" carries the value
/// to anyone. Same number, no UAC prompt.
///
/// PDH rather than the System.Management WMI classes on purpose: Islet.App
/// deliberately does not reference System.Management, and pdh.dll is already in
/// the box. PdhAddEnglishCounter is used rather than PdhAddCounter so the counter
/// path keeps working on a non-English Windows, where the localised name differs.
/// </summary>
internal static partial class ThermalZone
{
    private const string CounterPath = @"\Thermal Zone Information(*)\High Precision Temperature";
    private const uint PdhFmtDouble = 0x00000200;
    private const uint PdhMoreData = 0x800007D2;
    private const string Unavailable = "Thermal Zone Information counter (pdh.dll)";

    private static readonly Lock Gate = new();
    private static readonly TimeSpan MaxAge = TimeSpan.FromMilliseconds(900);

    private static nint _query;
    private static nint _counter;
    private static bool _initialised;
    private static bool _usable;

    private static TemperatureReading? _cached;
    private static DateTime _sampledAt = DateTime.MinValue;

    [LibraryImport("pdh.dll", EntryPoint = "PdhOpenQueryW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint PdhOpenQuery(string? dataSource, nint userData, out nint query);

    [LibraryImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint PdhAddEnglishCounter(nint query, string path, nint userData, out nint counter);

    [LibraryImport("pdh.dll")]
    private static partial uint PdhCollectQueryData(nint query);

    [LibraryImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")]
    private static partial uint PdhGetFormattedCounterArray(
        nint counter, uint format, ref uint bufferSize, out uint itemCount, nint buffer);

    /// <summary>
    /// PDH_FMT_COUNTERVALUE_ITEM_W. The value member is a union whose widest
    /// members are 8 bytes, so sequential layout lines this up exactly: pointer,
    /// status, padding, double.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct CounterValueItem
    {
        public nint NamePtr;
        public uint Status;
        public double Value;
    }

    internal static TemperatureReading Read()
    {
        lock (Gate)
        {
            if (_cached is not null && DateTime.UtcNow - _sampledAt < MaxAge) return _cached;

            var reading = Sample();
            _cached = reading;
            _sampledAt = DateTime.UtcNow;
            return reading;
        }
    }

    private static TemperatureReading Missing() => new("CPU zone", null, false, Unavailable);

    private static TemperatureReading Sample()
    {
        if (!EnsureQuery()) return Missing();

        if (PdhCollectQueryData(_query) != 0) return Missing();

        uint size = 0;
        var status = PdhGetFormattedCounterArray(_counter, PdhFmtDouble, ref size, out _, nint.Zero);
        if (status != PdhMoreData || size == 0) return Missing();

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(_counter, PdhFmtDouble, ref size, out var count, buffer) != 0
                || count == 0)
            {
                return Missing();
            }

            var stride = Marshal.SizeOf<CounterValueItem>();

            // More than one zone is possible. Report the hottest, which is the one
            // a user cares about, and name it so the number stays traceable.
            double? hottest = null;
            string? hottestZone = null;

            for (var i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<CounterValueItem>(buffer + (i * stride));
                if (item.Status != 0) continue;

                var celsius = (item.Value / 10.0) - 273.15;
                if (!Plausible(celsius)) continue;

                if (hottest is null || celsius > hottest)
                {
                    hottest = celsius;
                    hottestZone = Marshal.PtrToStringUni(item.NamePtr);
                }
            }

            var origin = hottestZone is null ? Unavailable : $"ACPI {hottestZone} via pdh.dll";
            return new TemperatureReading("CPU zone", hottest, false, origin);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>
    /// The counter reports deci-kelvin. A zone that is not populated reports a
    /// value that converts to something absurd, so anything outside the range a
    /// running laptop can physically be in is treated as no reading at all.
    /// </summary>
    private static bool Plausible(double celsius) => celsius is > -20 and < 150;

    private static bool EnsureQuery()
    {
        if (_initialised) return _usable;
        _initialised = true;

        try
        {
            if (PdhOpenQuery(null, nint.Zero, out _query) != 0) return false;
            if (PdhAddEnglishCounter(_query, CounterPath, nint.Zero, out _counter) != 0) return false;

            _usable = true;
        }
        catch (DllNotFoundException)
        {
            // pdh.dll ships with Windows; if it is missing, something is very wrong
            // elsewhere and this feature is the least of it.
            _usable = false;
        }
        catch (EntryPointNotFoundException)
        {
            _usable = false;
        }

        return _usable;
    }
}

/// <summary>
/// NVMe and SATA drive temperatures, through the storage stack rather than SMART.
///
/// The important detail is the zero in CreateFile's dwDesiredAccess. Opening
/// \\.\PhysicalDriveN for GENERIC_READ is a privileged operation and is why most
/// drive-temperature code demands administrator; opening it for *no* access still
/// permits metadata IOCTLs, and StorageDeviceTemperatureProperty is one of them.
/// That single difference is what keeps this on Islet's side of the house rule.
///
/// MSStorageDriver_ATAPISmartData is the usual alternative and is not used here:
/// on this machine it answers "the requested operation is not supported", because
/// it is an ATA passthrough class and the drive is NVMe.
/// </summary>
internal static partial class StorageTemperature
{
    private const uint IoctlStorageQueryProperty = 0x002D1400;
    private const uint StorageDeviceProperty = 0;
    private const uint StorageDeviceTemperatureProperty = 52;
    private const uint PropertyStandardQuery = 0;

    private const uint OpenExisting = 3;
    private const uint FileShareReadWrite = 3;
    private const int InvalidHandle = -1;

    // Header of STORAGE_TEMPERATURE_DATA_DESCRIPTOR, before the sensor array.
    private const int DescriptorHeaderSize = 24;

    private static readonly Lock Gate = new();
    private static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(10);

    private static IReadOnlyList<TemperatureReading>? _cached;
    private static DateTime _sampledAt = DateTime.MinValue;

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true,
        StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateFile(
        string fileName, uint access, uint share, nint security,
        uint disposition, uint flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(
        nint device, uint controlCode,
        byte[] input, int inputSize,
        byte[] output, int outputSize,
        out int bytesReturned, nint overlapped);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    internal static IReadOnlyList<TemperatureReading> ReadAll()
    {
        lock (Gate)
        {
            if (_cached is not null && DateTime.UtcNow - _sampledAt < MaxAge) return _cached;

            var readings = Sample();
            _cached = readings;
            _sampledAt = DateTime.UtcNow;
            return readings;
        }
    }

    private static List<TemperatureReading> Sample()
    {
        var readings = new List<TemperatureReading>(2);

        // Physical drive numbers are dense in practice, but a removed drive can
        // leave a gap, so scan a fixed small range rather than stopping at the
        // first miss.
        for (var index = 0; index < 8; index++)
        {
            var handle = CreateFile(
                $@"\\.\PhysicalDrive{index.ToString(CultureInfo.InvariantCulture)}",
                access: 0, FileShareReadWrite, nint.Zero, OpenExisting, 0, nint.Zero);

            if (handle == InvalidHandle) continue;

            try
            {
                var temperature = QueryTemperature(handle, out var warning, out var critical);
                if (temperature is null) continue;

                var model = QueryModel(handle);

                readings.Add(new TemperatureReading(
                    Name: model ?? $"Drive {index.ToString(CultureInfo.InvariantCulture)}",
                    Celsius: temperature,
                    NeedsAdministrator: false,
                    Origin: "StorageDeviceTemperatureProperty",
                    WarningCelsius: warning,
                    CriticalCelsius: critical));
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        return readings;
    }

    /// <summary>
    /// The composite temperature — sensor index 0 on an NVMe drive, which is the
    /// one the drive's own thermal management acts on. Extra sensors exist (this
    /// Samsung reports three) but they are not comparable between models, so the
    /// composite is what gets reported.
    /// </summary>
    private static double? QueryTemperature(nint handle, out double? warning, out double? critical)
    {
        warning = null;
        critical = null;

        var input = new byte[12];
        BitConverter.TryWriteBytes(input.AsSpan(0), StorageDeviceTemperatureProperty);
        BitConverter.TryWriteBytes(input.AsSpan(4), PropertyStandardQuery);

        var output = new byte[512];
        if (!DeviceIoControl(handle, IoctlStorageQueryProperty, input, input.Length,
                output, output.Length, out var returned, nint.Zero))
        {
            return null;
        }

        if (returned < DescriptorHeaderSize) return null;

        var descriptorSize = (int)BitConverter.ToUInt32(output, 4);
        var sensorCount = BitConverter.ToUInt16(output, 12);
        if (sensorCount == 0) return null;

        // The sensor struct carries padding that the public headers do not make
        // obvious (16 bytes here, not the 10 its fields add up to), so the stride
        // is derived from what the driver actually returned rather than assumed.
        // The fallback is the Version field, which is header plus one sensor.
        var usable = Math.Min(descriptorSize, returned);
        var stride = (usable - DescriptorHeaderSize) / sensorCount;
        if (stride is < 10 or > 64)
        {
            stride = (int)BitConverter.ToUInt32(output, 0) - DescriptorHeaderSize;
            if (stride is < 10 or > 64) return null;
        }

        critical = Plausible(BitConverter.ToInt16(output, 8));
        warning = Plausible(BitConverter.ToInt16(output, 10));

        for (var i = 0; i < sensorCount; i++)
        {
            var offset = DescriptorHeaderSize + (i * stride);
            if (offset + 4 > usable) break;

            if (BitConverter.ToUInt16(output, offset) != 0) continue;   // composite only

            return Plausible(BitConverter.ToInt16(output, offset + 2));
        }

        return null;
    }

    /// <summary>
    /// The drive's product id, so two drives in one machine are distinguishable.
    /// Null is a perfectly good answer; the caller falls back to the drive number.
    /// </summary>
    private static string? QueryModel(nint handle)
    {
        var input = new byte[12];
        BitConverter.TryWriteBytes(input.AsSpan(0), StorageDeviceProperty);
        BitConverter.TryWriteBytes(input.AsSpan(4), PropertyStandardQuery);

        var output = new byte[1024];
        if (!DeviceIoControl(handle, IoctlStorageQueryProperty, input, input.Length,
                output, output.Length, out var returned, nint.Zero))
        {
            return null;
        }

        // STORAGE_DEVICE_DESCRIPTOR.ProductIdOffset, an offset into this same
        // buffer; zero means the bus driver did not supply one.
        if (returned < 36) return null;
        var offset = (int)BitConverter.ToUInt32(output, 16);
        if (offset <= 0 || offset >= returned) return null;

        var end = offset;
        while (end < returned && output[end] != 0) end++;

        var text = Encoding.ASCII.GetString(output, offset, end - offset).Trim();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    /// <summary>
    /// The API's "not reported" marker is SHRT_MIN, and unimplemented sensors
    /// cheerfully report 0 °C. Neither is a temperature.
    /// </summary>
    private static double? Plausible(short raw) => raw is > 0 and < 150 ? raw : null;
}

/// <summary>
/// The ACPI battery, through the battery class driver.
///
/// All of this is unelevated. It is also the only way to get design capacity on
/// this machine: Win32_Battery reports DesignCapacity as null and root\wmi
/// BatteryStaticData fails outright, so battery health computed from WMI alone is
/// not possible here. IOCTL_BATTERY_QUERY_INFORMATION answers properly.
///
/// Battery temperature is asked for on every read. Most ACPI batteries, this one
/// included, return ERROR_INVALID_FUNCTION for that level and the reading stays
/// null forever. That is deliberate: it costs one IOCTL to be right on hardware
/// that does report it, rather than hard-coding "never".
/// </summary>
internal static partial class Battery
{
    private static readonly Guid BatteryClassGuid = new("72631e54-78a4-11d0-bcf7-00aa00b7b32a");

    private const uint IoctlBatteryQueryTag = 0x00294040;
    private const uint IoctlBatteryQueryInformation = 0x00294044;
    private const uint IoctlBatteryQueryStatus = 0x0029404C;

    private const uint LevelBatteryInformation = 0;
    private const uint LevelBatteryTemperature = 2;

    private const uint DigcfPresent = 0x02;
    private const uint DigcfDeviceInterface = 0x10;
    private const uint GenericReadWrite = 0xC0000000;
    private const uint FileShareReadWrite = 3;
    private const uint OpenExisting = 3;
    private const int InvalidHandle = -1;

    private const uint UnknownCapacity = 0xFFFFFFFF;
    private const uint UnknownVoltage = 0xFFFFFFFF;
    private const int UnknownRate = unchecked((int)0x80000000);

    private const uint CapabilityRelative = 0x40000000;

    private const uint PowerStateOnLine = 0x00000001;
    private const uint PowerStateDischarging = 0x00000002;
    private const uint PowerStateCharging = 0x00000004;

    private static readonly Lock Gate = new();
    private static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(2);

    private static BatteryReading? _cached;
    private static DateTime _sampledAt = DateTime.MinValue;

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInterfaceData
    {
        public int Size;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public nint Reserved;
    }

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", SetLastError = true)]
    private static partial nint SetupDiGetClassDevs(in Guid classGuid, nint enumerator, nint parent, uint flags);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiEnumDeviceInterfaces(
        nint deviceInfoSet, nint deviceInfoData, in Guid interfaceClassGuid,
        uint memberIndex, ref DeviceInterfaceData data);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInterfaceDetailW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiGetDeviceInterfaceDetail(
        nint deviceInfoSet, ref DeviceInterfaceData data, nint detail,
        uint detailSize, out uint required, nint deviceInfoData);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiDestroyDeviceInfoList(nint deviceInfoSet);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true,
        StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateFile(
        string fileName, uint access, uint share, nint security,
        uint disposition, uint flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(
        nint device, uint controlCode,
        byte[] input, int inputSize,
        byte[] output, int outputSize,
        out int bytesReturned, nint overlapped);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    internal static BatteryReading? Read()
    {
        lock (Gate)
        {
            if (_cached is not null && DateTime.UtcNow - _sampledAt < MaxAge) return _cached;

            var reading = Sample();

            // A null means "no battery", which does not change; it is still rate
            // limited so a desktop does not re-enumerate devices on every tick.
            _cached = reading;
            _sampledAt = DateTime.UtcNow;
            return reading;
        }
    }

    private static BatteryReading? Sample()
    {
        var set = SetupDiGetClassDevs(in BatteryClassGuid, nint.Zero, nint.Zero,
            DigcfPresent | DigcfDeviceInterface);
        if (set == InvalidHandle) return null;

        try
        {
            // The first battery that answers is the one a laptop UI means. A
            // machine with two would need a list, and nothing asks for that yet.
            for (uint index = 0; index < 4; index++)
            {
                var path = InterfacePath(set, index);
                if (path is null) break;

                var reading = ReadDevice(path);
                if (reading is not null) return reading;
            }

            return null;
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
    }

    private static string? InterfacePath(nint set, uint index)
    {
        var data = new DeviceInterfaceData
        {
            Size = Marshal.SizeOf<DeviceInterfaceData>(),
        };

        if (!SetupDiEnumDeviceInterfaces(set, nint.Zero, in BatteryClassGuid, index, ref data))
            return null;

        // Required-size call first; it is expected to fail with ERROR_INSUFFICIENT_BUFFER.
        SetupDiGetDeviceInterfaceDetail(set, ref data, nint.Zero, 0, out var required, nint.Zero);
        if (required == 0) return null;

        var buffer = Marshal.AllocHGlobal((int)required);
        try
        {
            // cbSize is the size of the fixed part of SP_DEVICE_INTERFACE_DETAIL_DATA_W,
            // not of the buffer: 8 when packing is 8, 6 when it is 2.
            Marshal.WriteInt32(buffer, nint.Size == 8 ? 8 : 6);

            if (!SetupDiGetDeviceInterfaceDetail(set, ref data, buffer, required, out _, nint.Zero))
                return null;

            return Marshal.PtrToStringUni(buffer + 4);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static BatteryReading? ReadDevice(string path)
    {
        var handle = CreateFile(path, GenericReadWrite, FileShareReadWrite, nint.Zero,
            OpenExisting, 0, nint.Zero);
        if (handle == InvalidHandle) return null;

        try
        {
            // Everything else is keyed on the tag, which changes when the battery
            // is swapped; a stale tag is how you read a battery that is not there.
            var tagInput = new byte[4];
            BitConverter.TryWriteBytes(tagInput.AsSpan(0), 1000u);     // ms to wait for a battery
            var tagOutput = new byte[4];

            if (!DeviceIoControl(handle, IoctlBatteryQueryTag, tagInput, tagInput.Length,
                    tagOutput, tagOutput.Length, out _, nint.Zero))
            {
                return null;
            }

            var tag = BitConverter.ToUInt32(tagOutput, 0);

            var information = new byte[36];
            if (!Query(handle, tag, LevelBatteryInformation, information)) return null;

            var capabilities = BitConverter.ToUInt32(information, 0);
            var designed = Capacity(BitConverter.ToUInt32(information, 12), capabilities);
            var fullCharged = Capacity(BitConverter.ToUInt32(information, 16), capabilities);
            var cycles = BitConverter.ToUInt32(information, 32);

            // The level most batteries refuse. ERROR_INVALID_FUNCTION here is the
            // normal, expected answer, not a bug to chase.
            double? temperature = null;
            var temperatureRaw = new byte[4];
            if (Query(handle, tag, LevelBatteryTemperature, temperatureRaw))
            {
                var celsius = (BitConverter.ToUInt32(temperatureRaw, 0) / 10.0) - 273.15;
                if (celsius is > -40 and < 150) temperature = celsius;
            }

            var statusInput = new byte[20];
            BitConverter.TryWriteBytes(statusInput.AsSpan(0), tag);
            var statusOutput = new byte[16];

            uint powerState = 0;
            int? remaining = null;
            double? volts = null;
            int? chargeRate = null;
            int? dischargeRate = null;

            if (DeviceIoControl(handle, IoctlBatteryQueryStatus, statusInput, statusInput.Length,
                    statusOutput, statusOutput.Length, out _, nint.Zero))
            {
                powerState = BitConverter.ToUInt32(statusOutput, 0);
                remaining = Capacity(BitConverter.ToUInt32(statusOutput, 4), capabilities);

                var millivolts = BitConverter.ToUInt32(statusOutput, 8);
                if (millivolts != UnknownVoltage) volts = millivolts / 1000.0;

                // One signed figure in the API: positive charges, negative
                // discharges. Split so a caller never has to remember the sign.
                var rate = BitConverter.ToInt32(statusOutput, 12);
                if (rate > 0 && rate != UnknownRate) chargeRate = rate;
                else if (rate < 0 && rate != UnknownRate) dischargeRate = -rate;
                else if (rate == 0 && (powerState & PowerStateCharging) != 0) chargeRate = 0;
                else if (rate == 0 && (powerState & PowerStateDischarging) != 0) dischargeRate = 0;
            }

            double? health = designed is > 0 && fullCharged is > 0
                ? fullCharged.Value * 100.0 / designed.Value
                : null;

            double? charge = fullCharged is > 0 && remaining is >= 0
                ? Math.Min(remaining.Value * 100.0 / fullCharged.Value, 100.0)
                : null;

            return new BatteryReading(
                TemperatureCelsius: temperature,
                ChargeRateMilliwatts: chargeRate,
                DischargeRateMilliwatts: dischargeRate,
                CycleCount: cycles is 0 or UnknownCapacity ? null : (int)cycles,
                DesignCapacityMilliwattHours: designed,
                FullChargeCapacityMilliwattHours: fullCharged,
                RemainingCapacityMilliwattHours: remaining,
                HealthPercent: health,
                ChargePercent: charge,
                Volts: volts,
                OnAcPower: (powerState & PowerStateOnLine) != 0,
                Charging: (powerState & PowerStateCharging) != 0,
                Discharging: (powerState & PowerStateDischarging) != 0);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static bool Query(nint handle, uint tag, uint level, byte[] output)
    {
        // BATTERY_QUERY_INFORMATION: tag, level, AtRate. Twelve bytes exactly —
        // the driver rejects anything else with ERROR_INVALID_USER_BUFFER.
        var input = new byte[12];
        BitConverter.TryWriteBytes(input.AsSpan(0), tag);
        BitConverter.TryWriteBytes(input.AsSpan(4), level);

        return DeviceIoControl(handle, IoctlBatteryQueryInformation, input, input.Length,
            output, output.Length, out _, nint.Zero);
    }

    /// <summary>
    /// Capacities are in mWh unless the battery declares BATTERY_CAPACITY_RELATIVE,
    /// in which case they are an arbitrary unit and must not be shown as energy.
    /// </summary>
    private static int? Capacity(uint raw, uint capabilities)
    {
        if (raw == UnknownCapacity) return null;
        if ((capabilities & CapabilityRelative) != 0) return null;
        if (raw > int.MaxValue) return null;
        return (int)raw;
    }
}
