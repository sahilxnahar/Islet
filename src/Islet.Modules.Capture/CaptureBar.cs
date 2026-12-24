// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Islet.Core;

namespace Islet.Modules.Capture;

/// <summary>What the bar can ask for that is not drawing.</summary>
internal interface ICaptureActions
{
    PictureFormat Format { get; set; }

    void Copy();

    void Save();

    void Leave();
}

/// <summary>The bar beside a chosen area: what to draw, and what to do with the picture.</summary>
internal sealed class CaptureBar : ContentControl
{
    private static readonly (MarkKind Kind, string Label, string Spoken)[] Tools =
    [
        (MarkKind.None, "Move", "Move or resize the area"),
        (MarkKind.Arrow, "Arrow", "Draw an arrow"),
        (MarkKind.Line, "Line", "Draw a line"),
        (MarkKind.Box, "Box", "Draw a box"),
        (MarkKind.Text, "Text", "Write text"),
        (MarkKind.Step, "Step", "Place a numbered step"),
        (MarkKind.Hide, "Hide", "Hide part of the picture for good"),
    ];

    private static readonly (string Name, Color Colour)[] Colours =
    [
        ("Red", Color.FromRgb(0xE5, 0x1C, 0x23)),
        ("Orange", Color.FromRgb(0xFF, 0x98, 0x00)),
        ("Yellow", Color.FromRgb(0xFF, 0xEB, 0x3B)),
        ("Green", Color.FromRgb(0x2E, 0xA0, 0x43)),
        ("Blue", Color.FromRgb(0x1E, 0x88, 0xE5)),
        ("White", Colors.White),
        ("Black", Colors.Black),
    ];

    private static readonly string[] Thicknesses = ["Thin", "Medium", "Thick"];

    private readonly CaptureSession _session;
    private readonly TextBlock _status;
    private readonly Button _undo;
    private string? _message;

    internal CaptureBar(CaptureSession session, ICaptureActions actions)
    {
        _session = session;
        Focusable = false;

        var first = new WrapPanel();
        foreach (var (kind, label, spoken) in Tools)
        {
            var tool = new RadioButton
            {
                Content = label,
                GroupName = "Capture tools",
                IsChecked = session.Drawing.Kind == kind,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, Space.Xs, 0),
            };
            if (Look.Find("Segment") is { } style) tool.Style = style;
            AutomationProperties.SetName(tool, spoken);
            tool.ToolTip = kind == MarkKind.Hide ? "Paints over it. What was there is not in the picture that is copied or saved." : null;
            tool.Checked += (_, _) =>
            {
                session.Drawing.Kind = kind;
                session.Redraw();
            };
            first.Children.Add(tool);
        }

        var colour = new ComboBox { Width = 120, Margin = new Thickness(Space.Sm, 0, 0, 0) };
        AutomationProperties.SetName(colour, "Colour to draw in");
        foreach (var (name, value) in Colours)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new Rectangle
            {
                Width = 14,
                Height = 14,
                Fill = new SolidColorBrush(value),
                Stroke = Brushes.Gray,
                StrokeThickness = 1,
                Margin = new Thickness(0, 0, Space.Sm, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
            row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });

            var item = new ComboBoxItem { Content = row, Tag = value };
            AutomationProperties.SetName(item, name);
            colour.Items.Add(item);
            if (value == session.Drawing.Colour) colour.SelectedItem = item;
        }

        colour.SelectionChanged += (_, _) =>
        {
            if (colour.SelectedItem is ComboBoxItem { Tag: Color chosen }) session.Drawing.Colour = chosen;
        };
        first.Children.Add(colour);

        var weight = new ComboBox { Width = 100, Margin = new Thickness(Space.Sm, 0, 0, 0) };
        AutomationProperties.SetName(weight, "How thick lines are and how large text is");
        foreach (var name in Thicknesses) weight.Items.Add(name);
        weight.SelectedIndex = Array.IndexOf(Drawing.Weights, session.Drawing.Weight);
        weight.SelectionChanged += (_, _) => session.Drawing.Weight = Drawing.Weights[Math.Max(0, weight.SelectedIndex)];
        first.Children.Add(weight);

        _undo = Look.Button("Undo", () =>
        {
            session.Drawing.Undo();
            session.Redraw();
        }, "Undo the last thing drawn");
        _undo.Margin = new Thickness(Space.Sm, 0, 0, 0);
        first.Children.Add(_undo);

        _status = Look.Spoken(string.Empty, "Muted", TypeScale.Caption);
        _status.VerticalAlignment = VerticalAlignment.Center;
        _status.MaxWidth = 420;

        var second = new DockPanel { Margin = new Thickness(0, Space.Sm, 0, 0) };
        var ends = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(ends, Dock.Right);

        var format = new ComboBox { Width = 90 };
        AutomationProperties.SetName(format, "Save as");
        format.Items.Add("PNG");
        format.Items.Add("JPEG");
        format.SelectedIndex = (int)actions.Format;
        format.SelectionChanged += (_, _) => actions.Format = (PictureFormat)Math.Max(0, format.SelectedIndex);
        ends.Children.Add(format);

        foreach (var button in (Button[])
                 [
                     Look.Button("Save", actions.Save, "Save the picture"),
                     Look.Button("Copy", actions.Copy, "Copy the picture", primary: true),
                     Look.Button("Close", actions.Leave, "Close without keeping the picture"),
                 ])
        {
            button.Margin = new Thickness(Space.Sm, 0, 0, 0);
            ends.Children.Add(button);
        }

        second.Children.Add(ends);
        second.Children.Add(_status);

        var both = new StackPanel();
        both.Children.Add(first);
        both.Children.Add(second);
        Content = Look.Panel(both);
        Refresh();
    }

    /// <summary>Something to say in place of the size, until the area changes.</summary>
    internal void Say(string message)
    {
        _message = message;
        Refresh();
    }

    internal void Refresh()
    {
        _undo.IsEnabled = _session.Drawing.Marks.Count > 0;
        Look.Say(_status, _message ?? WindowBoxes.Warning(_session.Windows, _session.Area) ?? OverlaySurface.Size(_session.Area));
        _message = null;
    }
}
