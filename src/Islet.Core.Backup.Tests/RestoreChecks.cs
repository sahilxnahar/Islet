// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Text;
using System.Text.Json.Nodes;

namespace Islet.Core.Backup.Tests;

/// <summary>From one computer to another, and everything that can go wrong on the way.</summary>
internal static class RestoreChecks
{
    internal static void Run()
    {
        RoundTrip();
        OneOfAList();
        OrdinaryStart();
        FailureHalfWay();
        LockedFile();
        PowerCut();
        PowerCutThenLocked();
        BadStagedFile();
        OldCopies();
    }

    private static readonly string[] HadBefore = ["settings.json", "input-settings.json", "replacements.csv"];

    /// <summary>A different computer, with settings of its own to lose.</summary>
    private static void FurnishNew(string folder)
    {
        BackupChecks.Write(folder, "settings.json", """
            { "modules": { "snap": false }, "islandMargin": 3, "startAtLogin": false,
              "showFans": false, "skippedUpdateVersion": "v0.3.0", "hasSeenWelcome": true }
            """);
        BackupChecks.Write(folder, "input-settings.json", """{ "InvertWheel": true, "PointerRestore": { "Acceleration": 1 } }""");
        BackupChecks.Write(folder, "pomodoro.json", """{ "FocusMinutes": 50 }""");
        File.WriteAllText(Path.Combine(folder, "replacements.csv"), "shortcut,expands_to\r\nnew,mine\r\n", new UTF8Encoding(true));
        BackupChecks.Write(folder, "clipboard.dat", "history");
        BackupChecks.Write(folder, "scratchpad.txt", "notes");
    }

    private static RestorePlan PlanFromOld()
    {
        RestorePlan? plan = null;
        Checks.InFolder(old =>
        {
            BackupChecks.Furnish(old);
            var file = Path.Combine(old, "carried" + SettingsBackup.Extension);
            Checks.Eq("the old computer saves", null, SettingsBackup.Save(SettingsBackup.Create(old, BackupChecks.OldProfile), file));
            plan = SettingsBackup.Read(file).Plan;
        });

        return plan!;
    }

    /// <summary>One entry of a list stays while the rest of the list travels.</summary>
    private static void OneOfAList()
    {
        Checks.Section("A switch that stays on its own computer");

        var file = DataFiles.Find("settings.json")!;
        string? Usage(string backup, string? here) =>
            (JsonNode.Parse(SettingsBackup.Localise(file, backup, here, BackupChecks.NewProfile))?["modules"] as JsonObject)?["usage"]?.ToJsonString();

        Checks.Eq("on here stays on", "true", Usage("""{ "modules": { "snap": true } }""", """{ "modules": { "usage": true } }"""));
        Checks.Eq("off here stays off, whatever an edited backup says", "false",
            Usage("""{ "modules": { "usage": true } }""", """{ "modules": { "usage": false } }"""));
        Checks.Eq("never chosen here is not chosen by a backup", null, Usage("""{ "modules": { "usage": true } }""", "{}"));
        Checks.Eq("nor on a computer with no settings", null, Usage("""{ "Modules": { "Usage": true } }""", null));
        Checks.Eq("a backup with no list is not given one", null, Usage("{}", """{ "modules": { "usage": true } }"""));
        Checks.Eq("a list that is not a list is left for the check that refuses it", null,
            Usage("""{ "modules": 5 }""", """{ "modules": { "usage": true } }"""));
    }

    private static Dictionary<string, string> Snapshot(string folder) =>
        Directory.GetFiles(folder).Where(static f => !f.EndsWith(".bak", StringComparison.Ordinal))
            .ToDictionary(static f => Path.GetFileName(f), static f => Convert.ToHexString(File.ReadAllBytes(f)));

    private static bool Same(Dictionary<string, string> before, Dictionary<string, string> after) =>
        before.Count == after.Count && before.All(b => after.TryGetValue(b.Key, out var now) && now == b.Value);

    private static string Differences(Dictionary<string, string> before, Dictionary<string, string> after) =>
        string.Join(' ', before.Keys.Union(after.Keys)
            .Where(k => before.GetValueOrDefault(k) != after.GetValueOrDefault(k)));

