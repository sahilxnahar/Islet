// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.Timers;

namespace Islet.Modules.Usage;

/// <summary>
/// Says once that a program has reached the time somebody set for it, and goes away by
/// itself. It has no sound, stops nothing and never takes the keyboard. The page says the
/// same for the rest of the day.
/// </summary>
internal sealed class LimitNotice : CornerNotice
{
    private static readonly TimeSpan Stays = TimeSpan.FromSeconds(12);

    internal LimitNotice(string program, TimeSpan limit)
        : this(new StackPanel(), program, limit)
    {
    }

    private LimitNotice(StackPanel rows, string program, TimeSpan limit)
        : base("Islet: time in apps", rows, 340)
    {
        var title = Look.Text($"{Wording.Length(limit)} in {program}", size: TypeScale.Subtitle);
        var detail = Look.Text("That is the time you set for today. You can carry on.", "Muted");
        detail.Margin = new Thickness(0, Space.Xs, 0, Space.Md);
        AutomationProperties.SetName(title, $"{title.Text}. {detail.Text}");
        rows.Children.Add(title);
        rows.Children.Add(detail);
        var ok = Look.Button("OK", "Close this notice", Close);
        ok.HorizontalAlignment = HorizontalAlignment.Left;
        rows.Children.Add(ok);

        var stay = new DispatcherTimer { Interval = Stays };
        stay.Tick += (_, _) =>
        {
            // Not from under somebody's hand.
            if (IsMouseOver) return;
            stay.Stop();
            Close();
        };
        Closed += (_, _) => stay.Stop();
        Loaded += (_, _) =>
        {
            stay.Start();
            Look.Announce(title, AutomationLiveSetting.Polite);
        };
    }
}
