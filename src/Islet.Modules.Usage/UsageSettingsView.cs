// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Islet.Core;
using Islet.Modules.Timers;

namespace Islet.Modules.Usage;

/// <summary>What is recorded, for how long, and how to be rid of it. Saved the moment anything changes.</summary>
internal sealed class UsageSettingsView : UserControl
{
    private readonly UsageModule _module;
    private readonly CheckBox _paused;
    private readonly TextBlock _kept = Look.Hint("");
    private readonly StackPanel _leftOut = new();
    private readonly StackPanel _limits = new();
    private readonly TextBox _name = Look.Field("App to leave out, by its name or its file name, such as notepad.exe", 260, 260);
    private readonly TextBlock _nameSays = Look.Hint("");
    private readonly TextBlock _deleted = Look.Text("");
    private bool _following;

    internal UsageSettingsView(UsageModule module)
    {
        _module = module;
        var options = module.Options;
        var page = new StackPanel();
        Content = page;

        var what = Look.Card(page, "WHAT IS RECORDED");
        what.Children.Add(Look.Hint(
            "Which app is in front, and for how long on each day. Never the title of a window, a web address " +
            "or a document, and not at what time. A website counts as time in the browser."));
        what.Children.Add(Look.Hint(
            "It stays on this computer, encrypted so that only your Windows account can read it. It is never " +
            "in the log, a backup or a problem report."));
        _paused = Look.Tick("Pause counting, until this is unticked", options.Paused, module.Pause);
        what.Children.Add(_paused);

        var away = Look.Card(page, "WHEN YOU ARE NOT THERE");
        away.Children.Add(Look.Hint(
            "Nothing is counted while the screen is locked or the laptop is asleep. Without a key, the mouse or a " +
            "touch for this long, you count as away, from the last time you touched anything."));
        away.Children.Add(Look.Labelled("Away after", Look.Choice("How long without a touch counts as away",
            UsageOptions.AwayChoices.Append(options.AwayMinutes).Distinct().Order(), options.AwayMinutes, static m => m == 1 ? "1 minute" : $"{m} minutes",
            minutes => module.Apply(o => o.AwayMinutes = minutes))));
        away.Children.Add(Look.Tick("Keep counting while a film or a call keeps the screen on", options.CountWhileScreenHeldOn,
            on => module.Apply(o => o.CountWhileScreenHeldOn = on)));
        away.Children.Add(Look.Hint(
            "With this on, a film also counts if you walk away from it, and so does anything else while an app, " +
            "Islet's own keep-awake included, holds the screen on."));

        var keep = Look.Card(page, "HOW LONG IT IS KEPT");
        keep.Children.Add(Look.Labelled("Keep", Look.Choice("How long to keep the record",
            UsageOptions.KeepChoices.Append(options.KeepDays).Distinct().Order(), options.KeepDays, Wording.Days,
            days =>
            {
                module.Apply(o => o.KeepDays = days);
                ShowKept();
            })));
        keep.Children.Add(_kept);

        var leave = Look.Card(page, "LEFT OUT");
        leave.Children.Add(Look.Hint("Never counted. Adding an app here also deletes what is recorded for it already."));
        leave.Children.Add(_leftOut);
        var add = Look.Button("Leave out", "Leave out the app that was typed, and delete its record", Add);
        var form = new WrapPanel();
        form.Children.Add(Look.Labelled("App", _name));
        add.VerticalAlignment = VerticalAlignment.Bottom;
        form.Children.Add(add);
        leave.Children.Add(form);
        leave.Children.Add(_nameSays);
        _name.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Add();
        };

        var limits = Look.Card(page, "DAILY LIMITS");
        limits.Children.Add(Look.Hint(
            "Set one with the Options button beside an app on the page. When it is reached a notice says so once, without " +
            "a sound, and goes away by itself. Nothing is blocked. During Do Not Disturb it waits."));
        limits.Children.Add(_limits);

