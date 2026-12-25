// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Planner;

/// <summary>
/// The list. What is typed is read at every key, and what it was taken to mean is under the
/// field before anything is added.
/// </summary>
internal sealed class TodoView : UserControl
{
    private const int MostDoneShown = 100;

    private enum Shown
    {
        Today = 0,
        Later,
        Done,
    }

    private readonly PlannerModule _module;
    private readonly TextBlock _trouble = Look.Text("", "Warn");
    private readonly Button _retry;
    private readonly StackPanel _page = new();

    private readonly TextBox _field = Look.Field(Tr("What there is to do, and when, such as call the bank tomorrow 4pm"), double.NaN, 2 * Todo.Longest);
    private readonly TextBlock _says = Look.Hint("");
    private readonly WrapPanel _choices = new();
    private readonly Button _add;
    private readonly Button _cancel;

    private readonly Dictionary<Shown, RadioButton> _tabs = [];
    private readonly Button _undo;
    private readonly Button _clear;
    private readonly TextBlock _moved = Look.Hint("");
    private readonly StackPanel _list = new();

    private Shown _shown;
    private Reading? _reading;

    /// <summary>The to-do in the field, when it is one that exists already.</summary>
    private Guid? _editing;

    private DispatcherTimer? _minute;
    private DateOnly _drawn;
    private bool _following;

