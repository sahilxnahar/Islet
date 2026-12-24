// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.Generic;
using Islet.Core;

namespace Islet.Modules.Desk;

/// <summary>What the command palette can ask this module to do.</summary>
public sealed partial class DeskModule : IOffersCommands
{
    public IEnumerable<ModuleCommand> Commands()
    {
        yield return Shell("desk.show-desktop", CornerAction.ShowDesktop, "Again brings the windows back", "minimise everything windows");
        yield return Shell("desk.task-view", CornerAction.TaskView, "Every open window at once", "switch overview desktops");
        yield return Shell("desk.notification-centre", CornerAction.NotificationCentre, "What came in while you were busy", "notifications action center calendar");
        yield return Shell("desk.display-off", CornerAction.DisplayOff, "Any key or movement turns it back on", "screen monitor blank sleep dark");

        if (CanKeepOnTop)
        {
            yield return new ModuleCommand
            {
                Id = "desk.keep-on-top",
                Title = "Keep this window on top, or stop",
                Subtitle = "It stays above the others until you choose this again",
                Glyph = "\uE840",
                Keywords = "always pin topmost front float above unpin",
                Run = context => context.WindowInFront == 0 ? "There is no window in front to keep on top." : ToggleOnTop(context.WindowInFront),
            };

            if (WindowsOnTopCount > 0)
            {
                yield return new ModuleCommand
                {
                    Id = "desk.let-windows-go",
                    Title = "Stop keeping windows on top",
                    Subtitle = "Every window Islet is keeping there goes back among the others",
                    Glyph = "\uE77A",
                    Keywords = "always unpin topmost all",
                    Run = _ => LetAllWindowsGo() ? null : "One of them is not responding. Try again when it does.",
                };
            }
        }

        if (!CanHideWindows) yield break;

        yield return new ModuleCommand
        {
            Id = "desk.hide-window",
            Title = "Hide this window in the tray",
            Subtitle = "It keeps running, and its icon brings it back",
            Glyph = "\uED1A",
            Keywords = "minimise minimize tray notification area",
            Run = context => context.WindowInFront == 0 ? "There is no window in front to hide." : HideWindow(context.WindowInFront),
        };

        if (HiddenWindowCount == 0) yield break;

        yield return new ModuleCommand
        {
            Id = "desk.show-hidden-windows",
            Title = HiddenWindowCount == 1 ? "Bring back the hidden window" : $"Bring back all {HiddenWindowCount} hidden windows",
            Glyph = "\uE7B3",
            Keywords = "unhide restore show tray lost window",
            OpensWindow = true,
            Run = _ => ShowAllHiddenWindows() ? null : "One of them is not responding. It will appear when it does.",
        };
    }

    private static ModuleCommand Shell(string id, CornerAction action, string subtitle, string keywords) => new()
    {
        Id = id,
        Title = DeskActions.Describe(action),
        Subtitle = subtitle,
        Keywords = keywords,
        OpensWindow = action != CornerAction.DisplayOff,
        Run = _ =>
        {
            DeskActions.Run(action);
            return null;
        },
    };
}
