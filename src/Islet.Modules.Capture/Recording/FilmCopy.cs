// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Core;
using static Islet.Modules.Capture.Recording.MediaFoundation;

namespace Islet.Modules.Capture.Recording;

/// <summary>
/// Puts a finished recording into an ordinary MP4. Nothing is encoded again: the same picture
/// and sound go into a file with one index instead of many small ones.
///
/// The file written during a recording can be played wherever it stops, and pays for it:
/// Windows says the wrong length for it, and some programs will not take one at all.
/// </summary>
internal static class FilmCopy
{
    /// <summary>False, leaving nothing behind, if it could not be done. The original is not touched.</summary>
    /// <param name="pictures">
    /// How many there have to be, where that is known. A copy with fewer is not one: without
    /// this, a recording once lost its last half second to a file that was not quite closed.
    /// </param>
    internal static bool Rewrite(string from, string to, Func<bool> abandon, long pictures = 0)
    {
        ISourceReader? reader = null;
        ISinkWriter? writer = null;
        var done = false;
        var copied = 0L;

        try
        {
            Check(MFStartup(MediaFoundation.Version, Lite));
            try
            {
                Check(MFCreateAttributes(out var settings, 2));
                Check(MFCreateSourceReaderFromURL(from, settings, out reader));
                settings.SetGuid(in ContainerType, in OrdinaryMp4);
                settings.SetUInt32(in DisableThrottling, 0);
                Check(MFCreateSinkWriterFromURL(to, IntPtr.Zero, settings, out writer));
                Release(settings);

                var (streams, film) = (0u, uint.MaxValue);
                while (TryType(reader, streams) is { } type)
                {
                    type.GetGuid(in MajorType, out var kind);
                    if (kind == Video) film = streams;
                    reader.SetStreamSelection(streams, true);
                    Check(writer.AddStream(type, out _));
                    Check(writer.SetInputMediaType(streams, type, null));
                    Release(type);
                    streams++;
                }

                Check(writer.BeginWriting());
                for (var open = streams; open > 0;)
                {
                    if (abandon()) return false;
                    Check(reader.ReadSample(AnyStream, 0, out var stream, out var flags, out _, out var sample));
                    if (sample is not null)
                    {
                        if (stream == film)
                        {
                            copied++;
                            sample.SetUInt32(in CleanPoint, IsWhole(sample) ? 1u : 0u);
                        }

                        Check(writer.WriteSample(stream, sample));
                        Release(sample);
                    }

                    if ((flags & ReadFailed) != 0) return false;
                    if ((flags & EndOfStream) != 0) open--;
                }

                Check(writer.DoFinalize());
                done = streams > 0 && copied >= pictures;
                if (!done) Log.Write($"capture: a copy of a recording had {copied} pictures of {pictures} and was thrown away");
            }
            finally
            {
                Release(writer);
                Release(reader);
                _ = MFShutdown();
            }
        }
        catch (Exception ex) when (ex is COMException or System.IO.IOException or UnauthorizedAccessException or InvalidCastException or ArgumentException)
        {
            Log.Write($"capture: a recording could not be put in an ordinary file (0x{ex.HResult:X8})");
        }
        finally
        {
            if (!done) RecordingFile.Discard(to);
        }

        return done;
    }

    /// <summary>
    /// Whether a picture can be shown without the ones before it. The file that is being read
    /// says so of the first in each of its pieces, true or not, and a player that believed it
    /// would jump there and find nothing it could draw. The picture itself knows.
    /// </summary>
    private static bool IsWhole(ISample sample)
    {
        sample.GetBufferByIndex(0, out var buffer);
        try
        {
            buffer.Lock(out var data, out _, out var length);
            try
            {
                // The kind is said in the first few hundred bytes, before the picture begins.
                var start = new byte[Math.Min(length, 1024)];
                Marshal.Copy(data, start, 0, start.Length);
                return IsWhole(start);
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
    }

    /// <summary>The parts of a picture each begin with 0, 0, 1 and their kind. Five is a whole one, and one is not.</summary>
    internal static bool IsWhole(ReadOnlySpan<byte> start)
    {
        for (var i = 0; i + 3 < start.Length; i++)
        {
            if (start[i] != 0 || start[i + 1] != 0 || start[i + 2] != 1) continue;
            var kind = start[i + 3] & 31;
            if (kind is 5 or 1) return kind == 5;
        }

        return false;
    }

    internal static IAttributes? TryType(ISourceReader reader, uint stream)
    {
        try
        {
            reader.GetNativeMediaType(stream, 0, out var type);
            return type;
        }
        catch (COMException)
        {
            // There is no such stream: that was the last.
            return null;
        }
    }
}
