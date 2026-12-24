// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Islet.Core;

namespace Islet.Modules.Layouts;

/// <summary>One saved layout, as a list or the command palette would show it.</summary>
/// <param name="Id">Pass this back to restore it. It survives a rename.</param>
/// <param name="Detail">"6 windows on 2 monitors, saved 3 December 14:05".</param>
public sealed record LayoutSummary(string Id, string Name, string Detail);

/// <summary>
/// Saves where every window is under a name, and puts them back.
///
/// Costs nothing until used. Starting reads two small files, if they are there, because a
/// layout or a set can have a shortcut and a shortcut has to be claimed to work. There is
/// no window, no timer and no hook unless "put windows back when monitors return" is
/// on, and what that costs is set out in <see cref="MonitorWatcher"/>.
///
/// The public methods are for the settings page, the shortcuts and anything else that
/// wants to offer a layout, such as the command palette. Call them on the UI thread.
/// The desktop work happens off it, since any window can keep a caller waiting, and
/// one job at a time, since two restores at once would fight over the same windows.
/// </summary>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "A module's lifetime is Start and Stop. Stop disposes the watcher, and the semaphore never makes a handle.")]
public sealed partial class LayoutsModule : IModule, IConfigurableModule
{
    public const string SaveShortcutId = "layouts.save";
    public const string RestoreShortcutId = "layouts.restore";
    public const string UndoShortcutId = "layouts.undo";

    private const string Group = "Window layouts";

    /// <summary>
    /// What the shortcut saves to, every time. Always the same one, so that a key pressed
    /// by mistake can only ever replace the last thing the same key saved.
    /// </summary>
    internal const string QuickName = "Quick layout";

    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    private readonly IDesktop _desktop;

    private LayoutStore? _store;
    private MonitorWatcher? _watcher;
    private bool _running;
    private string? _lastUsed;
    private string _lastComplaint = "";

    /// <summary>The one thing that can be taken back, and what to call doing so.</summary>
    private (string Text, Func<Task<string>> Do, bool OfSets)? _undo;

    public LayoutsModule() : this(new Desktop(), new Launcher())
    {
    }

    /// <summary>For the checks and the harness, which supply a desktop and pretend programs of their own.</summary>
    /// <param name="pause">Between looks for a window that should be on its way.</param>
    internal LayoutsModule(IDesktop desktop, ILauncher launcher, TimeSpan? pause = null)
    {
        _desktop = desktop;
        _launcher = launcher;
        _pause = pause ?? TimeSpan.FromMilliseconds(250);
    }

    public string Id => "layouts";

    public string Name => "Window layouts";

    public string Description =>
        "Saves where all your windows are, puts them back, and opens a set of apps together.";

    /// <summary>
    /// Off until asked for, like the Snap module and for its reason: it moves windows
    /// about. It moves none by itself out of the box, but a first run should not have
    /// to be trusted about that.
    /// </summary>
    public bool EnabledByDefault => false;

    /// <summary>Raised on the UI thread when the list of layouts, or what can be undone, changes.</summary>
    public event EventHandler? Changed;

    public void Start()
    {
        if (_running) return;
        _running = true;

        var shortcuts = ShortcutRegistry.Shared;

        // None has a key out of the box, like every shortcut added since the registry
        // existed. The page that assigns one warns about keys other programs use.
        shortcuts.Add(new ShortcutAction(SaveShortcutId, Group, "Save the windows to the quick layout", default),
            () => FromShortcut(() => SaveAsync(QuickName), alwaysSay: true));
        shortcuts.Add(new ShortcutAction(RestoreShortcutId, Group, "Restore the layout used last", default),
            () => FromShortcut(RestoreLastAsync, alwaysSay: false));
        shortcuts.Add(new ShortcutAction(UndoShortcutId, Group, "Undo the last layout change", default),
            () => FromShortcut(UndoAsync, alwaysSay: false));

        SyncShortcuts();
        SyncWatcher();
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;

        _opening?.Cancel();

        var watching = _watcher is not null;
        SyncWatcher();

        // What was recorded since the monitors last changed is only in memory.
        if (watching) Store.Save();

        var shortcuts = ShortcutRegistry.Shared;
        shortcuts.Remove(SaveShortcutId);
        shortcuts.Remove(RestoreShortcutId);
        shortcuts.Remove(UndoShortcutId);
        foreach (var (id, _, _) in PerItemShortcuts()) shortcuts.Remove(id);

        _undo = null;

        // Read again on the next start, so that a settings file put back from a backup
        // while this was off is the one that counts.
        _store = null;
        _sets = null;
    }

