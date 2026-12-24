// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.DynamicIsland;

/// <summary>
/// The things the island notices on its own, in
/// <c>%APPDATA%\Islet\island-extras.json</c>.
///
/// Its own file rather than a corner of Islet.Core's shared settings, for the reason
/// the alerts and tray-tidy modules have one: a watched folder, a threshold and a
/// per-device warning ledger is a shape nobody else in the suite carries, and this
/// file growing a third watcher should not change every other module's settings.
///
/// Every watcher is off until someone turns it on. The island is a readout that
/// sits on top of everything the user does; a readout that starts interrupting on
/// its own the first time it runs is not one people keep.
/// </summary>
internal sealed class IslandExtrasOptions
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    internal static string FilePath => Path.Combine(Log.Directory, "island-extras.json");

    /// <summary>Whether to say so when a file finishes arriving in the watched folder.</summary>
    public bool WatchDownloads { get; set; }

    /// <summary>
    /// The folder to watch. Empty means the user's Downloads folder, resolved at the
    /// time it is used rather than written in here, so that a profile moved to
    /// another drive does not leave a dead path in a settings file.
    /// </summary>
    public string DownloadFolder { get; set; } = "";

    /// <summary>Whether to warn when an attached device's battery is nearly out.</summary>
    public bool WatchDeviceBatteries { get; set; }

    /// <summary>
    /// Whether the media row shows how far through the track it is.
    ///
    /// On by default, unlike the two watchers above: it costs one more synchronous
    /// read of three numbers the island already has a session open for, it
    /// interrupts nobody, and it disappears on its own for the players that publish
    /// no timeline.
    /// </summary>
    public bool ShowTrackProgress { get; set; } = true;

    /// <summary>
    /// Whether the media row shows the level bars while something plays.
    ///
    /// Off by default. It is the only thing on the island that costs measurable CPU
    /// while it runs — about 0.2% of one core, and only while the island is open
    /// and the music is playing — and a decoration should be something somebody
    /// chose rather than something they have to find and switch off.
    /// </summary>
    public bool ShowLevelBars { get; set; }

    /// <summary>
    /// How many times a second the level bars are redrawn.
    ///
    /// Not on the settings page, for the same reason <see cref="SettleSeconds"/> is
    /// not: it is a trade, and not one to hand to somebody through a slider. The
    /// island is a layered window — <c>AllowsTransparency</c>, which is what makes
    /// it a floating pill rather than a rectangle — and WPF redraws the whole
    /// surface of a layered window every frame rather than the part that changed.
    /// So the cost of the bars is almost entirely the frame rate, and almost
    /// nothing to do with the meter: measured on this machine, 20 a second costs
    /// about 6% of one core and 10 a second about half that, while the meter itself
    /// is a tenth of a millisecond. Ten is the default because that is where the
    /// movement still reads as movement; below about eight it steps.
    /// </summary>
    public int LevelBarsHertz { get; set; } = 10;

    /// <summary>
    /// Whether the island shows timers at all: a focus block, and those set in the Timers
    /// module. The name is older than the second kind, and it is in people's files.
    ///
    /// On by default, and it costs nothing when it is: with no timer module running
    /// the state is idle, and an idle timer draws one short row on the expanded panel
    /// and nothing whatever on the pill. Off means the island ignores the timer
    /// entirely — the block still runs, because the timer belongs to its module and
    /// not to this window; it simply has nowhere to appear.
    /// </summary>
    public bool ShowPomodoro { get; set; } = true;

    /// <summary>
    /// Whether to show other programs' notifications. Turning it on is what asks
    /// Windows for access to them; nothing else does.
    /// </summary>
    public bool WatchNotifications { get; set; }

    /// <summary>Whether to show only which program it was, and not what it said.</summary>
    public bool NotificationNameOnly { get; set; }

    /// <summary>
    /// Programs whose notifications are never shown. Their names are here because the
    /// person picked them from a list. What a notification says is never in this file.
    /// </summary>
    public List<QuietApp> NotificationLeaveOut { get; set; } = [];

    /// <summary>Whether to say when the next meeting is about to start.</summary>
    public bool WatchMeetings { get; set; }

    /// <summary>The calendar file to read. Empty means the calendar in Windows.</summary>
    public string CalendarFile { get; set; } = "";

    /// <summary>How long before a meeting to say so, in minutes.</summary>
    public int MeetingLeadMinutes { get; set; } = 10;

    /// <summary>The level at or below which a device is worth mentioning, per cent.</summary>
    public int DeviceBatteryThreshold { get; set; } = 20;

    /// <summary>
    /// Which devices have already been warned about on their current discharge, so
    /// that a restart does not start the warnings again. Keyed by device instance id.
    ///
    /// In the settings file rather than in memory because the alternative is being
    /// told about the same mouse every time Islet restarts, and Islet restarts every
    /// time the island's settings are applied.
    /// </summary>
    public List<string> WarnedDevices { get; set; } = [];

    /// <summary>
    /// How long a file's size must hold still before it counts as finished, in
    /// seconds, and how often the folder is looked at while something is in flight.
    ///
    /// Not on the settings page. It is the one number in here that trades latency
    /// against the risk of announcing a file that is still being written, and that
    /// is not a trade to hand to someone through a slider. It lives in the file so a
    /// developer chasing a problem can change it without a rebuild.
    /// </summary>
    public int SettleSeconds { get; set; } = 2;

    /// <summary>How often the attached devices are asked for their battery, in minutes.</summary>
    public int BatteryPollMinutes { get; set; } = 5;

    /// <summary>How long a notice stays on the island before it goes away, in seconds.</summary>
    public int NoticeSeconds { get; set; } = 8;

    /// <summary>
    /// The folder actually watched: the setting if it names a real one, the user's
    /// Downloads folder otherwise.
    /// </summary>
    internal string ResolveFolder()
    {
        if (!string.IsNullOrWhiteSpace(DownloadFolder) && Directory.Exists(DownloadFolder))
            return DownloadFolder;

        return DefaultFolder();
    }

    /// <summary>
    /// The real Downloads folder, not <c>%USERPROFILE%\Downloads</c>.
    ///
    /// Downloads is a known folder that people move — onto a second drive, most
    /// often — and the profile path stops being right the moment they do.
    /// SHGetKnownFolderPath is the only thing that keeps up.
    /// </summary>
    internal static string DefaultFolder()
    {
        var known = KnownFolders.Downloads();
        if (!string.IsNullOrEmpty(known)) return known;

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    internal static IslandExtrasOptions Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new IslandExtrasOptions();

            var text = File.ReadAllText(FilePath);
            var loaded = JsonSerializer.Deserialize<IslandExtrasOptions>(text, Json) ?? new IslandExtrasOptions();

            // A hand-edited file should not be able to turn a five-minute poll into a
            // busy loop, or make "finished" mean "the size held still for 0 seconds".
            loaded.DeviceBatteryThreshold = Math.Clamp(loaded.DeviceBatteryThreshold, 5, 50);
            loaded.SettleSeconds = Math.Clamp(loaded.SettleSeconds, 1, 60);
            loaded.BatteryPollMinutes = Math.Clamp(loaded.BatteryPollMinutes, 1, 120);
            loaded.NoticeSeconds = Math.Clamp(loaded.NoticeSeconds, 3, 60);
            loaded.LevelBarsHertz = Math.Clamp(loaded.LevelBarsHertz, 4, 30);
            loaded.WarnedDevices ??= [];
            loaded.DownloadFolder ??= "";
            loaded.CalendarFile ??= "";
            loaded.MeetingLeadMinutes = Math.Clamp(loaded.MeetingLeadMinutes, 1, 60);
            loaded.NotificationLeaveOut = [.. (loaded.NotificationLeaveOut ?? []).Where(a => a is { Id.Length: > 0 })];
            return loaded;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write($"island: extras settings unreadable ({ex.GetType().Name}), using defaults");
            return new IslandExtrasOptions();
        }
    }

    internal void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"island: extras settings not saved ({ex.GetType().Name})");
        }
    }
}
