// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Islet.Core.Backup.Tests;

/// <summary>What goes into a backup, and what a backup has to be before it is believed.</summary>
internal static class BackupChecks
{
    internal const string OldProfile = @"C:\Users\old.owner";
    internal const string NewProfile = @"D:\People\new";

    internal const string Replacements =
        "shortcut,expands_to\r\n@addr,\"12 Example Road, \"\"Flat 3\"\"\r\nघर का पता\"\r\nnp,\"No problem \"\r\n";

    internal static void Run()
    {
        Saving();
        TheWrittenFile();
        Refusing();
        Versions();
    }

    /// <summary>The settings of an imaginary old computer: something of everything.</summary>
    internal static void Furnish(string folder)
    {
        Write(folder, "settings.json", """
            { "modules": { "snap": true, "clipboard": false, "usage": true }, "islandMargin": 11, "checkForUpdates": true,
              "startAtLogin": true, "useHardwareRendering": true, "showFans": true,
              "skippedUpdateVersion": "v9.9.9", "hasSeenWelcome": true }
            """);
        Write(folder, "shortcuts.json", """{ "overrides": { "mixer.toggle": "Ctrl+Alt+M" } }""");
        File.WriteAllText(Path.Combine(folder, "replacements.csv"), Replacements, new UTF8Encoding(true));
        Write(folder, "input-settings.json", """{ "InvertWheel": false, "PointerRestore": { "Acceleration": 77 } }""");
        Write(folder, "wallpaper.json", """{ "Folder": "C:\\Users\\old.owner\\Pictures\\Walls", "EveryMinutes": 30 }""");
        Write(folder, "snap-settings.json",
            """{ "gap": 8, "protectedApps": ["C:\\Users\\old.owner\\app\\a.exe", "C:\\Program Files\\b.exe", "C:\\Users\\old.owner2\\c.exe"] }""");

        // Hand-edited, the way the module's own comments invite.
        Write(folder, "watch.json", "{ // mine\n \"Watches\": [ { \"Name\": \"Build\", }, ], }");

        foreach (var name in new[] { "clipboard.dat", "clipboard.json", "scratchpad.txt", "shelf.json", "log.txt", "game-mode-restore.json" })
            Write(folder, name, "SECRET-" + name);
        Directory.CreateDirectory(Path.Combine(folder, "clipboard-images"));
        Write(folder, Path.Combine("clipboard-images", "1.dat"), "SECRET-image");
        Write(folder, "never-heard-of-it.json", """{ "x": "SECRET-unknown" }""");
        Write(folder, "settings.json.bak", """{ "x": "SECRET-bak" }""");
    }

    internal static void Write(string folder, string name, string text) =>
        File.WriteAllText(Path.Combine(folder, name), text);

