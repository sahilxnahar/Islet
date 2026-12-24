// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Islet.Core;

namespace Islet.Modules.Capture;

/// <summary>The app's own look, for windows built in code. Without the app running, WPF's.</summary>
internal static class Look
{
    internal static Style? Find(string key) => Application.Current?.TryFindResource(key) as Style;

    internal static void Dress(Window window)
    {
        window.FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        window.FontSize = TypeScale.Body;
        window.UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(window, TextFormattingMode.Display);
        window.SetResourceReference(Control.BackgroundProperty, "Bg");
        window.SetResourceReference(TextElement.ForegroundProperty, "InkSoft");
    }

    /// <summary>A panel that floats over whatever is on the screen.</summary>
    internal static Border Panel(UIElement child)
    {
        var panel = new Border
        {
            Child = child,
            Padding = new Thickness(Space.Md),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
        };
        panel.SetResourceReference(Border.BackgroundProperty, "Bg");
        panel.SetResourceReference(Border.BorderBrushProperty, "LineHi");
        panel.SetResourceReference(TextElement.ForegroundProperty, "InkSoft");
        return panel;
    }

    internal static Button Button(string label, Action click, string? spoken = null, bool primary = false)
    {
        var button = new Button
        {
            Content = label,
            Padding = new Thickness(Space.Md, 6, Space.Md, 6),
            VerticalAlignment = VerticalAlignment.Center,
        };

        if (primary && Find("PrimaryButton") is { } style) button.Style = style;
        AutomationProperties.SetName(button, spoken ?? label);
        button.Click += (_, _) => click();
        return button;
    }

    internal static TextBlock Text(string text, string ink = "InkSoft", double size = TypeScale.Body)
    {
        var block = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
        block.SetResourceReference(TextBlock.ForegroundProperty, ink);
        return block;
    }

    /// <summary>Said aloud whenever it changes.</summary>
    internal static TextBlock Spoken(string text, string ink = "InkSoft", double size = TypeScale.Body)
    {
        var block = Text(text, ink, size);
        AutomationProperties.SetLiveSetting(block, AutomationLiveSetting.Polite);
        return block;
    }

    internal static void Say(TextBlock block, string text)
    {
        if (block.Text == text) return;
        block.Text = text;

        if (System.Windows.Automation.Peers.AutomationPeer.ListenerExists(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged))
        {
            System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(block)?
                .RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
        }
    }
}
