// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Islet.Core;

/// <summary>
/// Where the island sits. Top-centre is the Mac-like default; the others exist
/// because not everyone's screen has room at the top, and because a laptop with a
/// webcam bar in the middle is a real thing.
/// </summary>
public enum IslandAnchor
{
    TopCentre = 0,
    TopLeft = 1,
    TopRight = 2,
    BottomCentre = 3,
}

public sealed class Settings
{
    /// <summary>Module id to whether the user wants it running. Absent means "on".</summary>
    public Dictionary<string, bool> Modules { get; set; } = [];

    public bool StartAtLogin { get; set; }

    /// <summary>
    /// Off by default, deliberately. An app that promises no telemetry should not
    /// contact a server on its own the first time it runs; the user turns this on, or
    /// uses the menu item, or lets winget handle it.
    /// </summary>
    public bool CheckForUpdates { get; set; }

    /// <summary>
    /// When the background check last ran, UTC. Null means never.
    ///
    /// Stored so that a laptop opened and closed six times a day asks GitHub once, not
    /// six times. It is a timestamp and nothing else: no identifier, no count, nothing
    /// that leaves this machine.
    /// </summary>
    public DateTime? LastUpdateCheckUtc { get; set; }

    /// <summary>
    /// A version the user said no to, as its release tag. Nothing is offered for that
    /// version again — not a balloon, not a button, not a menu item — until a newer one
    /// appears.
    ///
    /// <para>
    /// An update has to be refusable, and "refusable" has to mean more than a dialog
    /// that comes back tomorrow. The version is remembered rather than a date, so a
    /// release that is skipped stays skipped and the next one is still offered.
    /// </para>
    /// </summary>
    public string SkippedUpdateVersion { get; set; } = string.Empty;

    /// <summary>
    /// The version an update was being applied to when Islet last exited, if one was.
    ///
    /// <para>
    /// Read once at the next start and cleared. If it matches the version now running,
    /// the update worked and the settings window says so; if it does not, the update
    /// did not take — Setup failed, or the swap helper rolled back — and the window
    /// says that instead, which is better than the user being left to notice that the
    /// version number never changed.
    /// </para>
    /// </summary>
    public string PendingUpdateVersion { get; set; } = string.Empty;

    /// <summary>
    /// Hand rendering to the GPU instead of the CPU. Off, because it costs Islet more
    /// than it saves: seven of its twelve windows set AllowsTransparency, and WPF draws
    /// a layered window on the CPU whatever this says — including the island and the
    /// menu bar, the two that are always on screen. Switching it on loads the graphics
    /// driver stack and its threads for windows that never ask the GPU to do anything.
    /// Measured on an Intel iGPU: 90 MB and 1.8% of a core, against 57 MB and 0.9%.
    /// It is here for the machine where that trade comes out the other way.
    /// </summary>
    public bool UseHardwareRendering { get; set; }

    public IslandAnchor IslandAnchor { get; set; } = IslandAnchor.TopCentre;

    /// <summary>
    /// Which monitor the island lives on: a <see cref="ScreenInfo.Id"/>, or empty for
    /// "wherever the primary monitor is", which is the default.
    ///
    /// A monitor that is named here and not attached is not an error and must never
    /// be cleared: the island falls back to the primary screen and goes back to this
    /// one the moment it is plugged in again. Clearing it would turn one unplugged
    /// dock into a setting the user has to find and set a second time.
    /// </summary>
    public string IslandDisplay { get; set; } = string.Empty;

    /// <summary>Gap in device-independent pixels between the island and the screen edge.</summary>
    public double IslandMargin { get; set; }

    public bool IslandShowSeconds { get; set; }

    public bool IslandUse24Hour { get; set; } = true;

    // Each readout switches off on its own. Someone who wants a bare clock should be
    // able to have one without turning the whole island off.
    public bool IslandShowClock { get; set; } = true;

    public bool IslandShowDate { get; set; } = true;

    public bool IslandShowBattery { get; set; } = true;

    public bool IslandShowSystemStats { get; set; } = true;

    public bool IslandShowMedia { get; set; } = true;

    /// <summary>
    /// Fan speeds and temperature. Off by default and kept off until asked for,
    /// because switching it on starts an elevated helper and that means a UAC
    /// prompt — not something to spring on someone who wanted a clock.
    /// </summary>
    public bool ShowFans { get; set; }

    /// <summary>
    /// Slides the island out of sight when the pointer is elsewhere, leaving a sliver
    /// to aim at. Off by default: a thing that hides is harder to discover than a
    /// thing that sits there.
    /// </summary>
    public bool IslandAutoHide { get; set; }

