// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Core;
using static Islet.Modules.Capture.Recording.MediaFoundation;

namespace Islet.Modules.Capture.Recording;

/// <summary>What the film is to be.</summary>
/// <param name="Bitrate">Bits a second for the picture.</param>
/// <param name="Scale">The size it is saved at, when that is not the size it is taken at.</param>
internal sealed record FilmFormat(int Width, int Height, int Fps, int Bitrate, bool HasSound, (int Width, int Height)? Scale = null)
{
    /// <summary>The largest the encoders on Windows take.</summary>
    internal const int MostWidth = 4096, MostHeight = 2304;

    internal (int Width, int Height) Saved => Scale ?? (Width, Height);

    /// <summary>
    /// H.264 keeps colour for squares of two pixels, so both sides have to be even, and the
    /// encoders refuse very small pictures. One pixel is lost at most, or black is added.
    /// </summary>
    internal static FilmFormat For(int width, int height, int fps, RecordingQuality quality, bool sound)
    {
        var (w, h) = (Math.Max(Least, width & ~1), Math.Max(Least, height & ~1));
        (int, int)? scale = null;

        var ratio = Math.Min(1, Math.Min((double)MostWidth / w, (double)MostHeight / h));
        if (ratio < 1) scale = ((int)(w * ratio) & ~1, (int)(h * ratio) & ~1);

        var (savedWidth, savedHeight) = scale ?? (w, h);
        var bitsPerPixel = quality switch
        {
            RecordingQuality.Small => 0.05,
            RecordingQuality.High => 0.2,
            _ => 0.1,
        };

        // Twice the frames is not twice the change.
        var rate = savedWidth * (double)savedHeight * 30 * Math.Pow(fps / 30.0, 0.6) * bitsPerPixel;
        return new FilmFormat(w, h, fps, (int)Math.Clamp(rate, 400_000, 60_000_000), sound, scale);
    }

    internal const int Least = 128;
}

/// <summary>
/// Turns pictures and sound into an MP4 file, with the encoder on the graphics card or, if
/// that is refused, the one that comes with Windows.
///
/// The file is written in pieces of a second or two that each stand by themselves. An ordinary
/// MP4 has its index at the end, and one that was never finished cannot be opened at all.
/// </summary>
internal sealed class Mp4Writer : IDisposable
{
    internal const int SoundRate = 48000;
    private const int SoundBytes = 4;
    private const uint Pictures = 10;

    private readonly GraphicsDevice _device;
    private readonly FilmFormat _format;
    private readonly long _frameLength;

    private IDeviceManager? _manager;
    private ISinkWriter? _writer;
    private ISampleAllocator? _pool;
    private byte[] _rows = [];
    private byte[] _converted = [];
    private IntPtr _readable;
    private IntPtr _onCard;
    private IntPtr _black;
    private uint _video, _sound;

    private Mp4Writer(GraphicsDevice device, FilmFormat format)
    {
        _device = device;
        _format = format;
        _frameLength = 10_000_000L / format.Fps;
    }

    /// <summary>
    /// Pictures stay on the graphics card from beginning to end, unless there is no encoder
    /// there or they are small enough for Windows to get the colours wrong.
    /// </summary>
    private bool StaysOnCard => UsesHardware && _format.Saved.Height > Nv12.Tallest;

    internal bool UsesHardware { get; private set; }

    /// <summary>Tries the graphics card first. Throws if neither will.</summary>
    internal static Mp4Writer Open(string path, FilmFormat format, GraphicsDevice device, bool allowHardware = true)
    {
        if (allowHardware && device.IsHardware)
        {
            var first = new Mp4Writer(device, format) { UsesHardware = true };
            try
            {
                first.Begin(path);
                return first;
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException or NotImplementedException)
            {
                Log.Write($"capture: the graphics card's encoder was refused (0x{ex.HResult:X8}), using the one in Windows");
                first.Dispose();
            }
        }

        var second = new Mp4Writer(device, format);
        try
        {
            second.Begin(path);
            return second;
        }
        catch
        {
            second.Dispose();
            throw;
        }
    }

