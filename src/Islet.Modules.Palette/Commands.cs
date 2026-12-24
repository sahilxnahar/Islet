// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using Islet.Core;
using Islet.Modules.Palette.Answers;
using Islet.Modules.Palette.Search;

namespace Islet.Modules.Palette;

/// <summary>
/// What running a command left behind.
///
/// Most commands just happen and the palette gets out of the way. Some have an
/// answer worth reading — how big the Recycle Bin was, which process was told to
/// stop — and a couple are really a way of starting a second search rather than an
/// action at all.
/// </summary>
public sealed record CommandOutcome
{
    /// <summary>Shown along the bottom of the palette for a moment before it closes.</summary>
    public string? Message { get; init; }

    /// <summary>Put this in the search box and stay open instead of closing.</summary>
    public string? FillQuery { get; init; }

    public static CommandOutcome Done { get; } = new();

    public static CommandOutcome Say(string message) => new() { Message = message };

    public static CommandOutcome Search(string query) => new() { FillQuery = query };
}

/// <summary>Something else that can be done with a row, on Ctrl+Enter.</summary>
/// <param name="Name">Fits after "Ctrl+Enter to".</param>
public sealed record SecondAction(string Name, Func<CommandOutcome> Run);

/// <summary>One line in the palette.</summary>
public sealed record PaletteCommand
{
    public required string Id { get; init; }

    public required string Title { get; init; }

    public string Subtitle { get; init; } = string.Empty;

    /// <summary>A Segoe Fluent Icons glyph.</summary>
    public string Glyph { get; init; } = "";

    /// <summary>
    /// Extra words to match on. "What is on port 3000" should be findable by typing
    /// "listening", and the dark theme by typing "night".
    /// </summary>
    public string Keywords { get; init; } = string.Empty;

    /// <summary>
    /// Asked before the command runs, when confirmation is switched on. Null for
    /// anything that can simply be done again to undo it.
    ///
    /// Part of the command, not decoration on the palette's UI: a non-null value
    /// means running this without asking destroys something, ends somebody's
    /// process or puts the machine to sleep. Anything that drives these commands
    /// from another surface either honours it or is choosing, knowingly, not to.
    /// </summary>
    public string? Confirm { get; init; }

    /// <summary>
    /// True for an entry whose whole effect is to refill the palette's own search
    /// box — a way of starting a second search rather than an action.
    ///
    /// Exposed because the radial menu has to leave these out, and was doing it by
    /// matching command ids: a list of strings in another module that silently
    /// stops being right the moment a third such entry is added here. Asking the
    /// command is a question that cannot go stale.
    /// </summary>
    public bool RefillsSearchOnly { get; init; }

    /// <summary>
    /// True when running this puts another window on screen, so the palette takes
    /// itself off it first instead of waiting about to say something.
    /// </summary>
    public bool OpensWindow { get; init; }

    /// <summary>
    /// Points added to every match. Zero for anything that does something; below
    /// zero for the entries that exist once per module, which would otherwise crowd
    /// out the thing being looked for by sharing its name.
    /// </summary>
    public int Weight { get; init; }

    /// <summary>
    /// True for something that exists only because of what was typed and will not be
    /// there next time, so there is no sense in remembering that it was used.
    /// </summary>
    public bool KeptOutOfRecent { get; init; }

    /// <summary>
    /// What a screen reader says for the row. Without it, it reads out the whole record,
    /// property names, braces and all.
    /// </summary>
    public string Spoken => (From is null ? string.Empty : $"From the plug-in {From}: ")
                            + (Subtitle.Length == 0 ? Title : $"{Title}. {Subtitle}")
                            + (Second is null ? string.Empty : $". Control Enter to {Second.Name}");

    /// <summary>Shown in place of the glyph once there is one.</summary>
    public RowIcon? Icon { get; init; }

    public SecondAction? Second { get; init; }

    /// <summary>
    /// A question that is asked whatever the settings say. <see cref="Confirm"/> is about
    /// what is a nuisance to undo and can be switched off; this is about running something
    /// because its name was near enough to what was typed.
    /// </summary>
    public string? MustAsk { get; init; }

