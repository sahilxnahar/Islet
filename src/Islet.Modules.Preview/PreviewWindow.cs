// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Preview;

/// <summary>
/// The window. It opens without taking the keyboard, so File Explorer goes on working exactly as
/// it did: the arrow keys move the selection there, and the preview follows. A click in it, or
/// Alt+Tab, brings the keyboard here, and then the same keys do the same things.
/// </summary>
internal sealed class PreviewWindow : Window
{
    private readonly IOpener _opener;
    private readonly ContentControl _middle = new() { Focusable = false };
    private readonly TextBlock _name = Look.Text("", "Ink");
    private readonly TextBlock _about = Look.Text("", "Muted", TypeScale.Caption);
    private readonly TextBlock _note = Look.Text("", "Warn");
    private readonly TextBlock _question = Look.Text("", "Ink");
    private readonly Border _asking;
    private readonly Button _anyway;
    private readonly Button _open;

    /// <summary>The start of the line under the name, which what is found out later goes after.</summary>
    private string _kind = "";

    internal PreviewWindow(IOpener opener)
    {
        _opener = opener;
        Title = Tr("Preview");
        ShowActivated = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        MinWidth = 420;
        MinHeight = 260;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = TypeScale.Body;
        UseLayoutRounding = true;
        Focusable = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        SetResourceReference(BackgroundProperty, "Bg");

        _name.FontWeight = FontWeights.SemiBold;
        _name.TextWrapping = _about.TextWrapping = TextWrapping.NoWrap;
        _name.TextTrimming = _about.TextTrimming = TextTrimming.CharacterEllipsis;

        _open = Look.Button(Tr("Open", "button"), null, Open, primary: true);
        var show = Look.Button(Tr("Show in folder"), null, () => _opener.ShowInFolder(Facts!, Say));
        var copy = Look.Button(Tr("Copy path"), null, () => Say(_opener.CopyPath(Facts!) ?? Tr("Copied.")));
        copy.Margin = default;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(Space.Lg, 0, 0, 0) };
        buttons.Children.Add(_open);
        buttons.Children.Add(show);
        buttons.Children.Add(copy);
        DockPanel.SetDock(buttons, Dock.Right);

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(_name);
        words.Children.Add(_about);

        var bar = new DockPanel { Margin = new Thickness(Space.Lg, Space.Md, Space.Lg, Space.Md) };
        bar.Children.Add(buttons);
        bar.Children.Add(words);
        var bottom = new Border { Child = bar, BorderThickness = new Thickness(0, 1, 0, 0) };
        bottom.SetResourceReference(Border.BackgroundProperty, "Surface");
        bottom.SetResourceReference(Border.BorderBrushProperty, "Line");

        _anyway = Look.Button(Tr("Open it", "button, after a question"), null, OpenAnyway, primary: true);
        var no = Look.Button(Tr("Cancel", "button, after a question"), null, () => Ask(null));
        var answers = new StackPanel { Orientation = Orientation.Horizontal };
        answers.Children.Add(_anyway);
        answers.Children.Add(no);
        DockPanel.SetDock(answers, Dock.Right);
        _question.VerticalAlignment = VerticalAlignment.Center;
        var ask = new DockPanel();
        ask.Children.Add(answers);
        ask.Children.Add(_question);
        _asking = new Border { Child = ask, Padding = new Thickness(Space.Lg, Space.Md, Space.Lg, Space.Md), Visibility = Visibility.Collapsed };
        _asking.SetResourceReference(Border.BackgroundProperty, "AccentSoft");

        _note.Margin = new Thickness(Space.Lg, Space.Sm, Space.Lg, Space.Sm);
        _note.Visibility = Visibility.Collapsed;

        var all = new DockPanel();
        foreach (var part in (FrameworkElement[])[bottom, _asking, _note])
        {
            DockPanel.SetDock(part, Dock.Bottom);
            all.Children.Add(part);
        }