    public object CreateSettingsView() => new LayoutsSettingsView(this);

    // ---- what can be done ----

    /// <summary>The saved layouts, in the order they were made.</summary>
    public IReadOnlyList<LayoutSummary> Layouts => [.. Store.Layouts.Select(Summarise)];

    /// <summary>What undoing would do, "Undo deleting Work", or null when there is nothing to undo.</summary>
    public string? UndoText => _undo?.Text;

    /// <summary>What can be undone was done to a set, so the page offers it beside the sets.</summary>
    internal bool UndoIsOfSets => _undo is { OfSets: true };

    /// <summary>
    /// Saves the windows as they are now. A layout that already has this name is
    /// replaced, which can be undone. Returns what happened, in a sentence.
    /// </summary>
    public async Task<string> SaveAsync(string name)
    {
        var clean = LayoutStore.CleanName(name);
        if (clean.Length == 0) return "Give the layout a name first.";

        var captured = await OffThread(() => Arranger.Capture(_desktop, LayoutStore.NewId(), clean, DateTime.UtcNow));
        if (captured.Windows.Count == 0) return "There are no open windows to save.";

        var existing = Store.FindNamed(clean);
        var before = Snapshot();

        if (existing is null)
        {
            Store.Layouts.Add(captured);
        }
        else
        {
            // Same id and same spelling, so its shortcut goes on working.
            captured = captured with { Id = existing.Id, Name = existing.Name };
            Store.Layouts[Store.Layouts.IndexOf(existing)] = captured;
        }

        _lastUsed = captured.Id;
        var windows = Count(captured.Windows.Count, "window");
        return Keep(
            existing is null ? $"Undo saving {captured.Name}" : $"Undo replacing {captured.Name}",
            before,
            existing is null ? $"Saved {windows} as {captured.Name}." : $"Replaced {captured.Name} with {windows}.",
            existing is null ? $"{captured.Name} was removed again." : $"{captured.Name} is as it was before.");
    }

    /// <summary>
    /// Puts the windows of a layout back. Returns what happened, naming every program
    /// whose window could not be moved and why.
    /// </summary>
    public async Task<string> RestoreAsync(string id) => (await RestoreAsync(id, null)).Text;

    /// <summary>Restores whichever layout was saved or restored last.</summary>
    public Task<string> RestoreLastAsync()
    {
        var layout = (_lastUsed is { } used ? Store.Find(used) : null) ?? Store.Layouts.MaxBy(l => l.SavedUtc);
        return layout is null
            ? Task.FromResult("No layouts have been saved yet.")
            : RestoreAsync(layout.Id);
    }

    public string Rename(string id, string name)
    {
        var clean = LayoutStore.CleanName(name);
        if (Store.Find(id) is not { } layout) return "That layout is no longer there.";
        if (clean.Length == 0) return "A layout needs a name.";
        if (clean == layout.Name) return $"{layout.Name} kept its name.";
        if (Store.FindNamed(clean) is { } other && other.Id != id) return $"There is already a layout called {other.Name}.";

        var before = Snapshot();
        Store.Layouts[Store.Layouts.IndexOf(layout)] = layout with { Name = clean };
        return Keep($"Undo renaming {clean}", before,
            $"{layout.Name} is now called {clean}.", $"{clean} is called {layout.Name} again.");
    }

    /// <summary>Deletes a layout. It can be undone until something else is, or Islet closes.</summary>
    public string Delete(string id)
    {
        if (Store.Find(id) is not { } layout) return "That layout is no longer there.";

        var before = Snapshot();
        Store.Layouts.Remove(layout);
        return Keep($"Undo deleting {layout.Name}", before,
            $"Deleted {layout.Name}.", $"{layout.Name} is back.");
    }

