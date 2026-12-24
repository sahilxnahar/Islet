// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.Files;

/// <summary>
/// Find duplicate files: pick folders, wait, tick what can go. Nothing is ticked to begin
/// with, and what is ticked is counted, asked about once more, and then recycled.
/// </summary>
internal sealed partial class DuplicatesView : UserControl
{
    private readonly Func<string, bool> _isProtected;
    private readonly List<string> _folders = [];

    private DuplicateReport? _report;
    private List<DuplicateSet> _sets = [];
    private CancellationTokenSource? _working;
    private bool _many;

    /// <param name="isProtected">For the checks and the harness, whose files are in AppData.</param>
    internal DuplicatesView(Func<string, bool>? isProtected = null)
    {
        _isProtected = isProtected ?? ProtectedPlaces.Covers;
        InitializeComponent();

        Ui.Fill(SizeBox, (1L, "Files of any size"), (1024L * 1024, "Over 1 MB"), (10L * 1024 * 1024, "Over 10 MB"), (100L * 1024 * 1024, "Over 100 MB"));
        Ui.TakeDrops(this, Add);
        Ui.PassWheelOn(Results);

        AddFolder.Click += (_, _) =>
        {
            var dialog = new OpenFolderDialog { Title = "Look for duplicates in", Multiselect = true };
            if (dialog.ShowDialog() == true) Add(dialog.FolderNames);
        };
        ScanButton.Click += async (_, _) => await ScanAsync();
        CancelButton.Click += (_, _) => StopWork();
        KeepOldest.Click += (_, _) => Many(s => s.KeepOne(oldest: true));
        KeepNewest.Click += (_, _) => Many(s => s.KeepOne(oldest: false));
        ClearTicks.Click += (_, _) => Many(s => s.Clear());
        Results.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Space || _working is not null || Results.SelectedItem is not DuplicateRow { CanTick: true } row) return;
            e.Handled = true;
            row.Ticked = !row.Ticked;
        };
        Results.SelectionChanged += (_, _) => Ui.ShowIf(ShowButton, Results.SelectedItem is DuplicateRow { IsHeading: false });
        ShowButton.Click += (_, _) => ShowInExplorer();
        RemoveButton.Click += (_, _) => Ask();
        KeepButton.Click += (_, _) => { Answered(); RemoveButton.Focus(); };
        GoButton.Click += async (_, _) => { Answered(); await RemoveAsync(); };
    }

    internal bool IsHoldingWork => _working is not null || _sets.Count > 0;

    internal bool IsBusy => _working is not null;

    internal IReadOnlyList<DuplicateSet> Sets => _sets;

    internal void StopWork() => _working?.Cancel();

    // ---- where -------------------------------------------------------------

    internal void Add(IReadOnlyList<string> paths)
    {
        if (_working is not null) return;

        foreach (var path in paths)
        {
            if (!Directory.Exists(path)) Say("Drop folders here, not single files.");
            else if (!_folders.Contains(path, StringComparer.OrdinalIgnoreCase)) _folders.Add(path);
        }

        ShowFolders();
    }

    private void ShowFolders()
    {
        FolderList.Children.Clear();
        foreach (var folder in _folders)
        {
            var remove = new Button { Content = "Take out", Style = Ui.Find("GhostButton"), Padding = new Thickness(12, 4, 12, 4) };
            AutomationProperties.SetName(remove, $"Take {folder} out");
            remove.Click += (_, _) =>
            {
                if (_working is not null) return;
                _folders.Remove(folder);
                ShowFolders();
                AddFolder.Focus();
            };
            DockPanel.SetDock(remove, Dock.Right);

            var line = new DockPanel { Margin = new Thickness(0, 0, 0, Space.Sm) };
            line.Children.Add(remove);
            line.Children.Add(new TextBlock
            {
                Text = folder, TextWrapping = TextWrapping.Wrap, FontSize = TypeScale.Body,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, Space.Md, 0),
            });
            FolderList.Children.Add(line);
        }

        ScanButton.IsEnabled = _folders.Count > 0 && _working is null;
    }

    // ---- looking -----------------------------------------------------------

    internal async Task ScanAsync()
    {
        if (_working is not null || _folders.Count == 0) return;

        Show(null);
        var options = new DuplicateOptions { Folders = [.. _folders], SmallestBytes = Ui.Chosen<long>(SizeBox), IsProtected = _isProtected };

        await Busy("Looking through the folders\u2026", async cancel =>
        {
            // Read out now and then rather than ten times a second.
            var spoken = Stopwatch.StartNew();
            var stage = ScanStage.Listing;
            var progress = new Progress<ScanProgress>(p =>
            {
                if (_working is null || cancel.IsCancellationRequested) return;
                Bar.IsIndeterminate = p.Fraction is null;
                Bar.Value = p.Fraction ?? 0;

                if (p.Stage != stage || spoken.Elapsed.TotalSeconds > 10) { Say(FileWording.Progress(p)); spoken.Restart(); }
                else Status.Text = FileWording.Progress(p);
                stage = p.Stage;
            });

            try
            {
                var report = await DuplicateScan.RunAsync(options, progress, cancel);
                Show(report);
                return FileWording.Summary(report);
            }
            catch (DuplicateFolderException ex) { return ex.Message; }
            catch (OperationCanceledException) { return "Stopped. Nothing was changed."; }
        });
    }

    /// <summary>One thing at a time, with a bar and a Cancel, and a sentence at the end.</summary>
    private async Task Busy(string begin, Func<CancellationToken, Task<string>> work)
    {
        using var working = new CancellationTokenSource();
        _working = working;
        ScanButton.IsEnabled = AddFolder.IsEnabled = SizeBox.IsEnabled = RemoveButton.IsEnabled = Results.IsEnabled = false;
        KeepOldest.IsEnabled = KeepNewest.IsEnabled = ClearTicks.IsEnabled = false;
        Bar.IsIndeterminate = true;
        Ui.ShowIf(Bar, true);
        Ui.ShowIf(CancelButton, true);
        Say(begin);

        var end = string.Empty;
        try
        {
            end = await work(working.Token);
        }
        catch (Exception ex)
        {
            Log.Write($"files: the duplicates page failed: {ex.GetType().Name} {ex.HResult:X8}");
            end = "Something went wrong that Islet did not expect. The log says what.";
        }
        finally
        {
            _working = null;
            Bar.IsIndeterminate = false;
            Ui.ShowIf(Bar, false);
            Ui.ShowIf(CancelButton, false);
            AddFolder.IsEnabled = SizeBox.IsEnabled = Results.IsEnabled = true;
            KeepOldest.IsEnabled = KeepNewest.IsEnabled = ClearTicks.IsEnabled = true;
            ScanButton.IsEnabled = _folders.Count > 0;
            Count();
        }

        Say(end);
    }

    private void Show(DuplicateReport? report)
    {
        Answered();
        _report = report;
        _sets = [.. report?.Groups.Select(g => new DuplicateSet(g, Ticked, () => Say("One copy has to stay, so this one cannot be ticked as well."))) ?? []];
        Results.ItemsSource = _sets.SelectMany(s => s.Rows).ToList();
        Ui.ShowIf(ResultCard, _sets.Count > 0);
        Ui.ShowIf(RemoveButton, _sets.Count > 0);
        Ui.ShowIf(ShowButton, false);
        Count();
    }

    // ---- ticking -----------------------------------------------------------

    private List<DuplicateCopy> Going() => [.. _sets.SelectMany(s => s.Rows).Where(r => r.Ticked).Select(r => r.Copy!)];

    private void Many(Action<DuplicateSet> change)
    {
        _many = true;
        foreach (var set in _sets) change(set);
        _many = false;
        Ticked();
    }

    private void Ticked()
    {
        if (_many) return;

        // A question about other files than the ones ticked now is the wrong question.
        Answered();
        Say(Count());
    }

    private string Count()
    {
        var going = Going();
        RemoveButton.IsEnabled = going.Count > 0 && _working is null;
        return going.Count == 0 ? "Nothing is ticked."
            : $"{FileWording.Files(going.Count)} ticked, {FileWording.Size(going.Sum(c => c.Frees))}.";
    }

    // ---- removing ----------------------------------------------------------

    private void Ask()
    {
        var going = Going();
        if (going.Count == 0 || _working is not null) return;

        QuestionText.Text = $"Move {FileWording.Files(going.Count)} to the Recycle Bin? Each is checked against a copy that stays first. " +
            $"{FileWording.Size(going.Sum(c => c.Frees))} comes back when you empty the bin.";
        AutomationProperties.SetHelpText(KeepButton, QuestionText.Text);
        Ui.ShowIf(Question, true);
        Ui.ShowIf(Actions, false);

        // The answer that changes nothing gets the focus.
        KeepButton.Focus();
    }

    private void Answered()
    {
        Ui.ShowIf(Question, false);
        Ui.ShowIf(Actions, true);
    }

    private async Task RemoveAsync()
    {
        if (_report is not { } report || _working is not null) return;

        var ticked = Going().Select(c => c.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var owner = Window.GetWindow(this) is { } window ? new WindowInteropHelper(window).Handle : IntPtr.Zero;

        await Busy("Moving them to the Recycle Bin\u2026", async cancel =>
        {
            var progress = new Progress<double>(p => { if (_working is not null) { Bar.IsIndeterminate = false; Bar.Value = p; } });
            var result = await Task.Run(() => new DuplicateRemoval(report, _isProtected).Remove(ticked, owner, progress, cancel), CancellationToken.None);

            // What is left of the results, without scanning again: every file is checked again before it goes anyway.
            var gone = result.Removed.Select(c => c.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Show(report with
            {
                Groups = [.. report.Groups.Select(g => new DuplicateGroup(g.Length, g.Hash, [.. g.Copies.Where(c => !gone.Contains(c.Path))]))
                    .Where(g => g.Copies.Count > 1)],
            });

            return Said(result);
        });
    }

    internal static string Said(RemovalResult result)
    {
        var said = result.Removed.Count == 0 ? "Nothing was moved."
            : $"{FileWording.Files(result.Removed.Count)} moved to the Recycle Bin. {FileWording.Size(result.Freed)} comes back when you empty it.";

        foreach (var why in result.Kept.GroupBy(k => k.Why).OrderByDescending(g => g.Count()).Take(4))
            said += $" {FileWording.Files(why.Count())} left: {why.Key}";
        return said;
    }

    private void ShowInExplorer()
    {
        if (Results.SelectedItem is not DuplicateRow { Copy: { } copy }) return;

        try
        {
            // A name cannot hold a quotation mark, so it cannot end the one put round it.
            using var opened = Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{copy.Path}\"") { UseShellExecute = false });
        }
        catch (Win32Exception ex)
        {
            Log.Write($"files: File Explorer would not open ({ex.NativeErrorCode})");
        }
    }

    private void Say(string text) => Ui.Say(Status, text);
}