    private void Begin(string path)
    {
        Check(MFCreateAttributes(out var settings, 6));
        settings.SetGuid(in ContainerType, in FragmentedMp4);

        // It would hold up the thread that has the sound to collect. Pictures are limited by
        // the pool instead, and one that finds it empty is left out and counted.
        settings.SetUInt32(in DisableThrottling, 1);
        settings.SetUInt32(in LowLatency, 1);
        settings.SetUInt32(in HardwareTransforms, UsesHardware ? 1u : 0u);

        if (UsesHardware)
        {
            Check(MFCreateDXGIDeviceManager(out var token, out _manager));
            _manager.ResetDevice(_device.Pointer, token);
            settings.SetUnknown(in D3DManager, _manager);
        }

        Check(MFCreateSinkWriterFromURL(path, IntPtr.Zero, settings, out _writer));
        Release(settings);

        var saved = _format.Saved;
        var film = FilmType(saved.Width, saved.Height, _format.Fps, _format.Bitrate);
        Check(_writer.AddStream(film, out _video));
        Release(film);

        // With the fourth byte, though it means nothing: that is how the screen comes, and a
        // copy between the two kinds does nothing at all and says nothing about it.
        var picture = VideoType(StaysOnCard ? Argb32 : Grey12, _format.Width, _format.Height, _format.Fps);
        picture.SetUInt32(in DefaultStride, (uint)(StaysOnCard ? _format.Width * 4 : _format.Width));
        picture.SetUInt32(in SamplesIndependent, 1);
        picture.SetUInt32(in NominalRange, StaysOnCard ? 1u : 2u);
        picture.SetUInt32(in YuvMatrix, 1);

        // Said here as well, because the encoder on a graphics card does not read it in the
        // other place, and leaves twice as long between the pictures that can be jumped to.
        Check(MFCreateAttributes(out var encoding, 1));
        encoding.SetUInt32(in PicturesPerGroup, (uint)(_format.Fps * 2));
        Check(_writer.SetInputMediaType(_video, picture, encoding));
        Release(encoding);

        if (_format.HasSound) AddSound();
        Check(_writer.BeginWriting());

        if (StaysOnCard)
        {
            Check(MFCreateVideoSampleAllocatorEx(in IidAllocatorEx, out _pool));
            _pool.SetDirectXManager(_manager!);
            _pool.InitializeSampleAllocatorEx(2, Pictures, null, picture);
        }
        else
        {
            _readable = _device.CreateReadable(_format.Width, _format.Height);
            _onCard = _device.CreateBlack(_format.Width, _format.Height);
            _rows = new byte[_format.Width * 8];
            _converted = new byte[Nv12.Bytes(_format.Width, _format.Height)];
        }

        Release(picture);
    }

    private void AddSound()
    {
        var aac = SoundType(in Aac);
        aac.SetUInt32(in AverageBytes, 20000);
        Check(_writer!.AddStream(aac, out _sound));
        Release(aac);

        var pcm = SoundType(in Pcm);
        pcm.SetUInt32(in BlockAlignment, SoundBytes);
        pcm.SetUInt32(in AverageBytes, SoundRate * SoundBytes);
        Check(_writer.SetInputMediaType(_sound, pcm, null));
        Release(pcm);
    }

    internal static IAttributes VideoType(in Guid format, int width, int height, int fps)
    {
        Check(MFCreateMediaType(out var type));
        type.SetGuid(in MajorType, in Video);
        type.SetGuid(in Subtype, in format);
        type.SetUInt64(in FrameSize, Pair(width, height));
        type.SetUInt64(in FrameRate, Pair(fps, 1));
        type.SetUInt64(in PixelAspect, Pair(1, 1));
        type.SetUInt32(in InterlaceMode, 2);
        return type;
    }

    /// <summary>What goes in the file.</summary>
    internal static IAttributes FilmType(int width, int height, int fps, int bitrate)
    {
        var film = VideoType(in H264, width, height, fps);
        film.SetUInt32(in AverageBitrate, (uint)bitrate);
        film.SetUInt32(in MediaFoundation.Profile, 100);
        film.SetUInt32(in KeyFrameSpacing, (uint)(fps * 2));
        SayColours(film);
        return film;
    }

    /// <summary>The colours of BT.709, in the narrower range that films use.</summary>
    internal static void SayColours(IAttributes type)
    {
        type.SetUInt32(in NominalRange, 2);
        type.SetUInt32(in YuvMatrix, 1);
        type.SetUInt32(in Primaries, 2);
        type.SetUInt32(in Transfer, 5);
    }

    private static IAttributes SoundType(in Guid format)
    {
        Check(MFCreateMediaType(out var type));
        type.SetGuid(in MajorType, in Audio);
        type.SetGuid(in Subtype, in format);
        type.SetUInt32(in Channels, 2);
        type.SetUInt32(in SamplesPerSecond, SoundRate);
        type.SetUInt32(in BitsPerSample, 16);
        return type;
    }

