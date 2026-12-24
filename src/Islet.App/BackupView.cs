// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

// TO SHOW THIS VIEW. Four small edits, none of them made here. The first is the one
// that matters: without it, "Restore" restarts Islet and nothing has been restored.
//
// 1. App.xaml.cs, OnStartup — immediately ABOVE `_settings = Settings.Load();`, which
//    is after the single-instance check and before anything has read a setting:
//
//        SettingsBackup.ApplyPending();
//
// 2. App.xaml.cs, OnExit — replace `if (staged is not null) UpdateApply.Start(staged);`
//    An update starts Islet again by itself, so only one of the two may:
//
//        if (staged is not null) UpdateApply.Start(staged);
//        else if (BackupView.RestartWanted) BackupView.StartAgain();
//
// 3. MainWindow.xaml.cs, BuildNavigation — the General page needs the host, so that a
//    report can say which features are on:
//
//        Build = () => new GeneralSettingsView(_settings, _host),
//
// 4. GeneralSettingsView.cs — take it, and add the view above the ABOUT card:
//
//        public GeneralSettingsView(Settings settings, ModuleHost host)
//        ...
//        stack.Children.Add(new BackupView(host));
//        stack.Children.Add(Card("ABOUT",
//
// The restarted copy is given --settings, which opens the window. To land on the page
// that says how the restore went rather than on Home, the end of OnStartup can be
//
//        if (openWindow) ShowSettings(SettingsBackup.LastOutcome is null ? null : "Settings");

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using Islet.Core;

// Windows Forms, which is here for the tray icon, has one of each of these too.
using Clipboard = System.Windows.Clipboard;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using TextBox = System.Windows.Controls.TextBox;

namespace Islet.App;

/// <summary>
/// Two cards for the General page: settings to and from one file, and a report for a
/// GitHub issue.
///
/// Both follow the same shape. A button shows what is about to happen, in full, and a
/// second button does it. Nothing is saved, restored or copied by the first press.
/// </summary>
public sealed class BackupView : UserControl
{
    private const string Filter = "Islet settings (*" + SettingsBackup.Extension + ")|*" + SettingsBackup.Extension
                                  + "|All files (*.*)|*.*";

    private readonly ModuleHost? _host;

    private readonly Button _save = Ghost("Save settings to a file…");
    private readonly Button _restore = Ghost("Restore settings from a file…");
    private readonly TextBlock _status = Hint("", top: 12);
    private readonly Button _openCopies = Ghost("Open the folder with the old settings");

    private readonly StackPanel _savePanel = Panel();
    private readonly Button _saveGo = Primary("Choose where to save…");

    private readonly StackPanel _restorePanel = Panel();
    private readonly TextBlock _restoreText = Hint("", top: 0);
    private readonly Button _restoreGo = Primary("Restore and restart Islet");

    private readonly Button _prepare = Ghost("Show the report…");
    private readonly TextBlock _reportStatus = Hint("", top: 12);
    private readonly StackPanel _reportPanel = Panel();
    private readonly Button _copy = Primary("Copy the report");
    private readonly TextBox _report = new()
    {
        IsReadOnly = true,
        IsReadOnlyCaretVisible = true,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        MaxHeight = 280,
        BorderThickness = new Thickness(0),
        Padding = new Thickness(8),
        FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"),
    };

    private RestorePlan? _plan;
    private string? _copies;

    /// <summary>Set when Islet is closing so that a restore can be applied by the next one.</summary>
    internal static bool RestartWanted { get; private set; }

    public BackupView(ModuleHost? host)
    {
        _host = host;

        var stack = new StackPanel();
        stack.Children.Add(BackupCard());
        stack.Children.Add(ReportCard());
        Content = stack;

        // A TextBlock says nothing to a screen reader when it changes unless it is told to.
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(_reportStatus, AutomationLiveSetting.Polite);

        if (SettingsBackup.LastOutcome is { } outcome)
        {
            _status.Text = outcome.Message;
            _copies = outcome.CopyFolder;
        }

        _status.Visibility = _status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _openCopies.Visibility = _copies is null ? Visibility.Collapsed : Visibility.Visible;
        _reportStatus.Visibility = Visibility.Collapsed;
    }

    // ------------------------------------------------------------------
    // Backup and restore
    // ------------------------------------------------------------------

