// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Input;

/// <summary>
/// The module's low-level keyboard hook, outside cleaning mode: the debounce for a
/// failing key, and the super key.
///
/// <para>Separate from <see cref="InputLock"/>'s hook on purpose. That one exists
/// for a few seconds, swallows everything and is the most dangerous code in the
/// module; this one is installed for as long as somebody has asked for one of
/// these two features and passes almost everything through. Sharing a hook between
/// them would mean one callback with a mode flag in it, and the mode that locks
/// somebody's keyboard is not a flag you want to get wrong.</para>
///
/// <para><b>The ordering rule that makes the super key safe.</b> Every path that
/// swallows a keystroke queues its replacement first and only swallows if the
/// queue took it. If the queue refuses, the original goes through untouched and
/// the feature does nothing for that keystroke. A super key that occasionally does
/// nothing is a disappointment; one that occasionally eats a letter is a reason to
/// uninstall the program.</para>
/// </summary>
internal sealed class KeyboardFilter : IDisposable
{
    private readonly NativeMethods.HookProc _hookProc;
    private readonly KeyDebounce _debounce = new();
    private readonly SuperKeyWatcher _super = new();
    private readonly KeyInjector _keys;

    private IntPtr _hook;
    private bool _disposed;

    internal KeyboardFilter(KeyInjector keys)
    {
        _keys = keys ?? throw new ArgumentNullException(nameof(keys));
        _hookProc = Callback;
    }

    /// <summary>Drop the second press of a failing key.</summary>
    internal bool Debounce { get; set; }

    /// <summary>Let the Windows key, tapped on its own, open something of Islet's.</summary>
    internal bool SuperKey { get; set; }

    /// <summary>What a lone tap opens, as a shortcut action id.</summary>
    internal string SuperKeyTarget { get; set; } = ShortcutTargets.None;

    /// <summary>
    /// Treat injected keystrokes as if they were typed. Off outside the live
    /// harness, which has no way to produce physical input.
    /// </summary>
    internal bool ProcessInjected { get; set; }

    internal KeyDebounce Debouncer => _debounce;

    internal SuperKeyWatcher Super => _super;

    internal bool IsRunning => _hook != IntPtr.Zero;

    /// <summary>Taps that found nothing to open and became an ordinary Start-menu tap.</summary>
    internal long UnboundTapCount { get; private set; }

    /// <summary>Replacements the injector would not take, so the original went through.</summary>
    internal long InjectFailureCount { get; private set; }

    /// <summary>True when either feature is wanted, which is when the hook is worth installing.</summary>
    internal bool WantsHook => Debounce || SuperKey;

    /// <summary>
    /// Installs the hook. Must be called from a thread with a message loop — a
    /// low-level hook whose thread stops pumping is removed by Windows.
    /// </summary>
    internal void Start()
    {
        if (_hook != IntPtr.Zero) return;

        _hook = NativeMethods.SetWindowsHookEx(NativeMethods.WhKeyboardLl, _hookProc,
            NativeMethods.GetModuleHandle(IntPtr.Zero), 0);

        if (_hook == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                $"Could not install the keyboard hook (Win32 error {Marshal.GetLastWin32Error()}).");
        }

        Log.Write("input: keyboard hook installed");
    }

    internal void Stop()
    {
        if (_hook == IntPtr.Zero) return;

        NativeMethods.UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;

        // Anything held back is let go of rather than handed over: there is no
        // longer a hook to hand it back through, and a Windows key the shell
        // believes is down would be the worst thing to leave behind.
        _super.Reset();
        _debounce.Reset();
        Log.Write("input: keyboard hook removed");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }

    /// <summary>
    /// Told by <see cref="MouseFilter"/> that a button went down, so a Win+click
    /// gets its Windows key back before the click lands.
    /// </summary>
    internal void NoticeButtonDown()
    {
        if (!SuperKey || !_super.IsHolding) return;
        if (_super.MouseDown() != SuperKeyOutcome.HandOverAndPass) return;

        if (!_keys.Queue(new KeyStroke(_super.HeldKey, true, true))) InjectFailureCount++;
    }

    private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code != NativeMethods.HcAction) return NativeMethods.CallNextHookEx(_hook, code, wParam, lParam);

        var data = Marshal.PtrToStructure<NativeMethods.KbdllHookStruct>(lParam);

        // Ours, going back out. First, and exact.
        if (data.dwExtraInfo == InjectionMark.Value)
            return NativeMethods.CallNextHookEx(_hook, code, wParam, lParam);

        if (!ProcessInjected && (data.flags & NativeMethods.LlkhfInjected) != 0)
            return NativeMethods.CallNextHookEx(_hook, code, wParam, lParam);

        var message = wParam.ToInt32();
        var down = message is NativeMethods.WmKeydown or NativeMethods.WmSyskeydown;
        var virtualKey = (int)data.vkCode;
        var now = Environment.TickCount64;

        // The debounce first: an event it drops never happened, and the super key
        // must not count a bounce as the start of a combination.
        if (Debounce && !_debounce.Allow(virtualKey, down, now)) return new IntPtr(1);

        if (!SuperKey) return NativeMethods.CallNextHookEx(_hook, code, wParam, lParam);

        var extended = (data.flags & NativeMethods.LlkhfExtended) != 0;
        var outcome = down ? _super.KeyDown(virtualKey, now) : _super.KeyUp(virtualKey, now);

        switch (outcome)
        {
            case SuperKeyOutcome.Swallow:
                return new IntPtr(1);

            case SuperKeyOutcome.ReplayWithSuper:
                // The Windows key first, then the key that was actually pressed.
                // Both or neither: a Windows key sent without the key it belongs to
                // would open the Start menu over whatever the person was doing.
                if (_keys.Queue(new KeyStroke(_super.HeldKey, true, true))
                    && _keys.Queue(new KeyStroke((ushort)virtualKey, true, extended)))
                {
                    return new IntPtr(1);
                }

                InjectFailureCount++;
                _super.Reset();
                break;

            case SuperKeyOutcome.HandOverTap:
                if (!HandOverTap()) InjectFailureCount++;
                return new IntPtr(1);

            case SuperKeyOutcome.HandOverAndPass:
                if (!_keys.Queue(new KeyStroke(_super.HeldKey, true, true))) InjectFailureCount++;
                break;

            case SuperKeyOutcome.Fire:
                if (ShortcutTargets.Run(_keys, SuperKeyTarget)) return new IntPtr(1);

                // Nothing to open — the target has no shortcut, or has gone away
                // with its module. Give the shell the tap it was always going to
                // get, so the key never feels dead.
                UnboundTapCount++;
                HandOverTap();
                return new IntPtr(1);

            case SuperKeyOutcome.Pass:
            default:
                break;
        }

        return NativeMethods.CallNextHookEx(_hook, code, wParam, lParam);
    }

    private bool HandOverTap()
    {
        var key = _super.HeldKey;
        return _keys.Queue(new KeyStroke(key, true, true))
               && _keys.Queue(new KeyStroke(key, false, true));
    }
}
