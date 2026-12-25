// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Islet.Core;

/// <summary>One monitor, as three numbers. No name, no maker, no identifier.</summary>
public sealed record DisplayFact(int Width, int Height, int ScalePercent, bool Primary);

/// <summary>One feature and whether it is running.</summary>
public sealed record ModuleFact(string Id, ModuleState State);

/// <summary>
/// Everything a report can say. There is no free text in here: numbers, versions,
/// states and the ids Islet's own source gives its features.
/// </summary>
public sealed record DiagnosticFacts
{
    public required Version Islet { get; init; }

    public required Version Windows { get; init; }

    /// <summary>The number after the dot in "26100.2605", or null.</summary>
    public int? WindowsRevision { get; init; }

    public required Architecture Architecture { get; init; }

    public required Version Runtime { get; init; }

    public IReadOnlyList<DisplayFact> Displays { get; init; } = [];

    public IReadOnlyList<ModuleFact> Modules { get; init; } = [];

    public IReadOnlyList<LoggedError> Errors { get; init; } = [];
}

/// <summary>One error from the log, rebuilt from things already known to Islet.</summary>
/// <param name="Last">When it last happened, to the minute.</param>
public sealed record LoggedError(string What, DateTime Last, int Times);

/// <summary>
/// A short report about this copy of Islet, for somebody to paste into a GitHub issue.
///
/// <para>
/// <b>Nothing is scrubbed, because nothing private is ever let in.</b> The log is
/// written with care but it does hold paths, and Windows puts file names, account
/// names and device names into its error messages in whatever language it is set to.
/// Looking for those and taking them out would work until the first message nobody
/// thought of. So a line from the log is never copied. It is <i>recognised</i>: the
/// wording Islet's source starts the message with, the kind of exception, the error
/// code and the methods it went through are each looked up in something Islet already
/// has, and the report prints Islet's copy of them. Whatever is not recognised is
/// not mentioned, except to say that there was something.
/// </para>
/// </summary>
public static partial class Diagnostics
{
    private const int ErrorsShown = 8;
    private const int FramesShown = 4;
    private const int LinesRead = 3000;

