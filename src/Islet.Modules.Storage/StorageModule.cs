// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Storage;

/// <summary>
/// "Storage and memory": what is using the disk, and what is using the memory, as a map and a list.
///
/// Switched on it does nothing by itself: no watcher, no timer and no index of anybody's files.
/// A scan starts with a button, and the memory page reads only while it can be seen. There is no
/// data file, because what is on somebody's disk is nobody's business afterwards.
/// </summary>
public sealed class StorageModule : IModule, IWorkspaceModule, IOffersCommands
{
    /// <summary>Weak, so that a page the app window has let go of is really gone. The newest is the last.</summary>
    private readonly List<WeakReference<StorageView>> _views = [];

    private StoragePage _wanted = StoragePage.Disk;

    public string Id => "storage";

    public string Name => Tr("Storage and memory");

    public string Description => Tr("See what is using your disk and your memory, as a map you can click into. Anything you remove goes to the Recycle Bin.");

    /// <summary>Off, because it can move files, and because Upkeep already covers clearing out.</summary>
    public bool EnabledByDefault => false;

    /// <summary>A pie with a slice out of it.</summary>
    public string Glyph => "\uEB05";

    internal bool IsOn { get; private set; }

    // ---- the outside world, replaced by the checks ----

    internal Func<Places> OpenPlaces { get; init; } = Places.OfThisPc;

    internal IRecycler Recycler { get; init; } = new Recycler();

    /// <summary>All processes, and what Windows says about memory. Called away from the UI thread.</summary>
    internal Func<Func<(IReadOnlyList<ProcessRow> Rows, MemoryLists? Lists)>> OpenMemory { get; init; } = static () =>
    {
        var table = new ProcessTable();
        return () => (table.Read(), MemoryNow.Lists());
    };

    public void Start()
    {
        IsOn = true;
        Tell();
    }

    public void Stop()
    {
        IsOn = false;
        Tell();
    }

    private void Tell()
    {
        foreach (var one in _views)
            if (one.TryGetTarget(out var view)) view.Dispatcher.BeginInvoke(view.ModuleChanged);
    }

    public object CreateWorkspaceView()
    {
        var view = new StorageView(this, _wanted);
        _views.RemoveAll(static v => !v.TryGetTarget(out _));
        _views.Add(new WeakReference<StorageView>(view));
        return view;
    }

    /// <summary>What the command palette can ask for. It opens the pages, and changes nothing.</summary>
    public IEnumerable<ModuleCommand> Commands()
    {
        // Upkeep has "See what is using the disk", which is another page.
        yield return Opens(StoragePage.Disk, "storage.disk", Tr("Map a drive or a folder"), Tr("The biggest folders and files, wherever they are"), "\uEB05",
            TrKeywords("storage space full drive folder size big largest treemap treesize windirstat wiztree free"));
        yield return Opens(StoragePage.Memory, "storage.memory", Tr("What is using the memory"), Tr("Each program, with all of its processes together"), "\uE950",
            TrKeywords("ram memory slow task manager programs processes browser tabs usage"));
    }

    private ModuleCommand Opens(StoragePage page, string id, string title, string subtitle, string glyph, string keywords) => new()
    {
        Id = id,
        Title = title,
        Subtitle = subtitle,
        Glyph = glyph,
        Keywords = keywords,
        OpensWindow = true,
        Run = context =>
        {
            _wanted = page;
            context.OpenPage?.Invoke(Id);
            if (_views.Count > 0 && _views[^1].TryGetTarget(out var view)) view.Show(page);
            return null;
        },
    };
}
