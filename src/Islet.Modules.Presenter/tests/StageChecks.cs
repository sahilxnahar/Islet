// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Media;
using Islet.Core;

namespace Islet.Modules.Presenter.Tests;

/// <summary>A Windows that is only a list of what it was asked for.</summary>
internal sealed class PretendWindows : IScenery
{
    internal List<string> Did { get; } = [];

    internal List<ScreenInfo> Monitors { get; } = [Screen(1, 0, 0, 1920, 1080, 1.25)];

    /// <summary>Making or closing these goes wrong.</summary>
    internal HashSet<string> Broken { get; } = [];

    internal Dictionary<string, Part> On { get; } = [];

    internal Action? EscapePressed { get; private set; }

    internal PretendZoom? Zoomed { get; private set; }

    public (int X, int Y) Pointer { get; set; } = (100, 100);

    internal static ScreenInfo Screen(int number, int left, int top, int width, int height, double scale) => new()
    {
        Id = $"screen-{number}", DeviceName = $"DISPLAY{number}", Number = number, IsPrimary = number == 1, Scale = scale,
        Bounds = new ScreenRect(left, top, left + width, top + height),
        WorkArea = new ScreenRect(left, top, left + width, top + height - 48),
    };

    public IReadOnlyList<ScreenInfo> Screens() => Monitors;

    public void TakeEscape(Action pressed)
    {
        Did.Add("take escape");
        EscapePressed = pressed;
    }

    public void LeaveEscape()
    {
        Did.Add("leave escape");
        EscapePressed = null;
    }

    private T Make<T>(string name, T part) where T : Part
    {
        Did.Add($"open {name}");
        if (Broken.Contains($"open {name}")) throw new InvalidOperationException("pretend trouble");
        On[name] = part;
        return part;
    }

    public IMarks Marks(IReadOnlyList<ScreenInfo> screens, Stage stage) => Make("marks", new PretendMarks(this) { Count = screens.Count });

    public IZoom? Zoom(ScreenInfo screen, (int X, int Y) pointer, Stage stage)
    {
        Did.Add($"open zoom on {screen.Id}, veiled: {string.Join(' ', On.Where(p => p.Value.IsVeiled).Select(p => p.Key))}");
        if (Broken.Contains("open zoom")) return null;
        return Zoomed = new PretendZoom(this, screen.Bounds);
    }

    public IDisposable? Dim(ScreenRect everything, double amount) => Make("dim", new Part(this, "dim") { Note = $"{everything.Width}x{everything.Height} {amount:0.##}" });

    public IPart? Rings(IReadOnlyList<ScreenInfo> screens, bool ring, bool clicks) => Make("rings", new Part(this, "rings") { Note = $"{ring} {clicks}" });

    public IPart? Keys() => Make("keys", new Part(this, "keys"));

    public IToolbar Toolbar(Stage stage) => Make("toolbar", new PretendToolbar(this));

    internal class Part(PretendWindows windows, string name) : IPart
    {
        internal bool IsVeiled { get; private set; }

        internal string Note { get; init; } = "";

        public void Raise() => windows.Did.Add($"raise {name}");

        public void Veil(bool on) => IsVeiled = on;

        public void Dispose()
        {
            windows.Did.Add($"close {name}");
            windows.On.Remove(name);
            if (windows.Broken.Contains($"close {name}")) throw new InvalidOperationException("pretend trouble");
        }
    }

    internal sealed class PretendMarks(PretendWindows windows) : Part(windows, "marks"), IMarks
    {
        internal int Count { get; init; }

        internal Tool Tool { get; private set; }

        internal View? Seen { get; private set; }

        public void Use(Tool tool) => Tool = tool;

        public void See(ScreenRect screen, View view) => Seen = view;

        public void Refresh()
        {
        }
    }

    internal sealed class PretendToolbar(PretendWindows windows) : Part(windows, "toolbar"), IToolbar
    {
        public bool HasKeyboard { get; private set; }

        public void TakeKeyboard() => HasKeyboard = true;

        public void ReturnKeyboard() => HasKeyboard = false;

        public void Refresh()
        {
        }
    }

    internal sealed class PretendZoom(PretendWindows windows, ScreenRect screen) : IZoom
    {
        public View View { get; private set; } = View.Whole(screen);

        public ScreenRect Screen => screen;

        public double Level { get; private set; } = 1;

        public bool IsHeld { get; set; }

        internal bool IsClosed { get; private set; }

        public event Action? Changed;

        public event Action? Over;

        public void To(double level)
        {
            Level = Math.Clamp(level, 1, ZoomView.Highest);
            View = View.Around(screen, 100, 100, Level);
            Changed?.Invoke();
        }

        internal void Arrive()
        {
            if (Level <= 1) Over?.Invoke();
        }

        public void Dispose()
        {
            IsClosed = true;
            windows.Did.Add("close zoom");
            if (windows.Broken.Contains("close zoom")) throw new InvalidOperationException("pretend trouble");
        }
    }
}

internal static partial class Checks
{
    private static Mark Line(params Point[] points) => new(Tool.Pen, points, Colors.Red, 6);

