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

    /// <summary>
    /// The clipboard sequence number immediately after this module wrote to the
    /// clipboard itself — rewriting a cleaned link, or putting an original back.
    /// The change notification for that write comes back round through
    /// <see cref="WndProc"/> like any other, and without this it would be cleaned
    /// again, and the undo would be undone, for ever.
    ///
    /// <para>Matching on the sequence number rather than on a time window is exact:
    /// there is no interval during which a real copy by the user could be mistaken
    /// for ours.</para>
    /// </summary>
    private uint _selfWriteSequence;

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

    /// <summary>
    /// Raised for every clipboard change this watcher saw arrive, with the
    /// clipboard sequence number at that instant. It fires whether or not the copy
    /// was kept — a copy from an ignored app or a password box is still a copy we
    /// watched arrive, and it is the one auto-clear has most reason to remove.
    ///
    /// <para>It does not fire for Islet's own writes. "Islet saw it arrive" has to
    /// mean the user put it there.</para>
    /// </summary>
    public event EventHandler<uint>? ClipboardSeen;

    /// <summary>
    /// Told of every copy that is judged, for pasting in order: the entry, or null for one that
    /// is not kept and whether that is because it is private. Nothing about its contents.
    /// </summary>
    internal Action<ClipboardEntry?, bool>? Copied { get; set; }

    /// <summary>Raised when another part of Islet has used the clipboard and put back what was there.</summary>
    internal event Action<uint>? PutBackByIslet;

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
    /// Ignore the next clipboard change, briefly. Used before a write whose content
    /// the watcher would discard anyway — clearing the clipboard — where the only
    /// job is to keep the log and the store out of it.
    ///
    /// <para>Prefer <see cref="NoteSelfWrite"/> for a write that puts real content
    /// on the clipboard: this guard clears itself on the first notification, and one
    /// write raises two.</para>
    /// </summary>
    public void SuppressNextCapture() =>
        _suppressUntil = DateTimeOffset.UtcNow.AddSeconds(2);

    /// <summary>
    /// Records that Islet itself has just written to the clipboard, so the change
    /// notifications for that write are not taken for a fresh copy.
    ///
    /// <para>Call it immediately <i>after</i> the write: the guard is the sequence
    /// number the write produced, and the counter has already moved by the time
    /// SetText returns. One <c>Clipboard.SetText</c> raises two WM_CLIPBOARDUPDATE
    /// messages carrying that same number — measured, not assumed — which is why
    /// this holds until the number moves rather than clearing on the first.</para>
    /// </summary>
    internal void NoteSelfWrite() =>
        _selfWriteSequence = NativeMethods.GetClipboardSequenceNumber();

    /// <summary>
    /// Puts an entry back on the clipboard as Islet's own write. The two belong together:
    /// pasting is not copying, and without the note it would come back as a fresh copy.
    ///
    /// <para>After the write, not before — the guard is the sequence number the write
    /// produced. The time-based guard that used to stand here cleared itself on the first
    /// notification and one write raises two, so the second landed as a fresh copy. For an
    /// ordinary paste that only re-dated the entry; for "paste the original" (Ctrl+Enter)
    /// the dirty link was recorded as a new entry and, with cleaning on, immediately
    /// cleaned again — the feature undoing itself.</para>
    /// </summary>
    internal bool PutBack(ClipboardEntry entry, bool useOriginal = false)
    {
        if (!Paster.Place(entry, useOriginal)) return false;

        NoteSelfWrite();
        return true;
    }

    private void RegisterHotkey()
    {
        if (_source is null) return;

        if (!ClipboardOptions.TryParseHotkey(_options.Hotkey, out var modifiers, out var key) &&
            !ClipboardOptions.TryParseHotkey("Ctrl+Alt+V", out modifiers, out key))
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

    /// <summary>
    /// One clipboard change: decide whether it is ours, record it if it may be
    /// recorded, and tell auto-clear that we watched it happen.
    /// </summary>
    private void Capture()
    {
        if (DateTimeOffset.UtcNow < _suppressUntil)
        {
            _suppressUntil = DateTimeOffset.MinValue;
            return;
        }

        var arriving = NativeMethods.GetClipboardSequenceNumber();

        // Note what this does NOT do: clear the guard on a match.
        //
        // One call to Clipboard.SetText produces more than one WM_CLIPBOARDUPDATE
        // — OLE sets the clipboard and then flushes it, and the shell notifies for
        // both — and they all carry the same sequence number. A guard that cleared
        // itself on the first of them let the second through, and the second one
        // re-cleaned the link the first had just put back. The undo button undid
        // itself, which is exactly the bug the live harness was written to catch.
        //
        // Keeping the guard until the number actually moves is both simpler and
        // exact: the counter never goes backwards, so a stale value can only ever
        // be overtaken, never matched again by a real copy.
        if (_selfWriteSequence != 0 && arriving == _selfWriteSequence) return;

        if (PassingThrough.Has(arriving))
        {
            PutBackByIslet?.Invoke(arriving);
            return;
        }

        _selfWriteSequence = 0;

        try
        {
            Record();
        }
        catch (Exception ex)
        {
            // Note what failed, never what was on the clipboard.
            Log.Write($"clipboard: could not record a copy: {ex.GetType().Name}");
        }

        // Read the number again rather than reusing the one above: Record may have
        // rewritten a link, and what auto-clear has to recognise later is what is
        // on the clipboard now, not what arrived.
        ClipboardSeen?.Invoke(this, NativeMethods.GetClipboardSequenceNumber());
    }

    private void Record()
    {
        var owner = NativeMethods.GetClipboardOwner();
        if (owner == IntPtr.Zero) owner = NativeMethods.GetForegroundWindow();

        var app = ProcessNameOf(owner);

        if (app is not null && _options.IgnoredApps.Contains(app, StringComparer.OrdinalIgnoreCase))
        {
            Copied?.Invoke(null, true);
            return;
        }

        if (LooksLikeAPasswordField(owner))
        {
            Copied?.Invoke(null, true);
            return;
        }

        var data = ReadDataObject();
        if (data is null)
        {
            Copied?.Invoke(null, false);
            return;
        }

        if (!MayBeRecorded(data))
        {
            Copied?.Invoke(null, true);
            return;
        }

        var entry = BuildEntry(data, app);
        if (entry is null)
        {
            // Emptying the clipboard is a change too, and nobody copied anything.
            if (Copied is not null && data.GetFormats(false).Length > 0) Copied(null, false);
            return;
        }

        // Before the store sees it, so the history holds the cleaned link and
        // de-duplicates on it rather than on the version nobody will paste.
        if (_options.CleanLinks) CleanLink(entry);

        _ = _store.Add(entry);
        Copied?.Invoke(entry, false);
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// Rewrites a copied link in place, and on the clipboard, if it carries
    /// tracking parameters.
    ///
    /// <para>The clipboard write comes first and nothing is marked unless it
    /// succeeded. An entry claiming to have been cleaned, over a clipboard still
    /// holding the dirty link, would be a lie told by the one feature whose whole
    /// job is to not quietly change things.</para>
    /// </summary>
    private void CleanLink(ClipboardEntry entry)
    {
        if (entry.Kind != ClipboardEntryKind.Text || entry.Text is null) return;
        if (!UrlCleaner.TryClean(entry.Text, out var cleaned, out var removed)) return;

        var original = entry.Text;
        if (!WriteToClipboard(cleaned)) return;

        entry.Text = cleaned;
        entry.OriginalText = original;
        entry.RemovedParameters = removed;

        // The count, not the link and not the names. A host-scoped parameter name
        // would say which site the user was on.
        Log.Write($"clipboard: cleaned a copied link, {removed.Count} tracking parameter(s) removed");

        if (_options.AnnounceCleanedLinks)
            CleanedLinkToast.Show(removed, () => RestoreToClipboard(original));
    }

    /// <summary>
    /// Puts a string back on the clipboard as Islet's own write, so it is not
    /// treated as a fresh copy. Used by the toast's Undo and by the history
    /// window's "paste the original".
    ///
    /// <para>Note what this deliberately does <i>not</i> do: it does not re-arm
    /// auto-clear. The content is on the clipboard because Islet put it there, not
    /// because the user copied it, so the next auto-clear will find a sequence
    /// number it does not recognise and leave it alone. Erring towards not
    /// destroying things.</para>
    /// </summary>
    internal bool RestoreToClipboard(string text) => WriteToClipboard(text);

    private bool WriteToClipboard(string text)
    {
        try
        {
            WpfClipboard.SetText(text);

            // Read back immediately: SetClipboardData has already bumped the
            // counter by the time SetText returns, and the change notification for
            // it has not been dispatched yet, so this is the value WndProc will see.
            _selfWriteSequence = NativeMethods.GetClipboardSequenceNumber();
            return true;
        }
        catch (Exception ex)
        {
            // Another process holding the clipboard open. The copy stands as it is.
            Log.Write($"clipboard: could not rewrite the clipboard ({ex.GetType().Name})");
            return false;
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
        var file = hash[..16] + ClipboardStore.ImageExtension;

        Directory.CreateDirectory(ClipboardStore.ImageDirectory);
        var path = Path.Combine(ClipboardStore.ImageDirectory, file);
        if (!File.Exists(path)) AtRest.WriteFile(path, bytes);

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
