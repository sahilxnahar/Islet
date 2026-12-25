// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Input;

/// <summary>What a wheel event is to become. See <see cref="MouseFilter.PlanWheel"/>.</summary>
/// <param name="Swallow">True when the original must not go on.</param>
/// <param name="Delta">What goes out in its place.</param>
/// <param name="Glide">Whether that happens as a glide rather than in one go.</param>
/// <param name="Inverted">Whether the direction was reversed.</param>
/// <param name="Flattened">Whether an accelerated notch was cut back to one.</param>
/// <param name="AsHorizontal">True when a vertical gesture is to go out sideways.</param>
internal readonly record struct WheelPlan(bool Swallow, int Delta, bool Glide, bool Inverted, bool Flattened, bool AsHorizontal = false)
{
    /// <summary>Leave it exactly as Windows produced it.</summary>
    internal static WheelPlan Untouched => default;
}

/// <summary>
/// The module's one low-level mouse hook, and everything decided inside it.
///
/// <para>One hook, not five, and that is a decision rather than an accident. Every
/// WH_MOUSE_LL callback in the system runs on every mouse event the machine
/// produces — including each of the hundreds of moves a second a pointer
/// generates — and a callback that overruns <c>LowLevelHooksTimeout</c> is removed
/// by Windows without a word. Five features with a hook each would be five
/// managed callbacks and five chances to be dropped where one does.</para>
///
/// <para>What it does, in the order the callback does it:</para>
///
/// <list type="number">
/// <item><b>Reversing the wheel but not the trackpad.</b> What the module was
/// written for; <see cref="WheelClassifier"/> is where the real work is.</item>
/// <item><b>Linear scrolling.</b> One notch moves one notch's worth, whatever
/// speed the wheel was spun at. <see cref="ScrollShaper.Linear"/>.</item>
/// <item><b>Smooth scrolling.</b> The notch is handed to the injector's glide
/// instead of being sent, and arrives as a run of small steps.</item>
/// <item><b>The extra-click filter.</b> A worn switch reporting twice;
/// <see cref="ClickFilter"/>.</item>
/// <item><b>The side buttons.</b> X1 and X2 pointed at something Islet already
/// does; <see cref="ShortcutTargets"/>.</item>
/// <item><b>A middle click without a middle button.</b> For a trackpad, which has
/// no third button at all.</item>
/// </list>
///
/// <para><b>Swallow and replace, and the two guards on it.</b> A low-level mouse
/// hook cannot edit an event, so changing one means returning 1 to drop the
/// original and sending a replacement. That is a loop waiting to happen, and there
/// are two guards against it, in this order:</para>
///
/// <list type="number">
/// <item>Everything this module injects carries <see cref="InjectionMark"/> in
/// <c>dwExtraInfo</c>, and an event carrying it is passed through untouched. This
/// is the guard that matters, because it is exact: it recognises <em>our</em>
/// injections specifically rather than injected input in general.</item>
/// <item>By default, anything with <c>LLMHF_INJECTED</c> is passed through as
/// well. Macro tools, on-screen keyboards and Remote Desktop all produce injected
/// input, and second-guessing another program's events is not this module's
/// business. <see cref="ProcessInjected"/> lifts that for the live harness, which
/// has no other way to exercise this code — there is no way to synthesise input
/// that looks physical.</item>
/// </list>
///
/// <para><b>Nothing is dropped on a failure.</b> Every path that swallows an event
/// first checks that its replacement was accepted by the injector's queue. If it
/// was not, the original goes through and the feature does nothing for that event.
/// A scroll that goes the wrong way is a complaint; a scroll that does nothing at
/// all is a broken mouse.</para>
/// </summary>
internal sealed class MouseFilter : IDisposable
{
    /// <summary>
    /// Kept for the sake of the one name the rest of the module knew this by.
    /// <see cref="InjectionMark"/> is where it lives now, because three different
    /// kinds of injected event carry it.
    /// </summary>
    internal static IntPtr Signature => InjectionMark.Value;

    private readonly WheelClassifier _classifier;
    private readonly RawInputWatcher _watcher;

