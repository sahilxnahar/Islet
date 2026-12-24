// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Core;
using static Islet.Modules.Capture.Recording.MediaFoundation;

namespace Islet.Modules.Capture.Recording;

/// <summary>
/// Cuts the ends off a recording, into a new file. The recording itself is left alone.
///
/// The pictures that are kept are encoded again. Only every sixtieth is whole and the others
/// are changes to the one before, so otherwise a cut could only be made at one of those, up
/// to two seconds from where it was asked for. The sound is copied as it is.
///
/// What comes out is counted before it is called done.
/// </summary>
internal static class FilmTrim
{
    /// <summary>False if it could not be done. Nothing is left behind then.</summary>
    /// <param name="progress">From nothing to one.</param>
    internal static bool Save(string from, string to, TimeSpan start, TimeSpan end, Action<double>? progress, CancellationToken cancel) =>
        Try(from, to, start, end, progress, hardware: true, cancel) ||
        (!cancel.IsCancellationRequested && Try(from, to, start, end, progress, hardware: false, cancel));

    private static bool Try(string from, string to, TimeSpan start, TimeSpan end, Action<double>? progress, bool hardware, CancellationToken cancel)
    {
        var done = false;
        try
        {
            Check(MFStartup(MediaFoundation.Version, Lite));
            try
            {
                var written = Copy(from, to, start.Ticks, end.Ticks, progress, hardware, cancel);
                RecordingFile.Settle(to);
                done = !cancel.IsCancellationRequested && written > 0 && CountPictures(to) == written;
                if (!done && !cancel.IsCancellationRequested) Log.Write("capture: a trimmed recording came out with the wrong number of pictures");
            }
            finally
            {
                _ = MFShutdown();
            }
        }
        catch (Exception ex) when (ex is COMException or System.IO.IOException or UnauthorizedAccessException or InvalidCastException or ArgumentException or NotImplementedException)
        {
            Log.Write($"capture: a recording could not be trimmed (0x{ex.HResult:X8})");
        }

        if (!done) RecordingFile.Discard(to);
        return done;
    }

    private static int Copy(string from, string to, long start, long end, Action<double>? progress, bool hardware, CancellationToken cancel)
    {
        ISourceReader? reader = null;
        ISinkWriter? writer = null;
        try
        {
            Check(MFCreateAttributes(out var settings, 3));
            settings.SetUInt32(in AdvancedVideoProcessing, 1);
            Check(MFCreateSourceReaderFromURL(from, settings, out reader));
            Release(settings);

            Check(MFCreateAttributes(out settings, 2));
            settings.SetGuid(in ContainerType, in OrdinaryMp4);
            settings.SetUInt32(in HardwareTransforms, hardware ? 1u : 0u);
            Check(MFCreateSinkWriterFromURL(to, IntPtr.Zero, settings, out writer));
            Release(settings);

            var film = uint.MaxValue;
            for (var stream = 0u; FilmCopy.TryType(reader, stream) is { } type; stream++)
            {
                type.GetGuid(in MajorType, out var kind);
                reader.SetStreamSelection(stream, true);
                if (kind == Video)
                {
                    film = stream;
                    AddFilm(reader, writer, stream, type);
                }
                else
                {
                    Check(writer.AddStream(type, out _));
                    Check(writer.SetInputMediaType(stream, type, null));
                }

                Release(type);
            }

            Check(writer.BeginWriting());

            // This goes to the whole picture before it. Those in between are read and dropped.
            var place = PropVariant.Of(start);
            reader.SetCurrentPosition(Guid.Empty, in place);
            return Copy(reader, writer, film, start, end, progress, cancel);
        }
        finally
        {
            Release(writer);
            Release(reader);
        }
    }

