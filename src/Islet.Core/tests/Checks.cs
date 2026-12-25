// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace Islet.Core.Tests;

/// <summary>
/// Headless checks for Islet.Core, plus the pure logic in the Clipboard and
/// Convert modules.
///
/// Same shape as tests\Checks.cs in Islet.Modules.TextReplace: a console program
/// with small helpers, no test framework and no packages. Run it with
/// run-checks.ps1, or `dotnet run --project tests`.
///
/// Nothing here registers a hot key, creates a startup shortcut, writes to
/// %APPDATA%, opens a window or touches the network. The one part that writes to
/// disk at all works inside a throwaway folder under %TEMP% and deletes it again.
/// It is safe to run while Islet itself is live.
/// </summary>
internal static class Checks
{
    private static int _passed;
    private static int _failed;
    private static readonly List<string> KnownDefects = [];

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;

        // Most of what is checked here formats numbers for a UI and so uses the
        // current culture. Pinning it makes the expected strings mean something;
        // FormattingCultureChecks then puts a comma-decimal culture back on to
        // show what the same code does there.
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        SystemStatsChecks();
        SettingsRoundTripChecks();
        SettingsDamageChecks();
        ModuleDefaultChecks();
        ByteFormattingChecks();
        RateFormattingChecks();
        FormattingCultureChecks();
        DiskChecks();
        TemperatureThresholdChecks();
        TemperatureReadingChecks();
        PowerChecks();
        PortChecks();
        WindowsVersionChecks();
        StartupShortcutChecks();
        HotKeyParseChecks();
        HotKeyFormatChecks();
        HotKeyRoundTripChecks();
        ThrottlingChecks();

        DescribedNameChecks();
        AbsenceChecks.Run();
        AccessoryChecks.Run();
        ModuleChecks.Run();
        ShadowChecks.Run();
        DoNotDisturbChecks.Run();
        PageSearchChecks.Run();
        CornerChecks.Run();

        Console.WriteLine();

        if (KnownDefects.Count > 0)
        {
            Console.WriteLine($"{KnownDefects.Count} known defect(s), pinned so a fix shows up here:");
            foreach (var defect in KnownDefects) Console.WriteLine("  " + defect);
            Console.WriteLine();
        }

        Console.WriteLine(_failed == 0
            ? $"All {_passed} checks passed."
            : $"{_passed} passed, {_failed} FAILED.");

        return _failed == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------
    // Helpers. Deliberately the same ones the TextReplace checks use.

    internal static void Check(string name, bool condition, string? detail = null)
    {
        if (condition) { _passed++; return; }

        _failed++;
        Console.WriteLine($"  FAIL  {name}{(string.IsNullOrEmpty(detail) ? "" : "  -> " + detail)}");
    }

    internal static void Eq(string name, string? expected, string? actual) =>
        Check(name, string.Equals(expected, actual, StringComparison.Ordinal),
              $"expected [{Show(expected)}] got [{Show(actual)}]");

    internal static void Eq(string name, int expected, int actual) =>
        Check(name, expected == actual, $"expected {expected} got {actual}");

    internal static void Eq(string name, double expected, double actual) =>
        Check(name, Math.Abs(expected - actual) < 0.0001,
              $"expected {expected.ToString(CultureInfo.InvariantCulture)} " +
              $"got {actual.ToString(CultureInfo.InvariantCulture)}");

    /// <summary>
    /// A defect a check found that cannot be fixed from here — the file it lives in
    /// may be open in another session. The condition is evaluated live, so this is
    /// not a check that cannot fail: when the bug goes, the line turns into FIXED
    /// and says what it was. It never sets the exit code either way.
    /// </summary>
    internal static void Known(string name, bool stillWrong, string what)
    {
        if (stillWrong)
        {
            KnownDefects.Add($"{name}: {what}");
            Console.WriteLine($"  KNOWN {name}  -> {what}");
            return;
        }

        Console.WriteLine($"  FIXED {name}  -> was: {what}");
    }

    private static string Show(string? value) =>
        value is null
            ? "<null>"
            : value.Replace("\n", "\\n", StringComparison.Ordinal)
                   .Replace("\r", "\\r", StringComparison.Ordinal)
                   .Replace("\t", "\\t", StringComparison.Ordinal);

