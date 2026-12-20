// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.DynamicIsland;

/// <summary>
/// Watches one folder and says when something finishes arriving in it.
///
/// The plumbing only. Whether a file is finished is
/// <see cref="DownloadDetector"/>'s judgement, and nothing in here second-guesses it.
///
/// Two mechanisms, because neither is sufficient alone:
///
///   <b>A FileSystemWatcher</b>, for latency. It is the reason a notice appears a
///   second after a download rather than up to a minute after it. It is not trusted
///   for correctness: its buffer overruns under load and it drops events silently
///   when it does, which is the documented behaviour and not a bug to work around.
///   Here, a dropped event costs nothing, because —
///
///   <b>A directory scan</b>, for correctness. Every file, every pass, compared
///   against the detector's state. This is what actually decides anything; the
///   watcher above only changes how often it happens.
///
/// How often is the whole of the cost argument. The scan runs every couple of
/// seconds while something is in flight — a part-written file in the folder, a
/// candidate being watched towards completion, or a FileSystemWatcher event in the
/// last minute — and once a minute the rest of the time. An idle Downloads folder
/// costs one <c>EnumerateFiles</c> a minute on a background thread, which does not
/// show up anywhere. Nothing here spins, and nothing here holds a thread.
/// </summary>
internal sealed class DownloadWatcher : IDisposable
{
    /// <summary>How long after the last filesystem event the folder is still "active".</summary>
    private static readonly TimeSpan ActiveFor = TimeSpan.FromSeconds(60);

    /// <summary>The cadence when nothing is happening. Cheap enough to be the floor.</summary>
    private static readonly TimeSpan IdleInterval = TimeSpan.FromSeconds(60);

    private readonly DownloadDetector _detector;
    private readonly DispatcherTimer _timer;
    private readonly Action<IslandNotice> _post;
    private readonly string _folder;
    private readonly TimeSpan _busyInterval;

    private FileSystemWatcher? _watcher;
    private DateTime _lastEvent = DateTime.MinValue;
    private bool _scanning;
    private bool _seeded;
    private bool _stopped;