    private Border BackupCard()
    {
        _save.Click += (_, _) => Show(_savePanel, _saveGo);
        _saveGo.Click += (_, _) => Save();
        _restore.Click += (_, _) => ChooseBackup();
        _restoreGo.Click += (_, _) => Restore();
        _openCopies.Click += (_, _) => { if (_copies is not null) Shell.Open(_copies); };
        _openCopies.Margin = new Thickness(0, 12, 0, 0);

        const string warning =
            "The file is not encrypted. Anyone who opens it can read all your text replacements, "
            + "including any address, account number or password you have put in one. "
            + "Keep it somewhere only you can get to.";

        // On the button as well as beside it: somebody moving by Tab lands on the
        // button and would otherwise never hear the sentence above it.
        AutomationProperties.SetHelpText(_saveGo, warning);

        _savePanel.Children.Add(Strong(warning));
        _savePanel.Children.Add(Row(_saveGo, Cancel(_savePanel, _save, "Cancel saving")));

        _restorePanel.Children.Add(_restoreText);
        _restorePanel.Children.Add(Row(_restoreGo, Cancel(_restorePanel, _restore, "Cancel restoring")));

        return Card("BACK UP AND RESTORE",
            Hint("One file with your settings, shortcuts and text replacements, for another computer or "
                 + "after reinstalling. Clipboard history, your scratchpad and what is on the shelf are not in it.", top: 0),
            Row(_save, _restore),
            _savePanel, _restorePanel, _status, _openCopies);
    }

    private void Save()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Save Islet's settings",
            FileName = SettingsBackup.SuggestedFileName(DateTime.Now),
            DefaultExt = SettingsBackup.Extension,
            Filter = Filter,
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

        // Read now rather than when the panel opened, so that nothing changed in
        // between is missing from it.
        var draft = SettingsBackup.Create();
        var problem = SettingsBackup.Save(draft, dialog.FileName);

