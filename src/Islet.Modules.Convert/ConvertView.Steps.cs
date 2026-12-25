// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Convert;

/// <summary>What the ticks mean, the preview of what comes out, and the list of what a picture says.</summary>
public partial class ConvertView
{
    /// <summary>Twice what the page shows, for screens with small dots.</summary>
    private const int PreviewDots = 900;

    private readonly DispatcherTimer _previewSoon = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _namesSoon = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Dictionary<string, PictureDetails?> _details = new(StringComparer.OrdinalIgnoreCase);

    // Counted up with every request, so that an answer that comes late knows it is.
    private int _preview, _look, _naming;
    private bool _isPreviewing;

    private void ConnectSteps()
    {
        SizeByBox.SelectionChanged += (_, _) =>
        {
            var by = SizeBy();
            SecondSize.Visibility = Shown(by == ResizeBy.Fit);
            SizeUnit.Text = by == ResizeBy.Percent ? Tr("percent") : Tr("pixels");
            AutomationProperties.SetName(FirstSizeBox, by switch
            {
                ResizeBy.Width => Tr("Width, pixels"),
                ResizeBy.Height => Tr("Height, pixels"),
                ResizeBy.Fit => Tr("Largest width, pixels"),
                ResizeBy.Percent => Tr("New size, percent"),
                _ => Tr("Longest side, pixels"),
            });

            // 1920 percent is nobody's wish, and 50 pixels hardly anybody's.
            if (by == ResizeBy.Percent && FirstSizeBox.Text == "1920") FirstSizeBox.Text = "50";
            else if (by != ResizeBy.Percent && FirstSizeBox.Text == "50") FirstSizeBox.Text = "1920";
            ShowPreview();
        };

        foreach (var tick in new[] { SizeTick, LimitTick, TurnTick, MarkTick, DetailsTick })
        {
            tick.Checked += (_, _) => { KeepFormatUnlessChosen(); ShowPreview(); };
            tick.Unchecked += (_, _) => ShowPreview();
        }

        DetailsTick.Checked += (_, _) => LookAtDetails();

        EnlargeTick.Checked += (_, _) => ShowPreview();
        EnlargeTick.Unchecked += (_, _) => ShowPreview();
        MarkText.Checked += (_, _) => ShowPreview();
        MarkPicture.Checked += (_, _) => ShowPreview();
        MarkBrowse.Click += (_, _) => ChooseMark();

        foreach (var box in new[] { FirstSizeBox, SecondSizeBox, MarkTextBox }) box.TextChanged += (_, _) => ShowPreview();
        foreach (var box in new[] { TurnBox, ShapeBox, PlaceBox }) box.SelectionChanged += (_, _) => ShowPreview();
        foreach (var slider in new[] { MarkSize, MarkStrength })
        {
            slider.ValueChanged += (_, _) =>
            {
                ShowMarkNumbers();
                ShowPreview();
            };
        }
    }

    private void ShowMarkNumbers()
    {
        MarkSizeLabel.Text = Tr($"Size: {(int)MarkSize.Value}%");
        MarkStrengthLabel.Text = Tr($"How solid: {(int)MarkStrength.Value}%");
    }

    private ResizeBy SizeBy() => SizeByBox.SelectedIndex switch
    {
        1 => ResizeBy.Width,
        2 => ResizeBy.Height,
        3 => ResizeBy.Fit,
        4 => ResizeBy.Percent,
        _ => ResizeBy.LongestSide,
    };

