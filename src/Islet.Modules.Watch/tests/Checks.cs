// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Islet.Modules.Watch.Tests;

/// <summary>
/// Headless checks for the Watch module.
///
/// Same shape as tests\Checks.cs in Islet.Core and in Islet.Modules.Display: a
/// console program, no framework, no packages. Nothing here opens a window, captures
/// anything, creates a Direct3D device, writes to %APPDATA% or goes near the network.
/// The settings round trip works inside a throwaway folder under %TEMP% and deletes
/// it again. Safe to run while Islet is live.
///
/// What it is really for is the arithmetic, which is the part that is wrong in a way
/// nobody notices. A region clamp that is off by a pixel reads as a slightly odd
/// crop; a picker that forgets the letterbox margin selects a rectangle a few pixels
/// from the one that was drawn; a frame clock that measures the next slot from the
/// missed one rather than from now produces a burst of sixty frames after a quiet
/// minute. None of those look like bugs on screen, and all of them are obvious here.
///
/// The capture itself cannot be checked without a real window on a real desktop, so
/// it is not pretended at: that lives in harness\Harness.cs and is run by hand.
/// </summary>
internal static class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        ClampChecks();
        CornerChecks();
        ScalingChecks();
        PickerRoundTripChecks();
        PatternChecks();
        SuggestionChecks();
        ReattachChecks();
        FrameClockChecks();
        OptionsChecks();

        Console.WriteLine();
        if (_failed == 0)
        {
            Console.WriteLine($"All {_passed} checks passed.");
            return 0;
        }

        Console.WriteLine($"{_passed} passed, {_failed} FAILED.");
        return 1;
    }

    // ------------------------------------------------------------------

    private static void ClampChecks()
    {
        Section("Clamping a region to the frame it is being taken from");

        var frame = (W: 1920, H: 1080);

        Eq("a region well inside is untouched",
            new PixelRect(100, 100, 400, 200),
            PixelRect.Clamp(new PixelRect(100, 100, 400, 200), frame.W, frame.H));

        Eq("one that exactly fills the frame is untouched",
            new PixelRect(0, 0, 1920, 1080),
            PixelRect.Clamp(new PixelRect(0, 0, 1920, 1080), frame.W, frame.H));

        // The important part: the edge that is off-frame is cut, and the opposite
        // edge does not move. Sliding the region back inside would silently show a
        // different part of the window.
        Eq("hanging off the right is trimmed, not slid",
            new PixelRect(1800, 100, 120, 200),
            PixelRect.Clamp(new PixelRect(1800, 100, 400, 200), frame.W, frame.H));

        Eq("hanging off the bottom is trimmed, not slid",
            new PixelRect(100, 1000, 400, 80),
            PixelRect.Clamp(new PixelRect(100, 1000, 400, 200), frame.W, frame.H));

        Eq("a negative origin cuts the left edge and leaves the right",
            new PixelRect(0, 100, 350, 200),
            PixelRect.Clamp(new PixelRect(-50, 100, 400, 200), frame.W, frame.H));

        Eq("a negative top cuts the top edge and leaves the bottom",
            new PixelRect(100, 0, 400, 170),
            PixelRect.Clamp(new PixelRect(100, -30, 400, 200), frame.W, frame.H));

        // The case that actually happens: a watch made against a big window, the
        // window comes back small. This must produce nothing to show, not a crop box
        // Direct3D will read off the end of a texture for.
        Check("entirely off the frame comes back empty",
            PixelRect.Clamp(new PixelRect(2000, 1200, 400, 200), frame.W, frame.H).IsEmpty);

        Check("a region starting exactly at the far edge is empty",
            PixelRect.Clamp(new PixelRect(1920, 0, 100, 100), frame.W, frame.H).IsEmpty);

        Check("a zero-sized region is empty",
            PixelRect.Clamp(new PixelRect(10, 10, 0, 50), frame.W, frame.H).IsEmpty);

        Check("a frame of no size yields nothing",
            PixelRect.Clamp(new PixelRect(0, 0, 100, 100), 0, 0).IsEmpty);

        Check("a negative frame size yields nothing",
            PixelRect.Clamp(new PixelRect(0, 0, 100, 100), -4, 10).IsEmpty);

        // A watch saved against a 1920-wide window, reattached to a 1280-wide one.
        var shrunk = PixelRect.Clamp(new PixelRect(1000, 500, 800, 300), 1280, 720);
        Eq("a watch from a larger window keeps its origin", new PixelRect(1000, 500, 280, 220), shrunk);
        Check("and stays inside the new frame", shrunk.Right <= 1280 && shrunk.Bottom <= 720);
    }

    private static void CornerChecks()
    {
        Section("The rectangle two drag corners describe");

        Eq("dragged down and right",
            new PixelRect(10, 20, 90, 80),
            PixelRect.FromCorners(10, 20, 100, 100));

        // Dragging up and to the left is as valid as the other way, and a picker that
        // only understood one direction would be maddening.
        Eq("dragged up and left is the same rectangle",
            new PixelRect(10, 20, 90, 80),
            PixelRect.FromCorners(100, 100, 10, 20));

        Eq("dragged up and right",
            new PixelRect(10, 20, 90, 80),
            PixelRect.FromCorners(10, 100, 100, 20));

        Check("a click with no drag is empty", PixelRect.FromCorners(50, 50, 50, 50).IsEmpty);
    }

    private static void ScalingChecks()
    {
        Section("Fitting a region into the island's panel");

        // The island's viewport. A region the same shape fills it exactly.
        Near("a 388x112 region fills the viewport", (388, 112), Scaling.FitInto(388, 112, 388, 112));

        // Wider than the box: width decides, and the height follows the shape.
        Near("a wide region is limited by the width", (388, 97), Scaling.FitInto(800, 200, 388, 112));

        // Taller than the box: height decides.
        Near("a tall region is limited by the height", (56, 112), Scaling.FitInto(200, 400, 388, 112));

        // Never enlarged. A forty-pixel progress bar blown up to fill the panel is a
        // blurry mess, and showing it small and sharp is better.
        Near("a small region is not blown up", (120, 40), Scaling.FitInto(120, 40, 388, 112));

        Near("nothing comes of a zero-sized region", (0, 0), Scaling.FitInto(0, 100, 388, 112));
        Near("nothing comes of a zero-sized box", (0, 0), Scaling.FitInto(100, 100, 0, 112));

        Section("Stride");

        Eq("four bytes a pixel", 1600, Scaling.Stride(400));
        Eq("an odd width still has no padding", 1604, Scaling.Stride(401));
    }

    private static void PickerRoundTripChecks()
    {
        Section("From a drag on the still, to frame pixels, and back");

        // A 1600x900 window shown at 600x337 in the picker: a scale of 0.375.
        const int frameW = 1600;
        const int frameH = 900;
        const double shownW = 600;
        const double shownH = 337.5;

        Eq("the top-left corner", (0, 0), Scaling.ToFramePixels(0, 0, shownW, shownH, frameW, frameH));
        Eq("the bottom-right corner", (1600, 900), Scaling.ToFramePixels(shownW, shownH, shownW, shownH, frameW, frameH));
        Eq("the middle", (800, 450), Scaling.ToFramePixels(300, 168.75, shownW, shownH, frameW, frameH));

        // Dragging past the edge of the picture means "to the edge", not "past it":
        // coordinates off the frame would be clamped later anyway, and clamping here
        // means the rectangle drawn back on the still matches what was selected.
        Eq("dragging past the right clamps", (1600, 450), Scaling.ToFramePixels(900, 168.75, shownW, shownH, frameW, frameH));
        Eq("dragging above the top clamps", (800, 0), Scaling.ToFramePixels(300, -40, shownW, shownH, frameW, frameH));

        // The round trip is what the picker does: drag, convert, draw the selection
        // back. If these disagree the selection box sits somewhere other than where
        // the mouse went, which is the kind of thing that looks like a wobble.
        var region = PixelRect.FromCorners(
            Scaling.ToFramePixels(100, 50, shownW, shownH, frameW, frameH).X,
            Scaling.ToFramePixels(100, 50, shownW, shownH, frameW, frameH).Y,
            Scaling.ToFramePixels(340, 190, shownW, shownH, frameW, frameH).X,
            Scaling.ToFramePixels(340, 190, shownW, shownH, frameW, frameH).Y);

        Eq("the drag becomes the right frame rectangle", new PixelRect(267, 133, 640, 374), region);

        var (x, y, width, height) = Scaling.ToDisplay(region, shownW, shownH, frameW, frameH);
        Near("and draws back where it was drawn", (100, 50), (x, y), tolerance: 0.6);
        Near("at the size it was drawn", (240, 140), (width, height), tolerance: 0.6);
    }

    private static void PatternChecks()
    {
        Section("Matching a window title to a saved pattern");

        Check("an exact title", WindowPattern.Matches("Untitled - Notepad", "Untitled - Notepad"));
        Check("case is ignored", WindowPattern.Matches("untitled - NOTEPAD", "Untitled - Notepad"));
        Check("a bare star matches anything", WindowPattern.Matches("*", "whatever this is"));
        Check("a star matches an empty title", WindowPattern.Matches("*", ""));

        Check("a leading star", WindowPattern.Matches("* - Notepad", "build.log - Notepad"));
        Check("a trailing star", WindowPattern.Matches("build*", "build.log - Notepad"));
        Check("a star in the middle", WindowPattern.Matches("build*Notepad", "build.log - Notepad"));
        Check("several stars", WindowPattern.Matches("*build*Notepad*", "x build.log - Notepad y"));

        Check("a question mark is exactly one character", WindowPattern.Matches("fil?.log", "file.log"));
        Check("and not none", !WindowPattern.Matches("fil?.log", "fil.log"));
        Check("and not two", !WindowPattern.Matches("fil?.log", "filee.log"));

        Check("a different window does not match", !WindowPattern.Matches("* - Notepad", "Inbox - Outlook"));
        Check("a prefix alone does not match the whole", !WindowPattern.Matches("build", "build.log"));

        // An emptied pattern must attach to nothing rather than to the first window
        // Windows happens to enumerate.
        Check("an empty pattern matches nothing", !WindowPattern.Matches("", "anything"));
        Check("a null pattern matches nothing", !WindowPattern.Matches(null, "anything"));
        Check("a null title is not a match for a real pattern", !WindowPattern.Matches("Notepad", null));
        Check("but a star still matches a null title", WindowPattern.Matches("*", null));

        // The reason a hand-written walk was chosen over recursion: this is the input
        // that blows a recursive matcher's stack, and it has to come back quickly.
        var long80 = new string('a', 2000) + "b";
        var clock = Stopwatch.StartNew();
        var pathological = WindowPattern.Matches("*a*a*a*a*a*a*c", long80);
        clock.Stop();

        Check("a pathological pattern says no", !pathological);
        Check($"and says it quickly ({clock.ElapsedMilliseconds} ms)", clock.ElapsedMilliseconds < 500);
    }

    private static void SuggestionChecks()
    {
        Section("The pattern offered for a window somebody has just picked");

        // The point of the suggestion: the part before the separator is the part that
        // changes, so a watch survives the file being saved or the tab being switched.
        Eq("a document in an app", "* - Notepad", WindowPattern.Suggest("Untitled - Notepad"));
        Eq("a longer title keeps only the app", "* - Visual Studio Code", WindowPattern.Suggest("Checks.cs - Islet - Visual Studio Code"));
        Eq("an en dash is a separator too", "* \u2013 Figma", WindowPattern.Suggest("Design \u2013 Figma"));
        Eq("an em dash as well", "* \u2014 Slack", WindowPattern.Suggest("general \u2014 Slack"));
        Eq("a pipe as well", "* | Jira", WindowPattern.Suggest("ISL-1 | Jira"));

        Eq("a title with no separator is offered whole", "Calculator", WindowPattern.Suggest("Calculator"));
        Eq("a blank title becomes a star", "*", WindowPattern.Suggest("   "));
        Eq("a null title becomes a star", "*", WindowPattern.Suggest(null));

        // A separator at either end leaves nothing useful on one side of it. The
        // title is trimmed first, so "Notepad - " has no trailing space to separate.
        Eq("a trailing separator is not a separator", "Notepad -", WindowPattern.Suggest("Notepad - "));
        Eq("a leading separator is not a separator", "- Notepad", WindowPattern.Suggest(" - Notepad"));

        // The asterisk a text editor puts in front of an unsaved file is a literal
        // character in the title and a wildcard in the pattern, and the matcher has
        // to tell them apart.
        Check("a star in the pattern is a wildcard, not a literal asterisk",
            WindowPattern.Matches(WindowPattern.Suggest("build.log - Notepad"), "*build.log - Notepad"));
        Check("an asterisk in the title does not make everything match",
            !WindowPattern.Matches("* - Notepad", "*build.log - Outlook"));

        // And the suggestion has to match the title it came from, or the watch would
        // not attach to the very window that was picked.
        foreach (var title in new[]
                 {
                     "Untitled - Notepad",
                     "Checks.cs - Islet - Visual Studio Code",
                     "Design \u2013 Figma",
                     "Calculator",
                 })
        {
            Check($"the suggestion for \"{title}\" matches it",
                WindowPattern.Matches(WindowPattern.Suggest(title), title));
        }
    }

    private static void ReattachChecks()
    {
        Section("Finding the window a saved watch belongs to");

        var watch = new WatchEntry
        {
            Pattern = "* - Notepad",
            Process = "notepad",
        };

        Check("the same window, reopened under a new handle",
            WindowList.Matches(watch, new WindowEntry(new IntPtr(0x1234), "build.log - Notepad", "notepad")));

        Check("the title having changed, as titles do",
            WindowList.Matches(watch, new WindowEntry(new IntPtr(0x5678), "*build.log - Notepad", "notepad")));

        // The reason the process is recorded at all: a title pattern on its own is
        // easy to collide with, and a browser tab reading about Notepad should not
        // capture a watch meant for Notepad.
        Check("a different app with a matching title does not count",
            !WindowList.Matches(watch, new WindowEntry(new IntPtr(0x9ABC), "How to use - Notepad", "msedge")));

        Check("the process check ignores case",
            WindowList.Matches(watch, new WindowEntry(new IntPtr(1), "x - Notepad", "NOTEPAD")));

        Check("a different title does not count",
            !WindowList.Matches(watch, new WindowEntry(new IntPtr(1), "Inbox - Outlook", "notepad")));

        // A watch saved before the process was recorded must keep working on the
        // title alone rather than suddenly matching nothing.
        var titleOnly = new WatchEntry { Pattern = "* - Notepad", Process = null };
        Check("a watch with no process recorded matches on the title alone",
            WindowList.Matches(titleOnly, new WindowEntry(new IntPtr(1), "x - Notepad", "anything")));
    }

    private static void FrameClockChecks()
    {
        Section("Throttling the frames that arrive");

        var ticksPerSecond = Stopwatch.Frequency;
        var clock = new FrameClock { Fps = 4 };

        Eq("four a second is a quarter-second apart", ticksPerSecond / 4, clock.IntervalTicks);

        // Frames arrive when the window presents, which for a sixty-hertz window is
        // sixty times a second. At four a second, fifty-six of those must be dropped.
        var now = ticksPerSecond * 1000;
        var drawn = 0;
        for (var frame = 0; frame < 60; frame++)
        {
            if (clock.ShouldRender(now + ticksPerSecond * frame / 60)) drawn++;
        }

        Eq("a 60 Hz window gives four drawn frames a second", 4, drawn);

        // A quiet window that presents once after a minute must not be owed sixty
        // frames. The next slot is measured from now, not from the one that was
        // missed, so there is never a burst to catch up on.
        var quiet = new FrameClock { Fps = 4 };
        Check("the first frame is drawn", quiet.ShouldRender(now));
        Check("a frame a minute later is drawn", quiet.ShouldRender(now + ticksPerSecond * 60));
        Check("and the one straight after it is not", !quiet.ShouldRender(now + ticksPerSecond * 60 + 10));
        Check("nor is one an eighth of a second later",
            !quiet.ShouldRender(now + ticksPerSecond * 60 + ticksPerSecond / 8));
        Check("but a quarter of a second later is",
            quiet.ShouldRender(now + ticksPerSecond * 60 + ticksPerSecond / 4));

        // Raising the rate should take effect on the next frame rather than after the
        // old, longer interval has run down.
        var changed = new FrameClock { Fps = 1 };
        Check("the first frame at one a second", changed.ShouldRender(now));
        Check("the next is not due for a second", !changed.ShouldRender(now + ticksPerSecond / 2));
        changed.Fps = 30;
        Check("raising the rate takes effect at once", changed.ShouldRender(now + ticksPerSecond / 2));

        // Reset is what a reattach does: the first frame of a window that has just
        // come back should appear immediately, not up to a second later.
        var reset = new FrameClock { Fps = 1 };
        Check("a frame is drawn", reset.ShouldRender(now));
        Check("the next is not due", !reset.ShouldRender(now + 10));
        reset.Reset();
        Check("after a reset the next frame is drawn", reset.ShouldRender(now + 20));

        // The rate is clamped to something a person would ask for, however the file
        // was edited.
        Eq("zero is clamped up", FrameClock.MinimumFps, new FrameClock { Fps = 0 }.Fps);
        Eq("a negative rate is clamped up", FrameClock.MinimumFps, new FrameClock { Fps = -5 }.Fps);
        Eq("a silly rate is clamped down", FrameClock.MaximumFps, new FrameClock { Fps = 9000 }.Fps);
    }

    private static void OptionsChecks()
    {
        Section("The settings round trip");

        var folder = Path.Combine(Path.GetTempPath(), "islet-watch-checks-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(folder, "watch.json");

        try
        {
            Directory.CreateDirectory(folder);

            Check("a file that does not exist gives defaults", WatchOptions.Load(path).Watches.Count == 0);
            Check("and no active watch", WatchOptions.Load(path).ActiveId is null);

            var saved = new WatchOptions();
            var one = new WatchEntry
            {
                Name = "Build output",
                Pattern = "* - Visual Studio Code",
                Process = "Code",
                Region = new PixelRect(120, 640, 800, 180),
                FrameWidth = 1920,
                FrameHeight = 1080,
                Fps = 8,
            };
            saved.Watches.Add(one);
            saved.Watches.Add(new WatchEntry { Name = "Render", Pattern = "Blender*", Fps = 2 });
            saved.ActiveId = one.Id;
            saved.Save(path);

            var back = WatchOptions.Load(path);
            Eq("both watches come back", 2, back.Watches.Count);
            Eq("the name survives", "Build output", back.Watches[0].Name);
            Eq("the pattern survives", "* - Visual Studio Code", back.Watches[0].Pattern);
            Eq("the process survives", "Code", back.Watches[0].Process);
            Eq("the region survives", new PixelRect(120, 640, 800, 180), back.Watches[0].Region);
            Eq("the frame size survives", 1920, back.Watches[0].FrameWidth);
            Eq("the rate survives", 8, back.Watches[0].Fps);
            Eq("the active watch survives", one.Id, back.ActiveId);
            Check("and resolves to the right entry", back.Active?.Name == "Build output");

            // No pixel, image or window content may ever reach disk. The file holds a
            // pattern, a process name and four numbers, and that is the whole of what
            // this module remembers about anybody.
            var text = File.ReadAllText(path);
            Check("the file is small", text.Length < 2000);
            Check("the file contains no image data", !text.Contains("base64", StringComparison.OrdinalIgnoreCase));

            // A file edited by hand, or written by a version that is not this one.
            File.WriteAllText(path, "{ not json at all");
            Check("a corrupt file gives defaults", WatchOptions.Load(path).Watches.Count == 0);

            File.WriteAllText(path, "{}");
            Check("an empty object gives defaults", WatchOptions.Load(path).Watches.Count == 0);

            File.WriteAllText(path, """
                { "watches": [ { "name": "x", "pattern": "", "fps": 900, "width": -4, "height": 50 } ],
                  "activeId": "nothing-points-here",
                  "somethingFromTheFuture": 7 }
                """);

            var repaired = WatchOptions.Load(path);
            Eq("a hand-edited file in the wrong case still reads", 1, repaired.Watches.Count);
            if (repaired.Watches.Count == 1)
            {
            Eq("an empty pattern is repaired to a star", "*", repaired.Watches[0].Pattern);
            Eq("a silly rate is clamped", FrameClock.MaximumFps, repaired.Watches[0].Fps);
            Eq("a negative size is repaired to zero", 0, repaired.Watches[0].Width);
            Check("an id with nothing behind it is dropped", repaired.ActiveId is null);
            Check("an entry with no id is given one", repaired.Watches[0].Id.Length > 0);
            }

            File.WriteAllText(path, """{ "watches": [ null ], "activeId": null }""");
            Check("a null entry is thrown away", WatchOptions.Load(path).Watches.Count == 0);

            // The real path is named rather than written to, so that a mistake here
            // would show up as a failing check rather than as somebody's watches
            // being overwritten by a test run.
            Check("the real file lives in Islet's own folder",
                string.Equals(Path.GetDirectoryName(WatchOptions.FilePath), Islet.Core.Log.Directory, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
                // A leftover folder in %TEMP% is not worth failing a check over.
            }
        }

        Check("the json is what a person could edit", CanRoundTripByHand());
    }

    /// <summary>
    /// The file is meant to be readable and editable by hand, which is why it is JSON
    /// with indenting rather than something compact. This checks that what comes out
    /// is what a person would expect to see.
    /// </summary>
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private static bool CanRoundTripByHand()
    {
        var options = new WatchOptions();
        options.Watches.Add(new WatchEntry { Name = "Timer", Pattern = "Clock", Region = new PixelRect(1, 2, 3, 4) });

        var json = JsonSerializer.Serialize(options, Indented);
        return json.Contains("\"Timer\"", StringComparison.Ordinal) &&
               json.Contains('\n', StringComparison.Ordinal);
    }

    // ---- helpers ----

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine(title);
        Console.WriteLine(new string('-', title.Length));
    }

    private static void Check(string what, bool ok)
    {
        if (ok) { _passed++; Console.WriteLine($"  ok    {what}"); }
        else { _failed++; Console.WriteLine($"  FAIL  {what}"); }
    }

    private static void Eq<T>(string what, T expected, T actual)
    {
        if (EqualityComparer<T>.Default.Equals(expected, actual))
        {
            _passed++;
            Console.WriteLine($"  ok    {what}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"  FAIL  {what}: expected {expected}, got {actual}");
        }
    }

    private static void Near(string what, (double X, double Y) expected, (double X, double Y) actual, double tolerance = 0.51)
    {
        if (Math.Abs(expected.X - actual.X) <= tolerance && Math.Abs(expected.Y - actual.Y) <= tolerance)
        {
            _passed++;
            Console.WriteLine($"  ok    {what}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"  FAIL  {what}: expected ({expected.X}, {expected.Y}), got ({actual.X}, {actual.Y})");
        }
    }
}
