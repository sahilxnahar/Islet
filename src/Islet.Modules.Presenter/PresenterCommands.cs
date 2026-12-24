// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Presenter;

/// <summary>
/// What the command palette, the automations and the shortcuts can ask for. Each is an
/// instruction that is true at the moment, "Start…" or "Stop…", so that an automation can pick
/// one of the two whatever is on.
/// </summary>
public sealed partial class PresenterModule : IOffersCommands
{
    internal const string ToolbarId = "presenter.toolbar";

    /// <summary>
    /// Three fingers and a P for presenter. Windows, PowerToys, ShareX and the rest of Islet
    /// leave it alone; ShortcutChecks holds the list.
    /// </summary>
    internal static readonly HotKey DefaultShortcut =
        new(HotKeyModifiers.Control | HotKeyModifiers.Alt | HotKeyModifiers.Shift, 'P');

    private const string PenGlyph = "\uE70F";

    public IEnumerable<ModuleCommand> Commands()
    {
        if (!_started) yield break;
        var state = _tools.State;

        yield return Command("presenter.toolbar", state.Toolbar,
            Tr("Show the presenter toolbar"), Tr("Hide the presenter toolbar"),
            Tr("Draw, zoom, dim, and show clicks and keys"), PenGlyph,
            TrKeywords("presenter presentation present lesson teach demo toolbar tools"),
            stage => stage.ShowToolbar(!state.Toolbar));

        yield return Command("presenter.draw", state.Tool != Tool.Mouse,
            Tr("Draw on the screen"), Tr("Stop drawing and keep what is drawn"),
            state.Tool != Tool.Mouse ? Tr("The mouse works what is underneath again") : Tr("Escape ends it"), PenGlyph,
            TrKeywords("presenter pen annotate marker highlighter arrow box write sketch"),
            stage => stage.Use(state.Tool != Tool.Mouse ? Tool.Mouse : stage.LastTool));

        yield return Command("presenter.zoom", state.Zoomed,
            Tr("Zoom in on the screen"), Tr("Zoom back out"),
            state.Zoomed ? Tr("To its real size") : Tr("Round the pointer. Escape ends it"), "\uE8A3",
            TrKeywords("presenter magnify magnifier larger enlarge zoomit"),
            stage => stage.ZoomTo(state.Zoomed ? 1 : stage.Options.ZoomLevel));

        yield return Command("presenter.dim", state.Dimmed,
            Tr("Dim everything but the window in use"), Tr("Stop dimming the other windows"),
            Tr("Follows you from window to window"), "\uE793",
            TrKeywords("presenter focus spotlight darken concentrate"),
            stage => stage.Dim(!state.Dimmed));

        yield return Command("presenter.pointer", state.Rings,
            Tr("Show a ring round the pointer"), Tr("Stop showing a ring round the pointer"),
            Tr("And one on each click"), "\uE7C9",
            TrKeywords("presenter mouse cursor highlight clicks find"),
            stage => stage.ShowRings(!state.Rings));

        yield return Command("presenter.keys", state.Keys,
            Tr("Show the shortcut keys I press"), Tr("Stop showing the shortcut keys"),
            Tr("Only with Ctrl, Alt or Windows. Never what is typed"), "\uE765",
            TrKeywords("presenter keyboard keystrokes hotkeys"),
            stage => stage.ShowKeys(!state.Keys));

        if (state.HasMarks)
        {
            yield return Command("presenter.clear", false,
                Tr("Clear the drawing on the screen"), "", Tr("Undo brings it back"), "\uE74D",
                TrKeywords("presenter erase wipe remove marks"), stage => stage.Clear());
        }

        if (state.IsAnything)
        {
            yield return Command("presenter.end", false,
                Tr("End the presenter tools"), "", Tr("The same as Escape"), "\uE711",
                TrKeywords("presenter stop everything off close"), stage => stage.End());
        }
    }

    private ModuleCommand Command(
        string id, bool isOn, string start, string stop, string subtitle, string glyph, string words, Action<Stage> run) => new()
    {
        Id = id,
        Title = isOn ? stop : start,
        Subtitle = subtitle,
        Glyph = glyph,
        Keywords = words,

        // It is about the screen, so whatever offered it should not be on it any more: a
        // picture for the zoom would have the palette in it.
        OpensWindow = true,
        Run = _ =>
        {
            _tools.Do(run);
            return null;
        },
    };

    // ---- shortcuts ----

    /// <summary>
    /// Only the first has a key to begin with, and the toolbar has the rest. The ids go in the
    /// saved shortcuts, so they never change.
    /// </summary>
    internal (string Id, string Name, HotKey Default, Action Run)[] Shortcuts =>
    [
        (ToolbarId, Tr("Presenter toolbar: show it, then use it with the keyboard"), DefaultShortcut, () => _tools.Do(s => s.Summon())),
        ("presenter.draw", Tr("Draw on the screen, or use the mouse again"), default, () => _tools.Do(s => s.ToggleDrawing())),
        ("presenter.zoom", Tr("Zoom in on the screen, or back out"), default, () => _tools.Do(s => s.ToggleZoom())),
        ("presenter.dim", Tr("Dim everything but the window in use, or stop"), default, () => _tools.Do(s => s.Dim(!s.State.Dimmed))),
        ("presenter.pointer", Tr("Ring round the pointer, on or off"), default, () => _tools.Do(s => s.ShowRings(!s.State.Rings))),
        ("presenter.keys", Tr("Show the shortcut keys I press, on or off"), default, () => _tools.Do(s => s.ShowKeys(!s.State.Keys))),
        ("presenter.undo", Tr("Undo the last thing drawn on the screen"), default, () => _tools.Do(s => s.Undo(), onlyIfRunning: true)),
        ("presenter.clear", Tr("Clear the drawing on the screen"), default, () => _tools.Do(s => s.Clear(), onlyIfRunning: true)),
        ("presenter.end", Tr("End the presenter tools"), default, () => _tools.Do(s => s.End(), onlyIfRunning: true)),
    ];

    private void AddShortcuts()
    {
        // Straight from the shortcut service's thread to that of the tools, so that a busy app
        // does not hold them up. The name of the group is a heading several modules share.
        // Not translated until they all are.
        foreach (var (id, name, key, run) in Shortcuts)
            ShortcutRegistry.Shared.Add(new ShortcutAction(id, "Tools", name, key), run);
    }

    private void RemoveShortcuts()
    {
        foreach (var (id, _, _, _) in Shortcuts) ShortcutRegistry.Shared.Remove(id);
    }
}
