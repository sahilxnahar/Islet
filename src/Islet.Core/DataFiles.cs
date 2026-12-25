// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Core;

/// <summary>What shape a settings file has, which decides how it is checked.</summary>
public enum DataFormat
{
    Json = 0,
    Csv = 1,
}

/// <summary>One name in the data folder, and whether it belongs in a backup.</summary>
/// <param name="Name">The file, or folder, exactly as it is spelled on disk.</param>
/// <param name="InBackup">Whether a backup carries it.</param>
/// <param name="What">
/// For a file that is carried, what the user would call it. For one that is not, why not.
/// </param>
public sealed record DataFile(string Name, bool InBackup, string What)
{
    public DataFormat Format { get; init; } = DataFormat.Json;

    /// <summary>
    /// Properties that describe the computer rather than the preference.
    /// They are taken out when a backup is saved, and on the way back in whatever
    /// this computer already had is kept. "modules.usage" is one entry of a list, and
    /// the rest of the list travels.
    /// </summary>
    public IReadOnlyList<string> StaysHere { get; init; } = [];

    /// <summary>
    /// Top-level properties holding a path, or a list of them. A path inside the user's
    /// profile is stored as %USERPROFILE%\…, because the account on the other computer
    /// is often called something else.
    /// </summary>
    public IReadOnlyList<string> Paths { get; init; } = [];
}

/// <summary>
/// Every name Islet uses in its data folder, and whether a backup carries it.
///
/// <para>
/// This is a list rather than a pattern so that somebody has to decide. "Every
/// *.json" would have put the clipboard history in the first backup anyone saved.
/// The checks read the source of every module and fail when one uses a name in the
/// data folder that is not here, so a new module cannot be left out by accident,
/// nor put in by accident.
/// </para>
/// <para>
/// <b>Adding a file?</b> A preference goes in <see cref="InBackup"/>. Anything the
/// user would not expect to find in a file they might email to themselves, anything
/// that undoes a change made to this computer, and anything that can be rebuilt goes
/// in <see cref="NotInBackup"/>.
/// </para>
/// </summary>
public static class DataFiles
{
    private static DataFile Keep(string name, string what) => new(name, true, what);

    private static DataFile Leave(string name, string why) => new(name, false, why);

    public static IReadOnlyList<DataFile> InBackup { get; } =
    [
        Keep("settings.json", "Which features are on, and Islet's own settings") with
        {
            // The startup shortcut on disk is the truth for the first. The update
            // three describe this copy's updates. The graphics choice was measured
            // on one graphics card, and the fan switch asks for administrator.
            StaysHere =
            [
                "startAtLogin", "lastUpdateCheckUtc", "skippedUpdateVersion", "pendingUpdateVersion",
                "useHardwareRendering", "showFans", "hasSeenWelcome",

                // Keeps a record of what somebody does, and the list of what it must leave
                // out is not in a backup. So it is switched on by hand on each computer.
                "modules.usage",
            ],
        },
        Keep("shortcuts.json", "Keyboard shortcuts"),
        Keep("replacements.csv", "Text replacements") with { Format = DataFormat.Csv },
        Keep("text-replace-settings.json", "Text replacement settings") with
        {
            // "Have we asked about the old app's list" is about this computer's old app.
            StaysHere = ["migrationOffered"],
        },
        Keep("appearance-settings.json", "Light or dark"),
        Keep("language.json", "Which language Islet is in"),
        Keep("alerts-settings.json", "Alerts"),
        Keep("audio-settings.json", "Sound devices and routing") with
        {
            // Overrides Windows still holds on this computer and must be told to drop.
            StaysHere = ["PendingClears"],
        },
        Keep("automations.json", "Automations, the rules you made") with
        {
            // Which files and programs a rule was allowed to open on this computer, and the
            // key that vouches for it. A restored rule waits to be allowed again.
            StaysHere = ["seen", "seenKey"],
        },
        Keep("bluetooth.json", "Bluetooth on sleep"),
        Keep("camera-settings.json", "Camera"),
        Keep("capture.json", "Screenshots, recordings and screen text") with
        {
            // Colours picked from this computer's screen: a record, not a choice.
            StaysHere = ["RecentColours"],
            Paths = ["Folder", "RecordingFolder"],
        },
        Keep("clipboard-settings.json", "Clipboard settings, not the history"),
        Keep("desk.json", "Hot corners, and hiding or keeping windows on top"),
        Keep("display-settings.json", "Brightness"),
        Keep("folder-rules.json", "Folder rules, which wait to be looked at on the new computer") with
        {
            // Which rules were switched on on this computer, and the key that vouches for it.
            StaysHere = ["seen", "seenKey"],
        },
        Keep("input-settings.json", "Mouse, touchpad and keyboard") with
        {
            // The pointer speed Windows had before Islet changed it. Carrying it over
            // would give the new computer the old one's; dropping it would lose the
            // new computer's own.
            StaysHere = ["PointerRestore"],
        },
        Keep("island-extras.json", "Island extras") with
        {
            StaysHere = ["WarnedDevices"],
            Paths = ["DownloadFolder", "CalendarFile"],
        },
        Keep("layouts.json", "Window layouts") with
        {
            // What was open on this computer's monitors, noted without being asked.
            // The layouts somebody saved and named do travel.
            StaysHere = ["monitorSets"],
        },
        Keep("app-sets.json", "Sets of apps to open together") with
        {
            // Which sets somebody has looked through on this computer, and the key that
            // vouches for it. A restored set waits to be looked at again.
            StaysHere = ["seen", "seenKey"],
        },
        Keep("network.json", "Past speed test results"),
        Keep("menubar-settings.json", "Menu bar"),
        Keep("messaging-downloads.json", "Messaging download rules"),
        Keep("eye-breaks.json", "Eye breaks, not how long the computer was used"),
        Keep("planner.json", "Planner choices, not the to-dos or the notes") with
        {
            Paths = ["Calendars"],
        },
        Keep("focus-guard.json", "Focus guard, with the apps you chose"),
        Keep("presenter.json", "Presenter tools, never what was drawn"),
        Keep("palette-settings.json", "Command palette") with
        {
            // A record of what was used, not a choice anyone made.
            StaysHere = ["recent"],
        },
        Keep("pomodoro.json", "Focus timer"),
        Keep("text-tools.json", "Choices for selected text and reading aloud, never the text"),
        Keep("preview.json", "Choices for the quick preview"),
        Keep("timers.json", "Timer and reminder choices"),
        Keep("dictation.json", "Dictation choices, never what was said"),
        Keep("usage.json", "Choices for time in apps, not what is recorded or which apps are left out"),
        Keep("power.json", "Battery mode and dark theme by time") with
        {
            // A plan somebody made exists on one computer. The other is a record of what was
            // done here, not a choice.
            StaysHere = ["Plan", "ThemeHandledUtc"],
        },
        Keep("radial-settings.json", "Radial menu"),
        Keep("shelf-settings.json", "Shelf settings, not what is on it"),
        Keep("snap-settings.json", "Window snapping") with
        {
            Paths = ["quitOnCloseApps", "protectedApps"],
        },
        Keep("traytidy-settings.json", "Tray icons") with
        {
            // What this computer's registry held before Islet changed it.
            StaysHere = ["Changed"],
        },
        Keep("wallpaper.json", "Wallpaper") with { Paths = ["Folder"] },
        Keep("watch.json", "Watched windows"),
    ];

