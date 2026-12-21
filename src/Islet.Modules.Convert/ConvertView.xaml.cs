// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Navigation;
using Islet.Core;

namespace Islet.Modules.Convert;

/// <summary>
/// The drop target.
///
/// The shape of this window is the whole argument for the module: on macOS turning a
/// screenshot into a JPEG is a right-click, and on Windows it is a trip through an
/// advertising-funded website that wants your photograph. Drop, pick, convert —
/// nothing is uploaded, and the format list is whatever this machine can honestly do.
/// </summary>
public partial class ConvertView : UserControl, IRetainsWork
{
    private readonly ObservableCollection<FileRow> _rows = [];
    private readonly Dictionary<string, FileRow> _byPath = new(StringComparer.OrdinalIgnoreCase);

    private ConvertTarget? _target;
    private string? _outputDirectory;

    // Only what is needed to stop the batch, rather than the token source itself:
    // the source lives and dies inside the one method that runs a batch, which is
    // the only scope in which it is ever valid.
    private Action? _stop;
    private bool _busy;


    public ConvertView()
    {
        InitializeComponent();

        FileList.ItemsSource = _rows;
        BuildFormatChips();
        ShowQualityFor(_target);
        UpdateFileSummary();

        Drop += OnDrop;
        DragOver += OnDragOver;

        ChooseFilesButton.Click += (_, _) => ChooseFiles();
        ClearButton.Click += (_, _) => ClearList();
        BrowseButton.Click += (_, _) => ChooseFolder();
        ConvertButton.Click += async (_, _) => await ConvertAllAsync().ConfigureAwait(true);
        CancelButton.Click += (_, _) => _stop?.Invoke();

        LimitSize.Checked += (_, _) => LimitFields.IsEnabled = true;
        LimitSize.Unchecked += (_, _) => LimitFields.IsEnabled = false;

        SameFolder.Checked += (_, _) => FolderRow.Visibility = Visibility.Collapsed;
        PickedFolder.Checked += (_, _) =>
        {
            FolderRow.Visibility = Visibility.Visible;
            if (_outputDirectory is null) ChooseFolder();
        };

        Quality.ValueChanged += (_, e) =>
            QualityValue.Text = ((int)e.NewValue).ToString(CultureInfo.CurrentCulture);
        QualityValue.Text = ((int)Quality.Value).ToString(CultureInfo.CurrentCulture);

        HeifLink.RequestNavigate += OnHeifLink;
        HeifLink.Click += OnHeifLink;
    }

    /// <summary>
    /// Build the choices from what <see cref="Formats"/> found, not from a list in
    /// this file. A format with no encoder on this machine is never drawn, so there
    /// is no button here that leads to an error message.
    /// </summary>
    private void BuildFormatChips()
    {
        foreach (var format in Formats.Writable)
        {
            var target = new ConvertTarget(format.Name, format.Extension, format.HasQuality, Image: format);
            ImageFormats.Children.Add(Chip(target, format.Name));
        }

        if (MediaConversion.IsAvailable)
        {
            foreach (var media in MediaConversion.Formats)
            {
                var target = new ConvertTarget(media.Name, media.Extension, media.HasQuality, Media: media);
                var panel = media.IsVideo ? VideoFormats : AudioFormats;
                panel.Children.Add(Chip(target, media.Name));
            }

            FfmpegNote.Text = "Audio and video go through ffmpeg, which is already on this machine.";
        }
        else
        {
            MediaSection.Visibility = Visibility.Collapsed;
            FfmpegNote.Text =
                "Audio and video need ffmpeg, and there is none on this machine. " +
                "Islet will not fetch it for you: if you install it yourself and put it " +
                "on your PATH, those formats appear here next time.";
        }

        HeicNoticeBox.Visibility = Formats.CanReadHeic ? Visibility.Collapsed : Visibility.Visible;

        // PNG is the safe default: lossless, transparent, and readable everywhere.
        var first = ImageFormats.Children.OfType<RadioButton>().ToArray();
        var preferred = first.FirstOrDefault(
            c => string.Equals((c.Tag as ConvertTarget)?.Name, "PNG", StringComparison.Ordinal))
            ?? first.FirstOrDefault();

        if (preferred is not null) preferred.IsChecked = true;
    }

    private RadioButton Chip(ConvertTarget target, string label)
    {
        var chip = new RadioButton
        {
            Content = label,
            Tag = target,
            GroupName = "Target",
            Style = (Style)FindResource("Chip"),
        };

        // All twenty chips are one choice, printed as three banks of formats under
        // their own headings. The headings are not spoken, so without this a listener
        // arrowing the group hears twenty bare format names and never the question
        // they answer.
        AutomationProperties.SetName(chip, "Convert to " + label);

        chip.Checked += (sender, _) =>
        {
            _target = (ConvertTarget?)((RadioButton)sender).Tag;
            ShowQualityFor(_target);
            UpdateConvertButton();
        };

        return chip;
    }

    private void ShowQualityFor(ConvertTarget? target) =>
        QualityCard.Visibility = target?.HasQuality == true ? Visibility.Visible : Visibility.Collapsed;