    private void ChooseMark()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = Tr("The picture to use as a watermark"), Filter = BuildFilter(picturesOnly: true) };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

        _markPath = dialog.FileName;
        MarkPath.Text = Path.GetFileName(_markPath);
        ShowPreview();
    }

    /// <summary>
    /// What is ticked. Null when a number is missing or a mark has nothing to show. A preview
    /// leaves out what is not finished; starting a batch says what is missing.
    /// </summary>
    private PictureSteps? ReadSteps(bool forPreview)
    {
        var steps = PictureSteps.Nothing;
        var isPicture = _target?.Media is null;

        if (SizeTick.IsChecked == true)
        {
            var by = SizeBy();
            var isPercent = by == ResizeBy.Percent;
            if (Number(FirstSizeBox, isPercent ? 1000 : 60000) is { } first && (by != ResizeBy.Fit || Number(SecondSizeBox, 60000) is not null))
            {
                steps = steps with
                {
                    Resize = new Resize(by, first, by == ResizeBy.Fit ? Number(SecondSizeBox, 60000)!.Value : 0, EnlargeTick.IsChecked == true),
                };
            }
            else if (!forPreview)
            {
                return Missing(isPercent ? Tr("Type a percentage from 1 to 1000 for the new size.") : Tr("Type a number of pixels for the new size, such as 1920."), FirstSizeBox);
            }
        }

        if (!isPicture) return steps;

        if (TurnTick.IsChecked == true)
            steps = steps with { Turn = (Turn)TurnBox.SelectedIndex, Shape = (Shape)ShapeBox.SelectedIndex };

        if (LimitTick.IsChecked == true && _target?.Joins != true)
        {
            if (Number(LimitBox, 999_999) is { } most) steps = steps with { MostBytes = (long)most * FileSize.Kilobyte, MayShrink = ShrinkTick.IsChecked == true };
            else if (!forPreview) return Missing(Tr("Type how many KB each file may have, such as 500."), LimitBox);
        }

        if (MarkTick.IsChecked == true)
        {
            var isDrawn = MarkPicture.IsChecked == true;
            if (isDrawn ? _markPath is not null : MarkTextBox.Text.Trim().Length > 0)
            {
                steps = steps with
                {
                    Mark = new Mark(MarkTextBox.Text, isDrawn ? _markPath : null, (MarkPlace)PlaceBox.SelectedIndex, (int)MarkSize.Value, (int)MarkStrength.Value),
                };
            }
            else if (!forPreview)
            {
                return isDrawn
                    ? Missing(Tr("Choose the picture for the watermark."), MarkBrowse)
                    : Missing(Tr("Type the words of the watermark."), MarkTextBox);
            }
        }

        return steps with { RemoveDetails = DetailsTick.IsChecked == true && _target?.Joins != true };
    }

    private PictureSteps? Missing(string what, Control where)
    {
        Say(what);
        where.BringIntoView();
        where.Focus();
        return null;
    }

    private static int? Number(TextBox box, int most) =>
        int.TryParse(box.Text.Trim(), NumberStyles.None, CultureInfo.CurrentCulture, out var number) && number >= 1 && number <= most ? number : null;

    // ---- the preview ----

    private void ConnectPreview()
    {
        _previewSoon.Tick += async (_, _) =>
        {
            _previewSoon.Stop();
            await DrawPreviewAsync().ConfigureAwait(true);
        };

        FileList.SelectionChanged += (_, _) =>
        {
            ShowPreview();
            ShowDetailsOfOne();
        };
        PreviousButton.Click += (_, _) => Step(-1);
        NextButton.Click += (_, _) => Step(1);

        void Step(int by)
        {
            if (_rows.Count == 0) return;
            FileList.SelectedIndex = (Math.Max(0, FileList.SelectedIndex) + by + _rows.Count) % _rows.Count;
            FileList.ScrollIntoView(FileList.SelectedItem);
        }
    }

    /// <summary>A moment after the last change, so that a slider being pulled is drawn once and not forty times.</summary>
    private void ShowPreview()
    {
        _preview++;
        OrderHint.Visibility = Shown(new[] { SizeTick, LimitTick, TurnTick, MarkTick, DetailsTick }.Count(static t => t.IsChecked == true) > 1);

        var isWanted = _rows.Count > 0 && _target?.Media is null &&
            (SizeTick.IsChecked == true || TurnTick.IsChecked == true || MarkTick.IsChecked == true);
        PreviewCard.Visibility = Shown(isWanted);
        _previewSoon.Stop();
        if (isWanted) _previewSoon.Start();
        else PreviewImage.Source = null;
        PreviousButton.IsEnabled = NextButton.IsEnabled = _rows.Count > 1;
    }

    private async Task DrawPreviewAsync()
    {
        // One at a time: two large photos at once is what the rest of this module avoids. The
        // later request is drawn when the earlier one is done.
        if (_isPreviewing) return;
        if ((FileList.SelectedItem ?? _rows.FirstOrDefault()) is not FileRow row || ReadSteps(forPreview: true) is not { } steps) return;

        _isPreviewing = true;
        var asked = _preview;
        try
        {
            var (picture, plan) = await ConvertJob.Aside(() => PictureMaker.Preview(row.Path, steps, PreviewDots, CancellationToken.None)).ConfigureAwait(true);
            if (asked != _preview) return;
            PreviewImage.Source = picture;
            AutomationProperties.SetName(PreviewImage, Tr($"Preview of {row.Name}"));
            PreviewText.Text = Tr($"{row.Name}: {plan.Width} x {plan.Height} pixels");
        }
        catch (Exception ex)
        {
            if (asked != _preview) return;
            PreviewImage.Source = null;
            PreviewText.Text = Tr($"{row.Name}: {ConvertJob.Explain(ex)}");
        }
        finally
        {
            _isPreviewing = false;
            if (asked != _preview) ShowPreview();
        }
    }

    // ---- what the pictures say ----

    /// <summary>Read when somebody ticks the box, and not before: it means opening every file.</summary>
    private async void LookAtDetails()
    {
        if (DetailsTick.IsChecked != true) return;

        var asked = ++_look;
        var paths = _rows.Select(static r => r.Path).Where(p => !_details.ContainsKey(p) && Formats.CanDecodeFile(p)).ToArray();
        if (paths.Length > 0) DetailsSummary.Text = Tr("Looking at what the pictures say…");

        try
        {
            var found = await ConvertJob.Aside(() => ReadAll(paths, () => asked != _look)).ConfigureAwait(true);
            foreach (var (path, details) in found) _details[path] = details;
        }
        catch (Exception ex)
        {
            Log.Write($"convert: the details could not be read ({ex.GetType().Name})");
        }

        if (asked != _look) return;
        ShowDetailsSummary();
        ShowDetailsOfOne();
    }

    private static Dictionary<string, PictureDetails?> ReadAll(string[] paths, Func<bool> isLate)
    {
        var found = new Dictionary<string, PictureDetails?>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            if (isLate()) break;
            found[path] = null;
            try
            {
                // Looking at a file that is only in the cloud would download it.
                const FileAttributes OnlyOnline = (FileAttributes)0x400000 | FileAttributes.Offline;
                if ((File.GetAttributes(path) & OnlyOnline) == 0) found[path] = PictureDetails.Read(path);
            }
            catch (Exception)
            {
                // Cannot be opened, or is no picture. Its line says so when its turn comes.
            }
        }

        return found;
    }

    private void ShowDetailsSummary()
    {
        var all = _rows.Select(r => _details.GetValueOrDefault(r.Path)).OfType<PictureDetails>().ToArray();
        if (all.Length == 0)
        {
            DetailsSummary.Text = Tr("Add pictures to see what is stored in them.");
            return;
        }

        var counts = all.SelectMany(static d => d.Kinds).GroupBy(static k => k).OrderBy(static g => g.Key).Select(static g => Wording.HowMany(g.Key, g.Count())).ToArray();
        DetailsSummary.Text = counts.Length == 0
            ? Plural(all.Length, "There is nothing private in the picture.", $"There is nothing private in any of the {all.Length} pictures.")
            : Plural(all.Length, $"Of {all.Length} picture: {string.Join("; ", counts)}.", $"Of {all.Length} pictures: {string.Join("; ", counts)}.");
    }

    private void ShowDetailsOfOne()
    {
        const int Most = 12;
        if (DetailsTick.IsChecked != true || FileList.SelectedItem is not FileRow row || _details.GetValueOrDefault(row.Path) is not { Found.Count: > 0 } details)
        {
            DetailsOfOne.Text = string.Empty;
            DetailsOfOne.Visibility = Visibility.Collapsed;
            return;
        }

        var lines = details.Found.OrderBy(static d => d.Kind).Take(Most).Select(static d => Wording.Line(d)).Prepend(Tr($"In {row.Name}:"));
        var more = details.Found.Count - Most;
        if (more > 0) lines = lines.Append(Plural(more, $"and {more} more", $"and {more} more"));
        DetailsOfOne.Text = string.Join(Environment.NewLine, lines);
        DetailsOfOne.Visibility = Visibility.Visible;
    }

    // ---- names ----

    private void ConnectNames()
    {
        _namesSoon.Tick += async (_, _) =>
        {
            _namesSoon.Stop();
            await DrawNamesAsync().ConfigureAwait(true);
        };

        NamesTick.Checked += (_, _) => ShowNewNames();
        NamesBox.TextChanged += (_, _) => ShowNewNames();
        AddNameButton.Click += (_, _) => Insert(NamePattern.Name);
        AddNumberButton.Click += (_, _) => Insert(NamePattern.Number);
        AddDateButton.Click += (_, _) => Insert(NamePattern.Date);

        void Insert(string word)
        {
            var at = NamesBox.SelectionStart;
            NamesBox.SelectedText = word;
            NamesBox.SelectionStart = at + word.Length;
            NamesBox.SelectionLength = 0;
            NamesBox.Focus();
        }
    }

    private void ShowNewNames()
    {
        _naming++;
        _namesSoon.Stop();
        if (NamesTick.IsChecked == true) _namesSoon.Start();
    }

    /// <summary>The first and the last, by the same code that will name them.</summary>
    private async Task DrawNamesAsync()
    {
        if (_rows.Count == 0)
        {
            NamesPreview.Text = Tr("Add files to see their new names.");
            return;
        }

        var asked = _naming;
        var (pattern, count) = (NamesBox.Text, _rows.Count);
        var shown = count == 1 ? new[] { (Place: 1, _rows[0].Path) } : [(1, _rows[0].Path), (count, _rows[^1].Path)];
        var target = _target;

        var lines = await ConvertJob.Aside(() => shown.Select(one =>
        {
            var date = NamePattern.WantsDate(pattern) ? ConvertJob.DateOf(one.Path) : default;
            var made = NamePattern.Make(pattern, Path.GetFileNameWithoutExtension(one.Path), one.Place, count, date);
            return (Old: Path.GetFileName(one.Path), New: made + (target is null or { KeepsFormat: true } ? Path.GetExtension(one.Path).ToLowerInvariant() : target.Extension));
        }).ToArray()).ConfigureAwait(true);

        if (asked != _naming) return;
        NamesPreview.Text = string.Join(Environment.NewLine, lines.Select(static l => Tr($"{l.Old} becomes {l.New}")));
    }
}
