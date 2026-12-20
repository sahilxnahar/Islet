// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Islet.Core;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;
using Windows.Security.Cryptography;

namespace Islet.Modules.Camera;

/// <summary>
/// A live picture of the camera, floating above everything, for the thirty seconds
/// before a call when you want to know what the other people are about to see.
///
/// <para>
/// <b>What this does not do, deliberately.</b> It never records. There is no file
/// path anywhere in this module, no encoder, no buffer kept beyond the frame being
/// drawn, and <see cref="StreamingCaptureMode.Video"/> means the microphone is
/// never opened — a preview that quietly held an audio stream would light the
/// microphone indicator and deserve every bit of the suspicion that followed. The
/// camera is opened when this window opens and released when it closes, so the
/// hardware indicator light is an honest signal of what Islet is doing.
/// </para>
/// </summary>
public partial class CameraWindow : Window, IDisposable
{
    private MediaCapture? _capture;
    private MediaFrameReader? _reader;
    private WriteableBitmap? _canvas;
    private byte[]? _pixels;
    private readonly CameraOptions _options;
    private bool _closing;

    internal CameraWindow(CameraOptions options)
    {
        _options = options;
        InitializeComponent();

        Width = _options.Width;
        Topmost = _options.AlwaysOnTop;
        MirrorButton.IsChecked = _options.Mirror;
        ApplyMirror();

        // No title bar, so dragging the picture is the only way to move it.
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        };

