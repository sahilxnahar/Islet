// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Planner;

/// <summary>Every note there is, on the desktop or put away.</summary>
internal sealed class NotesView : UserControl
{
    private readonly PlannerModule _module;
    private readonly TextBlock _trouble = Look.Text("", "Warn");
    private readonly Button _retry;
    private readonly StackPanel _page = new();
    private readonly WrapPanel _buttons = new() { Margin = new Thickness(0, Space.Md, 0, 0) };
    private readonly StackPanel _list = new();
    private bool _following;

    internal NotesView(PlannerModule module)
    {
        _module = module;
        _retry = PlannerView.Retry(module);

        var root = new StackPanel { Margin = new Thickness(0, 0, 12, Space.Xl) };
        root.Children.Add(_trouble);
        root.Children.Add(_retry);
        root.Children.Add(_page);

        var notes = Look.Card(_page, Tr("STICKY NOTES"));
        notes.Children.Add(Look.Hint(Tr(
            "A note stays on the desktop, for something to keep in sight. For something to jot down now and use in a minute, the scratchpad in Shelf opens and closes with a shortcut.")));
        notes.Children.Add(_buttons);
        notes.Children.Add(_list);
        notes.Children.Add(Look.More(Tr("sticky notes"),
            Tr("Hold a note by its strip to move it, and by an edge to change its size. With the keyboard, Alt and the arrows move it, and Alt, Shift and the arrows change its size."),
            Tr("If its monitor is unplugged, a note waits on the main one and goes back when the monitor does. What you type is saved a second after you stop.")));

        Content = root;
        IsVisibleChanged += (_, _) => Follow(IsVisible);
        Unloaded += (_, _) => Follow(false);
        Show();
    }

    private void Follow(bool on)
    {
        if (on == _following) return;
        _following = on;
        if (on)
        {
            _module.NotesChanged += Show;
            Show();
        }
        else
        {
            _module.NotesChanged -= Show;
        }
    }

    private void Show()
    {
        PlannerView.SayTrouble(_module, _trouble, _retry, _page, _module.NotesTrouble);
        var focused = (Keyboard.FocusedElement as FrameworkElement)?.Tag as string;
        _buttons.Children.Clear();
        _list.Children.Clear();
        if (_module.Notes is not { } notes) return;

        var add = Look.Button(Tr("New note"), Tr("New sticky note"), () => notes.New(), primary: true);
        add.Tag = "new";
        add.IsEnabled = !notes.IsFull;
        _buttons.Children.Add(add);
        if (notes.Book.Notes.Exists(n => !n.Away))
        {
            var toggle = Look.Button(notes.Shown ? Tr("Hide them all") : Tr("Show them"), notes.Shown ? Tr("Hide all the sticky notes") : Tr("Show the sticky notes"), () => notes.Show(!notes.Shown));
            toggle.Tag = "toggle";
            _buttons.Children.Add(toggle);
        }

        if (notes.CanUndo)
        {
            var undo = Look.Button(Tr("Undo the delete"), Tr("Bring back the deleted note"), notes.Undo);
            undo.Tag = "undo";
            _buttons.Children.Add(undo);
        }

        if (notes.IsFull) _list.Children.Add(Look.Hint(Tr($"{NoteBook.Most} notes are as many as Islet keeps. Delete one to make another.")));
        foreach (var note in notes.Book.Notes) _list.Children.Add(Row(notes, note));
        if (notes.Book.Notes.Count == 0) _list.Children.Add(Look.Hint(Tr("No notes.")));

        // Built again just now: whoever pressed something with the keyboard stays where they were.
        if (focused is null) return;
        var all = _buttons.Children.OfType<Button>().Concat(_list.Children.OfType<Border>().SelectMany(b => ((StackPanel)((DockPanel)b.Child).Children[0]).Children.OfType<Button>())).ToList();
        (all.Find(b => Equals(b.Tag, focused)) ?? add).Focus();
    }

    private static Border Row(NotesKeeper notes, Note note)
    {
        var heading = note.Heading() is { Length: > 0 } text ? text : Tr("Empty note");
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Space.Md, 0, 0, 0) };
        Add(note.Away ? Tr("Put it back") : Tr("Go to it"), note.Away ? Tr($"Put it back on the desktop: {heading}") : Tr($"Go to this note: {heading}"), "go", () => notes.GoTo(note.Id));
        if (!note.Away) Add(Tr("Put away"), Tr($"Put away: {heading}"), "away", () => notes.PutAway(note.Id));
        Add(Tr("Delete"), Tr($"Delete: {heading}"), "delete", () => notes.Delete(note.Id));
        ((Button)actions.Children[^1]).Margin = default;

        var colour = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, Space.Md, 0), VerticalAlignment = VerticalAlignment.Center };
        var paint = NotePaint.For(note.Colour, Application.Current?.TryFindResource("Bg") as System.Windows.Media.Brush);
        (colour.Background, colour.BorderBrush) = (paint.Strip, paint.Edge);
        DockPanel.SetDock(colour, Dock.Left);

        // Not translated: names of brushes.
        var title = Look.Text(heading, note.Text.Trim().Length > 0 ? "Ink" : "Muted");
        title.VerticalAlignment = VerticalAlignment.Center;
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title } };
        var under = note.Away ? Tr("Put away") : note.OnTop ? Tr("On top of other windows") : "";
        if (under.Length > 0) words.Children.Add(Look.Text(under, "Muted", TypeScale.Caption));

        var inside = new DockPanel();
        DockPanel.SetDock(actions, Dock.Right);
        inside.Children.Add(actions);
        inside.Children.Add(colour);
        inside.Children.Add(words);
        var row = new Border { Child = inside, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, Space.Md, 0, 0), Margin = new Thickness(0, Space.Md, 0, 0) };
        row.SetResourceReference(Border.BorderBrushProperty, "Line");
        return row;

        void Add(string label, string spoken, string kind, Action run)
        {
            var button = Look.Button(label, spoken, run);
            button.Tag = $"{note.Id} {kind}";
            actions.Children.Add(button);
        }
    }
}
