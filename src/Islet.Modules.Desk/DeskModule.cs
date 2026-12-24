// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Desk;

/// <summary>
/// Small things about the desktop itself, each with its own switch and each off until
/// somebody switches it on. With all of them off this reads one small file and holds
/// nothing: no window, no hook, no timer and no thread.
/// </summary>
public sealed partial class DeskModule : IModule, IConfigurableModule, IDisposable
{
    /// <summary>Stable: these go in the saved shortcuts file.</summary>
    public const string HideShortcutId = "desk.hideWindow";
    public const string ShowShortcutId = "desk.showHiddenWindow";
    public const string TopShortcutId = "desk.keepOnTop";

    /// <summary>
    /// Ctrl+Alt+Shift+M. Claimed only once the feature has been switched on, and not one of
    /// the combinations in <see cref="ShadowedShortcuts"/>. Ctrl+Alt+M was the obvious one
    /// and is how a comment is added in Word.
    /// </summary>
    internal static readonly HotKey DefaultHideShortcut =
        new(HotKeyModifiers.Control | HotKeyModifiers.Alt | HotKeyModifiers.Shift, 0x4D);

    /// <summary>Ctrl+Alt+Shift+T. PowerToys has Win+Ctrl+T for the same thing, and the two can be used side by side.</summary>
    internal static readonly HotKey DefaultTopShortcut =
        new(HotKeyModifiers.Control | HotKeyModifiers.Alt | HotKeyModifiers.Shift, 0x54);

    private DeskOptions _options = new();
    private HotCorners? _corners;
    private TrayWindows? _tray;
    private TopWindows? _top;
    private Notice? _notice;
    private Dispatcher? _dispatcher;
    private bool _running;

    public string Id => "desk";

    public string Name => "Hot corners and hide to tray";

    public string Description =>
        "Push the pointer into a corner of the screen to do something, hide a window in the tray until you want it, or keep one on top of the others.";

    /// <summary>
    /// On, because the module being on changes nothing. Every feature in it has a switch
    /// of its own and every one of those starts off; a second switch in front of them
    /// would only be something to forget.
    /// </summary>
    public bool EnabledByDefault => true;

    internal DeskOptions Options => _options;

    internal HotCorners? Corners => _corners;

    internal TrayWindows? Tray => _tray;

    internal TopWindows? Top => _top;

    /// <summary>What a corner does. Replaced by the harness, which must not lock the machine.</summary>
    internal Action<CornerAction> RunAction { get; init; } = DeskActions.Run;

    public void Start()
    {
        if (_running) return;
        _running = true;

        _dispatcher = Dispatcher.CurrentDispatcher;
        _options = DeskOptions.Load();

        // The app does this at start-up as well, because it matters even when this module
        // is off. Doing it twice costs one look for a file.
        RecoverIfInterrupted();
        Apply();
    }

    /// <summary>
    /// Brings back any window a killed copy of Islet left hidden, and lets go of any it left
    /// on top. Call it once at start-up whatever is switched on: the windows are as they are
    /// whether or not the feature still is.
    /// </summary>
    public static void RecoverIfInterrupted()
    {
        TrayWindows.Recover(new HiddenNote(HiddenNote.DefaultPath));
        TopWindows.Recover(new HiddenNote(HiddenNote.OnTopPath));
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;

        _corners?.Dispose();
        _corners = null;
        StopTray();
        StopTop();
        _notice?.Dispose();
        _notice = null;
    }

    /// <summary>The same as stopping. The host stops modules and never disposes them.</summary>
    public void Dispose() => Stop();

    // ---- what the shortcuts, the page and the command palette ask for ----

    /// <summary>Whether windows can be hidden at the moment.</summary>
    public bool CanHideWindows => _tray is not null;

    /// <summary>How many windows are hidden now.</summary>
    public int HiddenWindowCount => _tray?.Hidden.Count ?? 0;