    internal TodoView(PlannerModule module)
    {
        _module = module;
        _retry = PlannerView.Retry(module);

        var root = new StackPanel { Margin = new Thickness(0, 0, 12, Space.Xl) };
        root.Children.Add(_trouble);
        root.Children.Add(_retry);
        root.Children.Add(_page);

        // ---- the field ----

        var add = Look.Card(_page, Tr("ADD"));
        _add = Look.Button(Tr("Add"), Tr("Add this to-do"), Add, primary: true);
        _add.Margin = new Thickness(Space.Sm, 0, 0, 0);
        _cancel = Look.Button(Tr("Cancel"), Tr("Cancel the change"), Clear);
        _cancel.Margin = new Thickness(Space.Sm, 0, 0, 0);
        _field.HorizontalAlignment = HorizontalAlignment.Stretch;
        _field.TextChanged += (_, _) => Read();
        _field.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _editing is not null)
            {
                e.Handled = true;
                Clear();
            }

            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Add();
        };

        var line = new DockPanel { Margin = new Thickness(0, Space.Sm, 0, 0) };
        DockPanel.SetDock(_cancel, Dock.Right);
        DockPanel.SetDock(_add, Dock.Right);
        line.Children.Add(_cancel);
        line.Children.Add(_add);
        line.Children.Add(_field);
        add.Children.Add(line);
        add.Children.Add(_says);
        add.Children.Add(_choices);

        // ---- the list ----

        var list = Look.Card(_page, Tr("LIST"));
        var group = "todos-" + Guid.NewGuid().ToString("N");
        var tabs = new WrapPanel();
        foreach (var shown in Enum.GetValues<Shown>())
        {
            var tab = new RadioButton { GroupName = group, Style = Look.Find("Segment"), IsChecked = shown == Shown.Today };
            tab.Checked += (_, _) =>
            {
                _shown = shown;
                Look.Say(_moved, null);
                Show();
            };
            _tabs[shown] = tab;
            tabs.Children.Add(tab);
        }

        _undo = Look.Button("", null, () => _module.Todos?.Undo());
        _clear = Look.Button(Tr("Clear what is done"), null, () => _module.Todos?.ClearDone());
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        actions.Children.Add(_undo);
        actions.Children.Add(_clear);
        _clear.Margin = default;

        var top = new DockPanel { Margin = new Thickness(0, Space.Xs, 0, 0) };
        DockPanel.SetDock(actions, Dock.Right);
        top.Children.Add(actions);
        top.Children.Add(tabs);
        list.Children.Add(top);
        list.Children.Add(_moved);
        list.Children.Add(_list);
        _moved.Visibility = Visibility.Collapsed;

        Content = root;

        // Only while somebody can see it. Pages are kept, and a hidden one must cost nothing.
        IsVisibleChanged += (_, _) => Follow(IsVisible);
        Unloaded += (_, _) => Follow(false);
        Clear();
        Show();
    }

    internal bool IsHoldingWork => _editing is not null || _field.Text.Trim().Length > 0;

    private TodoEngine? Engine => _module.Todos;

    private void Follow(bool on)
    {
        if (on == _following) return;
        _following = on;
        _minute?.Stop();
        _minute = null;

        if (on)
        {
            _module.Changed += Show;
            if (Engine is { } engine) engine.Look();
            else Show();
            KeepUp();
        }
        else
        {
            _module.Changed -= Show;
        }
    }

    /// <summary>
    /// A page left open over night turns to the next day. Once a minute while it is looked at,
    /// and not a timer until midnight, because that one would stand still while the computer sleeps.
    /// </summary>
    private void KeepUp() => _minute = new DispatcherTimer(TimeSpan.FromMinutes(1), DispatcherPriority.Background, (_, _) =>
    {
        if (Engine is not { } engine || engine.Today == _drawn) return;
        Read();
        engine.Look();
    }, Dispatcher);

    // ---- the field ----

    internal void Type(string sentence)
    {
        Clear();
        _field.Text = sentence;
        _field.CaretIndex = sentence.Length;
        FocusField();
    }

    /// <summary>For a day chosen on the calendar: the day is there, and what to do goes before it.</summary>
    internal void TypeFor(DateOnly day)
    {
        Clear();
        var english = CultureInfo.InvariantCulture;

        // Not translated: typing is read in English whatever the region is.
        _field.Text = " " + day.ToString("d MMMM yyyy", english);
        _field.CaretIndex = 0;
        FocusField();
    }

    /// <summary>Once it is on the screen: somebody may have come here with one press.</summary>
    private void FocusField() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _field.Focus());

    private void Read()
    {
        _reading = Engine is { } engine
            ? Sentences.Read(_field.Text, engine.Clock.UtcNow, engine.Clock.Zone, CultureInfo.CurrentCulture)
            : null;
        _choices.Children.Clear();
        _says.SetResourceReference(TextBlock.ForegroundProperty, _reading is { IsCertain: false } ? "Warn" : "Muted");

        if (_reading is not { } reading)
        {
            Look.Say(_says, Tr("Such as buy milk, call the bank tomorrow 4pm, or bins every Monday."));
            return;
        }

        if (reading.IsCertain)
        {
            var when = Wording.Understood(reading, Engine!.Today);
            Look.Say(_says, _editing is null ? Tr($"Adds “{reading.Text}”. {when}.") : Tr($"Changes it to “{reading.Text}”. {when}."));
            return;
        }

        Look.Say(_says, reading.Doubt);
        foreach (var choice in reading.Choices)
        {
            var asWritten = ReferenceEquals(choice, reading.Choices[^1]);
            var label = asWritten ? Tr("As written, with no day") : Wording.Understood(choice, Engine!.Today);
            var button = Look.Button(label, Tr($"{label}: {choice.Text}"), () => Put(choice));
            button.Margin = new Thickness(0, Space.Sm, Space.Sm, 0);

            // What is left to do is not always what would be expected of it.
            button.ToolTip = choice.Text;
            _choices.Children.Add(button);
        }
    }

    private void Add()
    {
        // Again, now: a time that was still to come when it was typed may have gone by.
        Read();
        if (_reading is not { } reading)
        {
            _field.Focus();
            return;
        }

        if (reading.IsCertain) Put(reading);
        else (_choices.Children[0] as Button)?.Focus();
    }

    private void Put(Reading reading)
    {
        if (Engine is not { } engine) return;
        var editing = _editing;
        Clear();
        if (editing is { } id && engine.Book.Find(id) is not null)
        {
            engine.Change(id, reading);
        }
        else
        {
            engine.Add(reading);

            // To where it went, so that it is seen to be there.
            _tabs[reading.Day > engine.Today ? Shown.Later : Shown.Today].IsChecked = true;
        }

        _field.Focus();
    }

    private void Edit(Todo todo)
    {
        _field.Text = Sentences.Write(todo.Text, todo.Day, todo.Time, todo.Repeat);
        _editing = todo.Id;
        _add.Content = Tr("Save");
        AutomationProperties.SetName(_add, Tr("Save the change to this to-do"));
        _cancel.Visibility = Visibility.Visible;
        Read();
        _field.Focus();
        _field.CaretIndex = _field.Text.Length;
    }

    private void Clear()
    {
        _editing = null;
        _field.Clear();
        _add.Content = Tr("Add");
        AutomationProperties.SetName(_add, Tr("Add this to-do"));
        _cancel.Visibility = Visibility.Collapsed;
        Read();
    }

    // ---- the list ----

    private void Show()
    {
        PlannerView.SayTrouble(_module, _trouble, _retry, _page, _module.TodoTrouble);
        if (Engine is not { } engine)
        {
            _list.Children.Clear();
            return;
        }

        _drawn = engine.Today;
        var focused = Keyboard.FocusedElement as FrameworkElement;
        var row = focused is null ? -1 : _list.Children.Cast<UIElement>().ToList().FindIndex(r => r.IsKeyboardFocusWithin);

        var (today, later, done) = (engine.ForToday(), engine.ForLater(), engine.Done());
        Label(Shown.Today, Tr("Today"), today.Count);
        Label(Shown.Later, Tr("Later"), later.Count);
        Label(Shown.Done, Tr("Done"), done.Count);

        _undo.Visibility = engine.CanUndo is null ? Visibility.Collapsed : Visibility.Visible;
        _undo.Content = engine.CanUndo ?? "";
        AutomationProperties.SetName(_undo, engine.CanUndo ?? Tr("Undo"));
        _clear.Visibility = _shown == Shown.Done && done.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        _list.Children.Clear();
        var shown = _shown switch { Shown.Later => later, Shown.Done => done, _ => today };
        foreach (var todo in shown.Take(_shown == Shown.Done ? MostDoneShown : int.MaxValue)) _list.Children.Add(Row(engine, todo, shown));

        if (shown.Count == 0)
        {
            _list.Children.Add(Look.Hint(_shown switch
            {
                Shown.Later => Tr("Nothing with a day after today."),
                Shown.Done => Tr("Nothing has been ticked off."),
                _ => Tr("Nothing for today."),
            }));
        }
        else if (_shown == Shown.Done && done.Count > MostDoneShown)
        {
            _list.Children.Add(Look.Hint(Tr($"The newest {MostDoneShown} of {done.Count}.")));
        }

        // Every row has just been built again. Whoever is on one with the keyboard stays on it,
        // on the one that took its place, or goes back to the field.
        if (row < 0) return;
        var buttons = _list.Children.OfType<Border>().ToList();
        var kind = (focused!.Tag as string)?.Split(' ')[^1];
        var same = buttons.SelectMany(Controls).FirstOrDefault(c => Equals(c.Tag, focused.Tag));
        var instead = buttons.Count == 0 ? null : Controls(buttons[Math.Min(row, buttons.Count - 1)]).FirstOrDefault(c => (c.Tag as string)?.EndsWith(kind ?? "", StringComparison.Ordinal) == true);
        ((UIElement?)(same ?? instead) ?? _field).Focus();

        void Label(Shown tab, string name, int count)
        {
            var label = count == 0 ? name : string.Create(CultureInfo.CurrentCulture, $"{name}  {count}");
            _tabs[tab].Content = label;
            AutomationProperties.SetName(_tabs[tab], label);
        }
    }

    private static IEnumerable<Control> Controls(DependencyObject from)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>())
        {
            if (child is Button or CheckBox) yield return (Control)child;
            else foreach (var deeper in Controls(child)) yield return deeper;
        }
    }

    private Border Row(TodoEngine engine, Todo todo, List<Todo> all)
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        // Not translated: names of brushes.
        var text = Look.Text(todo.Text, todo.IsDone ? "Muted" : "Ink");
        if (todo.IsDone) text.TextDecorations = TextDecorations.Strikethrough;
        words.Children.Add(text);

        var late = !todo.IsDone && todo.Day < engine.Today;
        var under = todo.DoneUtc is { } utc ? Wording.When(Moments.Today(utc, engine.Clock.Zone), TimeOnly.FromDateTime(Moments.Local(utc, engine.Clock.Zone)), engine.Today)
            : Wording.Under(todo.Day, todo.Time, todo.Repeat, engine.Today);
        if (late) under = Tr($"Late: {under}");
        // Not translated: names of brushes.
        if (under is not null) words.Children.Add(Look.Text(under, late ? "Warn" : "Muted", TypeScale.Caption));

        var tick = new CheckBox { IsChecked = todo.IsDone, Content = words, VerticalContentAlignment = VerticalAlignment.Center, Tag = $"{todo.Id} tick" };
        AutomationProperties.SetName(tick, under is null ? todo.Text : $"{todo.Text}. {under}");
        tick.Checked += (_, _) => Dispatcher.BeginInvoke(() => engine.Tick(todo.Id));
        tick.Unchecked += (_, _) => Dispatcher.BeginInvoke(() => engine.Untick(todo.Id));

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Space.Md, 0, 0, 0) };
        if (!todo.IsDone) actions.Children.Add(Tagged("change", Look.Button(Tr("Change"), Tr($"Change: {todo.Text}"), () => Edit(todo))));
        var delete = Tagged("delete", Look.Button(Tr("Delete"), Tr($"Delete: {todo.Text}"), () => engine.Delete(todo.Id)));
        delete.Margin = default;
        actions.Children.Add(delete);

        var inside = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(actions, Dock.Right);
        inside.Children.Add(actions);

        var row = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, Space.Sm, 0, 0), Margin = new Thickness(0, Space.Sm, 0, 0), Tag = todo.Id, Background = Brushes.Transparent };
        row.SetResourceReference(Border.BorderBrushProperty, "Line");
        if (_shown == Shown.Today && all.Count > 1)
        {
            var handle = Tagged("move", Handle(todo, row));
            DockPanel.SetDock(handle, Dock.Left);
            inside.Children.Add(handle);
            row.PreviewKeyDown += (_, e) =>
            {
                // Alt and an arrow anywhere in the row; an arrow alone on the handle.
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (key is not (Key.Up or Key.Down) || (e.Key != Key.System && !handle.IsKeyboardFocused)) return;
                e.Handled = true;
                MoveBy(todo.Id, key == Key.Up ? -1 : 1);
            };
        }

        inside.Children.Add(tick);
        row.Child = inside;
        return row;

        Button Tagged(string kind, Button button)
        {
            button.Tag = $"{todo.Id} {kind}";
            return button;
        }
    }

    // ---- moving one ----

    private void MoveBy(Guid id, int by)
    {
        if (Engine is not { } engine) return;
        var list = engine.ForToday();
        var at = list.FindIndex(t => t.Id == id);
        var to = at + by;
        if (at < 0 || to < 0 || to >= list.Count) return;

        engine.Move(id, list[to].Id);
        SayMoved(to + 1, list.Count);
    }

    private void SayMoved(int to, int of) => Look.Say(_moved, Tr($"Moved to {to} of {of}."));

    /// <summary>The dots at the beginning of a row, to drag it by.</summary>
    private Button Handle(Todo todo, Border row)
    {
        var handle = Look.Button("", Tr($"Move {todo.Text}: drag it, or press the up and down arrows"), () => { });
        handle.Content = PlannerView.Icon("\uE784");
        handle.Padding = new Thickness(5, 7, 5, 7);
        handle.Cursor = Cursors.SizeNS;
        handle.ToolTip = Tr("Drag, or press the up and down arrows");
        handle.SetResourceReference(ForegroundProperty, "Muted");

        Border? over = null;
        handle.PreviewMouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            handle.Focus();
            handle.CaptureMouse();
        };
        handle.PreviewMouseMove += (_, e) =>
        {
            if (!handle.IsMouseCaptured) return;
            var y = e.GetPosition(_list).Y;
            var rows = _list.Children.OfType<Border>().ToList();
            Mark(rows.FindLast(r => r.TranslatePoint(default, _list).Y <= y) ?? rows[0]);
        };
        handle.PreviewMouseLeftButtonUp += (_, _) =>
        {
            var target = over;
            handle.ReleaseMouseCapture();
            if (target?.Tag is not Guid to || Engine is not { } engine || !engine.Move(todo.Id, to)) return;
            var list = engine.ForToday();
            SayMoved(list.FindIndex(t => t.Id == todo.Id) + 1, list.Count);
        };
        handle.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || !handle.IsMouseCaptured) return;
            e.Handled = true;
            Mark(null);
            handle.ReleaseMouseCapture();
        };
        handle.LostMouseCapture += (_, _) => Mark(null);
        return handle;

        // The line it would go to is in the accent colour while it is held.
        void Mark(Border? target)
        {
            if (target == row) target = null;
            if (target == over) return;
            over?.SetResourceReference(Border.BorderBrushProperty, "Line");
            over?.SetResourceReference(Border.BackgroundProperty, "Surface");
            over = target;
            over?.SetResourceReference(Border.BorderBrushProperty, "Accent");
            over?.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
        }
    }
}
