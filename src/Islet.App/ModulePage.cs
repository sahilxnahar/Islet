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
    private readonly CheckBox _switch;
    private readonly ContentControl _body = new() { Focusable = false };
    private bool _following;

    /// <summary>How wide a page of settings gets, however wide the window is.</summary>
    internal const double Widest = 880;

    /// <summary>
    /// A page that fills the window up to <paramref name="widest"/>, from the left. In a
    /// column, because an element aligned to the left is only as wide as what is in it, and
    /// one with a greatest width of its own is put in the middle.
    /// </summary>
    internal static Grid Column(UIElement page, double widest)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = widest });
        grid.Children.Add(page);
        return grid;
    }

    public ModulePage(Settings settings, ModuleHost host, IModule module)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(module);
        _settings = settings;
        _host = host;
        _module = module;

        // A settings page is read down one edge, and the switches at the end of its rows
        // have to stay near the words they belong to when the window is maximised.
        var stack = new StackPanel();
        SettingRows.Use(stack);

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
        _switch = toggle;

        Grid.SetColumn(toggle, 1);
        grid.Children.Add(left);
        grid.Children.Add(toggle);
        header.Child = grid;
        stack.Children.Add(header);

        stack.Children.Add(_body);
        ShowModule();

        Content = new ScrollViewer
        {
            Focusable = false,
            Content = Column(stack, Widest),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 12, 0),
        };

        UpdateState();

        Loaded += (_, _) =>
        {
            host.StateChanged -= OnStateChanged;
            host.StateChanged += OnStateChanged;

            // It may have been switched from the tray while this page was put away.
            if (_shownAs != host.StateOf(module.Id)) Follow();
        };
        Unloaded += (_, _) => host.StateChanged -= OnStateChanged;
    }

    /// <summary>What the module was doing when its settings were last put on the page.</summary>
    private ModuleState _shownAs;

    /// <summary>
    /// Whatever the module itself wants to show. A module with nothing to configure says
    /// so, rather than leaving the page looking half-loaded.
    /// </summary>
    private void ShowModule()
    {
        _shownAs = _host.StateOf(_module.Id);
        _body.Content = _module is IConfigurableModule configurable
            ? configurable.CreateSettingsView() as UIElement
            : new TextBlock
            {
                Text = "This one has nothing to set up — it either runs or it doesn't.",
                Style = (Style)Application.Current.FindResource("Hint"),
                Margin = new Thickness(2, 4, 0, 0),
            };
        SettingRows.StyleSliders(_body);
    }

    /// <summary>
    /// The module was switched, here or from the tray, the palette or battery mode.
    ///
    /// Not at once: when Islet closes, every module stops in turn, and there is no use in
    /// building a page for each. Work left for the dispatcher is not reached then.
    /// </summary>
    private void OnStateChanged(IModule module)
    {
        if (ReferenceEquals(module, _module)) Dispatcher.BeginInvoke(Follow);
    }

    /// <summary>
    /// Builds the settings again. Starting a module reads its settings from disk into a new
    /// object, and the page was still holding the one from before: anything changed after
    /// switching a module on from its own page went to an object nobody was using.
    /// </summary>
    private void Follow()
    {
        _following = true;
        _switch.IsChecked = _host.StateOf(_module.Id) is ModuleState.Running or ModuleState.Failed;
        _following = false;

        ShowModule();
        UpdateState();
    }

    private void Set(bool on)
    {
        if (_following) return;

        Turn(_settings, _host, _module, on);
        UpdateState();
    }

    /// <summary>What every switch for a module does, here and on the Features page.</summary>
    internal static void Turn(Settings settings, ModuleHost host, IModule module, bool on)
    {
        if (on) host.Start(module); else host.Stop(module);
        settings.SetModuleEnabled(module.Id, on);
        settings.Save();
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
