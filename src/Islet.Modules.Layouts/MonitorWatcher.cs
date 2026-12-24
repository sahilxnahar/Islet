// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.Layouts;

/// <summary>
/// Joins <see cref="MonitorMemory"/> to the machine. Exists only while the setting is on.
///
/// What it costs: three hooks that call back when a window is moved, minimised or
/// brought forward, no thread, and a one-shot timer that runs only when one of those
/// has happened. An idle desktop raises nothing and wakes nothing.
///
/// There is no hook for a window moved by the keyboard or by another program, because
/// the one Windows offers also reports every blink of a text cursor in every program.
/// Such a move is picked up with the next one of the other kinds, which in practice is
/// the next time somebody clicks on a different window.
/// </summary>
internal sealed class MonitorWatcher : IDisposable
{
    private readonly MonitorMemory _memory;
    private readonly Func<SavedLayout, Task> _putBack;
    private readonly Func<Task<SavedLayout>> _record;
    private readonly Action _keep;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer;
    private readonly List<IntPtr> _hooks = [];

    /// <summary>Held in a field: Windows keeps only the pointer, and would call into a collected delegate.</summary>
    private readonly NativeMethods.WinEventProc _onWindow;

    private bool _disposed;

    /// <param name="keep">Writes the remembered sets to disk. Called once per display change, not per record.</param>
    internal MonitorWatcher(
        List<SavedLayout> sets, Func<Task<SavedLayout>> record, Func<SavedLayout, Task> putBack, Action keep)
    {
        _memory = new MonitorMemory(sets, SavedScreen.Attached);
        _record = record;
        _putBack = putBack;
        _keep = keep;
        _dispatcher = Dispatcher.CurrentDispatcher;

        _timer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher);
        _timer.Tick += OnTimer;

        _onWindow = OnWindow;
        Hook(NativeMethods.EventSystemForeground, NativeMethods.EventSystemForeground);
        Hook(NativeMethods.EventSystemMoveSizeEnd, NativeMethods.EventSystemMoveSizeEnd);
        Hook(NativeMethods.EventSystemMinimizeStart, NativeMethods.EventSystemMinimizeEnd);

        // These arrive on a thread that belongs to SystemEvents, and they are static,
        // so whatever subscribes has to unsubscribe or is never let go.
        SystemEvents.DisplaySettingsChanged += OnDisplays;
        SystemEvents.SessionSwitch += OnSession;

        _memory.Start(DateTime.UtcNow);
        Arm();
    }

    private void Hook(uint first, uint last)
    {
        var hook = NativeMethods.SetWinEventHook(
            first, last, IntPtr.Zero, _onWindow, 0, 0, NativeMethods.WinEventQuietly);

        if (hook != IntPtr.Zero) _hooks.Add(hook);
        else Log.Write("layouts: Windows refused a window hook; some moves will not be noticed");
    }

    private void OnWindow(IntPtr hook, uint kind, IntPtr hwnd, int objectId, int childId, uint thread, uint time)
    {
        if (_disposed) return;
        _memory.WindowsMoved(DateTime.UtcNow);
        Arm();
    }

    private void OnDisplays(object? sender, EventArgs e) => Post(() => _memory.DisplaysChanged(DateTime.UtcNow));

    private void OnSession(object sender, SessionSwitchEventArgs e)
    {
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect:
                Post(_memory.Locked);
                break;
            case SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect:
                Post(() => _memory.Unlocked(DateTime.UtcNow));
                break;
        }
    }

    private void Post(Action what) => _dispatcher.BeginInvoke(() =>
    {
        if (_disposed) return;
        what();
        Arm();
    });

    /// <summary>Runs the timer until the next thing is due, or not at all.</summary>
    private void Arm()
    {
        _timer.Stop();
        if (_disposed || _memory.NextDue is not { } due) return;

        var wait = due - DateTime.UtcNow;
        _timer.Interval = wait > TimeSpan.Zero ? wait : TimeSpan.FromMilliseconds(1);
        _timer.Start();
    }

    private async void OnTimer(object? sender, EventArgs e)
    {
        _timer.Stop();

        // An exception leaving an async void handler ends the whole app.
        try
        {
            var step = _memory.Tick(DateTime.UtcNow);

            if (step.Action == MemoryAction.Record)
            {
                var layout = await _record();
                if (_disposed) return;
                _memory.Captured(layout, DateTime.UtcNow);
            }
            else if (step.Action == MemoryAction.PutBack && step.Layout is { } layout)
            {
                _keep();
                await _putBack(layout);
                if (_disposed) return;
                _memory.PutBackDone(DateTime.UtcNow);
            }
        }
        catch (Exception ex)
        {
            Log.Write($"layouts: following the monitors failed ({ex.GetType().Name}: {ex.Message})");
            _memory.PutBackDone(DateTime.UtcNow);
        }

        Arm();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _timer.Stop();
        _timer.Tick -= OnTimer;
        SystemEvents.DisplaySettingsChanged -= OnDisplays;
        SystemEvents.SessionSwitch -= OnSession;
        foreach (var hook in _hooks) _ = NativeMethods.UnhookWinEvent(hook);
        _hooks.Clear();
    }
}
