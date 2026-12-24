// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Shelf;

/// <summary>
/// Two small things Windows has no answer for, in one module.
///
/// <para>
/// <b>The shelf</b> is somewhere to drop files on their way somewhere else.
/// Moving three files out of three folders into a fourth means three round trips
/// or a staging folder you then forget to delete; the shelf is the staging folder
/// that holds references rather than copies and tidies itself when you drag
/// everything out.
/// </para>
///
/// <para>
/// <b>The scratchpad</b> is a plain note that is always one keystroke away and
/// saves itself. No formatting, no documents, no file to name.
/// </para>
///
/// They are one module because they are one habit — the places you put something
/// down for a minute — and because two modules would mean two entries in every
/// list for about two hundred lines of code each.
///
/// Neither window is built until it is first asked for. Five modules once cost
/// 25–30 MB each by building their window at sign-in, and a module nobody opens
/// today should cost the few bytes of this object and nothing else.
/// </summary>
public sealed partial class ShelfModule : IModule, IConfigurableModule, IDisposable
{
    internal const string ShelfShortcutId = "shelf.show";
    internal const string ScratchpadShortcutId = "scratchpad.show";

    private ShelfOptions _options = new();
    private ShelfStore? _store;
    private ScratchpadBuffer? _scratchpad;
    private ShelfWindow? _shelfWindow;
    private ScratchpadWindow? _scratchpadWindow;
    private bool _running;

    public string Id => "shelf";

    public string Name => "Shelf and scratchpad";

    public string Description =>
        "A panel to drop files on while you decide where they go, and a plain note that " +
        "saves itself. Files are never copied — the shelf only remembers where they are.";

    /// <summary>
    /// Off until asked for. It remembers things between sessions and it claims two
    /// global shortcuts, and neither is something a utility should start doing to
    /// somebody's machine before they have chosen it.
    /// </summary>
    public bool EnabledByDefault => false;

    public void Start()
    {
        if (_running) return;

        EnsureLoaded();
        _running = true;

        // Through the registry rather than RegisterHotKey, so both of these turn up
        // on the Shortcuts page and can be changed or cleared there.
        //
        // Ctrl+Alt+D for drop and Ctrl+Alt+N for note. Ctrl+Alt+S was the obvious
        // first choice for the shelf and is already taken by something else on the
        // machine this was written on, which is the whole argument for going
        // through the registry: a clash is reported on the Shortcuts page as a
        // shortcut that did not take, rather than leaving a dead key.
        var registry = ShortcutRegistry.Shared;

        registry.Add(
            new ShortcutAction(ShelfShortcutId, "Tools", "Show the shelf",
                HotKey.ParseOr("Ctrl+Alt+D", default)),
            ShowShelf);

        registry.Add(
            new ShortcutAction(ScratchpadShortcutId, "Tools", "Show the scratchpad",
                HotKey.ParseOr("Ctrl+Alt+N", default)),
            ShowScratchpad);

        Log.Write($"shelf: {_store!.Count} item(s) on the shelf");
    }

    public void Stop()
    {
        _running = false;

        ShortcutRegistry.Shared.Remove(ShelfShortcutId);
        ShortcutRegistry.Shared.Remove(ScratchpadShortcutId);

        // The note goes to disk before anything is let go of. A module being
        // switched off is not a reason to lose what someone typed.
        _scratchpad?.Flush();

        _shelfWindow?.Close();
        _shelfWindow = null;

        _scratchpadWindow?.Close();
        _scratchpadWindow = null;

        _store?.Save();
        _store = null;
        _scratchpad = null;
    }

    /// <summary>
    /// Stopping already releases everything, so this is here for the sake of the
    /// rule rather than for a second code path: the host switches modules off with
    /// <see cref="Stop"/>.
    /// </summary>
    public void Dispose() => Stop();

    /// <summary>
    /// Shows the shelf, building its window the first time. Also what the tray
    /// item and the shortcut call.
    /// </summary>
    public void ShowShelf()
    {
        if (!_running) return;

        EnsureLoaded();
        _shelfWindow ??= Build(() => new ShelfWindow(_store!, _options), w => _shelfWindow = w);
        _shelfWindow?.Toggle();
    }

    /// <summary>Shows the scratchpad, building its window the first time.</summary>
    public void ShowScratchpad()
    {
        if (!_running) return;

        EnsureLoaded();
        _scratchpadWindow ??= Build(
            () => new ScratchpadWindow(_scratchpad!, _options), w => _scratchpadWindow = w);
        _scratchpadWindow?.Toggle();
    }

    public object CreateSettingsView()
    {
        // Settings can be opened before the module has ever run, and a page showing
        // defaults over a file the user has already written would mean saving it
        // quietly undid their choices.
        EnsureLoaded();

        return new ShelfSettingsView(_options, _store!, ApplyOptions);
    }

    // ------------------------------------------------------------------

    private void EnsureLoaded()
    {
        if (_store is not null) return;

        _options = ShelfOptions.Load();

        _store = new ShelfStore();
        _store.Load();

        _scratchpad = new ScratchpadBuffer();
        _scratchpad.Load();
    }

    /// <summary>
    /// A window that un-registers itself when it closes, so that a closed window is
    /// not kept alive by this module holding the only reference to a dead object.
    /// </summary>
    private static T Build<T>(Func<T> create, Action<T?> forget) where T : System.Windows.Window
    {
        var window = create();
        window.Closed += (_, _) => forget(null);
        return window;
    }

    private void ApplyOptions()
    {
        _options.Save();

        if (_shelfWindow is not null) _shelfWindow.Topmost = _options.ShelfOnTop;
        if (_scratchpadWindow is not null) _scratchpadWindow.Topmost = _options.ScratchpadOnTop;
    }
}