    private static (Stage Stage, PretendWindows Windows) Set(PresenterOptions? options = null)
    {
        var windows = new PretendWindows();
        Stage? stage = null;
        stage = new Stage(windows, options ?? new PresenterOptions(), how => stage!.Apply(how(stage.Options)));
        return (stage, windows);
    }

    /// <summary>Everything there is to switch on, one at a time.</summary>
    private static readonly (string Name, Action<Stage> On)[] Everything =
    [
        ("the toolbar", s => s.ShowToolbar(true)),
        ("a pen", s => s.Use(Tool.Pen)),
        ("a drawing that stays", s =>
        {
            s.Use(Tool.Pen);
            s.Add(Line(new Point(1, 1), new Point(50, 50)));
            s.ShowToolbar(false);
            s.Use(Tool.Mouse);
        }),
        ("the zoom", s => s.ToggleZoom()),
        ("the dimming", s => s.Dim(true)),
        ("the rings", s => s.ShowRings(true)),
        ("the keys", s => s.ShowKeys(true)),
        ("all of it", AllOn),
    ];

    private static void AllOn(Stage stage)
    {
        stage.ShowToolbar(true);
        stage.Use(Tool.Pen);
        stage.Add(Line(new Point(1, 1), new Point(50, 50)));
        stage.ToggleZoom();
        stage.Dim(true);
        stage.ShowRings(true);
        stage.ShowKeys(true);
    }

    private static void EscapeChecks()
    {
        foreach (var (name, on) in Everything)
        {
            var (stage, windows) = Set();
            Check($"{name}: Escape is nobody's before", windows.EscapePressed is null);
            on(stage);
            Check($"{name}: Escape is ours while it is on", windows.EscapePressed is not null);
            windows.EscapePressed?.Invoke();
            Check($"{name}: Escape ends it", !stage.IsActive && windows.On.Count == 0 && windows.Zoomed is null or { IsClosed: true },
                string.Join(' ', windows.On.Keys));
            Check($"{name}: and Escape is given back, once", windows.EscapePressed is null && windows.Did.Count(d => d == "leave escape") == 1);
            Check($"{name}: and nothing drawn is left", stage.Sketch.Marks.Count == 0 && !stage.Sketch.CanUndo && stage.Tool == Tool.Mouse);
        }

        foreach (var broken in new[] { "close zoom", "close marks", "close dim", "close rings", "close keys", "close toolbar" })
        {
            var (stage, windows) = Set();
            AllOn(stage);
            windows.Broken.Add(broken);
            windows.EscapePressed!();
            Check($"everything else ends when this goes wrong: {broken}",
                !stage.IsActive && windows.On.Count == 0 && windows.Zoomed!.IsClosed && windows.EscapePressed is null);
        }

        var (one, seen) = Set();
        AllOn(one);
        seen.Did.Clear();
        one.End();
        Check("what covers the screen goes first", seen.Did[0] == "close zoom" && seen.Did[1] == "close marks", string.Join(", ", seen.Did));

        var (gliding, its) = Set();
        gliding.ToggleZoom();
        gliding.ToggleZoom();
        Check("on the way back from a zoom it still covers the screen, so Escape is still ours", gliding.IsActive && its.EscapePressed is not null);
        its.Zoomed!.Arrive();
        Check("when it is back the picture goes, and Escape too", !gliding.IsActive && its.Zoomed.IsClosed && its.EscapePressed is null);
    }

