// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Islet.Core;
using Islet.Shared;
using Microsoft.Win32;

namespace Islet.Modules.Automations;

/// <summary>
/// Writes one rule: when, if, do, with the sentence it makes underneath. Everything but a time,
/// a name and the words of a notice is chosen from a list.
/// </summary>
internal sealed class RuleEditor : UserControl
{
    private static readonly int[] Percents = [5, 10, 15, 20, 25, 30, 40, 50, 60, 70, 80, 90, 95];
    private static readonly int[] Lengths = [1, 2, 3, 5, 10, 15, 20, 30, 45, 60, 90, 120];
    private static readonly int[] Waits = [0, 1, 2, 5, 10, 30, 60, 120, 300, 600, 1800, 3600];

    private readonly AutomationsModule _module;
    private readonly Action<Rule?> _done;
    private readonly Rule _before;
    private readonly bool _isNew;

    private readonly StackPanel _page = new();
    private readonly ContentControl _picking = new() { Focusable = false };
    private readonly StackPanel _details = new();
    private readonly StackPanel _steps = new();
    private readonly TextBox _name = Look.Field("Name of the rule, optional", 360, Rule.LongestName);
    private readonly TextBox _from = Look.Field("From this time, such as 9:00", 90, 12);
    private readonly TextBox _to = Look.Field("Until this time, such as 17:30", 90, 12);
    private readonly TextBlock _hoursSay = Look.Hint("");
    private readonly TextBlock _sentence = Look.Text("");
    private readonly TextBlock _wrong = Look.Text("", "Warn");
    private readonly ComboBox _kind;
    private readonly Button _save;

    /// <summary>The field for the time of day, while it is on the page.</summary>
    private TextBox? _at;

    private Trigger _when;
    private Conditions _if;
    private List<Step> _do;

    /// <summary>What each app that was seen calls itself.</summary>
    private List<(string Key, string Name)>? _apps;

    internal RuleEditor(AutomationsModule module, Rule? rule, Action<Rule?> done)
    {
        _module = module;
        _done = done;
        _isNew = rule is null;
        _before = rule ?? new Rule { On = true, When = new Trigger { On = Happening.Unplugged } };
        (_when, _if, _do) = (_before.When, _before.If, [.. _before.Do]);

        _kind = Look.Choice("When this happens", Enum.GetValues<Happening>(), _when.On, Wording.Kind, ChangeKind);
        _save = Look.Button("Save", "Save this rule", Save, primary: true);

        Content = new StackPanel { Children = { _page, _picking } };
        Build();
        ShowDetails();
        ShowSteps();
        SaySentence();
    }

    internal bool HasChanges => Draft() is not { } draft || !IsTheSame(draft, _before);

    // ---- for the checks, which press what a person would ----

    internal ComboBox Kind => _kind;

    internal TextBox RuleName => _name;

    internal string Sentence => _sentence.Text;

    internal string Wrong => _wrong.Text;

    internal CommandPicker? Picker => _picking.Content as CommandPicker;

    internal void Begin() => Dispatcher.BeginInvoke(() => (_isNew ? (UIElement)_kind : _name).Focus());