    private static void RoundTrip()
    {
        Checks.Section("From one computer to another");

        Checks.InFolder(folder =>
        {
            FurnishNew(folder);
            var before = Snapshot(folder);
            var plan = PlanFromOld();

            Checks.Check("staging works", SettingsBackup.Stage(plan, folder));
            var staged = Snapshot(folder);
            staged.Remove(SettingsBackup.PendingName);
            Checks.Check("and changes no setting", Same(before, staged));

            var outcome = SettingsBackup.ApplyPending(folder, BackupChecks.NewProfile, null);
            Checks.Check("the next start restores", outcome is { Restored: true, CopyFolder: not null }, outcome?.Message);

            var settings = Json(folder, "settings.json");
            Checks.Check("Islet's settings came over",
                (double?)settings["islandMargin"] == 11 && (bool?)settings["modules"]?["snap"] == true
                && (bool?)settings["checkForUpdates"] == true);
            Checks.Check("what belongs to this computer stayed",
                (bool?)settings["startAtLogin"] == false && (bool?)settings["showFans"] == false
                && (string?)settings["skippedUpdateVersion"] == "v0.3.0" && (bool?)settings["hasSeenWelcome"] == true);
            Checks.Check("and what the old one had for it did not appear", settings["useHardwareRendering"] is null);
            Checks.Check("recording time in apps was not switched on by it", settings["modules"]?["usage"] is null);

            var input = Json(folder, "input-settings.json");
            Checks.Check("this computer's own pointer speed is still the one to go back to",
                (int?)input["PointerRestore"]?["Acceleration"] == 1 && (bool?)input["InvertWheel"] == false);

            Checks.Eq("a folder in the profile is now in this one", @"D:\People\new\Pictures\Walls",
                (string?)Json(folder, "wallpaper.json")["Folder"]);
            Checks.Eq("so is one in a list", @"D:\People\new\app\a.exe",
                (string?)Json(folder, "snap-settings.json")["protectedApps"]![0]);

            var list = File.ReadAllBytes(Path.Combine(folder, "replacements.csv"));
            Checks.Check("the replacement list is the same to the byte",
                list.AsSpan().SequenceEqual([.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(BackupChecks.Replacements)]));

            Checks.Eq("a setting the backup does not mention is left alone", before["pomodoro.json"], Snapshot(folder)["pomodoro.json"]);
            Checks.Eq("the clipboard history is left alone", "history", BackupChecks.Text(folder, "clipboard.dat"));
            Checks.Eq("the notes are left alone", "notes", BackupChecks.Text(folder, "scratchpad.txt"));

            Checks.Check("nothing is left waiting",
                !File.Exists(Path.Combine(folder, SettingsBackup.PendingName))
                && !File.Exists(Path.Combine(folder, SettingsBackup.MarkerName))
                && Directory.GetFiles(folder, "*.tmp").Length == 0);
            Checks.Check("a second start does nothing", SettingsBackup.ApplyPending(folder, BackupChecks.NewProfile, null) is null);

            // Undoing it is the same operation with the copy.
            var copy = outcome!.CopyFolder!;
            Checks.Check("the copies are exact", HadBefore
                .All(n => Convert.ToHexString(File.ReadAllBytes(Path.Combine(copy, n))) == before[n]));
            Checks.Check("the copy holds no clipboard history", !File.Exists(Path.Combine(copy, "clipboard.dat")));

            var undo = SettingsBackup.Read(Directory.GetFiles(copy, "*" + SettingsBackup.Extension).Single()).Plan!;
            SettingsBackup.Stage(undo, folder);
            Checks.Check("restoring the copy goes back",
                SettingsBackup.ApplyPending(folder, BackupChecks.NewProfile, null) is { Restored: true }
                && (double?)Json(folder, "settings.json")["islandMargin"] == 3
                && Snapshot(folder)["replacements.csv"] == before["replacements.csv"]);
        });

        Checks.InFolder(folder =>
        {
            SettingsBackup.Stage(PlanFromOld(), folder);
            Checks.Check("an empty computer can be restored onto",
                SettingsBackup.ApplyPending(folder, BackupChecks.NewProfile, null) is { Restored: true }
                && File.Exists(Path.Combine(folder, "replacements.csv")));
        });

        Checks.InFolder(folder =>
        {
            FurnishNew(folder);
            BackupChecks.Write(folder, "settings.json", "{ damaged");
            File.WriteAllBytes(Path.Combine(folder, "input-settings.json"), [0xFF, 0xFE, 0xFF]);
            SettingsBackup.Stage(PlanFromOld(), folder);
            Checks.Check("damaged settings here do not stop the repair",
                SettingsBackup.ApplyPending(folder, BackupChecks.NewProfile, null) is { Restored: true }
                && (double?)Json(folder, "settings.json")["islandMargin"] == 11);
        });

        Checks.InFolder(folder =>
        {
            FurnishNew(folder);
            var sly = BackupChecks.Good("a backup edited to hold this computer's values", BackupChecks.Make(
                ("settings.json", """{ "modules": {}, "ShowFans": true, "pendingUpdateVersion": "v6", "hasSeenWelcome": false }""")));
            SettingsBackup.Stage(sly, folder);
            SettingsBackup.ApplyPending(folder, BackupChecks.NewProfile, null);
            var settings = Json(folder, "settings.json");
            Checks.Check("does not get to set them", settings["ShowFans"] is null && settings["pendingUpdateVersion"] is null
                && (bool?)settings["showFans"] == false && (bool?)settings["hasSeenWelcome"] == true);
        });
    }