    /// <summary>
    /// Adds one picture. False when the encoder is so far behind that there was nowhere to
    /// draw it, which leaves the one before it showing for longer.
    /// </summary>
    internal bool WritePicture(long time, ScreenSource source)
    {
        ISample? sample = null;
        try
        {
            if (IsBehind()) return false;

            if (StaysOnCard)
            {
                var result = _pool!.AllocateSample(out sample);
                if (result == NoSampleFree) return false;
                Check(result);
                DrawOnCard(sample!, source);
            }
            else
            {
                sample = DrawInMemory(source);
            }

            sample!.SetSampleTime(time);
            sample.SetSampleDuration(_frameLength);
            Check(_writer!.WriteSample(_video, sample));
            return true;
        }
        finally
        {
            Release(sample);
        }
    }

    /// <summary>
    /// A picture in the computer's own memory is three megabytes, and the encoder will take
    /// as many as it is given whether it can keep up or not.
    /// </summary>
    private bool IsBehind()
    {
        var statistics = new WriterStatistics { Size = (uint)Marshal.SizeOf<WriterStatistics>() };
        return _writer!.GetStatistics(_video, ref statistics) >= 0 && statistics.Received > statistics.Encoded + Pictures;
    }

    private void DrawOnCard(ISample sample, ScreenSource source)
    {
        sample.GetBufferByIndex(0, out var buffer);
        try
        {
            var onCard = (IDxgiBuffer)buffer;
            onCard.GetResource(in IidTexture, out var texture);
            try
            {
                onCard.GetSubresourceIndex(out var index);
                source.DrawTo(texture, index, Black);
            }
            finally
            {
                Marshal.Release(texture);
            }

            buffer.GetMaxLength(out var length);
            buffer.SetCurrentLength(length);
        }
        finally
        {
            Release(buffer);
        }
    }

    private ISample DrawInMemory(ScreenSource source)
    {
        source.DrawTo(_onCard, 0, Black);
        _device.CopyAll(_onCard, _readable);

        var (width, height) = (_format.Width, _format.Height);
        _device.Read(_readable, (rows, pitch) =>
        {
            for (var y = 0; y < height; y += 2)
            {
                Marshal.Copy(rows + (y * pitch), _rows, 0, width * 4);
                Marshal.Copy(rows + ((y + 1) * pitch), _rows, width * 4, width * 4);
                Nv12.TwoRows(
                    _rows.AsSpan(0, width * 4), _rows.AsSpan(width * 4),
                    _converted.AsSpan(y * width, width), _converted.AsSpan((y + 1) * width, width),
                    _converted.AsSpan((height * width) + (y / 2 * width), width));
            }
        });

        Check(MFCreateMemoryBuffer((uint)_converted.Length, out var buffer));
        try
        {
            buffer.Lock(out var data, out _, out _);
            Marshal.Copy(_converted, 0, data, _converted.Length);
            buffer.Unlock();
            buffer.SetCurrentLength((uint)_converted.Length);

            Check(MFCreateSample(out var sample));
            sample.AddBuffer(buffer);
            return sample;
        }
        finally
        {
            Release(buffer);
        }
    }

    private IntPtr Black()
    {
        if (_black == IntPtr.Zero) _black = _device.CreateBlack(_format.Width, _format.Height);
        return _black;
    }

    /// <summary>Adds sound: left and right in turn, sixteen bits each.</summary>
    internal void WriteSound(long time, short[] sound, int frames)
    {
        Check(MFCreateMemoryBuffer((uint)(frames * SoundBytes), out var buffer));
        ISample? sample = null;
        try
        {
            buffer.Lock(out var data, out _, out _);
            Marshal.Copy(sound, 0, data, frames * 2);
            buffer.Unlock();
            buffer.SetCurrentLength((uint)(frames * SoundBytes));

            Check(MFCreateSample(out sample));
            sample.AddBuffer(buffer);
            sample.SetSampleTime(time);
            sample.SetSampleDuration(frames * 10_000_000L / SoundRate);
            Check(_writer!.WriteSample(_sound, sample));
        }
        finally
        {
            Release(sample);
            Release(buffer);
        }
    }

    /// <summary>Waits for the encoder and closes the file.</summary>
    internal void Finish() => Check(_writer!.DoFinalize());

    public void Dispose()
    {
        Release(_writer);
        _writer = null;

        if (_pool is not null)
        {
            try
            {
                _pool.UninitializeSampleAllocator();
            }
            catch (COMException)
            {
                // The device went away. It took the pictures with it.
            }
        }

        Release(_pool);
        Release(_manager);
        _pool = null;
        _manager = null;

        foreach (var texture in (IntPtr[])[_readable, _onCard, _black])
        {
            if (texture != IntPtr.Zero) Marshal.Release(texture);
        }

        _readable = _onCard = _black = IntPtr.Zero;
    }
}
