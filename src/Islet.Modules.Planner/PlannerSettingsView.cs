// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows.Controls;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Planner;

/// <summary>The choices. Each is saved and in force at once.</summary>
internal sealed class PlannerSettingsView : UserControl
{
    /// <summary>A list cannot have nothing as one of its choices.</summary>
    private const int Never = -1;

    /// <summary>On the hour, and the half around breakfast.</summary>
    private static readonly int[] Mornings = [Never, 6 * 60, 7 * 60, 450, 8 * 60, 510, 9 * 60, 570, 10 * 60, 11 * 60, 12 * 60, 18 * 60];

    internal PlannerSettingsView(PlannerModule module)
    {
        var page = new StackPanel();
        Content = page;
        var trouble = Look.Text("", "Warn");

        var due = Look.Card(page, Tr("WHEN SOMETHING IS DUE"));
        due.Children.Add(Look.Hint(Tr(
            "A small notice says so once, and stays until you answer it. If the computer was off or asleep, it says so when you are back, and that it is late.")));

        var now = module.Options.MorningMinutes ?? Never;
        due.Children.Add(Look.Labelled(Tr("A to-do with a day and no time is said"), Look.Choice(
            Tr("When a to-do with a day and no time is said"), Mornings.Append(now).Distinct().Order(), now,
            static minutes => minutes != Never ? Tr($"At {TimeOnly.MinValue.AddMinutes(minutes).ToString("t", CultureInfo.CurrentCulture)}") : Tr("Never. It is only on the list"),
            value => Save(o => o.MorningMinutes = value == Never ? null : value))));
        due.Children.Add(Look.Tick(Tr("Make a sound, except during Do Not Disturb"), module.Options.Sound, on => Save(o => o.Sound = on)));
        due.Children.Add(trouble);
        trouble.Visibility = System.Windows.Visibility.Collapsed;

        var kept = Look.Card(page, Tr("WHERE IT IS KEPT"));
        kept.Children.Add(Look.Hint(Tr(
            "To-dos and notes are in two files on this computer, and nowhere else. They are not in Islet's backup, because what you write is yours to move. A file that is damaged is kept beside the new one, never written over.")));

        void Save(Action<PlannerOptions> change) =>
            Look.Say(trouble, module.Change(change) ? null : Tr("Islet could not save this. It lasts until Islet is closed."));
    }
}