        all.Children.Add(_middle);
        Content = all;

        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            DarkTitleBar.Apply(handle);
            DarkTitleBar.ApplyRoundedCorners(handle);
        };

        // So that Space goes on closing it after a button was clicked. Somebody who came to a
        // button with Tab has not clicked, and there Space presses it.
        PreviewMouseUp += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (IsActive && Keyboard.FocusedElement is ButtonBase) Focus();
        });
        Activated += (_, _) =>
        {
            WasTouched = true;
            if (!IsKeyboardFocusWithin) Focus();
        };
        PreviewKeyDown += (_, e) => e.Handled = Keyboard.Modifiers == ModifierKeys.None && Pressed(e.Key, Keyboard.FocusedElement);
        Closed += (_, _) => Empty();
    }

    /// <summary>Which file this shows, or null before the first.</summary>
    internal Facts? Facts { get; private set; }

    internal Content? Shown { get; private set; }

    /// <summary>Somebody has clicked in it or gone to it, so it is theirs and does not close by itself.</summary>
    internal bool WasTouched { get; private set; }

    /// <summary>An arrow key was pressed in here: the next file, or the one before.</summary>
    internal event Action<int>? Step;

    /// <summary>For the checks, which look at what is said.</summary>
    internal (string Name, string About, string Note, string? Question) Words =>
        (_name.Text, _about.Text, _note.Visibility == Visibility.Visible ? _note.Text : "", _asking.Visibility == Visibility.Visible ? _question.Text : null);

    internal FrameworkElement? View => _middle.Content as FrameworkElement;

    /// <summary>A file whose contents are still on their way.</summary>
    internal void ShowWaiting(string name)
    {
        Empty();
        Facts = null;
        Title = _name.Text = name;
        _open.IsEnabled = false;
        _about.Text = Tr("Reading it…");
        ShowNote("");
        Ask(null);
    }

    /// <param name="count">How many are selected, of which this is one.</param>
    internal void Show(Facts facts, Content content, int count)
    {
        Empty();
        Facts = facts;
        Shown = content;
        Title = _name.Text = facts.Name;
        _open.IsEnabled = true;

        _kind = facts.IsFolder ? facts.TypeName : string.Join("  ·  ", new[] { facts.TypeName, Preview.Say.Size(facts.Length) }.Where(static t => t.Length > 0));
        if (count > 1) _kind += "  ·  " + Tr($"one of {count} selected");
        ShowAbout(content.About);
        ShowNote(content.Note);
        Ask(null);
        _middle.Content = Views.Of(facts, content);
        Tell();
    }

    /// <summary>What a folder adds up to arrives while it is on screen.</summary>
    internal void ShowAbout(string about) => _about.Text = about.Length > 0 ? _kind + "  ·  " + about : _kind;

    private void ShowNote(string note)
    {
        _note.Text = note;
        _note.Visibility = note.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>For a screen reader, since the keyboard is somewhere else.</summary>
    private void Tell()
    {
        AutomationProperties.SetName(_name, string.Join(". ", new[] { _name.Text, _about.Text, _note.Text }.Where(static t => t.Length > 0)));
        AutomationProperties.SetLiveSetting(_name, AutomationLiveSetting.Polite);
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            UIElementAutomationPeer.CreatePeerForElement(_name)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>Lets go of what was read. A film stops, and pages are forgotten.</summary>
    internal void Empty()
    {
        (_middle.Content as IDisposable)?.Dispose();
        _middle.Content = null;
        Shown = null;
    }

    private void Say(string? what)
    {
        if (what is not null) Look.Say(_note, what);
    }

    private void Open()
    {
        if (Facts is null) return;
        if (_opener.Question(Facts) is { } question) Ask(question);
        else OpenAnyway();
    }

    private void OpenAnyway()
    {
        Ask(null);
        var file = Facts!;

        // A film going on underneath the program that now plays it is not what anybody wants.
        if (_middle.Content is MediaView { Now.IsPlaying: true } film) film.Toggle();
        _opener.Open(file, problem =>
        {
            if (Facts == file) Say(problem);
        });
    }

    private void Ask(string? question)
    {
        _asking.Visibility = question is null ? Visibility.Collapsed : Visibility.Visible;
        if (question is null) return;
        _question.Text = question;
        Look.Announce(_question, AutomationLiveSetting.Assertive);

        // Not on the button that says yes, or one key held a moment too long would answer.
        if (IsActive) ((DockPanel)_asking.Child).Children.OfType<StackPanel>().First().Children[1].Focus();
    }

    /// <param name="on">What has the keyboard in here.</param>
    /// <returns>Whether the key has been dealt with.</returns>
    internal bool Pressed(Key key, object? on)
    {
        switch (key)
        {
            case Key.Escape when _asking.Visibility == Visibility.Visible:
                Ask(null);
                Focus();
                break;
            case Key.Escape:
            case Key.Space when on is not ButtonBase:
                Close();
                break;
            case Key.Left or Key.Up when on is not Slider:
                Step?.Invoke(-1);
                break;
            case Key.Right or Key.Down when on is not Slider:
                Step?.Invoke(1);
                break;
            case Key.PageUp or Key.PageDown or Key.Home or Key.End when on is not Slider && Views.ScrollerIn(View) is { } scroller:
                if (key == Key.PageUp) scroller.PageUp();
                else if (key == Key.PageDown) scroller.PageDown();
                else if (key == Key.Home) scroller.ScrollToTop();
                else scroller.ScrollToEnd();
                break;
            default:
                return false;
        }

        return true;
    }
}