    internal DownloadWatcher(string folder, TimeSpan settle, Dispatcher dispatcher, Action<IslandNotice> post)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);

        _folder = folder;
        _post = post;
        _busyInterval = settle;
        _detector = new DownloadDetector(settle);

        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = IdleInterval,
        };
        _timer.Tick += (_, _) => Pass();
    }

    /// <summary>How many downloads have been announced. For the checks and the log.</summary>
    internal int Announced { get; private set; }

    internal void Start()
    {
        if (!Directory.Exists(_folder))
        {
            Log.Write($"island: downloads folder '{_folder}' is not there, not watching");
            return;
        }

        try
        {
            _watcher = new FileSystemWatcher(_folder)
            {
                // Size and LastWrite are what a growing file changes; FileName is the
                // rename at the end of a Chromium download, which is the event that
                // matters most and the one a size filter alone would miss.
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite,
                IncludeSubdirectories = false,
                InternalBufferSize = 64 * 1024,
            };

            _watcher.Created += OnFileEvent;
            _watcher.Changed += OnFileEvent;
            _watcher.Renamed += OnFileEvent;
            _watcher.Deleted += OnFileEvent;

            // A buffer overrun is not an error to report, it is the reason the scan
            // exists. Noted once so that a machine where it happens constantly can
            // be recognised from the log.
            _watcher.Error += (_, e) => Log.Write($"island: downloads watcher hiccup ({e.GetException().GetType().Name})");

            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            // No watcher is survivable: the scan still runs, just at the idle rate.
            Log.Write($"island: could not watch '{_folder}' ({ex.GetType().Name}), falling back to scanning");
            _watcher = null;
        }

        _timer.Start();
        Pass();

        Log.Write($"island: watching '{_folder}' for finished downloads");
    }

    public void Dispose()
    {
        _stopped = true;
        _timer.Stop();

        if (_watcher is null) return;

        _watcher.EnableRaisingEvents = false;
        _watcher.Dispose();
        _watcher = null;
    }

    /// <summary>
    /// FileSystemWatcher raises these on its own thread. Nothing is done here beyond
    /// noting the time: the work belongs on the timer, which is what keeps a
    /// hundred events for one file from becoming a hundred directory scans.
    /// </summary>
    private void OnFileEvent(object sender, FileSystemEventArgs e)
    {
        _lastEvent = DateTime.UtcNow;

        // Pull the next scan forward rather than running one here. Interval is read
        // and written on the dispatcher thread only, which is why this hops.
        _timer.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Quicken));
    }

    private void Quicken()
    {
        if (_stopped || _timer.Interval == _busyInterval) return;

        _timer.Interval = _busyInterval;

        // Restarting is what makes the new interval take effect now rather than at
        // the end of the minute already running.
        _timer.Stop();
        _timer.Start();
    }

    /// <summary>
    /// One look at the folder. Everything that touches the disk happens on a
    /// background thread; everything that touches the island happens back here.
    /// </summary>
    private void Pass()
    {
        if (_stopped || _scanning) return;

        _scanning = true;
        _ = PassAsync();
    }

    private async Task PassAsync()
    {
        try
        {
            // Not a blocking wait. The Watch module's notes record what happens to
            // GetAwaiter().GetResult() inside a dispatcher, and the answer is a hang
            // that even its own timeout cannot break.
            var finished = await Task.Run(Scan).ConfigureAwait(true);

            if (_stopped) return;

            foreach (var file in finished) Announce(file);

            Settle();
        }
        catch (Exception ex)
        {
            // This runs detached from anything that would surface an exception, so
            // without this the failure is a task nobody awaits and an empty log.
            Log.Write($"island: download scan failed: {ex}");
        }
        finally
        {
            _scanning = false;
        }
    }

    /// <summary>
    /// The disk half: enumerate, snapshot, hand to the detector. Runs on the thread
    /// pool, and the detector is only ever touched from here, one pass at a time.
    /// </summary>
    private List<FileSnapshot> Scan()
    {
        var now = new List<FileSnapshot>();

        try
        {
            foreach (var path in Directory.EnumerateFiles(_folder))
            {
                try
                {
                    var info = new FileInfo(path);
                    if (!info.Exists) continue;

                    // Hidden and system files are the shell's business, not a
                    // download: desktop.ini, Thumbs.db, and the hidden placeholders
                    // some sync clients leave behind.
                    if ((info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;

                    now.Add(new FileSnapshot(path, info.Length, info.LastWriteTimeUtc));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // One unreadable file must not stop the pass.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            return [];
        }

        if (!_seeded)
        {
            // Everything already here is invisible from now on. Turning this on
            // should not replay a year of downloads, and the first pass is the only
            // chance to decide that.
            _detector.Seed(now);
            _seeded = true;
            return [];
        }

        return _detector.Examine(now, DateTime.UtcNow, CanOpenExclusively);
    }

    /// <summary>
    /// Whether anyone else has this file open.
    ///
    /// The test that actually decides a download is over, and the reason is that a
    /// browser keeps its output file open from the first byte to the last. Opening
    /// with <see cref="FileShare.None"/> means no other handle may exist — not even
    /// a reader — so this fails for the whole of a download and succeeds the instant
    /// it ends.
    ///
    /// <see cref="FileOptions.None"/> and a one-byte buffer: nothing is read, the
    /// handle exists only to be refused.
    /// </summary>
    private static bool CanOpenExclusively(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None, 1, FileOptions.None);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void Announce(FileSnapshot file)
    {
        Announced++;

        var name = Path.GetFileName(file.Path);
        Log.Write($"island: '{name}' finished downloading ({file.Length} bytes)");

        _post(new IslandNotice("\uE896", name, Describe(file.Length)) { FilePath = file.Path });
    }

    /// <summary>
    /// A size somebody can read at a glance. Whole units below ten, because "1.4 GB"
    /// tells you something and "1.43 GB" does not, and the island is a thing people
    /// look at for half a second.
    /// </summary>
    internal static string Describe(long bytes)
    {
        string[] units = ["bytes", "KB", "MB", "GB", "TB"];

        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        var format = unit == 0 ? "0" : value < 10 ? "0.0" : "0";
        return value.ToString(format, CultureInfo.CurrentCulture) + " " + units[unit];
    }

    /// <summary>
    /// Chooses the next cadence. Fast while something is in flight or the folder was
    /// touched in the last minute, slow otherwise — which, on a machine nobody is
    /// downloading anything on, is all the time.
    /// </summary>
    private void Settle()
    {
        var active = _detector.Busy || DateTime.UtcNow - _lastEvent < ActiveFor;
        var wanted = active ? _busyInterval : IdleInterval;

        if (_timer.Interval == wanted) return;

        _timer.Interval = wanted;
        _timer.Stop();
        _timer.Start();
    }
}