    private static void OrdinaryStart() => Checks.InFolder(folder =>
    {
        Checks.Section("An ordinary start");
        FurnishNew(folder);
        var before = Snapshot(folder);
        Checks.Check("does nothing", SettingsBackup.ApplyPending(folder, BackupChecks.NewProfile, null) is null
            && Same(before, Snapshot(folder)) && Directory.GetDirectories(folder).Length == 0);
    });

    private static void FailureHalfWay()
    {
        Checks.Section("A failure half way");

        // Every position in turn, because "half way" is a different file each time.
        for (var fail = 0; fail < 7; fail++)
        {
            var at = fail;
            Checks.InFolder(folder =>
            {
                FurnishNew(folder);
                var before = Snapshot(folder);
                SettingsBackup.Stage(PlanFromOld(), folder);

                var done = 0;
                var outcome = SettingsBackup.ApplyPending(folder, BackupChecks.NewProfile, _ =>
                {
                    // Not an I/O error, on purpose: whatever it is, it is undone.
                    if (done++ == at) throw new InvalidTimeZoneException("pretend");
                });

                Checks.Check($"failing at file {at + 1} is reported", outcome is { Restored: false }, outcome?.Message);
                Checks.Check($"failing at file {at + 1} puts everything back", Same(before, Snapshot(folder)),
                    Differences(before, Snapshot(folder)));
                Checks.Check($"failing at file {at + 1} is not tried again",
                    SettingsBackup.ApplyPending(folder, BackupChecks.NewProfile, null) is null);
            });
        }
    }