    /// <summary>
    /// How Islet's own error messages begin, up to the point where anything about this
    /// computer is added. Copied from the calls to Log.Write. One that is missing
    /// costs a report some detail and nothing else.
    /// </summary>
    internal static readonly string[] Openings =
    [
        "accessory battery: SetupAPI unavailable, accessory levels off",
        "agents: could not list processes",
        "agents: scan failed",
        "alerts: could not show the notification",
        "alerts: settings not saved",
        "alerts: settings unreadable",
        "Appearance change refused",
        "appearance: could not read the Windows theme",
        "appearance: registry watch stopped",
        "appearance: settings not saved",
        "appearance: settings unreadable",
        "Audio mixer could not enumerate sessions",
        "Audio mixer could not reach session",
        "Audio mixer could not reach the output device",
        "Audio mixer interface mismatch",
        "audio: a device-change handler threw",
        "audio: could not list",
        "audio: could not list application sessions",
        "audio: could not make",
        "audio: could not reach",
        "audio: could not set mute on",
        "audio: could not set the volume on",
        "audio: could not watch for device changes",
        "audio: endpoint interface mismatch",
        "audio: handling a device change failed",
        "audio: no device enumerator",
        "audio: policy-config interface mismatch",
        "audio: session interface mismatch",
        "audio: settings not saved",
        "audio: settings unreadable",
        "audio: switching the default device failed",
        "audio: the policy-config object does not offer an interface we know",
        "audio: this machine has no policy-config object; cannot switch devices",
        "audio: unregistering the device watcher failed",
        "automations: a change could not be looked at",
        "automations: a command went wrong",
        "automations: a rule kept going off and was stopped",
        "automations: some of the saved rules could not be read",
        "automations: something could not be opened",
        "automations: the damaged rules could not be set aside",
        "automations: the rules are damaged",
        "automations: the rules came from somewhere else, so those that open something wait to be allowed",
        "automations: the rules could not be read",
        "automations: the rules could not be saved",
        "automations: used the previous copy of the rules, switched off",
        "automations: when the rules last ran could not be read",
        "automations: when the rules last ran could not be saved",
        "automations: Windows did not say which network this is",
        "automations: Windows would not open something",
        "automations: Windows would not say when the power changes",
        "automations: Windows would not say when windows open and close",
        "backup: could not prepare the restore",
        "backup: could not put a settings file back",
        "backup: could not read the note about an interrupted restore",
        "backup: could not remove an old copy",
        "backup: could not save",
        "backup: could not start Islet again",
        "backup: the note about an interrupted restore is unreadable",
        "backup: the restore failed",
        "backup: the waiting restore was refused",
        "bluetooth: could not read settings",
        "bluetooth: could not save settings",
        "bluetooth: did not finish disconnecting before the machine slept",
        "bluetooth: skipped a device that identifies as a keyboard or mouse and was never confirmed",
        "bluetooth: sleep handler failed",
        "bluetooth: wake handler failed",
        "camera: could not list cameras",
        "camera: could not save settings",
        "camera: did not release cleanly",
        "camera: open failed",
        "camera: settings unreadable",
        "Cannot create the startup shortcut: no process path",
        "capabilities: CallNtPowerInformation returned",
        "capabilities: could not count physical cores",
        "capabilities: could not read display adapters",
        "capabilities: could not read power capabilities",
        "capture: a picture could not be saved",
        "capture: settings not saved",
        "capture: settings unreadable",
        "capture: the clipboard was busy",
        "capture: the recognition languages could not be listed",
        "capture: the screen could not be copied",
        "capture: the text could not be read",
        "capabilities: could not read the BIOS key",
        "capabilities: could not read the processor key",
        "clipboard: auto-clear could not reach the UI thread",
        "clipboard: auto-clear did not finish before the deadline",
        "clipboard: auto-clear gave up, the clipboard stayed busy",
        "clipboard: could not claim the hotkey",
        "clipboard: could not delete a stored image",
        "clipboard: could not encrypt a stored image",
        "clipboard: could not put an entry back on the clipboard",
        "clipboard: could not read settings, using defaults",
        "clipboard: could not read the history",
        "clipboard: could not record a copy",
        "clipboard: could not restore the original link",
        "clipboard: could not rewrite the clipboard",
        "clipboard: could not save settings",
        "clipboard: could not save the history",
        "clipboard: could not send the paste keystroke",
        "clipboard: could not set the history aside",
        "clipboard: could not show the cleaned-link notice",
        "clipboard: could not tidy the image folder",
        "clipboard: password-field check failed",
        "clipboard: privacy markers unreadable, skipping this copy",
        "clipboard: the history could not be opened",
        "clipboard: the paste keystroke was blocked",
        "clipboard: thumbnail failed to decode",
        "clipboard: Windows refused the format listener",
        "clipboard: Windows would not bring the previous window forward",
        "convert: a colour profile could not be read",
        "convert: a colour profile could not be used",
        "convert: a file failed",
        "convert: an unfinished file could not be removed",
        "convert: batch failed",
        "convert: could not list",
        "convert: could not open the folder",
        "convert: could not open the Store",
        "convert: metadata not copied",
        "convert: retried without metadata",
        "convert: skipped a WIC component",
        "convert: the details could not be read",
        "convert: the mark's colours could not be converted",
        "convert: WIC enumeration failed",
        "convert: WIC factory unavailable",
        "convert: Windows could not find the colour profile",
        "Could not clean up",
        "Could not clear the Do Not Disturb note",
        "Could not close",
        "Could not disable start at login",
        "Could not enable start at login",
        "Could not open",
        "Could not open the fan report",
        "Could not read settings, using defaults",
        "Could not read shortcuts, using defaults",
        "Could not read the connection cost",
        "Could not read the current track",
        "Could not read the fan probe report",
        "Could not read the install location",
        "Could not read the track position",
        "Could not record the fan restore point",
        "Could not record the game mode restore point",
        "Could not remove",
        "Could not save settings",
        "Could not save shortcuts",
        "Could not save the learned fan floor",
        "Could not start the update",
        "Could not tell the update helper that Islet started",
        "Could not tidy the update folder",
        "Could not unpack the update",
        "Dark title bar unavailable",
        "desk: a list of windows could not be read",
        "desk: a list of windows could not be written",
        "desk: a window message went wrong",
        "desk: corners cannot hear about full-screen programs or drags on this machine",
        "desk: corners could not follow a window change",
        "desk: could not follow a hidden window",
        "desk: Islet did not shut down cleanly",
        "desk: settings not saved",
        "desk: settings unreadable",
        "desk: the shell refused",
        "Desktop icons: could not find the desktop window",
        "display: could not ask the screens about brightness",
        "display: not allowed to set panel brightness",
        "display: settings not saved",
        "display: settings unreadable",
        "display: the panel refused a brightness change",
        "display: WMI was not reachable",
        "Do Not Disturb could not be read, so it has not been put back yet",
        "Do Not Disturb left alone: could not record it first",
        "Do Not Disturb: Windows refused",
        "Drive list failed",
        "Fan control tick failed",
        "Fan probe failed to start",
        "Fatal",
        "Game mode did not shut down cleanly last time; restored",
        "Game mode recovery failed",
        "Hand-back on exit failed",
        "Home sensors failed",
        "Hot keys: shutdown timed out",
        "input: cleaning mode could not hook the keyboard",
        "input: cleaning mode could not hook the mouse",
        "input: cleaning mode faulted",
        "input: key injector stopped",
        "input: mouse injector stopped",
        "input: raw-input thread did not start; falling back to the delta heuristic",
        "input: raw-input watcher stopped",
        "input: settings not saved",
        "input: settings unreadable",
        "island: asking for notifications failed",
        "island: checking the calendar failed",
        "island: could not read the island settings for the timer",
        "island: could not watch",
        "island: device battery poll failed",
        "island: download scan failed",
        "island: downloads watcher hiccup",
        "island: extras failed to start",
        "island: extras settings not saved",
        "island: extras settings unreadable",
        "island: no audio meter on this machine",
        "island: notifications could not be read",
        "island: the calendar could not be read",
        "island: the next meeting could not be worked out",
        "island: Windows refused the foreground for island.focus",
        "Keep awake: Windows refused the request",
        "layouts: a program did not start",
        "layouts: a shortcut failed",
        "layouts: could not show a notification",
        "layouts: failed from the page",
        "layouts: following the monitors failed",
        "layouts: not saved",
        "dictation: a download could not be written",
        "dictation: a download stopped",
        "dictation: a program did not say whether it was a password box",
        "dictation: a server answered",
        "dictation: download",
        "dictation: engine and model removed",
        "dictation: microphone",
        "dictation: no text",
        "dictation: not copied",
        "dictation: not everything could be removed",
        "dictation: settings not saved",
        "dictation: settings unreadable",
        "dictation: the download could not be put away",
        "dictation: the speech process stopped",
        "layouts: the file could not be read",
        "layouts: part of a set could not be opened",
        "layouts: part of a set failed",
        "layouts: a set failed from the page",
        "layouts: the file of sets could not be read",
        "layouts: the installed apps could not be listed",
        "layouts: the sets were not saved",
        "layouts: Windows would not open part of a set",
        "layouts: Windows refused a window hook",
        "network: a download leg failed",
        "network: a download leg reached its limit",
        "network: a latency request failed",
        "network: an upload leg failed",
        "network: could not read the adapter tables",
        "network: the page could not read the connection",
        "network: the speed test failed",
        "network: WlanOpenHandle returned",
        "machine: could not read this machine",
        "Media command failed",
        "menu bar: cannot list drives",
        "menu bar: sensor read failed",
        "menu bar: settings not saved",
        "menu bar: settings unreadable",
        "menu bar: SetupAPI unavailable, peripheral battery off",
        "menu bar: SetupAPI unavailable, USB count off",
        "Menu bar: Windows refused the appbar registration",
        "Network adapter list failed",
        "Network change notifications unavailable",
        "Network reading failed",
        "Notification toggle failed",
        "Now playing failed to start",
        "Now playing unavailable",
        "Now playing: not supported on this build of Windows",
        "nvidia-smi failed",
        "nvidia-smi timed out",
        "Palette: could not count ports",
        "Palette: could not read settings, using defaults",
        "Palette: could not read the port table",
        "Palette: could not save settings",
        "Palette: a plug-in could not be run",
        "Palette: a plug-in could not be turned on",
        "Palette: a plug-in is not what it was when it was turned on",
        "Palette: the plug-ins folder could not be made",
        "Palette: the plug-ins folder could not be opened",
        "Palette: the plug-ins folder could not be read",
        "Palette: which plug-ins are on could not be read",
        "Palette: which plug-ins are on could not be saved",
        "pomodoro: settings not saved",
        "pomodoro: settings unreadable",
        "eye breaks: settings not saved",
        "eye breaks: settings unreadable",
        "focus guard: settings damaged and kept aside",
        "focus guard: settings damaged and not kept aside",
        "focus guard: settings not saved",
        "focus guard: settings unreadable",
        "planner: settings not saved",
        "planner: settings unreadable",
        "planner: the notes could not be opened",
        "planner: the notes could not be saved",
        "planner: the notes could not be set aside",
        "planner: the notes could not be understood",
        "planner: the to-dos could not be opened",
        "planner: the to-dos could not be saved",
        "planner: the to-dos could not be set aside",
        "planner: the to-dos could not be understood",
        "planner: used the previous copy of the notes",
        "planner: used the previous copy of the to-dos",
        "presenter: a window of its own went wrong",
        "presenter: Escape belongs to another program",
        "presenter: settings not saved",
        "presenter: settings unreadable",
        "presenter: something went wrong, so everything is off",
        "presenter: the rings stopped",
        "presenter: the screen could not be copied",
        "presenter: the tools took too long to end",
        "presenter: the window in use would not have the sheet behind it",
        "presenter: Windows would not say where the mouse is",
        "presenter: Windows would not scale the picture",
        "power: settings not saved",
        "power: settings unreadable",
        "power: Windows refused a timer",
        "Battery mode: brightness change refused",
        "Battery mode: could not keep a note",
        "Battery mode: the note from last time",
        "Battery mode: Windows would not say",
        "Battery mode recovery failed",
        "files: asking who has a file open failed",
        "files: no undo record could be written",
        "files: the duplicates page failed",
        "files: the rename page failed",
        "files: the shell could not recycle",
        "files: the undo record could not be",
        "folder rules: a folder could not be made",
        "folder rules: a folder could not be watched",
        "folder rules: something went wrong while looking",
        "folder rules: the damaged rules could not be set aside",
        "folder rules: the history could not be read",
        "folder rules: the history could not be saved",
        "folder rules: the rules are damaged",
        "folder rules: the rules came from somewhere else, so they wait to be looked at",
        "folder rules: the rules could not be read",
        "folder rules: the rules could not be saved",
        "folder rules: the shell could not recycle",
        "folder rules: the shell stopped a batch of",
        "folder rules: undone",
        "folder rules: Windows would not move a file",
        "Power plan change failed",
        "Power plan change refused, code",
        "preview: a file could not be looked at",
        "preview: a folder could not be counted",
        "preview: a key could not be looked at",
        "preview: a player was still closing after two seconds",
        "preview: a recording could not be played",
        "preview: File Explorer did not say what is selected",
        "preview: something could not be opened",
        "preview: something of the kind",
        "preview: the choices could not be read",
        "preview: the choices could not be saved",
        "preview: the player did not close cleanly",
        "preview: what is selected could not be found out",
        "preview: Windows would not let the preview hear the Space key",
        "Quick panel: a toggle was refused by Windows",
        "radial: could not list the actions",
        "radial: settings not saved",
        "radial: settings unreadable",
        "Recovery hand-back failed",
        "scratchpad: could not read",
        "scratchpad: could not save",
        "Sensor helper failed to start",
        "shelf: could not read",
        "shelf: could not read settings, using defaults",
        "shelf: could not reveal",
        "shelf: could not save",
        "shelf: could not save settings",
        "shelf: the drag failed",
        "shelf: the shell would not give an icon",
        "snap: could not read settings, using defaults",
        "snap: could not save settings",
        "snap: DWM would not release a thumbnail",
        "startup: a task folder could not be read",
        "startup: an app manifest could not be read",
        "startup: could not read",
        "startup: no sign-in time",
        "startup: the scan failed",
        "startup: the shell log could not be read",
        "startup: the switch was refused",
        "sound: could not ask who is using the microphone",
        "storage: the memory could not be read",
        "storage: the scan failed",
        "storage: the shell could not recycle",
        "storage: the shell stopped",
        "Test feed returned",
        "timers: settings not saved",
        "timers: settings unreadable",
        "timers: the reminders could not be read",
        "timers: the reminders could not be saved",
        "timers: the reminders could not be set aside",
        "timers: the sound could not be played",
        "timers: used the previous copy of the reminders",
        "timers: Windows refused a timer",
        "usage: a day could not be read",
        "usage: a file could not be written or deleted",
        "usage: cannot hear which program comes to the front on this machine",
        "usage: settings not saved",
        "usage: settings unreadable",
        "usage: the lists of programs could not be read",
        "text-replace: clipboard unusable",
        "text-replace: clipboard verification failed (wanted",
        "text-replace: copying the old list failed",
        "text-replace: could not read settings, using defaults",
        "text-replace: could not read the clipboard",
        "text-replace: could not read the clipboard for the placeholder",
        "text-replace: could not read the list",
        "text-replace: could not read the old app's list",
        "text-replace: could not restore the clipboard",
        "text-replace: could not save settings",
        "text-replace: could not save the list",
        "text-replace: could not set the clipboard",
        "text-replace: elevation check failed",
        "text-replace: injection failed",
        "text-replace: injector thread did not exit cleanly",
        "text-replace: keyboard callback error",
        "text-replace: mouse hook failed",
        "text-replace: password-field check failed",
        "text-replace: SendInput delivered",
        "text-tools: a list of voices could not be read",
        "text-tools: a program could not be asked about its text",
        "text-tools: a program did not say what is selected",
        "text-tools: settings not saved",
        "text-tools: settings unreadable",
        "text-tools: the bar cannot hear the keyboard or the mouse",
        "text-tools: the clipboard could not be put back",
        "text-tools: the speech engine did not start",
        "text-tools: Windows could not open it",
        "text-tools: Windows could not play the voice",
        "text-tools: Windows does not say when the mouse is used, so the bar cannot come by itself",
        "The firmware refused a fan level",
        "The update scheduler stopped",
        "tray-tidy: could not read the tray",
        "tray-tidy: could not write",
        "tray-tidy: scan failed",
        "tray-tidy: settings not saved",
        "tray-tidy: settings unreadable",
        "tray: could not read the icon's visibility",
        "tray: taskbar hint skipped",
        "Unhandled",
        "Update check failed",
        "Update check returned",
        "Update download failed",
        "Update failed",
        "Update refused",
        "Update refused: Islet is running from a drive root, which cannot be swapped",
        "Update refused: the archive contains an entry that points outside it",
        "Update refused: the archive does not contain an Islet.exe",
        "Update refused: the release publishes no checksum for",
        "upkeep: a recycle batch was stopped part-way",
        "upkeep: catalogue target refused by the allowlist",
        "upkeep: clearing failed",
        "upkeep: could not export",
        "upkeep: could not read Store packages",
        "upkeep: could not read the messaging rules, using none",
        "upkeep: could not read the services list",
        "upkeep: could not read winget's list",
        "upkeep: could not remove",
        "upkeep: could not save the messaging rules",
        "upkeep: could not write the XML for",
        "upkeep: disk survey failed",
        "upkeep: disk survey refused a leftover at the moment of deleting",
        "upkeep: disk survey refused a leftover that is now a link",
        "upkeep: emptying the Recycle Bin returned",
        "upkeep: messaging scan failed",
        "upkeep: messaging sweep failed",
        "upkeep: reading the installed list failed",
        "upkeep: refused by the allowlist at delete time",
        "upkeep: refused by the registry gate at delete time",
        "upkeep: refused to remove a Windows task",
        "upkeep: reg.exe would not run",
        "upkeep: removing leftovers failed",
        "upkeep: schtasks failed",
        "upkeep: schtasks would not run",
        "upkeep: stopped waiting for an uninstaller; it is still going",
        "upkeep: stopped watching a winget run; it is still going",
        "upkeep: the shell refused a recycle batch of",
        "upkeep: the shell refused or stopped a recycle batch of",
        "upkeep: the uninstaller would not run",
        "upkeep: uninstall failed",
        "upkeep: winget check failed",
        "upkeep: winget dscv3 gave unreadable JSON for",
        "upkeep: winget list exited",
        "upkeep: winget run failed",
        "upkeep: winget upgrade exited",
        "upkeep: winget would not run",
        "wallpaper: cannot read",
        "wallpaper: could not list screens",
        "wallpaper: could not save settings",
        "wallpaper: layout refused",
        "wallpaper: settings unreadable",
        "wallpaper: the desktop refused",
        "wallpaper: the desktop would not answer",
        "watch: a frame could not be read",
        "watch: a still could not be read",
        "watch: a still of this window could not be taken",
        "watch: could not start capturing",
        "watch: Direct3D device setup failed",
        "watch: no capture device, so the picker cannot show anything",
        "watch: no Direct3D device could be created; capture is unavailable",
        "watch: settings not saved",
        "watch: settings unreadable",
        "watch: the capture service refused this window",
        "watch: the window did not draw anything within two seconds",
    ];

