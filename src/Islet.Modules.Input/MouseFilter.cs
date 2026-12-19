// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Input;

/// <summary>
/// Turns the mouse wheel the other way round, and leaves the trackpad alone.
///
/// Windows has no switch for this. Its only one is <c>FlipFlopWheel</c>, a value
/// per device under <c>HKLM\SYSTEM\CurrentControlSet\Enum\HID\…</c>, which needs
/// administrator rights, needs the device re-enumerated before it takes effect,
/// and is awkward to point at the right device. So this does it in user space with
/// a low-level mouse hook: no administrator, no driver, and it takes effect the
/// moment it is switched on.
///
/// The mechanism is swallow-and-replace. A low-level mouse hook cannot edit an
/// event, so an inverted scroll means returning 1 to drop the original and calling
/// <c>SendInput</c> with the opposite delta. That is a loop waiting to happen, and
/// there are two guards against it, in this order:
///
/// <list type="number">
/// <item>Every event this class injects carries <see cref="Signature"/> in
/// <c>dwExtraInfo</c>, and an event carrying it is passed through untouched. This
/// is the guard that matters, because it is exact: it recognises <em>our</em>
/// injections specifically rather than injected input in general.</item>
/// <item>By default, anything with <c>LLMHF_INJECTED</c> is passed through as
/// well. Macro tools, on-screen keyboards and Remote Desktop all produce injected
/// input, and second-guessing another program's wheel events is not this module's
/// business. <see cref="ProcessInjected"/> lifts that for the live harness, which
/// has no other way to exercise this code — there is no way to synthesise input
/// that looks physical.</item>
/// </list>
/// </summary>
internal sealed class ScrollInverter : IDisposable
{
    /// <summary>
    /// The mark on our own injected events. Arbitrary, but it must not be zero —
    /// ordinary hardware events carry zero — and it must not collide with the
    /// values other automation tools use. 0x15 1E 70 01: "ISLET 01" squinted at.
    /// </summary>
    internal static readonly IntPtr Signature = new(0x151E7001);

    private readonly WheelClassifier _classifier;
    private readonly RawInputWatcher _watcher;

    // The delegate MUST be held in a field. Handed only to SetWindowsHookEx, the GC
    // collects it and the process dies later inside a native callback with an
    // unreadable stack. It is the commonest bug in managed hook code.
    private readonly NativeMethods.HookProc _hookProc;
    private readonly WheelInjector _injector = new();

    private IntPtr _hook;
    private bool _disposed;

    internal ScrollInverter(WheelClassifier classifier, RawInputWatcher watcher)
    {
        _classifier = classifier ?? throw new ArgumentNullException(nameof(classifier));
        _watcher = watcher ?? throw new ArgumentNullException(nameof(watcher));
        _hookProc = Callback;
    }

    /// <summary>Invert the wheel on a mouse.</summary>
    internal bool InvertWheel { get; set; } = true;

    /// <summary>
    /// Invert the trackpad too. Off, because the whole point of the module is that
    /// Windows cannot separate the two and most people want the trackpad as it is.
    /// On, it is plain "natural scrolling everywhere".
    /// </summary>
    internal bool InvertTouchpad { get; set; }

    /// <summary>Invert sideways scrolling as well as up and down.</summary>
    internal bool InvertHorizontal { get; set; }

    /// <summary>
    /// What to do when neither raw input nor the shape of the deltas can say what
    /// produced an event. Leaving it alone is the honest default.
    /// </summary>
    internal bool InvertUnknown { get; set; }

    /// <summary>
    /// Lets injected wheel events be classified and inverted like any other. Off
    /// except in the live harness, which cannot produce physical input.
    /// </summary>
    internal bool ProcessInjected { get; set; }

    internal bool IsRunning => _hook != IntPtr.Zero;

    // ---- counters, for the settings page --------------------------------

    internal long SeenCount { get; private set; }

    internal long InvertedCount { get; private set; }

    internal long PassedCount { get; private set; }

    internal long OwnInjectionCount { get; private set; }

    internal long InjectFailureCount { get; private set; }

    internal PointerKind LastKind { get; private set; }

    internal WheelVerdictReason LastReason { get; private set; }

