// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Snap;

/// <summary>
/// The four window features that are not snapping: the switcher, the tab strip,
/// quit on close, and close protection.
///
/// They live together because they share one idea of what a window is
/// (<see cref="WindowList"/>) and one set of verbs for touching one
/// (<see cref="WindowActions"/>), and because each of them is a handful of lines
/// once those two exist. They are kept out of <see cref="SnapModule"/> so that
/// the module stays what it was — start, stop, settings — rather than growing a
/// second personality.
///
/// Every shortcut here goes through <see cref="ShortcutRegistry"/> rather than
/// <c>RegisterHotKey</c>, so all of them turn up on Islet's Shortcuts page where
/// they can be seen, changed and cleared. Every one of them is <b>unbound</b> out
/// of the box: seven new global shortcuts claimed on a first run would be seven
/// shortcuts taken from whatever the user already had on them.
///
/// A feature's shortcuts exist only while that feature is on. A shortcut listed
/// on the Shortcuts page is therefore one that works, rather than one that may or
/// may not depending on a checkbox three pages away.
/// </summary>
internal sealed class WindowFeatures : IDisposable
{
    internal const string SwitcherShortcutId = "snap.switcher";
    internal const string TabsAddShortcutId = "snap.tabs.add";
    internal const string TabsRemoveShortcutId = "snap.tabs.remove";
    internal const string TabsNextShortcutId = "snap.tabs.next";
    internal const string TabsPreviousShortcutId = "snap.tabs.previous";
    internal const string TabsClearShortcutId = "snap.tabs.clear";
    internal const string CloseShortcutId = "snap.close";

    private const string Group = "Windows";

    private readonly TabGroup _tabs = new();

    private SnapOptions _options;
    private SwitcherWindow? _switcher;
    private TabStripWindow? _strip;
    private QuitOnClose? _quit;
    private bool _running;

    internal WindowFeatures(SnapOptions options) =>
        _options = options ?? throw new ArgumentNullException(nameof(options));

    /// <summary>The live tab group. For the settings page and the harness.</summary>
    internal TabGroup Tabs => _tabs;

    internal QuitOnClose? Quitter => _quit;

    internal SwitcherWindow? Switcher => _switcher;

    /// <summary>The strip, once a group exists. For the harness, which clicks a real tab on it.</summary>
    internal TabStripWindow? Strip => _strip;

    // ------------------------------------------------------------------

    /// <summary>
    /// Claims the shortcuts for whichever of the four are switched on, and starts
    /// the quit-on-close sweep if that is one of them. Call on the UI thread.
    /// </summary>
    internal void Start()
    {
        if (_running) return;
        _running = true;

        Register();

        _quit = new QuitOnClose(_options);
        _quit.Start();
    }

    /// <summary>
    /// Gives everything back: the shortcuts, the windows, the sweep. The tab group
    /// is emptied but its windows are left alone — minimised windows are an
    /// ordinary state and restoring four of them onto one rectangle because a
    /// module was switched off would be worse than leaving them.
    /// </summary>
    internal void Stop()
    {
        _running = false;

        Unregister();

        _quit?.Dispose();
        _quit = null;

        _strip?.Close();
        _strip = null;

        _switcher?.Close();
        _switcher = null;

        _tabs.Clear();
    }

    public void Dispose() => Stop();