    /// <summary>Takes back the last save, restore, rename or delete.</summary>
    public async Task<string> UndoAsync()
    {
        if (_undo is not { } undo) return "There is nothing to undo.";

        _undo = null;
        var said = await undo.Do();
        Changed?.Invoke(this, EventArgs.Empty);
        return said;
    }

    // ---- options, for the page ----

    internal bool StartMissing
    {
        get => Store.StartMissing;
        set { Store.StartMissing = value; Store.Save(); }
    }

    internal bool FollowMonitors
    {
        get => Store.FollowMonitors;
        set
        {
            Store.FollowMonitors = value;

            // Switched off, it forgets. A record of where windows were is not something
            // to go on keeping for a feature nobody is using.
            if (!value) Store.MonitorSets.Clear();
            Store.Save();
            SyncWatcher();
        }
    }

    internal bool IsRunning => _running;

    internal LayoutStore Store => _store ??= LayoutStore.Load();

    // ------------------------------------------------------------------

    private async Task<(string Text, RestoreReport? Report)> RestoreAsync(
        string id, SavedLayout? exactly, bool stillComing = false)
    {
        if ((exactly ?? Store.Find(id)) is not { } layout) return ("That layout is no longer there.", null);

        // A set has just opened what it is for. Its own list says what that is.
        var startMissing = exactly is null && !stillComing && Store.StartMissing;

        var (before, report) = await OffThread(async () =>
        {
            var now = Arranger.Capture(_desktop, "", "", DateTime.UtcNow);
            var done = await Arranger.RestoreAsync(
                _desktop, layout, bringForward: true, startMissing, _pause * 2, looks: 40, stillComing);
            return (now, done);
        });

        Log.Write($"layouts: restored {report.Restored} of {layout.Windows.Count} windows");
        if (exactly is not null) return (report.Describe(), report);

        _lastUsed = layout.Id;
        SetUndo($"Undo restoring {layout.Name}", async () =>
        {
            var undone = await RestoreAsync("", before);
            return "Back to how it was. " + undone.Text;
        });

        return (report.Describe(), report);
    }

    /// <summary>
    /// Monitors came back. Quieter than a restore that was asked for: nothing is
    /// brought forward or started, and a notification appears only when an open window
    /// could not be moved, and not twice running for the same reason.
    /// </summary>
    private async Task PutBackForMonitorsAsync(SavedLayout layout)
    {
        var report = await OffThread(() => Arranger.RestoreAsync(
            _desktop, layout, bringForward: false, startMissing: false, TimeSpan.Zero, looks: 0));

        Log.Write($"layouts: monitors changed; {report.Restored} of {layout.Windows.Count} windows in place");

        var complaint = report.HasFailures ? (report with { NotOpen = [] }).Describe() : "";
        if (complaint.Length > 0 && complaint != _lastComplaint)
            LayoutNotifier.Say("Some windows were not put back", complaint);

        _lastComplaint = complaint;
    }

    private void FromShortcut(Func<Task<string>> what, bool alwaysSay)
    {
        // The registry calls back on the thread that registered, which is this one.
        _ = RunAsync();

        async Task RunAsync()
        {
            try
            {
                var said = await what();

                // Windows moving is its own confirmation. Anything short of all of them
                // moving is not, and neither is a save.
                if (alwaysSay || !IsPlainSuccess(said)) LayoutNotifier.Say(Name, said);
            }
            catch (Exception ex)
            {
                Log.Write($"layouts: a shortcut failed ({ex.GetType().Name}: {ex.Message})");
            }
        }
    }

    /// <summary>One sentence about windows in their places, and nothing after it.</summary>
    internal static bool IsPlainSuccess(string said) =>
        said.EndsWith(" in its place.", StringComparison.Ordinal) ||
        said.EndsWith(" in their places.", StringComparison.Ordinal);

    private async Task<T> OffThread<T>(Func<T> work)
    {
        await _oneAtATime.WaitAsync();
        try { return await Task.Run(work); }
        finally { _oneAtATime.Release(); }
    }

