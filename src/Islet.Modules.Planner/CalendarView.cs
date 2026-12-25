// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Islet.Core;
using Islet.Shared;
using Microsoft.Win32;

namespace Islet.Modules.Planner;

/// <summary>
/// A month: the to-dos of each day, and what the calendar files say. Only to be looked at.
///
/// The files are read when a month is looked at, on a thread of its own, and what was read is
/// let go of when the page is.
/// </summary>
internal sealed class CalendarView : UserControl
{
    /// <summary>Six weeks, which is as many as a month can touch.</summary>
    private const int Days = 42;

    private const int LinesInADay = 3;

    private readonly PlannerModule _module;
    private readonly Action<DateOnly> _add;
    private readonly TextBlock _trouble = Look.Text("", "Warn");
    private readonly Button _retry;
    private readonly StackPanel _page = new();
    private readonly TextBlock _title = Look.Text("", size: TypeScale.Subtitle);
    private readonly Grid _names = new();
    private readonly Grid _grid = new() { Focusable = false };
    private readonly Button[] _cells = new Button[Days];
    private readonly TextBlock _dayTitle = Look.Text("", size: TypeScale.Subtitle);
    private readonly StackPanel _day = new();
    private readonly StackPanel _files = new();
    private readonly TextBlock _reading = Look.Hint("");

    private DateOnly _month;
    private DateOnly _chosen;
    private CalendarDays _events = CalendarDays.None;
    private int _asked;
    private bool _following;

    internal CalendarView(PlannerModule module, Action<DateOnly> add)
    {
        (_module, _add) = (module, add);
        _retry = PlannerView.Retry(module);
        _chosen = Today;
        _month = First(_chosen);

        var root = new StackPanel { Margin = new Thickness(0, 0, 12, Space.Xl) };
        root.Children.Add(_trouble);
        root.Children.Add(_retry);
        root.Children.Add(_page);

        var month = Look.Card(_page, Tr("MONTH"));
        var top = new DockPanel { Margin = new Thickness(0, Space.Xs, 0, Space.Sm) };
        var turn = new StackPanel { Orientation = Orientation.Horizontal };
        turn.Children.Add(Arrow("\uE76B", Tr("The month before"), -1));
        turn.Children.Add(Look.Button(Tr("Today"), Tr("Go to today"), () => Go(Today)));
        turn.Children.Add(Arrow("\uE76C", Tr("The month after"), 1));
        DockPanel.SetDock(turn, Dock.Right);
        top.Children.Add(turn);
        _title.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(_title);
        month.Children.Add(top);

        for (var n = 0; n < 7; n++)
        {
            _names.ColumnDefinitions.Add(new ColumnDefinition());
            _grid.ColumnDefinitions.Add(new ColumnDefinition());
        }

        for (var n = 0; n < Days / 7; n++) _grid.RowDefinitions.Add(new RowDefinition { MinHeight = 74 });
        foreach (var (weekday, at) in Wording.Week().Select((d, i) => (d, i)))
        {
            var name = Look.Text(LanguageChoice.Culture.DateTimeFormat.GetAbbreviatedDayName(weekday), "Muted", TypeScale.Caption);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(name, at);
            _names.Children.Add(name);
        }

        for (var n = 0; n < Days; n++)
        {
            var at = n;
            var cell = new Button
            {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Top,
                Template = Cell(),
                FocusVisualStyle = Look.Find("FocusRing"),
            };
            cell.Click += (_, _) => Go(_month.AddDays(at - Offset));
            cell.PreviewKeyDown += OnKey;
            Grid.SetColumn(cell, n % 7);
            Grid.SetRow(cell, n / 7);
            _cells[n] = cell;
            _grid.Children.Add(cell);
        }

        month.Children.Add(_names);
        month.Children.Add(_grid);
        month.Children.Add(_reading);

        var day = Look.Card(_page, Tr("DAY"));
        var dayTop = new DockPanel { Margin = new Thickness(0, Space.Xs, 0, 0) };
        var addHere = Look.Button(Tr("Add a to-do on this day"), null, () => _add(_chosen));
        addHere.Margin = default;
        DockPanel.SetDock(addHere, Dock.Right);
        dayTop.Children.Add(addHere);
        _dayTitle.VerticalAlignment = VerticalAlignment.Center;
        dayTop.Children.Add(_dayTitle);
        day.Children.Add(dayTop);
        day.Children.Add(_day);

        var files = Look.Card(_page, Tr("CALENDAR FILES"));
        files.Children.Add(Look.Hint(Tr(
            "Outlook, Thunderbird, Google and Apple calendars can all save an .ics file. Islet only reads it, never changes it, and never goes online, so it shows what the file said when it was saved.")));
        files.Children.Add(Look.Hint(Tr("Events that last all day are not shown yet.")));
        files.Children.Add(_files);

        Content = root;
        IsVisibleChanged += (_, _) => Follow(IsVisible);
        Unloaded += (_, _) => Follow(false);
        Show();
    }

    private DateOnly Today => _module.Todos?.Today ?? DateOnly.FromDateTime(DateTime.Now);

