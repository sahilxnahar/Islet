// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using System.Windows.Media.Imaging;
using Islet.Core;

namespace Islet.Modules.Clipboard;

public enum ClipboardEntryKind
{
    Text = 0,
    Image = 1,
}

/// <summary>
/// One thing the user copied.
///
/// The same object is both the persisted record and what the list binds to, which
/// keeps the module small. The one rule it has to keep is that an image's pixels
/// never live here: <see cref="ImageFile"/> names a PNG beside clipboard.json and
/// the bitmap is decoded small, on demand, and dropped when the window closes. A
/// history of thirty full-size screenshots held in memory would cost more than the
/// rest of the suite put together.
/// </summary>
public sealed class ClipboardEntry : INotifyPropertyChanged
{
    private bool _isPinned;
    private BitmapSource? _thumbnail;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public ClipboardEntryKind Kind { get; set; }

    /// <summary>The copied text, verbatim. Null for an image entry.</summary>
    public string? Text { get; set; }

    /// <summary>
    /// What was copied, before Islet removed tracking parameters from it. Null —
    /// which is the overwhelming majority of entries — means nothing was changed.
    ///
    /// <para>This is the undo. It is kept in the history file rather than in memory
    /// because "I sent someone that link last Tuesday and they say it is missing
    /// something" is a question that outlives the session, and because an undo that
    /// expires when the app restarts is not an undo. The cost is that the history
    /// holds the tracking parameters the clipboard no longer does — acceptable,
    /// since the history already holds everything else the user copied, under the
    /// same caps and the same "Forget everything" button.</para>
    /// </summary>
    public string? OriginalText { get; set; }

    /// <summary>
    /// The parameter names that were removed, in the order they appeared. Names
    /// only — the values are in <see cref="OriginalText"/> if they are needed, and
    /// this list is the part that is safe to show in a tooltip.
    /// </summary>
    public List<string>? RemovedParameters { get; set; }

    /// <summary>File name — not a path — of the encrypted PNG in the images folder.</summary>
    public string? ImageFile { get; set; }

    /// <summary>
    /// SHA-256 of the PNG bytes, so copying the same screenshot twice moves the
    /// existing entry up the list instead of filling the history with duplicates.
    /// </summary>
    public string? ImageHash { get; set; }

    /// <summary>
    /// The PNG itself, for a picture that is waiting to be pasted in order. Always null in the
    /// history, whose pictures are files, and never saved.
    /// </summary>
    [JsonIgnore]
    internal byte[]? PictureInMemory { get; init; }

    public int ImageWidth { get; set; }

    public int ImageHeight { get; set; }

    /// <summary>
    /// Process name of the app that owned the clipboard, where Windows would say.
    /// Null when it would not — a copy from an elevated app, for one, since an
    /// ordinary process cannot open an elevated one to ask its name.
    /// </summary>
    public string? SourceApp { get; set; }

