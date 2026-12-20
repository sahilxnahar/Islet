// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core;

namespace Islet.Modules.Camera;

/// <summary>The three things worth changing, and a sentence saying what the
/// module will never do.</summary>
internal sealed class CameraSettingsView : UserControl
{
    internal CameraSettingsView(CameraOptions options)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };

        panel.Children.Add(Switch(
            "Mirror the picture",
            "Flip it left to right, so it behaves like a mirror.",
            options.Mirror,
            on => { options.Mirror = on; options.Save(); }));

        panel.Children.Add(Switch(
            "Keep it above other windows",
            "The point of the preview is to glance at it while doing something else.",
            options.AlwaysOnTop,
            on => { options.AlwaysOnTop = on; options.Save(); }));

        var note = new TextBlock
        {
            Text = "The camera is opened only while the preview window is open, and " +
                   "released the moment it closes. Nothing is recorded, nothing is " +
                   "written to disk, and the microphone is never opened.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 0),
            Opacity = 0.75,
        };
        note.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        panel.Children.Add(note);

        Content = panel;
    }

    private static CheckBox Switch(string label, string help, bool value, Action<bool> set)
    {
        var box = new CheckBox
        {
            Content = label,
            IsChecked = value,
            Margin = new Thickness(0, 6, 0, 0),
        };

        // The label is the content here, so the name would be derived — but the
        // help text is the part that says what the switch actually costs, and a
        // screen reader gets it only if it is attached.
        AutomationProperties.SetName(box, label);
        AutomationProperties.SetHelpText(box, help);

        box.Checked += (_, _) => set(true);
        box.Unchecked += (_, _) => set(false);
        return box;
    }
}
