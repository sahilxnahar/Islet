// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.TrayTidy;

/// <summary>
/// Tidying the notification area, as far as Windows 11 allows it.
///
/// The honest summary, measured on Windows 11 build 26300 rather than assumed:
///
/// <list type="bullet">
/// <item>Reading the tray works. <c>HKCU\Control Panel\NotifyIconSettings</c> has a
/// row per icon with a PNG of it, and UI Automation reports what the shell is
/// showing right now. Together they make a complete, labelled list.</item>
/// <item>The classic approach does not exist any more. There is no
/// <c>ToolbarWindow32</c> in <c>Shell_TrayWnd</c> and <c>TrayNotifyWnd</c> has no
/// child windows at all, so <c>TB_GETBUTTON</c> and cross-process reads have
/// nothing to read.</item>
/// <item>Writing the promoted flag does not work. Setting <c>IsPromoted</c> to 1
/// takes the icon out of the hidden-icons flyout within a second or two — so the
/// shell is certainly watching the value — but it never draws it on the taskbar.
/// The Settings app's own toggle does exactly the same nothing, and restarting
/// Explorer does not help. The net effect of pinning is that the icon disappears
/// from both places.</item>
/// </list>
///
/// So this module ships what works: a labelled, hotkey-summoned panel of the
/// hidden icons, and a read-only view of the whole notification area. Pinning is
/// present but switched off, behind a plain statement of what it does here, and
/// every value it writes is recorded so that it can be undone — on demand, and
/// automatically when the module is switched off.
/// </summary>
public sealed partial class TrayTidyModule : IModule, IConfigurableModule, IDisposable
{
    /// <summary>
    /// What the settings page tells the user about pinning. Kept here because it is
    /// a finding about this machine's Windows, not a piece of view code.
    /// </summary>
    internal const string PinningFinding =
        "Measured on Windows 11 build 26300: writing the promoted flag removes an icon from the "
        + "hidden-icons flyout but does not put it on the taskbar, so it ends up nowhere. "
        + "The Windows Settings page has the same problem, and restarting Explorer does not fix it. "
        + "Nothing here can promote an icon on this build — use the reveal panel instead.";

    private TrayTidyOptions _options = new();
    private HotKey? _hotkey;
    private RevealWindow? _window;
    private bool _running;

    internal TrayTidyOptions Options => _options;

    internal bool HotkeyRegistered { get; private set; }

    /// <summary>
    /// Whether <see cref="Start"/> has run and <see cref="Stop"/> has not.
    ///
    /// The settings page needs this to tell the truth. A module that is switched
    /// off holds no shortcut, and "not registered" on its own cannot distinguish
    /// that from Windows having refused one.
    /// </summary>
    internal bool IsRunning => _running;

    /// <summary>
    /// What is actually true about this module's shortcut right now, as three
    /// distinguishable states rather than one boolean.
    ///
    /// The boolean alone was being read as "Windows refused it", which is wrong
    /// for a module that is simply switched off — and switched off is the normal
    /// state here, because <see cref="EnabledByDefault"/> is false. Anything that
    /// reports the shortcut to a human should go through this.
    /// </summary>
    internal HotkeyState Hotkey => _running
        ? (HotkeyRegistered ? HotkeyState.Active : HotkeyState.Refused)
        : HotkeyState.ModuleOff;

    public string Id => "tray-tidy";

    public string Name => "Tray tidy";

    public string Description =>
        "A readable list of the notification icons Windows has hidden, on a shortcut. "
        + "Names, not sixteen-pixel guesswork.";

    /// <summary>
    /// Windows 11 only. On Windows 10 the notification area is a real toolbar with
    /// real windows and none of the plumbing here applies — it would need the
    /// classic approach instead, which this module deliberately does not carry.
    /// </summary>
    public bool IsAvailable => WindowsVersion.IsWin11;

    public string? UnavailableReason => IsAvailable
        ? null
        : "Needs Windows 11: this reads the notification area the way Windows 11 exposes it.";

    /// <summary>
    /// Off until asked for. It takes a system-wide shortcut, and briefly opens the
    /// shell's own flyout when it reads the tray; neither belongs in a first run
    /// nobody consented to.
    /// </summary>
    public bool EnabledByDefault => false;