    /// <summary>
    /// True when it asks Windows to open something, which can take any length of time. It
    /// is run on a thread of its own, with the palette already out of the way.
    /// </summary>
    public bool TakesItsTime { get; init; }

    /// <summary>A picture of the thing itself, beside its name.</summary>
    public RowIcon? Picture { get; init; }

    /// <summary>What Enter does, to fit after "Enter to". Null for the usual word.</summary>
    public string? Verb { get; init; }

    /// <summary>
    /// The plug-in this row's words are from. Shown as a mark on the row, and said before
    /// anything else, since the words after it could say anything.
    /// </summary>
    public string? From { get; init; }

    /// <summary>
    /// For one that takes a moment and has something to say at the end of it: what to show
    /// meanwhile. The palette stays, and closing it does not stop what was begun.
    /// </summary>
    public string? Working { get; init; }

    /// <summary>The file this row is, for one that is.</summary>
    internal FoundFile? File { get; init; }

    public required Func<CommandOutcome> Run { get; init; }
}

/// <summary>
/// Everything the palette can do.
///
/// Built fresh each time the palette opens rather than held in a static list, so
/// that a toggle reads the way the machine is right now: there is no point offering
/// "Switch to dark theme" to someone already in dark mode.
/// </summary>
internal static class Commands
{
    private const string GlyphSun = "";
    private const string GlyphMoon = "";
    private const string GlyphSettings = "";
    private const string GlyphFolder = "";
    private const string GlyphPage = "";
    private const string GlyphDelete = "";
    private const string GlyphLock = "";
    private const string GlyphBolt = "";
    private const string GlyphNetwork = "";
    private const string GlyphSearch = "";
    private const string GlyphTaskbar = "";

    /// <summary>With both names in it, because somebody types the one they have as often as the one they want.</summary>
    internal static string ThemeTitle(bool dark) => dark ? "Switch from dark to light theme" : "Switch from light to dark theme";