    public static IReadOnlyList<DataFile> NotInBackup { get; } =
    [
        Leave("clipboard.dat", "Clipboard history. Private, and encrypted so that only one Windows account can read it."),
        Leave("clipboard.json", "Clipboard history from a version that did not encrypt it."),
        Leave("clipboard-images", "Pictures from the clipboard history."),
        Leave("plugins", "Plug-ins for the palette. Programs other people wrote, not settings."),
        Leave("plugins.dat", "Which plug-ins were looked at and turned on, on this computer. A backup must never turn one on."),
        Leave("scratchpad.txt", "Notes. Something the user wrote, not a setting."),
        Leave("todos.json", "To-dos. Something the user wrote, not a setting."),
        Leave("notes.json", "Sticky notes. Something the user wrote, not a setting."),
        Leave("shelf.json", "Where files on this computer are. Those files are not on the other one."),
        Leave("log.txt", "The log."),
        Leave("taskbar-hint-shown", "Remembers that a hint was shown once on this computer."),
        Leave("battery-mode-restore.json", "Undoes battery mode on this computer after a crash."),
        Leave("reminders.json", "Timers and reminders. Something the user wrote, not a setting."),
        Leave("usage", "How long each app was used, and which are left out. Private, and encrypted so that only one Windows account can read it."),
        Leave("automations-runs.json", "When each rule last ran on this computer. A record, not a choice."),
        Leave("rename-undo.jsonl", "Undoes the last rename on this computer."),
        Leave("folder-rules-history.json", "What the folder rules did on this computer, so that it can be undone."),
        Leave("game-mode-restore.json", "Undoes game mode on this computer after a crash."),
        Leave("do-not-disturb-restore.txt", "Undoes Do Not Disturb on this computer after a crash."),
        Leave("hidden-windows.json", "Brings back windows hidden on this computer if Islet is stopped."),
        Leave("windows-on-top.json", "Lets go of windows kept on top on this computer if Islet is stopped."),
        Leave("fan-probe.txt", "A report about this computer's fans."),
        Leave("fan-bringup.txt", "A report about this computer's fans."),
        Leave("fan-restore.json", "Gives this computer's fans back after a crash."),
        Leave("fan-floor.json", "The slowest speed this computer's own fans run at."),
        Leave("fan-control.log", "The fan helper's log."),
        Leave("dictation", "The speech engine and the model. Half a gigabyte, and the button on the page brings them again."),
        Leave("update", "Downloaded updates."),
        Leave("uninstall-backups", "What was removed from this computer, so that it can be put back."),
        Leave(SettingsBackup.PendingName, "A restore waiting for the next start."),
        Leave(SettingsBackup.MarkerName, "Undoes a restore that was interrupted."),
        Leave(SettingsBackup.CopiesName, "The settings from before each restore."),
    ];

    /// <summary>The entry with exactly this name, or null if nobody has classified it.</summary>
    public static DataFile? Find(string? name)
    {
        foreach (var file in InBackup)
            if (string.Equals(file.Name, name, StringComparison.Ordinal)) return file;

        foreach (var file in NotInBackup)
            if (string.Equals(file.Name, name, StringComparison.Ordinal)) return file;

        return null;
    }
}
