// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Convert;

/// <summary>
/// The drop target.
///
/// The shape of this window is the whole argument for the module: on macOS turning a
/// screenshot into a JPEG is a right-click, and on Windows it is a trip through an
/// advertising-funded website that wants your photograph. Drop, pick, convert —
/// nothing is uploaded, and the format list is whatever this machine can honestly do.
///
/// Everything beyond that is behind a tick and takes no room until it is ticked: somebody with
/// one file to convert sees the page they always saw.
/// </summary>
public partial class ConvertView : UserControl, IRetainsWork
{
    private static readonly int[] Sharpness = [96, 150, 300];

    /// <summary>In points: none, a quarter of an inch, and what a word processor leaves.</summary>
    private static readonly double[] Margins = [0, 18, 56.7];

    private readonly ObservableCollection<FileRow> _rows = [];
    private readonly Dictionary<string, FileRow> _byPath = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConvertTarget _same = new("", "", HasQuality: true) { KeepsFormat = true };
    private readonly ConvertTarget _pdf = new("PDF", ".pdf", HasQuality: true) { Joins = true };

    private ConvertTarget? _target;

    /// <summary>Whether somebody picked the format, or it is the one the page began with.</summary>
    private bool _isTargetChosen;

    private string? _outputDirectory;
    private string? _markPath;
    private string? _lastMade;

    // Only what is needed to stop the batch, rather than the token source itself:
    // the source lives and dies inside the one method that runs a batch, which is
    // the only scope in which it is ever valid.
    private Action? _stop;
    private bool _busy;

    public ConvertView()
    {
        InitializeComponent();
        PageText.Translate(this);

        FileList.ItemsSource = _rows;

        // After the translation: a drop-down takes a copy of the words it shows when closed.
        SizeByBox.SelectedIndex = 0;
        TurnBox.SelectedIndex = 0;
        ShapeBox.SelectedIndex = 0;
        PlaceBox.SelectedIndex = (int)MarkPlace.BottomRight;
        PaperBox.SelectedIndex = 0;
        MarginBox.SelectedIndex = 1;
        SharpBox.SelectedIndex = 1;
        NamesBox.Text = $"{NamePattern.Name} {NamePattern.Number}";

        BuildFormatChips();
        ShowWhatApplies();
        ShowMarkNumbers();
        UpdateFileSummary();

        Drop += OnDrop;
        DragOver += OnDragOver;

        ChooseFilesButton.Click += (_, _) => ChooseFiles();
        ClearButton.Click += (_, _) => ClearList();
        RemoveButton.Click += (_, _) => RemoveChosen();
        BrowseButton.Click += (_, _) => ChooseFolder();
        ConvertButton.Click += async (_, _) => await ConvertAllAsync().ConfigureAwait(true);
        CancelButton.Click += (_, _) => _stop?.Invoke();
        ShowButton.Click += (_, _) => ShowInFolder();
        HeifButton.Click += (_, _) => OpenStore();

        SameFolder.Checked += (_, _) => FolderRow.Visibility = Visibility.Collapsed;
        PickedFolder.Checked += (_, _) =>
        {
            FolderRow.Visibility = Visibility.Visible;
            if (_outputDirectory is null) ChooseFolder();
        };

        Quality.ValueChanged += (_, e) =>
            QualityValue.Text = ((int)e.NewValue).ToString(CultureInfo.CurrentCulture);
        QualityValue.Text = ((int)Quality.Value).ToString(CultureInfo.CurrentCulture);

        ConnectSteps();
        ConnectOrder();
        ConnectNames();
        ConnectPreview();
    }

    /// <summary>Sets the page up for what somebody asked for in the command palette.</summary>
    internal void Prepare(ConvertWish wish)
    {
        if (_busy) return;

        var about = wish switch
        {
            ConvertWish.Resize => SizeTick,
            ConvertWish.Details => DetailsTick,
            ConvertWish.Watermark => MarkTick,
            _ => null,
        };

        if (about is null) Choose(_pdf);
        else
        {
            Choose(_same);
            about.IsChecked = true;
        }

        Dispatcher.BeginInvoke(() => (about ?? (FrameworkElement)PdfCard).BringIntoView());
    }

