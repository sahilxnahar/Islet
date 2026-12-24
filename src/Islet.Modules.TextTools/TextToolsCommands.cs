// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.TextTools;

/// <summary>What the palette, the automations and the shortcuts can do.</summary>
public sealed partial class TextToolsModule
{
    internal const string ShowId = "text-tools.show";
    internal const string ReadId = "text-tools.read";
    internal const string PauseId = "text-tools.pause";
    internal const string StopId = "text-tools.stop";

    /// <summary>
    /// Ctrl+Alt+J, which Windows, PowerToys, ShareX and the rest of Islet leave alone. AltGr is
    /// Ctrl+Alt too, so whoever has a letter there will want another one, and can choose it.
    /// </summary>
    private static readonly HotKey ShowKey = new(HotKeyModifiers.Control | HotKeyModifiers.Alt, 0x4A);

    public IEnumerable<ModuleCommand> Commands()
    {
        if (Bar is not { } bar || Reader is not { } reader) yield break;

        // That something is read, and never what.
        if (reader.State is Reading.Reading or Reading.Paused)
        {
            yield return Command(PauseId, reader.State == Reading.Paused ? Tr("Go on reading aloud") : Tr("Pause the reading"), "\uE769", _ => reader.Toggle());
            yield return Command(StopId, Tr("Stop reading aloud"), "\uE71A", _ => reader.Stop());
        }

        yield return Command(ShowId, Tr("Show the actions for the selected text"), Glyph, context => _ = bar.SummonAsync(context.WindowInFront), opens: true);
        foreach (var action in Options.Chosen)
        {
            yield return Command(IdOf(action), action.Command(), action.IsGlyph ? action.Sign : Glyph, context => _ = bar.RunAsync(action, context.WindowInFront), opens: true);
        }
    }

    internal static string IdOf(TextAction action) => action.Kind == Kind.Read ? ReadId : "text-tools.do." + action.Id;

    private static ModuleCommand Command(string id, string title, string glyph, Action<ModuleCommandContext> run, bool opens = false) => new()
    {
        Id = id,
        Title = title,
        Glyph = glyph,
        Keywords = TrKeywords("selection selected text case capitals words count search quotes brackets speak voice listen"),
        OpensWindow = opens,
        Run = context =>
        {
            run(context);
            return null;
        },
    };

    private void AddShortcuts()
    {
        // They arrive on the shortcut service's own thread.
        Add(ShowId, Tr("Show the actions for the selected text"), ShowKey, () => _ = Bar?.SummonAsync());

        // None until somebody chooses one. Every comfortable one belongs to something already.
        Add(ReadId, Tr("Read the selected text aloud, or stop reading"), default, () =>
        {
            if (Reader is { State: not Reading.Nothing } reader) reader.Stop();
            else _ = Bar?.RunAsync(TextActions.Find("read")!, IntPtr.Zero);
        });
        Add(PauseId, Tr("Pause the reading, or go on"), default, () => Reader?.Toggle());

        // Not translated: the Shortcuts page finds its group by this word.
        void Add(string id, string name, HotKey key, Action run) =>
            ShortcutRegistry.Shared.Add(new ShortcutAction(id, "Tools", name, key), () => _dispatcher.BeginInvoke(run));
    }

    private static void RemoveShortcuts()
    {
        foreach (var id in (string[])[ShowId, ReadId, PauseId]) ShortcutRegistry.Shared.Remove(id);
    }

    /// <summary>What the user chose, or an empty one.</summary>
    internal static HotKey Chosen(string id) => ShortcutRegistry.Shared.Bindings.FirstOrDefault(b => b.Action.Id == id)?.Current ?? default;
}
