// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Islet.Core;

namespace Islet.App;

/// <summary>
/// One page per module: what it is, whether it is on, and its own settings beneath.
///
/// Built in code rather than XAML because every one of these pages is the same page
/// with a different module in it, and the only part that varies is a view the module
/// hands over.
/// </summary>
public sealed class ModulePage : UserControl
{
    private readonly Settings _settings;
    private readonly ModuleHost _host;
    private readonly IModule _module;
    private readonly TextBlock _state;

    public ModulePage(Settings settings, ModuleHost host, IModule module)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(module);
        _settings = settings;
        _host = host;
        _module = module;

        var stack = new StackPanel();

        // The header: the switch that matters, and what it is currently doing.
        var header = new Border
        {
            Style = (Style)Application.Current.FindResource("Card"),
            Padding = new Thickness(16, 16, 16, 16),
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        left.Children.Add(new TextBlock
        {
            Text = module.IsAvailable ? "Enabled" : "Not available",
            Style = (Style)Application.Current.FindResource("SubHeading"),
        });
        _state = new TextBlock { Style = (Style)Application.Current.FindResource("Hint") };
        left.Children.Add(_state);

        var toggle = new CheckBox
        {
            Style = (Style)Application.Current.FindResource("Switch"),
            IsChecked = host.IsRunning(module.Id),
            IsEnabled = module.IsAvailable,
            VerticalAlignment = VerticalAlignment.Center,
        };
        // Without this the switch is the only thing on the page a screen reader
        // cannot announce — it is a CheckBox with no content, because the label
        // beside it is a separate TextBlock, so there is nothing to derive a
        // name from. It reads as "checkbox, on", with no clue what is on. Naming
        // it after the module fixes the same control on all twenty-three pages.
        AutomationProperties.SetName(toggle, $"Turn {module.Name} on or off");
        AutomationProperties.SetHelpText(toggle, module.Description);
        toggle.Checked += (_, _) => Set(on: true);
        toggle.Unchecked += (_, _) => Set(on: false);

        Grid.SetColumn(toggle, 1);
        grid.Children.Add(left);
        grid.Children.Add(toggle);
        header.Child = grid;
        stack.Children.Add(header);

        // Whatever the module itself wants to show. A module with nothing to
        // configure says so, rather than leaving the page looking half-loaded.
        if (module is IConfigurableModule configurable)
        {
            if (configurable.CreateSettingsView() is UIElement view)
                stack.Children.Add(view);
        }
        else
        {
            stack.Children.Add(new TextBlock
            {
                Text = "This one has nothing to set up — it either runs or it doesn't.",
                Style = (Style)Application.Current.FindResource("Hint"),
                Margin = new Thickness(2, 4, 0, 0),
            });
        }

        Content = new ScrollViewer
        {
            Focusable = false,
            Content = stack,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 12, 0),
        };

        UpdateState();
    }

    private void Set(bool on)
    {
        if (on) _host.Start(_module); else _host.Stop(_module);
        _settings.SetModuleEnabled(_module.Id, on);
        _settings.Save();
        UpdateState();
    }

    private void UpdateState()
    {
        if (!_module.IsAvailable)
        {
            _state.Text = _module.UnavailableReason ?? "This machine cannot run it.";
            _state.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
            return;
        }

        var state = _host.StateOf(_module.Id);
        _state.Text = state switch
        {
            ModuleState.Running => "Running now.",
            ModuleState.Failed => "It failed to start — the log says why.",
            _ => "Switched off.",
        };
        _state.SetResourceReference(TextBlock.ForegroundProperty,
            state == ModuleState.Failed ? "Bad" : "Faint");
    }
}
