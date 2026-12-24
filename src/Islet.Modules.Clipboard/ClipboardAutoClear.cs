// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using Microsoft.Win32;
using Islet.Core;
using WpfClipboard = System.Windows.Clipboard;

namespace Islet.Modules.Clipboard;

/// <summary>
/// Empties the clipboard on a timer, on lock, and on sleep.
///
/// <para>This is the only part of Islet that destroys something the user still has.
/// Everything below is built around one rule: <b>when in doubt, do not clear</b>.
/// A clear that does not happen costs a bank account number sitting on the
/// clipboard a little longer; a clear that happens at the wrong moment costs the
/// user whatever they were about to paste, with no undo anywhere. The two are not
/// symmetrical, and the code is not symmetrical about them either.</para>
///
/// <para>Three guards, in order of how much they are relied on:</para>
///
/// <list type="number">
/// <item><b>Only what Islet watched arrive.</b> Every clipboard change the watcher
/// sees arms this with the clipboard sequence number at that instant. Nothing is
/// cleared unless the number still matches, which means the clipboard is holding
/// byte for byte what Islet saw. If the user copied before Islet started, or copied
/// from a remote-desktop session, or anything else put something there behind our
/// back, the number has moved and nothing happens. This is a counter, not a copy:
/// the guard holds none of the content it is guarding.</item>
/// <item><b>Not mid-paste.</b> <c>GetOpenClipboardWindow</c> is non-zero exactly
/// while some process has the clipboard open, which is what a paste looks like from
/// outside. Ctrl held down and Islet's own history window being up are the two
/// other "they are busy with it right now" signals. Any of them defers the timer
/// rather than cancelling it, and after enough deferrals it gives up for that copy
/// instead of forcing it through.</item>
/// <item><b>Off unless asked.</b> Nothing here is hooked at all until the user
/// switches a trigger on, so the default build registers no session notification
/// and no power notification.</item>
/// </list>
///
/// <para><b>Why <see cref="SystemEvents.SessionSwitch"/> and not
/// <c>WTSRegisterSessionNotification</c>:</b> the first is the second. .NET's
/// <see cref="SystemEvents"/> keeps a hidden window and registers it for WTS
/// session notifications; <c>SessionSwitch</c> with
/// <see cref="SessionSwitchReason.SessionLock"/> is the WTS_SESSION_LOCK
/// notification, delivered. Calling <c>WTSRegisterSessionNotification</c> ourselves
/// would buy an identical event in exchange for another HWND, another P/Invoke pair
/// and unregister bookkeeping to get wrong on shutdown. It would also leave the
/// sleep half of this class needing a second, unrelated mechanism
/// (<c>WM_POWERBROADCAST</c>), where <see cref="SystemEvents.PowerModeChanged"/>
/// sits right beside the one we already have. One source, two events, no extra
/// window.</para>
///
/// <para>The price is that <see cref="SystemEvents"/> raises on its own thread, so
/// both handlers marshal to the UI dispatcher before touching the clipboard — WPF's
/// clipboard is STA-only — and the handlers must be detached in
/// <see cref="Dispose"/>, because <see cref="SystemEvents"/> is static and would
/// otherwise keep a stopped module alive for the life of the process.</para>
/// </summary>
internal sealed class ClipboardAutoClear : IDisposable
{
    /// <summary>How long to wait before looking again when something is mid-paste.</summary>
    private static readonly TimeSpan DeferDelay = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How many times a timed clear may be put off before it is abandoned. Twelve
    /// at two seconds is twenty-four seconds of someone actively using the
    /// clipboard, at which point "they are still working with it" is the better
    /// reading than "they have forgotten about it".
    /// </summary>
    private const int MaxDeferrals = 12;

    /// <summary>
    /// Longest the suspend handler will wait for the UI thread. Windows gives an
    /// application about two seconds' notice before the machine goes down, and a
    /// blocked handler would be holding up the whole suspend.
    /// </summary>
    private static readonly TimeSpan SuspendBudget = TimeSpan.FromSeconds(1.5);

    private readonly Dispatcher _dispatcher;
    private readonly Func<bool> _isUserBusy;
    private readonly Action _beforeClear;
    private readonly Action? _goingAway;

    private ClipboardOptions _options;
    private DispatcherTimer? _timer;
    private uint _armedSequence;
    private bool _armed;
    private int _deferrals;
    private bool _hooked;