    /// <summary>
    /// Hides a window, or the one in front when none is given. Null if it is hidden, and
    /// otherwise a sentence saying why not.
    /// </summary>
    public string? HideWindow(IntPtr window = default) => _tray is null
        ? "Hiding windows is switched off on the Desk page."
        : _tray.Hide(window == IntPtr.Zero ? NativeMethods.GetForegroundWindow() : window);

    /// <summary>Brings back the window hidden most recently. False if there was none.</summary>
    public bool ShowLastHiddenWindow() => _tray?.ShowLast() == true;

    /// <summary>Brings back every hidden window. False if one of them is not responding.</summary>
    public bool ShowAllHiddenWindows() => _tray?.ShowAll() != false;

    /// <summary>Whether windows can be kept on top at the moment.</summary>
    public bool CanKeepOnTop => _top is not null;

    /// <summary>How many windows are being kept on top now.</summary>
    public int WindowsOnTopCount => _top?.OnTop.Count ?? 0;

    /// <summary>
    /// Keeps a window on top, or lets it go, taking the one in front when none is given. Null
    /// if that was done, and otherwise a sentence saying why not.
    /// </summary>
    public string? ToggleOnTop(IntPtr window = default) => _top is null
        ? "Keeping windows on top is switched off on the Desk page."
        : _top.Toggle(window == IntPtr.Zero ? NativeMethods.GetForegroundWindow() : window);

    /// <summary>Lets every window go. False if one of them is not responding.</summary>
    public bool LetAllWindowsGo() => _top?.LetAllGo() != false;

    public object CreateSettingsView()
    {
        // The page can be opened before the module has ever run.
        if (!_running) _options = DeskOptions.Load();
        return new DeskSettingsView(this);
    }

    /// <summary>Called by the settings page whenever anything on it changes.</summary>
    internal void Save()
    {
        _options.Save();
        if (_running) Apply();
    }

    private void Apply()
    {
        if (_options.HotCorners)
        {
            _corners ??= new HotCorners(_options, RunAction);
            _corners.Apply();
        }
        else
        {
            _corners?.Dispose();
            _corners = null;
        }

        if (_options.HideToTray) StartTray();
        else StopTray();

        if (_options.KeepOnTop) StartTop();
        else StopTop();
    }

    private void StartTray()
    {
        if (_tray is not null) return;
        _tray = new TrayWindows(new HiddenNote(HiddenNote.DefaultPath));

        ShortcutRegistry.Shared.Add(
            new ShortcutAction(HideShortcutId, "Windows", "Hide the active window in the tray", DefaultHideShortcut),
            OnThisThread(() =>
            {
                if (HideWindow() is { } why) Say("Window not hidden", why);
            }));

        ShortcutRegistry.Shared.Add(
            new ShortcutAction(ShowShortcutId, "Windows", "Bring back the last hidden window", default),
            OnThisThread(() => ShowLastHiddenWindow()));
    }

    private void StopTray()
    {
        if (_tray is null) return;

        ShortcutRegistry.Shared.Remove(HideShortcutId);
        ShortcutRegistry.Shared.Remove(ShowShortcutId);
        _tray.Dispose();
        _tray = null;
    }

    private void StartTop()
    {
        if (_top is not null)
        {
            _top.Edge = _options.KeepOnTopEdge;
            return;
        }

        _top = new TopWindows(new HiddenNote(HiddenNote.OnTopPath), _options.KeepOnTopEdge);

        ShortcutRegistry.Shared.Add(
            new ShortcutAction(TopShortcutId, "Windows", "Keep the active window on top, or stop", DefaultTopShortcut),
            OnThisThread(() =>
            {
                if (ToggleOnTop() is { } why) Say("Window not kept on top", why);
            }));
    }

    private void StopTop()
    {
        if (_top is null) return;

        ShortcutRegistry.Shared.Remove(TopShortcutId);
        _top.Dispose();
        _top = null;
    }

    private void Say(string title, string text) => (_notice ??= new Notice()).Show(title, text);

    /// <summary>A shortcut arrives on the hot key service's thread; the windows belong to this one.</summary>
    private Action OnThisThread(Action work) => () => _dispatcher?.BeginInvoke(DispatcherPriority.Send, work);
}