    /// <summary>How many days of the month before are in the first row.</summary>
    private int Offset => ((int)_month.DayOfWeek - (int)Wording.Week().First() + 7) % 7;

    private static DateOnly First(DateOnly day) => new(day.Year, day.Month, 1);

    private void Follow(bool on)
    {
        if (on == _following) return;
        _following = on;
        if (on)
        {
            _module.Changed += Show;
            Show();
            _ = ReadFiles();
        }
        else
        {
            _module.Changed -= Show;

            // Whatever is being read is no longer wanted, and neither is what was.
            _asked++;
            _events = CalendarDays.None;
        }
    }

    // ---- turning the page ----

    internal void Go(DateOnly day)
    {
        // As far as a calendar goes in either direction before the arithmetic does not.
        if (day.Year is < 1900 or > 2199) return;
        _chosen = day;
        var turned = First(day) != _month;
        _month = First(day);
        Show();
        if (_grid.IsKeyboardFocusWithin) _cells[day.DayNumber - _month.DayNumber + Offset].Focus();
        if (!turned) return;

        _events = CalendarDays.None;
        Show();
        _ = ReadFiles();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        DateOnly? to = e.Key switch
        {
            Key.Left => _chosen.AddDays(-1),
            Key.Right => _chosen.AddDays(1),
            Key.Up => _chosen.AddDays(-7),
            Key.Down => _chosen.AddDays(7),
            Key.PageUp => _chosen.AddMonths(-1),
            Key.PageDown => _chosen.AddMonths(1),
            Key.Home => Today,
            _ => null,
        };
        if (to is not { } day) return;
        e.Handled = true;
        Go(day);
    }

    private Button Arrow(string glyph, string spoken, int by)
    {
        var button = Look.Button("", spoken, () => Go(_month.AddMonths(by)));
        button.Content = PlannerView.Icon(glyph);
        button.Padding = new Thickness(12, 11, 12, 11);
        button.ToolTip = spoken;
        return button;
    }

    // ---- the files ----

    internal async Task ReadFiles()
    {
        var asked = ++_asked;
        var paths = _module.Options.Calendars.ToArray();
        if (paths.Length == 0 || _module.Todos is not { } todos)
        {
            _events = CalendarDays.None;
            Show();
            return;
        }

        var (first, zone) = (_month.AddDays(-Offset), todos.Clock.Zone);
        Look.Say(_reading, Tr("Reading the calendar files…"));
        var events = await Task.Run(() => CalendarReader.Read(paths, first, first.AddDays(Days - 1), zone));

        // Somebody has turned the page since.
        if (asked != _asked) return;
        _events = events;
        Look.Say(_reading, null);
        Show();
    }

    private void Choose()
    {
        var dialog = new OpenFileDialog
        {
            Title = Tr("Choose calendar files"),
            // Not translated: what the file chooser goes by.
            Filter = Tr("Calendar files") + " (*.ics)|*.ics",
            Multiselect = true,
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) Take(dialog.FileNames);
    }

    internal void Take(IEnumerable<string> paths)
    {
        _module.Change(options =>
        {
            foreach (var path in paths)
            {
                if (options.CanAddCalendar && !options.Calendars.Contains(path, StringComparer.OrdinalIgnoreCase)) options.Calendars.Add(path);
            }
        });
        Show();
        _ = ReadFiles();
    }

    // ---- drawing ----

    private void Show()
    {
        PlannerView.SayTrouble(_module, _trouble, _retry, _page, _module.TodoTrouble);
        _title.Text = _month.ToString("Y", LanguageChoice.Culture);

        var focused = Keyboard.FocusedElement as FrameworkElement;
        var events = _events.Events.ToLookup(e => e.Day);
        for (var n = 0; n < Days; n++) Draw(_cells[n], _month.AddDays(n - Offset), events);
        DrawDay(events);
        DrawFiles();
        if (focused is Button { Tag: string tag } && !focused.IsVisible)
            (_files.Children.OfType<DockPanel>().SelectMany(p => p.Children.OfType<Button>()).FirstOrDefault(b => Equals(b.Tag, tag)) ?? _files.Children.OfType<Button>().FirstOrDefault())?.Focus();
    }

