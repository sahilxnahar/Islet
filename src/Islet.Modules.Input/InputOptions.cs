// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.Input;

/// <summary>
/// What the machine's pointer settings were before Islet changed them, kept in the
/// settings file as well as in memory.
///
/// <para>A plain class with settable properties rather than the record struct
/// <see cref="PointerSnapshot"/>, because this one has to survive a round trip
/// through a hand-editable JSON file and a half-written one must deserialise to
/// something harmless rather than throw.</para>
/// </summary>
internal sealed class SavedPointerSettings
{
    public int Threshold1 { get; set; }

    public int Threshold2 { get; set; }

    public int Acceleration { get; set; }

    public int WindowTracking { get; set; }

    public int TrackZOrder { get; set; }

    public int TrackTimeoutMs { get; set; }

    internal PointerSnapshot ToSnapshot() => new(
        true, Threshold1, Threshold2, Acceleration, WindowTracking, TrackZOrder, TrackTimeoutMs);

    internal static SavedPointerSettings From(PointerSnapshot snapshot) => new()
    {
        Threshold1 = snapshot.Threshold1,
        Threshold2 = snapshot.Threshold2,
        Acceleration = snapshot.Acceleration,
        WindowTracking = snapshot.WindowTracking,
        TrackZOrder = snapshot.TrackZOrder,
        TrackTimeoutMs = snapshot.TrackTimeoutMs,
    };
}

