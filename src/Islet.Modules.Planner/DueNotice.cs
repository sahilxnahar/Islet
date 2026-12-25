// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Planner;

/// <summary>
/// What is due, in the bottom corner, until each thing is answered.
///
/// It never takes the keyboard, because somebody may be typing. The same answers are in the
/// command palette and can have shortcuts, and the list has everything on it, for anybody who
/// does not use a mouse.
/// </summary>
internal sealed class DueNotice : CornerNotice
{
    /// <summary>After a week away there may be thirty. The page has them all.</summary>
    private const int Most = 4;

    private readonly StackPanel _rows;
    private readonly PlannerModule _module;
    private IReadOnlyList<DueTodo> _shown = [];

    internal DueNotice(PlannerModule module)
        : this(module, new StackPanel())
    {
    }

    private DueNotice(PlannerModule module, StackPanel rows)
        : base(Tr("Islet: to-dos"), rows, 380) => (_module, _rows) = (module, rows);

    /// <summary>Draws what is due now. Nothing is redrawn while the same things are.</summary>
    internal void Refresh(IReadOnlyList<DueTodo> due)
    {
        if (due.SequenceEqual(_shown)) return;

        var before = _shown.Select(d => d.Id).ToHashSet();
        _shown = due;
        _rows.Children.Clear();

        foreach (var item in due.Take(Most))
        {
            var title = Look.Text(item.Text, size: TypeScale.Subtitle);
            title.MaxHeight = 78;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            var detail = _module.DueLine(item);
            // Not translated: names of brushes.
            var under = Look.Text(detail, item.IsLate ? "Warn" : "Muted", TypeScale.Caption);
            under.Margin = new Thickness(0, Space.Xs, 0, Space.Sm);

            // One announcement with both lines in it.
            AutomationProperties.SetName(title, $"{item.Text}. {detail}");

            var row = new StackPanel { Margin = new Thickness(0, _rows.Children.Count == 0 ? 0 : Space.Lg, 0, 0) };
            row.Children.Add(title);
            row.Children.Add(under);
            row.Children.Add(Answers(item));
            _rows.Children.Add(row);

            if (!before.Contains(item.Id))
                Dispatcher.BeginInvoke(() => Look.Announce(title, AutomationLiveSetting.Assertive));
        }

        var more = due.Count - Most;
        if (more <= 0) return;

        var rest = Look.Text(Plural(more, $"{more} more is on the list.", $"{more} more are on the list."), "Muted", TypeScale.Caption);
        rest.Margin = new Thickness(0, Space.Lg, 0, Space.Sm);
        _rows.Children.Add(rest);
        var all = Look.Button(Tr("Close all"), Tr("Close all of these. They stay on the list"), () => _module.Todos?.Close([.. _shown.Select(d => d.Id)]));
        all.HorizontalAlignment = HorizontalAlignment.Left;
        _rows.Children.Add(all);
    }

    private WrapPanel Answers(DueTodo item)
    {
        var row = new WrapPanel();
        Add(Look.Button(Tr("Done"), Tr($"Done: {item.Text}"), () => _module.Todos?.Tick(item.Id), primary: true));
        Add(Look.Button(Tr("In ten minutes"), Tr($"Say it again in ten minutes: {item.Text}"), () => _module.Todos?.Snooze(PlannerModule.Snooze, item.Id)));
        Add(Look.Button(Tr("Close"), Tr($"Close: {item.Text}. It stays on the list"), () => _module.Todos?.Close(item.Id)));
        return row;

        void Add(Button button)
        {
            button.Margin = new Thickness(0, Space.Xs, Space.Sm, 0);
            row.Children.Add(button);
        }
    }
}
