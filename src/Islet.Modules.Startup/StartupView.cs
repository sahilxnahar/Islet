// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core;

namespace Islet.Modules.Startup;

internal enum StartupOrder
{
    TimeToStart,
    ProcessorTime,
    Memory,
    Read,
    Name,
}

/// <summary>
/// The page: what starts, what it cost, and a switch.
///
/// It reads once when it first appears and again when Check again is pressed. There
/// is no timer and nothing on it moves by itself. There is also no "switch everything
/// off", on purpose: among these entries is whatever makes the volume keys work.
/// </summary>
internal sealed class StartupView : UserControl
{
    private readonly StackPanel _list = new();
    private readonly TextBlock _status;
    private readonly Button _again;
    private readonly ComboBox _order;

    private CancellationTokenSource? _reading;
    private StartupReport? _report;
    private bool _windowsTasksShown;

    internal StartupView()
    {
        if (Application.Current?.TryFindResource("ThinScrollBar") is Style thin)
        {
            Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = thin;
        }

        _status = Hint("Reading what starts when you sign in\u2026");
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);

        _again = new Button
        {
            Content = "Check again",
            Style = Find("GhostButton"),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(Space.Md, 0, 0, 0),
        };
        AutomationProperties.SetName(_again, "Check again what starts when you sign in");
        _again.Click += async (_, _) => await ReadAsync();

        _order = new ComboBox { MinWidth = 180 };
        AutomationProperties.SetName(_order, "Sort by");
        foreach (var (order, label) in Orders)
        {
            var item = new ComboBoxItem { Content = label, Tag = order };
            AutomationProperties.SetName(item, label);
            _order.Items.Add(item);
        }

        _order.SelectedIndex = 0;
        _order.SelectionChanged += (_, _) =>
        {
            if (_report is not null) Show(_report);
        };

        var root = new StackPanel { Margin = new Thickness(0, 0, 0, Space.Xl) };
        root.Children.Add(Head());
        root.Children.Add(_list);

