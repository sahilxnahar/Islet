// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using Islet.Core;

namespace Islet.Modules.Layouts;

/// <summary>One set, as a list or the command palette would show it.</summary>
/// <param name="Detail">"3 items, then restores Desk". No names: a list may be on a screen others can see.</param>
/// <param name="NeedsChecking">It came from a backup or an edited file, and nobody has looked at it here.</param>
public sealed record AppSetSummary(string Id, string Name, string Detail, bool NeedsChecking);

/// <summary>
/// Opening things together. A part of this module because it is the other half of a
/// layout: the same page, the same undo and shortcuts, and a set can finish by restoring
/// one. Nothing here runs unless somebody asks for a set by name.
/// </summary>
public sealed partial class LayoutsModule
{
    private const string OpenPrefix = "layouts.open.";

    private readonly ILauncher _launcher;
    private readonly TimeSpan _pause;

    private SetStore? _sets;
    private CancellationTokenSource? _opening;

    internal SetStore SetsFile => _sets ??= SetStore.Load();

    /// <summary>The sets, in the order they were made.</summary>
    public IReadOnlyList<AppSetSummary> Sets => [.. SetsFile.Sets.Select(Summarise)];

    /// <summary>The name of the set being opened, or null.</summary>
    public string? Opening { get; private set; }

    /// <summary>"Opening Work: Outlook, 2 of 5", while it is.</summary>
    internal string OpeningText { get; private set; } = "";

    /// <summary>What the last set opened had to say, for whoever comes to the page to find out.</summary>
    internal string LastOpened { get; private set; } = "";

    /// <summary>Raised on the UI thread each time opening a set gets to the next thing.</summary>
    internal event EventHandler? Progressed;

