// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.EyeBreaks;

/// <summary>What the command palette, the automations and the shortcuts can ask for.</summary>
public sealed partial class EyeBreaksModule : IOffersCommands
{
    /// <summary>An eye.</summary>
    internal const string EyeGlyph = "\uE7B3";

    public IEnumerable<ModuleCommand> Commands()
    {
        if (Engine is not { } engine) yield break;

        if (engine.Phase is Phase.Break or Phase.Waiting or Phase.Later)
        {
            yield return Command("eye-breaks.skip", Tr("Skip this eye break"), Tr("The next one comes after the usual time"), engine.Skip);
            if (engine.Phase != Phase.Later)
                yield return Command("eye-breaks.later", Tr("Take this eye break in five minutes"), Wording.Now(engine), engine.Later);
        }

        if (engine.Phase != Phase.Break)
            yield return Command("eye-breaks.now", Tr("Take an eye break now"), Wording.Now(engine), engine.Now);

        yield return engine.Phase == Phase.Paused
            ? Command("eye-breaks.pause", Tr("Carry on with eye breaks"), Tr("Counting starts again from now"), engine.Resume)
            : Command("eye-breaks.pause", Tr("Pause eye breaks"), Tr("Until you carry on, or Islet starts again"), engine.Pause);
    }

    private static ModuleCommand Command(string id, string title, string subtitle, Action run) => new()
    {
        Id = id,
        Title = title,
        Subtitle = subtitle,
        Glyph = EyeGlyph,
        Keywords = TrKeywords("eyes eye break rest look away pause reminder 20 minutes"),
        Run = _ =>
        {
            run();
            return null;
        },
    };

    // ---- shortcuts ----

    /// <summary>None has a key to begin with. The ids go in the saved shortcuts, so they never change.</summary>
    internal (string Id, string Name, Action Run)[] Shortcuts =>
    [
        ("eye-breaks.now", Tr("Take an eye break now"), () => Engine?.Now()),
        ("eye-breaks.skip", Tr("Skip the eye break that is on"), () => Engine?.Skip()),
        ("eye-breaks.later", Tr("Take the eye break that is on in five minutes"), () => Engine?.Later()),
    ];

    private void AddShortcuts()
    {
        // The name of the group is a heading several modules share. Not translated until they all are.
        const string group = "Tools";
        var dispatcher = Dispatcher.CurrentDispatcher;
        foreach (var (id, name, run) in Shortcuts)
        {
            // It arrives on the shortcut service's own thread.
            ShortcutRegistry.Shared.Add(new ShortcutAction(id, group, name, default), () => dispatcher.BeginInvoke(run));
        }
    }

    private void RemoveShortcuts()
    {
        foreach (var (id, _, _) in Shortcuts) ShortcutRegistry.Shared.Remove(id);
    }
}
