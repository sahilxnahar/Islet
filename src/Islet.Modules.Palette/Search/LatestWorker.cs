// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Palette.Search;

/// <summary>
/// A thread for asking Windows things that take a while, which only ever does the last
/// thing it was given.
///
/// Whatever was waiting when the next key was pressed is dropped without being started.
/// The thread is there only while the palette is open and something has been asked, and
/// is single-threaded because the shell and the index's driver both want it so.
/// </summary>
internal sealed class LatestWorker(string name) : IDisposable
{
    private readonly Lock _gate = new();
    private readonly AutoResetEvent _news = new(false);
    private Action<Func<bool>>? _next;
    private Thread? _thread;
    private bool _ended;

    /// <param name="work">Told, by the question it is handed, when it has been overtaken.</param>
    /// <param name="after">How long to wait first, so that a burst of keys is one question.</param>
    public void Do(Action<Func<bool>> work, TimeSpan after)
    {
        lock (_gate)
        {
            if (_ended) return;

            _next = stale =>
            {
                if (after > TimeSpan.Zero && Waited(after, stale)) work(stale);
                else if (after <= TimeSpan.Zero) work(stale);
            };

            if (_thread is null)
            {
                _thread = new Thread(Loop) { IsBackground = true, Name = name };
                _thread.SetApartmentState(ApartmentState.STA);
                _thread.Start();
            }
        }

        _news.Set();
    }

    /// <summary>Forgets what is waiting and tells what is running that nobody wants it.</summary>
    public void Drop()
    {
        lock (_gate) _next = null;
        Interlocked.Increment(ref _version);
        _news.Set();
    }

    /// <summary>Does not wait. A question Windows is slow over ends with its answer.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _ended = true;
            _next = null;
        }

        Interlocked.Increment(ref _version);
        _news.Set();
    }

    /// <summary>Run on the thread as it ends, to give back what was opened there.</summary>
    public Action? Closing { get; init; }

    private int _version;

    private bool Waited(TimeSpan time, Func<bool> stale)
    {
        // Woken early means there is news, and then this is no longer the last thing.
        var until = Environment.TickCount64 + (long)time.TotalMilliseconds;
        while (!stale())
        {
            var left = until - Environment.TickCount64;
            if (left <= 0) return true;
            _news.WaitOne((int)left);
        }

        return false;
    }

    private void Loop()
    {
        while (true)
        {
            Action<Func<bool>>? work;
            int version;
            bool ended;

            lock (_gate)
            {
                (work, _next) = (_next, null);
                version = Volatile.Read(ref _version);
                ended = _ended;
            }

            if (ended) break;

            if (work is null)
            {
                _news.WaitOne();
                continue;
            }

            try
            {
                work(() =>
                {
                    if (Volatile.Read(ref _version) != version) return true;
                    lock (_gate) return _next is not null || _ended;
                });
            }
            catch (Exception ex)
            {
                // Only what sort of thing it was. The message may have a file's name in it.
                Log.Write($"{name} gave up on one ({ex.GetType().Name})");
            }
        }

        // The event is left to the collector: Dispose may be about to set it.
        Closing?.Invoke();
    }
}