    /// <summary>The kinds of exception that can be named. Anything else is "another kind of error".</summary>
    internal static readonly string[] ExceptionNames =
    [
        "AccessViolationException", "AggregateException", "AnimationException", "ApplicationException",
        "ArgumentException", "ArgumentNullException", "ArgumentOutOfRangeException", "ArithmeticException",
        "BadImageFormatException", "COMException", "CryptographicException", "CultureNotFoundException",
        "DecoderFallbackException", "DirectoryNotFoundException", "DivideByZeroException", "DllNotFoundException",
        "DriveNotFoundException", "ElementNotAvailableException", "EndOfStreamException",
        "EntryPointNotFoundException", "Exception", "ExternalException", "FileFormatException",
        "FileLoadException", "FileNotFoundException", "FormatException", "HttpRequestException", "IOException",
        "IndexOutOfRangeException", "InsufficientMemoryException", "InvalidCastException", "InvalidDataException",
        "InvalidEnumArgumentException", "InvalidOperationException", "InvalidProgramException", "JsonException",
        "KeyNotFoundException", "ManagementException", "MarshalDirectiveException", "MissingFieldException",
        "MissingMethodException", "NetworkInformationException", "NotImplementedException",
        "NotSupportedException", "NullReferenceException", "ObjectDisposedException",
        "OperationCanceledException", "OutOfMemoryException", "OverflowException", "PathTooLongException",
        "PlatformNotSupportedException", "RegexMatchTimeoutException", "ResourceReferenceKeyNotFoundException",
        "SEHException", "SecurityException", "SocketException", "SynchronizationLockException",
        "TargetInvocationException", "TaskCanceledException", "ThreadStateException", "TimeoutException",
        "TypeInitializationException", "TypeLoadException", "UnauthorizedAccessException", "UriFormatException",
        "WaitHandleCannotBeOpenedException", "Win32Exception", "XamlParseException", "XmlException",
    ];