    // The delegate MUST be held in a field. Handed only to SetWindowsHookEx, the GC
    // collects it and the process dies later inside a native callback with an
    // unreadable stack. It is the commonest bug in managed hook code.
    private readonly NativeMethods.HookProc _hookProc;
    private readonly MouseInjector _injector = new();
    private readonly ClickFilter _clicks = new();
    private readonly ScrollExclusions _exclusions = new();
    private readonly ScrollExclusions _leaveAlone = new() { Text = string.Empty };

    // Buttons whose press was left alone, by MouseButton. The release has to be left
    // alone too, wherever the pointer has got to by then.
    private readonly bool[] _pressLeftAlone = new bool[5];

    private IntPtr _hook;
    private bool _disposed;
    private bool _middleFromLeft;
    private bool _swallowedX1;
    private bool _swallowedX2;

    internal MouseFilter(WheelClassifier classifier, RawInputWatcher watcher)
    {
        _classifier = classifier ?? throw new ArgumentNullException(nameof(classifier));
        _watcher = watcher ?? throw new ArgumentNullException(nameof(watcher));
        _hookProc = Callback;
    }

    // ---- what it is asked to do -----------------------------------------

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

    /// <summary>Flatten the notch: the same distance however fast the wheel is spun.</summary>
    internal bool LinearScroll { get; set; }

    /// <summary>Break each notch into a glide.</summary>
    internal bool SmoothScroll { get; set; }

    /// <summary>
    /// Smooth the trackpad as well. Off: a precision trackpad already sends a dense
    /// stream of fractions of a notch, which is what smooth scrolling is trying to
    /// manufacture, so smoothing it again only adds lag.
    /// </summary>
    internal bool SmoothTouchpad { get; set; }

    /// <summary>Drop the second click of a worn switch.</summary>
    internal bool FilterExtraClicks { get; set; }

    /// <summary>Send a middle click when a chosen key is held and a click is made.</summary>
    internal bool MiddleClickFromModifier { get; set; }

    /// <summary>The key that turns a click into a middle click. A virtual-key code.</summary>
    internal int MiddleClickModifier { get; set; } = NativeMethods.VkMenu;

    /// <summary>
    /// Turn a vertical wheel into a sideways one while a key is held.
    ///
    /// <para>Off by default, and deliberately so. Shift and the wheel together
    /// already scroll sideways in browsers, editors and most list controls, which
    /// means this is not a missing capability so much as a missing one in the
    /// programs that never implemented it. Somebody who turns it on is saying they
    /// want it everywhere; somebody who leaves it off loses nothing.</para>
    /// </summary>
    internal bool SidewaysScroll { get; set; }

    /// <summary>The key held to mean sideways. See <see cref="SidewaysScroll"/>.</summary>
    internal int SidewaysScrollModifier { get; set; } = NativeMethods.VkShift;

    /// <summary>What the back side button points at, as a shortcut action id.</summary>
    internal string X1Target { get; set; } = ShortcutTargets.None;

    /// <summary>What the forward side button points at.</summary>
    internal string X2Target { get; set; } = ShortcutTargets.None;

    /// <summary>Where a side button's chord is sent. Set by the module.</summary>
    internal KeyInjector? Keys { get; set; }

    /// <summary>
    /// Told when a button goes down, so the super key can hand its held press back
    /// before a Win+click lands. Set by the module when both features are on.
    /// </summary>
    internal Action? OnButtonDown { get; set; }

    internal ClickFilter Clicks => _clicks;

    internal ScrollExclusions Exclusions => _exclusions;

    /// <summary>
    /// The programs in which none of this happens: no direction, no smoothing, no
    /// buttons, no click filter. Empty costs nothing, because an empty list is
    /// answered before anybody asks Windows what is under the pointer.
    /// </summary>
    internal ScrollExclusions LeaveAlone => _leaveAlone;

    internal long LeftAloneCount { get; private set; }

    internal MouseInjector Injector => _injector;

    internal bool IsRunning => _hook != IntPtr.Zero;

    // ---- counters, for the settings page --------------------------------

    internal long SeenCount { get; private set; }

    internal long InvertedCount { get; private set; }

    internal long PassedCount { get; private set; }

    internal long OwnInjectionCount { get; private set; }

    internal long InjectFailureCount { get; private set; }

    internal long FlattenedCount { get; private set; }

