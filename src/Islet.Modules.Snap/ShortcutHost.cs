// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Interop;
using Islet.Core;

namespace Islet.Modules.Snap;

/// <summary>
/// The module's global shortcuts, on a message-only window of its own.
///
/// RegisterHotKey needs a window to post WM_HOTKEY to, and it has to belong to a
/// thread with a message pump. A message-only window — parented to HWND_MESSAGE —
/// is exactly that and nothing else: never shown, never in the task bar, never in
/// Alt+Tab. <see cref="HwndSource"/> builds one without a hand-written window
/// class and gives a hook to read the messages from.
///
/// This duplicates work going on in Islet.Core at the time of writing. The
/// duplication is deliberate and temporary: it keeps this module building on its
/// own, and it is a few dozen lines to delete once the shared version lands.
/// </summary>
internal sealed class ShortcutHost : IDisposable
{
    /// <summary>HWND_MESSAGE. A window with this parent exists only to receive messages.</summary>
    private static readonly IntPtr MessageOnlyParent = new(-3);

    private readonly Dictionary<int, SnapPosition> _registered = [];
    private readonly Action<SnapPosition> _onPressed;

    private HwndSource? _source;
    private int _nextId = 1;

    internal ShortcutHost(Action<SnapPosition> onPressed) => _onPressed = onPressed;

    /// <summary>Shortcuts Windows refused, usually because something else has them.</summary>
    internal List<(SnapPosition Position, SnapShortcut Shortcut)> Rejected { get; } = [];

    /// <summary>How many hot keys this host actually holds. Zero means another
    /// process owns them all, so any snap seen afterwards was somebody else.</summary>
    internal int RegisteredCount => _registered.Count;

    /// <summary>
    /// Creates the window and claims every bound shortcut. Call on the UI thread:
    /// a hot key belongs to the thread that registered it, and that thread is the
    /// one that must pump for it.
    /// </summary>
    internal void Start(SnapOptions options)
    {
        Stop();

        var parameters = new HwndSourceParameters("Islet.Snap.HotKeys")
        {
            ParentWindow = MessageOnlyParent,
            WindowStyle = 0,
        };

        _source = new HwndSource(parameters);
        _source.AddHook(OnMessage);

        foreach (var position in SnapPositions.All)
        {
            var shortcut = options.ShortcutFor(position);
            if (!shortcut.IsUsable) continue;

            var id = _nextId++;

            if (NativeMethods.RegisterHotKey(_source.Handle, id, shortcut.Win32Modifiers, shortcut.Win32Key))
            {
                _registered[id] = position;
            }
            else
            {
                // Almost always ERROR_HOTKEY_ALREADY_REGISTERED: another program,
                // or another copy of Islet, got there first. One shortcut is lost,
                // not the module.
                Rejected.Add((position, shortcut));
            }
        }

        if (Rejected.Count > 0)
        {
            var names = string.Join(", ", Rejected.Select(r => $"{r.Shortcut} ({SnapPositions.Label(r.Position)})"));
            Log.Write($"snap: another program already has {names}; those shortcuts are not active");
        }

        Log.Write($"snap: {_registered.Count} shortcut(s) registered");
    }

    internal void Stop()
    {
        if (_source is not null)
        {
            foreach (var id in _registered.Keys)
            {
                NativeMethods.UnregisterHotKey(_source.Handle, id);
            }

            _source.RemoveHook(OnMessage);
            _source.Dispose();
            _source = null;
        }

        _registered.Clear();
        Rejected.Clear();
        _nextId = 1;
    }

    public void Dispose() => Stop();

    private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != NativeMethods.WmHotKey) return IntPtr.Zero;

        // The identifier is in wParam's low word. Masking rather than casting the
        // pointer keeps this honest on 64-bit, where the cast is a narrowing one.
        var id = (int)(wParam.ToInt64() & 0xFFFF);
        if (!_registered.TryGetValue(id, out var position)) return IntPtr.Zero;

        handled = true;

        // A module that throws here would take the whole host down with it, and a
        // bad shortcut is not worth a tray icon vanishing.
        try
        {
            _onPressed(position);
        }
        catch (Exception ex)
        {
            Log.Write($"snap: {position} failed: {ex.GetType().Name}: {ex.Message}");
        }

        return IntPtr.Zero;
    }
}
