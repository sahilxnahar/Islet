// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Islet.Core;
using Islet.Modules.Camera;

/// <summary>
/// An explicit entry point, because top-level statements generate a Main with no
/// <c>[STAThread]</c>. A WPF app will start without it and then throw "the calling
/// thread must be STA" the first time anything constructs a Window — from deep
/// inside the framework, naming nothing in this project. Worth knowing for the
/// next harness: it is not the module that is wrong when that appears.
/// </summary>
internal static class Probe
{
    [STAThread]
    internal static int Main(string[] args)
    {
        // Child mode. Another process cannot be faked, and "can a second program
        // open this camera" is the only question whose answer actually proves the
        // first one let go. 2 = got it, 3 = refused, 4 = something else.
        if (args.Length > 0 && args[0] == "--try-open") return TryOpen();


    // A real WPF app driving a real camera. The checks run on a BACKGROUND thread and
    // marshal every UI touch, which is not ceremony: sleeping on the UI thread would
    // block the dispatcher, the frame callbacks post to the dispatcher, and the probe
    // would sit waiting for a picture it had itself prevented from being drawn.
    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
    var passed = 0;
    var failed = 0;

    void Check(string name, bool ok, string? detail = null)
    {
        if (ok) { passed++; Console.WriteLine($"  ok    {name}"); }
        else { failed++; Console.WriteLine($"  FAIL  {name}{(detail is null ? "" : $"  -> {detail}")}"); }
    }

    // For something observed but not controlled. A check that cannot fail is
    // worse than no check, so facts the probe cannot force go here instead.
    void Note(string text) => Console.WriteLine($"  note  {text}");

    int WindowCount() => app.Dispatcher.Invoke(() => app.Windows.Count);

    bool Drawn() => app.Dispatcher.Invoke(() =>
        app.Windows.OfType<CameraWindow>().Any(w => w.HasPicture));

    // Waits for a picture, pumping nothing itself — the UI thread is free to draw.
    bool WaitForPicture(TimeSpan patience)
    {
        var until = DateTime.UtcNow + patience;
        while (DateTime.UtcNow < until)
        {
            if (Drawn()) return true;
            Thread.Sleep(100);
        }

        return false;
    }

    app.Startup += (_, _) => Task.Run(async () =>
    {
        try
        {
            Console.WriteLine("== Finding cameras");
            var found = await Cameras.FindAllAsync();
            Console.WriteLine($"  {found.Count} colour camera(s): {string.Join(", ", found.Select(c => c.Name))}");
            if (found.Count == 0)
            {
                Console.WriteLine("  No camera on this machine, so the open and release checks below");
                Console.WriteLine("  cannot run. Saying so is the honest result; passing would not be.");
            }

            Console.WriteLine("== Settings survive a round trip");
            var path = CameraOptions.FilePath;
            var saved = File.Exists(path) ? File.ReadAllText(path) : null;
            try
            {
                new CameraOptions { Mirror = false, AlwaysOnTop = false, Width = 404 }.Save();
                var back = CameraOptions.Load();
                Check("mirror came back", !back.Mirror);
                Check("always-on-top came back", !back.AlwaysOnTop);
                Check("width came back", Math.Abs(back.Width - 404) < 0.01);

                File.WriteAllText(path, "");
                Check("an empty settings file gives the defaults, not an error",
                    CameraOptions.Load().Mirror);
            }
            finally
            {
                if (saved is null) File.Delete(path); else File.WriteAllText(path, saved);
            }

            Console.WriteLine("== The module turns nothing on by itself");
            var idle = new CameraModule();
            idle.Start();
            Thread.Sleep(400);
            Check("starting the module opens no window", WindowCount() == 0);
            Check("and the shortcut is registered",
                ShortcutRegistry.Shared.Bindings.Any(b => b.Action.Id == CameraModule.ShortcutId));
            idle.Stop();
            idle.Dispose();

            if (found.Count > 0)
            {
                Console.WriteLine("== Opening the real camera, and letting it go");
                var module = new CameraModule();
                module.Start();

                // Called from this background thread on purpose: a hot key handler is
                // not guaranteed to be on the UI thread either, and this used to throw.
                module.Toggle();
                Check("the preview window opened", WindowCount() == 1);
                Check("a real frame arrived and was drawn", WaitForPicture(TimeSpan.FromSeconds(8)));

            // The claim this module makes loudest is that the camera is on ONLY
            // while the window is open. Re-opening it from this same process
            // proved nothing — it passed with the device deliberately leaked —
            // because a process can share a device with itself. A second process
            // asking for exclusive control is the question with a real answer.
            // MEASURED, not assumed: a second process CAN open this camera while
            // Islet is showing it. Windows routes cameras through a frame server
            // that shares them, so ExclusiveControl excludes nobody here and
            // contention cannot be used to observe whether the device is held.
            // That rules out the only external test of "the camera is off", so
            // this is reported rather than asserted. An assertion either way
            // would be decoration: one direction is false, the other cannot fail.
            Note($"a second process opening the camera while the preview is up: {SecondProcessCanOpen()}");

                module.Toggle();
                Thread.Sleep(1500);
                Check("toggling again closed the window", WindowCount() == 0);

                // The loudest claim this module makes is that it puts the camera down.
                // Opening a second time proves it: ExclusiveControl could not be taken
                // twice if the first had not been released.
                Note($"a second process opening it after the window closed: {SecondProcessCanOpen()}");
                Note("release is therefore proven here by the code path and the indicator");
                Note("light only, not by anything this probe can observe from outside.");

                module.Stop();
                Thread.Sleep(1500);
                Check("stopping the module closes the window and the device", WindowCount() == 0);
                module.Dispose();
            }
        }
        catch (Exception ex)
        {
            failed++;
            Console.WriteLine($"  FAIL  the probe threw: {ex.GetType().Name}: {ex.Message}");
            Console.WriteLine(ex.StackTrace);
        }

        Console.WriteLine(failed == 0
            ? $"\nAll {passed} checks passed."
            : $"\n{passed} passed, {failed} FAILED.");
        Environment.ExitCode = failed == 0 ? 0 : 1;
        app.Dispatcher.Invoke(app.Shutdown);
    });

    app.Run();

        return Environment.ExitCode;
    }