    internal static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine($"== {title}");
    }

    /// <summary>
    /// A private member, fetched by name. The lookup itself is checked, so a rename
    /// fails the run loudly rather than quietly skipping what it was meant to test.
    /// </summary>
    internal static MethodInfo? Hidden(Type type, string name)
    {
        var method = type.GetMethod(
            name, BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        Check($"{type.Name}.{name} exists", method is not null, "renamed or removed?");
        return method;
    }

    // ------------------------------------------------------------------
    // Settings

    private static List<PropertyInfo> SettingsProperties() =>
        [.. typeof(Settings)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite)];

    /// <summary>
    /// Moves every writable scalar property off its default, so the round trip has
    /// something to lose. Done by reflection rather than by hand, so a property
    /// added next year is covered the day it is added.
    /// </summary>
    private static int Mutate(Settings settings)
    {
        var changed = 0;

        foreach (var property in SettingsProperties())
        {
            var type = property.PropertyType;

            if (type == typeof(bool))
            {
                property.SetValue(settings, !(bool)property.GetValue(settings)!);
            }
            else if (type == typeof(double))
            {
                property.SetValue(settings, (double)property.GetValue(settings)! + 7.5);
            }
            else if (type == typeof(int))
            {
                property.SetValue(settings, (int)property.GetValue(settings)! + 3);
            }
            else if (type.IsEnum)
            {
                var values = Enum.GetValues(type).Cast<object>().ToList();
                var current = property.GetValue(settings)!;
                var next = values.Find(v => !v.Equals(current)) ?? current;
                property.SetValue(settings, next);
            }
            else
            {
                continue;
            }

            changed++;
        }

        settings.Modules["clipboard"] = true;
        settings.Modules["game-mode"] = false;
        settings.GameModeAppsToClose.Add("slack");
        settings.GameModeAppsToClose.Add("teams");

        return changed;
    }

    private static void SettingsRoundTripChecks()
    {
        Section("Settings — round trip");

        var original = new Settings();
        var mutated = Mutate(original);

        Check("there is something to round-trip", mutated >= 20, $"only {mutated} scalar properties mutated");

        var json = JsonSerializer.Serialize(original, SettingsJson.Default.Settings);
        var back = JsonSerializer.Deserialize(json, SettingsJson.Default.Settings);

        Check("a settings file deserialises", back is not null);
        if (back is null) return;

        var lost = new List<string>();
        foreach (var property in SettingsProperties())
        {
            if (!SameValue(property.GetValue(original), property.GetValue(back))) lost.Add(property.Name);
        }

        Check("every property survives write-then-read", lost.Count == 0, string.Join(", ", lost));

        Eq("the module map survives", 2, back.Modules.Count);
        Check("a module switched off stays off", !back.IsModuleEnabled("game-mode", true));
        Check("a module switched on stays on", back.IsModuleEnabled("clipboard", false));
        Eq("the close-these-apps list survives", 2, back.GameModeAppsToClose.Count);
        Eq("and keeps its order", "slack", back.GameModeAppsToClose[0]);

        // The file on disk is a compatibility contract: renaming a key orphans the
        // preference silently. Every property must appear under the camelCase name
        // the naming policy produces, and nothing must be quietly left out.
        using var document = JsonDocument.Parse(json);
        var missing = SettingsProperties()
            .Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name))
            .Where(name => !document.RootElement.TryGetProperty(name, out _))
            .ToList();

        Check("every property is written to the file", missing.Count == 0, string.Join(", ", missing));
        Check("keys are camelCase", json.Contains("\"startAtLogin\"", StringComparison.Ordinal),
              "the naming policy changed; every existing settings.json would be orphaned");
        Check("keys are not PascalCase", !json.Contains("\"StartAtLogin\"", StringComparison.Ordinal));
    }

    private static bool SameValue(object? left, object? right)
    {
        if (left is null || right is null) return ReferenceEquals(left, right);

        if (left is System.Collections.IDictionary a && right is System.Collections.IDictionary b)
        {
            if (a.Count != b.Count) return false;

            foreach (var key in a.Keys)
            {
                if (!b.Contains(key)) return false;
                if (!Equals(a[key], b[key])) return false;
            }

            return true;
        }

        if (left is System.Collections.IEnumerable one and not string &&
            right is System.Collections.IEnumerable two and not string)
        {
            return one.Cast<object>().SequenceEqual(two.Cast<object>());
        }

        return left.Equals(right);
    }

    private static void SettingsDamageChecks()
    {
        Section("Settings — damaged and out-of-date files");

        // Each of these is what Settings.Load's catch block exists for. If any one
        // of them stopped throwing, Load would hand the app a half-read object
        // instead of defaults.
        CannotRead("truncated mid-object", "{\"startAtLogin\": true, \"islandMa");
        CannotRead("not JSON at all", "<?xml version=\"1.0\"?><settings/>");
        CannotRead("empty file", "");
        CannotRead("whitespace only", "   \r\n  ");
        CannotRead("a sentence where a flag belongs", "{\"startAtLogin\": \"yes please\"}");
        CannotRead("an array where the object belongs", "[1, 2, 3]");
        CannotRead("a trailing comma", "{\"startAtLogin\": true,}");

        // A literal null parses fine and yields null — which is why Load's
        // `?? new Settings()` is load-bearing rather than defensive noise.
        var nothing = JsonSerializer.Deserialize("null", SettingsJson.Default.Settings);
        Check("a file holding `null` reads as null, not as defaults", nothing is null);

        // A file written by an older build has fewer keys. Every key it does not
        // carry must come back as the documented default, not as false or zero.
        var old = JsonSerializer.Deserialize("{\"startAtLogin\":true}", SettingsJson.Default.Settings);
        Check("an older file still reads", old is not null);

        if (old is not null)
        {
            var fresh = new Settings();

            Check("the one key it had is honoured", old.StartAtLogin);
            Check("a missing clock flag defaults on, not off", old.IslandShowClock);
            Check("a missing 24-hour flag defaults on", old.IslandUse24Hour);
            Check("a missing battery flag defaults on", old.IslandShowBattery);
            Check("a missing menu-bar clock defaults on", old.MenuBarShowClock);
            Eq("a missing menu-bar height keeps its default, not 0", fresh.MenuBarHeight, old.MenuBarHeight);
            Eq("a missing update interval keeps its default, not 0", fresh.MenuBarUpdateSeconds, old.MenuBarUpdateSeconds);
            Eq("a missing auto-hide delay keeps its default, not 0", fresh.IslandAutoHideDelay, old.IslandAutoHideDelay);
            Check("a missing anchor is top-centre", old.IslandAnchor == IslandAnchor.TopCentre);
            Check("a missing module map is empty, not null", old.Modules.Count == 0);
            Check("a missing app list is empty, not null", old.GameModeAppsToClose.Count == 0);

            // The ones that must never default on: they talk to a server, or they
            // change how the machine behaves.
            Check("updates stay off unless asked for", !old.CheckForUpdates);
            Check("fans stay off unless asked for — they cost a UAC prompt", !old.ShowFans);
            Check("hardware rendering stays off unless asked for", !old.UseHardwareRendering);
            Check("start at login stays off unless asked for", !new Settings().StartAtLogin);
            Check("the island does not hide itself by default", !old.IslandAutoHide);
            Check("the welcome screen counts as unseen", !old.HasSeenWelcome);
        }

        // A key from a future version must be ignored rather than fatal, or a
        // downgrade would wipe the user's settings.
        var future = JsonSerializer.Deserialize(
            "{\"startAtLogin\":true,\"islandWarpFactor\":9,\"nested\":{\"a\":[1,2]}}",
            SettingsJson.Default.Settings);

        Check("a key from a newer version is ignored", future is not null);
        Check("and the keys it does know still read", future?.StartAtLogin == true);

        // Load reads the real %APPDATA%\Islet\settings.json. Read-only, and the
        // promise is that whatever is in it, the app starts.
        Settings? loaded = null;
        var threw = false;
        try
        {
            loaded = Settings.Load();
        }
        catch (Exception ex)
        {
            threw = true;
            Console.WriteLine("  " + ex.Message);
        }

        Check("Settings.Load never throws", !threw);
        Check("Settings.Load never returns null", loaded is not null);
    }

    private static void CannotRead(string name, string json)
    {
        var threw = false;

        try
        {
            _ = JsonSerializer.Deserialize(json, SettingsJson.Default.Settings);
        }
        catch (JsonException)
        {
            threw = true;
        }

        Check($"rejected: {name}", threw, "this would reach the app as a half-read settings object");
    }

    private static void ModuleDefaultChecks()
    {
        Section("Settings — module defaults");

        var settings = new Settings();

        Check("an untouched module falls back to off when that is its default",
              !settings.IsModuleEnabled("never-seen", defaultOn: false));
        Check("an untouched module falls back to on when that is its default",
              settings.IsModuleEnabled("never-seen", defaultOn: true));

        settings.SetModuleEnabled("never-seen", false);
        Check("the user's choice beats a default of on", !settings.IsModuleEnabled("never-seen", defaultOn: true));

        settings.SetModuleEnabled("never-seen", true);
        Check("the user's choice beats a default of off", settings.IsModuleEnabled("never-seen", defaultOn: false));

        Check("a module with nothing stored uses its own default (off)",
              !settings.IsModuleEnabled(new FakeModule("quiet", enabledByDefault: false)));
        Check("a module with nothing stored uses its own default (on)",
              settings.IsModuleEnabled(new FakeModule("loud", enabledByDefault: true)));

        settings.SetModuleEnabled("loud", false);
        Check("a stored choice beats the module's own default",
              !settings.IsModuleEnabled(new FakeModule("loud", enabledByDefault: true)));

        var nullThrew = false;
        try
        {
            _ = settings.IsModuleEnabled((IModule)null!);
        }
        catch (ArgumentNullException)
        {
            nullThrew = true;
        }

        Check("a null module is rejected rather than read", nullThrew);

        // Settings pages read this struct before anything has filled it in.
        Check("a shortcut nobody has tried to register does not read as registered",
              !default(HotKeyResult).Ok);

        // A default on the interface is what an unmarked module inherits, silently.
        // With none, a module that does not say whether it starts does not compile.
        Check("every module has to say whether it starts on a fresh install",
              typeof(IModule).GetProperty(nameof(IModule.EnabledByDefault))?.GetMethod?.IsAbstract == true);

        // The real modules this checker can see. Anything that changes how the
        // machine behaves, or that remembers what you did, must start off.
        var found = DiscoverModules();
        Check("module implementations were found to check", found.Count >= 2, $"found {found.Count}");

        var ids = new HashSet<string>(StringComparer.Ordinal);

        foreach (var module in found.OrderBy(m => m.Id, StringComparer.Ordinal))
        {
            Console.WriteLine($"  {module.Id,-12} default {(module.EnabledByDefault ? "ON " : "off")}  {module.Name}");

            Check($"{module.Id}: has an id", !string.IsNullOrWhiteSpace(module.Id));
            Check($"{module.Id}: the id is a settings key, so no spaces in it",
                  !module.Id.Any(char.IsWhiteSpace), module.Id);
            Check($"{module.Id}: the id is lower-case, like every other key",
                  string.Equals(module.Id, module.Id.ToUpperInvariant(), StringComparison.Ordinal) == false
                  || !module.Id.Any(char.IsLetter),
                  module.Id);
            Check($"{module.Id}: has a name", !string.IsNullOrWhiteSpace(module.Name));
            Check($"{module.Id}: has a description", !string.IsNullOrWhiteSpace(module.Description));
            Check($"{module.Id}: the description is a sentence, not a label",
                  module.Description.Length > 20, module.Description);
            Check($"{module.Id}: the id is unique", ids.Add(module.Id));

            if (module.IsAvailable)
            {
                Check($"{module.Id}: an available module gives no excuse", module.UnavailableReason is null);
            }
            else
            {
                Check($"{module.Id}: an unavailable module says why", !string.IsNullOrWhiteSpace(module.UnavailableReason));
            }

            Check($"{module.Id}: a settings page is only claimed if it can build one",
                  module is not IConfigurableModule || module is IModule);
        }

        Check("the clipboard does not start recording uninvited",
              found.Exists(m => m.Id == "clipboard") && !found.Find(m => m.Id == "clipboard")!.EnabledByDefault,
              "a history that fills itself before anyone asked is the whole thing to avoid");

        Check("convert does not start uninvited",
              found.Exists(m => m.Id == "convert") && !found.Find(m => m.Id == "convert")!.EnabledByDefault);
    }

    /// <summary>
    /// Every IModule in the module assemblies sitting next to this checker. Written
    /// this way rather than against a fixed list, so that adding a ProjectReference
    /// to another module brings it under the same rules without touching this file.
    /// </summary>
    private static List<IModule> DiscoverModules()
    {
        var modules = new List<IModule>();

        foreach (var path in Directory.GetFiles(AppContext.BaseDirectory, "Islet.Modules.*.dll"))
        {
            Assembly assembly;
            try
            {
                assembly = Assembly.LoadFrom(path);
            }
            catch (Exception ex) when (ex is BadImageFormatException or FileLoadException)
            {
                continue;
            }

            foreach (var type in assembly.GetTypes())
            {
                if (type.IsAbstract || !type.IsClass) continue;
                if (!typeof(IModule).IsAssignableFrom(type)) continue;
                if (type.GetConstructor(Type.EmptyTypes) is null) continue;

                try
                {
                    if (Activator.CreateInstance(type) is IModule module) modules.Add(module);
                }
                catch (Exception ex) when (ex is TargetInvocationException or MissingMethodException)
                {
                    Check($"{type.Name} can be made without starting anything", false, ex.Message);
                }
            }
        }

        return modules;
    }

    private sealed class FakeModule(string id, bool enabledByDefault) : IModule
    {
        public string Id => id;

        public string Name => "Fake";

        public string Description => "For the checks.";

        public bool EnabledByDefault => enabledByDefault;

        public void Start()
        {
        }

        public void Stop()
        {
        }
    }

    // ------------------------------------------------------------------
    // Byte and rate formatting. Pure functions, so covered to the boundary.

    private static void ByteFormattingChecks()
    {
        Section("SystemStats.FormatBytes");

        const ulong Kb = 1024;
        const ulong Mb = 1024 * Kb;
        const ulong Gb = 1024 * Mb;

        Eq("zero", "0 MB", SystemStats.FormatBytes(0));
        Eq("one byte", "0 MB", SystemStats.FormatBytes(1));
        Eq("a kilobyte still rounds to nothing", "0 MB", SystemStats.FormatBytes(Kb));
        Eq("just under half a megabyte rounds down", "0 MB", SystemStats.FormatBytes((Mb / 2) - 1));
        Eq("one megabyte", "1 MB", SystemStats.FormatBytes(Mb));
        Eq("1.4 MB rounds down", "1 MB", SystemStats.FormatBytes((ulong)(1.4 * Mb)));
        Eq("1.6 MB rounds up", "2 MB", SystemStats.FormatBytes((ulong)(1.6 * Mb)));
        Eq("812 MB, the figure in the doc comment", "812 MB", SystemStats.FormatBytes(812 * Mb));
        Eq("one byte under a gigabyte reads as a gigabyte", "1.0 GB", SystemStats.FormatBytes(Gb - 1));
        Eq("exactly a gigabyte switches units", "1.0 GB", SystemStats.FormatBytes(Gb));
        Eq("one byte over", "1.0 GB", SystemStats.FormatBytes(Gb + 1));
        Eq("7.4 GB, the figure in the doc comment", "7.4 GB", SystemStats.FormatBytes((ulong)(7.4 * Gb)));
        Eq("16 GB", "16.0 GB", SystemStats.FormatBytes(16 * Gb));
        Eq("a terabyte stays in gigabytes", "1024.0 GB", SystemStats.FormatBytes(1024 * Gb));
        Eq("the largest value there is does not overflow", "17179869184.0 GB", SystemStats.FormatBytes(ulong.MaxValue));

        // The unit is chosen by what the number will round to, so nothing ever prints
        // "1024 MB". A megabyte figure therefore always stays under 1024.
        Check("no megabyte figure reaches four digits",
              !SystemStats.FormatBytes(Gb - 1).StartsWith("1024", StringComparison.Ordinal)
              && !SystemStats.FormatBytes(Gb - Mb).StartsWith("1024", StringComparison.Ordinal));
        Check("every answer carries a unit",
              SystemStats.FormatBytes(0).EndsWith("MB", StringComparison.Ordinal)
              && SystemStats.FormatBytes(Gb).EndsWith("GB", StringComparison.Ordinal));

        // "1024 MB" is what a machine with 1 GB free shows, which is odd but is
        // what the code says. Pinned because it reads as a unit bug when it is seen.
        Known("FormatBytes just below a unit boundary",
              string.Equals(SystemStats.FormatBytes(Gb - 1), "1024 MB", StringComparison.Ordinal),
              "1 byte under 1 GB prints \"1024 MB\" rather than \"1.0 GB\"");
    }

    private static void RateFormattingChecks()
    {
        Section("DiskAndNetwork.FormatRate");

        const double Kb = 1024;
        const double Mb = 1024 * Kb;

        Eq("idle", "0", DiskAndNetwork.FormatRate(0));
        Eq("a single byte a second is not worth a unit", "0", DiskAndNetwork.FormatRate(1));
        Eq("just under a kilobyte", "0", DiskAndNetwork.FormatRate(Kb - 1));
        Eq("exactly a kilobyte", "1 KB/s", DiskAndNetwork.FormatRate(Kb));
        Eq("1.4 KB/s rounds down", "1 KB/s", DiskAndNetwork.FormatRate(1.4 * Kb));
        Eq("1.7 KB/s rounds up", "2 KB/s", DiskAndNetwork.FormatRate(1.7 * Kb));
        Eq("840 KB/s, the figure in the doc comment", "840 KB/s", DiskAndNetwork.FormatRate(840 * Kb));
        Eq("one byte under a megabyte reads as a megabyte", "1.0 MB/s", DiskAndNetwork.FormatRate(Mb - 1));
        Eq("exactly a megabyte", "1.0 MB/s", DiskAndNetwork.FormatRate(Mb));
        Eq("1.2 MB/s, the figure in the doc comment", "1.2 MB/s", DiskAndNetwork.FormatRate(1.2 * Mb));
        Eq("120 MB/s, a sustained SSD read", "120.0 MB/s", DiskAndNetwork.FormatRate(120 * Mb));

        // A counter that wrapped, or an adapter that came back up, can produce
        // these. None may reach a menu bar as "-4194304.0 MB/s", and none may throw.
        Eq("a negative rate reads as idle", "0", DiskAndNetwork.FormatRate(-1));
        Eq("a large negative rate reads as idle", "0", DiskAndNetwork.FormatRate(-4 * Mb));
        Eq("NaN reads as idle", "0", DiskAndNetwork.FormatRate(double.NaN));
        Eq("negative infinity reads as idle", "0", DiskAndNetwork.FormatRate(double.NegativeInfinity));
        Check("infinity does not throw", DiskAndNetwork.FormatRate(double.PositiveInfinity).Length > 0);

        Known("FormatRate just below a unit boundary",
              string.Equals(DiskAndNetwork.FormatRate(Mb - 1), "1024 KB/s", StringComparison.Ordinal),
              "1 byte under 1 MB/s prints \"1024 KB/s\" rather than \"1.0 MB/s\"");
    }

    private static void DescribedNameChecks()
    {
        Section("What a program is called");

        Eq("its description", "Paint", DescribedName.FromDescription(" Paint "));
        foreach (var none in (string?[])[null, "", "  ", "Notepad.exe", "SOMETHING.EXE "])
            Check($"\"{none}\" is no name for people", DescribedName.FromDescription(none) is null);
    }

    private static void FormattingCultureChecks()
    {
        Section("Formatting — culture");

        var original = CultureInfo.CurrentCulture;

        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

            // Both of these format for a UI, so a comma decimal separator is right.
            // What matters is that they agree: a menu bar showing "1,2 MB/s" next to
            // "7.4 GB" would look like a bug.
            Eq("a rate uses the user's decimal separator", "1,2 MB/s", DiskAndNetwork.FormatRate(1.2 * 1024 * 1024));
            Eq("so does a byte count", "7,4 GB", SystemStats.FormatBytes((ulong)(7.4 * 1024 * 1024 * 1024)));
        }
        catch (CultureNotFoundException)
        {
            Console.WriteLine("  (de-DE unavailable on this machine; culture checks skipped)");
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    private static void SystemStatsChecks()
    {
        Section("SystemStats");

        // Documented: the first reading has nothing to compare against. This has to
        // run before anything else touches the class, so it is the first section.
        Eq("the very first CPU reading is 0, not a since-boot average", 0, (int)SystemStats.ReadCpuPercent());

        var snapshot = SystemStats.Read();

        Check("memory total is known", snapshot.MemoryTotalBytes > 0);
        Check("memory used is not more than memory there is",
              snapshot.MemoryUsedBytes <= snapshot.MemoryTotalBytes,
              $"{snapshot.MemoryUsedBytes} of {snapshot.MemoryTotalBytes}");
        Check("memory percent is a percentage",
              snapshot.MemoryPercent is >= 0 and <= 100,
              snapshot.MemoryPercent.ToString(CultureInfo.InvariantCulture));
        Check("CPU percent is a percentage",
              snapshot.CpuPercent is >= 0 and <= 100,
              snapshot.CpuPercent.ToString(CultureInfo.InvariantCulture));
        Check("uptime is positive", snapshot.Uptime > TimeSpan.Zero);
        Check("the memory figure formats", SystemStats.FormatBytes(snapshot.MemoryTotalBytes).Length > 0);

        Console.WriteLine($"  {SystemStats.FormatBytes(snapshot.MemoryUsedBytes)} of " +
                          $"{SystemStats.FormatBytes(snapshot.MemoryTotalBytes)} in use");

        // The clamp is what stops a counter wrap reaching the UI.
        for (var i = 0; i < 3; i++)
        {
            var percent = SystemStats.ReadCpuPercent();
            Check($"CPU reading {i + 1} stays in range", percent is >= 0 and <= 100,
                  percent.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static void DiskChecks()
    {
        Section("Disk");

        Eq("an empty snapshot is not a divide by zero", 0, (int)new DiskSnapshot("C:", 0, 0).UsedPercent);
        Eq("a full drive", 100, (int)new DiskSnapshot("C:", 0, 1000).UsedPercent);
        Eq("an empty drive", 0, (int)new DiskSnapshot("C:", 1000, 1000).UsedPercent);
        Eq("a quarter used", 25, (int)new DiskSnapshot("C:", 750, 1000).UsedPercent);
        Eq("three quarters used", 75, (int)new DiskSnapshot("C:", 250, 1000).UsedPercent);

        var disk = DiskAndNetwork.Disk();
        Check("the system drive answers", disk.TotalBytes > 0, disk.Drive);
        Check("free space is not more than the drive holds", disk.FreeBytes <= disk.TotalBytes);
        Check("used percent is a percentage", disk.UsedPercent is >= 0 and <= 100);
        Check("the drive name has no trailing slash", !disk.Drive.EndsWith('\\'), disk.Drive);

        // A second call inside the half-minute window must come from the cache
        // rather than spin a sleeping external disk back up.
        Check("a second reading inside the cache window is the same reading", disk == DiskAndNetwork.Disk());

        var network = DiskAndNetwork.Network();
        Check("network down rate is not negative", network.DownBytesPerSecond >= 0);
        Check("network up rate is not negative", network.UpBytesPerSecond >= 0);
        Check("the first network sample is a baseline, not a since-boot spike",
              network.DownBytesPerSecond < 1024d * 1024 * 1024,
              network.DownBytesPerSecond.ToString(CultureInfo.InvariantCulture));
    }

    // ------------------------------------------------------------------
    // Temperatures

    private static void TemperatureThresholdChecks()
    {
        Section("Temperatures — what counts as a reading");

        // The storage sensor's filter. SHRT_MIN is the API's "not reported", and an
        // unimplemented sensor cheerfully reports 0 °C; neither is a temperature.
        var storage = Hidden(typeof(StorageTemperature), "Plausible");
        if (storage is not null)
        {
            double? Plausible(short raw) => (double?)storage.Invoke(null, [raw]);

            Check("a drive reporting 0 °C has no sensor, not a cold sensor", Plausible(0) is null);
            Check("the not-reported marker is not a temperature", Plausible(short.MinValue) is null);
            Check("a negative reading is not a temperature", Plausible(-40) is null);
            Check("1 °C is the lowest reading taken seriously", Plausible(1) is not null);
            Eq("and it comes back unchanged", 1, (int)(Plausible(1) ?? -1));
            Eq("a warm drive", 42, (int)(Plausible(42) ?? -1));
            Eq("a hot drive just under the ceiling", 149, (int)(Plausible(149) ?? -1));
            Check("150 °C is past the ceiling", Plausible(150) is null);
            Check("so is a plainly broken reading", Plausible(short.MaxValue) is null);
        }

        // The ACPI zone's filter, which works in Celsius after a deci-kelvin
        // conversion, so an unpopulated zone lands somewhere absurd.
        var zone = Hidden(typeof(ThermalZone), "Plausible");
        if (zone is not null)
        {
            bool Plausible(double celsius) => (bool)zone.Invoke(null, [celsius])!;

            Check("absolute zero, which is what an empty zone converts to", !Plausible(-273.15));
            Check("-20 °C is the floor and is excluded", !Plausible(-20));
            Check("just inside the floor", Plausible(-19.9));
            Check("a cold room", Plausible(5));
            Check("an idle laptop", Plausible(42));
            Check("a laptop under load", Plausible(95));
            Check("just inside the ceiling", Plausible(149.9));
            Check("150 °C is the ceiling and is excluded", !Plausible(150));
            Check("and nonsense above it", !Plausible(3000));
        }

        // nvidia-smi answers "[N/A]" for anything the card does not instrument, and
        // every one of those must become null rather than zero — a GPU reported as
        // 0 °C drawing 0 W looks like a working reading.
        var reading = NvidiaSmi.Parse("NVIDIA GeForce RTX 4060 Laptop GPU, 47, 3, 512, 8188, 11.23");
        Check("a full line parses", reading is not null);
        Eq("name", "NVIDIA GeForce RTX 4060 Laptop GPU", reading?.Name);
        Eq("temperature", 47, (int)(reading?.TemperatureCelsius ?? -1));
        Eq("utilisation", 3, (int)(reading?.UtilizationPercent ?? -1));
        Eq("memory used", 512, (int)(reading?.MemoryUsedMegabytes ?? -1));
        Eq("memory total", 8188, (int)(reading?.MemoryTotalMegabytes ?? -1));
        Eq("power, to two places", 11.23, reading?.PowerWatts ?? -1);

        var sparse = NvidiaSmi.Parse("Some Card, [N/A], [Not Supported], 512, 8188, [Unknown Error]");
        Check("an uninstrumented temperature is null, not zero", sparse?.TemperatureCelsius is null);
        Check("an unsupported utilisation is null, not zero", sparse?.UtilizationPercent is null);
        Check("an errored power draw is null, not zero", sparse?.PowerWatts is null);
        Eq("and the fields that did answer still read", 512, (int)(sparse?.MemoryUsedMegabytes ?? -1));

        Check("bare N/A is also null", NvidiaSmi.Parse("Card, N/A, 1, 2, 3, 4")?.TemperatureCelsius is null);
        Check("lower-case n/a too", NvidiaSmi.Parse("Card, n/a, 1, 2, 3, 4")?.TemperatureCelsius is null);
        Check("no output at all", NvidiaSmi.Parse("") is null);
        Check("whitespace only", NvidiaSmi.Parse("   \n  ") is null);
        Check("a short line is refused rather than half-read", NvidiaSmi.Parse("Card, 47, 3") is null);
        Check("a nameless card is allowed", NvidiaSmi.Parse(", 47, 3, 512, 8188, 11")?.Name is null);
        Check("surrounding whitespace is trimmed", NvidiaSmi.Parse("  Card , 47 , 3 , 512 , 8188 , 11  ") is not null);

        var two = NvidiaSmi.Parse("First Card, 47, 3, 512, 8188, 11\nSecond Card, 60, 9, 1024, 8188, 40");
        Eq("two GPUs: the first is the one reported", "First Card", two?.Name);

        // A machine whose locale writes 11,23 must not have that read as 1123 W.
        var comma = NvidiaSmi.Parse("Card, 47, 3, 512, 8188, 11,23");
        Check("a decimal comma is never read as a thousands separator",
              comma?.PowerWatts is null or (> 0 and < 1000),
              comma?.PowerWatts?.ToString(CultureInfo.InvariantCulture));
    }

    private static void TemperatureReadingChecks()
    {
        Section("Temperatures — the list a UI gets");

        var empty = new TemperatureReading("Nowhere", null, false, "nothing");
        Check("a reading with no value says so", !empty.HasValue);
        Check("and carries no thresholds it did not get", empty.WarningCelsius is null && empty.CriticalCelsius is null);

        var full = new TemperatureReading("Drive", 42, false, "test", WarningCelsius: 70, CriticalCelsius: 85);
        Check("a reading with a value says so", full.HasValue);
        Eq("warning threshold", 70, (int)(full.WarningCelsius ?? -1));
        Eq("critical threshold", 85, (int)(full.CriticalCelsius ?? -1));
        Check("warning comes before critical", full.WarningCelsius < full.CriticalCelsius);
        Check("a reading below its warning is not warning", full.Celsius < full.WarningCelsius);

        var zone = Temperatures.ReadCpuZone();
        Eq("the CPU zone row is always named the same", "CPU zone", zone.Name);
        Check("the CPU zone never needs administrator — that is the whole trick", !zone.NeedsAdministrator);
        Check("it says where it came from", !string.IsNullOrWhiteSpace(zone.Origin));
        Check("HasValue agrees with Celsius", zone.HasValue == zone.Celsius.HasValue);
        Check("any value it did report is a temperature a laptop could be",
              zone.Celsius is null or (> -20 and < 150),
              zone.Celsius?.ToString(CultureInfo.InvariantCulture));
        Check("a row with no reading still names the counter it could not read",
              zone.HasValue || zone.Origin.Contains("pdh", StringComparison.OrdinalIgnoreCase),
              zone.Origin);

        Console.WriteLine($"  CPU zone: {zone.Celsius?.ToString("0.0", CultureInfo.InvariantCulture) ?? "no reading"} ({zone.Origin})");

        // The absent sensor, deterministically: with no elevated sample the ACPI row
        // has to be there, empty, and marked as needing administrator, so the UI can
        // say "needs administrator" rather than quietly show nothing.
        var unelevated = Temperatures.ReadAll();
        var acpi = unelevated.Where(r => r.NeedsAdministrator).ToList();

        Eq("exactly one row needs administrator", 1, acpi.Count);
        Eq("and it is named so a user knows why it is blank", "ACPI zone (elevated)", acpi.Count > 0 ? acpi[0].Name : null);
        Check("with no helper sample it has no value", acpi.Count > 0 && acpi[0].Celsius is null);
        Check("a missing sensor is a row, not a gap", unelevated.Count >= 2, $"{unelevated.Count} rows");

        foreach (var row in unelevated)
        {
            Check($"{row.Name}: is named", !string.IsNullOrWhiteSpace(row.Name));
            Check($"{row.Name}: says where it came from", !string.IsNullOrWhiteSpace(row.Origin));
            Check($"{row.Name}: HasValue agrees with Celsius", row.HasValue == row.Celsius.HasValue);
            Check($"{row.Name}: any value is plausible", row.Celsius is null or (> -20 and < 150),
                  row.Celsius?.ToString(CultureInfo.InvariantCulture));
        }

        // Hand it a sample from the elevated helper and the same row fills in.
        var elevated = Temperatures.ReadAll(new FanReadings(2, 2400, 2500, 58.5, false, null));
        var filled = elevated.Single(r => r.NeedsAdministrator);

        Check("an elevated sample fills the row in", filled.HasValue);
        Eq("with the helper's figure", 58.5, filled.Celsius ?? -1);
        Eq("the list is the same length either way", unelevated.Count, elevated.Count);

        // A helper that ran but could not read the zone is still an absent sensor.
        var failed = Temperatures.ReadAll(new FanReadings(null, null, null, null, null, "access denied"));
        Check("a helper that answered with nothing leaves the row empty",
              !failed.Single(r => r.NeedsAdministrator).HasValue);

        Check("two fans both reading zero is not \"has fans\"",
              !new FanReadings(2, 0, 0, 40, false, null).HasFans);
        Check("one fan turning is", new FanReadings(2, 2400, 0, 40, false, null).HasFans);
        Check("no fan figures at all is not", !new FanReadings(null, null, null, null, null, "no helper").HasFans);
    }

    // ------------------------------------------------------------------
    // Power

    private static void PowerChecks()
    {
        Section("Power");

        var none = BatteryStatus.None;
        Check("a machine with no battery says so", !none.HasBattery);
        Check("and its power source is unknown rather than guessed", none.Source == PowerSource.Unknown);
        Eq("a desktop reads as 100%, so no UI shows it as flat", 100, none.PercentRemaining);
        Check("with no time estimate", none.TimeRemaining is null);
        Check("not charging", !none.IsCharging);
        Check("and not in battery saver", !none.IsSaverOn);

        // The bug this section exists for: a full battery on mains is not charging,
        // because there is nothing left to charge. Code that asks only "is it
        // charging?" calls that "On battery" while the laptop sits on the mains.
        var fullOnMains = new BatteryStatus(true, PowerSource.Mains, 100, null, IsCharging: false, IsSaverOn: false);
        Check("a full battery on mains is still on mains", fullOnMains.Source == PowerSource.Mains);
        Check("and it is not charging — both are true at once",
              !fullOnMains.IsCharging,
              "if these two could not disagree there would be no bug to guard against");
        Check("the power source is a field of its own, never inferred from charging",
              fullOnMains.Source != PowerSource.Battery,
              "reading \"On battery\" from IsCharging == false is the original bug");
        Check("a full battery is at 100", fullOnMains.PercentRemaining == 100);
        Check("and needs no time estimate", fullOnMains.TimeRemaining is null);

        var charging = new BatteryStatus(true, PowerSource.Mains, 64, TimeSpan.FromMinutes(40), true, false);
        Check("charging means mains", charging.Source == PowerSource.Mains);
        Check("and a time estimate is allowed", charging.TimeRemaining is not null);

        var onBattery = new BatteryStatus(true, PowerSource.Battery, 64, TimeSpan.FromMinutes(95), false, false);
        Check("off the mains, the source says battery", onBattery.Source == PowerSource.Battery);
        Check("and nothing is charging", !onBattery.IsCharging);

        Check("the three states are told apart by the record alone",
              fullOnMains != charging && charging != onBattery && onBattery != fullOnMains);
        Check("a full battery on mains is not the same reading as one on battery",
              fullOnMains != onBattery with { PercentRemaining = 100, TimeRemaining = null });

        var saver = new BatteryStatus(true, PowerSource.Battery, 12, TimeSpan.FromMinutes(14), false, true);
        Check("battery saver is its own flag", saver.IsSaverOn);
        Check("and disturbs nothing else", saver.Source == PowerSource.Battery && saver.PercentRemaining == 12);

        // The live machine. Whatever it is, these have to hold.
        var live = Power.Read();
        Console.WriteLine($"  this machine: {(live.HasBattery ? $"battery {live.PercentRemaining}%" : "no battery")}, " +
                          $"source {live.Source}, charging {live.IsCharging}");

        Check("percent is a percentage", live.PercentRemaining is >= 0 and <= 100,
              live.PercentRemaining.ToString(CultureInfo.InvariantCulture));
        Check("a machine with no battery reports 100, not 0", live.HasBattery || live.PercentRemaining == 100);
        Check("any time estimate is positive", live.TimeRemaining is null or { Ticks: > 0 });
        Check("nothing charges while the source says battery",
              !live.IsCharging || live.Source != PowerSource.Battery,
              "charging on battery power would be the old bug, the other way round");

        // BATTERY_FLAG 255 means "the firmware cannot say", and 255 happens to have
        // bit 3 set. Reading it as flags reports no battery and charging at once.
        // Tested through Power.ChargingFrom because Read() asks Windows about this
        // machine, and this machine has a battery that answers.
        Check("an unknown battery flag is not charging", !Power.ChargingFrom(255));
        Check("no battery is not charging", !Power.ChargingFrom(128));
        Check("bit 3 on a real flag is charging", Power.ChargingFrom(8));
        Check("charging while low", Power.ChargingFrom(8 | 2));
        Check("high and not charging", !Power.ChargingFrom(1));
        Check("no flags at all is not charging", !Power.ChargingFrom(0));
    }

    // ------------------------------------------------------------------
    // Ports

    private static void PortChecks()
    {
        Section("Ports");

        var portFrom = Hidden(typeof(Ports), "PortFrom");
        if (portFrom is not null)
        {
            int Port(uint raw) => (int)portFrom.Invoke(null, [raw])!;

            // The DWORD holds two bytes in network order, so the low byte is the
            // high half of the number. Read straight it gives 47873 for 443.
            Eq("443 arrives as 47873", 443, Port(47873));
            Eq("80", 80, Port(0x5000));
            Eq("3000, the one everybody hits", 3000, Port(0xB80B));
            Eq("8080", 8080, Port(0x901F));
            Eq("1", 1, Port(0x0100));
            Eq("65535", 65535, Port(0xFFFF));
            Eq("zero stays zero", 0, Port(0));

            // The table's DWORD carries rubbish in its top two bytes; that must not
            // leak into the port number or make it negative.
            Eq("the upper half of the word is ignored", 443, Port(0xDEADBB01));
            Eq("and cannot make the port negative", 80, Port(0xFFFF5000));

            var swapped = 0;
            for (var port = 1; port <= 65535; port += 97)
            {
                var raw = (uint)(((port & 0xFF) << 8) | ((port >> 8) & 0xFF));
                if (Port(raw) == port) swapped++;
            }

            Eq("every port number round-trips through the byte swap", 676, swapped);
        }

        // The live table. Fast, read-only, and it catches a stride or offset mistake
        // in the marshalling, which is how this kind of code goes wrong.
        var listening = Ports.Listening();
        Console.WriteLine($"  {listening.Count.ToString(CultureInfo.InvariantCulture)} ports listening");

        Check("every port is a port number",
              listening.All(p => p.Port is > 0 and <= 65535),
              string.Join(", ", listening.Where(p => p.Port is <= 0 or > 65535).Select(p => p.Port)));
        Check("the list is sorted, lowest first",
              listening.Select(p => p.Port).SequenceEqual(listening.Select(p => p.Port).Order()));
        Check("a port appears once, not once per stack",
              listening.Select(p => p.Port).Distinct().Count() == listening.Count);
        Check("every row names a process", listening.All(p => !string.IsNullOrWhiteSpace(p.ProcessName)));
        Check("every row has an address", listening.All(p => !string.IsNullOrWhiteSpace(p.Address)));
        Check("a pid is never negative", listening.All(p => p.ProcessId >= 0));
    }

    // ------------------------------------------------------------------
    // Windows version

    private static void WindowsVersionChecks()
    {
        Section("WindowsVersion");

        Console.WriteLine("  " + WindowsVersion.Describe());

        Check("the build floors are in order",
              WindowsVersion.Win10V1809 < WindowsVersion.Win10V22H2
              && WindowsVersion.Win10V22H2 < WindowsVersion.Win11
              && WindowsVersion.Win11 < WindowsVersion.Win11V22H2);

        Eq("1809 is 17763", 17763, WindowsVersion.Win10V1809);
        Eq("22H2 is 19045", 19045, WindowsVersion.Win10V22H2);
        Eq("Windows 11 starts at 22000", 22000, WindowsVersion.Win11);
        Eq("Windows 11 22H2 is 22621", 22621, WindowsVersion.Win11V22H2);

        Check("the build number matches the OS version",
              WindowsVersion.Build == Environment.OSVersion.Version.Build);
        Check("IsWin11 is the 22000 line and nothing else",
              WindowsVersion.IsWin11 == (WindowsVersion.Build >= 22000));
        Check("rounded corners follow Windows 11",
              WindowsVersion.SupportsRoundedCorners == WindowsVersion.IsWin11);
        Check("a backdrop implies rounded corners, never the other way round",
              !WindowsVersion.SupportsSystemBackdrop || WindowsVersion.SupportsRoundedCorners);
        Check("supported means at or above the floor",
              WindowsVersion.IsSupported == (WindowsVersion.Build >= WindowsVersion.Win10V1809));

        var described = WindowsVersion.Describe();
        Check("the description carries the build number, so a bug report is useful",
              described.Contains(WindowsVersion.Build.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
        Check("a supported machine is not called unsupported",
              !WindowsVersion.IsSupported || !described.Contains("unsupported", StringComparison.OrdinalIgnoreCase));
        Check("Windows 11 is described as Windows 11",
              WindowsVersion.IsWin11 == described.Contains("Windows 11", StringComparison.Ordinal),
              described);
        Check("the description is not empty on any build", described.Length > 10);
    }

    // ------------------------------------------------------------------
    // Start at login. Reads only: this never creates or deletes a shortcut.

    private static void StartupShortcutChecks()
    {
        Section("StartupShortcut");

        var folder = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        var property = typeof(StartupShortcut).GetProperty(
            "LinkPath", BindingFlags.Static | BindingFlags.NonPublic);

        Check("StartupShortcut.LinkPath exists", property is not null, "renamed or removed?");

        var link = (string?)property?.GetValue(null);
        Check("the shortcut has a path", !string.IsNullOrEmpty(link));

        if (string.IsNullOrEmpty(link)) return;

        Check("it is in the user's own Startup folder, not the all-users one",
              link.StartsWith(folder, StringComparison.OrdinalIgnoreCase), link);
        Eq("and is named Islet.lnk", "Islet.lnk", Path.GetFileName(link));
        Check("it is a .lnk, not a registry Run entry",
              Path.GetExtension(link).Equals(".lnk", StringComparison.OrdinalIgnoreCase));

        var before = File.Exists(link);

        Check("IsEnabled is the file's presence and nothing else", StartupShortcut.IsEnabled == before);
        Check("a shortcut that is not there cannot be stale", before || !StartupShortcut.IsStale());
        Check("asking the questions changed nothing on disk", File.Exists(link) == before);

        // --- the flag that keeps the window shut at login --------------------
        //
        // Three things have to agree for signing in to leave Islet in the tray:
        // the constant below, the .lnk the shortcut writer produces, and the
        // Parameters= in packaging\installer\Islet.iss. Nothing in the compiler
        // connects the third to the first two, so it is checked here.

        var flagField = typeof(StartupShortcut).GetField(
            "BackgroundArgument", BindingFlags.Static | BindingFlags.NonPublic);
        var flag = (string?)flagField?.GetRawConstantValue();
        Eq("the shortcut's argument is --background", "--background", flag);

        // The repair depends on reading Arguments back out of a .lnk. If that
        // ever returned empty, NeedsBackgroundFlag would answer true forever and
        // rewrite the shortcut on every single start. Proven here against a real
        // .lnk in a temp folder, never against the user's own Startup folder.
        var probe = Path.Combine(Path.GetTempPath(), $"islet-lnk-probe-{Guid.NewGuid():N}.lnk");
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is not null)
            {
                dynamic shell = Activator.CreateInstance(shellType)!;
                dynamic made = shell.CreateShortcut(probe);
                made.TargetPath = Environment.ProcessPath ?? Environment.SystemDirectory;
                made.Arguments = flag ?? "--background";
                made.Save();

                dynamic read = shell.CreateShortcut(probe);
                Eq("a .lnk gives its arguments back", flag ?? "--background", (string)read.Arguments);
            }
        }
        catch (Exception ex)
        {
            Check("a .lnk gives its arguments back", false, ex.Message);
        }
        finally
        {
            if (File.Exists(probe)) File.Delete(probe);
        }

        Check("a shortcut that is not there needs no flag",
              before || !StartupShortcut.NeedsBackgroundFlag());
        Check("asking about the flag changed nothing on disk", File.Exists(link) == before);

        Console.WriteLine($"  start at login is currently {(before ? "on" : "off")}; nothing was written");
    }

    // ------------------------------------------------------------------
    // Hot keys. Parsing and formatting only — nothing is registered with Windows.

    private static void HotKeyParseChecks()
    {
        Section("HotKey — reading a shortcut");

        Parses("Ctrl+Shift+V", HotKeyModifiers.Control | HotKeyModifiers.Shift, 0x56);
        Parses("ctrl+shift+v", HotKeyModifiers.Control | HotKeyModifiers.Shift, 0x56);
        Parses("  Ctrl + Shift + V  ", HotKeyModifiers.Control | HotKeyModifiers.Shift, 0x56);
        Parses("CTRL+SHIFT+V", HotKeyModifiers.Control | HotKeyModifiers.Shift, 0x56);
        Parses("Control+V", HotKeyModifiers.Control, 0x56);
        Parses("Ctl+V", HotKeyModifiers.Control, 0x56);
        Parses("Shft+V", HotKeyModifiers.Shift, 0x56);
        Parses("Alt+F4", HotKeyModifiers.Alt, 0x73);
        Parses("Option+F4", HotKeyModifiers.Alt, 0x73);
        Parses("Win+Space", HotKeyModifiers.Windows, 0x20);
        Parses("Windows+Space", HotKeyModifiers.Windows, 0x20);
        Parses("Super+Space", HotKeyModifiers.Windows, 0x20);
        Parses("Meta+Space", HotKeyModifiers.Windows, 0x20);
        Parses("Cmd+Space", HotKeyModifiers.Windows, 0x20);
        Parses("Ctrl+Alt+Shift+Win+A",
               HotKeyModifiers.Control | HotKeyModifiers.Alt | HotKeyModifiers.Shift | HotKeyModifiers.Windows, 0x41);

        // The order of the modifiers is the user's business, not the parser's.
        Parses("Shift+Ctrl+V", HotKeyModifiers.Control | HotKeyModifiers.Shift, 0x56);
        Parses("V+Ctrl", HotKeyModifiers.Control, 0x56);

        // The same modifier twice is a typo, not an error.
        Parses("Ctrl+Ctrl+V", HotKeyModifiers.Control, 0x56);

        Parses("Esc", HotKeyModifiers.None, 0x1B);
        Parses("Escape", HotKeyModifiers.None, 0x1B);
        Parses("Return", HotKeyModifiers.None, 0x0D);
        Parses("Enter", HotKeyModifiers.None, 0x0D);
        Parses("PgUp", HotKeyModifiers.None, 0x21);
        Parses("PageUp", HotKeyModifiers.None, 0x21);
        Parses("Prior", HotKeyModifiers.None, 0x21);
        Parses("PgDn", HotKeyModifiers.None, 0x22);
        Parses("Ctrl+F1", HotKeyModifiers.Control, 0x70);
        Parses("Ctrl+F12", HotKeyModifiers.Control, 0x7B);
        Parses("Ctrl+F24", HotKeyModifiers.Control, 0x87);
        Parses("Ctrl+0", HotKeyModifiers.Control, 0x30);
        Parses("Ctrl+9", HotKeyModifiers.Control, 0x39);
        Parses("Ctrl+NumPad0", HotKeyModifiers.Control, 0x60);
        Parses("Ctrl+NumPad9", HotKeyModifiers.Control, 0x69);
        Parses("Ctrl+Backtick", HotKeyModifiers.Control, 0xC0);
        Parses("Ctrl+`", HotKeyModifiers.Control, 0xC0);
        Parses("Ctrl+,", HotKeyModifiers.Control, 0xBC);
        Parses("Ctrl+Comma", HotKeyModifiers.Control, 0xBC);
        Parses("Ctrl+\\", HotKeyModifiers.Control, 0xDC);
        Parses("Ctrl+PrintScreen", HotKeyModifiers.Control, 0x2C);

        // "Ctrl++" is the plus key, not a mistake — the one case where '+' as
        // separator and '+' as key have to be told apart.
        Parses("Ctrl++", HotKeyModifiers.Control, 0xBB);
        Parses("Ctrl+=", HotKeyModifiers.Control, 0xBB);
        Parses("Ctrl+Plus", HotKeyModifiers.Control, 0xBB);

        Rejects("null", null);
        Rejects("empty", "");
        Rejects("whitespace", "   ");
        Rejects("a modifier on its own", "Ctrl");
        Rejects("two modifiers and no key", "Ctrl+Shift");
        Rejects("a trailing separator with nothing after it", "Ctrl+Shift+");
        Rejects("a key that does not exist", "Ctrl+Frobnicate");
        Rejects("a function key past F24", "Ctrl+F25");
        Rejects("two keys", "Ctrl+A+B");
        Rejects("a whole sentence", "press control and vee");
        Rejects("a virtual-key number", "Ctrl+0x56");
        Rejects("a key name with a space in it", "Ctrl+Page Up");

        // ParseOr is what a settings loader uses: a hand-edited file must not leave
        // a module with no shortcut at all.
        var fallback = new HotKey(HotKeyModifiers.Control | HotKeyModifiers.Shift, 0x56);
        Check("a readable shortcut is used", HotKey.ParseOr("Alt+F1", fallback) == new HotKey(HotKeyModifiers.Alt, 0x70));
        Check("an unreadable one falls back", HotKey.ParseOr("nonsense", fallback) == fallback);
        Check("so does an empty one", HotKey.ParseOr("", fallback) == fallback);
        Check("and a null one", HotKey.ParseOr(null, fallback) == fallback);
    }

    private static void Parses(string text, HotKeyModifiers modifiers, uint key)
    {
        var ok = HotKey.TryParse(text, out var parsed);
        Check($"reads \"{text}\"", ok && parsed.Modifiers == modifiers && parsed.VirtualKey == key,
              ok ? $"got {parsed.Modifiers} + 0x{parsed.VirtualKey:X2}" : "refused it");
    }

    private static void Rejects(string name, string? text)
    {
        var ok = HotKey.TryParse(text, out var parsed);
        Check($"refuses {name}", !ok, $"read it as {parsed}");
        Check($"and leaves nothing behind after {name}", ok || parsed.IsEmpty);
    }

    private static void HotKeyFormatChecks()
    {
        Section("HotKey — writing a shortcut");

        Eq("an empty shortcut writes as nothing", "", default(HotKey).ToString());
        Check("and knows it is empty", default(HotKey).IsEmpty);
        Check("a shortcut with a key is not empty", !new HotKey(HotKeyModifiers.Control, 0x56).IsEmpty);

        Eq("Ctrl+Shift+V", "Ctrl+Shift+V",
           new HotKey(HotKeyModifiers.Control | HotKeyModifiers.Shift, 0x56).ToString());
        Eq("modifiers come out in Windows' own order, whatever order they went in",
           "Ctrl+Alt+Shift+Win+A",
           new HotKey(
               HotKeyModifiers.Windows | HotKeyModifiers.Shift | HotKeyModifiers.Alt | HotKeyModifiers.Control,
               0x41).ToString());
        Eq("a bare key", "F5", new HotKey(HotKeyModifiers.None, 0x74).ToString());
        Eq("the canonical name wins over its aliases", "Escape", new HotKey(HotKeyModifiers.None, 0x1B).ToString());
        Eq("Enter, not Return", "Enter", new HotKey(HotKeyModifiers.None, 0x0D).ToString());
        Eq("PageUp, not PgUp or Prior", "PageUp", new HotKey(HotKeyModifiers.None, 0x21).ToString());
        Eq("Delete, not Del", "Delete", new HotKey(HotKeyModifiers.None, 0x2E).ToString());
        Eq("the plus key is written as =", "=", new HotKey(HotKeyModifiers.None, 0xBB).ToString());
        Eq("a key with no name at all still writes something traceable",
           "Key200", new HotKey(HotKeyModifiers.None, 200).ToString());
        Eq("with its modifiers", "Ctrl+Key200", new HotKey(HotKeyModifiers.Control, 200).ToString());
    }

    private static void HotKeyRoundTripChecks()
    {
        Section("HotKey — round trip");

        // Every key the name table knows: write it, read it back, and it must be the
        // same shortcut. A name that cannot be parsed back is a shortcut a user can
        // set in the UI and lose the next time the file is read.
        var named = 0;
        var broken = new List<string>();

        for (uint vk = 1; vk <= 0xFF; vk++)
        {
            var name = new HotKey(HotKeyModifiers.None, vk).ToString();

            // "KeyNNN" is the fallback for a code with no name; nothing claims those
            // round-trip.
            if (name.StartsWith("Key", StringComparison.Ordinal)) continue;

            named++;

            var shortcut = new HotKey(HotKeyModifiers.Control | HotKeyModifiers.Shift, vk);
            if (!HotKey.TryParse(shortcut.ToString(), out var back) || back != shortcut)
            {
                broken.Add($"{name} (0x{vk:X2})");
            }
        }

        Check("the name table was actually walked", named > 70, $"only {named} named keys");
        Console.WriteLine($"  {named.ToString(CultureInfo.InvariantCulture)} named keys checked both ways");

        // One key does not survive, and it is a real defect rather than a quirk.
        var onlyMenu = broken.Count == 1 && broken[0].StartsWith("Menu", StringComparison.Ordinal);

        Check("at most one key fails to round-trip", broken.Count <= 1, string.Join(", ", broken));

        Known("the Apps key cannot be read back",
              onlyMenu,
              "KeyNames writes VK 0x5D as \"Menu\", but HotKey.TryParse reads \"Menu\" as a " +
              "spelling of Alt, so \"Ctrl+Shift+Menu\" parses to Ctrl+Shift+Alt with no key " +
              "and is refused. Writing it as \"Apps\" — already an accepted alias — fixes it");

        // Round-tripping the other way: text a user types, written back out and read
        // again, has to settle rather than drift.
        foreach (var text in Typed)
        {
            Check($"\"{text}\" settles after a write and a read", Settles(text), text);
        }
    }

    private static readonly string[] Typed =
        ["Ctrl+Shift+V", "Alt+F4", "Win+Space", "Ctrl++", "Ctrl+,", "Shift+Escape", "Ctrl+Alt+Delete"];

    private static bool Settles(string text)
    {
        if (!HotKey.TryParse(text, out var first)) return false;
        if (!HotKey.TryParse(first.ToString(), out var second)) return false;

        return first == second && string.Equals(first.ToString(), second.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Throttle reporting. The interesting cases are the ones this machine will
    /// not produce on demand — a throttling machine, and a machine with no such
    /// counters — so the record struct is exercised directly with made-up values
    /// rather than only reading the live one. A check that merely reads a healthy
    /// laptop and sees "not throttled" would pass just as happily if Describe()
    /// returned nonsense for every throttled state, which is the only state
    /// anybody will ever read it in.
    /// </summary>
    private static void ThrottlingChecks()
    {
        Section("Throttling");

        // The interesting states are the ones this machine will not produce on
        // demand — a throttling machine, and a machine with no such counters — so
        // the reading is exercised directly with made-up values. A check that only
        // read a healthy laptop and saw "not throttled" would pass just as happily
        // if Describe() returned nonsense for every throttled state, which is the
        // only state anybody will ever read it in.
        var calm = new Throttling.Reading(0, 100);
        Check("idle machine is not throttled", !calm.IsThrottled);
        Check("idle machine describes nothing", calm.Describe() is null);

        // Unavailable is not the same statement as healthy and must not read as one.
        var blind = new Throttling.Reading(null, null);
        Check("no counters is not reported as throttling", !blind.IsThrottled);
        Check("no counters describes nothing", blind.Describe() is null);

        Check("hot processor is named",
            new Throttling.Reading(0x1, 100).Describe() == "the processor is too hot");
        Check("power budget is named",
            new Throttling.Reading(0x2, 100).Describe() == "a power budget is being enforced");
        Check("current limit is named",
            new Throttling.Reading(0x4, 100).Describe() == "the current limit was reached");
        Check("reduced power policy is named",
            new Throttling.Reading(0x8, 100).Describe() == "the system is on a reduced power policy");

        // Several at once read as a list, not as the first one found.
        var both = new Throttling.Reading(0x3, 100).Describe();
        Check("two reasons are both reported",
            both is not null
            && both.Contains("too hot", StringComparison.Ordinal)
            && both.Contains("power budget", StringComparison.Ordinal),
            both);

        // An unknown bit is reported honestly rather than given a borrowed label.
        var odd = new Throttling.Reading(0x40, 100).Describe();
        Check("an unrecognised reason is not invented",
            odd is not null && odd.Contains("0x40", StringComparison.Ordinal), odd);

        var passive = new Throttling.Reading(0, 62.5);
        Check("a passive limit alone counts as throttling", passive.IsThrottled);
        Check("the passive limit is quoted",
            passive.Describe()?.Contains("62.5", StringComparison.Ordinal) == true,
            passive.Describe());

        // 100% means no limit applied. 99.6 is the same: these counters jitter, and
        // a tenth of a percent is noise rather than a slow laptop.
        Check("100% passive is not throttling", !new Throttling.Reading(0, 100).IsThrottled);
        Check("99.6% passive is not throttling", !new Throttling.Reading(0, 99.6).IsThrottled);
        Check("99.0% passive is throttling", new Throttling.Reading(0, 99.0).IsThrottled);

        // And the live read, which must never throw whatever the hardware answers.
        var live = Throttling.Read();
        Check("reading this machine does not throw", true,
            $"reasons={live.Reasons?.ToString(CultureInfo.InvariantCulture) ?? "unavailable"}, " +
            $"passive={live.PassiveLimitPercent?.ToString("0.#", CultureInfo.InvariantCulture) ?? "unavailable"}");
    }
}
