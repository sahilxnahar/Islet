// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Presenter;

/// <summary>The page. Whatever is chosen on it is saved and in force at once.</summary>
internal sealed class PresenterSettingsView : UserControl
{
    private readonly PresenterModule _module;
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, Space.Md, 0, 0) };
    private readonly TextBlock _state = Look.Hint("");

    internal PresenterSettingsView(PresenterModule module)
    {
        _module = module;
        var options = module.Options;
        var page = new StackPanel();
        Content = page;

        var start = Look.Card(page, Tr("START"));
        start.Children.Add(Look.Hint(Tr(
            "For lessons, calls and demos. Everything is on one small toolbar: draw, zoom, dim, and show clicks and shortcut keys.")));
        start.Children.Add(_buttons);
        start.Children.Add(_state);
        start.Children.Add(Look.Hint(Tr(
            "Escape ends everything, whatever is on, and the program you are working in does not get that one press. If Islet closes or stops working, the screen is as it was at once.")));

        var draw = Look.Card(page, Tr("DRAWING"));
        draw.Children.Add(Look.Hint(Tr(
            "Draw with a mouse, a pen or a finger. Choose the mouse on the toolbar to work with what is underneath while the drawing stays. The colour and the width are on the toolbar, and it remembers them. Nothing you draw is saved.")));

        var zoom = Look.Card(page, Tr("ZOOM"));
        zoom.Children.Add(Look.Hint(Tr(
            "Zooms in where the pointer is, and moving the pointer looks around. Turn the wheel for more or less, and press the right button to go back.")));
        zoom.Children.Add(Look.Labelled(Tr("How much larger at first"), Look.Choice(
            Tr("How much larger at first"), With(PresenterOptions.Levels, options.ZoomLevel), options.ZoomLevel,
            static level => Tr($"{level} times"), level => module.Change(o => o with { ZoomLevel = level }))));
        zoom.Children.Add(Look.Hint(Tr(
            "What you see zoomed in is a picture of the screen at that moment: a film stands still in it, and typing still goes to the window underneath. This way the people you share your screen with see the zoom too, which they do not with the magnifier in Windows.")));

        var dim = Look.Card(page, Tr("DIM THE REST"));
        dim.Children.Add(Look.Hint(Tr(
            "Everything behind the window in use gets darker, and it follows you from window to window. You can still click what is dimmed. The taskbar and windows that are always on top stay as they are.")));
        dim.Children.Add(Look.Labelled(Tr("How dark"), Look.Choice(
            Tr("How dark the other windows get"), With(PresenterOptions.Amounts, options.DimAmount), options.DimAmount,
            static amount => Tr($"{(int)Math.Round(amount * 100)} %"), amount => module.Change(o => o with { DimAmount = amount }))));

        var pointer = Look.Card(page, Tr("POINTER AND KEYS"));
        pointer.Children.Add(Look.Hint(Tr("What the pointer button on the toolbar switches on:")));
        pointer.Children.Add(Look.Tick(Tr("A ring round the pointer"), options.RingRoundPointer,
            on => module.Change(o => o with { RingRoundPointer = on })));
        pointer.Children.Add(Look.Tick(Tr("A ring on each click, yellow for the left button and blue for the right"), options.RingOnClicks,
            on => module.Change(o => o with { RingOnClicks = on })));
        pointer.Children.Add(Look.Hint(Tr(
            "The keys button shows shortcuts as you press them. Only combinations with Ctrl, Alt or the Windows key are shown, never what you type, and nothing at all while you are in a password box. If a program does not say whether it is a password box, nothing is shown either. Islet keeps none of it.")));

        var sharing = Look.Card(page, Tr("WHEN YOU SHARE YOUR SCREEN"));
        sharing.Children.Add(Look.Hint(Tr(
            "Share the whole screen, and the others see the drawing, the zoom, the dimming, the rings and the keys. Share a single window, and they see only that window, without any of it.")));
        sharing.Children.Add(Look.Tick(Tr("Keep the toolbar out of what others see"), options.ToolbarLeftOutOfCaptures,
            on => module.Change(o => o with { ToolbarLeftOutOfCaptures = on })));
        sharing.Children.Add(Look.Hint(Tr(
            "It is then also missing from screenshots and recordings. This needs Windows 10 version 2004 or later.")));

        AutomationProperties.SetLiveSetting(_state, AutomationLiveSetting.Polite);
        Refresh();
        Loaded += (_, _) =>
        {
            module.Changed -= Refresh;
            module.Changed += Refresh;
            Refresh();
        };
        Unloaded += (_, _) => module.Changed -= Refresh;
    }

    /// <summary>What a hand-edited file says joins the list, so that looking changes nothing.</summary>
    private static IEnumerable<double> With(double[] choices, double current) => choices.Append(current).Distinct().Order();

    private void Refresh()
    {
        var state = _module.Tools.State;
        var focused = _buttons.IsKeyboardFocusWithin;
        _buttons.Children.Clear();
        _buttons.Children.Add(state.Toolbar
            ? Look.Button(Tr("Hide the toolbar"), Tr("Hide the presenter toolbar"), () => _module.Tools.Do(s => s.ShowToolbar(false)))
            : Look.Button(Tr("Show the toolbar"), Tr("Show the presenter toolbar"), () => _module.Tools.Do(s => s.ShowToolbar(true)), primary: true));
        if (state.IsAnything)
            _buttons.Children.Add(Look.Button(Tr("End everything"), Tr("End the presenter tools"), () => _module.Tools.Do(s => s.End(), onlyIfRunning: true)));
        _buttons.IsEnabled = _module.IsStarted;
        if (focused) _buttons.Children[0].Focus();

        var key = ShortcutRegistry.Shared.Bindings.FirstOrDefault(b => b.Action.Id == PresenterModule.ToolbarId);
        Look.Say(_state, !_module.IsStarted
            ? Tr("Switch the module on to use it.")
            : key is not { IsLive: true }
                ? Tr("The toolbar has no shortcut at the moment. You can choose one on the Shortcuts page.")
                : Tr($"{key.Current} shows the toolbar. Press it again to use the toolbar with the keyboard, and once more to go back. You can change it on the Shortcuts page, and give the other tools shortcuts of their own."));
    }
}
