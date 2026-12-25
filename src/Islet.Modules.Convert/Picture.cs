// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Islet.Modules.Convert;

/// <summary>A picture that has been opened and not yet decoded: that happens when it is saved, once.</summary>
internal sealed class Picture : IDisposable
{
    private readonly FileStream? _file;

    private Picture(FileStream? file, BitmapSource dots) => (_file, Dots) = (file, dots);

    internal BitmapSource Dots { get; }

    internal BitmapFrame? Frame { get; private init; }

    internal Guid Container { get; private init; }

    internal int FrameCount { get; private init; } = 1;

    internal Orientation Orientation { get; private init; }

    internal ColorContext? Profile { get; private init; }

    internal PictureDetails Details { get; private init; } = new();

    internal PictureParts? Parts { get; private init; }

    /// <summary>Whether saving it as a JPEG loses nothing it had.</summary>
    internal bool IsLossy { get; private init; }

    /// <summary>The file itself, for a copy of it.</summary>
    internal FileStream File => _file ?? throw new InvalidOperationException();

    internal static Picture Open(string path)
    {
        // Nobody can change it under our hands, and nothing here can write to it.
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (file.Length == 0) throw new NotDoneException(Tr("the file is empty"));

            // The colours are left to us: Windows converts them for some formats and not for others.
            // Not decoded now, and the frames of an animation not all at once: OnLoad would hold
            // every one of them.
            var decoder = BitmapDecoder.Create(file, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            if (decoder.Frames.Count == 0) throw new NotDoneException(Tr("there is no picture in the file"));

            var frame = decoder.Frames[0];
            var parts = PictureParts.Read(file);
            var details = PictureDetails.Read(file);
            var container = decoder.CodecInfo?.ContainerFormat ?? Guid.Empty;

            return new Picture(file, frame)
            {
                Frame = frame,
                Container = container,
                FrameCount = decoder.Frames.Count,
                Parts = parts,
                Details = details,

                // Windows leaves the turning to whoever shows the picture, except for HEIC, which
                // it has already turned. Turning that again would be worse than not at all.
                Orientation = parts.Kind == FileKind.Unknown ? default : Orientation.FromExif(details.Orientation),
                Profile = Colours.ProfileOf(frame, file, parts),
                IsLossy = container == Formats.Jpeg || container == Formats.Heic || container == Formats.WebP,
            };
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>A page of a document, which has none of what a photo has.</summary>
    internal static Picture FromPage(BitmapSource page) => new(null, page);

    public void Dispose() => _file?.Dispose();
}
