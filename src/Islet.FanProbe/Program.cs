// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Management;
using System.Text;

namespace Islet.FanProbe;

/// <summary>
/// Finds out what this particular machine's firmware will tell us about its fans,
/// and writes it down.
///
/// It READS ONLY. It enumerates WMI classes, lists the methods they expose, and
/// queries sensor instances. It never invokes a BIOS method.
///
/// That restraint is the point. The projects that drive Omen and Victus fans do it
/// by posting opcodes at hpqBIntM — magic numbers like 0x2D for "set fan level" —
/// and those numbers mean different things on different boards. This machine's
/// board, 8BB2, is not one any of them list as supported. Firing an undocumented
/// opcode at the embedded controller of an unknown board, next to a discrete GPU
/// that needs those fans, is not a thing to do speculatively. So: find out what is
/// there first, then decide, with a human in the loop.
/// </summary>
internal static class Program
{
    private const string HpBiosNamespace = @"root\HP\InstrumentedBIOS";
    private const string WmiNamespace = @"root\wmi";

    [STAThread]
    private static int Main(string[] args)
    {
        // --serve turns this into the background helper Islet talks to. Everything
        // else is the one-shot probe that writes a report and exits.
        var serveAt = Array.FindIndex(args, a =>
            string.Equals(a, "--serve", StringComparison.OrdinalIgnoreCase));

        if (serveAt >= 0)
        {
            var pid = serveAt + 1 < args.Length &&
                      int.TryParse(args[serveAt + 1], CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : 0;

            // Fan WRITES are off unless this is passed, and Islet does not pass it.
            // See FanController's constructor and FAN-CONTROL.md: on this board
            // there is no way to confirm a fan write did anything, so the control
            // loop runs and decides but sends nothing. The flag exists so that
            // enabling it later is one deliberate, greppable change.
            var allowFanWrites = args.Any(a =>
                string.Equals(a, "--allow-fan-control", StringComparison.OrdinalIgnoreCase));

            return SensorServer.Serve(pid, allowFanWrites);
        }

        // The staged first conversation with this board's fan controller. Not part
        // of Islet: a person runs one stage, reads the report, and decides whether
        // there is going to be a next stage. See FanBringUp.
        var bringUpAt = Array.FindIndex(args, a =>
            string.Equals(a, "--fan-bringup", StringComparison.OrdinalIgnoreCase));

        if (bringUpAt >= 0)
        {
            var stage = bringUpAt + 1 < args.Length &&
                        int.TryParse(args[bringUpAt + 1], CultureInfo.InvariantCulture, out var which)
                ? which
                : 1;

            return FanBringUp.Run(stage);
        }

        var withOpcodes = args.Any(a =>
            string.Equals(a, "--read-opcodes", StringComparison.OrdinalIgnoreCase));

        var report = new StringBuilder();
        var ok = true;

        report.AppendLine("Islet fan probe");
        report.AppendLine("===============");
        report.AppendLine(CultureInfo.InvariantCulture, $"Run at {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        report.AppendLine(CultureInfo.InvariantCulture, $"Elevated: {IsElevated()}");
        report.AppendLine();
        report.AppendLine(withOpcodes
            ? "This probe sends READ commands only. Writes are unrepresentable in the code."
            : "This probe only reads WMI properties. It does not invoke a BIOS method.");
        report.AppendLine();

        Section(report, "Machine", () => Machine(report));
        Section(report, "HP BIOS numeric sensors (fans live here)", () => NumericSensors(report, ref ok));
        Section(report, "HP BIOS state sensors", () => StateSensors(report));
        Section(report, "ACPI thermal zones", () => ThermalZones(report));
        Section(report, "hpqBIntM — the BIOS method interface", () => MethodInterface(report));

        if (withOpcodes)
        {
            Section(report, "BIOS read commands", () => ReadCommands(report, ref ok));
        }
        else
        {
            report.AppendLine("BIOS read commands");
            report.AppendLine("------------------");
            report.AppendLine("  Not attempted. Run with --read-opcodes to send read commands.");
            report.AppendLine();
        }

        report.AppendLine();
        report.AppendLine("What this means");
        report.AppendLine("---------------");
        report.AppendLine(ok
            ? "The firmware answered. Anything listed above as a fan reading can be shown"
            + Environment.NewLine +
              "in Islet without ever writing to the BIOS. Setting a fan speed is a"
            + Environment.NewLine +
              "separate question and a separate decision."
            : "The firmware did not answer the sensor queries. Reading fan speeds on this"
            + Environment.NewLine +
              "board is not possible by this route, and writing to it would be worse.");

        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Islet", "fan-probe.txt");

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, report.ToString());
        }
        catch (Exception ex)
        {
            // Nowhere to log to and no console: a message box is the only way this
            // can reach anyone.
            _ = MessageBox(IntPtr.Zero, $"Could not write the probe report:\n{ex.Message}",
                "Islet fan probe", 0x10);
            return 2;
        }

        return ok ? 0 : 1;
    }