        // Escape closes, which is what a floating window with no title bar needs
        // in order to be dismissable without a mouse.
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Close(); }
        };

        Loaded += async (_, _) => await StartAsync();
        Closed += (_, _) => Stop();
    }


    /// <summary>
    /// True once a real frame from the device has been drawn. Exposed for the
    /// probe: "the window opened" and "the camera answered" are different claims,
    /// and only the second one says the hardware works.
    /// </summary>
    internal bool HasPicture => _canvas is not null;
    private async System.Threading.Tasks.Task StartAsync()
    {
        try
        {
            var groups = await MediaFrameSourceGroup.FindAllAsync();
            var group =
                groups.FirstOrDefault(g => g.Id == _options.DeviceId) ??
                groups.FirstOrDefault(g => g.SourceInfos.Any(i => i.SourceKind == MediaFrameSourceKind.Color));

            if (group is null) { Fail("No camera is attached to this machine."); return; }

            _capture = new MediaCapture();
            await _capture.InitializeAsync(new MediaCaptureInitializationSettings
            {
                SourceGroup = group,
                SharingMode = MediaCaptureSharingMode.ExclusiveControl,
                MemoryPreference = MediaCaptureMemoryPreference.Cpu,

                // Video only. This is the line that keeps the microphone shut.
                StreamingCaptureMode = StreamingCaptureMode.Video,
            });

            var source = _capture.FrameSources.Values.FirstOrDefault(s =>
                s.Info.SourceKind == MediaFrameSourceKind.Color);
            if (source is null) { Fail("That camera has no colour picture to show."); return; }

            _reader = await _capture.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8);
            _reader.FrameArrived += OnFrame;

            var started = await _reader.StartAsync();
            if (started != MediaFrameReaderStartStatus.Success)
            {
                Fail($"The camera would not start ({started}).");
                return;
            }

            Log.Write($"camera: previewing '{group.DisplayName}'");
        }
        catch (UnauthorizedAccessException)
        {
            // The one failure worth its own words: this is a setting the user can
            // change, and "access denied" alone would send them to the wrong place.
            Fail("Windows is not letting Islet use the camera. " +
                 "Settings \u203A Privacy & security \u203A Camera, and turn on " +
                 "\u201CLet desktop apps access your camera\u201D.");
        }
        catch (Exception ex)
        {
            // In use by another program is the common one, and it arrives as a
            // bare COMException with an unhelpful message, so it is not repeated
            // back to the user verbatim.
            Fail("The camera could not be opened. Another program may be using it.");
            Log.Write($"camera: open failed ({ex.GetType().Name}: {ex.Message})");
        }
    }

    private void Fail(string message)
    {
        if (_closing) return;
        Status.Text = message;
        Status.Visibility = Visibility.Visible;
        LiveDot.Visibility = Visibility.Collapsed;
        LiveText.Text = "Off";
        AutomationProperties.SetName(this, $"Camera preview: {message}");
    }

    private void OnFrame(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
    {
        using var frame = sender.TryAcquireLatestFrame();
        var bitmap = frame?.VideoMediaFrame?.SoftwareBitmap;
        if (bitmap is null) return;

        // Bgra8 was asked for, but a driver may hand back something else; converting
        // an already-correct bitmap would allocate a copy of every frame for nothing.
        SoftwareBitmap? converted = null;
        if (bitmap.BitmapPixelFormat != BitmapPixelFormat.Bgra8 ||
            bitmap.BitmapAlphaMode != BitmapAlphaMode.Premultiplied)
        {
            converted = SoftwareBitmap.Convert(
                bitmap, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        }

        var source = converted ?? bitmap;
        var width = source.PixelWidth;
        var height = source.PixelHeight;
        var needed = width * height * 4;

        // One array for the life of the window, not one per frame. At 30 frames a
        // second a fresh 2.6 MB array per frame is 78 MB a second through the
        // allocator, which is how a preview window ends up blamed for the whole
        // app's memory.
        if (_pixels is null || _pixels.Length != needed) _pixels = new byte[needed];

        var buffer = new Windows.Storage.Streams.Buffer((uint)needed);
        source.CopyToBuffer(buffer);
        CryptographicBuffer.CopyToByteArray(buffer, out var bytes);
        converted?.Dispose();

        Dispatcher.BeginInvoke(() =>
        {
            if (_closing) return;
            if (_canvas is null || _canvas.PixelWidth != width || _canvas.PixelHeight != height)
            {
                _canvas = new WriteableBitmap(width, height, 96, 96, PixelFormats.Pbgra32, null);
                Picture.Source = _canvas;
                Picture.Height = _options.Width * height / width;
                Status.Visibility = Visibility.Collapsed;
            }

            _canvas.WritePixels(new Int32Rect(0, 0, width, height), bytes, width * 4, 0);
        });
    }

    private void OnMirror(object sender, RoutedEventArgs e)
    {
        _options.Mirror = MirrorButton.IsChecked == true;
        _options.Save();
        ApplyMirror();
    }

    private void ApplyMirror() =>
        Picture.RenderTransform = _options.Mirror
            ? new ScaleTransform(-1, 1, Picture.ActualWidth / 2, 0)
            : Transform.Identity;

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// The analyser is right to insist on this, and for a better reason than
    /// tidiness: the disposable this window owns is a camera. A leaked
    /// MediaCapture is not a few bytes, it is a device left open and an indicator
    /// light left on, telling the user they are being watched when they are not.
    /// Closed already calls Stop; this makes the same guarantee available to
    /// anything that disposes the window without closing it.
    /// </summary>
    public void Dispose()
    {
        Stop();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Put the camera down. The order matters: stop the reader before disposing the
    /// capture, or a frame already in flight arrives against a disposed object.
    /// </summary>
    private void Stop()
    {
        _closing = true;
        try
        {
            if (_reader is not null)
            {
                _reader.FrameArrived -= OnFrame;
                _reader.StopAsync().AsTask().Wait(TimeSpan.FromSeconds(2));
                _reader.Dispose();
                _reader = null;
            }

            _capture?.Dispose();
            _capture = null;
            _pixels = null;
            Log.Write("camera: closed, device released");
        }
        catch (Exception ex)
        {
            // The window is going away regardless; a failure here must not stop it,
            // but it is worth knowing about because it means the light may stay on.
            Log.Write($"camera: did not release cleanly ({ex.GetType().Name})");
        }
    }
}
