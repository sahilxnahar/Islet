// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.Usage;
using Islet.Shared;
using Microsoft.Win32;

namespace Islet.Modules.FocusGuard;

/// <summary>The page. Whatever is chosen on it is saved and in force at once.</summary>
internal sealed class FocusGuardSettingsView : UserControl
{
    private readonly FocusGuardModule _module;
    private readonly TextBlock _state = Look.Hint("");
    private readonly WrapPanel _block = new() { Margin = new Thickness(0, Space.Md, 0, 0) };
    private readonly StackPanel _programs = new();
    private readonly StackPanel _open = new();
    private readonly TextBlock _answer = Look.Hint("");
    private readonly DispatcherTimer _minute = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(20) };
    private (bool On, bool CanStop, bool Pomodoro)? _drawnBlock;
    private IReadOnlyList<ProgramId>? _drawnPrograms;

    internal FocusGuardSettingsView(FocusGuardModule module)
    {
        _module = module;
        var page = new StackPanel();
        Content = page;

        var now = Look.Card(page, Tr("FOCUS BLOCK"));
        now.Children.Add(_state);
        now.Children.Add(_block);

        var list = Look.Card(page, Tr("APPS THAT DISTRACT YOU"));
        list.Children.Add(_programs);
        var add = new WrapPanel { Margin = new Thickness(0, Space.Md, 0, 0) };
        add.Children.Add(Look.Button(Tr("Add one that is open"), Tr("Show the apps that are open, to choose from"), ShowOpen));
        add.Children.Add(Look.Button(Tr("Choose a program file"), Tr("Choose the file of a program that is not open"), Browse));
        list.Children.Add(add);
        list.Children.Add(_open);
        list.Children.Add(_answer);
        list.Children.Add(Look.Hint(Tr(
            "Single websites cannot be blocked. That needs an administrator or an extension in the browser, and Islet is neither. You can choose the whole browser.")));

        var how = Look.Card(page, Tr("WHEN ONE COMES TO THE FRONT"));
        how.Children.Add(Look.Hint(Tr(
            "A small notice offers Back to work, which puts the app on the taskbar, Five minutes, or Allow for this block. Nothing is ever closed, and nothing you typed is lost.")));
        how.Children.Add(Look.Tick(Tr("Put it away at once, and say so"), module.Options.Strict, on => module.Change(module.Options with { Strict = on })));
        how.Children.Add(Look.More(Tr("when it leaves you alone"),
            Tr("It leaves an app alone while you are on a call, while anything has the whole screen, during a presentation, and while the app has a question open. A question that an app draws inside its own window cannot be told apart from the rest of it."),
            Tr("It never touches Islet or Windows itself, such as folders, Settings and Task Manager."),
            Tr("It looks at which app is in front only during a block, and keeps no list of what you opened.")));

        Refresh();
        _minute.Tick += (_, _) => Refresh();
        Loaded += (_, _) =>
        {
            module.Changed -= Refresh;
            module.Changed += Refresh;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            module.Changed -= Refresh;
            _minute.Stop();
        };
        IsVisibleChanged += (_, _) => Refresh();
    }

    private void Refresh()
    {
        var engine = _module.Engine;

        // Not announced: it changes by itself.
        _state.Text = Wording.Now(engine, DateTime.Now);
        _minute.IsEnabled = IsVisible && engine is { IsOwn: true };
        DrawBlock(engine);
        DrawPrograms();
        if (!_module.IsSaved) Look.Say(_answer, Tr("Islet could not save this. It lasts until Islet is closed."));
    }

    private void DrawBlock(GuardEngine? engine)
    {
        var now = (engine is not null, engine is { CanStop: true }, engine is { IsOwn: false });
        if (now == _drawnBlock) return;
        _drawnBlock = now;
        var focused = _block.IsKeyboardFocusWithin;
        _block.Children.Clear();
        _block.IsEnabled = engine is not null;
        if (engine is { CanStop: true })
        {
            _block.Children.Add(engine.IsOwn
                ? Look.Button(Tr("Stop the block"), null, engine.Stop)
                : Look.Button(Tr("Stop for this block"), Tr("Stop guarding this Pomodoro block. The Pomodoro goes on"), engine.Stop));
            if (focused) _block.Children[0].Focus();
            return;
        }

        var choices = FocusGuardOptions.MinutesChoices.Append(_module.Options.Minutes).Distinct().Order();
        var length = Look.Labelled(Tr("Length"), Look.Choice(Tr("How long a block started here is"), choices, _module.Options.Minutes,
            Wording.Minutes, value => _module.Change(_module.Options with { Minutes = value })));
        var start = Look.Button(Tr("Start a block"), Tr("Start a focus block of this length"), () =>
        {
            if (_module.StartBlock() is { } answer) Look.Say(_answer, answer);
        }, primary: true);
        start.VerticalAlignment = VerticalAlignment.Bottom;
        start.Margin = new Thickness(0, 0, Space.Md, Space.Sm);
        _block.Children.Add(length);
        _block.Children.Add(start);
        if (focused) start.Focus();
    }

    private void DrawPrograms()
    {
        var programs = _module.Options.Programs;
        if (ReferenceEquals(programs, _drawnPrograms)) return;
        _drawnPrograms = programs;
        _programs.Children.Clear();
        if (programs.Count == 0) _programs.Children.Add(Look.Hint(Tr("None yet. A focus block does nothing until you choose one.")));
        foreach (var program in programs)
        {
            _programs.Children.Add(Row(program, Look.Button(Tr("Remove"), Tr($"Remove {program.Name} from the list"), () =>
            {
                _module.Change(_module.Options.Without(program.Key));
                if (_programs.Children is [DockPanel { Children: [Button next, ..] }, ..]) next.Focus();
            })));
        }
    }

    private static DockPanel Row(ProgramId program, Button button)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, Space.Sm) };
        button.Margin = default;
        DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Look.Text(program.Name), Look.Text(program.Key, "Muted", TypeScale.Caption) } };
        row.Children.Add(words);
        return row;
    }

    private void ShowOpen()
    {
        _open.Children.Clear();
        var open = _module.OpenPrograms().Where(p => !_module.Options.Has(p.Key)).ToList();
        if (open.Count == 0)
        {
            Look.Say(_answer, Tr("Nothing else is open that could be added."));
            return;
        }

        Look.Say(_answer, null);
        _open.Margin = new Thickness(0, Space.Md, 0, 0);
        foreach (var program in open)
        {
            DockPanel? row = null;
            row = Row(program, Look.Button(Tr("Add"), Tr($"Add {program.Name} to the list"), () =>
            {
                Add(program);
                var at = _open.Children.IndexOf(row);
                _open.Children.Remove(row);
                if (_open.Children.Count > 0 && _open.Children[Math.Min(at, _open.Children.Count - 1)] is DockPanel { Children: [Button next, ..] }) next.Focus();
            }));
            _open.Children.Add(row);
        }

        if (_open.Children is [DockPanel { Children: [Button first, ..] }, ..]) first.Focus();
    }

    private void Browse()
    {
        var dialog = new OpenFileDialog
        {
            Title = Tr("Choose a program"),
            // Not translated: what the file chooser goes by.
            Filter = Tr("Programs") + " (*.exe)|*.exe",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) AddFile(dialog.FileName);
    }

    internal void AddFile(string path)
    {
        // Null for some parts of Windows. The rest of them are refused by name.
        if (Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase) && new ProgramNames().Of(path) is { } program) Add(program);
        else Look.Say(_answer, Tr("That cannot be on the list."));
    }

    private void Add(ProgramId program)
    {
        var options = _module.Options.With(program);
        if (!options.Has(program.Key))
        {
            Look.Say(_answer, _module.Options.Programs.Count >= FocusGuardOptions.MostPrograms
                ? Tr($"{FocusGuardOptions.MostPrograms} apps are as many as fit on the list.")
                : Tr($"{program.Name} is part of Windows or of Islet, and is never put away."));
            return;
        }

        _module.Change(options);
        Look.Say(_answer, _module.IsSaved ? Tr($"{program.Name} is on the list.") : Tr("Islet could not save this. It lasts until Islet is closed."));
    }
}