    private void Draw(Button cell, DateOnly day, ILookup<DateOnly, DayEvent> events)
    {
        var todos = _module.Todos?.On(day) ?? [];
        var there = events[day].ToList();
        var (isToday, isChosen, inMonth) = (day == Today, day == _chosen, day.Month == _month.Month);

        // Not translated: names of brushes.
        var number = Look.Text(day.Day.ToString(CultureInfo.CurrentCulture), isToday ? "OnAccent" : inMonth ? "Ink" : "Faint", TypeScale.Caption);
        number.HorizontalAlignment = HorizontalAlignment.Center;
        number.VerticalAlignment = VerticalAlignment.Center;
        var round = new Border { Child = number, MinWidth = 22, Height = 22, CornerRadius = new CornerRadius(11), HorizontalAlignment = HorizontalAlignment.Left };
        if (isToday) round.SetResourceReference(Border.BackgroundProperty, "Accent");

        var lines = there.Select(e => (Text: $"{Wording.Time(e.Time)} {e.Title}", IsEvent: true, e.Time))
            .Concat(todos.Select(t => (Text: t.Time is { } time ? $"{Wording.Time(time)} {t.Text}" : t.Text, IsEvent: false, Time: t.Time ?? TimeOnly.MinValue)))
            .OrderBy(l => l.Time).ToList();
        var inside = new StackPanel { Children = { round } };
        foreach (var (text, isEvent, _) in lines.Take(lines.Count > LinesInADay ? LinesInADay - 1 : LinesInADay))
        {
            // A bar for a calendar's, a ring for a to-do: never the colour alone.
            var mark = isEvent ? new Border { Width = 3, CornerRadius = new CornerRadius(1), Margin = new Thickness(2, 1, 4, 1) }
                : new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1.2), Margin = new Thickness(0, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center };
            mark.SetResourceReference(isEvent ? Border.BackgroundProperty : Border.BorderBrushProperty, isEvent ? "AccentAlt" : "Accent");
            DockPanel.SetDock(mark, Dock.Left);
            // Not translated: names of brushes.
            var words = Look.Text(text, inMonth ? "InkSoft" : "Faint", 11);
            words.TextWrapping = TextWrapping.NoWrap;
            words.TextTrimming = TextTrimming.CharacterEllipsis;
            inside.Children.Add(new DockPanel { Children = { mark, words } });
        }

        if (lines.Count > LinesInADay)
            inside.Children.Add(Look.Text(Tr($"{lines.Count - LinesInADay + 1} more"), "Muted", 11));

        cell.Content = inside;
        cell.IsTabStop = isChosen;
        cell.SetResourceReference(BackgroundProperty, isChosen ? "Chosen" : "Surface");
        cell.SetResourceReference(BorderBrushProperty, isChosen ? "Accent" : "Line");

        var spoken = $"{Wording.DayName(day.DayOfWeek)} {Wording.Date(day, Today)}";
        if (isToday) spoken = Tr($"{spoken}, today");
        if (todos.Count > 0) spoken += ", " + Plural(todos.Count, $"{todos.Count} to-do", $"{todos.Count} to-dos");
        if (there.Count > 0) spoken += ", " + Plural(there.Count, $"{there.Count} event", $"{there.Count} events");
        AutomationProperties.SetName(cell, spoken);
        AutomationProperties.SetItemStatus(cell, isChosen ? Tr("Chosen") : "");
    }

    private void DrawDay(ILookup<DateOnly, DayEvent> events)
    {
        var today = Today;
        _dayTitle.Text = Wording.Day(_chosen, today);
        _day.Children.Clear();

        var lines = events[_chosen].Select(e => (Time: (TimeOnly?)e.Time, Text: e.Title, Under: e.Place.Length > 0 ? Tr($"From a calendar file. {e.Place}") : Tr("From a calendar file")))
            .Concat((_module.Todos?.On(_chosen) ?? []).Select(t => (t.Time, t.Text, Under: t.Repeat is { } repeat ? Tr($"To-do, {Wording.Repeats(repeat, today)}") : Tr("To-do"))));

        // What has no time is for the whole day, and comes first.
        foreach (var (time, text, under) in lines.OrderBy(l => l.Time ?? TimeOnly.MinValue)) Line(time is { } at ? $"{Wording.Time(at)}  {text}" : text, under);

        if (_day.Children.Count == 0) _day.Children.Add(Look.Hint(Tr("Nothing on this day.")));

        void Line(string text, string under)
        {
            var line = new StackPanel { Margin = new Thickness(0, Space.Md, 0, 0) };
            line.Children.Add(Look.Text(text));
            line.Children.Add(Look.Text(under, "Muted", TypeScale.Caption));
            _day.Children.Add(line);
        }
    }

    private void DrawFiles()
    {
        _files.Children.Clear();
        foreach (var path in _module.Options.Calendars)
        {
            var name = Path.GetFileName(path);
            var remove = Look.Button(Tr("Remove"), Tr($"Remove {name} from the calendar. The file stays where it is"), () =>
            {
                _module.Change(options => options.Calendars.Remove(path));
                Show();
                _ = ReadFiles();
            });
            remove.Tag = path;
            remove.Margin = default;

            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var title = Look.Text(name);
            title.ToolTip = path;
            words.Children.Add(title);
            foreach (var (_, problem) in _events.Problems.Where(p => p.Path == path)) words.Children.Add(Look.Text(problem, "Warn", TypeScale.Caption));

            var row = new DockPanel { Margin = new Thickness(0, Space.Md, 0, 0) };
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            row.Children.Add(words);
            _files.Children.Add(row);
        }

        var add = Look.Button(Tr("Add calendar files"), null, Choose);
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.Margin = new Thickness(0, Space.Md, 0, 0);
        add.IsEnabled = _module.Options.CanAddCalendar;
        _files.Children.Add(add);
    }

    private static ControlTemplate Cell()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        border.SetValue(Border.PaddingProperty, new Thickness(4));
        border.SetValue(MarginProperty, new Thickness(1.5));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Top);
        border.AppendChild(content);
        return new ControlTemplate(typeof(Button)) { VisualTree = border };
    }
}