    internal static string? Text(string folder, string name)
    {
        var path = Path.Combine(folder, name);
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    private static void Saving()
    {
        Checks.Section("What a backup holds");

        Checks.InFolder(folder =>
        {
            Furnish(folder);
            var draft = SettingsBackup.Create(folder, OldProfile);

            Checks.Eq("the seven settings files and no others",
                "input-settings.json replacements.csv settings.json shortcuts.json snap-settings.json wallpaper.json watch.json",
                string.Join(' ', draft.Files.Select(static f => f.Name).Order(StringComparer.Ordinal)));
            Checks.Check("nothing private came along", !draft.Text.Contains("SECRET", StringComparison.Ordinal));
            Checks.Check("nothing was left out", draft.LeftOut.Count == 0);

            Checks.Check("this computer's own values did not come along",
                !draft.Text.Contains("startAtLogin", StringComparison.OrdinalIgnoreCase)
                && !draft.Text.Contains("showFans", StringComparison.OrdinalIgnoreCase)
                && !draft.Text.Contains("skippedUpdateVersion", StringComparison.OrdinalIgnoreCase)
                && !draft.Text.Contains("PointerRestore", StringComparison.OrdinalIgnoreCase));

            Checks.Check("nor did the switch for recording time in apps, although the other switches did",
                !draft.Text.Contains("usage", StringComparison.OrdinalIgnoreCase)
                && draft.Text.Contains("clipboard", StringComparison.OrdinalIgnoreCase));

            var plan = Good("a fresh backup", draft.Text);
            Checks.Eq("the replacements are exactly what was there", Replacements, ContentOf(plan, "replacements.csv"));

            var walls = ContentOf(plan, "wallpaper.json");
            Checks.Check("a folder in the profile is stored without the account's name",
                walls.Contains(@"%USERPROFILE%\\Pictures\\Walls", StringComparison.Ordinal), walls);

            var snap = ContentOf(plan, "snap-settings.json");
            Checks.Check("so is one in a list", snap.Contains(@"%USERPROFILE%\\app\\a.exe", StringComparison.Ordinal), snap);
            Checks.Check("a path elsewhere is left alone", snap.Contains(@"C:\\Program Files\\b.exe", StringComparison.Ordinal));
            Checks.Check("an account whose name merely starts the same is not mistaken for this one",
                snap.Contains(@"C:\\Users\\old.owner2\\c.exe", StringComparison.Ordinal), snap);
        });

        Checks.InFolder(folder =>
        {
            Furnish(folder);
            Write(folder, "settings.json", "{ \"modules\": ");
            Write(folder, "alerts-settings.json", new string(' ', SettingsBackup.MaxEntryBytes + 1));
            File.WriteAllBytes(Path.Combine(folder, "replacements.csv"), [(byte)'a', 0xE9, (byte)',', (byte)'b']);

            // Half a character is legal JSON and cannot be written as text.
            Write(folder, "radial-settings.json", """{ "Items": [ { "Label": "\ud800" } ] }""");

            using var locked = new FileStream(Path.Combine(folder, "wallpaper.json"), FileMode.Open, FileAccess.Read, FileShare.None);
            var draft = SettingsBackup.Create(folder, OldProfile);
            var why = draft.LeftOut.ToDictionary(static l => l.File.Name, static l => l.Why);

            Checks.Eq("a damaged file is reported", "it is damaged", why.GetValueOrDefault("settings.json"));
            Checks.Eq("so is a list that is not UTF-8, rather than guessed at", "it is damaged", why.GetValueOrDefault("replacements.csv"));
            Checks.Eq("so is one that is too large", "it is too large", why.GetValueOrDefault("alerts-settings.json"));
            Checks.Eq("so is one that is in use", "it could not be read", why.GetValueOrDefault("wallpaper.json"));
            Checks.Check("and half a character is not carried", !draft.Text.Contains("\\ud800", StringComparison.OrdinalIgnoreCase));
            Good("what is left still restores", draft.Text);
        });
    }

    private static void TheWrittenFile()
    {
        Checks.Section("Writing it");

        Checks.InFolder(folder =>
        {
            Furnish(folder);
            var draft = SettingsBackup.Create(folder, OldProfile);
            var target = Path.Combine(folder, "out" + SettingsBackup.Extension);

            File.WriteAllText(target, "something older");
            Checks.Eq("it saves over an existing file", null, SettingsBackup.Save(draft, target));
            Checks.Check("what was saved can be read back", SettingsBackup.Read(target).Plan is { Files.Count: 7 });
            Checks.Eq("and leaves no second copy beside it", "out.islet-backup",
                string.Join(' ', Directory.GetFiles(folder, "out*").Select(Path.GetFileName)));

            Checks.Check("a folder that is not there is a sentence, not a crash",
                SettingsBackup.Save(draft, Path.Combine(folder, "nowhere", "x")) is { Length: > 0 });

            using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.None))
                Checks.Check("so is a file that is in use", SettingsBackup.Save(draft, target) is { Length: > 0 });
            Checks.Check("and that leaves nothing half written", Directory.GetFiles(folder, "*.tmp").Length == 0);

            var before = File.ReadAllText(target);
            Checks.Check("a backup that would not restore is not called saved, and does not replace one that would",
                SettingsBackup.Save(draft with { Text = draft.Text[..^20] }, target) is { Length: > 0 }
                && File.ReadAllText(target) == before);

            Checks.Check("the file says in words that it can be read by anyone",
                File.ReadAllText(target).Contains("can read every text replacement", StringComparison.Ordinal));
        });

