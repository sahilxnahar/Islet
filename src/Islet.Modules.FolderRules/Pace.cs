// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.FolderRules;

/// <summary>The clock, the one timer and the other thread. The checks have one of their own that they turn by hand.</summary>
internal interface IPace
{
    DateTime UtcNow { get; }

    /// <summary>Calls back once after this long, instead of whatever was asked for before. Null for not at all.</summary>
    void Arm(TimeSpan? after, Action due);

    /// <summary>Does something on another thread, and then the second thing on this one.</summary>
    void Away(Action work, Action back);

    /// <summary>From any thread to this one.</summary>
    void Here(Action what);

    /// <summary>Says when anything in a folder changes, from any thread. Null when it cannot be watched.</summary>
    IDisposable? Watch(string folder, bool below, Action changed);
}

internal sealed class WindowsPace : IPace
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private DispatcherTimer? _timer;

    public DateTime UtcNow => DateTime.UtcNow;

    public void Arm(TimeSpan? after, Action due)
    {
        _timer?.Stop();
        _timer = null;
        if (after is not { } wait) return;
        _timer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = wait > TimeSpan.Zero ? wait : TimeSpan.FromMilliseconds(1) };
        _timer.Tick += (_, _) =>
        {
            _timer?.Stop();
            due();
        };
        _timer.Start();
    }

    public void Away(Action work, Action back) => Task.Run(() =>
    {
        try { work(); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Write($"folder rules: something went wrong while looking ({ex.GetType().Name})"); }
        Here(back);
    });

    public void Here(Action what)
    {
        if (!_dispatcher.HasShutdownStarted) _dispatcher.BeginInvoke(what);
    }

    /// <summary>Windows says so by itself. Nothing is asked again and again.</summary>
    public IDisposable? Watch(string folder, bool below, Action changed)
    {
        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = below, NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite };
            watcher.Created += (_, _) => changed();
            watcher.Changed += (_, _) => changed();
            watcher.Renamed += (_, _) => changed();

            // Too much at once to be told one by one, or the folder has gone. Either way: look.
            watcher.Error += (_, _) => changed();
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Log.Write($"folder rules: a folder could not be watched ({ex.GetType().Name})");
            watcher?.Dispose();
            return null;
        }
    }
}