    /// <summary>The commands that are always there.</summary>
    public static List<PaletteCommand> Build()
    {
        var dark = QuickActions.IsDarkMode();
        var hidden = QuickActions.HiddenFilesShown();
        var extensions = QuickActions.FileExtensionsShown();
        var autoHide = QuickActions.TaskbarAutoHides();
        var icons = QuickActions.DesktopIconsVisible();
        var awake = KeepAwake.IsOn;

        var commands = new List<PaletteCommand>
        {
            new()
            {
                Id = "theme",
                Title = ThemeTitle(dark),
                Subtitle = dark ? "Apps and the shell go light" : "Apps and the shell go dark",
                Glyph = dark ? GlyphSun : GlyphMoon,
                Keywords = "appearance colour color light dark night day mode personalise",
                Run = () => QuickActions.SetDarkMode(!dark)
                    ? CommandOutcome.Say(dark ? "Light theme." : "Dark theme.")
                    : CommandOutcome.Say("Windows would not change the theme."),
            },
            new()
            {
                Id = "desktop-icons",
                Title = icons ? "Hide the desktop icons" : "Show the desktop icons",
                Subtitle = "Clears the desktop without moving anything",
                Glyph = GlyphFolder,
                Keywords = "desktop clean tidy screen share presentation",
                Run = () => QuickActions.ToggleDesktopIcons()
                    ? CommandOutcome.Say(icons ? "Desktop icons hidden." : "Desktop icons shown.")
                    : CommandOutcome.Say("Could not find the desktop."),
            },
            new()
            {
                Id = "hidden-files",
                Title = hidden ? "Hide hidden files" : "Show hidden files",
                Subtitle = "File Explorer, everywhere",
                Glyph = GlyphFolder,
                Keywords = "explorer dotfiles system invisible appdata",
                Run = () => QuickActions.SetHiddenFilesShown(!hidden)
                    ? CommandOutcome.Say(hidden ? "Hidden files are hidden again." : "Hidden files are showing.")
                    : CommandOutcome.Say("Windows would not change that setting."),
            },
            new()
            {
                Id = "file-extensions",
                Title = extensions ? "Hide file extensions" : "Show file extensions",
                Subtitle = "The .txt and .exe on the end of every name",
                Glyph = GlyphPage,
                Keywords = "explorer suffix type exe txt rename",
                Run = () => QuickActions.SetFileExtensionsShown(!extensions)
                    ? CommandOutcome.Say(extensions ? "Extensions hidden." : "Extensions showing.")
                    : CommandOutcome.Say("Windows would not change that setting."),
            },
            new()
            {
                Id = "taskbar-autohide",
                Title = autoHide ? "Stop the taskbar hiding" : "Hide the taskbar automatically",
                Subtitle = autoHide ? "The taskbar stays put" : "The taskbar slides away until you reach for it",
                Glyph = GlyphTaskbar,
                Keywords = "taskbar auto hide fullscreen space",
                Run = () =>
                {
                    QuickActions.SetTaskbarAutoHide(!autoHide);
                    return CommandOutcome.Say(autoHide ? "The taskbar stays put." : "The taskbar hides itself.");
                },
            },

            // ---- keeping the machine awake ----

            new()
            {
                Id = "keep-awake",
                Title = awake ? "Stop keeping this PC awake" : "Keep this PC awake",
                Subtitle = awake
                    ? Describe(KeepAwake.Until)
                    : "No sleep, no screensaver, until you say otherwise",
                Glyph = GlyphBolt,
                Keywords = "caffeine insomnia sleep screensaver presentation download awake",
                Run = () =>
                {
                    if (awake)
                    {
                        KeepAwake.Off();
                        return CommandOutcome.Say("This PC can sleep again.");
                    }

                    KeepAwake.On(keepScreenOn: true, duration: null);
                    return CommandOutcome.Say("Keeping this PC awake.");
                },
            },
            new()
            {
                Id = "keep-awake-30",
                Title = "Keep this PC awake for 30 minutes",
                Subtitle = "Then it goes back to normal on its own",
                Glyph = GlyphBolt,
                Keywords = "caffeine timer half hour sleep screensaver",
                Run = () =>
                {
                    KeepAwake.On(keepScreenOn: true, duration: TimeSpan.FromMinutes(30));
                    return CommandOutcome.Say("Awake until " + Clock(DateTime.Now.AddMinutes(30)) + ".");
                },
            },
            new()
            {
                Id = "keep-awake-2h",
                Title = "Keep this PC awake for 2 hours",
                Subtitle = "Then it goes back to normal on its own",
                Glyph = GlyphBolt,
                Keywords = "caffeine timer two hours sleep screensaver",
                Run = () =>
                {
                    KeepAwake.On(keepScreenOn: true, duration: TimeSpan.FromHours(2));
                    return CommandOutcome.Say("Awake until " + Clock(DateTime.Now.AddHours(2)) + ".");
                },
            },

            // ---- ports ----

            new()
            {
                Id = "ports",
                Title = "What is listening on a port",
                Subtitle = "Type a number — port 3000 — to find what has it",
                Glyph = GlyphNetwork,
                Keywords = "port 3000 8080 address in use listening server node dev localhost tcp",
                RefillsSearchOnly = true,
                Run = () => CommandOutcome.Search("port "),
            },
            new()
            {
                Id = "ports-all",
                Title = "List everything listening",
                Subtitle = "Every TCP port with a program waiting on it",
                Glyph = GlyphSearch,
                Keywords = "ports netstat tcp open sockets listening",
                RefillsSearchOnly = true,
                Run = () => CommandOutcome.Search("port"),
            },

            // ---- one-shot ----

            new()
            {
                Id = "lock",
                Title = "Lock the screen",
                Subtitle = "Same as Win+L",
                Glyph = GlyphLock,
                Keywords = "lock away sign out secure screen",
                Run = () =>
                {
                    QuickActions.LockScreen();
                    return CommandOutcome.Done;
                },
            },
            new()
            {
                Id = "sleep",
                Title = "Sleep",
                Subtitle = "Suspends the machine now",
                Glyph = GlyphMoon,
                Keywords = "suspend standby shut power off",
                Confirm = "Put this PC to sleep?",
                Run = () =>
                {
                    QuickActions.Sleep();
                    return CommandOutcome.Done;
                },
            },
            new()
            {
                Id = "recycle-bin",
                Title = "Empty the Recycle Bin",
                Subtitle = RecycleBinSubtitle(),
                Glyph = GlyphDelete,
                Keywords = "trash bin delete space disk clean",
                Confirm = "Empty the Recycle Bin? Windows will ask as well.",
                Run = () => QuickActions.EmptyRecycleBin()
                    ? CommandOutcome.Say("Recycle Bin emptied.")
                    : CommandOutcome.Say("The Recycle Bin was not emptied."),
            },

            // ---- places in Windows people hunt for ----

            new()
            {
                Id = "settings-display",
                Title = "Open display settings",
                Subtitle = "Resolution, scaling, night light",
                Glyph = GlyphSettings,
                Keywords = "monitor screen resolution scale hdr brightness",
                Run = () => Open("ms-settings:display", "Display settings"),
            },
            new()
            {
                Id = "settings-sound",
                Title = "Open sound settings",
                Subtitle = "Output device, volume, app volumes",
                Glyph = GlyphSettings,
                Keywords = "audio speakers headphones microphone volume",
                Run = () => Open("ms-settings:sound", "Sound settings"),
            },
            new()
            {
                Id = "settings-bluetooth",
                Title = "Open Bluetooth and devices",
                Subtitle = "Pair, unpair, find a device",
                Glyph = GlyphSettings,
                Keywords = "bluetooth pair mouse keyboard headphones devices",
                Run = () => Open("ms-settings:bluetooth", "Bluetooth settings"),
            },
            new()
            {
                Id = "settings-apps",
                Title = "Open installed apps",
                Subtitle = "Uninstall or repair something",
                Glyph = GlyphSettings,
                Keywords = "uninstall programs remove software add",
                Run = () => Open("ms-settings:appsfeatures", "Installed apps"),
            },
            new()
            {
                Id = "settings-startup",
                Title = "Open startup apps",
                Subtitle = "What launches when you sign in",
                Glyph = GlyphSettings,
                Keywords = "startup boot login launch slow autostart",
                Run = () => Open("ms-settings:startupapps", "Startup apps"),
            },
            new()
            {
                Id = "settings-update",
                Title = "Open Windows Update",
                Subtitle = "Check for updates",
                Glyph = GlyphSettings,
                Keywords = "update patch upgrade windows version",
                Run = () => Open("ms-settings:windowsupdate", "Windows Update"),
            },
            new()
            {
                Id = "settings-power",
                Title = "Open power and battery",
                Subtitle = "Power mode, screen and sleep timeouts",
                Glyph = GlyphBolt,
                Keywords = "battery power plan performance sleep timeout",
                Run = () => Open("ms-settings:powersleep", "Power and battery"),
            },
            new()
            {
                Id = "islet-log",
                Title = "Open Islet's folder",
                Subtitle = Log.Directory,
                Glyph = GlyphFolder,
                Keywords = "log settings json appdata diagnostics bug report",
                Run = () => Open(Log.Directory, "Islet's folder"),
            },
        };

        return commands;
    }