    private void Build()
    {
        var name = Look.Card(_page, _isNew ? "NEW RULE" : "CHANGE THIS RULE");
        _name.Text = _before.Name;
        name.Children.Add(Look.Labelled("Name, if you like", _name));

        var when = Look.Card(_page, "WHEN");
        when.Children.Add(Look.Labelled("When this happens", _kind));
        when.Children.Add(_details);

        BuildIf(Look.Card(_page, "IF, ALL OPTIONAL"));

        var what = Look.Card(_page, "DO, IN THIS ORDER");
        what.Children.Add(_steps);
        var add = new WrapPanel { Margin = new Thickness(0, Space.Md, 0, 0) };
        add.Children.Add(Adder("Add something Islet can do", "add command", PickCommand));
        add.Children.Add(Adder("Open an app or a file", "add file", PickFile));
        add.Children.Add(Adder("Open a folder", "add folder", PickFolder));
        add.Children.Add(Adder("Show a notice", "add notice", () => Add(new Step { Do = StepKind.Notice })));
        what.Children.Add(add);

        var end = Look.Card(_page, "THE RULE");
        end.Children.Add(_sentence);
        _wrong.Margin = new Thickness(0, Space.Sm, 0, 0);
        end.Children.Add(_wrong);
        Look.Say(_wrong, null);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, Space.Md, 0, 0) };
        buttons.Children.Add(_save);
        buttons.Children.Add(Look.Button("Cancel", "Cancel, and keep the rule as it was", () => _done(null)));
        end.Children.Add(buttons);

        _name.TextChanged += (_, _) => Look.Say(_wrong, null);
    }

    private static Button Adder(string label, string tag, Action click)
    {
        var button = Look.Button(label, null, click);
        button.Tag = tag;
        button.Margin = new Thickness(0, 0, Space.Sm, Space.Sm);
        return button;
    }

    // ---- when ----

    private void ChangeKind(Happening on)
    {
        _when = new Trigger
        {
            On = on,
            Number = on is Happening.BatteryBelow ? 20 : on is Happening.BatteryAbove ? 80 : on is Happening.Idle or Happening.BackFromIdle ? 10 : 0,
            At = new TimeOnly(9, 0),
        };
        ShowDetails();
        SaySentence();
    }

    private void ShowDetails()
    {
        _details.Children.Clear();
        _at = null;

        if (_when.IsBattery)
        {
            _details.Children.Add(Look.Labelled("Level", Look.Choice("Level of the battery",
                Percents.Append(_when.Number).Distinct().Order(), _when.Number, p => $"{p}%", p => Change(_when with { Number = p }))));
            if (!_module.Pc.Power.HasBattery) _details.Children.Add(Look.Hint("This PC has no battery, so this never happens here."));
        }
        else if (_when.IsIdle)
        {
            _details.Children.Add(Look.Labelled("How long", Look.Choice("How long nobody has touched it",
                Lengths.Append(_when.Number).Distinct().Order(), _when.Number, Wording.Minutes, m => Change(_when with { Number = m }))));
            _details.Children.Add(Look.Hint("A film or a call that keeps the screen on counts as somebody being there."));
        }
        else if (_when.IsApp)
        {
            _details.Children.Add(Look.Labelled("Which app", AppChoice("Which app sets it off", _when.Key, _when.Name, any: null,
                (key, name) => Change(_when with { Key = key, Name = name }))));
            _details.Children.Add(Look.Hint(_when.On switch
            {
                Happening.AppStarts => "It has started when its first window opens. A program without a window is not noticed.",
                Happening.AppCloses => "It has closed when its last window is gone, even if it goes on in the tray.",
                _ => "Coming back to it from another app counts. Coming back from the Start menu does not.",
            }));
        }
        else if (_when.On == Happening.TimeOfDay)
        {
            _at = Look.Field("Time of day, such as 9:30 or 5pm", 90, 12);
            _at.Text = Wording.Time(_when.At);
            var says = Look.Hint("");
            Look.Say(says, null);
            _at.TextChanged += (_, _) =>
            {
                var time = ParseTime(_at.Text);
                Look.Say(says, time is null ? "Try 9:30, 17:00 or 5pm." : null);
                if (time is { } at) Change(_when with { At = at });
            };
            _details.Children.Add(Look.Labelled("Time", _at));
            _details.Children.Add(says);
            _details.Children.Add(Look.Labelled("Only on these days, or none for every day",
                Days("Set it off on", _when.Days, days => Change(_when with { Days = days }))));
            _details.Children.Add(Look.Hint("If the PC is asleep or Islet is closed at that time, it is not made up for later."));
        }
        else if (_when.IsMonitor)
        {
            _details.Children.Add(Look.Labelled("Which monitor", ThingChoice("Which monitor", _module.Pc.Monitors, "Any monitor")));
            _details.Children.Add(Look.Hint("Some monitors count as disconnected while they are switched off or asleep."));
        }
        else if (_when.IsSound)
        {
            _details.Children.Add(Look.Labelled("Which device", ThingChoice("Which sound device", _module.Pc.SoundDevices, "Any sound device")));
            _details.Children.Add(Look.Hint("Only what is plugged in now is listed. Headphones on a jack may be part of a device that is always there."));
        }
        else if (_when.IsWifi)
        {
            var now = _module.Pc.Wifi;
            var choices = new[] { "", now, _when.Key }.Distinct(StringComparer.OrdinalIgnoreCase);
            _details.Children.Add(Look.Labelled("Which network", Look.Choice("Which Wi-Fi network", choices, _when.Key,
                n => n.Length == 0 ? "Any network" : n == now ? $"{n} (this one)" : n, n => Change(_when with { Key = n, Name = n }))));
            _details.Children.Add(Look.Hint("To choose a network, be on it. Its name comes from Windows’ list of networks, and Islet never asks where you are."));
        }
        else if (_when.On == Happening.IsletStarts)
        {
            _details.Children.Add(Look.Hint("Once each time Islet itself starts, which is when you sign in if you have set it to."));
        }
    }

    private void Change(Trigger when)
    {
        _when = when;
        SaySentence();
    }

    private ComboBox ThingChoice(string spoken, IReadOnlyList<Thing> things, string any)
    {
        var choices = things.Prepend(new Thing("", any)).ToList();
        var chosen = choices.Find(t => string.Equals(t.Id, _when.Key, StringComparison.OrdinalIgnoreCase));
        if (chosen.Id is null) choices.Add(chosen = new Thing(_when.Key, _when.Name));
        return Look.Choice(spoken, choices, chosen,
            t => t == chosen && t.Id.Length > 0 && !things.Contains(t) ? $"{t.Name} (not here now)" : t.Name,
            t => Change(_when with { Key = t.Id, Name = t.Id.Length == 0 ? "" : t.Name }));
    }

    // ---- if ----

    private void BuildIf(StackPanel card)
    {
        card.Children.Add(Look.Labelled("Power", Look.Choice("Only on battery or plugged in", Enum.GetValues<PowerIs>(), _if.Power, p => p switch
        {
            PowerIs.OnBattery => "Only on battery",
            PowerIs.PluggedIn => "Only when plugged in",
            _ => "Either way",
        }, p => Change(_if with { Power = p }))));

        var hours = new WrapPanel();
        hours.Children.Add(Look.Labelled("Between", _from));
        hours.Children.Add(Look.Labelled("and", _to));
        _from.Text = _if.From is { } from ? Wording.Time(from) : "";
        _to.Text = _if.To is { } to ? Wording.Time(to) : "";
        card.Children.Add(hours);
        card.Children.Add(_hoursSay);
        _from.TextChanged += (_, _) => ReadHours();
        _to.TextChanged += (_, _) => ReadHours();
        SayHours();

        card.Children.Add(Look.Labelled("Only on these days, or none for every day", Days("Only on", _if.Days, days => Change(_if with { Days = days }))));
        card.Children.Add(Look.Labelled("Only while this is running", AppChoice("Only while this app is running", _if.App, _if.AppName, any: "It does not matter",
            (key, name) => Change(_if with { App = key, AppName = name }))));
    }

    private void Change(Conditions also)
    {
        _if = also;
        SaySentence();
    }

    private void ReadHours()
    {
        var (from, to) = (ParseTime(_from.Text), ParseTime(_to.Text));
        Change(_if with { From = to is null ? null : from, To = from is null ? null : to });
        SayHours();
    }

    private bool HoursAreWrong => (_from.Text.Trim().Length > 0 || _to.Text.Trim().Length > 0) && !_if.HasHours;

    private void SayHours() => Look.Say(_hoursSay,
        HoursAreWrong ? "Fill in both, such as 9:00 and 17:30, or neither."
        : _if is { From: { } from, To: { } to } && to < from ? "Over midnight, into the next day."
        : "Leave both empty for any time of day.");

    // ---- the pieces both of them use ----

    private static WrapPanel Days(string spoken, IReadOnlyList<DayOfWeek> chosen, Action<IReadOnlyList<DayOfWeek>> apply)
    {
        var names = CultureInfo.CurrentCulture.DateTimeFormat;
        var boxes = new Dictionary<DayOfWeek, CheckBox>();
        var row = new WrapPanel();
        foreach (var day in Wording.Week())
        {
            var box = Look.Tick(names.GetAbbreviatedDayName(day), chosen.Contains(day), _ =>
                apply([.. boxes.Where(b => b.Value.IsChecked == true).Select(b => b.Key).Order()]));
            AutomationProperties.SetName(box, $"{spoken} {names.GetDayName(day)}");
            box.Margin = new Thickness(0, Space.Xs, Space.Lg, 0);
            boxes.Add(day, box);
            row.Children.Add(box);
        }

        return row;
    }

    /// <param name="any">What to call no app at all, or null where one has to be chosen.</param>
    private WrapPanel AppChoice(string spoken, string key, string name, string? any, Action<string, string> apply)
    {
        var row = new WrapPanel();
        Fill(key, name);
        return row;

        void Fill(string chosen, string called)
        {
            var choices = (_apps ??= _module.OpenAppsByName()).ToList();
            if (chosen.Length > 0 && !choices.Exists(a => a.Key == chosen)) choices.Insert(0, (chosen, called));
            choices.Insert(0, ("", any ?? "Choose an app that is open now"));

            row.Children.Clear();
            var box = Look.Choice(spoken, choices.Select(c => c.Key), chosen, k => choices.Find(c => c.Key == k).Name,
                k => apply(k, k.Length == 0 ? "" : choices.Find(c => c.Key == k).Name));
            box.Margin = new Thickness(0, 0, Space.Sm, Space.Xs);
            row.Children.Add(box);

            var browse = Look.Button("Choose another…", $"{spoken}: choose a program that is not open", () =>
            {
                var dialog = new OpenFileDialog { Title = "Choose a program", Filter = "Programs (*.exe)|*.exe" };
                if (dialog.ShowDialog(Window.GetWindow(this)) != true || Apps.KeyOf(dialog.FileName) is not { } picked) return;
                var itself = Apps.NameOf(dialog.FileName);
                apply(picked, itself);
                Fill(picked, itself);
                ((UIElement)row.Children[0]).Focus();
            });
            row.Children.Add(browse);
        }
    }

    /// <summary>"9:30", "9.30", "17", "5pm", "5:15 PM", and however this person's Windows writes a time.</summary>
    internal static TimeOnly? ParseTime(string text)
    {
        var typed = text.Trim().Replace('.', ':').ToUpperInvariant();
        if (typed.Length == 0) return null;

        string[] ways = ["H:mm", "HH:mm", "%H", "HH", "h:mmtt", "h:mm tt", "htt", "h tt"];
        if (TimeOnly.TryParseExact(typed, ways, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return time;
        return TimeOnly.TryParse(text, CultureInfo.CurrentCulture, out time) ? time : null;
    }

    // ---- do ----

    private void ShowSteps(string? focus = null)
    {
        _steps.Children.Clear();
        if (_do.Count == 0) _steps.Children.Add(Look.Hint("Nothing yet. Add something below."));
        for (var i = 0; i < _do.Count; i++) _steps.Children.Add(StepRow(i));

        foreach (var add in _page.Children.OfType<Border>().SelectMany(FindAdders)) add.IsEnabled = _do.Count < Rule.MostSteps;
        SaySentence();
        if (focus is not null) Dispatcher.BeginInvoke(() => AutomationsView.Find(this, focus)?.Focus());
    }

    private static IEnumerable<Button> FindAdders(DependencyObject under)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(under).OfType<DependencyObject>())
        {
            if (child is Button { Tag: string tag } button && tag.StartsWith("add ", StringComparison.Ordinal)) yield return button;
            foreach (var deeper in FindAdders(child)) yield return deeper;
        }
    }

    private Border StepRow(int at)
    {
        var step = _do[at];
        var number = $"step {at + 1}";
        var words = new StackPanel();

        if (step.Do == StepKind.Notice)
        {
            var text = Look.Field($"What the notice says, {number}", 420, Rule.LongestText);
            text.Text = step.Text;
            text.Tag = $"step {at}";
            text.TextChanged += (_, _) => Replace(_do[at] with { Text = Rule.Line(text.Text, Rule.LongestText) });
            words.Children.Add(Look.Labelled($"{at + 1}. Show this notice", text));
        }
        else
        {
            words.Children.Add(Look.Text($"{at + 1}. {Wording.Line(step)}"));
            words.Children.Add(Look.Text(step.Do == StepKind.Command ? step.ModuleName : "On this PC, as if you had double-clicked it", "Muted", TypeScale.Caption));
        }

        var row = new WrapPanel { Margin = new Thickness(0, Space.Xs, 0, 0) };
        var wait = Look.Choice($"Wait before {number}", Waits.Append(step.Wait).Distinct().Order(), step.Wait,
            s => s == 0 ? "Straight away" : $"After {Wording.Seconds(s)}", s => Replace(_do[at] with { Wait = s }));
        wait.MinWidth = 150;
        wait.Margin = new Thickness(0, 0, Space.Sm, Space.Xs);
        if (step.Do != StepKind.Notice) wait.Tag = $"step {at}";
        row.Children.Add(wait);

        Button("Up", $"Move {number} up", at > 0, () => Move(at, at - 1), $"up {at}");
        Button("Down", $"Move {number} down", at < _do.Count - 1, () => Move(at, at + 1), $"down {at}");
        Button("Remove", $"Remove {number}", true, () =>
        {
            _do.RemoveAt(at);
            ShowSteps(_do.Count == 0 ? "add command" : $"step {Math.Min(at, _do.Count - 1)}");
        }, $"remove {at}");
        words.Children.Add(row);

        return new Border { Child = words, Margin = new Thickness(0, Space.Sm, 0, Space.Sm) };

        void Button(string label, string spoken, bool enabled, Action click, string tag)
        {
            var button = Look.Button(label, spoken, click);
            button.IsEnabled = enabled;
            button.Tag = tag;
            button.Margin = new Thickness(0, 0, Space.Sm, Space.Xs);
            row.Children.Add(button);
        }

        void Replace(Step now)
        {
            _do[at] = now;
            SaySentence();
        }
    }

    private void Move(int from, int to)
    {
        (_do[from], _do[to]) = (_do[to], _do[from]);

        // The same button on the row it moved to, or the other one at the end of the list.
        var (way, other) = to < from ? ("up", "down") : ("down", "up");
        ShowSteps((to == 0 && way == "up") || (to == _do.Count - 1 && way == "down") ? $"{other} {to}" : $"{way} {to}");
    }

    private void Add(Step step)
    {
        _do.Add(step);
        ShowSteps($"step {_do.Count - 1}");
    }

    private void PickCommand()
    {
        var picker = new CommandPicker(_module.Others, choice =>
        {
            _picking.Content = null;
            _page.Visibility = Visibility.Visible;
            if (choice is not null) Add(choice.ToStep());
            else Dispatcher.BeginInvoke(() => AutomationsView.Find(this, "add command")?.Focus());
        });
        _page.Visibility = Visibility.Collapsed;
        _picking.Content = picker;
        picker.Begin();
    }

    private void PickFile()
    {
        // The shortcut that was picked, and not what it points at: it may start its program in a
        // way somebody set it up to.
        var dialog = new OpenFileDialog { Title = "Choose an app or a file to open", Filter = "Everything|*.*", DereferenceLinks = false };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) AddPath(dialog.FileName);
    }

    private void PickFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder to open" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) AddPath(dialog.FolderName);
    }

    /// <summary>Looked at first, so that what a rule would refuse to open is refused here, with the reason.</summary>
    internal void AddPath(string path) => _module.Opener.Look(path, problem =>
    {
        // The person's choice stands even though it cannot be opened while Islet is elevated: that
        // is about this moment, and not about the file.
        if (problem is null or Automations.Opener.IsletIsElevated)
        {
            Look.Say(_wrong, null);
            Add(new Step { Do = StepKind.Open, Path = path });
        }
        else
        {
            Look.Say(_wrong, $"{Wording.FileName(path)} cannot be used. {problem}", AutomationLiveSetting.Assertive);
        }
    });

    // ---- the end of it ----

    private void SaySentence()
    {
        // The parts are set one after another while the page is being built.
        if (_do is null || _sentence is null) return;
        _sentence.Text = Wording.Sentence(Build(_when, _if));
        if (_wrong.Text.Length > 0) Look.Say(_wrong, null);
    }

    private Rule Build(Trigger when, Conditions also) => _before with
    {
        Name = Rule.Line(_name.Text, Rule.LongestName), When = when, If = also, Do = [.. _do],
    };

    /// <summary>Null while something typed cannot be read.</summary>
    private Rule? Draft() => HoursAreWrong || (_at is not null && ParseTime(_at.Text) is null) ? null : Build(_when, _if);

    private static bool IsTheSame(Rule a, Rule b) =>
        a.Name == b.Name && Wording.Sentence(a) == Wording.Sentence(b) && a.When.Key == b.When.Key && a.If.App == b.If.App && a.Do.SequenceEqual(b.Do);

    internal void Save()
    {
        if (_at is not null && ParseTime(_at.Text) is null)
        {
            Look.Say(_wrong, "The time of day cannot be read. Try 9:30, 17:00 or 5pm.", AutomationLiveSetting.Assertive);
            _at.Focus();
            return;
        }

        if (HoursAreWrong)
        {
            Look.Say(_wrong, "Fill in both of the times under If, or neither.", AutomationLiveSetting.Assertive);
            (ParseTime(_from.Text) is null ? _from : _to).Focus();
            return;
        }

        var rule = Build(_when, _if).Tidied();
        if (rule.Missing() is { } missing)
        {
            Look.Say(_wrong, missing, AutomationLiveSetting.Assertive);
            return;
        }

        _done(rule);
    }
}
