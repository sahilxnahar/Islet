// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.Palette.Search;

namespace Islet.Modules.Palette.Plugins;

/// <summary>
/// The plug-ins on the palette's page: what is in the folder, what each would run, and the
/// one place where any of them is turned on.
///
/// Whatever a plug-in says about itself is shown as something it says, in quotes. Its
/// description may well be "checked by Islet and safe".
/// </summary>
internal sealed partial class PluginsView : UserControl
{
    private const int NamesShown = 12;

    private PluginSet? _plugins;
    private IReadOnlyList<FoundPlugin> _found = [];
    private int _looks;

    /// <summary>The folder of the one being looked at, which has its question open.</summary>
    private string? _open;

    public PluginsView()
    {
        InitializeComponent();
        OnBox.Checked += (_, _) => Switch(true);
        OnBox.Unchecked += (_, _) => Switch(false);
        AgainButton.Click += (_, _) => Look();
        FolderButton.Click += (_, _) => OpenFolder();
    }

    /// <summary>Set until the page shows what is in the folder now.</summary>
    internal bool IsLooking { get; private set; }

    public void Show(PluginSet plugins)
    {
        var on = plugins.IsOn;
        OnBox.IsChecked = on;

        // After the box, which would otherwise save what it has just been shown.
        _plugins = plugins;
        Rest.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on) Look();
    }

    private void Switch(bool on)
    {
        if (_plugins is null) return;

        var saved = _plugins.Switch(on);
        Rest.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        (_open, _found) = (null, []);
        Found.Children.Clear();
        if (on) Look();
        if (!saved) Status.Text = "That could not be saved.";
    }

    private void OpenFolder()
    {
        if (_plugins is null) return;

        try
        {
            Directory.CreateDirectory(_plugins.Folder);
            Opening.Start(new ProcessStartInfo(_plugins.Folder) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Write($"Palette: the plug-ins folder could not be opened ({ex.GetType().Name})");
            Status.Text = "The folder could not be opened.";
        }
    }

    /// <summary>Not on this thread: everything in every one of them is read.</summary>
    private void Look(string? focus = null)
    {
        if (_plugins is not { } plugins) return;

        var look = ++_looks;
        IsLooking = true;
        if (_found.Count == 0) Status.Text = "Looking through the folder…";

        Task.Run(() =>
        {
            IReadOnlyList<FoundPlugin>? found = null;
            try
            {
                found = plugins.Look();
            }
            catch (Exception ex)
            {
                Log.Write($"Palette: the plug-ins folder could not be read ({ex.GetType().Name})");
            }

            Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
            {
                if (look != _looks) return;

                IsLooking = false;
                _found = found ?? [];
                Status.Text = found is null ? "The folder could not be read." : Counted(found);
                Draw(focus);
            });
        });
    }

    private static string Counted(IReadOnlyList<FoundPlugin> found)
    {
        if (found.Count == 0) return "There are none in the folder. A plug-in is a folder of its own: put it there, then look again.";

        var on = found.Count(plugin => plugin.IsOn);
        return $"{found.Count} in the folder, {(on == 0 ? "none" : on.ToString(CultureInfo.CurrentCulture))} on.";
    }

    // ---- drawing ----

    private void Draw(string? focus = null)
    {
        Found.Children.Clear();
        foreach (var plugin in _found) Found.Children.Add(Card(plugin, focus));
    }

    private Border Card(FoundPlugin plugin, string? focus)
    {
        var name = plugin.Manifest?.Name ?? PlainText.Line(plugin.Folder, 60);
        var lines = new StackPanel();

        var top = new DockPanel();
        var state = Say(
            plugin.Problem is not null ? (plugin.IsOn ? "On, but cannot be read" : "Cannot be used") : plugin.IsOn ? "On" : plugin.WasChanged ? "Changed, so it is off" : "Off",
            plugin.Problem is not null || (plugin.WasChanged && !plugin.IsOn) ? "Warn" : plugin.IsOn ? "Accent" : "Muted", "TypeCaption");
        state.Margin = new Thickness(16, 0, 0, 0);
        state.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(state, Dock.Right);
        top.Children.Add(state);
        var title = Say(name, "Ink");
        title.FontWeight = FontWeights.SemiBold;
        top.Children.Add(title);
        lines.Children.Add(top);

        if (plugin.Manifest is { } manifest)
        {
            lines.Children.Add(Hint($"Says it is by {manifest.Author}. In the folder \"{PlainText.Line(plugin.Folder, 60)}\"."));
            lines.Children.Add(Hint($"It says: \"{manifest.Description}\""));
            foreach (var command in manifest.Commands)
                lines.Children.Add(Hint($"{command.Keyword}:  {command.Title}{(command.Description.Length == 0 ? string.Empty : " · " + command.Description)}"));
        }

        if (plugin.Problem is { } problem) lines.Children.Add(Hint(problem));
        else if (plugin.WasChanged && !plugin.IsOn)
            lines.Children.Add(Hint("Its files are not the ones you looked at when you turned it on. If you did not change or replace them yourself, leave it off."));

        if (plugin.IsOn)
        {
            lines.Children.Add(Button("Turn it off", $"Turn it off: {name}", focus == plugin.Folder, () =>
            {
                _plugins!.TurnOff(plugin.Folder);
                Look(plugin.Folder);
            }));
        }
        else if (plugin.Manifest is not null)
        {
            if (_open == plugin.Folder) lines.Children.Add(Question(plugin, name));
            else
            {
                lines.Children.Add(Button("Look at it, to turn it on…", $"Look at it, to turn it on: {name}", focus == plugin.Folder, () =>
                {
                    _open = plugin.Folder;
                    Draw(plugin.Folder);
                }));
            }
        }

        var card = new Border { Child = lines, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), Padding = new Thickness(16), Margin = new Thickness(0, 12, 0, 0) };
        card.SetResourceReference(Border.BackgroundProperty, "Bg");
        card.SetResourceReference(Border.BorderBrushProperty, "Line");
        return card;
    }

    /// <summary>What has to be read before there is a button that turns it on.</summary>
    private StackPanel Question(FoundPlugin plugin, string name)
    {
        var lines = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };

        lines.Children.Add(Heading("This is what will run"));
        var command = new TextBox
        {
            Text = plugin.CommandLine,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"),
            Padding = new Thickness(12, 8, 12, 8),
            BorderThickness = new Thickness(1),
        };
        command.SetResourceReference(BackgroundProperty, "Surface");
        command.SetResourceReference(ForegroundProperty, "Ink");
        command.SetResourceReference(BorderBrushProperty, "LineHi");
        command.SetResourceReference(FontSizeProperty, "TypeCaption");
        AutomationProperties.SetName(command, "What will run");
        lines.Children.Add(command);

        lines.Children.Add(Heading(plugin.Files.Count == 1 ? "Its one file" : $"Its {plugin.Files.Count} files, {Size(plugin.Size)}"));
        var more = plugin.Files.Count - NamesShown;
        lines.Children.Add(Hint(
            string.Join("   ", plugin.Files.Take(NamesShown).Select(file => PlainText.Line(file, 80))) + (more > 0 ? $"   and {more} more" : string.Empty)));

        lines.Children.Add(Heading("Before you turn it on"));
        var warning = Say(
            "This is a program somebody else wrote, and Islet cannot tell what it does. Once it is on, it can do anything you can do on this computer: "
            + "read, change and delete your files, see what you copy, and send any of it over the internet. Turn it on only if you trust whoever you got it from.",
            "Warn");
        lines.Children.Add(warning);
        lines.Children.Add(Hint(
            $"It runs when you type {string.Join(" or ", plugin.Manifest!.Commands.Select(c => c.Keyword + ":"))} in the palette, and Islet hands it only what you type after that. "
            + "If any of its files changes, it is switched off until you look at it again."));

        var trouble = Say(string.Empty, "Warn", "TypeCaption");
        trouble.Margin = new Thickness(0, 8, 0, 0);
        trouble.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(trouble, AutomationLiveSetting.Assertive);

        var buttons = new WrapPanel();
        buttons.Children.Add(Button("Leave it off", $"Leave it off: {name}", focus: true, () =>
        {
            _open = null;
            Draw(plugin.Folder);
        }));

        Button? on = null;
        on = Button("Turn it on", $"Turn it on: {name}. It can do anything you can", focus: false, () => TurnOn(plugin, on!, trouble));
        buttons.Children.Add(on);

        lines.Children.Add(buttons);
        lines.Children.Add(trouble);
        return lines;
    }

    /// <summary>What was shown, by its fingerprint. All of it is read once more first.</summary>
    private void TurnOn(FoundPlugin plugin, Button button, TextBlock trouble)
    {
        button.IsEnabled = false;
        IsLooking = true;

        Task.Run(() =>
        {
            string? problem;
            try
            {
                problem = _plugins!.TurnOn(plugin);
            }
            catch (Exception ex)
            {
                Log.Write($"Palette: a plug-in could not be turned on ({ex.GetType().Name})");
                problem = "It could not be turned on.";
            }

            Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
            {
                IsLooking = false;
                if (problem is null)
                {
                    _open = null;
                    Look(plugin.Folder);
                    return;
                }

                trouble.Text = problem;
                trouble.Visibility = Visibility.Visible;
            });
        });
    }

    private static string Size(long bytes) => bytes < 1024 * 1024
        ? string.Create(CultureInfo.CurrentCulture, $"{Math.Max(1, bytes / 1024)} KB")
        : string.Create(CultureInfo.CurrentCulture, $"{bytes / (1024.0 * 1024):0.#} MB");

    private static TextBlock Say(string text, string colour, string size = "TypeBody")
    {
        var line = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        line.SetResourceReference(TextBlock.ForegroundProperty, colour);
        line.SetResourceReference(TextBlock.FontSizeProperty, size);
        return line;
    }

    private static TextBlock Heading(string text)
    {
        var heading = Say(text, "Muted", "TypeCaption");
        heading.FontWeight = FontWeights.SemiBold;
        heading.Margin = new Thickness(0, 16, 0, 8);
        return heading;
    }

    private static TextBlock Hint(string text)
    {
        var hint = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        hint.SetResourceReference(StyleProperty, "Hint");
        return hint;
    }

    private static Button Button(string text, string spoken, bool focus, Action pressed)
    {
        var button = new Button
        {
            Content = text,
            Padding = new Thickness(16, 8, 16, 8),
            Margin = new Thickness(0, 12, 8, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            Cursor = System.Windows.Input.Cursors.Hand,
            BorderThickness = new Thickness(0),
        };
        button.SetResourceReference(BackgroundProperty, "Filled");
        button.SetResourceReference(ForegroundProperty, "InkSoft");
        AutomationProperties.SetName(button, spoken);
        button.Click += (_, _) => pressed();

        // The list is drawn anew each time, and whoever is using the keyboard stays where they were.
        if (focus) button.Loaded += (_, _) => button.Focus();
        return button;
    }
}