        var delete = Look.Card(page, "DELETE EVERYTHING");
        delete.Children.Add(Look.Hint(
            "Every day is deleted from this computer, today included. The apps left out and the limits stay, so that " +
            "nothing you left out begins to be recorded. Remove those above. Counting carries on from now unless you pause it."));
        delete.Children.Add(new Confirm("Delete everything…", "Delete everything that is recorded",
            "Every day that is recorded is deleted. This cannot be undone.", "Delete everything", () =>
            {
                var all = _module.DeleteEverything();
                _deleted.SetResourceReference(TextBlock.ForegroundProperty, all ? "Good" : "Bad");
                Look.Say(_deleted, all ? "Deleted." : "Some of it could not be deleted, because another program has hold of it. Try again in a moment.",
                    AutomationLiveSetting.Assertive);
            }));
        _deleted.Margin = new Thickness(0, Space.Sm, 0, 0);
        _deleted.Visibility = Visibility.Collapsed;
        delete.Children.Add(_deleted);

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
            _module.Changed += Show;
            Show();
        }
        else
        {
            _module.Changed -= Show;
        }
    }

    internal void Show()
    {
        _paused.IsChecked = _module.Options.Paused;
        ShowKept();

        List(_leftOut, _module.Choices?.LeftOut.Select(p => (p.Key, $"{p.Value} ({p.Key})", $"Count {p.Value} again")) ?? [],
            "No app is left out.", "Count again", _module.CountAgain);
        List(_limits, _module.Choices?.Limits.Select(p => (p.Key, Name(p.Key), p.Value))
                .Select(p => (p.Key, $"{p.Item2}: {Wording.Length(TimeSpan.FromMinutes(p.Value))} a day", $"Remove the limit for {p.Item2}")) ?? [],
            "No limit is set.", "Remove", key => _module.Limit(key, null));

        string Name(string key) => _module.NameOf(key);
    }

    private void ShowKept()
    {
        var days = UsageStore.Days();
        var oldest = _module.Today.AddDays(1 - _module.Options.KeepDays);
        var older = days.Count(d => d < oldest);
        Look.Say(_kept, days.Count == 0 ? "Nothing is recorded."
            : $"{Wording.Days(days.Count)} recorded, from {Wording.Date(days[0], _module.Today, "d MMMM")}. " +
              (older == 0 ? "Older days are deleted as each new day begins, while this is switched on."
                  : $"{Wording.Days(older)} of that will be deleted when the next day begins, or when Islet next starts with this switched on."));
    }

    private void List(StackPanel into, IEnumerable<(string Key, string Text, string Spoken)> items, string none, string label, Action<string> act)
    {
        var had = into.IsKeyboardFocusWithin;
        into.Children.Clear();
        foreach (var (key, text, spoken) in items)
        {
            var button = Look.Button(label, spoken, () => act(key));
            button.Margin = new Thickness(Space.Md, 0, 0, 0);
            DockPanel.SetDock(button, Dock.Right);
            var row = new DockPanel { Margin = new Thickness(0, Space.Sm, 0, 0) };
            var name = Look.Text(text);
            name.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(button);
            row.Children.Add(name);
            into.Children.Add(row);
        }

        if (into.Children.Count == 0) into.Children.Add(Look.Hint(none));
        if (had && !into.IsKeyboardFocusWithin) _name.Focus();
    }

    private void Add()
    {
        if (_name.Text.Trim().Length == 0 || _module.Find(_name.Text) is not { } program)
        {
            Look.Say(_nameSays, "Type the app's name as the page shows it, or its file name, such as notepad.exe.");
            _name.Focus();
            return;
        }

        var all = _module.LeaveOut(program);
        _name.Clear();
        Look.Say(_nameSays, all ? $"{program.Name} ({program.Key}) is left out."
            : $"{program.Name} ({program.Key}) is left out, but not everything could be saved or deleted. Try again in a moment.");
    }
}
