// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Islet.Core;
using WpfClipboard = System.Windows.Clipboard;

namespace Islet.Modules.Clipboard;

/// <summary>
/// Watches the clipboard and owns the global hotkey.
///
/// Both hang off one message-only window. Watching is push, not poll:
/// <c>AddClipboardFormatListener</c> makes Windows send WM_CLIPBOARDUPDATE when the
/// clipboard actually changes, which costs nothing when nothing is copied. A timer
/// that woke up every few hundred milliseconds to compare the clipboard against
/// what it saw last would keep the CPU out of its idle states all day for the
/// handful of copies a person makes, and on a laptop that is battery life.
///
/// Everything privacy-related happens here, before an entry exists: by the time a
/// <see cref="ClipboardEntry"/> is handed to the store it has already been judged
/// safe to keep.
/// </summary>
internal sealed class ClipboardWatcher : IDisposable
{
    /// <summary>
    /// Set by an app to say "do not record this at all". Presence is the whole
    /// signal — the format carries no data. Password managers set it on every copy.
    /// </summary>
    private const string ExcludeFormat = "ExcludeClipboardContentFromMonitorProcessing";

    /// <summary>
    /// A DWORD: 0 means "keep this out of clipboard history". Windows' own history
    /// honours it and so must anything that calls itself one.
    /// </summary>
    private const string HistoryFormat = "CanIncludeInClipboardHistory";

    /// <summary>
    /// Text past this is a file somebody copied, not a snippet. Keeping it would
    /// cost megabytes per entry for something nobody scrolls a 40-pixel row to read.
    /// </summary>
    private const int MaxTextLength = 256 * 1024;

    /// <summary>
    /// Long edge, in pixels, that a stored screenshot is scaled down to. Full 4K
    /// frames would be several megabytes each and thirty of them a gigabyte.
    /// </summary>
    private const int MaxImageEdge = 1600;

    private const int HotkeyId = 0xC1B;

    private readonly ClipboardOptions _options;
    private readonly ClipboardStore _store;

    private HwndSource? _source;
    private bool _listening;
    private bool _hotkeyRegistered;
    private DateTimeOffset _suppressUntil = DateTimeOffset.MinValue;

    public ClipboardWatcher(ClipboardOptions options, ClipboardStore store)
    {
        _options = options;
        _store = store;
    }

    /// <summary>
    /// Raised when the hotkey is pressed. The argument is the window that had focus
    /// at that instant — the one a paste has to go back to.
    /// </summary>
    public event EventHandler<IntPtr>? HotkeyPressed;

    /// <summary>True when the hotkey could not be claimed, so the UI can say so.</summary>
    public bool HotkeyUnavailable { get; private set; }

    public void Start()
    {
        if (_source is not null) return;

        var parameters = new HwndSourceParameters("Islet clipboard listener")
        {
            ParentWindow = NativeMethods.HwndMessage,
            WindowStyle = 0,
        };

        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);

        _listening = NativeMethods.AddClipboardFormatListener(_source.Handle);
        if (!_listening) Log.Write("clipboard: Windows refused the format listener");

