// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Islet.Core;
using WpfClipboard = System.Windows.Clipboard;

namespace Islet.Modules.Clipboard;

/// <summary>
/// Puts an entry back on the clipboard and pastes it into the window the user came
/// from.
///
/// Synthesising Ctrl+V is the only way to do this that works everywhere. Sending
/// WM_PASTE directly reaches a Win32 edit control and nothing else — not a browser,
/// not Electron, not a XAML app — so the keystroke it is. The sequence matters: the
/// target has to be in the foreground before the keys arrive, or they go wherever
/// the focus happens to be, which could be anything.
/// </summary>
internal static class Paster
{
    /// <summary>
    /// Long enough for the target window to finish activating and start listening,
    /// short enough that nobody notices. Too short and the keystroke lands before
    /// the window has focus and is simply lost.
    /// </summary>
    private static readonly TimeSpan ActivationDelay = TimeSpan.FromMilliseconds(90);

    /// <summary>What writes to the clipboard. Replaced by the checks, which must not.</summary>
    internal static Func<ClipboardEntry, bool, bool> Place { get; set; } = PlaceOnClipboard;

    /// <summary>What goes back to a window and pastes. Also replaced by the checks.</summary>
    internal static Func<IntPtr, bool> Into { get; set; } = PasteInto;

    /// <summary>Copies the entry to the clipboard. Returns false if that failed.</summary>
    /// <param name="entry">The history entry to put back.</param>
    /// <param name="useOriginal">
    /// For an entry whose link Islet cleaned, put back what was copied rather than
    /// what was kept. Ignored when there is no original to go back to.
    /// </param>
    public static bool PlaceOnClipboard(ClipboardEntry entry, bool useOriginal = false)
    {
        try
        {
            if (useOriginal && entry.OriginalText is { } original)
            {
                WpfClipboard.SetText(original);
                return true;
            }

            if (entry.Kind == ClipboardEntryKind.Image)
            {
                var path = entry.FullImagePath;
                if (path is null || !File.Exists(path)) return false;

                var image = new BitmapImage();
                using var stream = AtRest.OpenFile(path);
                image.BeginInit();
                image.StreamSource = stream;
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.EndInit();
                image.Freeze();

                WpfClipboard.SetImage(image);
            }
            else
            {
                if (entry.Text is null) return false;
                WpfClipboard.SetText(entry.Text);
            }

            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"clipboard: could not put an entry back on the clipboard ({ex.GetType().Name})");
            return false;
        }
    }

    /// <summary>
    /// Brings <paramref name="target"/> forward and sends Ctrl+V to it a moment
    /// later. Does nothing if there is no target — the entry is on the clipboard
    /// either way, so the user can still paste it themselves. Returns whether the
    /// target came forward.
    /// </summary>
    public static bool PasteInto(IntPtr target)
    {
        if (target == IntPtr.Zero) return false;

        if (!NativeMethods.SetForegroundWindow(target))
        {
            // Windows refuses this when the calling process is not the foreground
            // one. The entry is already on the clipboard, so the user loses the
            // automatic paste and nothing else.
            Log.Write("clipboard: Windows would not bring the previous window forward");
            return false;
        }

        // A one-shot timer rather than a sleep: this runs on the UI thread, and
        // blocking it here would stop the window we just hid from actually going
        // away, which is the thing giving the target its focus back.
        var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = ActivationDelay };
        timer.Tick += (sender, _) =>
        {
            ((DispatcherTimer)sender!).Stop();
            SendCtrlV();
        };
        timer.Start();
        return true;
    }

    private static void SendCtrlV()
    {
        try
        {
            var inputs = new List<NativeMethods.Input>(8);

            // The user may still be holding the modifiers from the hotkey. Shift+V
            // or Alt+V with Ctrl is a different command in plenty of apps — in some
            // it is paste-as-plain-text — so any stray modifier is released first.
            ReleaseIfDown(inputs, NativeMethods.VkShift);
            ReleaseIfDown(inputs, NativeMethods.VkMenu);
            ReleaseIfDown(inputs, NativeMethods.VkLwin);
            ReleaseIfDown(inputs, NativeMethods.VkRwin);

            inputs.Add(KeyEvent(NativeMethods.VkControl, down: true));
            inputs.Add(KeyEvent(NativeMethods.VkV, down: true));
            inputs.Add(KeyEvent(NativeMethods.VkV, down: false));
            inputs.Add(KeyEvent(NativeMethods.VkControl, down: false));

            var array = inputs.ToArray();
            var sent = NativeMethods.SendInput(
                (uint)array.Length, array,
                System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.Input>());

            if (sent != array.Length) Log.Write("clipboard: the paste keystroke was blocked");
        }
        catch (Exception ex)
        {
            Log.Write($"clipboard: could not send the paste keystroke ({ex.GetType().Name})");
        }
    }

    private static void ReleaseIfDown(List<NativeMethods.Input> inputs, int virtualKey)
    {
        // The high bit of GetAsyncKeyState is "down right now".
        if ((NativeMethods.GetAsyncKeyState(virtualKey) & 0x8000) == 0) return;

        inputs.Add(KeyEvent((ushort)virtualKey, down: false));
    }

    private static NativeMethods.Input KeyEvent(ushort virtualKey, bool down) => new()
    {
        type = NativeMethods.InputKeyboard,
        u = new NativeMethods.InputUnion
        {
            ki = new NativeMethods.KeybdInput
            {
                wVk = virtualKey,
                dwFlags = down ? 0 : NativeMethods.KeyeventfKeyup,
            },
        },
    };
}
