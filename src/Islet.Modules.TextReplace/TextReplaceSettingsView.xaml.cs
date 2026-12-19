// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows.Controls;

namespace Islet.Modules.TextReplace;

/// <summary>
/// The module's page in the settings window.
///
/// Plain controls and an explicit Save rather than two-way binding: several of
/// these change how the keyboard hook behaves, and applying each keystroke in a
/// text box as it is typed would mean reconfiguring a live hook mid-word.
/// </summary>
public partial class TextReplaceSettingsView : UserControl
{
    private readonly TextReplaceOptions _options;
    private readonly ReplacementStore _store;
    private readonly TextReplaceModule _module;

    internal TextReplaceSettingsView(TextReplaceOptions options, ReplacementStore store, TextReplaceModule module)
    {
        _options = options;
        _store = store;
        _module = module;

        InitializeComponent();

        EnabledCheck.IsChecked = options.Enabled;
        IgnoreSyntheticCheck.IsChecked = options.IgnoreSyntheticInput;
        PasswordFieldCheck.IsChecked = options.SuppressInPasswordFields;
        RestoreClipboardCheck.IsChecked = options.RestoreClipboard;
        PreferLongerCheck.IsChecked = options.PreferLongerTriggers;
        DiagnosticsCheck.IsChecked = options.Diagnostics;

        SmartCaseRadio.IsChecked = options.CaseMode == CaseMode.SmartCase;
        VerbatimRadio.IsChecked = options.CaseMode == CaseMode.Verbatim;
        ExactOnlyRadio.IsChecked = options.CaseMode == CaseMode.ExactOnly;

        PasteRadio.IsChecked = options.InjectionMode == InjectionMode.ClipboardPaste;
        KeystrokeRadio.IsChecked = options.InjectionMode == InjectionMode.Keystrokes;

        ExcludedAppsBox.Text = string.Join(Environment.NewLine, options.ExcludedApps);
        KeystrokeAppsBox.Text = string.Join(Environment.NewLine, options.KeystrokeApps);

        SmartCaseRadio.Checked += (_, _) => UpdateHints();
        VerbatimRadio.Checked += (_, _) => UpdateHints();
        ExactOnlyRadio.Checked += (_, _) => UpdateHints();
        PasteRadio.Checked += (_, _) => UpdateHints();
        KeystrokeRadio.Checked += (_, _) => UpdateHints();

        OpenListButton.Click += (_, _) => _module.ShowList();
        SaveButton.Click += (_, _) => Save();

        _store.Changed += (_, _) => UpdateCount();

        UpdateCount();
        UpdateHints();
    }

    private void UpdateCount() =>
        CountText.Text = _store.Count == 1
            ? "1 replacement"
            : string.Create(CultureInfo.CurrentCulture, $"{_store.Count} replacements");

    private void UpdateHints()
    {
        CaseModeHint.Text = SelectedCaseMode() switch
        {
            CaseMode.Verbatim => "OMW and omw both give \"On my way!\". This is what macOS does.",
            CaseMode.ExactOnly => "Only omw fires. OMW and Omw are left alone.",
            _ => "OMW gives \"ON MY WAY!\" and Omw gives \"On my way!\".",
        };

        InjectionModeHint.Text = SelectedInjectionMode() == InjectionMode.Keystrokes
            ? "Sends one key press per character. Slower, and a line break inside an expansion becomes a Return — which sends the message in a chat app."
            : "Uses the clipboard for an instant, then puts back what was there. Handles line breaks and emoji.";
    }

    private CaseMode SelectedCaseMode()
    {
        if (VerbatimRadio.IsChecked == true) return CaseMode.Verbatim;
        if (ExactOnlyRadio.IsChecked == true) return CaseMode.ExactOnly;
        return CaseMode.SmartCase;
    }

    private InjectionMode SelectedInjectionMode() =>
        KeystrokeRadio.IsChecked == true ? InjectionMode.Keystrokes : InjectionMode.ClipboardPaste;

    private void Save()
    {
        _options.Enabled = EnabledCheck.IsChecked == true;
        _options.IgnoreSyntheticInput = IgnoreSyntheticCheck.IsChecked == true;
        _options.SuppressInPasswordFields = PasswordFieldCheck.IsChecked == true;
        _options.RestoreClipboard = RestoreClipboardCheck.IsChecked == true;
        _options.PreferLongerTriggers = PreferLongerCheck.IsChecked == true;
        _options.Diagnostics = DiagnosticsCheck.IsChecked == true;
        _options.CaseMode = SelectedCaseMode();
        _options.InjectionMode = SelectedInjectionMode();
        _options.ExcludedApps = SplitLines(ExcludedAppsBox.Text);
        _options.KeystrokeApps = SplitLines(KeystrokeAppsBox.Text);

        _options.Save();
        _module.ApplyOptions(_options);

        SavedText.Text = "Saved.";
    }

    /// <summary>
    /// One name per line, blank lines dropped, and a trailing ".exe" removed —
    /// people type the filename they see in Task Manager.
    /// </summary>
    private static List<string> SplitLines(string text)
    {
        var names = new List<string>();

        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var name = line.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? line[..^4]
                : line;

            if (name.Length > 0) names.Add(name);
        }

        return names;
    }
}