        RegisterHotkey();
    }

    public void Dispose()
    {
        if (_source is null) return;

        if (_listening) _ = NativeMethods.RemoveClipboardFormatListener(_source.Handle);
        if (_hotkeyRegistered) _ = NativeMethods.UnregisterHotKey(_source.Handle, HotkeyId);

        _source.RemoveHook(WndProc);
        _source.Dispose();
        _source = null;
        _listening = false;
        _hotkeyRegistered = false;
    }

    /// <summary>
    /// Re-reads the hotkey from settings. Called when the user changes it, so the
    /// new one works without restarting the app.
    /// </summary>
    public void RefreshHotkey()
    {
        if (_source is null) return;

        if (_hotkeyRegistered)
        {
            _ = NativeMethods.UnregisterHotKey(_source.Handle, HotkeyId);
            _hotkeyRegistered = false;
        }

        RegisterHotkey();
    }

    /// <summary>
    /// Ignore the next clipboard change, briefly. Pasting from the history sets the
    /// clipboard, and recording that would mean every paste looked like a fresh copy
    /// from Islet itself.
    /// </summary>
    public void SuppressNextCapture() =>
        _suppressUntil = DateTimeOffset.UtcNow.AddSeconds(2);

    private void RegisterHotkey()
    {
        if (_source is null) return;

        if (!ClipboardOptions.TryParseHotkey(_options.Hotkey, out var modifiers, out var key) &&
            !ClipboardOptions.TryParseHotkey("Ctrl+Shift+V", out modifiers, out key))
        {
            return;
        }

        _hotkeyRegistered = NativeMethods.RegisterHotKey(
            _source.Handle, HotkeyId, modifiers | NativeMethods.ModNorepeat, key);

        HotkeyUnavailable = !_hotkeyRegistered;

        // The usual cause is another app holding the same combination. Nothing to be
        // done about it from here, but the user needs to know why nothing happens.
        if (!_hotkeyRegistered) Log.Write($"clipboard: could not claim the hotkey '{_options.Hotkey}'");
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case NativeMethods.WmClipboardupdate:
                Capture();
                handled = true;
                break;

            case NativeMethods.WmHotkey when wParam.ToInt32() == HotkeyId:
                HotkeyPressed?.Invoke(this, NativeMethods.GetForegroundWindow());
                handled = true;
                break;

            default:
                break;
        }

        return IntPtr.Zero;
    }

    // ------------------------------------------------------------------

    private void Capture()
    {
        if (DateTimeOffset.UtcNow < _suppressUntil)
        {
            _suppressUntil = DateTimeOffset.MinValue;
            return;
        }

        try
        {
            var owner = NativeMethods.GetClipboardOwner();
            if (owner == IntPtr.Zero) owner = NativeMethods.GetForegroundWindow();

            var app = ProcessNameOf(owner);

            if (app is not null && _options.IgnoredApps.Contains(app, StringComparer.OrdinalIgnoreCase))
                return;

            if (LooksLikeAPasswordField(owner)) return;

            var data = ReadDataObject();
            if (data is null) return;

            if (!MayBeRecorded(data)) return;

            var entry = BuildEntry(data, app);
            if (entry is null) return;

            _ = _store.Add(entry);
        }
        catch (Exception ex)
        {
            // Note what failed, never what was on the clipboard.
            Log.Write($"clipboard: could not record a copy: {ex.GetType().Name}");
        }
    }

    /// <summary>
    /// Another process can hold the clipboard open while we are asked to read it,
    /// and Windows answers with an error rather than waiting. A few short retries
    /// cover it; giving up loses one entry, which is better than blocking the
    /// message loop.
    /// </summary>
    private static IDataObject? ReadDataObject()
    {
        for (var attempt = 0; attempt < 6; attempt++)
        {
            try
            {
                return WpfClipboard.GetDataObject();
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or
                                             System.Runtime.InteropServices.ExternalException)
            {
                Thread.Sleep(15);
            }
        }

        return null;
    }

    /// <summary>
    /// The two formats apps use to mark a copy as private. Both are conventions
    /// rather than enforcement, which is exactly why honouring them matters: a
    /// password manager has no other way to ask.
    /// </summary>
    private static bool MayBeRecorded(IDataObject data)
    {
        try
        {
            if (data.GetDataPresent(ExcludeFormat)) return false;

            if (data.GetDataPresent(HistoryFormat))
            {
                var value = ReadDword(data.GetData(HistoryFormat));

                // Absent or unreadable means "no opinion"; an explicit 0 means no.
                if (value == 0) return false;
            }
        }
        catch (Exception ex)
        {
            // If the marker cannot be read, assume the copy is private. Getting this
            // wrong in the other direction would put a password in the history.
            Log.Write($"clipboard: privacy markers unreadable, skipping this copy ({ex.GetType().Name})");
            return false;
        }

        return true;
    }

    private static int ReadDword(object? value)
    {
        switch (value)
        {
            case int number:
                return number;

            case MemoryStream stream:
            {
                Span<byte> buffer = stackalloc byte[4];
                stream.Position = 0;
                return stream.Read(buffer) == 4 ? BitConverter.ToInt32(buffer) : 1;
            }

            case byte[] bytes when bytes.Length >= 4:
                return BitConverter.ToInt32(bytes, 0);

            default:
                return 1;
        }
    }

    private ClipboardEntry? BuildEntry(IDataObject data, string? app)
    {
        if (data.GetDataPresent(DataFormats.UnicodeText) &&
            data.GetData(DataFormats.UnicodeText) is string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length > MaxTextLength) return null;

            return new ClipboardEntry
            {
                Kind = ClipboardEntryKind.Text,
                Text = text,
                SourceApp = app,
            };
        }

        if (!_options.CaptureImages || !data.GetDataPresent(DataFormats.Bitmap)) return null;

        return BuildImageEntry(app);
    }

    private static ClipboardEntry? BuildImageEntry(string? app)
    {
        var image = WpfClipboard.GetImage();
        if (image is null) return null;

        var scaled = Downscale(image);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(scaled));

        using var buffer = new MemoryStream();
        encoder.Save(buffer);
        var bytes = buffer.ToArray();

        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var file = hash[..16] + ".png";

        Directory.CreateDirectory(ClipboardStore.ImageDirectory);
        var path = Path.Combine(ClipboardStore.ImageDirectory, file);
        if (!File.Exists(path)) File.WriteAllBytes(path, bytes);

        return new ClipboardEntry
        {
            Kind = ClipboardEntryKind.Image,
            ImageFile = file,
            ImageHash = hash,
            ImageWidth = image.PixelWidth,
            ImageHeight = image.PixelHeight,
            SourceApp = app,
        };
    }

    /// <summary>
    /// Shrinks anything bigger than <see cref="MaxImageEdge"/>. The entry still
    /// reports the original dimensions, because that is what the user copied.
    /// </summary>
    private static BitmapSource Downscale(BitmapSource image)
    {
        var longest = Math.Max(image.PixelWidth, image.PixelHeight);
        if (longest <= MaxImageEdge) return image;

        var factor = (double)MaxImageEdge / longest;
        var scaled = new TransformedBitmap(image, new ScaleTransform(factor, factor));
        scaled.Freeze();
        return scaled;
    }

    // ------------------------------------------------------------------

    private static string? ProcessNameOf(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return null;

        try
        {
            _ = NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0) return null;

            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName;
        }
        catch (Exception)
        {
            // An elevated or already-exited process cannot be opened by name from
            // here. The entry simply has no source app, which the list shows plainly.
            return null;
        }
    }

    /// <summary>
    /// True when the control with focus in the copying app is a Win32 password box.
    ///
    /// This catches the classic case — a masked edit control in a desktop app — and
    /// only that case. A password field in a browser or a modern XAML app is drawn
    /// by its own framework and is invisible to Win32, so this is a second line of
    /// defence behind the clipboard format markers, not a substitute for them.
    /// </summary>
    private static bool LooksLikeAPasswordField(IntPtr owner)
    {
        try
        {
            var threadId = NativeMethods.GetWindowThreadProcessId(owner, out _);
            if (threadId == 0) return false;

            var info = new NativeMethods.GuiThreadInfo();
            info.cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.GuiThreadInfo>();
            if (!NativeMethods.GetGUIThreadInfo(threadId, ref info)) return false;

            var focus = info.hwndFocus;
            if (focus == IntPtr.Zero) return false;

            var className = NativeMethods.ClassNameOf(focus);
            var isEdit = className.StartsWith("Edit", StringComparison.OrdinalIgnoreCase) ||
                         className.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase);
            if (!isEdit) return false;

            if ((NativeMethods.GetWindowLong(focus, NativeMethods.GwlStyle) & NativeMethods.EsPassword) != 0)
                return true;

            // Belt and braces: some controls mask without the style bit. The timeout
            // is there because this is a cross-process send and the other app may be
            // busy or hung — Islet must not wait on it.
            _ = NativeMethods.SendMessageTimeout(focus, NativeMethods.EmGetpasswordchar,
                IntPtr.Zero, IntPtr.Zero, NativeMethods.SmtoAbortifhung, 100, out var maskChar);

            return maskChar != IntPtr.Zero;
        }
        catch (Exception ex)
        {
            Log.Write($"clipboard: password-field check failed ({ex.GetType().Name})");
            return false;
        }
    }
}
