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
                if (entry.PictureInMemory is null && (path is null || !File.Exists(path))) return false;

                var image = new BitmapImage();
                using var stream = entry.PictureInMemory is { } picture ? new MemoryStream(picture, writable: false) : AtRest.OpenFile(path!);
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

    /// <summary>Pastes while the keys of a shortcut may still be held. Also replaced by the checks.</summary>
    internal static Action<IntPtr, Action<bool>> Next { get; set; } = PasteNext;

    /// <summary>
    /// For pasting in order, where somebody holds Ctrl, Alt and Shift and taps the last key once
    /// for each. <see cref="SendCtrlV"/> lets go of those keys for them, and the second tap
    /// would then be a letter. Here they are down again afterwards, as they are on the desk.
    ///
    /// <para>If V is the key that was tapped, it waits for it to come up. A V sent while V is
    /// down counts as a repeat, and leaves Windows thinking it was let go, so that holding it
    /// a little too long would paste again and again.</para>
    /// </summary>
    private static void PasteNext(IntPtr target, Action<bool> done)
    {
        var moved = NativeMethods.GetForegroundWindow() != target;
        if (moved && !NativeMethods.SetForegroundWindow(target))
        {
            Log.Write("clipboard: Windows would not bring the previous window forward");
            done(false);
            return;
        }

        if (!moved && !IsDown(NativeMethods.VkV))
        {
            done(SendHeld());
            return;
        }

        var began = System.Diagnostics.Stopwatch.GetTimestamp();
        var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) =>
        {
            var waited = System.Diagnostics.Stopwatch.GetElapsedTime(began);
            if (moved && waited < ActivationDelay) return;
            if (IsDown(NativeMethods.VkV) && waited < Patience) return;

            timer.Stop();
            done(!IsDown(NativeMethods.VkV) && NativeMethods.GetForegroundWindow() == target && SendHeld());
        };
        timer.Start();
    }

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    private static bool SendHeld()
    {
        var keys = KeysFor([.. Held.Where(IsDown)]);
        var inputs = keys.Select(static key => KeyEvent((ushort)key.Key, key.Down)).ToArray();
        for (var i = 0; i < inputs.Length; i++)
        {
            // The right-hand Ctrl and Alt and both Windows keys are told apart by this alone.
            if (keys[i].Key is VkRightControl or VkRightMenu or NativeMethods.VkLwin or NativeMethods.VkRwin) inputs[i].u.ki.dwFlags |= ExtendedKey;
        }

        if (NativeMethods.SendInput((uint)inputs.Length, inputs, System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.Input>()) == inputs.Length) return true;

        Log.Write("clipboard: the paste keystroke was blocked");
        return false;
    }

    /// <summary>
    /// Ctrl+V with nothing else held, and then the held keys down again. All in one call, so that
    /// nothing somebody does can come in between.
    /// </summary>
    internal static List<(int Key, bool Down)> KeysFor(IReadOnlyList<int> held)
    {
        var control = held.Any(static key => key is VkLeftControl or VkRightControl);
        var others = held.Where(static key => key is not (VkLeftControl or VkRightControl)).ToList();
        var keys = new List<(int, bool)>(16);

        // Ctrl first: Alt or the Windows key going up by itself opens a menu.
        if (!control) keys.Add((VkLeftControl, true));
        keys.AddRange(others.Select(static key => (key, false)));
        keys.Add((NativeMethods.VkV, true));
        keys.Add((NativeMethods.VkV, false));

        // Not the Windows key. Down and up again with nothing in between is the Start menu.
        var again = others.Where(static key => key is not (NativeMethods.VkLwin or NativeMethods.VkRwin)).ToList();
        keys.AddRange(again.Select(static key => (key, true)));
        if (again.Count > 0)
        {
            // A key that does nothing, or Alt and Shift coming up would change the keyboard's language.
            keys.Add((VkNothing, true));
            keys.Add((VkNothing, false));
        }

        if (!control) keys.Add((VkLeftControl, false));
        return keys;
    }

    private const int VkLeftShift = 0xA0;
    private const int VkRightShift = 0xA1;
    private const int VkLeftControl = 0xA2;
    private const int VkRightControl = 0xA3;
    private const int VkLeftMenu = 0xA4;
    private const int VkRightMenu = 0xA5;
    private const int VkNothing = 0xE8;
    private const uint ExtendedKey = 0x0001;

    private static readonly int[] Held =
        [VkLeftShift, VkRightShift, VkLeftControl, VkRightControl, VkLeftMenu, VkRightMenu, NativeMethods.VkLwin, NativeMethods.VkRwin];

    private static bool IsDown(int key) => (NativeMethods.GetAsyncKeyState(key) & 0x8000) != 0;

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