    public DateTimeOffset CapturedUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>A pinned entry is never trimmed away and sorts above the rest.</summary>
    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (_isPinned == value) return;
            _isPinned = value;
            Notify();
            Notify(nameof(PinGlyph));
            Notify(nameof(PinOpacity));
            Notify(nameof(Spoken));
        }
    }

    // ------------------------------------------------------------------
    // Presentation. These are computed, never stored.

    [JsonIgnore]
    public string Preview => Kind == ClipboardEntryKind.Image
        ? string.Create(CultureInfo.CurrentCulture, $"Image · {ImageWidth} × {ImageHeight}")
        : Summarise(Text);

    [JsonIgnore]
    public string Detail
    {
        get
        {
            var app = string.IsNullOrEmpty(SourceApp) ? "Unknown app" : SourceApp;
            var when = Ago(CapturedUtc);

            if (Kind == ClipboardEntryKind.Image) return $"{app} · {when}";

            var length = Text?.Length ?? 0;
            var lines = Text is null ? 0 : Text.AsSpan().Count('\n') + 1;
            var size = lines > 1
                ? string.Create(CultureInfo.CurrentCulture, $"{lines} lines")
                : string.Create(CultureInfo.CurrentCulture, $"{length} characters");

            // Said in the row's own words as well as shown as a badge. The badge is
            // what catches the eye; this is what the user reads when it does.
            return WasCleaned
                ? $"{app} · {when} · {size} · tracking removed"
                : $"{app} · {when} · {size}";
        }
    }

    /// <summary>
    /// The whole row in one sentence, for a screen reader.
    ///
    /// <para>A ListBoxItem with no name of its own falls back to the bound
    /// object's ToString, which for this class is the words
    /// "Islet.Modules.Clipboard.ClipboardEntry" — announced identically for
    /// every row in the history, which makes the history useless without sight.
    /// The row's template is bound to this instead.</para>
    ///
    /// <para>The order is deliberate: what was copied first, because that is
    /// what the person is looking for, then where it came from and when. The
    /// pin is said in words at the front, because the only thing carrying it on
    /// screen is a star glyph that reads as nothing.</para>
    /// </summary>
    [JsonIgnore]
    public string Spoken => IsPinned ? $"Pinned. {Preview}. {Detail}" : $"{Preview}. {Detail}";

    [JsonIgnore]
    public string PinGlyph => IsPinned ? "★" : "☆";

    [JsonIgnore]
    public double PinOpacity => IsPinned ? 1.0 : 0.25;

    [JsonIgnore]
    public bool IsImage => Kind == ClipboardEntryKind.Image;

    /// <summary>True when this entry's link was rewritten and the original is kept.</summary>
    [JsonIgnore]
    public bool WasCleaned => OriginalText is not null;

    /// <summary>
    /// What the badge says when you hover it. Names the parameters so the claim can
    /// be checked, and names the key, because an undo nobody can find is not one.
    /// </summary>
    [JsonIgnore]
    public string CleanedTooltip
    {
        get
        {
            if (!WasCleaned) return string.Empty;

            var names = RemovedParameters is { Count: > 0 }
                ? string.Join(", ", RemovedParameters)
                : "tracking parameters";

            return $"Islet removed {names} from this link when you copied it.\n" +
                   "Ctrl+Enter pastes the original instead.";
        }
    }

    /// <summary>
    /// Decoded at 96 pixels wide the first time the row scrolls into view, so a long
    /// history that is never looked at costs nothing.
    /// </summary>
    [JsonIgnore]
    public BitmapSource? Thumbnail
    {
        get
        {
            if (_thumbnail is not null || Kind != ClipboardEntryKind.Image) return _thumbnail;

            var path = FullImagePath;
            if (path is null || !File.Exists(path)) return null;

            try
            {
                var bitmap = new BitmapImage();
                using var stream = AtRest.OpenFile(path);
                bitmap.BeginInit();
                bitmap.StreamSource = stream;
                bitmap.DecodePixelWidth = 96;
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bitmap.EndInit();
                bitmap.Freeze();
                _thumbnail = bitmap;
            }
            catch (Exception ex)
            {
                // A thumbnail that will not decode is a missing picture, not a crash.
                Log.Write($"clipboard: thumbnail failed to decode: {ex.Message}");
            }

            return _thumbnail;
        }
    }

    [JsonIgnore]
    public string? FullImagePath =>
        ImageFile is null ? null : Path.Combine(ClipboardStore.ImageDirectory, ImageFile);

    /// <summary>Lets the window hand the decoded bitmaps back when it closes.</summary>
    internal void ReleaseThumbnail() => _thumbnail = null;

    /// <summary>
    /// Whether the search box matches. Ordinal and case-insensitive: this runs on
    /// every keystroke over the whole history, and culture-aware comparison is an
    /// order of magnitude slower for a difference nobody is searching for.
    /// </summary>
    internal bool Matches(string query)
    {
        if (query.Length == 0) return true;

        if (Text is not null && Text.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        if (SourceApp is not null && SourceApp.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;

        // Searching the pre-cleaning text too, so a link is still findable by the
        // part of it Islet took away. Nothing is more annoying than a history that
        // has the thing you copied but cannot find it by what you copied.
        if (OriginalText is not null && OriginalText.Contains(query, StringComparison.OrdinalIgnoreCase))
            return true;

        return Kind == ClipboardEntryKind.Image
            && "image".Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    internal void RefreshTimestampText() => Notify(nameof(Detail));

    // ------------------------------------------------------------------

    /// <summary>
    /// One line for the list: leading space dropped, every run of whitespace — tabs
    /// and newlines included — squeezed to a single space, and cut short. Pasting a
    /// hundred-kilobyte file into a 40-pixel row is how a list gets slow.
    /// </summary>
    private static string Summarise(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "(blank)";

        const int Limit = 220;
        var builder = new System.Text.StringBuilder(Math.Min(text.Length, Limit));
        var lastWasSpace = true;

        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!lastWasSpace) builder.Append(' ');
                lastWasSpace = true;
            }
            else
            {
                builder.Append(ch);
                lastWasSpace = false;
            }

            if (builder.Length >= Limit) return builder.ToString().TrimEnd() + "…";
        }

        return builder.ToString().TrimEnd();
    }

    private static string Ago(DateTimeOffset utc)
    {
        var span = DateTimeOffset.UtcNow - utc;

        return span switch
        {
            { TotalSeconds: < 45 } => "just now",
            { TotalMinutes: < 2 } => "a minute ago",
            { TotalMinutes: < 60 } => string.Create(CultureInfo.CurrentCulture, $"{(int)span.TotalMinutes} min ago"),
            { TotalHours: < 2 } => "an hour ago",
            { TotalHours: < 24 } => string.Create(CultureInfo.CurrentCulture, $"{(int)span.TotalHours} hours ago"),
            { TotalDays: < 2 } => "yesterday",
            { TotalDays: < 30 } => string.Create(CultureInfo.CurrentCulture, $"{(int)span.TotalDays} days ago"),
            _ => utc.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture),
        };
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Notify([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
