// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Presenter;

/// <summary>
/// A thread of its own for the tools, there only while one of them is on.
///
/// Everything else Islet shows shares one thread, and any of thirty-five modules can keep that
/// busy. A pen that waits for them would stutter, and worse, Escape would wait too, with the
/// screen covered.
/// </summary>
internal sealed class StageThread(Func<Action<Func<PresenterOptions, PresenterOptions>>, Stage> make, Action<Func<PresenterOptions, PresenterOptions>> change)
{
    private readonly Lock _gate = new();
    private Dispatcher? _dispatcher;
    private Thread? _thread;
    private Stage? _stage;

    /// <summary>Asked for and not done yet, so that the thread does not leave in between.</summary>
    private int _waiting;
    private volatile StageState _state = StageState.Nothing;

    /// <summary>What is on. From any thread.</summary>
    internal StageState State => _state;

    internal bool IsRunning
    {
        get
        {
            lock (_gate) return _dispatcher is not null;
        }
    }

    /// <summary>Raised on the thread of the tools.</summary>
    internal event Action? Changed;

    /// <param name="onlyIfRunning">For what makes no sense with nothing on, such as Undo.</param>
    internal void Do(Action<Stage> what, bool onlyIfRunning = false)
    {
        lock (_gate)
        {
            if (_dispatcher is null)
            {
                if (onlyIfRunning) return;
                Start();
            }

            _waiting++;
            _dispatcher!.BeginInvoke(DispatcherPriority.Send, () =>
            {
                try
                {
                    what(_stage!);
                }
                finally
                {
                    lock (_gate) _waiting--;
                    LeaveSoon();
                }
            });
        }
    }

    /// <summary>Everything off, and back when it is. Not longer than this, whatever happens.</summary>
    internal bool End(TimeSpan patience)
    {
        Thread? thread;
        lock (_gate) thread = _dispatcher is null ? null : _thread;
        if (thread is null) return true;

        Do(static stage => stage.End(), onlyIfRunning: true);
        if (thread.Join(patience)) return true;
        Log.Write("presenter: the tools took too long to end");
        return false;
    }

    private void Start()
    {
        using var ready = new ManualResetEventSlim();
        // Not translated: only a debugger shows the name of a thread.
        var thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "Islet presenter tools" };
        thread.SetApartmentState(ApartmentState.STA);
        _thread = thread;
        thread.Start();
        ready.Wait();
    }

    private void Run(ManualResetEventSlim ready)
    {
        // The one who waits holds the lock for us.
        var dispatcher = Dispatcher.CurrentDispatcher;
        dispatcher.UnhandledException += (_, e) =>
        {
            // Rather everything off than a screen that is covered by something broken.
            Log.Write($"presenter: something went wrong, so everything is off ({e.Exception.GetType().Name}: {e.Exception.Message})");
            e.Handled = true;
            _stage?.End();
            LeaveSoon();
        };

        var stage = make(change);
        stage.Changed += () =>
        {
            _state = stage.State;
            Changed?.Invoke();
            LeaveSoon();
        };
        _stage = stage;
        _dispatcher = dispatcher;
        ready.Set();
        Dispatcher.Run();

        // A picture of a screen is eight megabytes, and an app that then sits idle never has a
        // reason to collect. Twice, because a picture's own memory goes when it is finalised.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }

    private void LeaveSoon() => Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () =>
    {
        lock (_gate)
        {
            if (_waiting > 0 || _stage is null || _stage.IsActive || _dispatcher is null) return;
            _dispatcher = null;
            _stage = null;
            _thread = null;
        }

        Dispatcher.CurrentDispatcher.InvokeShutdown();
    });
}
