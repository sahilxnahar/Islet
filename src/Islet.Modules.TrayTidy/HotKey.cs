// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Interop;

namespace Islet.Modules.TrayTidy;

/// <summary>
/// One system-wide hotkey, owned by this module.
///
/// It lives here rather than in Islet.Core on purpose: a module that registers a
/// global hotkey should be the thing that releases it, and a reader asking "what
/// does this module take from the machine" should find the answer in this folder.
///
/// Windows only delivers WM_HOTKEY to the thread that registered the key, so the
/// message-only window below is created on, and pumped by, the UI thread.
/// </summary>
internal sealed class HotKey : IDisposable
{
    /// <summary>Arbitrary, but must be unique within this process's window.</summary>
    private const int HotkeyId = 0x5431;

    private readonly Action _onPressed;
    private HwndSource? _source;
    private bool _registered;

    internal HotKey(Action onPressed) => _onPressed = onPressed;

    /// <summary>
    /// Takes the key. Returns false when another application already owns it —
    /// a normal outcome, not an error, and the settings page says so plainly
    /// instead of throwing the module into a failed state.
    /// </summary>
    internal bool Register(string gesture)
    {
        Dispose();

        if (!TryParse(gesture, out var modifiers, out var virtualKey))
        {
            // Returning a bare false here left the log silent while the caller
            // reported the shortcut "unavailable", which reads as a conflict
            // rather than as a gesture nobody could have registered.
            Core.Log.Write($"tray-tidy: '{gesture}' is not a shortcut that can be registered");
            return false;
        }

        var parameters = new HwndSourceParameters("Islet.TrayTidy.HotKey")
        {
            ParentWindow = NativeMethods.HwndMessage,
        };

        _source = new HwndSource(parameters);
        _source.AddHook(Hook);

        _registered = NativeMethods.RegisterHotKey(
            _source.Handle, HotkeyId, modifiers | NativeMethods.ModNorepeat, virtualKey);

        if (!_registered)
        {
            Core.Log.Write($"tray-tidy: hotkey {gesture} is already taken");
            Dispose();
            return false;
        }

        return true;
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != NativeMethods.WmHotkey || wParam.ToInt32() != HotkeyId) return IntPtr.Zero;

        handled = true;
        _onPressed();
        return IntPtr.Zero;
    }

    /// <summary>
    /// Whether nobody on this desktop currently holds <paramref name="gesture"/>.
    ///
    /// Takes the key for an instant and gives it straight back, which is the only
    /// way Windows will answer the question. Used by the harness to check that a
    /// switched-off module is not sitting on a shortcut.
    /// </summary>
    internal static bool IsGestureFree(string gesture)
    {
        if (!TryParse(gesture, out var modifiers, out var virtualKey)) return false;

        var parameters = new HwndSourceParameters("Islet.TrayTidy.HotKeyProbe")
        {
            ParentWindow = NativeMethods.HwndMessage,
        };

        using var source = new HwndSource(parameters);

        const int probeId = 0x5432;
        if (!NativeMethods.RegisterHotKey(
                source.Handle, probeId, modifiers | NativeMethods.ModNorepeat, virtualKey))
        {
            return false;
        }

        NativeMethods.UnregisterHotKey(source.Handle, probeId);
        return true;
    }

    /// <summary>
    /// Parses "Ctrl+Shift+H" and friends. Only the four real modifiers and a single
    /// final key; anything else is refused rather than silently registering some
    /// other combination than the one written down.
    /// </summary>
    internal static bool TryParse(string gesture, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;

        if (string.IsNullOrWhiteSpace(gesture)) return false;

        foreach (var raw in gesture.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToUpperInvariant())
            {
                case "CTRL" or "CONTROL":
                    modifiers |= NativeMethods.ModControl;
                    break;
                case "SHIFT":
                    modifiers |= NativeMethods.ModShift;
                    break;
                case "ALT":
                    modifiers |= NativeMethods.ModAlt;
                    break;
                case "WIN" or "WINDOWS":
                    modifiers |= NativeMethods.ModWin;
                    break;
                default:
                    if (virtualKey != 0) return false;
                    if (!TryKey(raw, out virtualKey)) return false;
                    break;
            }
        }

        // A bare key with no modifier would swallow that key for the whole machine.
        return virtualKey != 0 && modifiers != 0;
    }

    private static bool TryKey(string token, out uint virtualKey)
    {
        virtualKey = 0;

        if (token.Length == 1)
        {
            var c = char.ToUpperInvariant(token[0]);
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                virtualKey = c;
                return true;
            }

            return false;
        }

        if (token.Length is 2 or 3
            && (token[0] is 'F' or 'f')
            && int.TryParse(token.AsSpan(1), out var n)
            && n is >= 1 and <= 24)
        {
            virtualKey = (uint)(0x70 + n - 1);
            return true;
        }

        return false;
    }

    public void Dispose()
    {
        if (_source is not null)
        {
            if (_registered) NativeMethods.UnregisterHotKey(_source.Handle, HotkeyId);
            _source.RemoveHook(Hook);
            _source.Dispose();
        }

        _registered = false;
        _source = null;
    }
}
