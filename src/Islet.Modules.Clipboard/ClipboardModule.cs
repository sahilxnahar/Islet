// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Clipboard;

/// <summary>
/// Clipboard history: everything you copy, searchable, pasted back with one press.
///
/// The module owns three things and nothing else — a message-only window that
/// listens for clipboard changes and the hotkey, a list on disk, and a window to
/// show it in. Nothing runs until <see cref="Start"/> is called, and after
/// <see cref="Stop"/> the only thing left of it is the JSON file, which is the
/// user's to delete.
/// </summary>
public sealed partial class ClipboardModule : IModule, IConfigurableModule, IDisposable
{
    /// <summary>
    /// Writes are batched behind this. Copying is bursty — a dozen copies while
    /// moving text between two documents — and rewriting the whole history file for
    /// each one would mean a dozen disk writes for one user action.
    /// </summary>
    private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(3);

    private ClipboardOptions _options = new();
    private ClipboardStore? _store;
    private ClipboardWatcher? _watcher;
    private ClipboardHistoryWindow? _window;
    private ClipboardAutoClear? _autoClear;
    private DispatcherTimer? _save;

    public string Id => "clipboard";

    public string Name => "Clipboard history";

    public string Description =>
        "Keeps what you copy and brings it back with Ctrl+Alt+V. Search as you type, " +
        "Enter pastes into whatever you were in. Nothing leaves your machine.";

    /// <summary>
    /// Off until asked for, like every module that remembers something. A utility
    /// suite that started recording the clipboard the moment it was installed,
    /// without being asked, would deserve every bit of the suspicion it got.
    /// </summary>
    public bool EnabledByDefault => false;

    public void Start()
    {
        if (_watcher is not null) return;

        EnsureLoaded();
        _store!.Changed += OnStoreChanged;

        // Built before the watcher is started, so the very first copy after
        // start-up is one auto-clear knows about.
        _autoClear = new ClipboardAutoClear(
            _options,
            Dispatcher.CurrentDispatcher,
            isUserBusy: () => _window?.IsVisible == true,
            beforeClear: () => _watcher?.SuppressNextCapture(),
            goingAway: () => _order?.Cancel());

        _autoClear.Refresh(_options);

        _watcher = new ClipboardWatcher(_options, _store);
        _watcher.HotkeyPressed += OnHotkey;
        _watcher.ClipboardSeen += OnClipboardSeen;
        _watcher.PutBackByIslet += OnPutBackByIslet;
        _watcher.Start();
        RefreshOrder();

        _save = new DispatcherTimer(DispatcherPriority.Background) { Interval = SaveDelay };
        _save.Tick += (_, _) => FlushToDisk();

        // Read the watcher rather than the settings. The hotkey in the options is
        // what the user asked for; whether Windows gave it to us is a different
        // question, and announcing the first as though it answered the second put
        // two contradicting lines next to each other in the log — the failure, then
        // this line claiming the same combination was live. Anyone reading the log
        // to find out why Ctrl+Alt+V does nothing was told it was working.
        Log.Write(_watcher.HotkeyUnavailable
            ? $"clipboard: watching; '{_options.Hotkey}' is held by another app, use the tray item"
            : $"clipboard: watching, hotkey '{_options.Hotkey}'");
    }

    public void Stop()
    {
        StopOrder();

        // Order matters: stop listening first, so nothing can arrive while the rest
        // is being torn down.
        if (_watcher is not null)
        {
            _watcher.HotkeyPressed -= OnHotkey;
            _watcher.ClipboardSeen -= OnClipboardSeen;
            _watcher.PutBackByIslet -= OnPutBackByIslet;
            _watcher.Dispose();
            _watcher = null;
        }

        // Detaches the session and power hooks. SystemEvents is static, so a module
        // that stopped without this would be kept alive by it for the life of the
        // process and would go on clearing the clipboard after being switched off.
        _autoClear?.Dispose();
        _autoClear = null;

        CleanedLinkToast.CloseAny();

        _save?.Stop();
        _save = null;

        // Close() rather than Hide(): a stopped module should be holding no windows.
        _window?.Close();
        _window = null;

        if (_store is not null)
        {
            _store.Changed -= OnStoreChanged;
            _store.Save();
            _store = null;
        }
    }

    /// <summary>
    /// Stopping a module already releases everything it holds, so this is here for
    /// the sake of the rule rather than for a second code path: the host switches
    /// modules off with <see cref="Stop"/>, never by disposing them.
    /// </summary>
    public void Dispose() => Stop();

    public object CreateSettingsView()
    {
        // Settings can be opened before the module has ever been switched on. Load
        // what is on disk first — showing default values over a settings file the
        // user has already written would mean Save quietly undid their choices, and
        // "Forget everything" would empty a history this object had never read.
        EnsureLoaded();

        return new ClipboardSettingsView(
            _options,
            ClearHistory,
            () => _watcher?.RefreshHotkey(),
            // Saving is what arms or disarms the session and power hooks. Without
            // this, turning auto-clear off would leave it running until restart.
            () =>
            {
                _autoClear?.Refresh(_options);
                RefreshOrder();
            },
            // A function, not a value: settings can be opened before Start, when
            // there is no watcher and so nothing has been claimed or refused yet,
            // and the answer changes the moment Save re-registers. No watcher means
            // no failure to report.
            () => _watcher?.HotkeyUnavailable == true);
    }

    /// <summary>
    /// Empties the history and deletes every stored image, whether or not the
    /// module is running. Goes through here rather than the settings view holding
    /// the store, because <see cref="Stop"/> lets the store go.
    /// </summary>
    private void ClearHistory()
    {
        // Somebody who wants it all forgotten means what is waiting to be pasted, too.
        _order?.Cancel();

        EnsureLoaded();
        _store!.Clear();
        _store.Save();
    }

    /// <summary>
    /// Reads settings and history from disk once. A stopped module keeps nothing in
    /// memory, so this runs again after <see cref="Stop"/>.
    /// </summary>
    private void EnsureLoaded()
    {
        if (_store is not null) return;

        _options = ClipboardOptions.Load();
        _store = new ClipboardStore(_options);
        _store.Load();
    }

    // ------------------------------------------------------------------

    private void OnHotkey(object? sender, IntPtr returnTo)
    {
        if (_store is null || _watcher is null) return;

        _window ??= new ClipboardHistoryWindow(_store, _watcher);

        // Pressing the hotkey again while the window is up means "never mind".
        if (_window.IsVisible)
        {
            _window.HideWindow();
            return;
        }

        _window.ShowFor(returnTo);
    }

    /// <summary>
    /// A copy arrived and the watcher saw it. The sequence number is the proof
    /// auto-clear needs later that the clipboard still holds that same thing.
    /// </summary>
    private void OnClipboardSeen(object? sender, uint sequence) => _autoClear?.Arm(sequence);

    private void OnPutBackByIslet(uint sequence) => _autoClear?.Carry(sequence);

    private void OnStoreChanged(object? sender, EventArgs e)
    {
        // Restarting the timer on every change means the file is written once the
        // user stops copying, not once per copy.
        _save?.Stop();
        _save?.Start();
    }

    private void FlushToDisk()
    {
        _save?.Stop();
        _store?.Save();
    }
}
