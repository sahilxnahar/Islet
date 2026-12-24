// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.Capture.Recording;

/// <summary>
/// Cuts the ends off a recording, or saves a short part as a GIF. Both make a new file and
/// neither touches the recording.
/// </summary>
internal sealed class EditWindow : Window, IDisposable
{
    private const int PreviewWidth = 960;

    private readonly string _path;
    private readonly Image _picture = new() { Stretch = Stretch.Uniform };
    private readonly Slider _start;
    private readonly Slider _end;
    private readonly TextBlock _startText = Look.Text("0:00.0");
    private readonly TextBlock _endText = Look.Text("0:00.0");
    private readonly TextBlock _part = Look.Text(string.Empty);
    private readonly TextBlock _status = Look.Spoken("Opening…", "Muted");
    private readonly ProgressBar _progress = new() { Height = 4, Maximum = 1, Visibility = Visibility.Collapsed };
    private readonly ComboBox _width = new() { MinWidth = 150 };
    private readonly Button _trim;
    private readonly Button _gif;
    private readonly Button _show;
    private readonly Button _cancel;

    /// <summary>The film is read on other threads, one at a time.</summary>
    private readonly SemaphoreSlim _turn = new(1);
    private CancellationTokenSource? _work;
    private FilmReader? _film;
    private TimeSpan _wanted;
    private bool _looking;
    private bool _closed;
    private string? _saved;