    /// <summary>
    /// Opens what is in the set and not open yet, one thing after another, then restores
    /// its layout if it has one. Returns what happened, with every failure named.
    /// </summary>
    public async Task<string> OpenSetAsync(string id)
    {
        if (SetsFile.Find(id) is not { } set) return "That set is no longer there.";
        if (!SetsFile.HasBeenSeen(set))
            return $"{set.Name} came from a backup or an edited file, so nothing was opened. Look through it on the {Name} page first.";
        if (Opening is { } busy) return $"{busy} is still being opened.";
        if (set.Items.Count == 0) return $"There is nothing in {set.Name} yet.";

        using var stop = new CancellationTokenSource();
        _opening = stop;
        Opening = set.Name;
        Tell($"Opening {set.Name}");

        // Back to this thread for the page. With no page and no such thread, as in the
        // checks, there is nobody to tell.
        var here = SynchronizationContext.Current;

        try
        {
            var opener = new SetOpener(_desktop, _launcher, _pause);
            var count = set.Items.Count;
            var report = await Task.Run(() => opener.OpenAsync(
                set, (name, at) => here?.Post(_ => Tell($"Opening {set.Name}: {name}, {at} of {count}"), null), stop.Token));

            Log.Write($"layouts: opened {report.Opened.Count + report.NoWindowYet.Count} of {count}, " +
                      $"{report.AlreadyOpen.Count} already open, {report.Failed.Count} failed");
            var said = report.Describe();

            if (set.LayoutId.Length > 0 && !stop.IsCancellationRequested)
            {
                Tell($"Opening {set.Name}: putting the windows in place");
                said += Store.Find(set.LayoutId) is null
                    ? " The layout it restores is no longer there."
                    : " " + (await RestoreAsync(set.LayoutId, null, stillComing: true)).Text;
            }

            return LastOpened = said;
        }
        finally
        {
            _opening = null;
            Opening = null;
            Tell("");
        }

        void Tell(string text)
        {
            // One that was posted before the end can arrive after it.
            if (text.Length > 0 && _opening != stop) return;
            OpeningText = text;
            Progressed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Opens no more of the set being opened. What is open stays open.</summary>
    public string StopOpening()
    {
        if (Opening is not { } name) return "Nothing is being opened.";
        _opening?.Cancel();
        return $"Stopping {name}. What is open stays open.";
    }

    // ---- making them ----

    internal string AddSet(string name)
    {
        var clean = LayoutStore.CleanName(name);
        if (clean.Length == 0) return "Give the set a name first.";
        if (SetsFile.FindNamed(clean) is { } other) return $"There is already a set called {other.Name}.";

        return ChangeSets($"Undo making {clean}", $"Made {clean}. Now add what it opens.", $"{clean} was removed again.",
            sets => sets.Add(new AppSet { Id = LayoutStore.NewId(), Name = clean }));
    }

    internal string RenameSet(string id, string name)
    {
        var clean = LayoutStore.CleanName(name);
        if (SetsFile.Find(id) is not { } set) return "That set is no longer there.";
        if (clean.Length == 0) return "A set needs a name.";
        if (clean == set.Name) return $"{set.Name} kept its name.";
        if (SetsFile.FindNamed(clean) is { } other && other.Id != id) return $"There is already a set called {other.Name}.";

        return Replace(set, set with { Name = clean }, $"Undo renaming the set {clean}",
            $"{set.Name} is now called {clean}.", $"{clean} is called {set.Name} again.");
    }

    internal string DeleteSet(string id)
    {
        if (SetsFile.Find(id) is not { } set) return "That set is no longer there.";
        return ChangeSets($"Undo deleting the set {set.Name}", $"Deleted {set.Name}.", $"{set.Name} is back.",
            sets => sets.Remove(set));
    }

    internal string AddItem(string id, SetItem item)
    {
        if (SetsFile.Find(id) is not { } set) return "That set is no longer there.";

        var name = SetItems.NameOf(item);
        if (SetItems.Problem(item) is { } problem) return $"{name} was not added, because {problem}.";
        if (set.Items.Count >= SetStore.MostItems) return $"A set holds {SetStore.MostItems} items at most.";
        if (set.Items.Any(i => i.Kind == item.Kind && i.Target.Equals(item.Target, StringComparison.OrdinalIgnoreCase)))
            return $"{name} is already in {set.Name}.";

        return Replace(set, set with { Items = [.. set.Items, item] },
            $"Undo adding {name}", $"Added {name} to {set.Name}.", $"{name} was taken out again.");
    }

    internal string RemoveItem(string id, int at)
    {
        if (SetsFile.Find(id) is not { } set || at < 0 || at >= set.Items.Count) return "That is no longer there.";

        var name = SetItems.NameOf(set.Items[at]);
        return Replace(set, set with { Items = [.. set.Items.Where((_, i) => i != at)] },
            $"Undo removing {name}", $"Removed {name} from {set.Name}.", $"{name} is back in {set.Name}.");
    }

    /// <param name="by">-1 for one place earlier, 1 for one later.</param>
    internal string MoveItem(string id, int at, int by)
    {
        if (SetsFile.Find(id) is not { } set || at < 0 || at >= set.Items.Count) return "That is no longer there.";

        var to = at + by;
        var name = SetItems.NameOf(set.Items[at]);
        if (to < 0 || to >= set.Items.Count) return $"{name} is already {(by < 0 ? "first" : "last")}.";

        var items = set.Items.ToList();
        (items[at], items[to]) = (items[to], items[at]);
        return Replace(set, set with { Items = items },
            $"Undo moving {name}", $"{name} is now {to + 1} of {items.Count}.", $"{name} is back where it was.");
    }

    internal string SetLayoutOf(string id, string layoutId)
    {
        if (SetsFile.Find(id) is not { } set) return "That set is no longer there.";

        var layout = Store.Find(layoutId);
        return Replace(set, set with { LayoutId = layout?.Id ?? "" }, $"Undo changing {set.Name}",
            layout is null ? $"{set.Name} leaves windows where they open." : $"{set.Name} then restores {layout.Name}.",
            $"{set.Name} is as it was before.");
    }

    /// <summary>
    /// The user has the whole list in front of them and says it may be opened. Not
    /// something to undo: it changes nothing but what a press may do from now on.
    /// </summary>
    internal string AllowSet(string id)
    {
        if (SetsFile.Find(id) is not { } set) return "That set is no longer there.";

        SetsFile.MarkSeen(set);
        var written = SetsFile.Save();
        Changed?.Invoke(this, EventArgs.Empty);
        return $"{set.Name} can be opened now." + (written ? "" : NotWritten);
    }

    /// <summary>For the picker. Takes a third of a second, off this thread.</summary>
    internal Task<IReadOnlyList<InstalledApp>> InstalledAppsAsync() => Task.Run(_launcher.Apps);

    // ------------------------------------------------------------------

    /// <summary>
    /// Whoever changes a set on the page is looking at it, so it counts as seen, unless it
    /// had not been to begin with: adding one thing to a list says nothing about the rest.
    /// </summary>
    private string Replace(AppSet before, AppSet after, string undoText, string said, string saidOnUndo)
    {
        var seen = SetsFile.HasBeenSeen(before);

        return ChangeSets(undoText, said, saidOnUndo, sets =>
        {
            sets[sets.IndexOf(before)] = after;
            if (seen) SetsFile.MarkSeen(after);
        });
    }

    private string ChangeSets(string undoText, string said, string saidOnUndo, Action<List<AppSet>> change)
    {
        List<AppSet> before = [.. SetsFile.Sets];
        List<string> seenBefore = [.. SetsFile.Seen];

        change(SetsFile.Sets);
        var written = Commit(SetsFile.Save);

        SetUndo(undoText, () =>
        {
            SetsFile.Sets.Clear();
            SetsFile.Sets.AddRange(before);
            SetsFile.Seen.Clear();
            SetsFile.Seen.AddRange(seenBefore);
            return Task.FromResult(Commit(SetsFile.Save) ? saidOnUndo : saidOnUndo + NotWritten);
        }, ofSets: true);

        return written ? said : said + NotWritten;
    }

    private AppSetSummary Summarise(AppSet set)
    {
        var layout = set.LayoutId.Length > 0 ? Store.Find(set.LayoutId) : null;
        return new AppSetSummary(set.Id, set.Name,
            Count(set.Items.Count, "item") + (layout is null ? "" : $", then restores {layout.Name}"),
            !SetsFile.HasBeenSeen(set));
    }

    /// <summary>
    /// As much as a notification shows, which Windows cuts at 255 letters without a word.
    /// </summary>
    internal static string ForNotification(string said)
    {
        const string Rest = "… The rest is on the Window layouts page.";
        const int Most = 250;
        return said.Length <= Most
            ? said
            : string.Concat(said.AsSpan(0, Most - Rest.Length).TrimEnd(), Rest);
    }

    private void OpenFromShortcut(string id) =>
        FromShortcut(async () => ForNotification(await OpenSetAsync(id)), alwaysSay: true);
}
