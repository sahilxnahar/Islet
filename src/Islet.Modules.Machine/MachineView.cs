// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Islet.Core;

namespace Islet.Modules.Machine;

/// <summary>
/// The page you send somebody to when they ask why they cannot set their fan speed.
///
/// It is not a benchmark and not a system-information dump. Everything on it is
/// here to answer one of two questions — what is this computer, and why is Islet not
/// offering me that — and anything that answers neither has been left out. There is
/// no score, no graph and no live reading that moves while you look at it, because a
/// page about what a machine *can* do should not be a page that changes while you
/// read it.
///
/// Three rules it keeps:
///
/// 1. Every verdict shows the probe that produced it. "Not supported" with no reason
///    is the thing this page exists to replace.
/// 2. Absent is grey, not red. A desktop with no battery is not a broken machine.
///    Red is kept for the one genuinely bad case: a reading that answers and lies.
/// 3. Nothing here raises a UAC prompt. Asking about the fans is what needs
///    administrator, and this page says so rather than asking on your behalf.
/// </summary>
internal sealed class MachineView : UserControl
{
    private readonly StackPanel _root = new() { Margin = new Thickness(0, 0, 0, 24) };

    internal MachineView()
    {
        if (Application.Current?.TryFindResource("ThinScrollBar") is Style thin)
        {
            Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = thin;
        }

        Content = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _root,
        };

