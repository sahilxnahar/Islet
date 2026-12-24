// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Files;

/// <summary>
/// "Files" — rename many at once, find the ones you have twice, and see what has one open.
///
/// Start does nothing. Every one of the three works when a button is pressed and is
/// finished when it says so: no watcher, no timer, no index of anybody's files.
/// </summary>
public sealed partial class FilesModule : IModule, IWorkspaceModule
{
    /// <summary>Weak, so that a page the app window has let go of is really gone.</summary>
    private readonly WeakReference<FilesView?> _view = new(null);

    private FileTool _wanted = FileTool.Rename;

    public string Id => "files";

    public string Name => "Files";

    public string Description =>
        "Rename many files at once, find files you have twice, and see which program has a file open.";

    public bool IsAvailable => true;

    public string? UnavailableReason => null;

    /// <summary>On, because it does nothing at all until a button on its page is pressed.</summary>
    public bool EnabledByDefault => true;

    public void Start()
    {
        // Nothing to start: see the remark on the class.
    }

    public void Stop()
    {
        if (_view.TryGetTarget(out var view)) view.Dispatcher.BeginInvoke(view.StopWork);
    }

    /// <summary>A folder.</summary>
    public string Glyph => "\uE8B7";

    public object CreateWorkspaceView()
    {
        var view = new FilesView(_wanted);
        _view.SetTarget(view);
        return view;
    }

    /// <summary>Opens the page at one of the tools, whether or not it has been built yet.</summary>
    private void Open(FileTool tool, ModuleCommandContext context)
    {
        _wanted = tool;
        context.OpenPage?.Invoke(Name);
        if (_view.TryGetTarget(out var view)) view.Show(tool);
    }
}
