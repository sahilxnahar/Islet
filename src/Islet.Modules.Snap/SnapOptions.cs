// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Input;
using Islet.Core;

namespace Islet.Modules.Snap;

/// <summary>
/// This module's own preferences, in its own file under %APPDATA%\Islet.
///
/// Deliberately separate from <c>Islet.Core.Settings</c>: a module's shortcuts are
/// the module's business, and keeping them here means the file can be deleted to
/// get the defaults back without losing anything else.
/// </summary>
public sealed class SnapOptions
{
    /// <summary>
    /// Shortcuts active. Separate from the module being started, so the settings
    /// page stays usable with nothing listening.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Pixels pulled in from every edge of a snapped window, outer edges included.
    /// Zero by default: windows meeting exactly is what snapping is for.
    /// </summary>
    public int Gap { get; set; }

    /// <summary>
    /// Position name to shortcut text. A position missing from the file gets its
    /// default; a position present with an empty string is deliberately unbound,
    /// which is the only way to say "leave Ctrl+Alt+Left alone".
    /// </summary>
    public Dictionary<string, string> Shortcuts { get; set; } = [];

    // ---- the four window features, every one of them off ---------------
    //
    // Each of these is off until it is asked for, separately from the module
    // being on. Snapping a window is undoable with one more shortcut; a switcher
    // that takes a key off the machine, a tab strip that minimises windows, a
    // rule that ends a program when its window closes and a dialog that
    // interposes itself on a close are all things that would be alarming to meet
    // without having chosen them.

    /// <summary>The window switcher. Its shortcut is unbound until someone sets one.</summary>
    public bool SwitcherEnabled { get; set; }

    /// <summary>The tab strip and its shortcuts.</summary>
    public bool TabsEnabled { get; set; }

    /// <summary>Ending the applications in <see cref="QuitOnCloseApps"/> when their last window goes.</summary>
    public bool QuitOnCloseEnabled { get; set; }

    /// <summary>Asking before Islet's own close action closes a protected window.</summary>
    public bool CloseProtectionEnabled { get; set; }

    /// <summary>
    /// Ask only when the window's title carries one of the marks programs use for
    /// unsaved work, rather than every time.
    ///
    /// Off by default, and it should stay off for anyone who is not sure: the
    /// title check is a guess over text and not a reading of anything — see
    /// <see cref="CloseProtection"/>. On, it means "I know my editors mark their
    /// titles and I want to be asked less"; it does not mean Islet can tell.
    /// </summary>
    public bool ConfirmOnlyWhenTitleLooksUnsaved { get; set; }

    /// <summary>
    /// Full paths of the programs to end when their last window closes. Empty, and
    /// there is no shipped list: see <see cref="QuitOnClose"/> for why there never
    /// will be one.
    /// </summary>
    public List<string> QuitOnCloseApps { get; set; } = [];

    /// <summary>Full paths of the programs to ask about before closing a window of.</summary>
    public List<string> ProtectedApps { get; set; } = [];

    /// <summary>
    /// Whether a program is on a list. Compared as a path, case-insensitively,
    /// because the executable is the only thing about a program that is the same
    /// from one launch to the next — a process id is new every time and a window
    /// title changes every minute.
    /// </summary>
    public bool QuitsOnClose(string? executablePath) => Holds(QuitOnCloseApps, executablePath);

    public bool IsProtected(string? executablePath) => Holds(ProtectedApps, executablePath);

