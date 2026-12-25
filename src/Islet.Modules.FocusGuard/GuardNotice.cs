// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.FocusGuard;

/// <summary>
/// The question, in the corner. It never takes the keyboard, waits as long as the program is in
/// front, and goes away with it.
/// </summary>
internal sealed class GuardNotice : CornerNotice, IGuardView
{
    private readonly FocusGuardModule _module;
    private readonly StackPanel _panel;
    private bool _shown;

    internal GuardNotice(FocusGuardModule module)
        : this(module, new StackPanel())
    {
    }

    private GuardNotice(FocusGuardModule module, StackPanel panel)
        : base(Tr("Islet: focus guard"), panel, 380)
    {
        _module = module;
        _panel = panel;
    }

    public void Say(Saying saying)
    {
        var title = Fill(saying);
        if (_shown)
        {
            Look.Announce(title, AutomationLiveSetting.Polite);
            return;
        }

        _shown = true;
        ContentRendered += (_, _) =>
        {
            if (_panel.Children is [TextBlock first, ..]) Look.Announce(first, AutomationLiveSetting.Polite);
        };
        Show();
    }

    /// <summary>Everything but showing it.</summary>
    internal TextBlock Fill(Saying saying)
    {
        var title = Look.Text(saying.What == Said.PutAway ? Tr($"{saying.About.Name} is put away") : saying.About.Name, size: TypeScale.Subtitle);
        var what = Wording.Under(saying.What);
        AutomationProperties.SetName(title, $"{title.Text}. {what}");
        // Not translated: names of brushes.
        var body = Look.Text(what, saying.What == Said.WouldNot ? "Warn" : "InkSoft");
        body.Margin = new Thickness(0, Space.Xs, 0, 0);

        var name = saying.About.Name;
        var answers = new WrapPanel { Margin = new Thickness(0, Space.Md, 0, 0) };
        if (saying.What == Said.Offer)
            Add(Look.Button(Tr("Back to work"), Tr($"Back to work: put {name} away. It stays open"), () => _module.Engine?.BackToWork(), primary: true));
        Add(Look.Button(Tr("Five minutes"), Tr($"Five minutes with {name}"), () => _module.Engine?.FiveMinutes()));
        Add(Look.Button(Tr("Allow for this block"), Tr($"Allow {name} for this block"), () => _module.Engine?.Allow()));
        Add(Look.Button(Tr("Stop the block"), Tr("Stop guarding this focus block"), () => _module.Engine?.Stop()));

        _panel.Children.Clear();
        _panel.Children.Add(title);
        _panel.Children.Add(body);
        _panel.Children.Add(answers);
        return title;

        void Add(Button button)
        {
            button.Margin = new Thickness(0, Space.Sm, Space.Sm, 0);
            answers.Children.Add(button);
        }
    }

    public void Dispose() => Close();
}

/// <summary>Says that a block started here is over, for a few seconds, and only to somebody who is not busy.</summary>
internal sealed class OverNotice : CornerNotice
{
    private static OverNotice? _open;

    private OverNotice()
        : base(Tr("Islet: focus guard"), Inside(), 300)
    {
        var timer = new DispatcherTimer { Interval = GuardEngine.SaidFor };
        timer.Tick += (_, _) => Close();
        ContentRendered += (_, _) =>
        {
            if (Content is Border { Child: StackPanel { Children: [TextBlock first, ..] } }) Look.Announce(first, AutomationLiveSetting.Polite);
            timer.Start();
        };
        Closed += (_, _) =>
        {
            timer.Stop();
            _open = null;
        };
    }

    internal static StackPanel Inside() => new()
    {
        Children =
        {
            Look.Text(Tr("The focus block is over"), size: TypeScale.Subtitle),
            Look.Text(Tr("Nothing is guarded now."), "InkSoft"),
        },
    };

    internal static void ShowOne()
    {
        if (_open is not null || EyeBreaks.WindowsWorld.ShellState() is 2 or 3 or 4 || EyeBreaks.WindowsWorld.FullScreenInFront()) return;
        _open = new OverNotice();
        _open.Show();
    }
}
