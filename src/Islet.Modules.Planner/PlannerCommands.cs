// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using Islet.Core;

namespace Islet.Modules.Planner;

/// <summary>
/// What the command palette and the shortcuts can ask for. What a to-do or a note says is never
/// in the title of a command: other people may be looking at the screen.
/// </summary>
public sealed partial class PlannerModule : IOffersCommands, IAnswersTyping
{
    private const string Paper = "\uE70B";
    private const string Month = "\uE787";
    private const string Back = "\uE7A7";

    private static string Words => TrKeywords("todo to-do task list planner");

    public IEnumerable<ModuleCommand> Commands()
    {
        if (!_running) yield break;

        if (Todos is { Due.Count: > 0 } due)
        {
            yield return Command("planner.done-due", Plural(due.Due.Count, "Tick off what is due", $"Tick off the {due.Due.Count} things that are due"),
                Name, Glyph, Words + " " + TrKeywords("done dismiss finish"), TickDue);
            yield return Command("planner.snooze-due", Tr("Say it again in ten minutes"), Name, Glyph, Words + " " + TrKeywords("later snooze postpone"), SnoozeDue);
        }

        yield return Opens("planner.show", Tr("To-do list"), Tr("What there is to do today, and later"), Glyph, Words + " " + TrKeywords("today later done open"), PlannerTab.Todo);
        yield return Opens("planner.add", Tr("Add a to-do"), Tr("Or type todo and what there is to do, such as todo call the bank tomorrow 4pm"), Glyph,
            Words + " " + TrKeywords("new add remember"), PlannerTab.Todo, "");
        yield return Opens("planner.calendar", Tr("Calendar"), Tr("A month with your to-dos and calendar files"), Month, TrKeywords("month date day events ics planner"), PlannerTab.Calendar);

        if (Todos?.CanUndo is { } undo) yield return Command("planner.undo", undo, Tr("On the to-do list"), Back, Words, () => Todos?.Undo());

        if (Notes is not { } notes) yield break;

        var words = TrKeywords("sticky note notes desktop paper post-it");
        if (!notes.IsFull) yield return Command("planner.note", Tr("New sticky note"), Tr("On the desktop, where you put it"), Paper, words + " " + TrKeywords("new add"), () => Notes?.New());
        if (notes.Book.Notes.Exists(n => !n.Away))
        {
            yield return Command("planner.notes", notes.Shown ? Tr("Hide the sticky notes") : Tr("Show the sticky notes"),
                notes.Shown ? Tr("All of them, until you ask for them again") : Tr("Where they were"), Paper, words, ToggleNotes);
        }

        yield return Opens("planner.notes-page", Tr("All sticky notes"), Tr("The ones you put away as well"), Paper, words + " " + TrKeywords("list find open"), PlannerTab.Notes);
        if (notes.CanUndo) yield return Command("planner.undo-note", Tr("Bring back the deleted note"), "", Back, words + " " + TrKeywords("undo delete"), () => Notes?.Undo());
    }

    /// <summary>
    /// "todo buy milk". Says what it understood before Enter. When that is not certain Enter
    /// opens the page with the sentence in it, where there is a button for each thing it could be.
    /// </summary>
    public ModuleCommand? Answer(string typed)
    {
        if (Todos is not { } todos || AskedFor(typed) is not { } sentence) return null;
        if (Sentences.Read(sentence, todos.Clock.UtcNow, todos.Clock.Zone, CultureInfo.CurrentCulture) is not { } reading) return null;

        if (!reading.IsCertain)
            return Opens("planner.add-typed", Tr($"Add to-do: {reading.Text}"), Tr($"{reading.Doubt} Press Enter to choose."), Glyph, typed, PlannerTab.Todo, sentence);

        return Command("planner.add-typed", Tr($"Add to-do: {reading.Text}"), Wording.Understood(reading, todos.Today), Glyph, typed, () => Todos?.Add(reading));
    }

    /// <summary>What comes after "todo", "to-do", "to do:" or "add todo". Null for anything else.</summary>
    internal static string? AskedFor(string typed)
    {
        typed = typed.Trim();

        // Not translated: this is typed, and the sentence after it is read in English as well.
        foreach (var start in (ReadOnlySpan<string>)["add to-do", "add todo", "add to do", "new todo", "new to-do", "to-do", "todo", "to do"])
        {
            if (!typed.StartsWith(start, StringComparison.OrdinalIgnoreCase)) continue;
            var rest = typed[start.Length..];
            if (rest.Length == 0 || rest[0] is not (' ' or ':')) continue;
            rest = rest.TrimStart(' ', ':');
            return rest.Length == 0 ? null : rest;
        }

        return null;
    }

    private void TickDue()
    {
        foreach (var due in Todos?.Due ?? []) Todos!.Tick(due.Id);
    }

    private void SnoozeDue() => Todos?.Snooze(Snooze, [.. Todos.Due.Select(d => d.Id)]);

    private void ToggleNotes() => Notes?.Show(!Notes.Shown);

    private static ModuleCommand Command(string id, string title, string subtitle, string glyph, string words, Action run) => new()
    {
        Id = id,
        Title = title,
        Subtitle = subtitle,
        Glyph = glyph,
        Keywords = words,
        Run = _ =>
        {
            run();
            return null;
        },
    };

    private ModuleCommand Opens(string id, string title, string subtitle, string glyph, string words, PlannerTab tab, string? sentence = null) => new()
    {
        Id = id,
        Title = title,
        Subtitle = subtitle,
        Glyph = glyph,
        Keywords = words,
        OpensWindow = true,
        Run = context =>
        {
            OpenPage(context, tab, sentence);
            return null;
        },
    };

    // ---- shortcuts ----

    /// <summary>None has a key to begin with. The ids go in the saved shortcuts, so they never change.</summary>
    private (string Id, string Name, Action Run)[] Shortcuts =>
    [
        ("planner.note", Tr("New sticky note"), () => Notes?.New()),
        ("planner.notes", Tr("Show or hide the sticky notes"), ToggleNotes),
        ("planner.done-due", Tr("Tick off the to-do that is due"), TickDue),
        ("planner.snooze-due", Tr("Say the to-do that is due again in ten minutes"), SnoozeDue),
    ];

    private void AddShortcuts()
    {
        foreach (var (id, name, run) in Shortcuts)
        {
            // It arrives on the shortcut service's own thread. "Tools" is the group's id. Not translated here.
            ShortcutRegistry.Shared.Add(new ShortcutAction(id, "Tools", name, default), () => _dispatcher.BeginInvoke(run));
        }
    }

    private void RemoveShortcuts()
    {
        foreach (var (id, _, _) in Shortcuts) ShortcutRegistry.Shared.Remove(id);
    }
}
