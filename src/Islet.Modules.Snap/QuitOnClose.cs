// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using Islet.Core;

namespace Islet.Modules.Snap;

/// <summary>
/// For the programs that never actually quit: when the last window of one of them
/// closes, ask the program to close too.
///
/// <b>Only applications the user has named.</b> There is no built-in list and
/// there never will be one. Half the programs that linger in the tray are doing
/// it deliberately and usefully — a backup client, a sync agent, a messaging app
/// that is supposed to keep receiving — and a shipped list of "apps that linger"
/// would be a list of someone else's guesses about which of those the user meant
/// to keep running. The list starts empty.
///
/// <b>Asking, never killing.</b> What happens is a <c>WM_CLOSE</c> to each
/// top-level window the process has left, which is the same message the close
/// button sends and the same one the task manager sends first. The program may
/// refuse, may put up a prompt, may take its time. If it is still running after
/// the grace period, that is the end of it: this logs the fact and leaves the
/// process alone. There is no <c>TerminateProcess</c> in this file and no
/// <c>EndTask</c>, which despite its name will escalate to a kill on its own.
///
/// <b>Polling rather than a hook.</b> A <c>SetWinEventHook</c> on
/// <c>EVENT_OBJECT_DESTROY</c> would notice a window closing within milliseconds
/// and would also hand this module a callback from the shell's event path that
/// has to stay fast for ever after, for a feature whose whole job is to notice
/// something a second or two later. A two-second sweep of <c>EnumWindows</c>
/// costs tens of microseconds and has no lifetime hazards at all.
/// </summary>
internal sealed class QuitOnClose : IDisposable
{
    /// <summary>
    /// What is known about one watched process. Keyed by process id, so two copies
    /// of the same program are tracked apart from each other.
    /// </summary>
    private sealed class Watched
    {
        /// <summary>True once this process has been seen with a window of its own.</summary>
        public bool HasHadAWindow { get; set; }

        /// <summary>When it was asked to close, so it is not asked twice.</summary>
        public DateTime? AskedAt { get; set; }

        public string App { get; set; } = string.Empty;
    }

    private readonly Dictionary<uint, Watched> _watched = [];
    private readonly System.Windows.Threading.DispatcherTimer _timer;

    private SnapOptions _options;

    internal QuitOnClose(SnapOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));

        _timer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(2),
        };

        _timer.Tick += (_, _) => Sweep();
    }

    /// <summary>How many processes are being kept an eye on. For the harness and the log.</summary>
    internal int WatchedCount => _watched.Count;

    internal void Start()
    {
        if (!_options.QuitOnCloseEnabled || _options.QuitOnCloseApps.Count == 0)
        {
            _timer.Stop();
            return;
        }

        // The first sweep establishes what is already open. Without it, a program
        // on the list that happens to have no window at the moment Islet starts
        // would be asked to quit immediately, which is not what "when its last
        // window closes" means.
        Sweep();
        _timer.Start();
    }

    internal void Stop()
    {
        _timer.Stop();
        _watched.Clear();
    }

    internal void ApplyOptions(SnapOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));

        Stop();
        Start();
    }

    public void Dispose() => Stop();

    // ------------------------------------------------------------------

    /// <summary>
    /// One pass: who is on the list, who has windows, and who has just lost their
    /// last one. Internal so the harness can drive it without waiting for a timer.
    /// </summary>
    internal void Sweep()
    {
        if (!_options.QuitOnCloseEnabled) return;

        var withWindows = new Dictionary<uint, string>();

        foreach (var window in WindowList.Visible())
        {
            if (!_options.QuitsOnClose(window.ExecutablePath)) continue;
            withWindows[window.ProcessId] = window.App;
        }

        foreach (var (processId, app) in withWindows)
        {
            if (!_watched.TryGetValue(processId, out var state))
            {
                state = new Watched();
                _watched[processId] = state;
            }

            state.App = app;
            state.HasHadAWindow = true;

            // A window is open again, so whatever was asked before is settled.
            state.AskedAt = null;
        }

        foreach (var processId in _watched.Keys.ToArray())
        {
            if (withWindows.ContainsKey(processId)) continue;

            var state = _watched[processId];

            // Never seen with a window: it may have started in the tray on
            // purpose, and this module has no business ending it.
            if (!state.HasHadAWindow)
            {
                _watched.Remove(processId);
                continue;
            }

            if (state.AskedAt is { } asked)
            {
                if (DateTime.UtcNow - asked < TimeSpan.FromSeconds(10)) continue;

                // It was asked and it is still here. That is its answer, and this
                // module does not get a second say.
                Log.Write(string.Create(CultureInfo.InvariantCulture,
                    $"snap: {state.App} did not close when asked; Islet will not force it"));

                _watched.Remove(processId);
                continue;
            }

            if (!IsStillRunning(processId))
            {
                _watched.Remove(processId);
                continue;
            }

            Ask(processId, state);
        }
    }

    /// <summary>
    /// Sends the close to every top-level window the process has left — which for
    /// a program sitting in the tray is one invisible, untitled window, the one
    /// its icon hangs off. None of the switcher's rules about what counts as a
    /// window apply here, which is why this uses the raw list.
    /// </summary>
    private void Ask(uint processId, Watched state)
    {
        var windows = WindowList.WindowsOf(processId);

        if (windows.Count == 0)
        {
            // Nothing left to send to. The process is running without any window
            // at all, which means it has no message loop to ask; leave it be.
            Log.Write(string.Create(CultureInfo.InvariantCulture,
                $"snap: {state.App} has no window left to ask; leaving it running"));

            _watched.Remove(processId);
            return;
        }

        foreach (var hwnd in windows) WindowActions.AskToClose(hwnd);

        state.AskedAt = DateTime.UtcNow;

        Log.Write(string.Create(CultureInfo.InvariantCulture,
            $"snap: {state.App} closed its last window; asked it to quit"));
    }

    /// <summary>
    /// Whether a process id still belongs to something. <c>OpenProcess</c> with the
    /// limited query right rather than <c>Process.GetProcessById</c>, which throws
    /// for a process that has gone and costs an exception every sweep.
    /// </summary>
    private static bool IsStillRunning(uint processId)
    {
        var handle = NativeMethods.OpenProcess(NativeMethods.ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero) return false;

        NativeMethods.CloseHandle(handle);
        return true;
    }
}