    /// <summary>
    /// Commands that only exist because of what has been typed.
    ///
    /// "port 3000" is the one that earns its keep: the answer to "something is
    /// already using port 3000" is a live reading of the machine, not an entry in a
    /// fixed list, and the thing you want to do next is almost always to stop it.
    /// The other is a sum, a conversion or a date, which <see cref="Answering"/> works out.
    /// </summary>
    /// <param name="listening">
    /// Where the readings come from. A parameter because reading them takes the best
    /// part of a tenth of a second, which is too long to do again for every letter of
    /// "port 3000"; see <see cref="PortReadings"/>.
    /// </param>
    public static List<PaletteCommand> ForQuery(
        string query, bool confirmRisky, Func<IReadOnlyList<ListeningPort>> listening)
    {
        var found = new List<PaletteCommand>();
        var text = query.Trim();
        if (text.Length == 0) return found;

        if (Answering.CommandFor(text, Surroundings.Present()) is { } answer) return [answer];

        var looksLikePorts =
            text.StartsWith("port", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith(':') ||
            IsAllDigits(text);

        if (!looksLikePorts) return found;

        var wanted = DigitsIn(text);

        IReadOnlyList<ListeningPort> ports;
        try
        {
            ports = listening();
        }
        catch (Exception ex)
        {
            Log.Write("Palette: could not read the port table — " + ex.Message);
            return found;
        }

        foreach (var port in ports)
        {
            var number = port.Port.ToString(CultureInfo.InvariantCulture);
            if (wanted.Length > 0 && !number.StartsWith(wanted, StringComparison.Ordinal)) continue;

            var pid = port.ProcessId.ToString(CultureInfo.InvariantCulture);
            found.Add(new PaletteCommand
            {
                Id = "port-" + number,
                Title = $"Port {number} — {port.ProcessName}",
                Subtitle = $"pid {pid}, listening on {port.Address}. Enter stops it.",
                Glyph = GlyphNetwork,
                Keywords = "port listening " + number + " " + port.ProcessName + " " + pid,
                Confirm = confirmRisky
                    ? $"Stop {port.ProcessName} (pid {pid}) and free port {number}?"
                    : null,
                Run = () =>
                {
                    var (ok, message) = Ports.Free(port.ProcessId);
                    return CommandOutcome.Say(ok ? $"Port {number} is free. {message}" : message);
                },
            });

            if (found.Count >= 12) break;
        }

        if (found.Count == 0 && wanted.Length > 0)
        {
            found.Add(new PaletteCommand
            {
                Id = "port-free-" + wanted,
                Title = $"Nothing is listening on port {wanted}",
                Subtitle = "That port is free",
                Glyph = GlyphNetwork,
                Keywords = "port " + wanted,
                Run = () => CommandOutcome.Say($"Port {wanted} is free."),
            });
        }

        return found;
    }

    /// <summary>
    /// Whether what was typed has been dealt with, so that looking for a file by that name
    /// would be beside the point: a sum, or a port. Not "portfolio", which only begins so.
    /// </summary>
    internal static bool IsAnswered(string query, IReadOnlyList<PaletteCommand> live)
    {
        if (live is [{ Id: "answer" }]) return true;

        var number = query.StartsWith("port", StringComparison.OrdinalIgnoreCase) ? query[4..] : query.TrimStart(':');
        return number.Trim().All(char.IsDigit);
    }

    // ---- small helpers ----

    private static CommandOutcome Open(string target, string what)
    {
        QuickActions.OpenSettingsPage(target);
        return CommandOutcome.Say(what + " opened.");
    }

    private static bool IsAllDigits(string text)
    {
        foreach (var c in text)
        {
            if (!char.IsDigit(c)) return false;
        }

        return text.Length > 0;
    }

    private static string DigitsIn(string text)
    {
        var digits = new System.Text.StringBuilder();
        foreach (var c in text)
        {
            if (char.IsDigit(c)) digits.Append(c);
        }

        return digits.ToString();
    }

    private static string Clock(DateTime when) =>
        when.ToString("HH:mm", CultureInfo.CurrentCulture);

    private static string Describe(DateTime? until) =>
        until is { } when ? "Awake until " + Clock(when) : "Awake until you switch it off";

    private static string RecycleBinSubtitle()
    {
        var bytes = QuickActions.RecycleBinSize();
        return bytes == 0 ? "It is already empty" : Size(bytes) + " to reclaim";
    }

    private static string Size(ulong bytes)
    {
        string[] units = ["bytes", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;

        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return value.ToString(unit == 0 ? "0" : "0.#", CultureInfo.CurrentCulture) + " " + units[unit];
    }
}