    private static void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] dropped) return;

        AddFiles(dropped);
        e.Handled = true;
    }

    /// <summary>
    /// Take files, and the contents of a folder dropped on the window — one level
    /// deep. Walking a whole tree from a single drop is the kind of surprise that
    /// ends with four thousand files in a queue nobody asked for.
    /// </summary>
    private void AddFiles(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    AddFiles(Directory.EnumerateFiles(path));
                    continue;
                }

                if (!File.Exists(path) || _byPath.ContainsKey(path)) continue;

                var row = new FileRow(path);
                _byPath[path] = row;
                _rows.Add(row);
            }
            catch (Exception ex)
            {
                Core.Log.Write($"convert: could not list {path}: {ex.Message}");
            }
        }

        UpdateFileSummary();
    }

    private void ClearList()
    {
        _rows.Clear();
        _byPath.Clear();
        UpdateFileSummary();
        Status.Text = string.Empty;
    }

    private void UpdateFileSummary()
    {
        var any = _rows.Count > 0;

        FileListBox.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        DropHint.Text = any ? "Drop more here" : "Drop files here";
        FileCount.Text = any
            ? string.Create(CultureInfo.CurrentCulture, $"{_rows.Count} file{(_rows.Count == 1 ? "" : "s")}")
            : string.Empty;

        UpdateConvertButton();
    }

    private void UpdateConvertButton() =>
        ConvertButton.IsEnabled = _rows.Count > 0 && _target is not null && !_busy;

    private void ChooseFiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Multiselect = true,
            Title = "Files to convert",
            Filter = BuildFilter(),
        };

        if (dialog.ShowDialog(Window.GetWindow(this)) == true) AddFiles(dialog.FileNames);
    }

    /// <summary>
    /// The "everything we can read" filter is assembled from the decoders WIC
    /// reported, so the dialog shows exactly the files that will actually open.
    /// </summary>
    private static string BuildFilter()
    {
        var images = Formats.Images
            .Where(f => f.CanDecode)
            .SelectMany(f => f.Extensions)
            .Select(e => "*" + e.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

        var pattern = string.Join(";", images);
        var filter = $"Images|{pattern}";

        if (MediaConversion.IsAvailable)
        {
            filter += "|Audio and video|*.mp3;*.m4a;*.wav;*.flac;*.ogg;*.opus;*.aac;*.wma;" +
                      "*.mp4;*.mkv;*.webm;*.mov;*.avi;*.wmv;*.m4v;*.flv";
        }

        return filter + "|Every file|*.*";
    }

    private void ChooseFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Where the converted files go" };

        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

        _outputDirectory = dialog.FolderName;
        FolderPath.Text = _outputDirectory;
    }

    private async Task ConvertAllAsync()
    {
        if (_target is not { } target || _rows.Count == 0) return;

        var options = ReadOptions();
        var queue = _rows.ToArray();
        foreach (var row in queue) row.MarkWaiting();
        queue[0].MarkWorking();

        var finished = 0;
        var failed = 0;

        var progress = new Progress<ConvertOutcome>(outcome =>
        {
            if (_byPath.TryGetValue(outcome.Source, out var row))
            {
                if (outcome.Ok) row.MarkDone(outcome.Message);
                else row.MarkFailed(outcome.Message);
            }

            if (!outcome.Ok) failed++;
            finished++;

            ProgressBand.Value = (double)finished / queue.Length;
            if (finished < queue.Length) queue[finished].MarkWorking();
        });

        using var cancellation = new CancellationTokenSource();
        _stop = cancellation.Cancel;
        _busy = true;
        SetBusy(true);

        try
        {
            var token = cancellation.Token;
            await Task.Run(
                () => ConvertJob.Run(queue.Select(r => r.Path), target, options, progress, token),
                token).ConfigureAwait(true);

            Status.Text = failed == 0
                ? string.Create(CultureInfo.CurrentCulture, $"Converted {finished} of {queue.Length}.")
                : string.Create(CultureInfo.CurrentCulture, $"Converted {finished - failed} of {queue.Length}; {failed} could not be done.");
        }
        catch (OperationCanceledException)
        {
            Status.Text = string.Create(CultureInfo.CurrentCulture, $"Stopped after {finished} of {queue.Length}.");
            foreach (var row in queue.Skip(finished)) row.MarkWaiting();
        }
        catch (Exception ex)
        {
            Core.Log.Write($"convert: batch failed: {ex}");
            Status.Text = "Something went wrong — the log has the detail.";
        }
        finally
        {
            _stop = null;
            _busy = false;
            SetBusy(false);
        }
    }

    private ConvertOptions ReadOptions()
    {
        var directory = PickedFolder.IsChecked == true ? _outputDirectory : null;

        var width = 0;
        var height = 0;
        if (LimitSize.IsChecked == true)
        {
            _ = int.TryParse(MaxWidthBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out width);
            _ = int.TryParse(MaxHeightBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out height);
        }

        return new ConvertOptions((int)Quality.Value, directory, Math.Max(0, width), Math.Max(0, height));
    }

    private void SetBusy(bool busy)
    {
        ProgressBand.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        ProgressBand.Value = 0;
        CancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        ChooseFilesButton.IsEnabled = !busy;
        ClearButton.IsEnabled = !busy;
        UpdateConvertButton();
    }

    /// <summary>Stop a conversion in progress. The host decides when that is.</summary>
    public void CancelWork() => _stop?.Invoke();

    /// <summary>A conversion in flight must outlive the window being closed.</summary>
    public bool IsHoldingWork => _busy;

    private void OnHeifLink(object sender, RoutedEventArgs e)
    {
        try
        {
            // Hands the URI to the Store app. Islet makes no request of its own.
            using var _ = Process.Start(new ProcessStartInfo(Formats.HeifExtensionsUri)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            Core.Log.Write($"convert: could not open the Store ({ex.Message})");
        }

        if (e is RequestNavigateEventArgs navigate) navigate.Handled = true;
    }
}