    /// <param name="options">Read live, so a change in settings takes effect at once.</param>
    /// <param name="dispatcher">The UI dispatcher. Session and power events do not arrive on it.</param>
    /// <param name="isUserBusy">
    /// True when Islet itself knows the user is in the middle of something with the
    /// clipboard — its history window being open, for one.
    /// </param>
    /// <param name="beforeClear">
    /// Run just before the clipboard is emptied, so the watcher can be told not to
    /// treat Islet's own write as a new copy.
    /// </param>
    /// <param name="goingAway">
    /// Run at a lock or at sleep, if that empties the clipboard, whatever is on it by then: what
    /// was collected to be pasted in order goes with it.
    /// </param>
    public ClipboardAutoClear(
        ClipboardOptions options,
        Dispatcher dispatcher,
        Func<bool> isUserBusy,
        Action beforeClear,
        Action? goingAway = null)
    {
        _options = options;
        _dispatcher = dispatcher;
        _isUserBusy = isUserBusy;
        _beforeClear = beforeClear;
        _goingAway = goingAway;
    }

    /// <summary>
    /// Whether the session and power handlers are currently attached to
    /// <see cref="SystemEvents"/>. For the checks only.
    ///
    /// <para>This exists because a leaked <see cref="SystemEvents"/> subscription is
    /// invisible: the module looks stopped, the window is closed, and it goes on
    /// emptying the clipboard on every lock for the life of the process. Nothing
    /// about that failure points at this class, so it is worth a check that can
    /// see it.</para>
    /// </summary>
    internal bool HookedForChecks => _hooked;

    /// <summary>
    /// Attaches the session and power hooks if any trigger is on, and detaches them
    /// again if none is. Called at start-up and every time settings are saved, so
    /// turning the last trigger off really does leave nothing hooked.
    /// </summary>
    public void Refresh(ClipboardOptions options)
    {
        _options = options;

        if (_options.AnyAutoClear) Hook();
        else Unhook();

        // A timer whose interval just changed, or that is no longer wanted, should
        // not go on counting down to the old number.
        if (_options.AutoClearAfterSeconds <= 0)
        {
            _timer?.Stop();
        }
        else if (_armed)
        {
            RestartTimer();
        }
    }

    /// <summary>
    /// Called by the watcher for every clipboard change it saw arrive, with the
    /// sequence number at that moment. This is what makes a clear legitimate: after
    /// this call, and only until the clipboard changes again, Islet knows exactly
    /// what is on it.
    /// </summary>
    public void Arm(uint sequence)
    {
        _armedSequence = sequence;
        _armed = true;
        _deferrals = 0;

        if (_options.AutoClearAfterSeconds > 0) RestartTimer();
    }

    /// <summary>
    /// Another part of Islet has used the clipboard for a moment and put back what was there. It
    /// is the same content with a new number, so the countdown goes on as it was.
    /// </summary>
    internal void Carry(uint now)
    {
        if (_armed && PassingThrough.PutBack(_armedSequence, now)) _armedSequence = now;
    }

    /// <summary>
    /// Forget the current arming. Used when the user pastes an entry back out of
    /// the history: that content is on the clipboard because they asked for it a
    /// second ago, and a countdown started before they opened the history has no
    /// business applying to it.
    /// </summary>
    public void Disarm()
    {
        _armed = false;
        _timer?.Stop();
    }

    public void Dispose()
    {
        Unhook();
        _timer?.Stop();
        _timer = null;
        _armed = false;
    }

    // ------------------------------------------------------------------

    private void Hook()
    {
        if (_hooked) return;

        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        _hooked = true;
    }

    private void Unhook()
    {
        if (!_hooked) return;

        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _hooked = false;
    }

    private void RestartTimer()
    {
        _timer ??= NewTimer();
        _timer.Stop();
        _timer.Interval = TimeSpan.FromSeconds(_options.AutoClearAfterSeconds);
        _timer.Start();
    }

