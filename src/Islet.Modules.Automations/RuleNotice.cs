// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Automations;

/// <summary>
/// What rules had to say, in the bottom corner. One window however many there are, because a
/// rule that says something every few minutes must not fill the screen.
///
/// It goes by itself, and not while nobody is there to have read it.
/// </summary>
internal sealed class RuleNotice : CornerNotice
{
    internal const int Most = 4;

    private static readonly TimeSpan Stays = TimeSpan.FromSeconds(20);

    private readonly StackPanel _lines;
    private readonly DispatcherTimer _leave;

    internal RuleNotice(Func<TimeSpan> idle)
        : this(idle, new StackPanel())
    {
    }

    private RuleNotice(Func<TimeSpan> idle, StackPanel lines)
        : base("Islet: automations", Inside(lines, out var close), 360)
    {
        _lines = lines;
        close.Click += (_, _) => Close();
        _leave = new DispatcherTimer(Stays, DispatcherPriority.Background, (_, _) =>
        {
            if (!IsMouseOver && idle() < Stays) Close();
        }, Dispatcher);
        Closed += (_, _) => _leave.Stop();
    }

    private static StackPanel Inside(StackPanel lines, out Button close)
    {
        close = Look.Button("Close", "Close this notice", static () => { });
        close.HorizontalAlignment = HorizontalAlignment.Left;
        close.Margin = new Thickness(0, Space.Md, 0, 0);
        return new StackPanel { Children = { lines, close } };
    }

    internal IEnumerable<string> Lines => _lines.Children.OfType<TextBlock>().Select(t => t.Text);

    internal void Say(string text)
    {
        while (_lines.Children.Count >= Most) _lines.Children.RemoveAt(0);

        var line = Look.Text(text);
        line.Margin = new Thickness(0, _lines.Children.Count == 0 ? 0 : Space.Sm, 0, 0);
        _lines.Children.Add(line);
        Dispatcher.BeginInvoke(() => Look.Announce(line, AutomationLiveSetting.Polite));

        // As long again for the new one.
        _leave.Stop();
        _leave.Start();
    }
}
