// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.Palette.Plugins;
using Islet.Modules.Palette.Search;

namespace Islet.Modules.Palette;

/// <summary>
/// Whether the palette's shortcut is actually in force.
///
/// Three states, not two, because "off" and "blocked" need different words: the
/// first is what the user chose and the second is something being done to them by
/// another program.
/// </summary>
public enum PaletteShortcutState
{
    /// <summary>The module is off, so nothing is claimed — and nothing should be.</summary>
    ModuleOff = 0,

    /// <summary>Windows gave Islet the combination. Pressing it opens the palette.</summary>
    Live = 1,

    /// <summary>Wanted but refused, nearly always by another program holding it.</summary>
    Blocked = 2,
}

/// <summary>
/// A search box for the machine: press the shortcut, type a few letters, press
/// Enter.
///
/// The commands are the ones that are otherwise buried — the Explorer toggles
/// four dialogs deep, "what has port 3000", keeping the laptop awake for a
/// download — and whatever the other modules offer through
/// <see cref="IOffersCommands"/>. No command here is a feature of its own: each drives
/// something Islet already does, which is the point. A palette is worth having because
/// it collects what exists. What it adds is answers, to sums and the like, and finding
/// apps and files, because a box people already type into is where they expect both.
/// </summary>
public sealed class PaletteModule : IModule, IConfigurableModule
{
    /// <summary>The name this module's shortcut is registered under.</summary>
    internal const string HotKeyId = "palette.open";

    private readonly PaletteSettings _settings;
    private PaletteWindow? _window;
    private PaletteHost? _host;
    private bool _running;

    /// <summary>
    /// Set only from what Windows actually answered, never from the default of
    /// <see cref="LastShortcutResult"/> — which, being a struct, starts life
    /// reading as a success nobody has had yet.
    /// </summary>
    private bool _shortcutClaimed;

    public PaletteModule() => _settings = PaletteSettings.Load();

    public string Id => "palette";

    /// <summary>What its page is called, which is what the rows that lead to it ask for.</summary>
    internal const string PageTitle = "Command palette";

    public string Name => PageTitle;

    public string Description =>
        "A search box over everything, on a shortcut. Type a few letters to open an app or a " +
        "file, start a focus block, find what is using a port, or jump to any page of Islet.";

    /// <summary>
    /// Off until asked for. It takes a global shortcut, and a shortcut taken on a
    /// first run is a shortcut stolen from whatever the user already had on it.
    /// </summary>
    public bool EnabledByDefault => false;

    /// <summary>
    /// How the last attempt at taking the shortcut went. A clash is not a failure
    /// to start — the module is still there, it just has no way in until the
    /// shortcut is changed.
    ///
    /// Do not read this to decide whether the shortcut works: until Start has run
    /// it is <c>default</c>, whose Outcome is <c>Registered</c> and whose
    /// <c>Ok</c> is therefore true. Ask <see cref="ShortcutState"/> instead.
    /// </summary>
    public HotKeyResult LastShortcutResult { get; private set; }

    /// <summary>
    /// Whether the shortcut is in force, asked live rather than remembered.
    ///
    /// The settings page can be opened before the module starts, and the answer
    /// changes the moment a new combination is saved, so a value captured once is
    /// a value that goes stale while someone is looking at it.
    /// </summary>
    public PaletteShortcutState ShortcutState =>
        !_running ? PaletteShortcutState.ModuleOff
        : _shortcutClaimed ? PaletteShortcutState.Live
        : PaletteShortcutState.Blocked;

    /// <summary>
    /// What to tell the user about the shortcut, in their words. Always names the
    /// combination, so a page showing this can never render the same whether or
    /// not Windows gave it to us.
    /// </summary>
    public string ShortcutMessage => ShortcutState switch
    {
        PaletteShortcutState.ModuleOff =>
            $"Not in force: the command palette is switched off. It will ask for " +
            $"{_settings.Shortcut} when you switch it on.",

        PaletteShortcutState.Live =>
            $"{_settings.Shortcut} opens the palette. Click the box and press a " +
            "combination to change it.",

        _ => string.IsNullOrEmpty(LastShortcutResult.Message)
            ? $"{_settings.Shortcut} is not in force: Islet could not claim it."
            : LastShortcutResult.Message,
    };

    public PaletteSettings Settings => _settings;

    /// <summary>Commands other people made. Nothing is read until somebody asks.</summary>
    internal PluginSet Plugins { get; init; } = new();

    /// <summary>
    /// Hands over the running modules, which is what puts their commands, their pages
    /// and their switches in the list. Without it the palette has only its own.
    /// </summary>
    public void Connect(PaletteHost host) => _host = host ?? throw new ArgumentNullException(nameof(host));

    public void Start()
    {
        if (_running) return;

        _running = true;
        Plugins.Start();

        ApplyShortcut();
    }

    public void Stop()
    {
        _running = false;
        _shortcutClaimed = false;
        HotKeys.Shared.Unregister(HotKeyId);

        // Close rather than hide: Stop means the module is giving everything back,
        // and a hidden window still keeps a handle and a render target alive.
        _window?.Close();
        _window = null;
        Plugins.Stop();
    }

    /// <summary>
    /// Takes the shortcut named in settings, replacing whatever was held before.
    /// Safe to call while running — which is what the settings page does.
    /// </summary>
    public HotKeyResult ApplyShortcut()
    {
        if (!_running)
        {
            _shortcutClaimed = false;
            LastShortcutResult = new HotKeyResult(
                HotKeyOutcome.Refused, default, "The palette is not running.");
            return LastShortcutResult;
        }

        // The application dispatcher, not the window's: the window is built on first
        // use now, and the hot key has to be registrable before it exists.
        var dispatcher = System.Windows.Application.Current.Dispatcher;

        // The callback arrives on the hot key service's own thread unless a
        // synchronisation context was captured, and a window may only be touched
        // from the thread that made it. Going through the dispatcher by hand means
        // this is right however the module was started.
        LastShortcutResult = HotKeys.Shared.Register(
            HotKeyId,
            _settings.Shortcut,
            () => dispatcher.BeginInvoke(DispatcherPriority.Normal, Toggle));

        // From the answer, not from the request. Logging or drawing the shortcut
        // the user asked for, as though that settled whether they have it, is how
        // the clipboard module came to write "could not claim Ctrl+Shift+V" and
        // "hotkey Ctrl+Shift+V" on consecutive lines.
        _shortcutClaimed = LastShortcutResult.Ok;

        return LastShortcutResult;
    }

    /// <summary>Whether the palette is on screen right now.</summary>
    public bool IsOpen => _window?.IsOpen ?? false;

    /// <summary>Opens the palette, or closes it if it is already up.</summary>
    public void Toggle()
    {
        if (!_running) return;

        _window ??= new PaletteWindow(_settings, () => _host, new AppList(), () => new WindowsIndex(), Plugins);
        _window.Toggle();
    }

    public object CreateSettingsView() => new PaletteSettingsView(this);
}