    private DispatcherTimer NewTimer()
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher);
        timer.Tick += OnTimerTick;
        return timer;
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        _timer?.Stop();

        if (!_armed || _options.AutoClearAfterSeconds <= 0) return;

        // The one trigger that can land while the user is actively working, so the
        // one trigger that defers.
        if (SomethingIsUsingTheClipboard())
        {
            _deferrals++;

            if (_deferrals > MaxDeferrals)
            {
                // Twenty-four seconds of the clipboard being busy is a user who is
                // still using it. Give the copy up rather than wait for a gap and
                // pull the rug at the first quiet instant.
                Log.Write("clipboard: auto-clear gave up, the clipboard stayed busy");
                _armed = false;
                return;
            }

            _timer!.Interval = DeferDelay;
            _timer.Start();
            return;
        }

        TryClear("timer");
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (!_options.AutoClearOnLock) return;

        // Lock and a disconnected remote session are the same thing for this
        // purpose: the screen the clipboard is sitting behind is no longer the
        // user's. Unlock, logon and the rest are not our business.
        if (e.Reason is not (SessionSwitchReason.SessionLock or SessionSwitchReason.RemoteDisconnect))
            return;

        // SystemEvents raises on its own thread; the clipboard is STA.
        OnUiThread(() => GoAway("lock"), SuspendBudget);
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (!_options.AutoClearOnSleep || e.Mode != PowerModes.Suspend) return;

        // Blocking rather than posting, and with a budget. A posted clear would be
        // a message queued behind a machine that is already going to sleep, and
        // might simply never run; waiting here means it is done before suspend
        // completes, and the budget means a busy UI thread delays the suspend by a
        // second and a half rather than indefinitely.
        OnUiThread(() => GoAway("sleep"), SuspendBudget);
    }

    private void OnUiThread(Action action, TimeSpan budget)
    {
        try
        {
            if (_dispatcher.CheckAccess())
            {
                action();
                return;
            }

            var done = _dispatcher.InvokeAsync(action, DispatcherPriority.Send);
            if (!done.Task.Wait(budget))
                Log.Write("clipboard: auto-clear did not finish before the deadline");
        }
        catch (Exception ex) when (ex is TaskCanceledException or OperationCanceledException or
                                         InvalidOperationException or AggregateException)
        {
            // The dispatcher shut down between the event and here, which is exactly
            // what a machine going to sleep looks like.
            Log.Write($"clipboard: auto-clear could not reach the UI thread ({ex.GetType().Name})");
        }
    }

    private void GoAway(string reason)
    {
        _goingAway?.Invoke();
        TryClear(reason);
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// The mid-paste test. None of these is proof, and none of them has to be: a
    /// false "busy" costs two seconds, a false "idle" costs the user their paste.
    /// </summary>
    private bool SomethingIsUsingTheClipboard()
    {
        // A process has the clipboard open right now. This is as close to "a paste
        // is happening this instant" as Windows will say out loud.
        if (NativeMethods.GetOpenClipboardWindow() != IntPtr.Zero) return true;

        // And the same question asked directly, because the call above answers a
        // narrower one than it looks: it names the *window* holding the clipboard,
        // and a holder that opened it with a NULL window handle has no window to
        // name. The live harness confirms the normal case — a window holds it,
        // this names it, and the probe below is refused — and also confirms that a
        // NULL-handle open names nothing. Rather than reason about which holders
        // that leaves out, ask the question that matters: can we have it?
        //
        // A refusal is read as busy rather than as an error. Every reason this
        // call can fail is a reason not to be destroying anything.
        if (!NativeMethods.OpenClipboard(IntPtr.Zero)) return true;

        // Closed immediately and unconditionally. A process that leaves the
        // clipboard open is a process that has frozen copy and paste for everyone.
        _ = NativeMethods.CloseClipboard();

        // Ctrl is physically down. Almost always Ctrl+V or Ctrl+C about to happen.
        if ((NativeMethods.GetAsyncKeyState(NativeMethods.VkControl) & 0x8000) != 0) return true;

        // Islet's own history is open, so the user is in the middle of choosing
        // something out of it.
        return _isUserBusy();
    }

    /// <summary>
    /// Empties the clipboard, if and only if it still holds what Islet watched
    /// arrive. <paramref name="reason"/> goes to the log; the content never does.
    /// </summary>
    private void TryClear(string reason)
    {
        if (!_armed) return;

        var now = NativeMethods.GetClipboardSequenceNumber();

        // Zero means the call failed — no clipboard access at all, which happens on
        // a locked workstation in some configurations. Unknown is not a licence.
        if (now == 0)
        {
            Log.Write($"clipboard: auto-clear ({reason}) skipped, could not read the clipboard state");
            return;
        }

        // The notice of that may not have come yet.
        Carry(now);

        if (now != _armedSequence)
        {
            // Something Islet never saw is on the clipboard. Not ours to delete.
            Log.Write($"clipboard: auto-clear ({reason}) skipped, the clipboard changed behind us");
            _armed = false;
            return;
        }

        _armed = false;

        try
        {
            // Our own write must not come back as an entry. Clearing produces an
            // empty clipboard, which the watcher would ignore anyway, but saying so
            // explicitly costs nothing and does not depend on that staying true.
            _beforeClear();

            WpfClipboard.Clear();

            // Only ever the reason and never a word about what was there.
            Log.Write($"clipboard: cleared automatically ({reason})");
        }
        catch (Exception ex)
        {
            // Another process holding the clipboard open is the usual cause, and it
            // is also a reason not to retry: it means somebody is using it.
            Log.Write($"clipboard: auto-clear ({reason}) failed ({ex.GetType().Name})");
        }
    }
}
