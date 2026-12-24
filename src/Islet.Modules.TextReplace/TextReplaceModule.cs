// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.TextReplace;

/// <summary>
/// Text replacements: type a short trigger, get the long text.
///
/// The module owns four things — the list on disk, a low-level keyboard hook, a
/// worker thread that does the typing, and a window to edit the list in. Nothing
/// is installed until <see cref="Start"/>, and after <see cref="Stop"/> the only
/// thing left is the CSV file, which is the user's to delete.
/// </summary>
public sealed partial class TextReplaceModule : IModule, IConfigurableModule, IWorkspaceModule, IDisposable
{
    private TextReplaceOptions _options = new();
    private ReplacementStore? _store;

    /// <summary>The loaded list, for the test harness to look at. Empty before Start.</summary>
    internal IReadOnlyList<Replacement> Entries => _store?.Items ?? [];
    private ExpansionEngine? _engine;
    private TextInjector? _injector;
    private ReplacementsWindow? _window;

    public string Id => "text-replace";

    public string Name => "Text replacements";

    public string Description =>
        "Type a short trigger and it becomes the long text, in any application. " +
        "Your list stays on this machine.";

    /// <summary>
    /// Off until asked for. This module installs a system-wide keyboard hook: it
    /// sees every key on the machine, and that is not something to switch on for
    /// somebody without being asked.
    /// </summary>
    public bool EnabledByDefault => false;

    public void Start()
    {
        if (_engine is not null) return;

        _options = TextReplaceOptions.Load();

        _store ??= new ReplacementStore();
        _store.Load();

        _injector = new TextInjector();
        _engine = new ExpansionEngine(_store, _options, _injector);

        try
        {
            // Installs the hook on this thread, which is the UI thread and has the
            // message loop a low-level hook needs.
            _engine.Start();
        }
        catch (InvalidOperationException)
        {
            // The host logs the failure and marks the module Failed; make sure the
            // half-built state does not linger.
            _engine = null;
            _injector.Dispose();
            _injector = null;
            throw;
        }

        Log.Write($"text-replace: {_store.Count} replacement(s) loaded");

        OfferMigrationLater();
    }

    public void Stop()
    {
        // Order matters: stop watching the keyboard before tearing anything down,
        // so no expansion can start against objects that are going away.
        _engine?.Dispose();
        _engine = null;

        _injector?.Dispose();
        _injector = null;

        // Close rather than hide: a stopped module should hold no windows.
        _window?.Close();
        _window = null;
    }

    /// <summary>
    /// Stopping already releases everything, so this exists for the sake of the
    /// rule rather than as a second code path: the host switches modules off with
    /// <see cref="Stop"/>, never by disposing them.
    /// </summary>
    public void Dispose() => Stop();

    public string Glyph => "\uE8D2";

    /// <summary>
    /// The editor, as a page. It needs the store, which only exists once the module
    /// has started — before that there is no list to edit and saying so beats
    /// showing an empty one.
    /// </summary>
    public object CreateWorkspaceView() =>
        _store is null
            ? new TextBlock
            {
                Text = "Switch text replacement on to edit your list.",
                Foreground = System.Windows.Media.Brushes.Gray,
                Margin = new Thickness(2, 4, 0, 0),
            }
            : new ReplacementsView(_store);

    public object CreateSettingsView()
    {
        // Settings can be opened before the module has ever run, so there may be
        // nothing loaded. Load the list, but start nothing that watches the
        // keyboard.
        if (_store is null)
        {
            _store = new ReplacementStore();
            _store.Load();
        }

        return new TextReplaceSettingsView(_options, _store, this);
    }

    /// <summary>Brings the list window up, creating it the first time.</summary>
    public void ShowList()
    {
        if (_store is null)
        {
            _store = new ReplacementStore();
            _store.Load();
        }

        if (_window is null)
        {
            _window = new ReplacementsWindow(_store);
            _window.Closed += (_, _) => _window = null;
        }

        _window.Show();

        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    /// <summary>
    /// Re-reads the options into the running engine. Called by the settings page
    /// after a save, so a change takes effect without stopping the module.
    /// </summary>
    public void ApplyOptions(TextReplaceOptions options)
    {
        _options = options;
        if (_engine is not null) _engine.Options = options;
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// The standalone TextReplacements app keeps its list in its own folder, and
    /// may well still be installed and running. Offer to COPY the list across,
    /// once, and never touch the original either way.
    /// </summary>
    private void OfferMigrationLater()
    {
        if (_store is null) return;
        if (!LegacyList.ShouldOffer(_options, _store, LegacyList.DefaultPath)) return;

        // Not during Start(). A modal box while the host is still bringing modules
        // up would block the whole startup behind a question.
        _ = Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, OfferMigration);
    }

    private void OfferMigration()
    {
        if (_options.MigrationOffered || _store is null) return;

        // Asked once, whatever the answer. Recording it first means a crash in the
        // middle cannot turn this into a question that comes back every launch.
        _options.MigrationOffered = true;
        _options.Save();

        var count = LegacyList.Count(LegacyList.DefaultPath);
        if (count == 0) return;

        var answer = MessageBox.Show(
            $"The Text Replacements app has {count} replacement{(count == 1 ? "" : "s")} saved.\n\n" +
            $"Copy them into Islet?\n\n" +
            $"The original list is left exactly where it is, so the other app keeps working.",
            "Islet text replacements", MessageBoxButton.YesNo, MessageBoxImage.Question,
            MessageBoxResult.Yes);

        if (answer != MessageBoxResult.Yes) return;

        try
        {
            var added = LegacyList.CopyInto(_store, LegacyList.DefaultPath);
            _store.Save();

            Log.Write($"text-replace: copied {added} replacement(s) from the standalone app; " +
                      "the original file was not touched");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"text-replace: copying the old list failed: {ex.Message}");

            MessageBox.Show(
                $"The list could not be copied.\n\n{ex.Message}",
                "Islet text replacements", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