/// <summary>
/// This module's settings, in <c>%APPDATA%\Islet\input-settings.json</c>.
///
/// Its own file rather than the app's shared one, following the other modules: a
/// setting nobody outside this module reads has no business in the file every
/// other part of Islet has to parse.
///
/// <para><b>Everything added after scroll inversion is off.</b> Not out of
/// caution for its own sake: each of these changes how somebody's mouse or
/// keyboard behaves, and a mouse that behaves differently after an update is
/// indistinguishable from a mouse that has broken. The one thing the person has
/// not asked for must be nothing.</para>
/// </summary>
internal sealed class InputOptions
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    internal static string FilePath => Path.Combine(Log.Directory, "input-settings.json");

    // ---- scroll direction ----------------------------------------------

    /// <summary>
    /// Turn the wheel on a mouse the other way round. On, because it is what the
    /// module is for — but the module itself is off until somebody asks for it, so
    /// nothing is inverted on a machine nobody has configured.
    /// </summary>
    public bool InvertWheel { get; set; } = true;

    /// <summary>
    /// Turn the trackpad round too. Off: separating the two is the whole point,
    /// and Windows already offers this one for the trackpad on its own.
    /// </summary>
    public bool InvertTouchpad { get; set; }

    /// <summary>Sideways scrolling as well. Off, because few people have a tilt wheel
    /// and fewer want it reversed.</summary>
    public bool InvertHorizontal { get; set; }

    /// <summary>
    /// What to do about a scroll nothing could identify — no raw-input device, and
    /// deltas whose shape says nothing. Off, so an unidentified scroll behaves
    /// exactly as it did before the module was installed.
    /// </summary>
    public bool InvertUnknown { get; set; }

    // ---- scroll feel ----------------------------------------------------

    /// <summary>One notch, one distance, however fast the wheel is spun.</summary>
    public bool LinearScroll { get; set; }

    /// <summary>Break each notch into a short glide.</summary>
    public bool SmoothScroll { get; set; }

    /// <summary>
    /// Smooth the trackpad too. Off: a precision trackpad already sends the dense
    /// stream of fractions that smooth scrolling is trying to manufacture.
    /// </summary>
    public bool SmoothTouchpad { get; set; }

    /// <summary>
    /// Glide in fractions of a notch rather than whole ones. Off, and the reason
    /// is measured rather than cautious: a great many applications count wheel
    /// events instead of measuring them, and in those a notch broken into thirteen
    /// fragments scrolls thirteen notches. See <see cref="ScrollShaper.NotchStep"/>.
    /// </summary>
    public bool SmoothFineSteps { get; set; }

    /// <summary>How often a fine glide pays out, in milliseconds.</summary>
    public int SmoothTickMs { get; set; } = ScrollShaper.DefaultTickMs;

    /// <summary>How long a whole-notch glide leaves between notches.</summary>
    public int SmoothNotchGapMs { get; set; } = ScrollShaper.DefaultNotchGapMs;

    /// <summary>What share of the outstanding scroll each tick pays.</summary>
    public int SmoothDrainPercent { get; set; } = ScrollShaper.DefaultDrainPercent;

    /// <summary>
    /// Programs that already smooth their own scrolling, one per line. Browsers and
    /// Office are in here out of the box because smoothing an already-smoothed
    /// scroll does not read as smoother, it reads as a stutter.
    /// </summary>
    public string SmoothExclusions { get; set; } = string.Join('\n', ScrollExclusions.DefaultExcluded);

    /// <summary>
    /// Programs in which every mouse feature stands aside, one per line. Empty out
    /// of the box: unlike <see cref="SmoothExclusions"/> there is no program this is
    /// right for on everybody's machine, only games and drawing programs that read
    /// the mouse their own way on somebody's.
    /// </summary>
    public string LeaveAlone { get; set; } = string.Empty;

    // ---- pointer --------------------------------------------------------

    /// <summary>Switch "Enhance pointer precision" off while the module runs.</summary>
    public bool DisablePointerAcceleration { get; set; }

    /// <summary>The window under the pointer takes focus without being clicked.</summary>
    public bool FocusFollowsMouse { get; set; }

    /// <summary>How long the pointer has to rest before that happens.</summary>
    public int FocusFollowsMouseDelayMs { get; set; } = PointerSystemSettings.DefaultTrackingDelayMs;

    /// <summary>
    /// Bring that window to the front as well as focusing it. Off: raising is the
    /// half of this feature people regret, because a window that rises under a
    /// resting pointer hides the one they were reading.
    /// </summary>
    public bool FocusFollowsMouseRaise { get; set; }

    /// <summary>
    /// What was there before Islet touched any of it, so a crash can be undone by
    /// starting the module again. Null until something is changed.
    /// </summary>
    public SavedPointerSettings? PointerRestore { get; set; }

    // ---- buttons --------------------------------------------------------

    /// <summary>Drop the second click of a worn switch.</summary>
    public bool FilterExtraClicks { get; set; }

    /// <summary>How close two clicks have to be to call the second one a fault.</summary>
    public int ClickFilterMs { get; set; } = ClickFilter.DefaultThresholdMs;

    /// <summary>What the back side button does, as a shortcut action id.</summary>
    public string X1Target { get; set; } = ShortcutTargets.None;

    /// <summary>What the forward side button does.</summary>
    public string X2Target { get; set; } = ShortcutTargets.None;

    /// <summary>Hold a key and click, and it goes out as a middle click.</summary>
    public bool MiddleClickFromModifier { get; set; }

    /// <summary>
    /// The key that does it, as a virtual-key code. Alt out of the box: Control and
    /// Shift both already mean something to every list and every browser, and Alt
    /// is the one of the three a click can be added to without taking a meaning
    /// away.
    /// </summary>
    public int MiddleClickModifier { get; set; } = NativeMethods.VkMenu;

    /// <summary>
    /// Turn the wheel sideways while a key is held. Off by default: Shift and the
    /// wheel already do this in most programs, so this is for the ones that never
    /// implemented it rather than a gap in Windows.
    /// </summary>
    public bool SidewaysScroll { get; set; }

    /// <summary>The key held to mean sideways. Shift, to match what already works.</summary>
    public int SidewaysScrollModifier { get; set; } = NativeMethods.VkShift;

    // ---- keyboard -------------------------------------------------------

    /// <summary>Drop the second press of a failing key.</summary>
    public bool DebounceKeys { get; set; }

    /// <summary>How close two presses of one key have to be to call the second a fault.</summary>
    public int KeyDebounceMs { get; set; } = KeyDebounce.DefaultThresholdMs;

    /// <summary>The Windows key, tapped on its own, opens something of Islet's.</summary>
    public bool SuperKeyOpens { get; set; }

    /// <summary>What it opens. The command palette is the obvious one.</summary>
    public string SuperKeyTarget { get; set; } = ShortcutTargets.PaletteId;

    /// <summary>
    /// How long a press can last and still count as a tap. Past it the key is
    /// handed back to Windows and the Start menu opens as usual, which is the
    /// escape hatch that makes the feature safe to leave on.
    /// </summary>
    public int SuperKeyTapMs { get; set; } = SuperKeyWatcher.DefaultTapMs;

    // ---- cleaning -------------------------------------------------------

    /// <summary>How long cleaning mode locks input for.</summary>
    public int CleaningSeconds { get; set; } = Countdown.DefaultSeconds;

    /// <summary>
    /// Classify and invert input other programs injected. Off, and it stays off
    /// outside the live harness: second-guessing another tool's wheel events is
    /// not this module's business, and a macro recorder playing back a scroll
    /// should get the scroll it recorded.
    /// </summary>
    public bool ProcessInjected { get; set; }

    // ---- loading and saving ---------------------------------------------

    internal static InputOptions Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new InputOptions();

            var text = File.ReadAllText(FilePath);
            var loaded = JsonSerializer.Deserialize<InputOptions>(text, Json) ?? new InputOptions();
            loaded.Clamp();
            return loaded;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Core.Log.Write($"input: settings unreadable ({ex.GetType().Name}), using defaults");
            return new InputOptions();
        }
    }

    /// <summary>
    /// Pulls every number back inside its range. Called on load and before every
    /// save, because the file is a text file somebody can edit, and a thirty-second
    /// click filter in it would look exactly like a mouse that has stopped working.
    /// </summary>
    internal void Clamp()
    {
        CleaningSeconds = Countdown.Clamp(CleaningSeconds);
        SmoothTickMs = ScrollShaper.ClampTick(SmoothTickMs);
        SmoothNotchGapMs = ScrollShaper.ClampTick(SmoothNotchGapMs);
        SmoothDrainPercent = ScrollShaper.ClampDrain(SmoothDrainPercent);
        FocusFollowsMouseDelayMs = PointerSystemSettings.ClampDelay(FocusFollowsMouseDelayMs);
        ClickFilterMs = Math.Clamp(ClickFilterMs, ClickFilter.MinThresholdMs, ClickFilter.MaxThresholdMs);
        KeyDebounceMs = Math.Clamp(KeyDebounceMs, KeyDebounce.MinThresholdMs, KeyDebounce.MaxThresholdMs);
        SuperKeyTapMs = Math.Clamp(SuperKeyTapMs, SuperKeyWatcher.MinTapMs, SuperKeyWatcher.MaxTapMs);

        X1Target ??= ShortcutTargets.None;
        X2Target ??= ShortcutTargets.None;
        SuperKeyTarget ??= ShortcutTargets.None;
        SmoothExclusions ??= string.Empty;
        LeaveAlone ??= string.Empty;
    }

    internal void Save()
    {
        try
        {
            Clamp();

            var dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Core.Log.Write($"input: settings not saved ({ex.GetType().Name})");
        }
    }

    /// <summary>True when anything at all would be inverted.</summary>
    internal bool WantsScrollHook => InvertWheel || InvertTouchpad || InvertUnknown;

    /// <summary>True when any feature needs the mouse hook installed.</summary>
    internal bool WantsMouseHook =>
        WantsScrollHook || LinearScroll || SmoothScroll || FilterExtraClicks ||
        MiddleClickFromModifier || SidewaysScroll ||
        !string.IsNullOrEmpty(X1Target) || !string.IsNullOrEmpty(X2Target);

    /// <summary>True when any feature needs the keyboard hook installed.</summary>
    internal bool WantsKeyboardHook => DebounceKeys || SuperKeyOpens;

    /// <summary>True when any machine-wide pointer setting is being asked for.</summary>
    internal bool WantsPointerSettings => DisablePointerAcceleration || FocusFollowsMouse;
}