    // ---- formats ----

    /// <summary>
    /// Build the choices from what <see cref="Formats"/> found, not from a list in
    /// this file. A format with no encoder on this machine is never drawn, so there
    /// is no button here that leads to an error message.
    /// </summary>
    private void BuildFormatChips()
    {
        ImageFormats.Children.Add(Chip(_same, Tr("Same as now"), Tr("Keep the format each picture has")));

        foreach (var format in Formats.Writable)
        {
            var target = new ConvertTarget(format.Name, format.Extension, format.HasQuality, Image: format);
            ImageFormats.Children.Add(Chip(target, format.Name, Tr($"Convert to {format.Name}")));
        }

        ImageFormats.Children.Add(Chip(_pdf, Tr("One PDF"), Tr("Join the pictures into one PDF")));

        if (MediaConversion.IsAvailable)
        {
            foreach (var media in MediaConversion.Formats)
            {
                var target = new ConvertTarget(media.Name, media.Extension, media.HasQuality, Media: media);
                var panel = media.IsVideo ? VideoFormats : AudioFormats;
                panel.Children.Add(Chip(target, media.Name, Tr($"Convert to {media.Name}")));
            }

            FfmpegNote.Text = Tr("Audio and video go through ffmpeg, which is already on this computer.");
        }
        else
        {
            MediaSection.Visibility = Visibility.Collapsed;
            FfmpegNote.Text = Tr(
                "Audio and video need ffmpeg, and there is none on this computer. " +
                "Islet will not fetch it for you: if you install it yourself and put it " +
                "on your PATH, those formats appear here next time.");
        }

        HeicNoticeBox.Visibility = Formats.CanReadHeic ? Visibility.Collapsed : Visibility.Visible;

        // PNG is the safe default: lossless, transparent, and readable everywhere.
        var chips = Chips().ToArray();
        (chips.FirstOrDefault(static c => (c.Tag as ConvertTarget)?.Image?.ContainerFormat == Formats.Png) ?? chips[0]).IsChecked = true;
        _isTargetChosen = false;
    }

    private IEnumerable<RadioButton> Chips() =>
        ImageFormats.Children.OfType<RadioButton>().Concat(AudioFormats.Children.OfType<RadioButton>()).Concat(VideoFormats.Children.OfType<RadioButton>());

    // All twenty chips are one choice, printed as three banks of formats under their own
    // headings. The headings are not spoken, so without a name of its own for each, a listener
    // arrowing the group hears twenty bare format names and never the question they answer.
    private RadioButton Chip(ConvertTarget target, string label, string spoken)
    {
        var chip = new RadioButton
        {
            Content = label,
            Tag = target,
            GroupName = "Target",
            Style = (Style)FindResource("Chip"),
        };
        AutomationProperties.SetName(chip, spoken);

        chip.Checked += (_, _) =>
        {
            _target = target;
            _isTargetChosen = true;
            ShowWhatApplies();
            UpdateConvertButton();
            ShowNewNames();
        };

        return chip;
    }

    private void Choose(ConvertTarget target) => Chips().First(c => ReferenceEquals(c.Tag, target)).IsChecked = true;

    /// <summary>
    /// Somebody who ticks "Change the size" for two hundred photos did not ask for PNG, which is
    /// only what the page starts with and would make each of them five times larger.
    /// </summary>
    private void KeepFormatUnlessChosen()
    {
        if (_isTargetChosen) return;
        Choose(_same);
        _isTargetChosen = false;
    }