    /// <summary>Re-reads the options into a running set of features.</summary>
    internal void ApplyOptions(SnapOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));

        if (!_running) return;

        Register();

        _quit?.ApplyOptions(_options);

        if (!_options.TabsEnabled)
        {
            _strip?.Close();
            _strip = null;
            _tabs.Clear();
        }

        if (!_options.SwitcherEnabled)
        {
            _switcher?.Close();
            _switcher = null;
        }
    }

    // ---- shortcuts ----

    private void Register()
    {
        var registry = ShortcutRegistry.Shared;

        // Re-registering an id replaces its handler, and removing one that was
        // never added is a no-op, so this is safe to run on every options change.
        Bind(registry, _options.SwitcherEnabled, SwitcherShortcutId, "Show the window switcher", ShowSwitcher);

        Bind(registry, _options.TabsEnabled, TabsAddShortcutId,
            "Add the window in front to the tab group", () => AddForegroundToTabs());
        Bind(registry, _options.TabsEnabled, TabsRemoveShortcutId,
            "Take the window in front out of the tab group", () => RemoveForegroundFromTabs());
        Bind(registry, _options.TabsEnabled, TabsNextShortcutId,
            "Next tab in the group", () => StepTabs(1));
        Bind(registry, _options.TabsEnabled, TabsPreviousShortcutId,
            "Previous tab in the group", () => StepTabs(-1));
        Bind(registry, _options.TabsEnabled, TabsClearShortcutId, "Break up the tab group", ClearTabs);

        Bind(registry, _options.CloseProtectionEnabled, CloseShortcutId,
            "Close the window in front, asking first if it is protected", CloseForeground);
    }

    private static void Bind(ShortcutRegistry registry, bool wanted, string id, string name, Action run)
    {
        if (!wanted)
        {
            registry.Remove(id);
            return;
        }

        // Unbound by default — `default(HotKey)` is the empty one. The Shortcuts
        // page lists it with no shortcut until somebody gives it one.
        registry.Add(new ShortcutAction(id, Group, name, default), run);
    }

    private static void Unregister()
    {
        var registry = ShortcutRegistry.Shared;

        registry.Remove(SwitcherShortcutId);
        registry.Remove(TabsAddShortcutId);
        registry.Remove(TabsRemoveShortcutId);
        registry.Remove(TabsNextShortcutId);
        registry.Remove(TabsPreviousShortcutId);
        registry.Remove(TabsClearShortcutId);
        registry.Remove(CloseShortcutId);
    }

    // ---- the switcher ----

    /// <summary>
    /// Opens the switcher, building it the first time. Kept alive after that: a
    /// WPF window costs tens of milliseconds to build, which is exactly the delay
    /// that makes a switcher feel slower than Alt+Tab.
    /// </summary>
    internal void ShowSwitcher()
    {
        if (!_options.SwitcherEnabled) return;

        // Ctrl+Enter in the switcher adds the chosen window to the tab group,
        // which is the only sane way to build a group: the alternative is
        // bringing each window to the front by hand first.
        Action<IntPtr>? addToGroup = _options.TabsEnabled ? hwnd => AddToTabs(hwnd) : null;

        _switcher ??= new SwitcherWindow(addToGroup);
        _switcher.Open();
    }

    // ---- tabs ----

    internal bool AddForegroundToTabs() => AddToTabs(NativeMethods.GetForegroundWindow());

    internal bool AddToTabs(IntPtr hwnd)
    {
        if (!_options.TabsEnabled) return false;
        if (!_tabs.Add(hwnd)) return false;

        ShowStrip();
        return true;
    }

    internal bool RemoveForegroundFromTabs()
    {
        if (!_options.TabsEnabled) return false;

        var removed = _tabs.Remove(NativeMethods.GetForegroundWindow());

        if (_tabs.IsEmpty) HideStrip();
        return removed;
    }

    internal bool StepTabs(int by)
    {
        if (!_options.TabsEnabled) return false;

        return _tabs.Step(by, giveFocus: true);
    }

    internal void ClearTabs()
    {
        _tabs.Clear();
        HideStrip();
    }

    private void ShowStrip()
    {
        _strip ??= new TabStripWindow(_tabs);
        _strip.Follow();
    }

    private void HideStrip() => _strip?.Unfollow();

    // ---- closing ----

    /// <summary>
    /// The close action. Asks first for a protected application, and does nothing
    /// at all if the answer is no.
    /// </summary>
    internal void CloseForeground() => RequestClose(NativeMethods.GetForegroundWindow(), ConfirmCloseWindow.Ask);

    /// <summary>
    /// The same thing with the question handed in, so that the harness can answer
    /// it without a dialog on screen — and so that the decision and the act stay
    /// two separate things, which is what makes "a protected window is not closed
    /// without confirmation" a sentence that can be checked.
    /// </summary>
    internal CloseDecision RequestClose(IntPtr hwnd, Func<WindowEntry, string, bool> confirm)
    {
        ArgumentNullException.ThrowIfNull(confirm);

        var request = CloseProtection.Consider(hwnd, _options);

        switch (request.Decision)
        {
            case CloseDecision.NoWindow:
                return CloseDecision.NoWindow;

            case CloseDecision.NeedsConfirmation:
                if (request.Window is null) return CloseDecision.NoWindow;
                if (!confirm(request.Window, request.Reason))
                {
                    Log.Write($"snap: left {request.Window.App} open — close was not confirmed");
                    return CloseDecision.NeedsConfirmation;
                }

                return CloseProtection.Close(hwnd);

            default:
                return CloseProtection.Close(hwnd);
        }
    }
}