    private static void LockedFile() => Checks.InFolder(folder =>
    {
        Checks.Section("A file that is really in use");
        FurnishNew(folder);
        BackupChecks.Write(folder, "watch.json", "{}");
        var before = Snapshot(folder);
        SettingsBackup.Stage(PlanFromOld(), folder);

        // The last file in the list, readable and not replaceable: no pretending here.
        RestoreOutcome? outcome;
        using (new FileStream(Path.Combine(folder, "watch.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
            outcome = SettingsBackup.ApplyPending(folder, BackupChecks.NewProfile, null);

        Checks.Check("the restore says so", outcome is { Restored: false }, outcome?.Message);
        Checks.Check("and everything is as it was", Same(before, Snapshot(folder)), Differences(before, Snapshot(folder)));
    });

    /// <summary>Leaves the folder as it would be if the computer stopped at one file.</summary>
    private static void StopAt(string folder, int file)
    {
        var held = new Dictionary<string, byte[]>();
        var done = 0;
        SettingsBackup.ApplyPending(folder, BackupChecks.NewProfile, _ =>
        {
            if (done++ != file) return;
            foreach (var path in Directory.GetFiles(folder)) held[path] = File.ReadAllBytes(path);
            throw new InvalidTimeZoneException("pretend");
        });

        foreach (var path in Directory.GetFiles(folder)) File.Delete(path);
        foreach (var (path, bytes) in held) File.WriteAllBytes(path, bytes);
    }

    private static void PowerCut() => Checks.InFolder(folder =>
    {
        Checks.Section("Power lost half way");
        FurnishNew(folder);
        var before = Snapshot(folder);
        SettingsBackup.Stage(PlanFromOld(), folder);
        StopAt(folder, 3);

        var half = Snapshot(folder);
        Checks.Check("the folder really is half restored", half.ContainsKey(SettingsBackup.MarkerName)
            && half["settings.json"] != before["settings.json"]);

        var outcome = SettingsBackup.ApplyPending(folder, BackupChecks.NewProfile, null);
        Checks.Check("the next start says so", outcome is { Restored: false } && outcome.Message.Contains("interrupted", StringComparison.Ordinal));
        Checks.Check("and puts everything back", Same(before, Snapshot(folder)), Differences(before, Snapshot(folder)));
        Checks.Check("and the one after is ordinary", SettingsBackup.ApplyPending(folder, BackupChecks.NewProfile, null) is null);
    });

    private static void PowerCutThenLocked() => Checks.InFolder(folder =>
    {
        FurnishNew(folder);
        var before = Snapshot(folder);
        SettingsBackup.Stage(PlanFromOld(), folder);
        StopAt(folder, 3);

        RestoreOutcome? outcome;
        using (new FileStream(Path.Combine(folder, "settings.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
            outcome = SettingsBackup.ApplyPending(folder, BackupChecks.NewProfile, null);

        Checks.Check("a file that cannot be put back is admitted to",
            outcome?.Message.Contains("could not be put back", StringComparison.Ordinal) == true, outcome?.Message);
        SettingsBackup.ApplyPending(folder, BackupChecks.NewProfile, null);
        Checks.Check("and put back at the start after that", Same(before, Snapshot(folder)), Differences(before, Snapshot(folder)));
    });

    private static void BadStagedFile()
    {
        Checks.Section("A waiting restore that has been interfered with");

        Checks.InFolder(folder =>
        {
            FurnishNew(folder);
            var before = Snapshot(folder);
            BackupChecks.Write(folder, SettingsBackup.PendingName,
                BackupChecks.Make(("snap-settings.json", "{}"), (@"..\..\evil.json", "{}")));
            var outcome = SettingsBackup.ApplyPending(folder, BackupChecks.NewProfile, null);
            Checks.Check("is checked again and refused", outcome is { Restored: false } && Same(before, Snapshot(folder)));
        });

        Checks.InFolder(folder =>
        {
            FurnishNew(folder);
            var before = Snapshot(folder);
            Directory.CreateDirectory(Path.Combine(folder, SettingsBackup.CopiesName));
            BackupChecks.Write(folder, SettingsBackup.MarkerName,
                """{ "copy": "..\\..\\elsewhere", "files": [ { "name": "settings.json", "existed": false } ] }""");
            SettingsBackup.ApplyPending(folder, BackupChecks.NewProfile, null);
            Checks.Check("a note that points elsewhere deletes nothing", Same(before, Snapshot(folder)), Differences(before, Snapshot(folder)));
        });

        Checks.InFolder(folder =>
        {
            FurnishNew(folder);
            var before = Snapshot(folder);
            Directory.CreateDirectory(Path.Combine(folder, SettingsBackup.CopiesName));
            Directory.CreateDirectory(Path.Combine(folder, "planted"));
            BackupChecks.Write(folder, Path.Combine("planted", "settings.json"), """{ "modules": {} }""");
            BackupChecks.Write(folder, SettingsBackup.MarkerName,
                """{ "copy": "..\\planted", "files": [ { "name": "settings.json", "existed": true } ] }""");
            SettingsBackup.ApplyPending(folder, BackupChecks.NewProfile, null);
            Checks.Check("nor does it bring files in from there", Same(before, Snapshot(folder)), Differences(before, Snapshot(folder)));
        });

        Checks.InFolder(folder =>
        {
            FurnishNew(folder);
            var before = Snapshot(folder);
            BackupChecks.Write(folder, SettingsBackup.MarkerName,
                """{ "copy": "20260101-000000000", "files": [ { "name": "settings.json", "existed": false } ] }""");
            SettingsBackup.ApplyPending(folder, BackupChecks.NewProfile, null);
            Checks.Check("nor does one whose copies are gone", Same(before, Snapshot(folder)), Differences(before, Snapshot(folder)));
        });
    }

    private static void OldCopies() => Checks.InFolder(folder =>
    {
        Checks.Section("Old copies");
        FurnishNew(folder);
        var copies = Path.Combine(folder, SettingsBackup.CopiesName);
        Directory.CreateDirectory(Path.Combine(copies, "somebody else's"));

        string? last = null;
        for (var i = 0; i < 5; i++)
        {
            SettingsBackup.Stage(PlanFromOld(), folder);
            last = SettingsBackup.ApplyPending(folder, BackupChecks.NewProfile, null)?.CopyFolder;
        }

        Checks.Check("three are kept, the newest among them, and nothing else is touched",
            Directory.GetDirectories(copies).Length == 4 && Directory.Exists(last)
            && Directory.Exists(Path.Combine(copies, "somebody else's")),
            string.Join(' ', Directory.GetDirectories(copies).Select(Path.GetFileName)));
    });

    private static JsonObject Json(string folder, string name) =>
        (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(folder, name)))!;
}
