// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.Timers;

namespace Islet.Modules.Usage;

/// <summary>The page: a day or a week, and how long each program was in front in it.</summary>
internal sealed class UsageView : UserControl
{
    private const int ShownAtFirst = 12;
    private static readonly TimeSpan Refresh = TimeSpan.FromSeconds(30);

    private readonly UsageModule _module;
    private readonly TextBlock _state = Look.Text("");
    private readonly Button _pause;
    private readonly Button _newLists;
    private readonly RadioButton _byDay;
    private readonly RadioButton _byWeek;
    private readonly Button _earlier;
    private readonly Button _later;
    private readonly Button _latest;
    private readonly TextBlock _title = Look.Text("", size: TypeScale.Subtitle);
    private readonly TextBlock _total = Look.Text("", size: TypeScale.Display);
    private readonly TextBlock _under = Look.Hint("");
    private readonly StackPanel _list = new();
    private readonly Button _all;
    private readonly StackPanel _days = new();
    private readonly Border _daysCard;
    private readonly Dictionary<string, ProgramRow> _rows = [];

    private DateOnly _day;
    private DateOnly _today;
    private bool _everything;
    private DispatcherTimer? _tick;
    private bool _following;

    internal UsageView(UsageModule module)
    {
        _module = module;
        _day = _today = module.Today;

        var root = new StackPanel { Margin = new Thickness(0, 0, 12, Space.Xl) };
        _pause = Look.Button("Pause", null, () => _module.Pause(!_module.Options.Paused));
        _newLists = Look.Button("Start new lists", "Start new lists and count again", _module.StartNewLists);
        var state = Look.Card(root, "COUNTING");
        state.Children.Add(_state);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, Space.Md, 0, 0) };
        buttons.Children.Add(_pause);
        buttons.Children.Add(_newLists);
        state.Children.Add(buttons);

        var main = Look.Card(root, "TIME IN EACH APP");
        _byDay = Segment("Day");
        _byWeek = Segment("Week");
        _byDay.IsChecked = true;
        var scale = new StackPanel { Orientation = Orientation.Horizontal };
        scale.Children.Add(_byDay);
        scale.Children.Add(_byWeek);

        _earlier = Look.Button("‹ Earlier", null, () => Move(-1));
        _later = Look.Button("Later ›", null, () => Move(1));
        _latest = Look.Button("Now", "Go to today", () => Go(_module.Today));
        var when = new WrapPanel { Margin = new Thickness(0, Space.Md, 0, Space.Md) };
        when.Children.Add(scale);
        scale.Margin = new Thickness(0, 0, Space.Lg, 0);
        when.Children.Add(_earlier);
        when.Children.Add(_later);
        when.Children.Add(_latest);
        main.Children.Add(when);
        main.Children.Add(_title);
        main.Children.Add(_total);
        main.Children.Add(_under);
        main.Children.Add(_list);
        _all = Look.Button("", null, () =>
        {
            _everything = !_everything;
            Show();
        });
        _all.HorizontalAlignment = HorizontalAlignment.Left;
        _all.Margin = new Thickness(0, Space.Lg, 0, 0);
        main.Children.Add(_all);

        Look.Card(root, "EACH DAY").Children.Add(_days);
        _daysCard = (Border)root.Children[^1];

        Content = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = root,
        };

        _byDay.Checked += (_, _) => Show();
        _byWeek.Checked += (_, _) => Show();

        // Only while somebody can see it. Pages are kept, and a hidden one must cost nothing.
        IsVisibleChanged += (_, _) => Follow(IsVisible);
        Unloaded += (_, _) => Follow(false);
        Show();
    }

    private bool IsWeek => _byWeek.IsChecked == true;

    private DateOnly First => IsWeek ? Wording.FirstOfWeek(_day) : _day;

    private RadioButton Segment(string text)
    {
        var button = new RadioButton { Content = text, GroupName = "usage-scale-" + GetHashCode(), Style = Look.Find("Segment") };
        AutomationProperties.SetName(button, $"By {text.ToLowerInvariant()}");
        return button;
    }

    private void Follow(bool on)
    {
        if (on == _following) return;
        _following = on;

        if (on)
        {
            _module.Changed += Show;
            _tick = new DispatcherTimer(Refresh, DispatcherPriority.Background, (_, _) =>
            {
                if (Window.GetWindow(this)?.WindowState != WindowState.Minimized) Show();
            }, Dispatcher);
            Show();
        }
        else
        {
            _module.Changed -= Show;
            _tick?.Stop();
            _tick = null;
        }
    }

    private void Move(int by) => Go(First.AddDays(by * (IsWeek ? 7 : 1)));

    private void Go(DateOnly day)
    {
        _day = day;
        _everything = false;
        Show();

        // The button just pressed may have nowhere further to go, and would drop the keyboard.
        if (IsKeyboardFocusWithin && System.Windows.Input.Keyboard.FocusedElement is not Button { IsEnabled: true }) _earlier.Focus();
    }

    // ---- drawing ----

    internal void Show()
    {
        ShowState();

        // Left open overnight, "today" is the new day.
        var today = _module.Today;
        if (_day == _today) _day = today;
        _today = today;

        var days = Enumerable.Range(0, IsWeek ? 7 : 1).Select(n => First.AddDays(n)).Where(d => d <= today)
            .Select(d => (Day: d, Record: _module.Day(d))).ToList();
        var sum = new DayRecord();
        foreach (var (_, record) in days)
        {
            if (record is not null) sum.Add(record);
        }

        var latest = IsWeek ? Wording.FirstOfWeek(today) : today;
        Move(_latest, First != latest);
        _later.IsEnabled = First < latest;
        _earlier.IsEnabled = UsageStore.Days().Exists(d => d < First);
        AutomationProperties.SetName(_earlier, IsWeek ? "The week before" : "The day before");
        AutomationProperties.SetName(_later, IsWeek ? "The week after" : "The day after");

        Look.Say(_title, IsWeek ? Wording.Week(First, today) : Wording.Day(_day, today));
        _total.Text = Wording.Length(sum.Total);
        var used = days.Count(d => d.Record?.Total > TimeSpan.Zero);
        Look.Say(_under,
            days.Exists(d => d.Record is null) ? "Part of this could not be opened just now. It is tried again in a moment."
            : used == 0 ? "Nothing is recorded here."
            : IsWeek && used > 1 ? $"About {Wording.Length(sum.Total / used)} on each of the {used} days with anything recorded."
            : "");

        ShowPrograms(sum, isToday: !IsWeek && _day == today);
        ShowDays(days);
    }

    private static void Move(UIElement what, bool there) => what.Visibility = there ? Visibility.Visible : Visibility.Collapsed;

    private void ShowState()
    {
        var lost = _module.Choices is null;
        var paused = _module.Options.Paused;
        var (text, ink) =
            lost ? ("The lists of programs to leave out could not be read. Nothing is being counted, because one of them might be. " +
                    "New lists are empty: you would have to leave those programs out again.", "Warn")
            : !_module.IsOn ? ("This is switched off, so nothing is being recorded. The switch is under Settings, at the top of this page. " +
                    "Switched on, it notes which app is in front and for how long, on this computer only. Never what is in the window.", "InkSoft")
            : paused ? ("Paused. Nothing is being counted until you carry on, not even after a restart.", "Warn")
            : _module.Engine?.SaveFailed == true ? ("Counting, but it could not be saved. It is tried again every few minutes.", "Warn")
            : ("Counting which app is in front. Not while the screen is locked, the laptop is asleep or nobody is touching anything.", "InkSoft");

        _state.SetResourceReference(TextBlock.ForegroundProperty, ink);
        Look.Say(_state, text);
        Move(_pause, _module.IsOn && !lost);
        Move(_newLists, lost);
        _pause.Content = paused ? "Carry on" : "Pause";
        AutomationProperties.SetName(_pause, paused ? "Carry on counting" : "Pause counting");
    }

    private void ShowPrograms(DayRecord sum, bool isToday)
    {
        var all = sum.Programs.Where(p => p.Value.Seconds >= 1).OrderByDescending(p => p.Value.Seconds).ThenBy(p => p.Key, StringComparer.Ordinal).ToList();
        var shown = _everything ? all : all.Take(ShownAtFirst).ToList();
        var longest = all.Count > 0 ? all[0].Value.Time : TimeSpan.Zero;

        // The same rows are kept and moved, so that the keyboard, and anything unfolded, stay
        // where they were when the figures change.
        foreach (var gone in _rows.Keys.Except(shown.Select(p => p.Key)).ToArray())
        {
            var held = _rows[gone].IsKeyboardFocusWithin;
            _list.Children.Remove(_rows[gone]);
            _rows.Remove(gone);
            if (held) _byDay.Focus();
        }

        for (var i = 0; i < shown.Count; i++)
        {
            var (key, entry) = shown[i];
            if (!_rows.TryGetValue(key, out var row)) _rows[key] = row = new ProgramRow(_module, key);
            row.Show(entry, longest, sum.Total, isToday);
            if (i < _list.Children.Count && ReferenceEquals(_list.Children[i], row)) continue;

            var focus = row.IsKeyboardFocusWithin;
            _list.Children.Remove(row);
            _list.Children.Insert(i, row);
            if (focus) row.Options.Focus();
        }

        Move(_all, all.Count > ShownAtFirst);
        _all.Content = _everything ? "Show fewer" : $"Show all {all.Count}";
        AutomationProperties.SetName(_all, _everything ? "Show fewer apps" : $"Show all {all.Count} apps");
    }

    private void ShowDays(List<(DateOnly Day, DayRecord? Record)> days)
    {
        Move(_daysCard, IsWeek);
        if (!IsWeek) return;

        var longest = days.Max(d => d.Record?.Total ?? TimeSpan.Zero);
        var today = _module.Today;

        while (_days.Children.Count > days.Count) _days.Children.RemoveAt(_days.Children.Count - 1);
        for (var i = 0; i < days.Count; i++)
        {
            if (i == _days.Children.Count) _days.Children.Add(DayRow(i));
            var (day, record) = days[i];
            var time = record?.Total ?? TimeSpan.Zero;
            var name = Wording.Date(day, today, "dddd d MMMM");
            var row = (BarRow)_days.Children[i];
            row.Show(name, time, longest > TimeSpan.Zero ? time / longest : 0, $"{name}: {Wording.Exact(time)}");
            AutomationProperties.SetName((Button)row.Tag, $"Show {name}");
        }
    }

    private BarRow DayRow(int index)
    {
        var show = Look.Button("Show", null, () =>
        {
            _day = First.AddDays(index);
            _everything = false;
            _byDay.IsChecked = true;
            _byDay.Focus();
        });
        show.Margin = new Thickness(Space.Lg, 0, 0, 0);
        return new BarRow(show) { Tag = show };
    }
}
