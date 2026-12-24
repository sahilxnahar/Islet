// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

// Built into Islet.App alone, by Languages.targets. See PageText.cs for why it is like this.
#if ISLET_LANGUAGE_PICKER
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static Islet.Core.Languages.Words;

namespace Islet.Core.Languages;

/// <summary>
/// The language setting: a list, a line that says what it will do, and a button to start
/// Islet again once there is something to start it again for.
///
/// Languages are listed by their own names, because the person looking for हिन्दी may be
/// looking at a page in a language they cannot read. For the same reason the page that
/// hosts this should have a picture beside its heading and not only a word.
/// </summary>
public sealed class LanguagePicker : UserControl
{
    private readonly ComboBox _languages = new() { MinWidth = 260, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _next = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Button _restart = new() { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };

    /// <param name="restart">Starts Islet again. Without one there is no button, only the sentence.</param>
    public LanguagePicker(Action? restart = null)
    {
        AutomationProperties.SetName(_languages, Tr("Language"));

        var chosen = LanguageChoice.Chosen;
        foreach (var (code, name) in Choices(chosen))
        {
            var item = new ComboBoxItem { Content = name, Tag = code };
            _languages.Items.Add(item);
            if (code.Equals(chosen, StringComparison.OrdinalIgnoreCase)) _languages.SelectedItem = item;
        }

        _languages.SelectedItem ??= _languages.Items[0];
        _languages.SelectionChanged += (_, _) =>
        {
            if (_languages.SelectedItem is not ComboBoxItem { Tag: string code }) return;
            LanguageChoice.Chosen = code;
            Say();
        };

        // The house style when there is one. A harness without the theme still gets a control.
        _next.SetResourceReference(StyleProperty, "Hint");
        AutomationProperties.SetLiveSetting(_next, AutomationLiveSetting.Polite);

        _restart.Content = Tr("Restart Islet");
        _restart.Click += (_, _) => restart?.Invoke();
        _restart.Tag = restart is null;

        Content = new StackPanel { Children = { _languages, _next, _restart } };
        Say();
    }

    internal static List<(string Code, string Name)> Choices(string chosen)
    {
        // Not translated: every language is listed by the name it has for itself.
        const string English = "English";

        var available = LanguageChoice.Available();
        var windows = LanguageChoice.Resolve(string.Empty);
        var follows = available.FirstOrDefault(l => l.Code == windows)?.Name ?? English;

        var choices = new List<(string, string)>
        {
            (string.Empty, Tr($"Same as Windows ({follows})")),
            ("en", English),
        };

        foreach (var language in available)
        {
            choices.Add((language.Code, language.IsReady ? language.Name : Tr($"{language.Name} (not finished)")));
        }

        // Only for whoever wrote it into the file by hand, so that they can get out again.
        const string PretendCode = "qps-ploc";

        // Not translated: nobody else sees it.
        if (chosen == PretendCode) choices.Add((PretendCode, "Pretend"));

        return choices;
    }

    private void Say()
    {
        var waiting = LanguageChoice.ChangesAtNextStart;

        _next.Text = waiting
            ? Tr("Islet changes language when it next starts.")
            : Tr("Anything that is not translated yet is shown in English.");

        _restart.Visibility = waiting && _restart.Tag is false ? Visibility.Visible : Visibility.Collapsed;

        // The sentence changes under somebody who is still on the list, and says something
        // they need to know.
        (System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(_next)
            ?? System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(_next))
            ?.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
    }
}
#endif