    private static void AddFilm(ISourceReader reader, ISinkWriter writer, uint stream, IAttributes native)
    {
        native.GetUInt64(in FrameSize, out var size);
        native.GetUInt64(in FrameRate, out var rate);
        var (width, height, fps) = ((int)(size >> 32), (int)(uint)size, Math.Max(1, (int)Math.Round((rate >> 32) / (double)Math.Max(1, (uint)rate))));

        // As grey and colour, which is how it is kept, so that nothing converts it.
        var plain = Mp4Writer.VideoType(in Grey12, width, height, fps);
        Mp4Writer.SayColours(plain);
        Check(reader.SetCurrentMediaType(stream, IntPtr.Zero, plain));

        // A second time through the encoder costs a little, so it is given a little more.
        var bitrate = Math.Max(FilmFormat.For(width, height, fps, RecordingQuality.Balanced, false).Bitrate, TryNumber(native, in AverageBitrate) * 5 / 4);
        var film = Mp4Writer.FilmType(width, height, fps, bitrate);
        Check(writer.AddStream(film, out _));
        Check(MFCreateAttributes(out var encoding, 1));
        encoding.SetUInt32(in PicturesPerGroup, (uint)(fps * 2));
        Check(writer.SetInputMediaType(stream, plain, encoding));
        Release(encoding);
        Release(film);
        Release(plain);
    }

    private static int Copy(ISourceReader reader, ISinkWriter writer, uint film, long start, long end, Action<double>? progress, CancellationToken cancel)
    {
        var (written, zero) = (0, -1L);
        var early = new List<(uint Stream, long Time, ISample Sample)>();

        while (!cancel.IsCancellationRequested)
        {
            Check(reader.ReadSample(AnyStream, 0, out var stream, out var flags, out var time, out var sample));
            var over = (flags & EndOfStream) != 0 || (sample is not null && time >= end);

            if (sample is not null && !over)
            {
                if (stream != film)
                {
                    // Not placed until it is known when the first picture is.
                    if (zero < 0) early.Add((stream, time, sample));
                    else Write(stream, time, sample);
                    continue;
                }

                sample.GetSampleDuration(out var lasts);
                if (time + Math.Max(lasts, 1) > start)
                {
                    if (zero < 0)
                    {
                        zero = time;
                        foreach (var (earlier, at, sound) in early) Write(earlier, at, sound);
                        early.Clear();
                    }

                    Write(stream, time, sample);
                    written++;
                    progress?.Invoke(Math.Clamp((time - start) / (double)(end - start), 0, 1));
                    continue;
                }
            }

            Release(sample);

            // The film decides. What sound there is after its last picture is a hundredth of
            // a second or so, and has been read by then.
            if (over && stream == film) break;
        }

        foreach (var (_, _, sound) in early) Release(sound);
        if (!cancel.IsCancellationRequested && written > 0) Check(writer.DoFinalize());
        return written;

        void Write(uint stream, long time, ISample sample)
        {
            if (time >= zero)
            {
                sample.SetSampleTime(time - zero);
                Check(writer.WriteSample(stream, sample));
            }

            Release(sample);
        }
    }

    private static int TryNumber(IAttributes type, in Guid key)
    {
        try
        {
            type.GetUInt32(in key, out var value);
            return (int)Math.Min(value, 100_000_000);
        }
        catch (COMException)
        {
            return 0;
        }
    }

    /// <summary>Without decoding any of them.</summary>
    private static int CountPictures(string path)
    {
        Check(MFCreateAttributes(out var settings, 1));
        Check(MFCreateSourceReaderFromURL(path, settings, out var reader));
        Release(settings);
        try
        {
            reader.SetStreamSelection(AllStreams, false);
            reader.SetStreamSelection(FirstVideoStream, true);
            for (var count = 0; ;)
            {
                Check(reader.ReadSample(FirstVideoStream, 0, out _, out var flags, out _, out var sample));
                if (sample is not null) count++;
                Release(sample);
                if ((flags & EndOfStream) != 0) return count;
            }
        }
        finally
        {
            Release(reader);
        }
    }
}