    /// <summary>Seconds of no pointer before it slides away.</summary>
    public double IslandAutoHideDelay { get; set; } = 2.5;

    // ---- the menu bar, item by item ----
    //
    // Same principle as the island: every readout is yours to switch off, so the
    // bar can be anything from a full dashboard to a bare clock. The defaults are
    // the four most people want; disk, network and GPU are off because they are
    // noise on a machine that is not doing anything.

    /// <summary>
    /// Which monitor the bar spans, and reserves its strip from: a
    /// <see cref="ScreenInfo.Id"/>, or empty for the primary monitor. Same rule as
    /// <see cref="IslandDisplay"/> — an absent monitor falls back without being
    /// forgotten.
    /// </summary>
    public string MenuBarDisplay { get; set; } = string.Empty;

    public bool MenuBarShowLogo { get; set; } = true;

    public bool MenuBarShowCpu { get; set; } = true;

    public bool MenuBarShowMemory { get; set; } = true;

    public bool MenuBarShowDisk { get; set; }

    public bool MenuBarShowNetwork { get; set; }

    public bool MenuBarShowGpu { get; set; }

    public bool MenuBarShowFans { get; set; } = true;

    public bool MenuBarShowBattery { get; set; } = true;

    public bool MenuBarShowDate { get; set; }

    public bool MenuBarShowClock { get; set; } = true;

    public bool MenuBarUse24Hour { get; set; } = true;

    /// <summary>
    /// Height of the strip in device-independent pixels. It is reserved from the
    /// desktop work area, so this is screen space taken away from every other
    /// window — worth being able to make it small.
    /// </summary>
    public double MenuBarHeight { get; set; } = 30;

    /// <summary>
    /// How often the bar re-reads the machine and repaints, in seconds.
    ///
    /// This is the whole of Islet's idle CPU cost. The readouts themselves are
    /// microseconds; what costs is WPF repainting the strip, and it has to repaint
    /// whenever the CPU or memory figure changes, which at one second is almost
    /// every tick. One second stays the default because a vitals readout that lags
    /// is worse than useless — raise it if you would rather have the battery.
    /// </summary>
    public double MenuBarUpdateSeconds { get; set; } = 1;

    public bool GameModeHighPerformance { get; set; } = true;

    public bool GameModeSilenceNotifications { get; set; } = true;

    /// <summary>
    /// Process names game mode should close. Empty by default and only ever filled
    /// by the user: an app that closes your work uninvited is a bug, whatever the
    /// feature is called.
    /// </summary>
    public List<string> GameModeAppsToClose { get; set; } = [];

    /// <summary>
    /// Set once the first-run screen has been seen and accepted. Until then the app
    /// explains itself before doing anything.
    /// </summary>
    public bool HasSeenWelcome { get; set; }

    // ------------------------------------------------------------------

    /// <summary>
    /// Whether a module should run. A module the user has never touched falls back
    /// to its own default, which is why <paramref name="defaultOn"/> is required
    /// rather than assumed true: assuming true once turned game mode on by itself.
    /// </summary>
    public bool IsModuleEnabled(string id, bool defaultOn) =>
        Modules.TryGetValue(id, out var on) ? on : defaultOn;

    public bool IsModuleEnabled(IModule module) =>
        IsModuleEnabled(
            (module ?? throw new ArgumentNullException(nameof(module))).Id,
            module.EnabledByDefault);

    public void SetModuleEnabled(string id, bool on) => Modules[id] = on;

    // ------------------------------------------------------------------

    private static string FilePath =>
        Path.Combine(Log.Directory, "settings.json");

    public static Settings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new Settings();

            var json = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize(json, SettingsJson.Default.Settings) ?? new Settings();
        }
        catch (Exception ex)
        {
            // A corrupt settings file must not stop the app starting. Defaults, and a
            // line in the log saying why the user's preferences went missing.
            Log.Write($"Could not read settings, using defaults: {ex.Message}");
            return new Settings();
        }
    }

    public void Save()
    {
        try
        {
            System.IO.Directory.CreateDirectory(Log.Directory);

            // Write to a temporary file and move it into place, so a crash halfway
            // through leaves the previous settings intact rather than a truncated file.
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, SettingsJson.Default.Settings));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Write($"Could not save settings: {ex.Message}");
        }
    }
}

/// <summary>
/// Source-generated serialisation. Reflection-based JSON would work today and break
/// the moment anyone publishes this trimmed, which is the plan for release builds.
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Settings))]
internal sealed partial class SettingsJson : JsonSerializerContext;
