// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Dictation;

/// <summary>What the palette and the shortcuts can do.</summary>
public sealed partial class DictationModule
{
    private const string PressId = "dictation.press";
    private const string CopyId = "dictation.copy";

    public IEnumerable<ModuleCommand> Commands()
    {
        if (Dictation is not { } dictation) yield break;

        if (dictation.Stage == Stage.Listening)
        {
            yield return Command(PressId, "Finish dictating and type it", _ => dictation.Finish());
            yield return Command("dictation.cancel", "Cancel dictation", _ => dictation.Cancel());
        }
        else if (dictation.Stage == Stage.Working)
        {
            yield return Command("dictation.cancel", "Cancel dictation", _ => dictation.Cancel());
        }
        else if (Store.WasReady)
        {
            yield return Command(PressId, "Start dictating", context => Press(context.WindowInFront), "Speak, and it is typed in the window you were in", opens: true);
        }
        else
        {
            yield return Command("dictation.set-up", "Set up dictation", context => context.OpenPage?.Invoke(Name), "Download the speech engine first");
        }

        // That there is something, and never what it says.
        if (dictation.Text.Length > 0)
        {
            yield return new ModuleCommand
            {
                Id = CopyId, Title = "Copy the last dictation", Glyph = "\uE8C8", Keywords = "speech voice text",
                Run = _ => dictation.CopyLast() ? "Copied" : "Another program is using the clipboard",
            };
        }
    }

    private static ModuleCommand Command(string id, string title, Action<ModuleCommandContext> run, string subtitle = "", bool opens = false) => new()
    {
        Id = id,
        Title = title,
        Subtitle = subtitle,
        Glyph = Glyph,
        Keywords = "speech voice speak talk microphone transcribe whisper",
        OpensWindow = opens,
        Run = context =>
        {
            run(context);
            return null;
        },
    };

    /// <summary>
    /// Neither has a key until somebody chooses one. Every comfortable one belongs to
    /// something already, and Windows' own dictation has Win+H.
    /// </summary>
    private void AddShortcuts()
    {
        // They arrive on the shortcut service's own thread.
        ShortcutRegistry.Shared.Add(new ShortcutAction(PressId, "Tools", "Dictate: hold it, or press it to start and again to finish", default),
            () => _dispatcher.BeginInvoke(() => Press(key: Key(PressId))));
        ShortcutRegistry.Shared.Add(new ShortcutAction(CopyId, "Tools", "Copy the last dictation", default),
            () => _dispatcher.BeginInvoke(() => Dictation?.CopyLast()));
    }

    private static void RemoveShortcuts()
    {
        ShortcutRegistry.Shared.Remove(PressId);
        ShortcutRegistry.Shared.Remove(CopyId);
    }

    /// <summary>What the user chose, or an empty one.</summary>
    internal static HotKey Chosen(string id = PressId) =>
        ShortcutRegistry.Shared.Bindings.FirstOrDefault(b => b.Action.Id == id)?.Current ?? default;

    private static uint Key(string id) => Chosen(id).VirtualKey;
}