    internal long SmoothedCount { get; private set; }

    internal long SideButtonCount { get; private set; }

    internal long MiddleClickCount { get; private set; }

    internal PointerKind LastKind { get; private set; }

    internal WheelVerdictReason LastReason { get; private set; }

    // ---- the hook -------------------------------------------------------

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

        Log.Write("input: mouse hook installed");
    }

    internal void Stop()
    {
        if (_hook == IntPtr.Zero) return;

        NativeMethods.UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _injector.ClearGlide();
        _middleFromLeft = false;
        _swallowedX1 = false;
        _swallowedX2 = false;
        Array.Clear(_pressLeftAlone);
        Log.Write("input: mouse hook removed");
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

    /// <summary>True when any of this class's features is actually wanted.</summary>
    internal bool WantsHook =>
        InvertWheel || InvertTouchpad || InvertUnknown ||
        LinearScroll || SmoothScroll || FilterExtraClicks || MiddleClickFromModifier ||
        SidewaysScroll ||
        !string.IsNullOrEmpty(X1Target) || !string.IsNullOrEmpty(X2Target) ||
        OnButtonDown is not null;

    // ---- the hot path ---------------------------------------------------

    private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code != NativeMethods.HcAction) return NativeMethods.CallNextHookEx(_hook, code, wParam, lParam);

        var message = wParam.ToInt32();

        // Moves are the overwhelming majority of what arrives here and nothing in
        // this class has anything to say about them. Out before the struct is even
        // read.
        if (message == NativeMethods.WmMousemove)
            return NativeMethods.CallNextHookEx(_hook, code, wParam, lParam);

        var data = Marshal.PtrToStructure<NativeMethods.MsllHookStruct>(lParam);

        // Guard one, and it comes first: our own event, going back out.
        if (data.dwExtraInfo == InjectionMark.Value)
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

        var handled = message is NativeMethods.WmMousewheel or NativeMethods.WmMousehwheel
            ? Wheel(message, ref data)
            : Button(message, ref data);

        return handled
            ? new IntPtr(1)
            : NativeMethods.CallNextHookEx(_hook, code, wParam, lParam);
    }

    /// <summary>
    /// What to do with one wheel event, decided and nothing done about it.
    ///
    /// <para>Pure, and split out from <see cref="Wheel"/> for one reason: the
    /// property that matters most here is that a feature which is switched off
    /// changes nothing at all, and that cannot be checked against a method whose
    /// only way of saying "I would have changed this" is to put a real wheel event
    /// into somebody's machine. Separated, the checks can ask the question
    /// directly — every combination of settings, both devices, and the answer has
    /// to come back <see cref="WheelPlan.Untouched"/>.</para>
    /// </summary>
    /// <param name="delta">The delta Windows reported.</param>
    /// <param name="horizontal">A sideways scroll.</param>
    /// <param name="kind">What the classifier made of it.</param>
    /// <param name="excluded">Whether the program under the pointer smooths its own.</param>
    /// <param name="sideways">Whether the sideways key was down. Read by the caller,
    /// not here, so that this stays a function of its arguments and can be tested
    /// without a keyboard.</param>
    internal WheelPlan PlanWheel(int delta, bool horizontal, PointerKind kind, bool excluded,
        bool sideways = false)
    {
        if (delta == 0) return WheelPlan.Untouched;

        // A held key turns the wheel sideways. This runs before the sideways
        // early-out below, because that one is about events Windows already called
        // horizontal, and this one is about making a vertical event into one.
        //
        // Down means right, which is what Shift and the wheel do in every program
        // that implements it, so this matches rather than contradicts them. The
        // vertical inversion setting is deliberately not consulted: the gesture is
        // no longer a vertical scroll, and InvertHorizontal is the setting that
        // exists to say which way sideways should go.
        if (SidewaysScroll && sideways && !horizontal)
        {
            var across = InvertHorizontal ? delta : -delta;

            if (LinearScroll && kind == PointerKind.Wheel) across = ScrollShaper.Linear(across);

            var acrossGlide = SmoothScroll && (kind != PointerKind.Touchpad || SmoothTouchpad) && !excluded;

            // Always swallowed, even when the number is unchanged: the axis is
            // changing, so letting the original through would scroll both ways.
            return new WheelPlan(true, across, acrossGlide, InvertHorizontal, false, true);
        }

        // Sideways scrolling that is not being inverted is not shaped either: a
        // sideways flick is rare enough that the honest thing is to leave it as
        // Windows sent it rather than add a second behaviour nobody asked for.
        if (horizontal && !InvertHorizontal) return WheelPlan.Untouched;

        var invert = ShouldInvert(kind);
        var shaped = invert ? -delta : delta;

        // Flattening only applies to a wheel. A trackpad's fractions of a notch are
        // not accelerated notches, they are the device's own resolution.
        var flattened = false;
        if (LinearScroll && kind == PointerKind.Wheel)
        {
            var flat = ScrollShaper.Linear(shaped);
            flattened = flat != shaped;
            shaped = flat;
        }

        var glide = SmoothScroll && (kind != PointerKind.Touchpad || SmoothTouchpad) && !excluded;

        // Nothing asked for. The event goes on exactly as Windows produced it,
        // which is the property every switched-off feature in this class has to
        // have.
        if (!glide && shaped == delta) return WheelPlan.Untouched;

        return new WheelPlan(true, shaped, glide, invert, flattened);
    }

    /// <summary>True when the event has been dealt with and must not go on.</summary>
    internal bool Wheel(int message, ref NativeMethods.MsllHookStruct data)
    {
        var horizontal = message == NativeMethods.WmMousehwheel;
        var delta = (short)((data.mouseData >> 16) & 0xFFFF);

        if (delta == 0)
        {
            PassedCount++;
            return false;
        }

        SeenCount++;

        var verdict = _classifier.Classify(delta, Environment.TickCount64);
        LastKind = verdict.Kind;
        LastReason = verdict.Reason;

        // After the classifier, which learns what the devices are like from every
        // event, and before anything that would change this one.
        if (_leaveAlone.IsExcluded(data.pt))
        {
            LeftAloneCount++;
            PassedCount++;
            return false;
        }

        // The exclusion lookup is the only part of the decision that costs a
        // syscall, so it is only asked for when smoothing could actually apply.
        var excluded = SmoothScroll && _exclusions.IsExcluded(data.pt);
        // GetAsyncKeyState is a syscall, so it is only paid for when the feature
        // that needs it is switched on. Everything in this callback runs on every
        // wheel event the machine produces.
        var sideways = SidewaysScroll && !horizontal
            && (NativeMethods.GetAsyncKeyState(SidewaysScrollModifier) & 0x8000) != 0;

        var plan = PlanWheel(delta, horizontal, verdict.Kind, excluded, sideways);

        // The axis the replacement goes out on, which is not the axis it came in on
        // when the sideways key was down.
        var outHorizontal = horizontal || plan.AsHorizontal;

        if (!plan.Swallow)
        {
            PassedCount++;
            return false;
        }

        // Queue first, swallow second. If the replacement cannot even be queued,
        // the original is let through: a scroll that does nothing at all is a worse
        // failure than one that goes the wrong way.
        var queued = plan.Glide
            ? _injector.Glide(plan.Delta, outHorizontal, Environment.TickCount64)
            : _injector.Queue(plan.Delta, outHorizontal);

        if (!queued)
        {
            InjectFailureCount++;
            PassedCount++;
            return false;
        }

        if (plan.Glide) SmoothedCount++;
        if (plan.Flattened) FlattenedCount++;
        if (plan.Inverted) InvertedCount++;
        return true;
    }

    /// <summary>True when the event has been dealt with and must not go on.</summary>
    internal bool Button(int message, ref NativeMethods.MsllHookStruct data)
    {
        if (!Decode(message, ref data, out var button, out var down)) return false;

        if (LeftAlone(button, down, data.pt)) return false;

        // The extra-click filter comes before everything else: an event it drops
        // never happened, and nothing downstream should act on a click that was a
        // switch bouncing.
        if (FilterExtraClicks && !_clicks.Allow(button, down, Environment.TickCount64)) return true;

        if (down) OnButtonDown?.Invoke();

        if (button is MouseButton.X1 or MouseButton.X2) return SideButton(button, down);

        if (MiddleClickFromModifier && button == MouseButton.Left) return MiddleClick(down);

        PassedCount++;
        return false;
    }

    /// <summary>
    /// Whether this press or release belongs to a program that is left alone.
    ///
    /// <para>Decided on the press and remembered for the release. A drag that starts
    /// in a game and ends on the desktop is the game's, and one that starts on the
    /// desktop and ends over the game is not: judging the release by where it lands
    /// would let half of a click through and swallow the other half, which is a
    /// button that is stuck down.</para>
    /// </summary>
    private bool LeftAlone(MouseButton button, bool down, NativeMethods.Point where)
    {
        ref var left = ref _pressLeftAlone[(int)button];

        if (down) left = _leaveAlone.IsExcluded(where);
        else if (!left) return false;

        if (!left) return false;

        if (down)
        {
            LeftAloneCount++;

            // Still told, because this one is not a mouse feature: it is how the
            // super key gives back a held Windows key before a Win+click lands.
            OnButtonDown?.Invoke();
        }
        else
        {
            left = false;

            // The click filter is told about the release so that it goes on knowing
            // the button is up. What it would have done with it is not asked.
            _ = _clicks.Allow(button, false, Environment.TickCount64);
        }

        PassedCount++;
        return true;
    }

    private bool SideButton(MouseButton button, bool down)
    {
        ref var swallowed = ref button == MouseButton.X1 ? ref _swallowedX1 : ref _swallowedX2;

        if (!down)
        {
            // The release of a press nobody outside this object saw. Letting it
            // through would leave applications holding a button that was never
            // pressed.
            if (!swallowed) { PassedCount++; return false; }
            swallowed = false;
            return true;
        }

        var target = button == MouseButton.X1 ? X1Target : X2Target;
        if (string.IsNullOrEmpty(target) || Keys is null) { PassedCount++; return false; }

        // Queue first, swallow second — the same rule as the wheel. A side button
        // bound to something that cannot be sent should go on being a side button.
        if (!ShortcutTargets.Run(Keys, target)) { PassedCount++; return false; }

        swallowed = true;
        SideButtonCount++;
        return true;
    }

    private bool MiddleClick(bool down)
    {
        if (!down)
        {
            if (!_middleFromLeft) { PassedCount++; return false; }
            _middleFromLeft = false;

            // The release has to go out even if the queue refuses it, or the button
            // is stuck down. Nothing better is available at this point, so it is
            // tried and the count records the failure.
            if (!_injector.QueueButton(NativeMethods.MouseeventfMiddleup)) InjectFailureCount++;
            return true;
        }

        if ((NativeMethods.GetAsyncKeyState(MiddleClickModifier) & 0x8000) == 0)
        {
            PassedCount++;
            return false;
        }

        if (!_injector.QueueButton(NativeMethods.MouseeventfMiddledown))
        {
            InjectFailureCount++;
            PassedCount++;
            return false;
        }

        _middleFromLeft = true;
        MiddleClickCount++;
        return true;
    }

    /// <summary>Which button, and which way. False for a message this class ignores.</summary>
    internal static bool Decode(int message, ref NativeMethods.MsllHookStruct data,
        out MouseButton button, out bool down)
    {
        switch (message)
        {
            case NativeMethods.WmLbuttondown: button = MouseButton.Left; down = true; return true;
            case NativeMethods.WmLbuttonup: button = MouseButton.Left; down = false; return true;
            case NativeMethods.WmRbuttondown: button = MouseButton.Right; down = true; return true;
            case NativeMethods.WmRbuttonup: button = MouseButton.Right; down = false; return true;
            case NativeMethods.WmMbuttondown: button = MouseButton.Middle; down = true; return true;
            case NativeMethods.WmMbuttonup: button = MouseButton.Middle; down = false; return true;

            case NativeMethods.WmXbuttondown:
            case NativeMethods.WmXbuttonup:
                // Which side button it was lives in the high word of mouseData,
                // exactly where a wheel keeps its delta.
                var which = (ushort)((data.mouseData >> 16) & 0xFFFF);
                button = which == NativeMethods.Xbutton2 ? MouseButton.X2 : MouseButton.X1;
                down = message == NativeMethods.WmXbuttondown;
                return true;

            default:
                button = MouseButton.Left;
                down = false;
                return false;
        }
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