    /// <summary>
    /// Installs the hook. Must be called from a thread with a message loop; the
    /// module calls it on the UI thread, which has one.
    /// </summary>
    internal void Start()
    {
        if (_hook != IntPtr.Zero) return;

        _hook = NativeMethods.SetWindowsHookEx(NativeMethods.WhMouseLl, _hookProc,
            NativeMethods.GetModuleHandle(IntPtr.Zero), 0);

        if (_hook == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                $"Could not install the mouse hook (Win32 error {Marshal.GetLastWin32Error()}).");
        }

        Log.Write("input: scroll hook installed");
    }

    internal void Stop()
    {
        if (_hook == IntPtr.Zero) return;

        NativeMethods.UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        Log.Write("input: scroll hook removed");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        // The hook first. Once it is out nothing can queue anything more, so the
        // injector has nothing left to do by the time it is shut down.
        Stop();
        _injector.Dispose();
    }

    // ---- the hot path ---------------------------------------------------

    private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code != NativeMethods.HcAction) return NativeMethods.CallNextHookEx(_hook, code, wParam, lParam);

        var message = wParam.ToInt32();
        if (message is not (NativeMethods.WmMousewheel or NativeMethods.WmMousehwheel))
        {
            return NativeMethods.CallNextHookEx(_hook, code, wParam, lParam);
        }

        var data = Marshal.PtrToStructure<NativeMethods.MsllHookStruct>(lParam);

        // Guard one, and it comes first: our own event, going back out.
        if (data.dwExtraInfo == Signature)
        {
            OwnInjectionCount++;
            return NativeMethods.CallNextHookEx(_hook, code, wParam, lParam);
        }

        // Guard two: anything else somebody injected.
        if (!ProcessInjected && (data.flags & NativeMethods.LlmhfInjected) != 0)
        {
            PassedCount++;
            return NativeMethods.CallNextHookEx(_hook, code, wParam, lParam);
        }

        var horizontal = message == NativeMethods.WmMousehwheel;
        if (horizontal && !InvertHorizontal)
        {
            PassedCount++;
            return NativeMethods.CallNextHookEx(_hook, code, wParam, lParam);
        }

        var delta = (short)((data.mouseData >> 16) & 0xFFFF);
        if (delta == 0)
        {
            PassedCount++;
            return NativeMethods.CallNextHookEx(_hook, code, wParam, lParam);
        }

        SeenCount++;

        var verdict = _classifier.Classify(delta, Environment.TickCount64);
        LastKind = verdict.Kind;
        LastReason = verdict.Reason;

        if (!ShouldInvert(verdict.Kind))
        {
            PassedCount++;
            return NativeMethods.CallNextHookEx(_hook, code, wParam, lParam);
        }

        // Queue first, swallow second. If the replacement cannot even be queued,
        // the original is let through: a scroll that does nothing at all is a
        // worse failure than one that goes the wrong way.
        //
        // Queued rather than sent, because SendInput can block and a hook callback
        // that overruns LowLevelHooksTimeout is removed by Windows without a word.
        // See WheelInjector for the measurement behind that.
        if (!_injector.Queue(-delta, horizontal))
        {
            InjectFailureCount++;
            PassedCount++;
            return NativeMethods.CallNextHookEx(_hook, code, wParam, lParam);
        }

        InvertedCount++;
        return new IntPtr(1);
    }

    internal bool ShouldInvert(PointerKind kind) => kind switch
    {
        PointerKind.Wheel => InvertWheel,
        PointerKind.Touchpad => InvertTouchpad,
        _ => InvertUnknown,
    };

    /// <summary>A line for the settings page, in plain language.</summary>
    internal string Summary()
    {
        if (!IsRunning) return "Not running.";

        var evidence = _classifier.TotalCount == 0
            ? "nothing scrolled yet"
            : $"{_classifier.FromDeviceCount} of {_classifier.TotalCount} identified by device";

        var source = _watcher.IsRunning
            ? "raw input is watching"
            : $"raw input unavailable ({_watcher.Failure ?? "reason not recorded"})";

        var trouble = _injector.FailedCount + _injector.DroppedCount > 0
            ? $"; {_injector.FailedCount} replacement(s) refused, {_injector.DroppedCount} dropped"
            : string.Empty;

        return $"{InvertedCount} inverted, {PassedCount} left alone — {evidence}; {source}{trouble}.";
    }
}