    private static void StageChecks()
    {
        var (stage, windows) = Set();
        stage.Use(Tool.Pen);
        Check("drawing brings the toolbar with its colours", stage.State is { Toolbar: true, Tool: Tool.Pen });
        stage.Add(Line(new Point(1, 1), new Point(50, 50)));
        stage.Use(Tool.Mouse);
        var marks = (PretendWindows.PretendMarks)windows.On["marks"];
        Check("with the mouse again the drawing stays and lets clicks through", marks.Tool == Tool.Mouse && stage.State.HasMarks);
        stage.ToggleDrawing();
        Check("drawing begins again with the tool used last", stage.Tool == Tool.Pen);
        stage.Use(Tool.Box);
        stage.ToggleDrawing();
        stage.ToggleDrawing();
        Check("whichever that was", stage.Tool == Tool.Box);
        stage.Use(Tool.Mouse);
        stage.Undo();
        Check("nothing drawn and no tool, and there is no window over the screen", !windows.On.ContainsKey("marks") && !stage.State.HasMarks);

        (stage, windows) = Set();
        stage.Use(Tool.Pen);
        stage.ShowToolbar(false);
        stage.Use(Tool.Arrow);
        Check("a toolbar that was put away stays away", !stage.State.Toolbar && stage.Tool == Tool.Arrow);
        stage.End();
        stage.Use(Tool.Pen);
        Check("until the next time", stage.State.Toolbar);
        stage.End();
        stage.ShowToolbar(true);
        stage.ShowToolbar(false);
        Check("the toolbar alone, put away, is nothing at all", !stage.IsActive && windows.EscapePressed is null);

        (stage, windows) = Set();
        stage.Summon();
        var bar = (PretendWindows.PretendToolbar)windows.On["toolbar"];
        Check("the shortcut shows the toolbar and leaves the keyboard where it is", !bar.HasKeyboard);
        stage.Summon();
        Check("again, and the keyboard is on it", bar.HasKeyboard);
        stage.Summon();
        Check("and again, and it is back where it was", !bar.HasKeyboard && stage.State.Toolbar);

        (stage, windows) = Set(new PresenterOptions { ZoomLevel = 3 });
        AllOn(stage);
        Check("nothing of ours is in the picture that is zoomed",
            windows.Did.Any(d => d.StartsWith("open zoom", StringComparison.Ordinal) && d.Contains("marks", StringComparison.Ordinal) && d.Contains("toolbar", StringComparison.Ordinal)),
            string.Join(", ", windows.Did));
        Check("and all of it is there again afterwards", windows.On.Values.All(p => !p.IsVeiled));
        Check("it zooms as far as was chosen", stage.ZoomLevel == 3);
        Check("a picture being drawn on stands still", windows.Zoomed!.IsHeld);
        stage.Use(Tool.Mouse);
        Check("and moves again with the mouse", !windows.Zoomed.IsHeld);
        Check("the drawing is seen through the same zoom", ((PretendWindows.PretendMarks)windows.On["marks"]).Seen is { Level: 3 });
        stage.Turn(120);
        Check("the wheel makes it larger", stage.ZoomLevel is > 3.7 and < 3.8, $"{stage.ZoomLevel}");
        stage.Turn(120 * 40);
        Check("but not without end", stage.ZoomLevel == ZoomView.Highest);
        stage.Turn(-120 * 40);
        windows.Zoomed.Arrive();
        Check("and turning it back far enough is no zoom at all", !stage.State.Zoomed && windows.Zoomed.IsClosed);
        Check("with the drawing where it was", ((PretendWindows.PretendMarks)windows.On["marks"]).Seen is { Level: 1, Left: 0, Top: 0 });

        windows.Did.Clear();
        stage.Dim(false);
        var raised = windows.Did.Where(d => d.StartsWith("raise", StringComparison.Ordinal)).ToList();
        Check("the toolbar is always in front, so there is a way out for a mouse", raised[^1] == "raise toolbar" && raised[0] == "raise marks", string.Join(", ", raised));

        // Two screens, one of them to the left of the main one.
        (stage, windows) = Set();
        windows.Monitors.Add(PretendWindows.Screen(2, -2560, -200, 2560, 1440, 1.5));
        windows.Pointer = (-1000, 300);
        stage.ToggleZoom();
        Check("the screen with the pointer is the one that zooms", windows.Did.Any(d => d.StartsWith("open zoom on screen-2", StringComparison.Ordinal)));
        stage.Use(Tool.Pen);
        Check("one can draw on every screen", ((PretendWindows.PretendMarks)windows.On["marks"]).Count == 2);
        stage.Dim(true);
        Check("and they all dim", windows.On["dim"].Note == "4480x1440 0.5", windows.On["dim"].Note);
        stage.Add(Line(new Point(1, 1), new Point(50, 50)));
        stage.ShowRings(true);

        windows.Monitors.RemoveAt(1);
        stage.ScreensChanged();
        Check("a screen that is unplugged ends the zoom, whose picture is of what was", windows.Zoomed!.IsClosed && !stage.State.Zoomed);
        Check("and the rest is made again for the screens there are", ((PretendWindows.PretendMarks)windows.On["marks"]).Count == 1 && windows.On["dim"].Note.StartsWith("1920x1080", StringComparison.Ordinal));
        Check("with the drawing kept", stage.State is { HasMarks: true, Tool: Tool.Pen, Rings: true });

        (stage, windows) = Set();
        stage.Dim(true);
        stage.ShowRings(true);
        stage.Change(o => o with { DimAmount = 0.8, RingOnClicks = false });
        Check("a choice made on the page is in force at once", windows.On["dim"].Note.EndsWith("0.8", StringComparison.Ordinal) && windows.On["rings"].Note == "True False");
        stage.Change(o => o with { RingRoundPointer = false });
        Check("with neither ring chosen the button still does something", windows.On["rings"].Note == "True False");

        foreach (var what in new[] { "marks", "zoom", "dim", "rings", "keys", "toolbar" })
        {
            (stage, windows) = Set();
            windows.Broken.Add($"open {what}");
            AllOn(stage);
            var state = stage.State;
            Check($"without {what} the others still work, and it is not said to be on",
                what switch
                {
                    "marks" => state is { Tool: Tool.Mouse, Zoomed: true, Dimmed: true, Toolbar: true },
                    "zoom" => state is { Zoomed: false, Dimmed: true, Tool: Tool.Pen },
                    "dim" => state is { Dimmed: false, Rings: true },
                    "rings" => state is { Rings: false, Keys: true },
                    "keys" => state is { Keys: false, Rings: true },
                    _ => state is { Toolbar: false, Keys: true },
                }, state.ToString());
            stage.End();
            Check($"and it ends as cleanly without {what}", windows.On.Count == 0 && !stage.IsActive && windows.EscapePressed is null);
        }
    }
}
