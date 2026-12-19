// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Islet.Modules.Display.Tests;

/// <summary>
/// Headless checks for the Display module.
///
/// Same shape as tests\Checks.cs in Islet.Core: a console program, no framework,
/// no packages. Nothing here opens a window, touches a monitor, writes to
/// %APPDATA% or goes near the network — the settings round trip works inside a
/// throwaway folder under %TEMP% and deletes it again. Safe to run while Islet is
/// live.
///
/// What it is really for: the DDC/CI range scaling. A monitor's brightness range
/// is rarely 0..100, and a percentage sent through unscaled is wrong on most
/// monitors *and silent about it*, because the monitor clamps the value and
/// reports success. There is no second monitor on the machine this was written on,
/// so that arithmetic would otherwise never be checked at all.
/// </summary>
internal static class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        ScaleChecks();
        RealMonitorRangeChecks();
        DimCapChecks();
        TargetChecks();
        OptionsChecks();

        Console.WriteLine();
        if (_failed == 0)
        {
            Console.WriteLine($"All {_passed} checks passed.");
            return 0;
        }

        Console.WriteLine($"{_passed} passed, {_failed} FAILED.");
        return 1;
    }

    // ------------------------------------------------------------------

    private static void ScaleChecks()
    {
        Section("Scaling a percentage into a monitor's own range");

        // The plain case, where the monitor happens to speak percentages.
        Eq("0% of 0..100", 0u, Brightness.ScaleToRange(0, 0, 100));
        Eq("50% of 0..100", 50u, Brightness.ScaleToRange(50, 0, 100));
        Eq("100% of 0..100", 100u, Brightness.ScaleToRange(100, 0, 100));

        // The ends must land exactly on the monitor's own ends. Rounding that puts
        // 100% at 99 leaves a monitor that will not quite reach full brightness.
        Eq("0% of 20..80 is the floor", 20u, Brightness.ScaleToRange(0, 20, 80));
        Eq("100% of 20..80 is the ceiling", 80u, Brightness.ScaleToRange(100, 20, 80));
        Eq("50% of 20..80 is the middle", 50u, Brightness.ScaleToRange(50, 20, 80));

        // Out-of-range input is clamped rather than wrapped or thrown.
        Eq("below zero clamps", 20u, Brightness.ScaleToRange(-40, 20, 80));
        Eq("above a hundred clamps", 80u, Brightness.ScaleToRange(250, 20, 80));

        // A monitor that reports nonsense must not produce nonsense.
        Eq("a single-value range", 50u, Brightness.ScaleToRange(73, 50, 50));
        Eq("an inverted range falls back to the floor", 90u, Brightness.ScaleToRange(10, 90, 10));
        Eq("a negative floor never goes below zero", 0u, Brightness.ScaleToRange(0, -5, -1));
    }

    private static void RealMonitorRangeChecks()
    {
        Section("Ranges real monitors report");

        // 0..54 is not invented: several Dell panels report exactly this, and it is
        // the case where passing a percentage straight through is most obviously
        // wrong — 100 would be clamped to 54 and look like it worked.
        Eq("100% of 0..54", 54u, Brightness.ScaleToRange(100, 0, 54));
        Eq("50% of 0..54", 27u, Brightness.ScaleToRange(50, 0, 54));
        Eq("1% of 0..54 rounds to the nearest step", 1u, Brightness.ScaleToRange(1, 0, 54));

        // Some monitors will not go dark at all and report a floor well above zero.
        Eq("0% of 30..100 is still 30", 30u, Brightness.ScaleToRange(0, 30, 100));

        // Every percentage must stay inside the monitor's range, for every range a
        // monitor might plausibly report. This is the property that matters: a value
        // outside the range is what makes a monitor ignore the call.
        var ranges = new[] { (0, 100), (0, 54), (20, 80), (30, 100), (0, 10), (5, 7), (0, 255) };
        var inRange = true;
        foreach (var (min, max) in ranges)
        {
            for (var percent = 0; percent <= 100; percent++)
            {
                var value = Brightness.ScaleToRange(percent, min, max);
                if (value >= (uint)min && value <= (uint)max) continue;

                inRange = false;
                Console.WriteLine($"      {percent}% of {min}..{max} gave {value}");
            }
        }

        Check("every percentage of every range lands inside it", inRange);

        // Monotonic: turning the slider up must never turn the monitor down.
        var monotonic = true;
        foreach (var (min, max) in ranges)
        {
            var previous = 0u;
            for (var percent = 0; percent <= 100; percent++)
            {
                var value = Brightness.ScaleToRange(percent, min, max);
                if (percent > 0 && value < previous) monotonic = false;
                previous = value;
            }
        }

        Check("a higher percentage is never a lower value", monotonic);
    }

    private static void DimCapChecks()
    {
        Section("The software sheet's cap");

        // The cap is the only thing standing between a slider and a screen nobody
        // can read, including the control that would undo it.
        Check("the sheet can never be fully opaque", DimOverlay.MaximumDim < 1.0);
        Check("the cap still leaves useful range", DimOverlay.MaximumDim >= 0.5);
    }

    private static void TargetChecks()
    {
        Section("What a screen reports it can do");

        Check("a screen with no route is not adjustable",
            !new BrightnessTarget("x", BrightnessKind.None, 0, 100).IsAdjustable);
        Check("the built-in panel is adjustable",
            new BrightnessTarget("x", BrightnessKind.Internal, 0, 100).IsAdjustable);
        Check("a DDC/CI monitor is adjustable",
            new BrightnessTarget("x", BrightnessKind.External, 0, 54).IsAdjustable);
    }

    private static void OptionsChecks()
    {
        Section("Settings round trip");

        var folder = Path.Combine(Path.GetTempPath(), "islet-display-checks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "display-settings.json");

        try
        {
            var options = new DisplayOptions { RestoreOnStart = true };
            var setting = options.For("screen-one");
            setting.Label = "Dell U2720Q";
            setting.Brightness = 42;
            setting.Dim = 0.25;

            Check("For creates a record on first use", options.Screens.ContainsKey("screen-one"));
            Check("For returns the same record twice",
                ReferenceEquals(setting, options.For("screen-one")));

            var json = JsonSerializer.Serialize(options);
            var back = JsonSerializer.Deserialize<DisplayOptions>(json);

            Check("it survives a round trip", back is not null);
            Check("the restore flag survives", back!.RestoreOnStart);
            Eq("the brightness survives", 42, back.For("screen-one").Brightness ?? -1);
            Eq("the label survives", "Dell U2720Q", back.For("screen-one").Label ?? "");
            Check("the dim survives", Math.Abs(back.For("screen-one").Dim - 0.25) < 0.0001);

            // A screen nobody has touched must come back blank rather than at zero
            // brightness, which would be a black panel on the next restore.
            Check("an unknown screen has no remembered brightness",
                back.For("never-seen").Brightness is null);
            Eq("an unknown screen has no dimming", 0.0, back.For("never-seen").Dim);

            // A corrupt file must not stop the module loading.
            File.WriteAllText(file, "{ this is not json");
            var corrupt = TryLoad(file);
            Check("a corrupt settings file falls back to defaults", corrupt is not null);
            Check("the fallback does not restore on start", corrupt is { RestoreOnStart: false });

            // An empty file is a different failure and must behave the same way.
            File.WriteAllText(file, "");
            Check("an empty settings file falls back too", TryLoad(file) is not null);

            // A file written by a newer version with fields we do not know must not
            // throw away the fields we do.
            File.WriteAllText(file,
                """{"RestoreOnStart":true,"SomethingNewer":5,"Screens":{"a":{"Brightness":7,"Unknown":1}}}""");
            var forward = TryLoad(file);
            Check("unknown fields are ignored", forward is { RestoreOnStart: true });
            Eq("known fields beside them still read", 7, forward!.For("a").Brightness ?? -1);
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (IOException) { /* a checker must not fail over its own litter */ }
        }
    }

    /// <summary>
    /// Reads a settings file the way the module does, without pointing the module
    /// at %APPDATA%. Mirrors DisplayOptions.Load's failure handling deliberately:
    /// the point is that a bad file produces defaults rather than an exception.
    /// </summary>
    private static DisplayOptions? TryLoad(string path)
    {
        try
        {
            var text = File.ReadAllText(path);
            return JsonSerializer.Deserialize<DisplayOptions>(text) ?? new DisplayOptions();
        }
        catch (JsonException)
        {
            return new DisplayOptions();
        }
    }

    // ---- helpers ----

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine(title);
        Console.WriteLine(new string('-', title.Length));
    }

    private static void Check(string what, bool ok)
    {
        if (ok) { _passed++; Console.WriteLine($"  ok    {what}"); }
        else { _failed++; Console.WriteLine($"  FAIL  {what}"); }
    }

    private static void Eq<T>(string what, T expected, T actual)
    {
        if (EqualityComparer<T>.Default.Equals(expected, actual))
        {
            _passed++;
            Console.WriteLine($"  ok    {what}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"  FAIL  {what}: expected {expected}, got {actual}");
        }
    }
}