    internal EditWindow(string path)
    {
        _path = path;

        Title = "Trim a recording";
        Width = 760;
        Height = 640;
        MinWidth = 560;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Look.Dress(this);
        SourceInitialized += (_, _) => DarkTitleBar.Apply(new WindowInteropHelper(this).Handle);

        AutomationProperties.SetName(_picture, "The recording at the place last chosen");
        AutomationProperties.SetName(_progress, "How far it has got");
        _start = Place("Start, in seconds");
        _end = Place("End, in seconds");
        _start.ValueChanged += (_, _) => OnMoved(_start);
        _end.ValueChanged += (_, _) => OnMoved(_end);

        AutomationProperties.SetName(_width, "Width of the GIF");
        foreach (var width in FilmGif.Widths)
            _width.Items.Add(new ComboBoxItem { Content = string.Create(CultureInfo.CurrentCulture, $"{width} pixels wide"), Tag = width });
        _width.SelectedIndex = 1;

        _trim = Look.Button("Save this part", () => _ = SaveAsync(gif: false), "Save this part as a new film", primary: true);
        _gif = Look.Button("Save as GIF", () => _ = SaveAsync(gif: true), "Save this part as an animated GIF");
        _show = Look.Button("Show in folder", () => Capturer.ShowInFolder(_saved ?? _path));
        _cancel = Look.Button("Cancel", () => _work?.Cancel(), "Stop saving");
        _cancel.Visibility = Visibility.Collapsed;

        var frame = new Border { Child = _picture, MinHeight = 160 };
        frame.SetResourceReference(Border.BackgroundProperty, "Sunken");

        var bottom = new StackPanel { Margin = new Thickness(0, Space.Md, 0, 0) };
        bottom.Children.Add(Line("Start", _start, _startText));
        bottom.Children.Add(Line("End", _end, _endText));
        _part.Margin = new Thickness(0, Space.Sm, 0, 0);
        bottom.Children.Add(_part);

        var buttons = new WrapPanel { Margin = new Thickness(0, Space.Md, 0, 0) };
        foreach (var part in (Control[])[_trim, _width, _gif, _show, _cancel])
        {
            part.Margin = new Thickness(0, 0, Space.Sm, Space.Sm);
            part.VerticalAlignment = VerticalAlignment.Center;
            buttons.Children.Add(part);
        }

        bottom.Children.Add(buttons);
        bottom.Children.Add(_progress);
        _status.Margin = new Thickness(0, Space.Sm, 0, 0);
        bottom.Children.Add(_status);

        var root = new DockPanel { Margin = new Thickness(Space.Lg) };
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        root.Children.Add(frame);
        Content = root;
        Allow(false);

        Loaded += async (_, _) => await OpenAsync().ConfigureAwait(true);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || _width.IsDropDownOpen) return;
            e.Handled = true;
            if (_work is not null) _work.Cancel();
            else Close();
        };
        Closed += (_, _) => _ = LetGoAsync();
    }

    internal string Status => _status.Text;

    internal string? Saved => _saved;

    /// <summary>For the checks: as if the sliders had been moved.</summary>
    internal void Choose(TimeSpan start, TimeSpan end) => (_end.Value, _start.Value) = (end.TotalSeconds, start.TotalSeconds);

    internal static void Open(string path)
    {
        var window = new EditWindow(path);
        window.Show();
        window.Activate();
    }

    /// <summary>For a recording from another day.</summary>
    internal static void Choose(string folder)
    {
        var dialog = new OpenFileDialog { Title = "Choose a recording", Filter = "Films|*.mp4", CheckFileExists = true };
        if (folder.Length > 0 && Directory.Exists(folder)) dialog.InitialDirectory = folder;
        if (dialog.ShowDialog() == true) Open(dialog.FileName);
    }

    private static Slider Place(string spoken)
    {
        // An arrow key is a tenth of a second and Page Up a whole one.
        var slider = new Slider { SmallChange = 0.1, LargeChange = 1, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(slider, spoken);
        return slider;
    }

    private static DockPanel Line(string label, Slider slider, TextBlock time)
    {
        var name = Look.Text(label);
        name.Width = 48;
        time.Width = 64;
        time.TextAlignment = TextAlignment.Right;
        name.VerticalAlignment = time.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(name, Dock.Left);
        DockPanel.SetDock(time, Dock.Right);

        var line = new DockPanel { Margin = new Thickness(0, Space.Xs, 0, 0) };
        line.Children.Add(name);
        line.Children.Add(time);
        line.Children.Add(slider);
        return line;
    }

    // ---- looking at it ----

    private async Task OpenAsync()
    {
        try
        {
            _film = await Task.Run(() => FilmReader.Open(_path, PreviewWidth)).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or InvalidCastException or ArgumentException)
        {
            Log.Write($"capture: a recording could not be opened (0x{ex.HResult:X8})");
            Look.Say(_status, "Windows could not open this film.");
            return;
        }

        if (_closed)
        {
            await LetGoAsync().ConfigureAwait(true);
            return;
        }

        var length = _film.Length.TotalSeconds;
        _start.Maximum = _end.Maximum = length;
        _end.Value = length;
        Allow(true);
        Look.Say(_status, $"{Path.GetFileName(_path)} stays as it is. What you save here is a new file.");
        Tell();
        await LookAsync(TimeSpan.Zero).ConfigureAwait(true);
    }

    private void OnMoved(Slider moved)
    {
        // At least a tenth of a second is left between them.
        if (moved == _start && _start.Value > _end.Value - 0.1) _end.Value = Math.Min(_end.Maximum, _start.Value + 0.1);
        if (moved == _end && _end.Value < _start.Value + 0.1) _start.Value = Math.Max(0, _end.Value - 0.1);

        Tell();
        _ = LookAsync(TimeSpan.FromSeconds(moved.Value));
    }

    private TimeSpan From => TimeSpan.FromSeconds(_start.Value);

    private TimeSpan To => TimeSpan.FromSeconds(_end.Value);

    private void Tell()
    {
        _startText.Text = Clock(From);
        _endText.Text = Clock(To);

        var length = To - From;
        var tooLong = length > FilmGif.Longest;
        _part.Text = tooLong
            ? string.Create(CultureInfo.CurrentCulture, $"{Clock(length)} long. A GIF can be up to {FilmGif.Longest.TotalSeconds:0} seconds.")
            : $"{Clock(length)} long.";
        _gif.IsEnabled = _trim.IsEnabled && !tooLong;
    }

    private static string Clock(TimeSpan time) => time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss\.f" : @"m\:ss\.f", CultureInfo.InvariantCulture);

    /// <summary>
    /// Shows a moment. A slider asks for more of them than can be found, so while one is
    /// being looked for only the last that was asked for is remembered.
    /// </summary>
    private async Task LookAsync(TimeSpan moment)
    {
        _wanted = moment;
        if (_looking || _film is null) return;

        _looking = true;
        try
        {
            for (TimeSpan? done = null; done != _wanted && !_closed && _work is null;)
            {
                var looked = _wanted;
                await _turn.WaitAsync().ConfigureAwait(true);
                BitmapSource? found;
                try
                {
                    var film = _film;
                    if (film is null) return;
                    found = await Task.Run(() => film.At(looked)?.ToBitmap()).ConfigureAwait(true);
                }
                finally
                {
                    _turn.Release();
                }

                if (_closed) return;
                if (found is not null) _picture.Source = found;
                done = looked;
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Log.Write($"capture: a moment in a recording could not be shown (0x{ex.HResult:X8})");
        }
        finally
        {
            _looking = false;
        }
    }

    // ---- saving ----

    internal async Task SaveAsync(bool gif)
    {
        if (_work is not null || _film is null) return;

        var (from, to) = (From, To);
        var folder = Path.GetDirectoryName(_path)!;
        var name = Path.GetFileNameWithoutExtension(_path);
        var path = RecordingFile.Free(Path.Combine(folder, gif ? name + ".gif" : name + " (part).mp4"));
        var width = _width.SelectedItem is ComboBoxItem { Tag: int chosen } ? chosen : FilmGif.Widths[1];

        using var work = _work = new CancellationTokenSource();
        Allow(false);
        _cancel.Visibility = _progress.Visibility = Visibility.Visible;
        _cancel.IsEnabled = true;
        _progress.Value = 0;
        Look.Say(_status, "Saving…");

        var shown = 0.0;
        var done = await Task.Run(() => gif
            ? FilmGif.Save(_path, path, from, to, width, Report, work.Token)
            : FilmTrim.Save(_path, path, from, to, Report, work.Token)).ConfigureAwait(true);

        var cancelled = work.IsCancellationRequested;
        _work = null;
        if (_closed) return;

        _cancel.Visibility = _progress.Visibility = Visibility.Collapsed;
        Allow(true);
        Tell();
        if (done) _saved = path;
        Look.Say(_status, done ? $"Saved as {Path.GetFileName(path)}, {Size(path)}"
            : cancelled ? "Cancelled. Nothing was saved."
            : "It could not be saved. Is there room, and may files be made in that folder?");

        void Report(double part)
        {
            // A hundred times is enough.
            if (part - shown < 0.01) return;
            shown = part;
            Dispatcher.BeginInvoke(() => _progress.Value = part);
        }
    }

    private static string Size(string path)
    {
        try
        {
            var megabytes = new FileInfo(path).Length / 1048576.0;
            return string.Create(CultureInfo.CurrentCulture, $"{megabytes:0.0} MB.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "saved.";
        }
    }

    private void Allow(bool on)
    {
        foreach (var control in (Control[])[_start, _end, _width, _trim, _gif]) control.IsEnabled = on;
    }

    private async Task LetGoAsync()
    {
        _closed = true;
        _work?.Cancel();

        await _turn.WaitAsync().ConfigureAwait(true);
        var film = _film;
        _film = null;
        _turn.Release();
        if (film is not null) await Task.Run(film.Dispose).ConfigureAwait(true);
        _picture.Source = null;
        Dispose();
        Tidy.Soon();
    }

    public void Dispose()
    {
        _turn.Dispose();
        _work?.Dispose();
    }
}