    public void Start()
    {
        if (_running) return;
        _running = true;

        _options = TrayTidyOptions.Load();

        _hotkey = new HotKey(ShowPanel);
        HotkeyRegistered = _hotkey.Register(_options.Hotkey);

        Log.Write(HotkeyRegistered
            ? $"tray-tidy: started, hotkey {_options.Hotkey}"
            : $"tray-tidy: started, hotkey {_options.Hotkey} unavailable");
    }

    public void Stop()
    {
        _running = false;

        // Put the machine back before letting go of anything. A module that changed
        // the tray and is now being switched off should leave no trace of it.
        var restored = RestoreAll();
        if (restored > 0) Log.Write($"tray-tidy: restored {restored} icon(s) on stop");

        _hotkey?.Dispose();
        _hotkey = null;
        HotkeyRegistered = false;

        if (_window is not null)
        {
            _window.ClosingForReal = true;
            _window.Close();
            _window = null;
        }
    }

    public object CreateSettingsView() => new TrayTidySettingsView(this);

    /// <summary>Opens the reveal panel, rescanning the tray first.</summary>
    public void ShowPanel()
    {
        if (!_running) return;

        // Built on first use: the panel exists to be summoned by a shortcut, and a
        // session that never presses it should not be carrying the window.
        _window ??= new RevealWindow();

        _window.ShowRefreshed();
    }

    /// <summary>
    /// Takes a different shortcut, and says what actually happened.
    ///
    /// When the module is switched off the gesture is written down and nothing is
    /// claimed. Registering it anyway would take a system-wide key away from other
    /// applications on behalf of a feature that is not running — and pressing it
    /// would do nothing, because <see cref="ShowPanel"/> refuses while stopped.
    /// The key is claimed by <see cref="Start"/> if and when the user turns the
    /// module on.
    /// </summary>
    internal HotkeyState ChangeHotkey(string gesture)
    {
        _options.Hotkey = gesture;
        _options.Save();

        if (!_running)
        {
            // Release anything held from an earlier run; do not take the new one.
            _hotkey?.Dispose();
            _hotkey = null;
            HotkeyRegistered = false;
            Log.Write($"tray-tidy: shortcut saved as {gesture}; not claimed while the module is off");
            return HotkeyState.ModuleOff;
        }

        _hotkey ??= new HotKey(ShowPanel);
        HotkeyRegistered = _hotkey.Register(gesture);

        Log.Write(HotkeyRegistered
            ? $"tray-tidy: shortcut is now {gesture}"
            : $"tray-tidy: shortcut {gesture} refused by Windows; none held");

        return Hotkey;
    }

    /// <summary>
    /// Writes the promoted flag for one icon, remembering what was there first so
    /// that it can be put back exactly — including putting back "no value at all",
    /// which is not the same as zero.
    /// </summary>
    internal bool SetPinned(string registryKey, bool pinned)
    {
        if (!_options.Changed.ContainsKey(registryKey))
        {
            _options.Changed[registryKey] = new PromotionRecord
            {
                Original = NotifyIconRegistry.ReadPromoted(registryKey),
            };
        }

        if (!NotifyIconRegistry.WritePromoted(registryKey, pinned ? 1 : 0))
        {
            _options.Changed.Remove(registryKey);
            _options.Save();
            return false;
        }

        _options.Save();
        Log.Write($"tray-tidy: {registryKey} IsPromoted -> {(pinned ? 1 : 0)}");
        return true;
    }

    /// <summary>
    /// Undoes every change this module has made, and forgets them. Safe to call
    /// when there is nothing to undo, which is the common case.
    /// </summary>
    internal int RestoreAll()
    {
        if (_options.Changed.Count == 0) return 0;

        var done = 0;
        foreach (var (key, record) in _options.Changed)
        {
            if (NotifyIconRegistry.WritePromoted(key, record.Original)) done++;
        }

        _options.Changed.Clear();
        _options.Save();

        return done;
    }

    public void Dispose() => Stop();
}

/// <summary>
/// The three things that can be true of this module's shortcut.
///
/// This exists because a single "registered" boolean was being turned into the
/// sentence "that shortcut is taken by something else", which is a lie whenever
/// the real reason is that the module is switched off — the usual case, since
/// this module ships off. Each state here has exactly one honest sentence.
/// </summary>
internal enum HotkeyState
{
    /// <summary>The module is off, so it holds no shortcut and claims none.</summary>
    ModuleOff = 0,

    /// <summary>Held, and pressing it opens the panel.</summary>
    Active = 1,

    /// <summary>The module is on and Windows would not give it the key.</summary>
    Refused = 2,
}
