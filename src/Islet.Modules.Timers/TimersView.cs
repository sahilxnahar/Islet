// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Timers;

/// <summary>
/// The page: what is due, the timers, the stopwatch and the reminders.
///
/// The figures move by a timer that exists only while the page is on screen and something is
/// counting. The countdown itself does not depend on it.
/// </summary>
internal sealed class TimersView : UserControl, IRetainsWork
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Tenth = TimeSpan.FromMilliseconds(100);

    private const int LapsShown = 50;

    private readonly TimersModule _module;
    private readonly StackPanel _page = new();
    private readonly TextBlock _off = Look.Hint("This is switched off, so nothing here counts or reminds. The switch is under Settings, at the top of this page.");
    private readonly TextBlock _trouble = Look.Text("", "Warn");
    private readonly List<Action> _figures = [];

    private readonly StackPanel _due;
    private readonly StackPanel _timers = new();
    private readonly StackPanel _stopwatch = new();
    private readonly StackPanel _reminders = new();

    private readonly TextBox _length = Look.Field("Length of the timer, such as 1h 20m or 90s", 120, 40);
    private readonly TextBox _name = Look.Field("Name of the timer, optional", 220, 80);
    private readonly TextBlock _lengthSays = Look.Hint("");

    private readonly TextBox _text = Look.Field("What to be reminded of", 360, 200);
    private readonly TextBox _time = Look.Field("Time of the reminder, such as 9:30 or 5pm", 110, 20);
    private readonly TextBox _day = Look.Field("Day of the reminder, such as tomorrow or 31 December. Empty for the next time it is that time", 180, 40);
    private readonly Dictionary<DayOfWeek, CheckBox> _days = [];
    private readonly TextBlock _reminderSays = Look.Hint("");
    private readonly Button _add;
    private readonly Button _cancel;

    /// <summary>The reminder in the form, when it is one that exists already.</summary>
    private Guid? _editing;

    private DispatcherTimer? _tick;
    private bool _following;

    internal TimersView(TimersModule module)
    {
        _module = module;

        var root = new StackPanel { Margin = new Thickness(0, 0, 12, Space.Xl) };
        root.Children.Add(_off);
        root.Children.Add(_trouble);
        root.Children.Add(_page);

        _due = Look.Card(_page, "DUE NOW");

        var timers = Look.Card(_page, "TIMERS");
        timers.Children.Add(QuickButtons());
        timers.Children.Add(TimerForm());
        timers.Children.Add(_lengthSays);
        timers.Children.Add(_timers);

        Look.Card(_page, "STOPWATCH").Children.Add(_stopwatch);

        _add = Look.Button("Add reminder", null, AddReminder, primary: true);
        _cancel = Look.Button("Cancel", "Cancel the change", ClearForm);
        var reminders = Look.Card(_page, "REMINDERS");
        reminders.Children.Add(ReminderForm());
        reminders.Children.Add(_reminders);

        Content = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = root,
        };

        // Only while somebody can see it. Pages are kept, and a hidden one must cost nothing.
        IsVisibleChanged += (_, _) => Follow(IsVisible);
        Unloaded += (_, _) => Follow(false);
        ClearForm();
        Show();
    }

    /// <summary>A reminder half typed.</summary>
    public bool IsHoldingWork => _editing is not null || _text.Text.Length > 0 || _time.Text.Length > 0;

    private TimerEngine? Engine => _module.Engine;

    private void Follow(bool on)
    {
        if (on == _following) return;
        _following = on;

        if (on)
        {
            _module.Changed += Show;
            Show();
        }
        else
        {
            _module.Changed -= Show;
            _tick?.Stop();
            _tick = null;
        }
    }

    // ---- the forms ----

    private StackPanel QuickButtons()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, Space.Sm, 0, 0) };
        foreach (var minutes in TimersOptions.Quick)
        {
            var label = Wording.Minutes(minutes);
            row.Children.Add(Look.Button(label, $"Start a timer for {label}", () => Engine?.StartTimer(TimeSpan.FromMinutes(minutes))));
        }

        return row;
    }

    private WrapPanel TimerForm()
    {
        var start = Look.Button("Start", "Start the timer", StartTyped, primary: true);
        start.VerticalAlignment = VerticalAlignment.Bottom;

        var form = new WrapPanel();
        form.Children.Add(Look.Labelled("How long", _length));
        form.Children.Add(Look.Labelled("Name, if you like", _name));
        form.Children.Add(start);

        _length.TextChanged += (_, _) => SayLength(tried: false);
        OnEnter(StartTyped, _length, _name);
        SayLength(tried: false);
        return form;
    }

    private void SayLength(bool tried)
    {
        var length = Lengths.Parse(_length.Text);
        Look.Say(_lengthSays, length is { } known ? $"{Lengths.Say(known)}."
            : tried || _length.Text.Length > 0 ? "Try 1h 20m, 90s, or a number of minutes."
            : "Such as 1h 20m, 90s, or a number of minutes.");
    }

    private void StartTyped()
    {
        if (Lengths.Parse(_length.Text) is not { } length)
        {
            SayLength(tried: true);
            _length.Focus();
            return;
        }

        Engine?.StartTimer(length, _name.Text);
        _length.Clear();
        _name.Clear();
    }

    private StackPanel ReminderForm()
    {
        var where = new WrapPanel();
        where.Children.Add(Look.Labelled("Time", _time));
        where.Children.Add(Look.Labelled("Day, or empty for the next time", _day));

        var days = new WrapPanel();
        foreach (var day in Wording.Week())
        {
            var names = CultureInfo.CurrentCulture.DateTimeFormat;
            var box = Look.Tick(names.GetAbbreviatedDayName(day), false, _ => SayReminder());
            AutomationProperties.SetName(box, $"Repeat every {names.GetDayName(day)}");
            box.Margin = new Thickness(0, Space.Xs, Space.Lg, 0);
            _days.Add(day, box);
            days.Children.Add(box);
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, Space.Md, 0, 0) };
        buttons.Children.Add(_add);
        buttons.Children.Add(_cancel);

        foreach (var box in (TextBox[])[_time, _day]) box.TextChanged += (_, _) => SayReminder();
        OnEnter(AddReminder, _text, _time, _day);

        var form = new StackPanel();
        form.Children.Add(Look.Labelled("What to be reminded of", _text));
        form.Children.Add(where);
        form.Children.Add(Look.Labelled("Repeat on", days));
        form.Children.Add(_reminderSays);
        form.Children.Add(buttons);
        return form;
    }

    private ReminderDraft Draft() => ReminderDraft.Read(
        _text.Text, _time.Text, _day.Text, [.. _days.Where(d => d.Value.IsChecked == true).Select(d => d.Key)],
        Engine?.Clock ?? new WindowsClock());

    private void SayReminder()
    {
        var draft = Draft();

        // Days of the week and a date are two answers to one question.
        _day.IsEnabled = !_days.Values.Any(d => d.IsChecked == true);
        _reminderSays.SetResourceReference(TextBlock.ForegroundProperty, draft.IsWrong ? "Warn" : "Muted");
        Look.Say(_reminderSays, draft.Says);
    }

    private void AddReminder()
    {
        // Read again now: a time that was still to come when it was typed may have passed.
        SayReminder();
        if (Draft().Reminder is not { } reminder)
        {
            (Typed.Time(_time.Text) is null ? _time : _day).Focus();
            return;
        }

        if (Engine is not { } engine) return;
        if (_editing is { } id) reminder.Id = id;
        ClearForm();
        engine.Put(reminder);
    }

    private void Edit(Reminder reminder)
    {
        _editing = reminder.Id;
        _text.Text = reminder.Text;
        _time.Text = reminder.Time.ToString("HH:mm", CultureInfo.InvariantCulture);
        _day.Text = reminder.Date?.ToString("d", CultureInfo.CurrentCulture) ?? "";
        foreach (var (day, box) in _days) box.IsChecked = reminder.Days.Contains(day);
        _add.Content = "Save change";
        AutomationProperties.SetName(_add, "Save the change to this reminder");
        _cancel.Visibility = Visibility.Visible;
        _text.Focus();
    }

    private void ClearForm()
    {
        _editing = null;
        _text.Clear();
        _time.Clear();
        _day.Clear();
        foreach (var box in _days.Values) box.IsChecked = false;
        _add.Content = "Add reminder";
        AutomationProperties.SetName(_add, "Add reminder");
        _cancel.Visibility = Visibility.Collapsed;
        SayReminder();
    }

    private static void OnEnter(Action action, params TextBox[] boxes)
    {
        foreach (var box in boxes)
        {
            box.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                action();
            };
        }
    }

    // ---- what there is ----

    private void Show()
    {
        var focused = (Keyboard.FocusedElement as FrameworkElement)?.Tag as string;

        _figures.Clear();
        _off.Visibility = Engine is null ? Visibility.Visible : Visibility.Collapsed;
        _page.Visibility = Engine is null ? Visibility.Collapsed : Visibility.Visible;
        Look.Say(_trouble, Engine is null ? null
            : _module.Lost ? "The saved reminders were damaged and could not be read. They are kept beside the new ones as reminders.json.unreadable."
            : Engine.SaveFailed ? "Islet could not save this. What you see works until Islet is closed, and not after."
            : null);

        if (Engine is { } engine)
        {
            ShowDue(engine);
            ShowTimers(engine);
            ShowStopwatch(engine);
            ShowReminders(engine);
        }

        // Every row has just been built again. Whoever pressed a button with the keyboard
        // stays on it, or goes to the first field if it has gone.
        if (focused is not null && Find(focused) is not { } same) _length.Focus();
        else if (focused is not null) Find(focused)!.Focus();

        KeepMoving();

        Button? Find(string tag) => Buttons(_due).Concat(Buttons(_timers)).Concat(Buttons(_stopwatch)).Concat(Buttons(_reminders))
            .FirstOrDefault(b => Equals(b.Tag, tag) && b.IsEnabled);
    }

    private static IEnumerable<Button> Buttons(DependencyObject from)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>())
        {
            if (child is Button button) yield return button;
            foreach (var deeper in Buttons(child)) yield return deeper;
        }
    }

    private void KeepMoving()
    {
        var every = !_following || _figures.Count == 0 ? (TimeSpan?)null
            : Engine?.Book.Stopwatch.IsRunning == true ? Tenth : Second;

        if (every is not { } interval)
        {
            _tick?.Stop();
            _tick = null;
            return;
        }

        if (_tick?.Interval == interval) return;
        _tick?.Stop();
        _tick = new DispatcherTimer(interval, DispatcherPriority.Background, (_, _) =>
        {
            foreach (var figure in _figures) figure();
        }, Dispatcher);
    }

    private void ShowDue(TimerEngine engine)
    {
        while (_due.Children.Count > 1) _due.Children.RemoveAt(1);
        ((Border)_due.Parent).Visibility = engine.Due.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        foreach (var item in engine.Due)
        {
            var title = Look.Text(item.Title.Length > 0 ? item.Title : "Reminder", size: TypeScale.Subtitle);
            title.Margin = new Thickness(0, Space.Sm, 0, 0);
            _due.Children.Add(title);
            _due.Children.Add(Look.Text(_module.DueLine(item), item.Late > TimeSpan.Zero ? "Warn" : "Muted", TypeScale.Caption));
            _due.Children.Add(_module.Answers(item));
        }
    }

    private void ShowTimers(TimerEngine engine)
    {
        _timers.Children.Clear();

        foreach (var timer in engine.Book.Timers)
        {
            if (timer.IsOver(engine.Clock)) continue;

            var figure = Look.Text("", timer.IsHeld ? "Muted" : "Ink", TypeScale.Display);
            var under = timer.IsHeld ? "Paused" : $"Until {Wording.When(timer.Ends!.Utc, engine.Clock.UtcNow, engine.Clock.Zone)}";

            Draw();
            if (!timer.IsHeld) _figures.Add(Draw);

            var hold = timer.IsHeld ? "Carry on" : "Pause";
            _timers.Children.Add(Row(figure, timer.Title, under,
                Tagged($"{timer.Id} hold", Look.Button(hold, $"{hold}: {timer.Title}", () => { if (timer.IsHeld) engine.Resume(timer.Id); else engine.Hold(timer.Id); })),
                Tagged($"{timer.Id} again", Look.Button("Start again", $"Start again: {timer.Title}", () => engine.Restart(timer.Id))),
                Tagged($"{timer.Id} remove", Look.Button("Remove", $"Remove: {timer.Title}", () => engine.Remove(timer.Id)))));

            void Draw()
            {
                var left = timer.Left(engine.Clock);
                figure.Text = Lengths.CountingDown(left);
                AutomationProperties.SetName(figure, $"{Lengths.Say(left)} left");
            }
        }
    }

    private void ShowStopwatch(TimerEngine engine)
    {
        _stopwatch.Children.Clear();
        var watch = engine.Book.Stopwatch;

        var figure = Look.Text("", watch.IsRunning ? "Ink" : "Muted", TypeScale.Display);
        figure.Margin = new Thickness(0, Space.Xs, 0, 0);
        Draw();
        if (watch.IsRunning) _figures.Add(Draw);
        _stopwatch.Children.Add(figure);

        var go = watch.IsRunning ? "Pause" : watch.IsClear ? "Start" : "Carry on";
        var lap = Tagged("lap", Look.Button("Lap", "Mark a lap", engine.Lap));
        lap.IsEnabled = watch.IsRunning && watch.Marks.Count < Laps.Most;
        var clear = Tagged("clear", Look.Button("Clear", "Clear the stopwatch", engine.ClearStopwatch));
        clear.IsEnabled = !watch.IsClear;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, Space.Sm, 0, 0) };
        buttons.Children.Add(Tagged("watch", Look.Button(go, $"{go}: stopwatch", engine.ToggleStopwatch)));
        buttons.Children.Add(lap);
        buttons.Children.Add(clear);
        _stopwatch.Children.Add(buttons);

        // The newest first, each with its own length and what the stopwatch said.
        for (var n = watch.Marks.Count - 1; n >= Math.Max(0, watch.Marks.Count - LapsShown); n--)
        {
            var length = watch.Marks[n] - (n == 0 ? TimeSpan.Zero : watch.Marks[n - 1]);
            var line = Look.Text($"Lap {n + 1}:  {Lengths.CountingUp(length)}  (at {Lengths.CountingUp(watch.Marks[n])})", "InkSoft");
            line.Margin = new Thickness(0, Space.Xs, 0, 0);
            _stopwatch.Children.Add(line);
        }

        if (watch.Marks.Count > LapsShown) _stopwatch.Children.Add(Look.Hint($"The last {LapsShown} of {watch.Marks.Count} laps."));

        void Draw()
        {
            var time = watch.Read(engine.Clock);
            figure.Text = Lengths.CountingUp(time);
            AutomationProperties.SetName(figure, $"Stopwatch, {Lengths.Say(time)}");
        }
    }

    private void ShowReminders(TimerEngine engine)
    {
        _reminders.Children.Clear();
        var now = engine.Clock.UtcNow;
        var zone = engine.Clock.Zone;

        var list = engine.Book.Reminders
            .Select(r => (Reminder: r, Next: r.Snoozed?.Utc ?? ReminderTimes.Next(r, now, zone)))
            .OrderBy(r => r.Next ?? DateTime.MaxValue);

        foreach (var (reminder, next) in list)
        {
            var title = reminder.Text.Length > 0 ? reminder.Text : "Reminder";
            var under = reminder.Snoozed is { } snoozed ? $"Snoozed until {Wording.When(snoozed.Utc, now, zone)}"
                : reminder.IsWaiting && !reminder.Repeats ? "Due now"
                : !reminder.Repeats ? $"Once, {Wording.When(next ?? now, now, zone)}"
                : !reminder.On ? $"{Wording.Days(reminder.Days)} at {reminder.Time.ToString("t", CultureInfo.CurrentCulture)}. Switched off"
                : $"{Wording.Days(reminder.Days)}. Next: {Wording.When(next!.Value, now, zone)}";

            var buttons = new List<Button>();
            if (reminder.Snoozed is not null) buttons.Add(Tagged($"{reminder.Id} done", Look.Button("Done", $"Done: {title}", () => engine.Answer(reminder.Id))));
            if (reminder.Repeats)
            {
                var turn = reminder.On ? "Switch off" : "Switch on";
                buttons.Add(Tagged($"{reminder.Id} turn", Look.Button(turn, $"{turn}: {title}", () => engine.Switch(reminder.Id, !reminder.On))));
            }

            buttons.Add(Tagged($"{reminder.Id} edit", Look.Button("Change", $"Change: {title}", () => Edit(reminder))));
            buttons.Add(Tagged($"{reminder.Id} remove", Look.Button("Remove", $"Remove: {title}", () => engine.Remove(reminder.Id))));
            _reminders.Children.Add(Row(null, title, under, [.. buttons]));
        }

        if (_reminders.Children.Count == 0) _reminders.Children.Add(Look.Hint("No reminders."));
    }

    private static Button Tagged(string tag, Button button)
    {
        button.Tag = tag;
        return button;
    }

    private static Border Row(TextBlock? figure, string title, string under, params Button[] buttons)
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(Look.Text(title));
        words.Children.Add(Look.Text(under, "Muted", TypeScale.Caption));

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Space.Md, 0, 0, 0) };
        foreach (var button in buttons) actions.Children.Add(button);

        var row = new DockPanel();
        DockPanel.SetDock(actions, Dock.Right);
        row.Children.Add(actions);

        if (figure is not null)
        {
            figure.MinWidth = 110;
            figure.TextWrapping = TextWrapping.NoWrap;
            figure.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(figure, Dock.Left);
            row.Children.Add(figure);
        }

        row.Children.Add(words);

        var line = new Border { Child = row, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, Space.Md, 0, 0), Margin = new Thickness(0, Space.Md, 0, 0) };
        line.SetResourceReference(Border.BorderBrushProperty, "Line");
        return line;
    }
}