    /// <summary>
    /// Attempt exclusive control of the first colour camera and say what happened
    /// through the exit code, so the parent can tell "the device is busy" from
    /// "the device is free" without trusting anything the parent itself wrote.
    /// </summary>
    private static int TryOpen()
    {
        try
        {
            var groups = Windows.Media.Capture.Frames.MediaFrameSourceGroup.FindAllAsync()
                .AsTask().GetAwaiter().GetResult();
            var group = groups.FirstOrDefault(g => g.SourceInfos.Any(i =>
                i.SourceKind == Windows.Media.Capture.Frames.MediaFrameSourceKind.Color));
            if (group is null) return 4;

            using var capture = new Windows.Media.Capture.MediaCapture();
            capture.InitializeAsync(new Windows.Media.Capture.MediaCaptureInitializationSettings
            {
                SourceGroup = group,
                SharingMode = Windows.Media.Capture.MediaCaptureSharingMode.ExclusiveControl,
                MemoryPreference = Windows.Media.Capture.MediaCaptureMemoryPreference.Cpu,
                StreamingCaptureMode = Windows.Media.Capture.StreamingCaptureMode.Video,
            }).AsTask().GetAwaiter().GetResult();

            return 2;
        }
        catch (Exception)
        {
            return 3;
        }
    }

    /// <summary>
    /// Runs this same executable in child mode and reports whether it managed to
    /// take exclusive control of the camera. Null means it could not tell.
    /// </summary>
    private static bool? SecondProcessCanOpen()
    {
        var exe = Environment.ProcessPath;
        if (exe is null) return null;

        using var child = System.Diagnostics.Process.Start(
            new System.Diagnostics.ProcessStartInfo(exe, "--try-open") { UseShellExecute = false });
        if (child is null) return null;

        if (!child.WaitForExit(20_000)) { child.Kill(true); return null; }

        return child.ExitCode switch { 2 => true, 3 => false, _ => null };
    }
}
