// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using static Islet.Modules.Capture.Recording.MediaFoundation;

namespace Islet.Modules.Capture.Recording;

/// <summary>
/// Reads pictures back out of a recording, one after another or from a moment on, at any
/// size. Belongs to the thread that made it.
/// </summary>
internal sealed class FilmReader : IDisposable
{
    private readonly ISourceReader _reader;
    private readonly int _stride;

    private FilmReader(ISourceReader reader, int width, int height, int stride, TimeSpan length, (int, int) original, double fps)
    {
        (_reader, Width, Height, _stride, Length, Original, Fps) = (reader, width, height, stride, length, original, fps);
    }

    internal int Width { get; }

    internal int Height { get; }

    /// <summary>The size of the film itself.</summary>
    internal (int Width, int Height) Original { get; }

    internal double Fps { get; }

    internal TimeSpan Length { get; }

    /// <summary>Throws a <see cref="COMException"/> for a file that is not a film Windows can read.</summary>
    /// <param name="mostWidth">Made smaller, in proportion, if it is wider than this. Never larger.</param>
    internal static FilmReader Open(string path, int mostWidth = int.MaxValue)
    {
        Check(MFStartup(MediaFoundation.Version, Lite));
        ISourceReader? reader = null;
        try
        {
            Check(MFCreateAttributes(out var settings, 2));
            settings.SetUInt32(in AdvancedVideoProcessing, 1);
            Check(MFCreateSourceReaderFromURL(path, settings, out reader));
            Release(settings);

            reader.SetStreamSelection(AllStreams, false);
            reader.SetStreamSelection(FirstVideoStream, true);

            reader.GetNativeMediaType(FirstVideoStream, 0, out var native);
            native.GetUInt64(in FrameSize, out var size);
            native.GetUInt64(in FrameRate, out var rate);
            Release(native);

            var original = ((int)(size >> 32), (int)(uint)size);
            var (width, height) = Fit(original, mostWidth);
            var fps = (uint)rate == 0 ? 30 : (rate >> 32) / (double)(uint)rate;

            Check(MFCreateMediaType(out var wanted));
            wanted.SetGuid(in MajorType, in Video);
            wanted.SetGuid(in Subtype, in Rgb32);
            wanted.SetUInt64(in FrameSize, Pair(width, height));

            // A size is in whole pixels, so the shape is a hair out. Windows would make up for
            // it with a black line down the side, unless the pixels are said to be that shape.
            if ((width, height) != original) wanted.SetUInt64(in PixelAspect, Pair(original.Item1 * height, original.Item2 * width));
            Check(reader.SetCurrentMediaType(FirstVideoStream, IntPtr.Zero, wanted));
            Release(wanted);

            reader.GetPresentationAttribute(MediaSource, in Duration, out var length);
            var made = new FilmReader(reader, width, height, width * 4, TimeSpan.FromTicks(length.Number), original, fps);
            reader = null;
            return made;
        }
        catch
        {
            Release(reader);
            _ = MFShutdown();
            throw;
        }
    }

    internal static (int Width, int Height) Fit((int Width, int Height) size, int mostWidth)
    {
        if (size.Width <= mostWidth) return size;
        return (mostWidth & ~1, Math.Max(2, (int)Math.Round((double)size.Height * mostWidth / size.Width) & ~1));
    }

    /// <summary>The next picture and when it is shown, or null at the end.</summary>
    internal (TimeSpan Time, Pixels Picture)? Next()
    {
        if (NextSample() is not var (time, sample)) return null;
        try
        {
            return (time, Copy(sample));
        }
        finally
        {
            Release(sample);
        }
    }

    private (TimeSpan Time, ISample Sample)? NextSample()
    {
        while (true)
        {
            Check(_reader.ReadSample(FirstVideoStream, 0, out _, out var flags, out var time, out var sample));
            if ((flags & EndOfStream) != 0)
            {
                Release(sample);
                return null;
            }

            if (sample is not null) return (TimeSpan.FromTicks(time), sample);
        }
    }

    /// <summary>The picture showing at a moment: the last one that is not after it.</summary>
    internal Pixels? At(TimeSpan moment)
    {
        SeekTo(moment);

        // Finding a place goes to the whole picture before it, and the rest have to be passed.
        ISample? showing = null;
        try
        {
            while (NextSample() is var (time, sample))
            {
                if (time > moment + TimeSpan.FromMilliseconds(1) && showing is not null)
                {
                    Release(sample);
                    break;
                }

                Release(showing);
                showing = sample;
            }

            return showing is null ? null : Copy(showing);
        }
        finally
        {
            Release(showing);
        }
    }

    internal void SeekTo(TimeSpan moment)
    {
        // The very end is after the last picture, and Windows will not go there.
        var last = Length - TimeSpan.FromSeconds(1 / Fps);
        var place = PropVariant.Of(Math.Max(0, Math.Min(moment.Ticks, last.Ticks)));
        _reader.SetCurrentPosition(Guid.Empty, in place);
    }

    private Pixels Copy(ISample sample)
    {
        var picture = Pixels.Blank(Width, Height);
        sample.ConvertToContiguousBuffer(out var buffer);
        try
        {
            buffer.Lock(out var data, out _, out var length);
            try
            {
                var rows = Math.Min(Height, (int)length / _stride);
                Marshal.Copy(data, picture.Data, 0, rows * _stride);
            }
            finally
            {
                buffer.Unlock();
            }
        }
        finally
        {
            Release(buffer);
        }

        picture.MakeOpaque();
        return picture;
    }

    public void Dispose()
    {
        Release(_reader);
        _ = MFShutdown();
    }
}
