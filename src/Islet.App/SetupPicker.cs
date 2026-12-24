// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core;
using Islet.Shared;

namespace Islet.App;

/// <summary>
/// The setups as a row of choices, with exactly what the chosen one would switch on.
///
/// On the Features page and in the welcome window. Choosing one changes nothing: it only
/// shows the list. On the Features page a button under the list does it; in the welcome
/// window it is done when Islet starts.
/// </summary>
internal sealed class SetupPicker : StackPanel
{
    private readonly Settings _settings;
    private readonly IReadOnlyList<IModule> _modules;
    private readonly TextBlock _for = Line("InkSoft");
    private readonly TextBlock _willSwitchOn = Line("Ink");
    private readonly TextBlock _alreadyOn = Line("Faint");
    private readonly TextBlock _cannotRun = Line("Faint");

    /// <param name="without">A first choice that means none of them, chosen to begin with.</param>
    internal SetupPicker(Settings settings, IReadOnlyList<IModule> modules, string? without = null)
    {
        _settings = settings;
        _modules = modules;

        var choices = new WrapPanel { Margin = new Thickness(-3, 0, 0, 0) };
        AutomationProperties.SetName(choices, Tr("Setups"));

        // Two pickers can be alive at once, and a shared name would let one clear the other.
        var group = "setup-" + Guid.NewGuid().ToString("N");
        if (without is not null) choices.Children.Add(Choice(without, null, group, chosen: true));
        foreach (var setup in Setups.All) choices.Children.Add(Choice(setup.Name, setup, group, chosen: false));

        Children.Add(choices);
        Children.Add(_for);
        Children.Add(_willSwitchOn);
        Children.Add(_alreadyOn);
        Children.Add(_cannotRun);
        AutomationProperties.SetLiveSetting(_willSwitchOn, AutomationLiveSetting.Polite);
        Refresh();
    }

    /// <summary>The setup being looked at, and what it would do; null while there is none.</summary>
    internal SetupPlan? Plan { get; private set; }

    internal event Action? Changed;

    private Setup? _chosen;

    private RadioButton Choice(string name, Setup? setup, string group, bool chosen)
    {
        var button = new RadioButton
        {
            Content = name,
            GroupName = group,
            IsChecked = chosen,
            Style = Look.Find("Choice"),
        };
        if (setup is not null) AutomationProperties.SetHelpText(button, setup.For);
        button.Checked += (_, _) =>
        {
            _chosen = setup;
            Refresh();
            Look.Announce(_willSwitchOn, AutomationLiveSetting.Polite);
        };
        return button;
    }

    /// <summary>Works the plan out again, after something was switched here or elsewhere.</summary>
    internal void Refresh()
    {
        Plan = _chosen is null ? null : Setups.Plan(_chosen, _settings, _modules);

        Say(_for, Plan?.Setup.For);
        Say(_willSwitchOn, Plan switch
        {
            null => null,
            { WillSwitchOn.Count: 0 } => Tr("Everything in it is on already."),
            _ => Tr($"Will switch on: {SetupPlan.Names(Plan.WillSwitchOn)}."),
        });
        Say(_alreadyOn, Plan is { AlreadyOn.Count: > 0, WillSwitchOn.Count: > 0 }
            ? Tr($"Already on: {SetupPlan.Names(Plan.AlreadyOn)}.") : null);
        Say(_cannotRun, Plan is { CannotRun.Count: > 0 }
            ? Tr($"Not on this computer: {SetupPlan.Names(Plan.CannotRun)}.") : null);
        Changed?.Invoke();
    }

    private static void Say(TextBlock line, string? text)
    {
        line.Text = text ?? "";
        line.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private static TextBlock Line(string ink)
    {
        var line = Look.Text("", ink);
        line.Margin = new Thickness(0, 8, 0, 0);
        line.MaxWidth = 760;
        line.HorizontalAlignment = HorizontalAlignment.Left;
        return line;
    }
}
