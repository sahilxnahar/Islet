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
    private string _status = Tr("waiting");
    private string _statusKey = "Faint";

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
            Changed(nameof(Spoken));
        }
    }

    /// <summary>What a screen reader says for the row.</summary>
    public string Spoken => $"{Name}, {Status}";

    /// <summary>
    /// The palette key the status is drawn in, not the brush itself.
    ///
    /// A row used to hold a frozen brush, which was fine while there was one
    /// palette: a pastel green on charcoal. With two, the row would have gone on
    /// holding the dark theme's colours after Windows went light. The template
    /// turns this key into a DynamicResource, so the lookup happens where the
    /// swap is noticed and a row carries no colour of its own.
    /// </summary>
    public string StatusKey
    {
        get => _statusKey;
        private set
        {
            if (_statusKey == value) return;
            _statusKey = value;
            Changed(nameof(StatusKey));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void MarkWaiting()
    {
        Status = Tr("waiting");
        StatusKey = "Faint";
    }

    public void MarkWorking()
    {
        Status = Tr("working…");
        StatusKey = "Accent";
    }

    public void MarkDone(string detail)
    {
        Status = string.IsNullOrEmpty(detail) ? Tr("done") : detail;
        StatusKey = "Good";
    }

    public void MarkFailed(string reason)
    {
        Status = reason;
        StatusKey = "Bad";
    }

    private void Changed(string property) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