        Content = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = root,
        };

        Loaded += async (_, _) =>
        {
            if (_report is null && _reading is null) await ReadAsync();
        };
        Unloaded += (_, _) => _reading?.Cancel();
    }

    private static readonly (StartupOrder Order, string Label)[] Orders =
    [
        (StartupOrder.TimeToStart, "Time to start"),
        (StartupOrder.ProcessorTime, "Processor time"),
        (StartupOrder.Memory, "Memory"),
        (StartupOrder.Read, "Data read"),
        (StartupOrder.Name, "Name"),
    ];

    /// <summary>Finished reading. The harness waits for it before taking a picture.</summary>
    internal bool IsReady => _report is not null && _reading is null;

    private async Task ReadAsync()
    {
        if (_reading is not null) return;

        using var reading = new CancellationTokenSource();
        _reading = reading;
        _again.IsEnabled = false;
        Say("Reading what starts when you sign in\u2026");

        try
        {
            _report = await StartupScan.RunAsync(reading.Token);
            Show(_report);
            Say(StartupWording.Summary(_report));
        }
        catch (OperationCanceledException)
        {
            // The page was left before the answer came. Loaded asks again.
        }
        catch (Exception ex)
        {
            Log.Write($"startup: the scan failed: {ex}");
            Say("Islet could not read the list. The log says why.");
        }
        finally
        {
            _reading = null;
            _again.IsEnabled = true;
        }
    }

    /// <summary>A live region is only read out when its owner says it changed.</summary>
    private void Say(string text)
    {
        _status.Text = text;
        Announce(_status);
    }

    private static void Announce(TextBlock block) =>
        (System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(block)
         ?? System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(block))
        ?.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);

    // ---- the page ----------------------------------------------------------

    private Border Head()
    {
        var title = new TextBlock { Text = "What starts when you sign in", Style = Find("Title"), TextWrapping = TextWrapping.Wrap };
        var line = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_again, Dock.Right);
        line.Children.Add(_again);
        line.Children.Add(title);

        var sort = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, Space.Md, 0, 0) };
        var label = new TextBlock { Text = "Sort by", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, Space.Md, 0) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        sort.Children.Add(label);
        sort.Children.Add(_order);

        var panel = new StackPanel();
        panel.Children.Add(line);
        panel.Children.Add(_status);
        panel.Children.Add(sort);
        return Card(panel);
    }

    private void Show(StartupReport report)
    {
        _list.Children.Clear();

        foreach (var problem in report.Problems) _list.Children.Add(Card(Hint(problem)));

        var mine = report.Entries.Where(e => !e.Entry.IsPartOfWindows).ToList();

        Section("STARTS WHEN YOU SIGN IN", mine.Where(e => e.Entry is { IsOn: true, IsLeftover: false }), report, null);
        Section("LEFTOVERS", mine.Where(e => e.Entry.IsLeftover), report,
            "Still registered, but the program is gone. Switching one off stops Windows trying; nothing is deleted.");
        Section("SWITCHED OFF", mine.Where(e => e.Entry is { IsOn: false, IsLeftover: false }), report, null);

        _list.Children.Add(Meaning());
        _list.Children.Add(WindowsTasks(report));
    }

    private void Section(string heading, IEnumerable<MeasuredEntry> entries, StartupReport report, string? note)
    {
        var rows = Sorted(entries, (StartupOrder)((ComboBoxItem)_order.SelectedItem).Tag);
        if (rows.Count == 0) return;

        var panel = new StackPanel();
        panel.Children.Add(Heading($"{heading} ({rows.Count})"));
        if (note is not null) panel.Children.Add(Hint(note));
        foreach (var row in rows) panel.Children.Add(Row(row, report));
        _list.Children.Add(Card(panel));
    }

    /// <summary>
    /// Largest first, and what has no figure last: not measured is not the same as nothing.
    /// Entries with no start time of their own fall back to processor time.
    /// </summary>
    internal static List<MeasuredEntry> Sorted(IEnumerable<MeasuredEntry> entries, StartupOrder order)
    {
        static double Processor(MeasuredEntry e) => e.Running?.Processor.TotalSeconds ?? -1;

        var sorted = order switch
        {
            StartupOrder.TimeToStart => entries.OrderByDescending(e => e.Launch?.Took.TotalSeconds ?? -1).ThenByDescending(Processor),
            StartupOrder.ProcessorTime => entries.OrderByDescending(Processor),
            StartupOrder.Memory => entries.OrderByDescending(e => e.Running?.PrivateBytes ?? -1),
            StartupOrder.Read => entries.OrderByDescending(e => e.Running?.Read ?? -1),
            _ => entries.OrderBy(e => 0),
        };

        return [.. sorted.ThenBy(e => e.Entry.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static Border Meaning()
    {
        var panel = new StackPanel();
        panel.Children.Add(Heading("WHAT THE NUMBERS MEAN"));
        panel.Children.Add(Hint(
            "Time to start is Windows' own record of how long it took to get a program going at your last sign-in. It is the only " +
            "true start-up cost here. It is time by the clock, so a busy disk or a virus scan makes it longer."));
        panel.Children.Add(Hint(
            "Processor time, memory and data read are what a program's processes have used since they started, which may be days ago. " +
            "Processes that have already ended are not in them."));
        panel.Children.Add(Hint(
            "Memory is what the program has asked for and not shared. Data read counts everything it read, from the disk or " +
            "from memory; Windows only separates the two for administrators."));
        panel.Children.Add(Hint(
            "Task Manager's \u201cHigh impact\u201d comes from a file only administrators may read, so it is not shown and not guessed at. " +
            "The publisher is what the program's file says about itself."));
        return Card(panel);
    }

    /// <summary>Thirty-odd tasks nobody came here for, behind a button and not built until it is pressed.</summary>
    private Border WindowsTasks(StartupReport report)
    {
        var tasks = report.Entries.Where(e => e.Entry.IsPartOfWindows).ToList();
        var panel = new StackPanel();
        panel.Children.Add(Heading($"WINDOWS' OWN TASKS ({tasks.Count})"));
        panel.Children.Add(Hint(
            "Windows also runs these at sign-in. They are listed so the list is complete. Tasks that belong to other accounts " +
            "are hidden from a program that is not an administrator, so there may be more."));

        var rows = new StackPanel { Visibility = Visibility.Collapsed };
        var show = new Button
        {
            Style = Find("GhostButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, Space.Md, 0, 0),
        };

        void Apply()
        {
            if (_windowsTasksShown && rows.Children.Count == 0)
            {
                foreach (var task in Sorted(tasks, StartupOrder.Name)) rows.Children.Add(Row(task, report));
            }

            rows.Visibility = _windowsTasksShown ? Visibility.Visible : Visibility.Collapsed;
            show.Content = _windowsTasksShown ? "Hide them" : "Show them";
            AutomationProperties.SetName(show, _windowsTasksShown ? "Hide Windows' own tasks" : "Show Windows' own tasks");
        }

        show.Click += (_, _) =>
        {
            _windowsTasksShown = !_windowsTasksShown;
            Apply();
        };
        Apply();

        if (tasks.Count > 0) panel.Children.Add(show);
        panel.Children.Add(rows);
        return Card(panel);
    }

    // ---- one row -----------------------------------------------------------

    private static StackPanel Row(MeasuredEntry measured, StartupReport report)
    {
        var entry = measured.Entry;
        var panel = new StackPanel { Margin = new Thickness(0, Space.Lg, 0, 0) };

        var said = Hint("");
        said.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite);

        var warning = new StackPanel { Visibility = Visibility.Collapsed };

        var names = new StackPanel();
        names.Children.Add(new TextBlock { Text = entry.Name, Style = Find("SubHeading"), TextWrapping = TextWrapping.Wrap });
        names.Children.Add(Small(entry.Publisher ?? "No publisher given"));

        var line = new DockPanel { LastChildFill = true };
        Control? control = entry.CanChange ? Switch(measured, report, warning, said)
            : entry.Page is { } page ? PageButton(page, measured, report)
            : null;
        if (control is not null)
        {
            DockPanel.SetDock(control, Dock.Right);
            line.Children.Add(control);
        }

        line.Children.Add(names);
        panel.Children.Add(line);
        panel.Children.Add(warning);
        panel.Children.Add(said);

        if (Figures(measured, report) is { Children.Count: > 0 } figures) panel.Children.Add(figures);

        if (entry.IsLeftover) panel.Children.Add(Hint(StartupWording.Leftover(entry)));
        panel.Children.Add(Hint(measured.Launch is null
            ? StartupWording.WhyNoLaunch(entry, report.LogWasRead)
            : StartupWording.Launch(measured)));
        if (!entry.IsLeftover) panel.Children.Add(Hint(StartupWording.Running(measured, report.TakenUtc, report.SignedInUtc)));

        if (measured.AlsoAt is { } other)
        {
            panel.Children.Add(Hint(
                $"The same program is registered twice, the other time in: {StartupWording.Where(other)}. The running figures are the same ones, shown twice."));
        }

        if (entry.Delay is { } delay) panel.Children.Add(Hint($"Windows waits {StartupWording.Duration(delay)} after sign-in before starting it."));
        if (entry.Note is { } note) panel.Children.Add(Hint(note));
        if (StartupWording.WhyNoSwitch(entry) is { } why) panel.Children.Add(Hint(why));

        panel.Children.Add(Small(StartupWording.Where(entry)));
        panel.Children.Add(Small(entry.Command));
        return panel;
    }

    /// <summary>The numbers, side by side. One that was not measured is left out, and the sentence below says why.</summary>
    private static WrapPanel Figures(MeasuredEntry measured, StartupReport report)
    {
        var panel = new WrapPanel { Margin = new Thickness(0, Space.Sm, 0, 0) };

        void Add(string label, string value)
        {
            var number = new TextBlock { Text = value, FontSize = TypeScale.Subtitle, FontWeight = FontWeights.SemiBold };
            number.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
            var pair = new StackPanel { Margin = new Thickness(0, 0, Space.Xl, Space.Xs) };
            pair.Children.Add(number);
            pair.Children.Add(Small(label));
            panel.Children.Add(pair);
        }

        if (measured.Launch is { } launch) Add("to start", StartupWording.Duration(launch.Took));

        if (measured.Running is { } running)
        {
            Add("processor time", StartupWording.Duration(running.Processor));
            Add("memory", StartupWording.Bytes(running.PrivateBytes));
            Add("data read", StartupWording.Bytes(running.Read));

            if (report.SignedInUtc is { } since && running.StartedUtc >= since)
                Add("started after sign-in", StartupWording.Duration(running.StartedUtc - since));
        }

        return panel;
    }

    private static Button PageButton(WindowsPage page, MeasuredEntry measured, StartupReport report)
    {
        var entry = measured.Entry;
        var button = new Button
        {
            Content = StartupWording.PageButton(page),
            Style = Find("GhostButton"),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(Space.Md, 0, 0, 0),
        };
        AutomationProperties.SetName(button, $"{StartupWording.PageButton(page)} for {entry.Name}, {(entry.IsOn ? "on" : "off")}");
        AutomationProperties.SetHelpText(button,
            StartupWording.Spoken(measured, report.TakenUtc, report.SignedInUtc, report.LogWasRead));
        button.Click += (_, _) => OpenWindowsPage(page);
        return button;
    }

    internal static void OpenWindowsPage(WindowsPage page) =>
        QuickActions.OpenSettingsPage(page == WindowsPage.TaskScheduler ? "taskschd.msc" : "ms-settings:startupapps");

    /// <summary>
    /// The switch. It stays where Windows' record says it is: a press that is refused, or
    /// that is waiting for an answer to the warning, puts it back.
    /// </summary>
    private static CheckBox Switch(MeasuredEntry measured, StartupReport report, StackPanel warning, TextBlock said)
    {
        var entry = measured.Entry;
        var on = entry.IsOn;

        var toggle = new CheckBox
        {
            Style = Find("Switch"),
            IsChecked = on,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(Space.Md, 0, 0, 0),
        };
        AutomationProperties.SetName(toggle, $"Start {entry.Name} when I sign in, from {Place(entry)}");
        AutomationProperties.SetHelpText(toggle,
            StartupWording.Spoken(measured, report.TakenUtc, report.SignedInUtc, report.LogWasRead));

        // Checked and Unchecked rather than Click: a screen reader flips the box through
        // UI Automation, which raises these two and never raises Click.
        var settling = false;
        void Show(bool state)
        {
            settling = true;
            toggle.IsChecked = state;
            settling = false;
        }

        void Apply(bool wanted)
        {
            var result = StartupSwitch.Set(entry, wanted);
            if (result.Worked) on = wanted;

            Show(on);
            warning.Visibility = Visibility.Collapsed;
            said.Text = result.Said;
            said.Visibility = Visibility.Visible;
            Announce(said);
        }

        void Pressed()
        {
            if (settling) return;

            var wanted = toggle.IsChecked == true;
            if (wanted || StartupWording.Warning(entry) is not { } text)
            {
                Apply(wanted);
                return;
            }

            Show(on);
            Ask(warning, entry, text, () =>
            {
                Apply(false);
                toggle.Focus();
            }, () => toggle.Focus());
        }

        toggle.Checked += (_, _) => Pressed();
        toggle.Unchecked += (_, _) => Pressed();

        return toggle;
    }

    /// <summary>Two registrations of one program must not have switches with the same name.</summary>
    private static string Place(StartupEntry entry) =>
        entry.Source == StartupSource.UserFolder ? "the Startup folder" : "the Run key";

    private static void Ask(StackPanel warning, StartupEntry entry, string text, Action off, Action keep)
    {
        warning.Children.Clear();

        var words = Hint(text);
        words.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
        warning.Children.Add(words);

        var keepIt = new Button { Content = "Keep it on", Style = Find("GhostButton") };
        AutomationProperties.SetName(keepIt, $"Keep {entry.Name} on");
        AutomationProperties.SetHelpText(keepIt, text);
        keepIt.Click += (_, _) =>
        {
            warning.Visibility = Visibility.Collapsed;
            keep();
        };

        var switchOff = new Button { Content = "Switch it off", Style = Find("GhostButton"), Margin = new Thickness(Space.Sm, 0, 0, 0) };
        AutomationProperties.SetName(switchOff, $"Switch {entry.Name} off anyway");
        switchOff.Click += (_, _) => off();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, Space.Sm, 0, 0) };
        buttons.Children.Add(keepIt);
        buttons.Children.Add(switchOff);
        warning.Children.Add(buttons);

        warning.Visibility = Visibility.Visible;
        // The safe answer gets the focus, so Space pressed twice does no harm.
        keepIt.Focus();
    }

    // ---- small pieces ------------------------------------------------------

    private static TextBlock Heading(string text) => new() { Text = text, Style = Find("Heading") };

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        Style = Find("Hint"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, Space.Xs, 0, 0),
    };

    private static TextBlock Small(string text)
    {
        var block = new TextBlock { Text = text, FontSize = TypeScale.Caption, TextWrapping = TextWrapping.Wrap };
        block.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
        return block;
    }

    private static Border Card(UIElement child) => new() { Style = Find("Card"), Child = child };

    private static Style? Find(string key) => Application.Current?.TryFindResource(key) as Style;
}