        Checks.InFolder(folder => Checks.Check("a backup of nothing is refused",
            SettingsBackup.Save(SettingsBackup.Create(folder, OldProfile), Path.Combine(folder, "x")) is { Length: > 0 }
            && Directory.GetFiles(folder).Length == 0));
    }

    private static void Refusing()
    {
        Checks.Section("What is refused");

        const string fine = """{ "gap": 4 }""";
        Good("the plain case, so the rest mean something", Make(("snap-settings.json", fine)));

        foreach (var name in new[]
                 {
                     @"..\..\evil.json", "../evil.json", @"C:\evil.json", "C:evil.json", @"\\server\share\x.json",
                     "/etc/x", "sub/settings.json", "settings.json:stream", "..", ".", "", "settings.json.", "settings.json ",
                     "a..b", "settings\u202e.json", "settings.json\0", new string('a', 101),
                 })
        {
            Bad($"the name [{name}]", Make((name, fine)), "outside Islet's own folder");
            Bad($"the name [{name}], from a newer Islet", Make("99.0.0", 1, ("snap-settings.json", fine), (name, fine)),
                "outside Islet's own folder");
        }

        // Names that are plain, and that Islet uses, and that no backup has.
        foreach (var name in new[] { "clipboard.dat", "clipboard.json", "game-mode-restore.json", "fan-restore.json", "restore-running.json", "log.txt" })
        {
            Bad(name, Make(("snap-settings.json", fine), (name, fine)), "does not put in a backup");
            Bad(name + " from a newer Islet", Make("99.0.0", 1, ("snap-settings.json", fine), (name, fine)), "does not put in a backup");
        }

        Bad("a name nobody knows", Make(("snap-settings.json", fine), ("autorun.json", fine)), "does not put in a backup");
        Bad("the same name in other letters", Make(("SNAP-settings.json", fine)), "does not put in a backup");
        Bad("a name listed twice", Make(("snap-settings.json", fine), ("snap-settings.json", fine)), "damaged");
        Bad("no files", Make(), "holds no settings");

        Bad("an entry that is too large",
            Make(("replacements.csv", new string('a', SettingsBackup.MaxEntryBytes + 1))), "far larger");
        Bad("settings that are not settings", Make(("snap-settings.json", "[1]")), "cannot be read");
        Bad("settings that are not JSON", Make(("snap-settings.json", "{ \"gap\": ")), "cannot be read");
        Bad("a property given twice", Make(("snap-settings.json", """{ "gap": 1, "gap": 2 }""")), "cannot be read");
        Bad("Islet's own settings with the wrong kind of value",
            Make(("settings.json", """{ "islandMargin": "wide" }""")), "cannot be read");
        Bad("Islet's own settings with no modules", Make(("settings.json", """{ "modules": null }""")), "cannot be read");
        Bad("shortcuts with the wrong kind of value", Make(("shortcuts.json", """{ "overrides": [] }""")), "cannot be read");
        Bad("a list with a null character", Make(("replacements.csv", "a,b\0")), "cannot be read");

        var good = Make(("replacements.csv", "shortcut,expands_to\r\nnp,No problem\r\n"));
        Bad("one changed letter", good.Replace("No problem", "No Problem", StringComparison.Ordinal), "damaged");
        Bad("one letter short", good[..^1], "damaged");
        for (var length = 0; length < good.Length; length += 37) Bad($"cut off at {length}", good[..length], "damaged", quiet: true);
        Bad("nothing at all", "", "damaged");
        Bad("a list", "[]", "damaged");
        Bad("somebody else's JSON", """{ "name": "package" }""", "damaged");
        Bad("half a character", good.Replace("replacements.csv", "\\ud800", StringComparison.Ordinal), null);

        Checks.InFolder(folder =>
        {
            var path = Path.Combine(folder, "x");
            using (var stream = File.Create(path)) stream.SetLength(SettingsBackup.MaxBackupBytes + 1L);
            Checks.Check("a file far too large is refused without being read",
                SettingsBackup.Read(path).Problem?.Contains("far larger", StringComparison.Ordinal) == true);

            File.WriteAllBytes(path, RandomNumberGenerator.GetBytes(5000));
            Checks.Check("noise is refused", SettingsBackup.Read(path).Plan is null);

            Write(folder, "x", good.Replace("replacements.csv", "\\ud800", StringComparison.Ordinal));
            Checks.Check("half a character is refused from a file too", SettingsBackup.Read(path).Plan is null);

            Checks.Check("a file that is not there is a sentence", SettingsBackup.Read(Path.Combine(folder, "no")).Problem is { Length: > 0 });
            Checks.Check("so is a folder", SettingsBackup.Read(folder).Problem is { Length: > 0 });
        });
    }

    private static void Versions()
    {
        Checks.Section("Backups from other versions");

        const string fine = """{ "gap": 4, "aSettingFromTheFuture": { "x": [1] } }""";

        var older = Good("an older one", Make("0.1.0", 1, ("snap-settings.json", fine)));
        Checks.Check("is not called newer", !older.FromNewerIslet && older.NotUnderstood == 0);

        var newer = Good("a newer one", Make("99.1", 1, ("snap-settings.json", fine), ("holograms.json", fine)));
        Checks.Check("is used for what is understood, and says how much was not",
            newer is { FromNewerIslet: true, NotUnderstood: 1, Files.Count: 1 });

        Bad("a newer one with nothing in it for us", Make("99.0.0", 1, ("holograms.json", fine)), "holds no settings");
        Bad("a newer format", Make("99.0.0", 2, ("snap-settings.json", fine)), "Update Islet");
        Bad("format zero", Make("0.1.0", 0, ("snap-settings.json", fine)), "damaged");
        Bad("a version that is not one", Make("new", 1, ("snap-settings.json", fine)), "damaged");
    }

    // ------------------------------------------------------------------

    internal static string Make(params (string Name, string Content)[] files) => Make("0.2.0", 1, files);

    internal static string Make(string islet, int format, params (string Name, string Content)[] files)
    {
        var entries = new JsonArray();
        foreach (var (name, content) in files)
        {
            entries.Add(new JsonObject
            {
                ["name"] = name,
                ["sha256"] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content))),
                ["content"] = content,
            });
        }

        return new JsonObject
        {
            ["kind"] = "islet-settings-backup",
            ["format"] = format,
            ["islet"] = islet,
            ["savedUtc"] = "2026-12-24T07:00:00Z",
            ["files"] = entries,
        }.ToJsonString();
    }

    internal static RestorePlan Good(string what, string text)
    {
        var reading = SettingsBackup.Parse(text, new Version(0, 2, 0));
        Checks.Check($"{what} is accepted", reading.Plan is not null, reading.Problem);
        return reading.Plan ?? new RestorePlan(default, new Version(0, 0), [], 0);
    }

    private static string ContentOf(RestorePlan plan, string name) =>
        plan.Files.FirstOrDefault(f => f.File.Name == name)?.Content ?? "";

    private static void Bad(string what, string text, string? because, bool quiet = false)
    {
        string? problem;
        try
        {
            problem = SettingsBackup.Parse(text, new Version(0, 2, 0)).Problem;
        }
        catch (InvalidOperationException) when (because is null)
        {
            return;     // Read turns this one into a sentence, and is checked for it.
        }

        Checks.Check($"{what} is refused", problem is not null && (because is null || problem.Contains(because, StringComparison.Ordinal)),
            problem ?? "accepted");
        if (!quiet) Checks.Check($"{what}: the user is told nothing changed", problem?.Contains("hing was changed", StringComparison.Ordinal) != false);
    }
}
