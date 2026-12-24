// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.Files;

/// <summary>
/// What is using this file: who has it open, and a button that asks them to close.
/// It looks when asked to and does not watch.
/// </summary>
internal sealed partial class InUseView : UserControl
{
    private string? _path;
    private CancellationTokenSource? _looking;

    internal InUseView()
    {
        InitializeComponent();

        Ui.TakeDrops(this, async paths => await AskAsync(paths[0]));
        ChooseFile.Click += async (_, _) =>
        {
            var dialog = new OpenFileDialog { Title = "What is using this file", DereferenceLinks = false };
            if (dialog.ShowDialog() == true) await AskAsync(dialog.FileName);
        };
        ChooseFolder.Click += async (_, _) =>
        {
            var dialog = new OpenFolderDialog { Title = "What is using this folder" };
            if (dialog.ShowDialog() == true) await AskAsync(dialog.FolderName);
        };
        AgainButton.Click += async (_, _) => { if (_path is { } path) await AskAsync(path); };
        CancelButton.Click += (_, _) => StopWork();
    }

    internal bool IsBusy => _looking is not null;

    internal void StopWork() => _looking?.Cancel();

    internal async Task AskAsync(string path)
    {
        // The newer question is the one that matters. The older one tidies up after itself.
        _looking?.Cancel();
        using var looking = new CancellationTokenSource();
        _looking = looking;
        _path = path;

        Asked.Text = path;
        Programs.Children.Clear();
        Ui.ShowIf(AnswerCard, true);
        Ui.ShowIf(AgainButton, false);
        Ui.ShowIf(CancelButton, true);
        Ui.Say(Status, "Asking Windows\u2026");

        try
        {
            var report = await Task.Run(() => RestartManager.Ask(path, looking.Token), looking.Token);
            if (_looking != looking) return;

            Ui.Say(Status, Answer(report));
            foreach (var program in report.Programs) Programs.Children.Add(Row(program, report.IsFolder));
        }
        catch (OperationCanceledException)
        {
            if (_looking == looking) Ui.Say(Status, "Stopped before the end, so there is no answer.");
        }
        catch (Exception ex)
        {
            Log.Write($"files: asking who has a file open failed: {ex.GetType().Name} {ex.HResult:X8}");
            if (_looking == looking) Ui.Say(Status, "Islet could not ask Windows. The log says why.");
        }
        finally
        {
            if (_looking == looking)
            {
                _looking = null;
                Ui.ShowIf(AgainButton, true);
                Ui.ShowIf(CancelButton, false);
            }
        }
    }

    /// <summary>
    /// The answer in words. "Nothing" is only said when Windows said so, and every way it
    /// can fall short has a sentence of its own.
    /// </summary>
    internal static string Answer(InUseReport report)
    {
        var what = report.IsFolder ? "anything in this folder" : "this file";
        List<string> said = [];

        if (report.CouldNotTell is { } why) said.Add(why);

        if (report.Programs.Count > 0)
            said.Add($"{FileWording.Count(report.Programs.Count, "program has", "programs have")} {(report.IsFolder ? "files in this folder" : "this file")} open.");
        else if (report.CouldNotTell is null && (report.IsFolder || !report.HeldByUnknown))
            said.Add($"Windows says no program has {what} open.");

        if (report is { IsFolder: false, HeldByUnknown: true })
            said.Add("Something has this file open, but Windows will not say what. Often that is a virus scan or a part of Windows, and it lets go by itself.");
        if (report is { IsFolder: true, HeldByUnknown: true })
            said.Add("Something also has the folder itself open, and Windows does not say who does that. Usually it is a File Explorer window or a command prompt that is in it.");
        if (report.IsFolder) said.Add($"Asked about {FileWording.Files(report.FilesAsked)}.");
        if (report.Partial) said.Add("Some of the folder was left out: it is not yours to read, or there is too much of it.");

        return string.Join(" ", said);
    }

    private StackPanel Row(HoldingProgram program, bool showFiles)
    {
        var panel = new StackPanel { Margin = new Thickness(0, Space.Lg, 0, 0) };
        var said = new TextBlock { Style = Ui.Find("Hint"), Visibility = Visibility.Collapsed };
        AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite);

        panel.Children.Add(new TextBlock { Text = program.Name, Style = Ui.Find("SubHeading"), TextWrapping = TextWrapping.Wrap });

        if (showFiles)
        {
            const int Most = 5;
            var names = program.Files.Take(Most).Select(f => Path.GetRelativePath(_path!, f));
            var more = program.Files.Count > Most ? $", and {program.Files.Count - Most} more" : string.Empty;
            panel.Children.Add(new TextBlock { Text = string.Join(", ", names) + more, Style = Ui.Find("Hint") });
        }

        if (ProgramCloser.WhyNot(program) is { } why)
        {
            panel.Children.Add(new TextBlock { Text = why, Style = Ui.Find("Hint") });
            return panel;
        }

        var ask = Button($"Ask it to close", $"Ask {program.Name} to close");
        ask.HorizontalAlignment = HorizontalAlignment.Left;
        ask.Margin = new Thickness(0, Space.Sm, 0, 0);

        var question = new StackPanel { Visibility = Visibility.Collapsed };
        var words = new TextBlock { Style = Ui.Find("Hint") };
        words.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
        var leave = Button("Leave it open", $"Leave {program.Name} open");
        var close = Button("Ask it to close", $"Yes, ask {program.Name} to close");
        close.Margin = new Thickness(Space.Sm, 0, 0, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, Space.Sm, 0, 0) };
        buttons.Children.Add(leave);
        buttons.Children.Add(close);
        question.Children.Add(words);
        question.Children.Add(buttons);

        ask.Click += (_, _) =>
        {
            var windows = ProgramCloser.WindowCount(program);
            words.Text = (windows > 1 ? $"This closes all {windows} of its windows" : "This closes its window")
                + ", the same as pressing the X. A program with unsaved work asks you about it; one that does not ask loses it.";
            AutomationProperties.SetHelpText(leave, words.Text);
            Ui.ShowIf(question, true);
            Ui.ShowIf(ask, false);
            leave.Focus();
        };
        leave.Click += (_, _) => { Ui.ShowIf(question, false); Ui.ShowIf(ask, true); ask.Focus(); };
        close.Click += async (_, _) =>
        {
            Ui.ShowIf(question, false);
            var (asked, words) = ProgramCloser.Ask(program);
            Ui.ShowIf(said, true);
            Ui.Say(said, words);
            Ui.ShowIf(ask, !asked);
            if (!asked) return;

            // One look, not a watch: ten seconds is long enough to close and short enough to be waited for.
            var ended = await ProgramCloser.WaitForEnd(program, TimeSpan.FromSeconds(10));
            Ui.Say(said, ended ? $"{program.Name} has closed." : $"{program.Name} is still running. It may be waiting for you to answer, or it has only hidden its window.");
            Ui.ShowIf(ask, !ended);
        };

        panel.Children.Add(ask);
        panel.Children.Add(question);
        panel.Children.Add(said);
        return panel;
    }

    private static Button Button(string text, string name)
    {
        var button = new Button { Content = text, Style = Ui.Find("GhostButton") };
        AutomationProperties.SetName(button, name);
        return button;
    }
}
