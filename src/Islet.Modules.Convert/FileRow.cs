// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Windows.Media;

namespace Islet.Modules.Convert;

/// <summary>
/// One line in the window's list: the file, and what became of it.
///
/// The list is the progress report as well as the queue. Showing the same rows
/// before, during and after means nothing jumps about when a conversion finishes,
/// and a failure stays on screen next to the file it belongs to instead of in a
/// dialog that has to be dismissed before the next one can be read.
/// </summary>
public sealed class FileRow : INotifyPropertyChanged
{
    private static readonly Brush Waiting = Frozen("#7C7A8C");
    private static readonly Brush Working = Frozen("#7DD3FC");
    private static readonly Brush Done = Frozen("#86E6A8");
    private static readonly Brush Broken = Frozen("#F0908A");

    private string _status = "waiting";
    private Brush _statusColour = Waiting;

    public FileRow(string path)
    {
        Path = path;
        Name = System.IO.Path.GetFileName(path);
    }

    public string Path { get; }

    public string Name { get; }

    public string Status
    {
        get => _status;
        private set
        {
            if (_status == value) return;
            _status = value;
            Changed(nameof(Status));
        }
    }

    public Brush StatusColour
    {
        get => _statusColour;
        private set
        {
            if (ReferenceEquals(_statusColour, value)) return;
            _statusColour = value;
            Changed(nameof(StatusColour));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void MarkWaiting()
    {
        Status = "waiting";
        StatusColour = Waiting;
    }

    public void MarkWorking()
    {
        Status = "converting…";
        StatusColour = Working;
    }

    public void MarkDone(string detail)
    {
        Status = string.IsNullOrEmpty(detail) ? "done" : detail;
        StatusColour = Done;
    }

    public void MarkFailed(string reason)
    {
        Status = reason;
        StatusColour = Broken;
    }

    private void Changed(string property) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));

    /// <summary>
    /// Frozen brushes can be touched from any thread and are not re-created per row.
    /// A folder of three hundred photos is three hundred rows.
    /// </summary>
    private static SolidColorBrush Frozen(string colour)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colour));
        brush.Freeze();
        return brush;
    }
}
