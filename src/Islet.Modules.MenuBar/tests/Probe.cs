// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using Islet.Core;
using Islet.Modules.MenuBar;

namespace Islet.Modules.MenuBar.Tests;

/// <summary>
/// Not a check — a question. Reads every sensor the menu bar can draw and prints
/// what this particular machine answered, so "which of these actually work here"
/// is settled by the hardware rather than by hope.
///
/// It samples three times a second apart, because several of the readings are
/// rates and the first sample of a rate is always zero.
/// </summary>
internal static class Probe
{
    internal static void Run()
    {
        var options = new MenuBarOptions { Migrated = true };
        options.Sanitise();
        foreach (var kind in Readouts.Offered) options.For(kind).Enabled = true;

        var sampler = new MetricSampler();

        Console.WriteLine("Sampling. Rates and the background sensors need a few seconds.");

        MenuBarSample sample = sampler.Sample(options);

        for (var i = 0; i < 8; i++)
        {
            Thread.Sleep(1000);
            sample = sampler.Sample(options);
        }

        Console.WriteLine();
        Console.WriteLine("Raw sample");
        Console.WriteLine("----------");

        Line("CPU load", sample.CpuPercent);
        Line("CPU temperature °C", sample.CpuTempC);
        Line("GPU load", sample.GpuPercent);
        Line("GPU temperature °C", sample.GpuTempC);
        Line("Memory in use %", sample.MemoryInUsePercent);
        Line("Memory in use bytes", sample.MemoryInUseBytes);
        Line("Committed %", sample.MemoryCommittedPercent);
        Line("Committed bytes", sample.MemoryCommittedBytes);
        Line("Fixed drives found", sample.Drives.Count);

        foreach (var drive in sample.Drives)
        {
            Line($"  {drive.Letter}: used %", drive.UsedPercent);
            Line($"  {drive.Letter}: free bytes", drive.FreeBytes);
            Line($"  {drive.Letter}: total bytes", drive.TotalBytes);
            Line($"  {drive.Letter}: read B/s", drive.ReadBytesPerSecond);
            Line($"  {drive.Letter}: write B/s", drive.WriteBytesPerSecond);
        }

        Line("USB devices", sample.UsbCount);
        Line("USB names", sample.UsbNames.Count == 0 ? null : string.Join(", ", sample.UsbNames));
        Line("Network down B/s", sample.NetDownBytesPerSecond);
        Line("Network up B/s", sample.NetUpBytesPerSecond);
        Line("Fan rpm", sample.FanRpm);
        Line("Power W", sample.PowerWatts);
        Line("Battery %", sample.BatteryPercent);
        Line("Battery time", sample.BatteryTime);
        Line("Battery temperature °C", sample.BatteryTempC);
        Line("Peripheral battery %", sample.PeripheralPercent);
        Line("Peripheral name", sample.PeripheralName);
        Line("Bluetooth devices", sample.DeviceCount);

        // The two memory bases are alternatives, so the sampler only reads the
        // one that is selected. Take a second sample on the other footing.
        options.Memory = MemoryBasis.Committed;
        var committed = sampler.Sample(options);
        Line("Committed % (2nd pass)", committed.MemoryCommittedPercent);
        Line("Committed bytes (2nd pass)", committed.MemoryCommittedBytes);
        options.Memory = MemoryBasis.InUse;

        Console.WriteLine();
        Console.WriteLine("Supporting detail");
        Console.WriteLine("-----------------");
        Console.WriteLine("  nvidia-smi present      : " + Temperatures.HasNvidiaGpu);
        Console.WriteLine("  elevated helper running : " + Sensors.IsRunning);

        var zone = Temperatures.ReadCpuZone();
        Console.WriteLine($"  thermal zone            : {Describe(zone.Celsius)}  ({zone.Origin})");

        var battery = Temperatures.ReadBattery();
        Console.WriteLine("  ACPI battery            : " + (battery is null ? "none" : "present"));

        if (battery is not null)
        {
            Console.WriteLine("    temperature           : " + Describe(battery.TemperatureCelsius));
            Console.WriteLine("    charge rate mW        : " + Describe(battery.ChargeRateMilliwatts));
            Console.WriteLine("    discharge rate mW     : " + Describe(battery.DischargeRateMilliwatts));
            Console.WriteLine("    on AC                 : " + battery.OnAcPower);
        }

        foreach (var drive in Temperatures.ReadStorage())
        {
            Console.WriteLine($"  storage {drive.Name,-16}: {Describe(drive.Celsius)}");
        }

        var peripherals = Peripherals.Read();
        Console.WriteLine("  bluetooth connected     : " + Describe(peripherals.ConnectedCount));
        Console.WriteLine("  bluetooth battery       : " + Describe(peripherals.LowestBatteryPercent) +
                          "  " + (peripherals.LowestBatteryName ?? string.Empty));

        Console.WriteLine();
        Console.WriteLine("On the bar, everything switched on");
        Console.WriteLine("----------------------------------");

        foreach (var item in Readouts.Build(sample, options))
        {
            Console.WriteLine($"  {item.Label,-7} {item.Text,-22} band={item.Band}");
        }

        sampler.Stop();
    }

    private static void Line(string name, object? value) =>
        Console.WriteLine($"  {name,-24}: {Describe(value)}");

    private static string Describe(object? value) => value switch
    {
        null => "— not available",
        double d => d.ToString("0.##", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "?",
    };
}
