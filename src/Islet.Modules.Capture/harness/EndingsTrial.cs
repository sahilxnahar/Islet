// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using Islet.Core;
using Islet.Modules.Capture.Recording;
using Microsoft.Win32;

namespace Islet.Modules.Capture.Harness;

/// <summary>
/// The whole of recording as the module does it, on a small window of its own in the corner
/// of the screen, and every way that a recording can end. Everything is deleted afterwards.
/// </summary>
internal static class EndingsTrial
{
    private const int Width = 640, Height = 360;

    private static int _failed;

    internal static int Run(bool few)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Directory.CreateDirectory(RecordingTrial.Folder);
        var place = RecordingTrial.Corner(Width, Height);
        var window = new ClockWindow(Width, Height, place);
        window.Show();
        Drawn.Wait(800);

        try
        {
            Chosen(app, LiveTrial.Handle(window));
            Area(app, place);
            Resized(window, place);
            Edited(window);
            Held(window);
            if (few)
            {
                if (_failed > 0) Console.WriteLine(string.Join(Environment.NewLine, Directory.GetFiles(RecordingTrial.Folder)) + Environment.NewLine + (File.Exists(Log.FilePath) ? File.ReadAllText(Log.FilePath) : "nothing in the log"));
                return _failed;
            }

            Paused(window);
            Told(window);
            Unwritable(window);
            Killed();
            Closed();
        }
        finally
        {
            Notice.CloseAny();
            window.Close();
            RecordingTrial.Clear();
        }