        Hide(_savePanel, _save);
        Say(_status, problem ?? Saved(draft));
    }

    private static string Saved(BackupDraft draft)
    {
        var text = $"Saved to the file you chose. It holds {Count(draft.Files.Count, "group")} of settings.";
        return draft.LeftOut.Count == 0
            ? text
            : text + " Not included: "
                   + string.Join("; ", draft.LeftOut.Select(static l => $"{l.File.What} ({l.Why})")) + ".";
    }

    private void ChooseBackup()
    {
        var dialog = new OpenFileDialog { Title = "Restore Islet's settings", Filter = Filter };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

        Consider(SettingsBackup.Read(dialog.FileName));
    }

    /// <summary>Shows what a chosen file would do, or why it cannot be used.</summary>
    internal void Consider(BackupReading reading)
    {
        ArgumentNullException.ThrowIfNull(reading);

        _plan = reading.Plan;
        if (_plan is null)
        {
            Hide(_restorePanel, _restore);
            Say(_status, reading.Problem ?? "");
            return;
        }

        _restoreText.Text = Describe(_plan);
        AutomationProperties.SetHelpText(_restoreGo, _restoreText.Text);
        Show(_restorePanel, _restoreGo);
    }

    private static string Describe(RestorePlan plan)
    {
        var saved = plan.SavedUtc.ToLocalTime();
        var lines = new List<string>
        {
            $"Saved on {saved:D} by Islet {plan.Islet.ToString(3)}. Restoring it replaces these settings on this computer:",
            string.Join(Environment.NewLine, plan.Files.Select(static f => "•  " + f.File.What)),
            "Anything not listed stays as it is. A copy of your current settings is kept. "
            + "Islet closes and starts again to finish.",
        };

        if (plan.FromNewerIslet)
        {
            lines.Add("This file is from a newer version of Islet than the one you have, so some settings may "
                      + "go back to their defaults. Updating Islet first avoids that."
                      + (plan.NotUnderstood > 0
                          ? $" {Count(plan.NotUnderstood, "group")} of settings in it will be skipped."
                          : ""));
        }

        lines.Add("Only restore a file you saved yourself. Settings can open programs and type text for you.");
        return string.Join(Environment.NewLine + Environment.NewLine, lines);
    }

    private void Restore()
    {
        if (_plan is null) return;

        if (!SettingsBackup.Stage(_plan))
        {
            Hide(_restorePanel, _restore);
            Say(_status, "The restore could not be prepared, so nothing was changed.");
            return;
        }

        RestartWanted = true;
        Application.Current.Shutdown();
    }

    /// <summary>
    /// Starts a new Islet. Called by App.OnExit once everything has been put down and
    /// the single-instance mutex has been let go, or the new one would find the old.
    /// </summary>
    internal static void StartAgain()
    {
        try
        {
            if (Environment.ProcessPath is not { } program) return;
            using var _ = Process.Start(new ProcessStartInfo(program, "--settings") { UseShellExecute = false });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            // The restore is staged and will be applied whenever Islet is next opened.
            Log.Write($"backup: could not start Islet again ({ex.GetType().Name})");
        }
    }

    // ------------------------------------------------------------------
    // Diagnostics
    // ------------------------------------------------------------------

    private Border ReportCard()
    {
        _prepare.Click += (_, _) => ShowReport();
        _copy.Click += (_, _) => CopyReport();
        AutomationProperties.SetName(_report, "The report, exactly as it will be copied");
        // All three: a text box that is not told its ink writes in black, on dark too.
        _report.SetResourceReference(BackgroundProperty, "Sunken");
        _report.SetResourceReference(ForegroundProperty, "InkSoft");
        _report.SetResourceReference(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, "Ink");

        _reportPanel.Children.Add(Hint("This is exactly what will be copied. Nothing is sent anywhere.", top: 0));
        _report.Margin = new Thickness(0, 12, 0, 0);
        _reportPanel.Children.Add(_report);
        _reportPanel.Children.Add(Row(_copy, Cancel(_reportPanel, _prepare, "Close the report", "Close")));

        return Card("REPORT A PROBLEM",
            Hint("A short report to paste into a GitHub issue: versions, screen sizes, which features are on, "
                 + "and recent errors. It has no names, file paths, window titles, clipboard text or replacements in it.", top: 0),
            Row(_prepare),
            _reportPanel, _reportStatus);
    }

    private void ShowReport()
    {
        _report.Text = Diagnostics.Compose(Diagnostics.Collect(_host));
        Show(_reportPanel, _copy);
    }

    private void CopyReport()
    {
        try
        {
            // From the box, not composed again: what was read is what is copied.
            Clipboard.SetDataObject(_report.Text, copy: true);
            Say(_reportStatus, "Copied. Paste it into the issue.");
        }
        catch (ExternalException)
        {
            // Another program is holding the clipboard open. WPF has already retried.
            Say(_reportStatus, "Another program is using the clipboard. Try again in a moment.");
        }
    }

    // ------------------------------------------------------------------
    // Building blocks
    // ------------------------------------------------------------------

    /// <summary>Opens a panel and moves into it, so the keyboard is where the question is.</summary>
    private void Show(StackPanel panel, Button first)
    {
        foreach (var other in new[] { _savePanel, _restorePanel, _reportPanel })
            if (!ReferenceEquals(other, panel)) other.Visibility = Visibility.Collapsed;

        _status.Visibility = Visibility.Collapsed;
        _reportStatus.Visibility = Visibility.Collapsed;
        panel.Visibility = Visibility.Visible;
        panel.UpdateLayout();
        first.Focus();
        panel.BringIntoView();
    }

    /// <summary>Closes a panel and goes back to the button that opened it, not to the top of the page.</summary>
    private static void Hide(StackPanel panel, Button opener)
    {
        panel.Visibility = Visibility.Collapsed;
        opener.Focus();
    }

    private static void Say(TextBlock where, string text)
    {
        where.Text = text;
        where.Visibility = Visibility.Visible;

        if (!AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged)) return;
        UIElementAutomationPeer.CreatePeerForElement(where)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private static Button Cancel(StackPanel panel, Button opener, string name, string text = "Cancel")
    {
        var button = Ghost(text);
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => Hide(panel, opener);

        // Escape from anywhere in the panel. IsCancel would act on the whole window.
        panel.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Hide(panel, opener);
        };

        return button;
    }

    private static string Count(int number, string what) => number == 1 ? $"1 {what}" : $"{number} {what}s";

    private static Button Ghost(string text) => Styled(text, "GhostButton");

    private static Button Primary(string text) => Styled(text, "PrimaryButton");

    private static Button Styled(string text, string style) => new()
    {
        Content = text,
        Style = (Style)Application.Current.FindResource(style),
        HorizontalAlignment = HorizontalAlignment.Left,
        Margin = new Thickness(0, 0, 8, 8),
    };

    private static TextBlock Hint(string text, double top) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Style = (Style)Application.Current.FindResource("Hint"),
        Margin = new Thickness(0, top, 0, 0),
    };

    private static TextBlock Strong(string text)
    {
        var block = Hint(text, top: 0);
        block.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
        return block;
    }

    private static StackPanel Panel() => new()
    {
        Margin = new Thickness(0, 8, 0, 0),
        Visibility = Visibility.Collapsed,
    };

    /// <summary>Buttons side by side, or one under the other where there is no room.</summary>
    private static WrapPanel Row(params UIElement[] children)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var child in children) row.Children.Add(child);
        return row;
    }

    private static Border Card(string heading, params UIElement[] children)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = heading,
            Style = (Style)Application.Current.FindResource("Heading"),
        });
        foreach (var child in children) stack.Children.Add(child);

        return new Border { Style = (Style)Application.Current.FindResource("Card"), Child = stack };
    }
}