    private static void Section(StringBuilder report, string title, Action body)
    {
        report.AppendLine(title);
        report.AppendLine(new string('-', title.Length));
        try
        {
            body();
        }
        catch (Exception ex)
        {
            report.AppendLine(CultureInfo.InvariantCulture, $"  failed: {ex.Message}");
        }

        report.AppendLine();
    }

    private static void Machine(StringBuilder report)
    {
        foreach (var (cls, fields) in new[]
        {
            ("Win32_ComputerSystem", new[] { "Manufacturer", "Model", "SystemFamily" }),
            ("Win32_BaseBoard", ["Product", "Manufacturer"]),
            ("Win32_BIOS", ["SMBIOSBIOSVersion", "ReleaseDate"]),
        })
        {
            using var searcher = new ManagementObjectSearcher($"SELECT * FROM {cls}");
            foreach (var item in searcher.Get().Cast<ManagementObject>())
            {
                using (item)
                {
                    foreach (var field in fields)
                    {
                        var value = item[field];
                        if (value is not null)
                            report.AppendLine(CultureInfo.InvariantCulture, $"  {field,-20} {value}");
                    }
                }
            }
        }
    }

    private static void NumericSensors(StringBuilder report, ref bool ok)
    {
        var found = 0;
        try
        {
            using var searcher = new ManagementObjectSearcher(
                HpBiosNamespace, "SELECT * FROM HPBIOS_BIOSNumericSensor");

            foreach (var sensor in searcher.Get().Cast<ManagementObject>())
            {
                using (sensor)
                {
                    found++;
                    var name = sensor["Name"]?.ToString() ?? "(unnamed)";
                    var reading = sensor["CurrentReading"];
                    var units = sensor["BaseUnits"];
                    var type = sensor["SensorType"];

                    report.AppendLine(CultureInfo.InvariantCulture,
                        $"  {name,-34} reading={reading}  baseUnits={units}  sensorType={type}");

                    // BaseUnits 19 is RPM in the CIM schema HP follows here. Worth
                    // calling out, because that is the number a fan readout needs.
                    if (units is ushort u && u == 19)
                        report.AppendLine("      ^ revolutions per minute — this is a fan");
                }
            }
        }
        catch (ManagementException ex)
        {
            report.AppendLine(CultureInfo.InvariantCulture, $"  refused: {ex.Message.Trim()}");
            ok = false;
            return;
        }

        if (found == 0)
        {
            report.AppendLine("  the class exists but has no instances on this board");
            ok = false;
        }
    }

    private static void StateSensors(StringBuilder report)
    {
        using var searcher = new ManagementObjectSearcher(
            HpBiosNamespace, "SELECT * FROM HPBIOS_BIOSStateSensor");

        var found = 0;
        foreach (var sensor in searcher.Get().Cast<ManagementObject>())
        {
            using (sensor)
            {
                found++;
                report.AppendLine(CultureInfo.InvariantCulture,
                    $"  {sensor["Name"],-34} state={sensor["CurrentState"]}");
            }
        }

        if (found == 0) report.AppendLine("  none");
    }

    private static void ThermalZones(StringBuilder report)
    {
        using var searcher = new ManagementObjectSearcher(
            WmiNamespace, "SELECT * FROM MSAcpi_ThermalZoneTemperature");

        var found = 0;
        foreach (var zone in searcher.Get().Cast<ManagementObject>())
        {
            using (zone)
            {
                found++;
                // Tenths of a kelvin, which is a choice someone made in 1999.
                var raw = Convert.ToDouble(zone["CurrentTemperature"], CultureInfo.InvariantCulture);
                report.AppendLine(CultureInfo.InvariantCulture,
                    $"  {zone["InstanceName"],-44} {raw / 10 - 273.15:F1} °C");
            }
        }

        if (found == 0) report.AppendLine("  none exposed");
    }