    private static bool Holds(List<string> list, string? executablePath)
    {
        if (string.IsNullOrEmpty(executablePath)) return false;

        foreach (var entry in list)
        {
            if (string.Equals(entry, executablePath, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    /// <summary>Adds a path to a list, if it is not already there. True when it changed anything.</summary>
    public static bool AddTo(List<string> list, string? executablePath)
    {
        ArgumentNullException.ThrowIfNull(list);

        if (string.IsNullOrWhiteSpace(executablePath)) return false;
        if (Holds(list, executablePath)) return false;

        list.Add(executablePath);
        return true;
    }

    public static bool RemoveFrom(List<string> list, string? executablePath)
    {
        ArgumentNullException.ThrowIfNull(list);

        if (string.IsNullOrWhiteSpace(executablePath)) return false;

        return list.RemoveAll(entry =>
            string.Equals(entry, executablePath, StringComparison.OrdinalIgnoreCase)) > 0;
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// The shipped shortcuts. Mostly Ctrl+Alt: Win+arrow belongs to
    /// Windows own snapping, and a bare Alt combination would collide with menu
    /// access keys in every application. The four halves carry Shift as well,
    /// because Ctrl+Alt+arrow rotates the display on most Intel and AMD laptops.
    /// </summary>
    internal static readonly IReadOnlyDictionary<SnapPosition, SnapShortcut> Defaults =
        new Dictionary<SnapPosition, SnapShortcut>
        {
            // Arrows for the halves: the only four that need no thinking about.
            [SnapPosition.LeftHalf] = new(ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift, Key.Left),
            [SnapPosition.RightHalf] = new(ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift, Key.Right),
            [SnapPosition.TopHalf] = new(ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift, Key.Up),
            [SnapPosition.BottomHalf] = new(ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift, Key.Down),

            // The numpad corners sit where the corners are.
            [SnapPosition.TopLeftQuarter] = new(ModifierKeys.Control | ModifierKeys.Alt, Key.NumPad7),
            [SnapPosition.TopRightQuarter] = new(ModifierKeys.Control | ModifierKeys.Alt, Key.NumPad9),
            [SnapPosition.BottomLeftQuarter] = new(ModifierKeys.Control | ModifierKeys.Alt, Key.NumPad1),
            [SnapPosition.BottomRightQuarter] = new(ModifierKeys.Control | ModifierKeys.Alt, Key.NumPad3),

            // The number row for the thirds: 1-2-3 across, 4 and 6 for the wide ones.
            [SnapPosition.LeftThird] = new(ModifierKeys.Control | ModifierKeys.Alt, Key.D1),
            [SnapPosition.CentreThird] = new(ModifierKeys.Control | ModifierKeys.Alt, Key.D2),
            [SnapPosition.RightThird] = new(ModifierKeys.Control | ModifierKeys.Alt, Key.D3),
            [SnapPosition.LeftTwoThirds] = new(ModifierKeys.Control | ModifierKeys.Alt, Key.D4),
            [SnapPosition.RightTwoThirds] = new(ModifierKeys.Control | ModifierKeys.Alt, Key.D6),

            [SnapPosition.Maximise] = new(ModifierKeys.Control | ModifierKeys.Alt, Key.Return),
            [SnapPosition.Centre] = new(ModifierKeys.Control | ModifierKeys.Alt, Key.NumPad5),
            [SnapPosition.Restore] = new(ModifierKeys.Control | ModifierKeys.Alt, Key.Back),
        };

    /// <summary>
    /// The shortcut in force for a position: what the file says, or the default
    /// where the file is silent.
    /// </summary>
    public SnapShortcut ShortcutFor(SnapPosition position)
    {
        if (!Shortcuts.TryGetValue(position.ToString(), out var text))
        {
            return Defaults.TryGetValue(position, out var fallback) ? fallback : SnapShortcut.None;
        }

        // Present but empty: unbound on purpose.
        if (string.IsNullOrWhiteSpace(text)) return SnapShortcut.None;

        if (SnapShortcut.TryParse(text, out var parsed)) return parsed;

        Log.Write($"snap: '{text}' is not a shortcut this understands; {position} is unbound");
        return SnapShortcut.None;
    }

    /// <summary>
    /// Records a shortcut, writing the entry even when it matches the default so
    /// that a later change of default cannot silently move somebody's keys.
    /// </summary>
    public void SetShortcut(SnapPosition position, SnapShortcut shortcut) =>
        Shortcuts[position.ToString()] = shortcut.IsBound ? shortcut.ToString() : string.Empty;

    /// <summary>Forgets the user's choice for a position, so the default applies again.</summary>
    public void ClearShortcut(SnapPosition position) => Shortcuts.Remove(position.ToString());

    /// <summary>
    /// The position already using a shortcut, if any. Two positions on one key
    /// means whichever registered first wins and the other silently never fires,
    /// so the settings page refuses the clash instead.
    /// </summary>
    public SnapPosition? PositionUsing(SnapShortcut shortcut, SnapPosition except)
    {
        if (!shortcut.IsBound) return null;

        foreach (var position in SnapPositions.All)
        {
            if (position == except) continue;
            if (ShortcutFor(position) == shortcut) return position;
        }

        return null;
    }

    // ------------------------------------------------------------------

    internal static string FilePath => Path.Combine(Log.Directory, "snap-settings.json");

    public static SnapOptions Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new SnapOptions();

            var json = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize(json, SnapOptionsJson.Default.SnapOptions) ?? new SnapOptions();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Write($"snap: could not read settings, using defaults: {ex.Message}");
            return new SnapOptions();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Log.Directory);

            // Written beside the real file and moved over it, so a crash halfway
            // through leaves the previous settings rather than half of these.
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, SnapOptionsJson.Default.SnapOptions));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"snap: could not save settings: {ex.Message}");
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SnapOptions))]
internal sealed partial class SnapOptionsJson : JsonSerializerContext;