    private void ShowWhatApplies()
    {
        var isPicture = _target?.Media is null;
        var joins = _target?.Joins == true;

        QualityCard.Visibility = Shown(_target?.HasQuality == true);
        StepsCard.Visibility = Shown(isPicture || _target?.Media?.IsVideo == true);
        StepsForPictures.Visibility = Shown(isPicture);
        EnlargeTick.Visibility = Shown(isPicture);
        LimitTick.IsEnabled = !joins;
        DetailsTick.IsEnabled = !joins;
        if (joins) (LimitTick.IsChecked, DetailsTick.IsChecked) = (false, false);

        PdfCard.Visibility = Shown(joins);
        PagesCard.Visibility = Shown(isPicture && !joins && _rows.Any(static r => PdfSource.Is(r.Path)));
        NamesPanel.Visibility = Shown(!joins);
    }

    private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    // ---- the list ----

    private static void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        // A batch works from a list of its own. Files that arrived now would sit there as if they
        // were part of it.
        if (_busy || e.Data.GetData(DataFormats.FileDrop) is not string[] dropped) return;

        AddFiles(dropped);
        e.Handled = true;
    }

    /// <summary>
    /// Take files, and the contents of a folder dropped on the window — one level
    /// deep. Walking a whole tree from a single drop is the kind of surprise that
    /// ends with four thousand files in a queue nobody asked for.
    /// </summary>
    internal void AddFiles(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    // A folder has things in it nobody meant, and never saw: desktop.ini, for one.
                    // A file dropped by itself is always taken, and says so if it is no good.
                    foreach (var file in Directory.EnumerateFiles(path).Where(IsOurs).Order(ByName)) Add(file);
                }
                else if (File.Exists(path))
                {
                    Add(path);
                }
            }
            catch (Exception ex)
            {
                Log.Write($"convert: could not list a folder ({ex.GetType().Name})");
            }
        }

        if (FileList.SelectedIndex < 0 && _rows.Count > 0) FileList.SelectedIndex = 0;
        UpdateFileSummary();
        LookAtDetails();

        void Add(string path)
        {
            if (_byPath.ContainsKey(path)) return;
            var row = new FileRow(path);
            _byPath[path] = row;
            _rows.Add(row);
        }
    }

    private static readonly string[] MediaEndings =
        [".mp3", ".m4a", ".wav", ".flac", ".ogg", ".opus", ".aac", ".wma", ".mp4", ".mkv", ".webm", ".mov", ".avi", ".wmv", ".m4v", ".flv"];

    private static bool IsOurs(string path) =>
        Formats.CanDecodeFile(path) || PdfSource.Is(path) ||
        (MediaConversion.IsAvailable && MediaEndings.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase));

    /// <summary>As File Explorer sorts: "photo 2" before "photo 10".</summary>
    private static readonly StringComparer ByName = StringComparer.Create(CultureInfo.CurrentCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);

    private void ClearList()
    {
        _rows.Clear();
        _byPath.Clear();
        Say(string.Empty);
        ShowButton.Visibility = Visibility.Collapsed;
        UpdateFileSummary();
        LookAtDetails();
    }

    private void RemoveChosen()
    {
        if (FileList.SelectedItem is not FileRow row || _busy) return;
        var at = FileList.SelectedIndex;
        _byPath.Remove(row.Path);
        _rows.RemoveAt(at);
        FileList.SelectedIndex = Math.Min(at, _rows.Count - 1);
        UpdateFileSummary();
        LookAtDetails();
    }

    private void UpdateFileSummary()
    {
        var any = _rows.Count > 0;

        FileListBox.Visibility = Shown(any);
        ListButtons.Visibility = Shown(any);
        RemoveButton.Visibility = Shown(_rows.Count > 1);
        DropHint.Text = any ? Tr("Drop more here") : Tr("Drop files or a folder here");
        FileCount.Text = any ? Plural(_rows.Count, $"{_rows.Count} file", $"{_rows.Count} files") : string.Empty;

        ShowWhatApplies();
        UpdateConvertButton();
        ShowNewNames();
        ShowPreview();
    }

    private void UpdateConvertButton() =>
        ConvertButton.IsEnabled = _rows.Count > 0 && _target is not null && !_busy;

    private void ConnectOrder()
    {
        void Move(int by)
        {
            var (from, to) = (FileList.SelectedIndex, FileList.SelectedIndex + by);
            if (_busy || from < 0 || to < 0 || to >= _rows.Count) return;
            _rows.Move(from, to);
            FileList.SelectedIndex = to;
            FileList.ScrollIntoView(FileList.SelectedItem);
            ShowNewNames();
        }

        UpButton.Click += (_, _) => Move(-1);
        DownButton.Click += (_, _) => Move(1);
        SortNameButton.Click += (_, _) => Sort(_rows.OrderBy(static r => r.Name, ByName));
        SortDateButton.Click += async (_, _) =>
        {
            if (_busy) return;
            var paths = _rows.Select(static r => r.Path).ToArray();
            var dates = await ConvertJob.Aside(() => paths.ToDictionary(static p => p, ConvertJob.DateOf, StringComparer.OrdinalIgnoreCase)).ConfigureAwait(true);
            if (!_busy) Sort(_rows.OrderBy(r => dates.GetValueOrDefault(r.Path)).ThenBy(static r => r.Name, ByName));
        };
    }

    private void Sort(IOrderedEnumerable<FileRow> order)
    {
        if (_busy) return;
        var chosen = FileList.SelectedItem;
        var sorted = order.ToArray();
        _rows.Clear();
        foreach (var row in sorted) _rows.Add(row);
        FileList.SelectedItem = chosen;
        ShowNewNames();
    }

    // ---- choosing files and folders ----

    private void ChooseFiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Multiselect = true,
            Title = Tr("Files to convert"),
            Filter = BuildFilter(),
        };

        if (dialog.ShowDialog(Window.GetWindow(this)) == true) AddFiles(dialog.FileNames);
    }

    /// <summary>
    /// The "everything we can read" filter is assembled from the decoders WIC
    /// reported, so the dialog shows exactly the files that will actually open.
    /// </summary>
    private static string BuildFilter(bool picturesOnly = false)
    {
        var images = Formats.Images
            .Where(f => f.CanDecode)
            .SelectMany(f => f.Extensions)
            .Select(e => "*" + e.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

        var filter = Tr("Pictures") + "|" + string.Join(";", images);
        if (picturesOnly) return filter;

        filter += "|PDF|*.pdf";
        if (MediaConversion.IsAvailable) filter += "|" + Tr("Audio and video") + "|" + string.Join(";", MediaEndings.Select(static e => "*" + e));
        return filter + "|" + Tr("Every file") + "|*.*";
    }

    private void ChooseFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Tr("Where the converted files go") };

        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

        _outputDirectory = dialog.FolderName;
        FolderPath.Text = _outputDirectory;
    }

    // ---- the batch ----

    private async Task ConvertAllAsync()
    {
        if (_target is not { } target || _rows.Count == 0 || _busy) return;
        if (ReadOptions() is not { } options) return;

        var queue = _rows.ToArray();
        foreach (var row in queue) row.MarkWaiting();
        queue[0].MarkWorking();

        var finished = 0;
        var failed = 0;
        _lastMade = null;
        ShowButton.Visibility = Visibility.Collapsed;

        var progress = new Progress<ConvertOutcome>(outcome =>
        {
            // The files arrive in the order of the queue, one outcome each.
            var row = queue[finished];
            if (outcome.Ok) row.MarkDone(outcome.Message);
            else row.MarkFailed(outcome.Message);

            if (!outcome.Ok) failed++;
            _lastMade = outcome.Output ?? _lastMade;
            finished++;

            ProgressBand.Value = (double)finished / queue.Length;
            if (finished < queue.Length) queue[finished].MarkWorking();
        });

        using var cancellation = new CancellationTokenSource();
        _stop = cancellation.Cancel;
        SetBusy(true);

        try
        {
            var joined = await ConvertJob.RunAsync(
                queue.Select(static r => r.Path).ToArray(), target, options, progress, cancellation.Token).ConfigureAwait(true);

            // The last rows are still on their way here from the other thread.
            await Dispatcher.InvokeAsync(static () => { }, System.Windows.Threading.DispatcherPriority.Background);

            _lastMade = joined ?? _lastMade;
            var done = finished - failed;
            Say(target.Joins
                ? joined is null ? Tr("No PDF was made, because none of the pictures could be used.") : JoinedText(Path.GetFileName(joined), done, failed)
                : failed == 0
                    ? Plural(queue.Length, $"{queue.Length} file is done.", $"All {queue.Length} files are done.")
                    : Plural(done, $"{done} of {queue.Length} files is done.", $"{done} of {queue.Length} files are done.") + " " +
                      Plural(failed, $"{failed} could not be done; its line says why.", $"{failed} could not be done; their lines say why."));
        }
        catch (OperationCanceledException)
        {
            await Dispatcher.InvokeAsync(static () => { }, System.Windows.Threading.DispatcherPriority.Background);
            foreach (var row in queue.Skip(target.Joins ? 0 : finished)) row.MarkWaiting();
            Say(target.Joins
                ? Tr("Stopped. No PDF was made.")
                : Tr($"Stopped after {finished} of {queue.Length}. The files that were done are kept."));
        }
        catch (Exception ex)
        {
            Log.Write($"convert: batch failed: {ex}");
            Say(ConvertJob.Explain(ex));
            foreach (var row in queue.Skip(finished)) row.MarkWaiting();
        }
        finally
        {
            _stop = null;
            SetBusy(false);
            ShowButton.Visibility = Shown(_lastMade is not null);
        }
    }

    private static string JoinedText(string name, int done, int failed)
    {
        var text = Plural(done, $"{done} picture is in {name}.", $"{done} pictures are in {name}.");
        return failed == 0 ? text : text + " " + Plural(failed, $"{failed} could not be used; its line says why.", $"{failed} could not be used; their lines say why.");
    }

    private void Say(string text)
    {
        Status.Text = text;
        if (text.Length > 0) Look.Announce(Status, AutomationLiveSetting.Polite);
    }

    /// <summary>Null when something typed in does not make sense, which is then said.</summary>
    private ConvertOptions? ReadOptions()
    {
        if (ReadSteps(forPreview: false) is not { } steps) return null;

        // Film has two limits and no more, so what was asked for is put in terms of them.
        var (width, height) = steps.Resize switch
        {
            { By: ResizeBy.LongestSide, First: var most } => (most, most),
            { By: ResizeBy.Width, First: var most } => (most, 0),
            { By: ResizeBy.Height, First: var most } => (0, most),
            { By: ResizeBy.Fit, First: var wide, Second: var high } => (wide, high),
            _ => (0, 0),
        };

        if (_target?.Media is not null && steps.Resize.By == ResizeBy.Percent)
        {
            Say(Tr("A percentage works for pictures only. For a film, choose a width or a height."));
            return null;
        }

        return new ConvertOptions((int)Quality.Value, PickedFolder.IsChecked == true ? _outputDirectory : null, width, height)
        {
            Steps = steps,
            Names = NamesTick.IsChecked == true && _target?.Joins != true ? NamesBox.Text : NamePattern.Name,
            Pdf = new PdfOptions((PaperSize)PaperBox.SelectedIndex, Margins[MarginBox.SelectedIndex], PdfNameBox.Text, Sharpness[SharpBox.SelectedIndex]),
        };
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        ProgressBand.Visibility = Shown(busy);
        ProgressBand.Value = 0;
        CancelButton.Visibility = Shown(busy);
        ChooseFilesButton.IsEnabled = !busy;
        ClearButton.IsEnabled = !busy;
        RemoveButton.IsEnabled = !busy;
        UpdateConvertButton();
    }

    /// <summary>Stop a conversion in progress. The host decides when that is.</summary>
    public void CancelWork() => _stop?.Invoke();

    /// <summary>A conversion in flight must outlive the window being closed.</summary>
    public bool IsHoldingWork => _busy;

    private void ShowInFolder()
    {
        if (_lastMade is null) return;
        try
        {
            using var _ = Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_lastMade}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Write($"convert: could not open the folder ({ex.GetType().Name})");
        }
    }

    private static void OpenStore()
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
            Log.Write($"convert: could not open the Store ({ex.Message})");
        }
    }
}