        Load(again: false);
    }

    /// <summary>
    /// Reads the machine away from the UI thread, then draws.
    ///
    /// The first read of a session takes about half a second and used to happen
    /// before the page could be drawn, so clicking it looked like nothing had
    /// happened. A read that is already cached comes back within the short wait and
    /// is drawn at once, without a flash of "Checking".
    /// </summary>
    private async void Load(bool again)
    {
        try
        {
            var read = Task.Run(() => again ? Capabilities.Refresh() : Capabilities.Current);
            if (!read.Wait(TimeSpan.FromMilliseconds(15)) && !again) ShowChecking();
            Build(await read);
        }
        catch (Exception ex)
        {
            Log.Write($"machine: could not read this machine: {ex}");
            _root.Children.Clear();
            _root.Children.Add(Hint("Islet could not read this machine's hardware. The log says why."));
        }
    }

    private void ShowChecking()
    {
        var note = Hint("Checking what this machine has\u2026");
        AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Polite);
        _root.Children.Clear();
        _root.Children.Add(note);
    }

    private void Build(MachineCapabilities facts)
    {
        _root.Children.Clear();
        _root.Children.Add(Identity(facts));
        _root.Children.Add(Features(facts));
        _root.Children.Add(Displays(facts));
        _root.Children.Add(Graphics(facts));
        _root.Children.Add(PowerAndDrives(facts));
        _root.Children.Add(Wireless(facts));
        _root.Children.Add(Provenance(facts));
    }

    // ---- the cards ---------------------------------------------------------

    private Border Identity(MachineCapabilities facts)
    {
        var panel = new StackPanel();

        var title = new TextBlock
        {
            Text = facts.Firmware.ModelLine,
            Style = Find("Title"),
            TextWrapping = TextWrapping.Wrap,
        };

        var again = new Button
        {
            Content = "Check again",
            Style = Find("GhostButton"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(12, 0, 0, 0),
        };
        AutomationProperties.SetName(again, "Read this machine's hardware again");
        again.Click += (_, _) =>
        {
            again.IsEnabled = false;
            again.Content = "Checking\u2026";
            Load(again: true);
        };

        var head = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 2) };
        DockPanel.SetDock(again, Dock.Right);
        head.Children.Add(again);
        head.Children.Add(title);

        panel.Children.Add(head);
        panel.Children.Add(Hint(MachineWording.Subtitle(facts)));

        panel.Children.Add(new Separator { Margin = new Thickness(0, 14, 0, 14), Opacity = 0.3 });

        panel.Children.Add(Row("Board", facts.Firmware.BoardLine));
        panel.Children.Add(Row("Firmware", facts.Firmware.BiosLine));
        panel.Children.Add(Row("Windows", WindowsVersion.Describe()));
        panel.Children.Add(Row("Laptop or desktop", $"{Kind(facts.Chassis.Kind)} \u2014 {facts.Chassis.Evidence}"));

        return Card(panel);
    }

    private static string Kind(ChassisKind kind) => kind switch
    {
        ChassisKind.Laptop => "Laptop",
        ChassisKind.Desktop => "Desktop",
        _ => "Not established",
    };

    /// <summary>
    /// The list this page is really for: every feature in Islet that depends on
    /// hardware, and what this machine does about it.
    ///
    /// Sorted so the ones that do not work come first. On a machine where everything
    /// works this reads as a list of green rows nobody needs, and on a machine where
    /// something is missing the missing thing is the first thing on the screen,
    /// which is the only time anyone opens this page.
    /// </summary>
    private static Border Features(MachineCapabilities facts)
    {
        var verdicts = MachineQuestions.Verdicts(facts);

        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "WHAT WORKS ON THIS MACHINE", Style = Find("Heading") });
        panel.Children.Add(Hint(MachineWording.VerdictSummary(verdicts)));
        panel.Children.Add(new Separator { Margin = new Thickness(0, 12, 0, 14), Opacity = 0.3 });

        var ordered = new List<FeatureVerdict>(verdicts);
        ordered.Sort((a, b) => Rank(a.Finding.Level).CompareTo(Rank(b.Finding.Level)));

        foreach (var verdict in ordered) panel.Children.Add(FeatureRow(verdict));

        return Card(panel);
    }

    /// <summary>Trouble first, then things to do something about, then what works.</summary>
    private static int Rank(Support level) => level switch
    {
        Support.Unreliable => 0,
        Support.Absent => 1,
        Support.NeedsAdministrator => 2,
        Support.Unknown => 3,
        _ => 4,
    };

    private static StackPanel FeatureRow(FeatureVerdict verdict)
    {
        var name = new TextBlock
        {
            Text = verdict.Name,
            Style = Find("SubHeading"),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var pill = Pill(verdict.Finding);

        var line = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(pill, Dock.Right);
        line.Children.Add(pill);
        line.Children.Add(name);

        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 18) };
        panel.Children.Add(line);
        panel.Children.Add(Hint(verdict.Finding.Detail));
        panel.Children.Add(Faint($"{verdict.ModuleId} \u00b7 needs {verdict.Needs} \u00b7 asked by {verdict.Finding.Probe}"));

        // One row, read as one thing: a screen reader should not have to assemble
        // the name, the verdict and the reason from three separate stops.
        AutomationProperties.SetName(panel,
            $"{verdict.Name}. {verdict.Finding.Headline}. {verdict.Finding.Detail}");

        return panel;
    }

    private static Border Displays(MachineCapabilities facts)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "DISPLAYS", Style = Find("Heading") });

        if (facts.Screens.Count == 0)
        {
            panel.Children.Add(Hint("No display was enumerated, which should not happen on a running desktop."));
        }
        else
        {
            var number = 1;
            foreach (var screen in facts.Screens)
            {
                panel.Children.Add(Row($"Screen {number++}", MachineWording.Display(screen)));
            }
        }

        panel.Children.Add(Gap());
        panel.Children.Add(Answer(facts, MachineQuestion.SecondDisplay, "A second screen"));
        panel.Children.Add(Answer(facts, MachineQuestion.AdjustableBrightness, "Backlight control"));

        return Card(panel);
    }

    private static Border Graphics(MachineCapabilities facts)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "GRAPHICS", Style = Find("Heading") });

        if (facts.Adapters.Count == 0)
        {
            panel.Children.Add(Hint("No display adapter was found in the registry."));
        }
        else
        {
            foreach (var adapter in facts.Adapters)
            {
                panel.Children.Add(Row(MachineWording.AdapterKind(adapter.Class), adapter.Name));
            }
        }

        panel.Children.Add(Gap());
        panel.Children.Add(Answer(facts, MachineQuestion.DiscreteGpu, "A separate graphics card"));
        panel.Children.Add(Answer(facts, MachineQuestion.GpuTemperature, "GPU temperature"));

        return Card(panel);
    }

    private static Border PowerAndDrives(MachineCapabilities facts)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "POWER, MEMORY AND STORAGE", Style = Find("Heading") });

        panel.Children.Add(Row("Battery", MachineWording.Battery(facts.Battery, facts.Chassis)));
        panel.Children.Add(Row("Memory", MachineWording.Memory(facts.Processor.MemoryTotalBytes)));
        panel.Children.Add(Row("Processor",
            $"{FirmwareIdentity.Clean(facts.Processor.Name) ?? "Not reported"} \u2014 " +
            MachineQuestions.DescribeCores(facts.Processor.LogicalCores, facts.Processor.PhysicalCores)));

        if (facts.Drives.Count == 0)
        {
            panel.Children.Add(Row("Drives", "No fixed drive answered."));
        }
        else
        {
            foreach (var drive in facts.Drives)
            {
                var label = string.IsNullOrEmpty(drive.Drive) ? "Drive" : drive.Drive;
                panel.Children.Add(Row(label, MachineWording.Drive(drive)));
            }
        }

        panel.Children.Add(Gap());
        panel.Children.Add(Hint(
            "Memory is what Windows can hand out, which is a little under what is fitted: the firmware keeps the rest."));

        return Card(panel);
    }

    private static Border Wireless(MachineCapabilities facts)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "BLUETOOTH, ACCESSORIES AND NETWORK", Style = Find("Heading") });

        panel.Children.Add(Answer(facts, MachineQuestion.BluetoothRadio, "A Bluetooth radio"));
        panel.Children.Add(Answer(facts, MachineQuestion.BluetoothAudio, "Paired Bluetooth audio"));
        panel.Children.Add(Answer(facts, MachineQuestion.AccessoryBattery, "Accessory battery levels"));
        panel.Children.Add(Answer(facts, MachineQuestion.Network, "A network adapter that is up"));

        panel.Children.Add(Gap());
        panel.Children.Add(Hint(
            "Only classic Bluetooth pairings are counted. A device that has only ever paired over Bluetooth LE does " +
            "not appear in this list, which is a real gap and the Bluetooth module's README explains it."));

        return Card(panel);
    }

    private static Border Provenance(MachineCapabilities facts)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "WHERE THESE ANSWERS COME FROM", Style = Find("Heading") });

        panel.Children.Add(Hint(
            "Nothing on this page is a guess about what a machine of this model usually has. Every line names the " +
            "call that produced it, and a question nobody could answer says so rather than being drawn as a no."));
        panel.Children.Add(Hint(
            "The readings are taken once and kept, because a board does not become a different board while you " +
            "read about it. Plug a monitor in or dock the machine and press Check again."));
        panel.Children.Add(Hint(
            "Fan readings are the one thing that needs administrator, and this page will not ask for it. " +
            "The switch that does is in the island's settings, and it may come back saying this board has no fan interface at all."));

        panel.Children.Add(Gap());
        panel.Children.Add(Faint(MachineWording.TakenAt(facts.TakenUtc)));

        return Card(panel);
    }

    // ---- small pieces ------------------------------------------------------

    /// <summary>A question from the capability service, as a labelled row with its verdict.</summary>
    private static StackPanel Answer(MachineCapabilities facts, MachineQuestion question, string label)
    {
        var finding = facts.Answer(question);

        var name = new TextBlock
        {
            Text = label,
            Style = Find("SubHeading"),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var pill = Pill(finding);
        var line = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(pill, Dock.Right);
        line.Children.Add(pill);
        line.Children.Add(name);

        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        panel.Children.Add(line);
        panel.Children.Add(Hint(finding.Detail));

        AutomationProperties.SetName(panel, $"{label}. {finding.Headline}. {finding.Detail}");
        return panel;
    }

    private static Border Pill(Finding finding)
    {
        var key = MachineWording.BrushKey(finding.Level);

        var text = new TextBlock
        {
            Text = finding.Headline,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, key);

        var pill = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(9, 2, 9, 3),
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = text,
        };
        pill.SetResourceReference(Border.BorderBrushProperty, key);

        return pill;
    }

    private static Grid Row(string label, string value)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var name = new TextBlock
        {
            Text = label,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Top,
        };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Muted");

        var content = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap };
        content.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        Grid.SetColumn(content, 1);

        grid.Children.Add(name);
        grid.Children.Add(content);

        // Label and value are one fact, not two. Without this a screen reader reads
        // "Board" and "8BB2 (HP), version 63.43" as unrelated neighbours.
        AutomationProperties.SetName(grid, $"{label}: {value}");
        return grid;
    }

    private static Border Gap() => new() { Height = 10 };

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        Style = Find("Hint"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 3, 0, 0),
    };

    private static TextBlock Faint(string text)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
        };
        block.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
        return block;
    }

    private static Border Card(UIElement child) => new()
    {
        Style = Find("Card"),
        Child = child,
    };

    private static Style? Find(string key) => Application.Current?.TryFindResource(key) as Style;
}