    // Longest first, so that "Could not open the fan report" is not read as "Could not open".
    private static readonly string[] LongestFirst =
        [.. Openings.OrderByDescending(static o => o.Length)];

    private static readonly HashSet<string> Known = new(ExceptionNames, StringComparer.Ordinal);

    // ------------------------------------------------------------------
    // Gathering
    // ------------------------------------------------------------------

    /// <summary>Reads the facts. Nothing here runs until somebody asks for a report.</summary>
    public static DiagnosticFacts Collect(ModuleHost? host)
    {
        IReadOnlyList<ModuleFact> modules = host is null
            ? []
            : [.. host.Modules.Select(m => new ModuleFact(m.Id, host.StateOf(m.Id)))];

        return new DiagnosticFacts
        {
            Islet = Updater.Current,
            Windows = WindowsVersion.Current,
            WindowsRevision = ReadRevision(),
            Architecture = RuntimeInformation.OSArchitecture,
            Runtime = Environment.Version,
            Displays =
            [
                .. Screens.All().Select(static s => new DisplayFact(
                    s.Bounds.Width, s.Bounds.Height, (int)Math.Round(s.Scale * 100), s.IsPrimary)),
            ],
            Modules = modules,
            Errors = ErrorsIn(ReadLog(), [.. modules.Select(static m => m.Id)]),
        };
    }

