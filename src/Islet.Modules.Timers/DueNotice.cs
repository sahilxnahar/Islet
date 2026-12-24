// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Timers;

/// <summary>
/// What is due, in the bottom corner, until each thing is answered.
///
/// It never takes the keyboard, because somebody may be typing. So the same answers are on
/// the page, in the command palette and on two shortcuts, for anybody who does not use a mouse.
/// </summary>
internal sealed class DueNotice : CornerNotice
{
    private readonly StackPanel _rows;
    private readonly TimersModule _module;
    private IReadOnlyList<DueItem> _shown = [];

    internal DueNotice(TimersModule module)
        : this(module, new StackPanel())
    {
    }

    private DueNotice(TimersModule module, StackPanel rows)
        : base("Islet: timers and reminders", new ScrollViewer
        {
            Content = rows,
            Focusable = false,
            MaxHeight = 420,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        }, 380)
    {
        _module = module;
        _rows = rows;
    }

    /// <summary>Draws what is due now. Nothing is redrawn while the same things are.</summary>
    internal void Refresh(IReadOnlyList<DueItem> due)
    {
        if (due.SequenceEqual(_shown)) return;

        var before = _shown.Select(d => d.Id).ToHashSet();
        _shown = due;
        _rows.Children.Clear();

        foreach (var item in due)
        {
            var title = Look.Text(item.Title.Length > 0 ? item.Title : "Reminder", size: TypeScale.Subtitle);
            var detail = _module.DueLine(item);
            var under = Look.Text(detail, item.Late > TimeSpan.Zero ? "Warn" : "Muted", TypeScale.Caption);
            under.Margin = new Thickness(0, Space.Xs, 0, 0);

            // One announcement with both lines in it.
            AutomationProperties.SetName(title, $"{title.Text}. {detail}");

            var row = new StackPanel { Margin = new Thickness(0, _rows.Children.Count == 0 ? 0 : Space.Lg, 0, 0) };
            row.Children.Add(title);
            row.Children.Add(under);
            row.Children.Add(_module.Answers(item));
            _rows.Children.Add(row);

            if (!before.Contains(item.Id))
                Dispatcher.BeginInvoke(() => Look.Announce(title, AutomationLiveSetting.Assertive));
        }
    }
}