    private async Task<T> OffThread<T>(Func<Task<T>> work)
    {
        await _oneAtATime.WaitAsync();
        try { return await Task.Run(work); }
        finally { _oneAtATime.Release(); }
    }

    // ---- keeping and undoing ----

    private List<SavedLayout> Snapshot() => [.. Store.Layouts];

    /// <summary>Saves the list as it now is and makes <paramref name="before"/> what undoing returns to.</summary>
    private string Keep(string undoText, List<SavedLayout> before, string said, string saidOnUndo)
    {
        var written = Commit();

        SetUndo(undoText, () =>
        {
            Store.Layouts.Clear();
            Store.Layouts.AddRange(before);
            return Task.FromResult(Commit() ? saidOnUndo : saidOnUndo + NotWritten);
        });

        return written ? said : said + NotWritten;
    }

    private const string NotWritten = " It could not be written to disk, so it will be lost when Islet closes.";

    private void SetUndo(string text, Func<Task<string>> undo, bool ofSets = false)
    {
        _undo = (text, undo, ofSets);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private bool Commit(Func<bool>? save = null)
    {
        var written = (save ?? Store.Save)();
        if (_running) SyncShortcuts();
        return written;
    }

    // ---- shortcuts ----

    private const string RestorePrefix = "layouts.restore.";

    /// <summary>One for each layout and each set: its id, what it is called, and what it does.</summary>
    private IEnumerable<(string Id, string Name, Action Run)> PerItemShortcuts()
    {
        foreach (var layout in Store.Layouts)
        {
            yield return (RestorePrefix + layout.Id, $"Restore {layout.Name}",
                () => FromShortcut(() => RestoreAsync(layout.Id), alwaysSay: false));
        }

        foreach (var set in SetsFile.Sets)
            yield return (OpenPrefix + set.Id, $"Open {set.Name}", () => OpenFromShortcut(set.Id));
    }

    /// <summary>
    /// Listed on the Shortcuts page and bound to nothing. The key of a layout or set that
    /// is deleted goes back to Windows but stays in the file, so undoing the deletion
    /// brings the key back with it.
    /// </summary>
    private void SyncShortcuts()
    {
        var shortcuts = ShortcutRegistry.Shared;
        var listed = shortcuts.Bindings
            .Select(b => b.Action)
            .Where(a => a.Id.StartsWith(RestorePrefix, StringComparison.Ordinal) ||
                        a.Id.StartsWith(OpenPrefix, StringComparison.Ordinal))
            .ToDictionary(a => a.Id, a => a.Name, StringComparer.Ordinal);

        foreach (var (id, name, run) in PerItemShortcuts())
        {
            if (!listed.Remove(id, out var now) || now != name)
                shortcuts.Add(new ShortcutAction(id, Group, name, default), run);
        }

        foreach (var id in listed.Keys) shortcuts.Remove(id);
    }

    private void SyncWatcher()
    {
        var wanted = _running && Store.FollowMonitors;

        if (wanted && _watcher is null)
        {
            _watcher = new MonitorWatcher(
                Store.MonitorSets,
                () => OffThread(() => Arranger.Capture(_desktop, LayoutStore.NewId(), "", DateTime.UtcNow)),
                PutBackForMonitorsAsync,
                () => Store.Save());
        }
        else if (!wanted && _watcher is not null)
        {
            _watcher.Dispose();
            _watcher = null;
        }
    }

    // ---- words ----

    private static LayoutSummary Summarise(SavedLayout layout)
    {
        var culture = CultureInfo.CurrentCulture;
        var when = layout.SavedUtc.ToLocalTime();

        return new LayoutSummary(layout.Id, layout.Name,
            $"{Count(layout.Windows.Count, "window")} on {Count(layout.Screens.Count, "monitor")}, " +
            $"saved {when.ToString("d MMMM", culture)} {when.ToString("t", culture)}");
    }

    private static string Count(int number, string what) =>
        number.ToString(CultureInfo.CurrentCulture) + " " + what + (number == 1 ? "" : "s");
}