    private static int? ReadRevision()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            return key?.GetValue("UBR") as int?;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return null;
        }
    }

    private static string[] ReadLog()
    {
        try
        {
            // Shared for writing: other threads of Islet are logging while this reads.
            using var stream = new FileStream(Log.FilePath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);

            var lines = new Queue<string>();
            while (reader.ReadLine() is { } line)
            {
                lines.Enqueue(line);
                if (lines.Count > LinesRead) lines.Dequeue();
            }

            return [.. lines];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    // ------------------------------------------------------------------
    // Writing it out
    // ------------------------------------------------------------------

    /// <summary>The report, exactly as it will be shown and exactly as it will be copied.</summary>
    public static string Compose(DiagnosticFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);

        var text = new StringBuilder();
        Line($"Islet {facts.Islet.ToString(3)}");

        var revision = facts.WindowsRevision is { } r ? "." + r.ToString(CultureInfo.InvariantCulture) : "";
        Line($"Windows {facts.Windows.Major}.{facts.Windows.Minor}.{facts.Windows.Build}{revision}, "
             + $"{facts.Architecture}, .NET {facts.Runtime.ToString(3)}");

        Line("");
        Line(facts.Displays.Count == 0 ? "Displays: none reported" : "Displays:");
        foreach (var display in facts.Displays)
        {
            Line($"  {display.Width} x {display.Height} at {display.ScalePercent}%"
                 + (display.Primary ? " (main)" : ""));
        }

        Line("");
        Modules("On", ModuleState.Running);
        Modules("Failed to start", ModuleState.Failed);
        Modules("Not available here", ModuleState.Unavailable);
        Modules("Off", ModuleState.Stopped);

        Line("");
        Line(facts.Errors.Count == 0 ? "Recent errors: none in the log" : "Recent errors, newest first:");
        foreach (var error in facts.Errors)
        {
            var times = error.Times > 1 ? $" ({error.Times} times)" : "";
            Line($"  {error.Last.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}{times}  {error.What}");
        }

        return text.ToString().TrimEnd();

        void Line(string line) => text.AppendLine(line);

        void Modules(string label, ModuleState state)
        {
            var ids = facts.Modules.Where(m => m.State == state && ModuleId().IsMatch(m.Id))
                .Select(static m => m.Id).ToList();
            if (ids.Count > 0) Line($"{label}: {string.Join(", ", ids)}");
        }
    }

    // ------------------------------------------------------------------
    // Reading the log
    // ------------------------------------------------------------------

    /// <summary>The distinct errors in some lines of the log, newest first.</summary>
    internal static IReadOnlyList<LoggedError> ErrorsIn(
        IReadOnlyList<string> lines, IReadOnlyCollection<string> moduleIds)
    {
        var found = new Dictionary<string, LoggedError>(StringComparer.Ordinal);

        for (var i = 0; i < lines.Count; i++)
        {
            if (Stamp().Match(lines[i]) is not { Success: true } stamp
                || !DateTime.TryParseExact(stamp.Groups[1].Value, "yyyy-MM-dd HH:mm:ss.fff",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var when))
            {
                continue;
            }

            var first = lines[i][stamp.Length..];

            // An exception runs over many lines, and only the first has a time on it.
            var rest = new List<string>();
            while (i + 1 < lines.Count && !Stamp().IsMatch(lines[i + 1])) rest.Add(lines[++i]);

            if (Recognise(first, rest, moduleIds) is not { } what) continue;

            var times = found.TryGetValue(what, out var before) ? before.Times + 1 : 1;
            found[what] = new LoggedError(what, when, times);
        }

        return [.. found.Values.OrderByDescending(static e => e.Last).Take(ErrorsShown)];
    }

    /// <summary>
    /// Turns one message into words that were in Islet before the message was, or null
    /// if it is not an error.
    /// </summary>
    internal static string? Recognise(
        string message, IReadOnlyList<string> rest, IReadOnlyCollection<string> moduleIds)
    {
        var opening = OpeningOf(message, moduleIds);

        var kinds = new List<string>();
        foreach (var line in rest.Prepend(message)) AddKinds(line, kinds);

        if (opening is null && kinds.Count == 0) return null;

        var text = new StringBuilder(opening ?? "Something else went wrong");
        if (kinds.Count > 0) text.Append(": ").AppendJoin(", ", kinds.Distinct(StringComparer.Ordinal).Take(4));

        // The code Islet itself puts last. Only after wording we know, so that a
        // number at the end of somebody's text is not mistaken for one.
        if (opening is not null && kinds.Count == 0 && FinalCode().Match(message) is { Success: true } code)
            text.Append(" 0x").Append(code.Groups[1].Value.ToUpperInvariant());

        var frames = rest.Select(MethodIn).OfType<string>().Take(FramesShown).ToList();
        foreach (var frame in frames) text.AppendLine().Append("      at ").Append(frame);

        return text.ToString();
    }

    private static string? OpeningOf(string message, IReadOnlyCollection<string> moduleIds)
    {
        // ModuleHost starts these two with the module's id.
        foreach (var id in moduleIds)
        {
            if (!ModuleId().IsMatch(id) || !message.StartsWith(id + " ", StringComparison.Ordinal)) continue;

            var after = message.AsSpan(id.Length + 1);
            if (after.StartsWith("failed to start", StringComparison.Ordinal)) return id + " failed to start";
            if (after.StartsWith("threw while stopping", StringComparison.Ordinal)) return id + " threw while stopping";
        }

        foreach (var opening in LongestFirst)
        {
            if (!message.StartsWith(opening, StringComparison.Ordinal)) continue;

            // "Could not close" is ours. "Could not closet.docx" is not.
            if (message.Length == opening.Length || !char.IsLetterOrDigit(message[opening.Length])) return opening;
        }

        return null;
    }

    private static void AddKinds(string line, List<string> kinds)
    {
        foreach (Match match in ExceptionName().Matches(line))
        {
            var name = match.Groups[1].Value;
            if (!Known.TryGetValue(name, out var ours)) continue;

            // Win32Exception and COMException are no use without their number, which
            // ToString puts straight after the name.
            kinds.Add(match.Groups[2].Success ? ours + " " + match.Groups[2].Value : ours);
        }
    }

    /// <summary>
    /// The method on one line of a stack trace, if a method of that name exists in the
    /// code that is running. The text after it — arguments, and the path of the source
    /// file on whichever computer built it — is not looked at.
    /// </summary>
    internal static string? MethodIn(string line)
    {
        if (Frame().Match(line) is not { Success: true } match) return null;

        var full = match.Groups[1].Value;
        var dot = full.LastIndexOf('.');
        if (dot > 0 && full[dot - 1] == '.') dot--;          // "Type..ctor"
        if (dot <= 0) return null;

        var method = full[(dot + 1)..];
        var type = FindType(full[..dot]);
        if (type is null) return null;

        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public
                                 | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        var real = type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all))
            .FirstOrDefault(m => string.Equals(m.Name, method, StringComparison.Ordinal));

        // Built from what was found, not from what was read.
        return real is null ? null : type.FullName + "." + real.Name;
    }

    private static Type? FindType(string name)
    {
        // A trace writes a nested type with a dot and reflection wants a plus, so each
        // dot from the right is tried as one.
        for (var candidate = name; ;)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!assembly.IsDynamic && assembly.GetType(candidate, throwOnError: false) is { } type) return type;
            }

            var dot = candidate.LastIndexOf('.');
            if (dot <= 0) return null;
            candidate = candidate[..dot] + "+" + candidate[(dot + 1)..];
        }
    }

    [GeneratedRegex(@"^(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3})  ")]
    private static partial Regex Stamp();

    [GeneratedRegex(@"^[a-z][a-z0-9-]{0,39}\z")]
    private static partial Regex ModuleId();

    /// <summary>A type name ending in Exception, and a Windows error number in brackets if one follows.</summary>
    [GeneratedRegex(@"(?<![A-Za-z0-9_])([A-Z][A-Za-z0-9]*Exception|Exception)(?![A-Za-z0-9_])(?: (\((?:0x[0-9A-Fa-f]{8}|\d{1,5})\))(?=:))?")]
    private static partial Regex ExceptionName();

    /// <summary>
    /// A failure code at the very end, from the families Windows, COM, .NET, audio and
    /// graphics use. Not any eight digits: those could be anything.
    /// </summary>
    [GeneratedRegex(@"[ (]0x((?:8000|8001|8002|8004|8007|8013|8024|8889|887A|8898|C000)[0-9A-Fa-f]{4})\)?\z")]
    private static partial Regex FinalCode();

    [GeneratedRegex(@"^\s+at ([A-Za-z_][A-Za-z0-9_.`<>|+]{0,300})(?:\[[^\]]*\])?\(")]
    private static partial Regex Frame();
}