    /// <summary>
    /// Lists what hpqBIntM offers, without calling any of it. Knowing the method
    /// signature is what makes a later, deliberate decision possible.
    /// </summary>
    private static void MethodInterface(StringBuilder report)
    {
        using var cls = new ManagementClass(
            new ManagementScope(WmiNamespace), new ManagementPath("hpqBIntM"), null);
        cls.Get();

        report.AppendLine("  methods:");
        foreach (var method in cls.Methods)
        {
            var inParams = method.InParameters is null
                ? "—"
                : string.Join(", ", method.InParameters.Properties
                    .Cast<PropertyData>()
                    .Select(p => $"{p.Type} {p.Name}"));

            report.AppendLine(CultureInfo.InvariantCulture, $"    {method.Name}({inParams})");
        }

        report.AppendLine();
        report.AppendLine("  NOT CALLED. These take an opcode, and opcodes differ by board.");
        report.AppendLine("  Boards known to work with the published opcode sets are Victus");
        report.AppendLine("  16-r1xxx and 15-fb0xxx. Check the board above before going further.");
    }

    /// <summary>
    /// Sends the read commands, one at a time, writing down every reply.
    ///
    /// On error handling: a non-zero return code is NOT a reason to stop. Code 3
    /// means "this board does not implement that command", which is the firmware
    /// answering politely, and stopping there would abandon the probe at the first
    /// unsupported entry and tell us nothing about the rest. What does stop it is
    /// an exception — a call that fails at the WMI or driver layer rather than
    /// being declined by the BIOS. That is the signal that something is wrong
    /// rather than merely absent.
    /// </summary>
    private static void ReadCommands(StringBuilder report, ref bool ok)
    {
        // Command type, description, data payload, output size. Reads only; see
        // BiosCalls.AllowedReads, which refuses anything else.
        var reads = new (uint Type, string What, byte[]? Data, int Size)[]
        {
            (0x10, "fan count",          [0x00, 0x00, 0x00, 0x00], 4),
            (0x2C, "fan type",           [0x00, 0x00, 0x00, 0x00], 128),
            (0x2D, "fan level (get)",    [0x00, 0x00, 0x00, 0x00], 128),
            (0x2F, "fan table (get)",    [0x00, 0x00, 0x00, 0x00], 128),
            (0x26, "max fan status",     [0x00, 0x00, 0x00, 0x00], 4),
            (0x23, "temperature",        [0x01, 0x00, 0x00, 0x00], 4),
            (0x35, "thermal throttling", [0x00, 0x04, 0x00, 0x00], 128),
            (0x28, "system design data", null, 128),
        };

        var answered = 0;

        foreach (var (type, what, data, size) in reads)
        {
            BiosCalls.Reply reply;
            try
            {
                reply = BiosCalls.Read(type, data, size);
            }
            catch (Exception ex)
            {
                report.AppendLine(CultureInfo.InvariantCulture,
                    $"  0x{type:X2} {what,-22} THREW: {ex.Message}");
                report.AppendLine("  Stopping here. A call that fails below the BIOS is not a");
                report.AppendLine("  'not supported' answer, and the rest is not worth risking.");
                ok = false;
                return;
            }

            report.AppendLine(CultureInfo.InvariantCulture,
                $"  0x{type:X2} {what,-22} {reply.Describe(),-28} {BiosCalls.Hex(reply.Data)}");

            if (reply.Ok) answered++;

            // Interpret the two that have a known, simple shape.
            if (reply.Ok && type == 0x10 && reply.Data is { Length: > 0 })
            {
                report.AppendLine(CultureInfo.InvariantCulture,
                    $"      → {reply.Data[0]} fan(s)");
            }

            if (reply.Ok && type == 0x2D && reply.Data is { Length: >= 2 })
            {
                report.AppendLine(CultureInfo.InvariantCulture,
                    $"      → fan 1 level {reply.Data[0]}, fan 2 level {reply.Data[1]} (×100 rpm)");
            }
        }

        report.AppendLine();
        report.AppendLine(CultureInfo.InvariantCulture,
            $"  {answered} of {reads.Length} commands answered successfully.");

        if (answered > 0) ok = true;
    }

    private static bool IsElevated()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(identity)
            .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int MessageBox(IntPtr hWnd, string text, string caption, uint type);
}