        if (_failed > 0 && File.Exists(Log.FilePath)) Console.WriteLine(File.ReadAllText(Log.FilePath));
        Console.WriteLine(_failed == 0 ? "All right." : $"{_failed} FAILED.");
        return _failed;
    }

    /// <summary>The file as it was written, put into an ordinary one again and again: nothing may be missing from any.</summary>
    internal static int Copies(int films, int copies)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var window = new ClockWindow(Width, Height, RecordingTrial.Corner(Width, Height));
        window.Show();
        Drawn.Wait(500);
        try
        {
            for (var f = 0; f < films; f++)
            {
                using var recorder = Go(window);
                Drawn.Wait(2500 + (f * 137 % 1000));
                recorder.Stop(StopReason.Leaving);
                while (!recorder.IsDone) Drawn.Wait(5);
                var result = recorder.Result!;
                var direct = Count(result.Path!);
                var missing = 0;
                for (var i = 0; i < copies; i++)
                {
                    var to = Path.Combine(RecordingTrial.Folder, $"copy {f} {i}.mp4");
                    var done = FilmCopy.Rewrite(result.Path!, to, () => false);
                    var (pictures, length) = done ? Count(to) : default;
                    if (pictures == result.Pictures) continue;
                    missing++;
                    Console.WriteLine($"  film {f}, copy {i}: {done}, {pictures} pictures of {result.Pictures}, says {length:0.00} s");
                }

                _failed += missing;
                Console.WriteLine($"film {f}: {result.Length.TotalSeconds:0.00} s, {result.Pictures} pictures, {direct.Pictures} read as it was written, {missing} of {copies} copies short");
            }
        }
        finally
        {
            window.Close();
            RecordingTrial.Clear();
        }

        return _failed;
    }

    /// <summary>Many short recordings, ended as usual, with every picture counted in what is left of each.</summary>
    internal static int Many(int films)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var place = RecordingTrial.Corner(Width, Height);
        var window = new ClockWindow(Width, Height, place);
        window.Show();
        Drawn.Wait(500);
        try
        {
            for (var f = 0; f < films; f++)
            {
                using var recorder = Go(window);
                Drawn.Wait(1000);
                Move(400, 300);
                Drawn.Wait(1000);
                Move(Width + 200, Height);
                Drawn.Wait(1000);
                Move(Width, Height);
                var result = End(recorder);
                var (pictures, says) = Count(result.Path!);
                var pieces = File.ReadAllText(result.Path!, System.Text.Encoding.Latin1).Split("moof").Length - 1;
                var ok = pictures == result.Pictures && Math.Abs(says - result.Length.TotalSeconds) < 0.05;
                if (!ok) _failed++;
                if (!ok || f % 10 == 0) Console.WriteLine($"film {f}: {result.Length.TotalSeconds:0.00} s, {result.Pictures} pictures; the file has {pictures} and says {says:0.00} s, in {pieces} pieces");
            }
        }
        finally
        {
            window.Close();
            if (_failed == 0) RecordingTrial.Clear();
        }

        void Move(int width, int height) => NativeMethods.SetWindowPos(
            LiveTrial.Handle(window), IntPtr.Zero, place.Left - 200, place.Top, width, height, NativeMethods.SwpNoZOrder | NativeMethods.SwpNoActivate);

        Console.WriteLine($"{_failed} of {films} wrong. {(File.Exists(Log.FilePath) ? string.Join(Environment.NewLine, File.ReadAllLines(Log.FilePath).TakeLast(5)) : string.Empty)}");
        return _failed;
    }

    private static (int Pictures, double Says) Count(string path)
    {
        using var film = FilmReader.Open(path, 160);
        var count = 0;
        while (film.Next() is not null) count++;
        return (count, film.Length.TotalSeconds);
    }

    /// <summary>What the child does until it is killed.</summary>
    internal static int UntilKilled(string folder)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var window = new ClockWindow(Width, Height, RecordingTrial.Corner(Width, Height));
        window.Show();
        Drawn.Wait(500);
        var recorder = Go(window, plan => plan with { Folder = folder });
        while (true)
        {
            Console.WriteLine(recorder.Length.TotalSeconds.ToString("0.000", CultureInfo.InvariantCulture));
            Drawn.Wait(100);
        }
    }

    /// <summary>With the overlay somewhere nobody looks, and the pointer's part done by calls.</summary>
    private static void Chosen(Application app, IntPtr window)
    {
        var away = new ScreenRect(-9000, -6000, -8200, -5400);
        var page = Drawn.Page(away.Width, away.Height);
        var box = new WindowBox(window, new ScreenRect(away.Left + 100, away.Top + 100, away.Left + 500, away.Top + 400), Protection.None);
        foreach (var aim in (CaptureAim[])[CaptureAim.Area, CaptureAim.Window])
        {
            RecordingTarget? chosen = null;
            var open = -1;
            var capturer = new Capturer(new CaptureOptions()) { PickFolder = _ => null };
            capturer.Record = (target, _) => (chosen, open) = (target, app.Windows.OfType<OverlayWindow>().Count());
            var session = new CaptureSession(Drawn.Invented(away, 1.25, page), aim == CaptureAim.Window ? [box] : [], CaptureTool.Recording, aim, away.Left + 5, away.Top + 5);
            capturer.Open(session, takeKeyboard: false);
            session.PointerMoved(away.Left + 120, away.Top + 120);
            session.PointerDown(away.Left + 120, away.Top + 120, 8);
            if (aim == CaptureAim.Area) session.PointerMoved(away.Left + 319, away.Top + 219);
            session.PointerUp(aim == CaptureAim.Area ? away.Left + 319 : away.Left + 120, aim == CaptureAim.Area ? away.Top + 219 : away.Top + 120);
            Drawn.Wait(200);
            Check(
                aim == CaptureAim.Area ? "letting go of an area hands it over, once the overlay has closed" : "and a click on a window hands over the window",
                open == 0 && chosen is { } c && (aim == CaptureAim.Window ? c.Window == window : c.Window == IntPtr.Zero && c.Area is { Width: 200, Height: 100 }));
            capturer.Leave();
        }
    }

    private static void Area(Application app, ScreenRect place)
    {
        var area = new ScreenRect(place.Left + 10, place.Top + 10, place.Right - 9, place.Bottom - 10);
        var options = new CaptureOptions { RecordingFolder = RecordingTrial.Folder };

        // A colour that is nowhere else, for the bar and for a window that ought to be seen.
        app.Resources["Bg"] = System.Windows.Media.Brushes.Magenta;
        var seen = LiveTrial.Show(Solid(60, 40), new ScreenRect(area.Left + 20, area.Top + 280, area.Left + 80, area.Top + 320), "Islet recording trial, seen");
        using var control = new RecordingControl(options);

        control.Begin(new RecordingTarget(IntPtr.Zero, area));
        Drawn.Wait(1500);
        Check("the countdown is on, and the bar is not yet", app.Windows.OfType<Countdown>().Any() && control.Bar is null);
        Check("there is a line round the area", app.Windows.OfType<RecordingRing>().Any());
        while (control.Bar is not { State: "Recording" }) Drawn.Wait(20);

        // Over the middle of what is recorded, where it would be seen.
        var bar = LiveTrial.Handle(control.Bar);
        NativeMethods.SetWindowPos(bar, IntPtr.Zero, area.Left + 250, area.Top + 200, 0, 0, NativeMethods.SwpNoSize | NativeMethods.SwpNoZOrder | NativeMethods.SwpNoActivate);
        Drawn.Wait(2500);
        Check($"the bar says how long: {control.Bar.Time}", control.Bar.Time is "0:02" or "0:03");
        control.Stop();
        while (control.IsBusy) Drawn.Wait(10);
        Check("everything has gone afterwards, but for the notice", app.Windows.OfType<Window>().All(w => w is ClockWindow or Notice || w == seen));
        Check("the notice is there", app.Windows.OfType<Notice>().Any());
        Notice.CloseAny();
        seen.Close();
        app.Resources.Remove("Bg");

        using var film = FilmReader.Open(Newest());
        Check($"the film is the area, less the odd pixel: {film.Width} x {film.Height}", film is { Width: 620, Height: 340 });
        var last = film.At(film.Length - TimeSpan.FromSeconds(0.3))!;
        var (shown, other, black) = (0, 0, 0);
        for (var y = 0; y < 340; y++)
        {
            for (var x = 0; x < 620; x++)
            {
                var c = last.At(x, y);
                var ours = c is { R: > 200, G: < 60, B: > 200 };
                if (ours && x < 90 && y > 270) other++;
                else if (ours) shown++;
                else if (x is > 255 and < 380 && y is > 205 and < 225 && c.R + c.G + c.B < 30) black++;
            }
        }

        Check($"an ordinary window over it is in the film ({other} pixels of it)", other > 2000);
        Check($"the bar is not ({shown} pixels of it), and there is no black hole where it was ({black})", shown == 0 && black < 200);
        foreach (var narrow in (int[])[480, 333, 200])
        {
            using var less = FilmReader.Open(Newest(), narrow);
            var small = less.At(TimeSpan.FromSeconds(1))!;
            var (right, bottom) = (less.Width - 1, less.Height - 1);

            // Its words pass over them, so there is something dark on a side now and then.
            var darkest = new[]
            {
                Enumerable.Range(0, less.Height).Count(y => small.At(0, y).G < 60) / (double)less.Height,
                Enumerable.Range(0, less.Height).Count(y => small.At(right, y).G < 60) / (double)less.Height,
                Enumerable.Range(0, less.Width).Count(x => small.At(x, 0).G < 60) / (double)less.Width,
                Enumerable.Range(0, less.Width).Count(x => small.At(x, bottom).G < 60) / (double)less.Width,
            }.Max();
            Check($"made smaller, {less.Width} x {less.Height}, there is no black edge: at most {darkest:P0} of one is dark", darkest < 0.5);
        }

        Check("nor is the line round it", Enumerable.Range(0, 300).All(y => last.At(0, y).R < 120 && last.At(619, y).R < 120));
    }

    /// <summary>The window that trims, off the screen, with its buttons' work called.</summary>
    private static void Edited(ClockWindow window)
    {
        using var recorder = Go(window);
        Drawn.Wait(3000);
        var path = End(recorder).Path!;
        var before = File.ReadAllBytes(path);

        var edit = new EditWindow(path) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -9000, Top = -6000, ShowActivated = false, ShowInTaskbar = false };
        edit.Show();
        Drawn.Wait(1500);
        Check("the film is open in the window that trims", edit.Status.Contains("stays as it is", StringComparison.Ordinal));
        edit.Choose(TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(2));

        foreach (var gif in (bool[])[false, true])
        {
            // From the window's own loop, as a click comes.
            var saving = edit.Dispatcher.Invoke(() => edit.SaveAsync(gif));
            while (!saving.IsCompleted) Drawn.Wait(10);
            saving.GetAwaiter().GetResult();
            Check($"{edit.Status}", edit.Saved is { } saved && File.Exists(saved) && saved.EndsWith(gif ? ".gif" : " (part).mp4", StringComparison.Ordinal));
        }

        Check("the part is as long as was asked for", Math.Abs(Count(Path.ChangeExtension(path, null) + " (part).mp4").Says - 1.5) < 0.05);

        // Closed in the middle of it.
        var files = Directory.GetFiles(RecordingTrial.Folder).Length;
        var last = edit.Dispatcher.Invoke(() => edit.SaveAsync(gif: false));
        Drawn.Wait(150);
        edit.Close();
        while (!last.IsCompleted) Drawn.Wait(10);
        last.GetAwaiter().GetResult();
        Drawn.Wait(300);
        Check("closing the window in the middle leaves nothing half made", Directory.GetFiles(RecordingTrial.Folder).Length == files);
        Check("and the recording is as it was, and nobody has it open", File.ReadAllBytes(path).SequenceEqual(before) && Free(path));

        static bool Free(string file)
        {
            using var open = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
    }

    /// <summary>
    /// Another program opens every file as soon as it is there and for a moment does not
    /// let go, as one that looks for viruses may.
    /// </summary>
    private static void Held(ClockWindow window)
    {
        var over = false;
        var held = 0;
        var holder = new Thread(() =>
        {
            var seen = new HashSet<string>();
            while (!Volatile.Read(ref over))
            {
                foreach (var file in Directory.GetFiles(RecordingTrial.Folder).Where(f => !seen.Contains(f)))
                {
                    try
                    {
                        using var open = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
                        seen.Add(file);
                        held++;
                        Thread.Sleep(400);
                    }
                    catch (IOException)
                    {
                        // Still being written.
                    }
                }

                Thread.Sleep(1);
            }
        });
        holder.Start();
        foreach (var file in Directory.GetFiles(RecordingTrial.Folder)) File.Delete(file);

        using var recorder = Go(window);
        Drawn.Wait(3000);
        var watch = Stopwatch.StartNew();
        var result = End(recorder);
        var took = watch.ElapsedMilliseconds;
        Volatile.Write(ref over, true);
        holder.Join();

        foreach (var file in Directory.GetFiles(RecordingTrial.Folder)) Console.WriteLine($"        {Path.GetFileName(file)}: {new FileInfo(file).Length} bytes, {Count(file)}");
        var (pictures, says) = Count(result.Path!);
        Console.WriteLine($"        {held} files held; {Path.GetFileName(result.Path)}, {pictures} pictures of {result.Pictures}, says {says:0.00} s of {result.Length.TotalSeconds:0.00}, closed after {took} ms");
        Check(
            "another program holding the files for a moment changes nothing",
            held > 0 && result.Path!.EndsWith(".mp4", StringComparison.Ordinal) && pictures == result.Pictures && Math.Abs(says - result.Length.TotalSeconds) < 0.05 && Directory.GetFiles(RecordingTrial.Folder).Length == 1);
    }

    private static void Paused(ClockWindow window)
    {
        using var recorder = Go(window);
        Drawn.Wait(2000);
        recorder.Pause();
        Drawn.Wait(300);
        var before = recorder.Length;
        Drawn.Wait(1500);
        Check("time stands still in a pause", recorder.Length == before);
        recorder.Resume();
        Drawn.Wait(1500);
        var result = End(recorder);

        double previous = -1, longest = 0;
        var small = 0;
        using var film = FilmReader.Open(result.Path!);
        while (film.Next() is { } next)
        {
            if (ClockWindow.Read(next.Picture) is not { } drawn) continue;
            if (previous >= 0 && drawn - previous > 100) small++;
            if (previous >= 0) longest = Math.Max(longest, drawn - previous);
            previous = drawn;
        }

        Check($"and what happened in it is not in the film: one step of {longest:0} ms in {film.Length.TotalSeconds:0.00} s", small == 1 && longest is > 1700 and < 2100 && film.Length.TotalSeconds is > 3.3 and < 4);
    }

    private static void Resized(ClockWindow window, ScreenRect place)
    {
        using var recorder = Go(window);
        Drawn.Wait(1000);
        Size(400, 300);
        Drawn.Wait(1000);
        Size(Width + 200, Height);
        Drawn.Wait(1000);
        Size(Width, Height);
        var result = End(recorder);
        using var film = FilmReader.Open(result.Path!);
        Console.WriteLine($"        {result.Reason}, {result.Length.TotalSeconds:0.00} s, {result.Missed} missed; the file says {film.Length.TotalSeconds:0.00} s");
        Check("the file is as long as the recording", Math.Abs((film.Length - result.Length).TotalSeconds) < 0.05);
        Check("the very end can be shown, and past it", film.At(film.Length) is { } end && ClockWindow.Read(end) is not null && film.At(film.Length * 2) is not null);
        var small = film.At(TimeSpan.FromSeconds(1.7))!;
        Check("a window made smaller leaves black beside it", small.At(500, 340) is { R: < 10, G: < 10, B: < 10 } && small.At(5, 5).B > 100);
        var large = film.At(TimeSpan.FromSeconds(2.7))!;
        Check("and made larger it is cut off, at the same size", film.Width == Width && ClockWindow.Read(large) is not null);

        void Size(int width, int height) => NativeMethods.SetWindowPos(
            LiveTrial.Handle(window), IntPtr.Zero, place.Left - 200, place.Top, width, height, NativeMethods.SwpNoZOrder | NativeMethods.SwpNoActivate);
    }

    /// <summary>What Windows would call, called here: the laptop belongs to somebody.</summary>
    private static void Told(ClockWindow window)
    {
        (string, StopReason, Action<Recorder>)[] ways =
        [
            ("locking the screen", StopReason.Locked, r => r.OnSession(r, new SessionSwitchEventArgs(SessionSwitchReason.SessionLock))),
            ("going to sleep", StopReason.Sleeping, r => r.OnPower(r, new PowerModeChangedEventArgs(PowerModes.Suspend))),
            ("signing out", StopReason.Leaving, r => r.OnEnding(r, new SessionEndingEventArgs(SessionEndReasons.Logoff))),
            ("Islet closing", StopReason.Leaving, r => r.Dispose()),
        ];

        foreach (var (what, reason, way) in ways)
        {
            using var recorder = Go(window);
            Drawn.Wait(1500);
            var watch = Stopwatch.StartNew();
            way(recorder);
            var held = watch.ElapsedMilliseconds;
            while (!recorder.IsDone) Drawn.Wait(5);
            Check($"{what}: saved, {Seconds(recorder.Result!)}, held up for {held} ms and closed after {watch.ElapsedMilliseconds}", recorder.Result!.Reason == reason && Seconds(recorder.Result!) > 1.3);
        }

        var room = 5L << 30;
        using var full = Go(window, plan => plan with { SpaceLeft = _ => Interlocked.Read(ref room) });
        Drawn.Wait(1200);
        Interlocked.Exchange(ref room, 400L << 20);
        while (!full.IsDone) Drawn.Wait(10);
        Check($"the disk nearly full: saved, {Seconds(full.Result!)}", full.Result!.Reason == StopReason.DiskNearlyFull && Seconds(full.Result!) > 1);
    }

    private static void Unwritable(ClockWindow window)
    {
        var file = Path.Combine(RecordingTrial.Folder, "a file");
        File.WriteAllText(file, "not a folder");
        foreach (var folder in (string[])[file, Path.Combine(RecordingTrial.Folder, "no\0such"), @"Q:\Nowhere"])
        {
            using var recorder = new Recorder(Plan(window) with { Folder = folder });
            recorder.Open();
            recorder.Begin();
            while (!recorder.IsDone) Drawn.Wait(10);
            Check("a folder that cannot be written in is a failure and not a crash", recorder.Result is { Path: null, Reason: StopReason.Failed });
        }
    }

    private static void Killed()
    {
        var folder = Path.Combine(RecordingTrial.Folder, "killed");
        Directory.CreateDirectory(folder);
        foreach (var seconds in (double[])[1.2, 5.3, 9.7])
        {
            using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"until-killed \"{folder}\"") { RedirectStandardOutput = true, UseShellExecute = false })!;
            var reached = 0.0;
            while (reached < seconds) reached = double.Parse(child.StandardOutput.ReadLine()!, CultureInfo.InvariantCulture);
            child.Kill();
            child.WaitForExit();

            var left = Directory.GetFiles(folder, "*" + RecordingFile.Unfinished);
            var saved = RecordingFile.Rescue(folder);
            var length = saved.Count == 1 ? Seconds(saved[0]) : 0;
            Console.WriteLine($"        killed at {reached:0.0} s: {left.Length} unfinished file, {length:0.0} s of it saved, {reached - length:0.0} s lost");
            Check("what is left can be played, and nothing else is", (saved.Count == 1 && length > 0 && reached - length < 3 && Directory.GetFiles(folder).Length == 1) || (seconds < 2 && length == 0));
            foreach (var file in Directory.GetFiles(folder)) File.Delete(file);
        }
    }

    private static void Closed()
    {
        var window = new ClockWindow(Width, Height, RecordingTrial.Corner(Width, Height));
        window.Show();
        Drawn.Wait(500);
        using var recorder = Go(window);
        Drawn.Wait(1500);
        window.Close();
        for (var i = 0; i < 500 && !recorder.IsDone; i++) Drawn.Wait(10);
        Check("closing the window ends it, and it is saved", recorder.Result is { Reason: StopReason.SourceGone } result && Seconds(result) > 1.3);
    }

    // ---- small things ----

    private static RecordingPlan Plan(ClockWindow window) =>
        new(new RecordingTarget(LiveTrial.Handle(window), default), RecordingTrial.Folder) { ShowPointer = false };

    private static Recorder Go(ClockWindow window, Func<RecordingPlan, RecordingPlan>? change = null)
    {
        var plan = Plan(window);
        var recorder = new Recorder(change?.Invoke(plan) ?? plan);
        recorder.Open();
        recorder.Begin();
        while (recorder.State < RecorderState.Recording) Drawn.Wait(5);
        return recorder;
    }

    private static RecordingResult End(Recorder recorder)
    {
        recorder.Stop();
        while (!recorder.IsDone) Drawn.Wait(5);
        return recorder.Result!;
    }

    private static bool Blue(Rgb colour) => Math.Abs(colour.R - 43) < 12 && Math.Abs(colour.G - 92) < 12 && Math.Abs(colour.B - 138) < 12;

    private static Pixels Solid(int width, int height)
    {
        var picture = Pixels.Blank(width, height);
        picture.Fill(new ScreenRect(0, 0, width, height), new Rgb(255, 0, 255));
        return picture;
    }

    private static string Newest() => new DirectoryInfo(RecordingTrial.Folder).GetFiles("*.mp4").MaxBy(f => f.LastWriteTimeUtc)!.FullName;

    private static double Seconds(RecordingResult result) => result.Path is null ? 0 : Seconds(result.Path);

    /// <summary>By reading all of it, and not by what the file says.</summary>
    private static double Seconds(string path)
    {
        using var film = FilmReader.Open(path);
        var last = TimeSpan.Zero;
        while (film.Next() is { } next) last = next.Time;
        return last.TotalSeconds;
    }

    private static void Check(string what, bool ok)
    {
        if (!ok) _failed++;
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}");
    }
}
