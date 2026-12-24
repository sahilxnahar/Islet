// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Input;
using Islet.Core;

namespace Islet.Modules.Capture.Tests;

internal static partial class Checks
{
    private static void SelectionChecks()
    {
        Console.WriteLine("Choosing an area");

        var bounds = Rect(-320, -300, 820, 596);
        Check("both corners are in it, whichever way it is dragged",
            SelectionMath.FromDrag(10, 20, 29, 39) == Rect(10, 20, 20, 20) &&
            SelectionMath.FromDrag(29, 39, 10, 20) == Rect(10, 20, 20, 20) &&
            SelectionMath.FromDrag(29, 20, 10, 39) == Rect(10, 20, 20, 20));
        Check("the whole of a screen can be dragged, last pixel and all", SelectionMath.FromDrag(0, 0, 1919, 1079) == Rect(0, 0, 1920, 1080));
        Check("across nought, on to a screen to the left and above", SelectionMath.FromDrag(-100, -50, 99, 49) == Rect(-100, -50, 200, 100));

        var area = Rect(-10, -10, 100, 50);
        Check("moving keeps the size", SelectionMath.Move(area, 7, -3, bounds) == Rect(-3, -13, 100, 50));
        Check("and stops at the far left and top", SelectionMath.Move(area, -9999, -9999, bounds) == Rect(-320, -300, 100, 50));
        Check("and at the far right and bottom", SelectionMath.Move(area, 9999, 9999, bounds) == Rect(400, 246, 100, 50));

        Check("growing moves only the far corner", SelectionMath.Grow(area, 5, 6, bounds) == Rect(-10, -10, 105, 56));
        Check("shrinking stops at one pixel", SelectionMath.Grow(area, -500, -500, bounds) == Rect(-10, -10, 1, 1));
        Check("growing stops at the edge", SelectionMath.Grow(area, 9999, 9999, bounds) == new ScreenRect(-10, -10, 500, 296));

        Check("each edge moves by itself",
            SelectionMath.Pull(area, Grip.Left, -5, 99, bounds) == Rect(-15, -10, 105, 50) &&
            SelectionMath.Pull(area, Grip.Top, 99, -5, bounds) == Rect(-10, -15, 100, 55) &&
            SelectionMath.Pull(area, Grip.Right, 5, 99, bounds) == Rect(-10, -10, 105, 50) &&
            SelectionMath.Pull(area, Grip.Bottom, 99, 5, bounds) == Rect(-10, -10, 100, 55));
        Check("a corner moves two", SelectionMath.Pull(area, Grip.TopRight, 5, -5, bounds) == Rect(-10, -15, 105, 55));
        Check("an edge pulled past the other turns it over", SelectionMath.Pull(area, Grip.Left, 150, 0, bounds) == Rect(90, -10, 50, 50));
        Check("pulled flat it is still a pixel wide", SelectionMath.Pull(area, Grip.Left, 100, 0, bounds).Width == 1);
        Check("never off the desktop", SelectionMath.Pull(area, Grip.BottomRight, 9999, 9999, bounds).FitsInside(bounds));

        var big = Rect(100, 100, 200, 100);
        Check("the grips are where they look",
            SelectionMath.GripAt(big, 100, 100, 8) == Grip.TopLeft && SelectionMath.GripAt(big, 299, 199, 8) == Grip.BottomRight &&
            SelectionMath.GripAt(big, 299, 100, 8) == Grip.TopRight && SelectionMath.GripAt(big, 100, 199, 8) == Grip.BottomLeft &&
            SelectionMath.GripAt(big, 200, 97, 8) == Grip.Top && SelectionMath.GripAt(big, 200, 203, 8) == Grip.Bottom &&
            SelectionMath.GripAt(big, 95, 150, 8) == Grip.Left && SelectionMath.GripAt(big, 305, 150, 8) == Grip.Right);
        Check("the middle is the middle, and outside is nothing",
            SelectionMath.GripAt(big, 200, 150, 8) == Grip.Inside && SelectionMath.GripAt(big, 91, 150, 8) == Grip.None &&
            SelectionMath.GripAt(big, 308, 150, 8) == Grip.None);
        Check("a tiny area can still be taken by its middle", SelectionMath.GripAt(Rect(0, 0, 12, 12), 6, 6, 8) == Grip.Inside);

        var screen = Rect(-320, 40, 320, 256);
        Check("the bar goes under the area", SelectionMath.Beside(Rect(-300, 60, 200, 50), screen, 150, 40, 8) == (-250, 118));
        Check("over it when there is no room under", SelectionMath.Beside(Rect(-300, 200, 200, 80), screen, 150, 40, 8) == (-250, 152));
        Check("inside it when it fills the screen", SelectionMath.Beside(screen, screen, 150, 40, 8) == (-158, 248));

        var always = true;
        foreach (var size in (int[])[1, 40, 150, 300])
        {
            for (var x = -320; x < 0; x += 13)
            {
                for (var y = 40; y < 296; y += 11)
                {
                    var (left, top) = SelectionMath.Beside(Rect(x, y, size, size).Within(screen), screen, 150, 40, 8);
                    always &= Rect(left, top, 150, 40).FitsInside(screen);
                }
            }
        }

        Check("and always whole, wherever the area is", always);
    }

    private static void ScalingChecks()
    {
        Console.WriteLine("Screens at different scaling");

        // A corner of each, for the main screen and screens on every side of it.
        ScreenRect[] places = [Rect(0, 0, 1920, 1080), Rect(-2560, -200, 2560, 1440), Rect(300, -2160, 3840, 2160), Rect(1920, 500, 1366, 768)];
        double[] scales = [1, 1.25, 1.5, 1.75, 2, 2.25, 3];

        var exact = true;
        foreach (var screen in places)
        {
            foreach (var scale in scales)
            {
                var map = new OverlayMap(screen, scale);
                for (var i = 0; i < 1300; i++)
                {
                    var (x, y) = (screen.Left + i, screen.Top + (i % screen.Height));

                    // What WPF does with a whole pixel before the overlay is told of it.
                    exact &= map.ToDesktop((x - screen.Left) / scale, (y - screen.Top) / scale) == (x, y);

                    var (across, down) = map.ToUnits(x, y);
                    exact &= map.ToDesktop(across, down) == (x, y);
                }
            }
        }

        Check("every pixel comes back as itself, at seven scalings on four screens", exact);

        var left = new OverlayMap(Rect(-2560, -200, 2560, 1440), 1.5);
        Check("the corner of a screen to the left is negative", left.ToDesktop(0, 0) == (-2560, -200));
        Check("a drag that leaves its screen goes on in its own scaling", left.ToDesktop(2560 / 1.5, 0) == (0, -200) && left.ToDesktop((2560 + 300) / 1.5, 0) == (300, -200));
        Check("lengths divide by the scaling", left.Units(150) == 100);
    }

    private static void JoinedScreenChecks()
    {
        Console.WriteLine("A picture across screens");

        var screens = ThreeScreens();
        Check("the desktop is round all of them", screens.Bounds == new ScreenRect(-320, -300, 500, 296));
        Check("each point is on its own screen",
            screens.At(0, 0).Scale == 1.25 && screens.At(-1, 100).Scale == 1.0 && screens.At(200, -1).Scale == 2.0);
        Check("a point on none goes to the nearest", screens.At(-320, 0).Scale == 1.0 && screens.At(499, 100).Scale == 1.25);

        Check("one screen, exactly", Matches(screens, Rect(17, 23, 100, 60)));
        Check("left of nought, exactly", Matches(screens, Rect(-300, 60, 100, 60)));
        Check("above nought, exactly", Matches(screens, Rect(150, -280, 100, 60)));
        Check("across two of them, with no seam", Matches(screens, Rect(-60, 50, 120, 80)));
        Check("across the other two", Matches(screens, Rect(120, -40, 90, 90)));
        Check("all of it", Matches(screens, screens.Bounds));

        var gap = screens.Crop(Rect(-320, -300, 50, 50));
        Check("where there is no screen it is black, and solid", gap.At(10, 10) == Rgb.Black && gap.Data[3] == 255);
        Check("a colour is read from the screen it is on", screens.ColourAt(-7, 77) == Address(-7, 77) && screens.ColourAt(301, -4) == Address(301, -4));
    }

    private static bool Matches(FrozenScreens screens, ScreenRect area)
    {
        var picture = screens.Crop(area);
        if (picture.Width != area.Width || picture.Height != area.Height) return false;

        for (var y = 0; y < area.Height; y++)
        {
            for (var x = 0; x < area.Width; x++)
            {
                var (atX, atY) = (area.Left + x, area.Top + y);
                var expected = screens.Screens.Any(s => s.Bounds.Contains(atX, atY)) ? Address(atX, atY) : Rgb.Black;
                if (picture.At(x, y) != expected) return false;
            }
        }

        return true;
    }

    private static void SessionChecks()
    {
        Console.WriteLine("From the press to the picture");

        var session = Session();
        var settled = 0;
        session.Settled += () => settled++;

        session.PointerUp(50, 50);
        Check("a button let go that was pressed elsewhere is not a choice", !session.IsSettled && session.Area.IsEmpty());

        session.PointerDown(10, 10, 8);
        session.PointerMoved(60, 40);
        Check("the size shows while it is dragged", session.IsDragging && session.Area == Rect(10, 10, 51, 31));
        session.PointerUp(109, 59);
        Check("letting go chooses it", session.IsSettled && settled == 1 && session.Area == Rect(10, 10, 100, 50));

        session.Step(1, 0, false);
        session.Step(0, 10, true);
        Check("arrow keys move it, and with Shift resize it", session.Area == Rect(11, 10, 100, 60));

        session.PointerDown(60, 30, 8);
        session.PointerMoved(40, 35);
        session.PointerUp(40, 35);
        Check("dragging the middle moves it", session.Area == Rect(-9, 15, 100, 60) && session.IsSettled);

        session.PointerDown(300, 200, 8);
        session.PointerUp(301, 201);
        Check("a click beside it leaves it alone", session.Area == Rect(-9, 15, 100, 60) && session.IsSettled);

        session.PointerDown(300, 200, 8);
        session.PointerUp(349, 249);
        Check("a drag beside it starts again", session.Area == Rect(300, 200, 50, 50));

        session.Drawing.Kind = MarkKind.Arrow;
        session.PointerDown(310, 210, 8);
        session.PointerMoved(340, 240);
        session.PointerUp(340, 240);
        Check("with a tool chosen, a drag draws", session.Drawing.Marks.Count == 1 && session.Area == Rect(300, 200, 50, 50));
        session.PointerDown(310, 210, 8);
        session.PointerUp(310, 210);
        Check("a click where a drag was meant draws nothing", session.Drawing.Marks.Count == 1);
        session.PointerDown(20, 20, 8);
        session.PointerUp(90, 90);
        Check("nothing is drawn outside the area", session.Drawing.Marks.Count == 1);

        session.Drawing.Kind = MarkKind.None;
        session.PointerDown(20, 20, 8);
        session.PointerUp(90, 90);
        Check("nor is the area thrown away once something is drawn", session.Area == Rect(300, 200, 50, 50));

        session.Drawing.Kind = MarkKind.Step;
        foreach (var x in (int[])[310, 320, 330])
        {
            session.PointerDown(x, 220, 8);
            session.PointerUp(x, 220);
        }

        Check("steps count up", session.Drawing.Marks.Skip(1).Select(m => m.Number).SequenceEqual([1, 2, 3]));
        session.Drawing.Undo();
        session.PointerDown(335, 220, 8);
        session.PointerUp(335, 220);
        Check("and an undone number is used again", session.Drawing.Marks[^1].Number == 3 && !session.Drawing.CanRedo);

        session.Drawing.Undo();
        session.Drawing.Redo();
        Check("what was undone comes back", session.Drawing.Marks.Count == 4);

        var keys = Session();
        keys.Step(1, 0, false);
        Check("an arrow key alone starts in the middle of the screen", keys.Area == Rect(120, 67, 240, 135) && !keys.IsSettled);
        keys.Confirm();
        Check("and Enter takes it", keys.IsSettled && keys.Area.Width == 240);

        var whole = Session(x: -5, y: 100);
        whole.Confirm();
        Check("Enter with nothing marked takes the screen pointed at", whole.Area == Rect(-320, 40, 320, 256));
        Check("the whole-screen shortcut needs no choosing",
            Session(aim: CaptureAim.Screen, x: 200, y: -10) is { IsSettled: true } above && above.Area == Rect(100, -300, 400, 300));

        WindowBox[] windows =
        [
            new(1, Rect(20, 20, 100, 100), Protection.None),
            new(2, Rect(-50, 60, 200, 100), Protection.None),
            new(3, Rect(0, 0, 480, 270), Protection.Black, CanChoose: false),
        ];
        var window = Session(aim: CaptureAim.Window, windows: windows, x: 100, y: 100);
        Check("the window in front is the one offered", window.Hovered?.Handle == 1);
        window.PointerMoved(140, 100);
        Check("then the one behind it", window.Hovered?.Handle == 2);
        window.PointerMoved(300, 200);
        Check("and nothing where there is none", window.Hovered is null);
        window.NextWindow(1);
        window.NextWindow(1);
        Check("the keyboard goes through them", window.Hovered?.Handle == 2);
        window.Confirm();
        Check("and takes one, across two screens", window.IsSettled && window.Area == Rect(-50, 60, 200, 100));

        var colour = Session(CaptureTool.Colour);
        colour.Step(-60, 5, false);
        Check("the keyboard moves the colour picker, on to the next screen", (colour.X, colour.Y) == (-10, 55));
        colour.PointerMoved(9999, 9999);
        Check("which stays on the desktop", (colour.X, colour.Y) == (499, 295));
    }

    private static void WindowChecks()
    {
        Console.WriteLine("Windows that may not be copied");

        WindowBox[] windows = [new(1, Rect(0, 0, 100, 100), Protection.None), new(2, Rect(200, 0, 100, 100), Protection.Black, false), new(3, Rect(400, 0, 50, 50), Protection.LeftOut)];
        Check("nothing is said about an ordinary one", WindowBoxes.Warning(windows, Rect(0, 0, 150, 50)) is null);
        Check("a black one is explained", WindowBoxes.Warning(windows, Rect(0, 0, 250, 50))?.Contains("black", StringComparison.Ordinal) == true);
        Check("so is one that asks to be left out", WindowBoxes.Warning(windows, Rect(410, 0, 5, 5)) is not null);
        Check("a window that cannot be chosen is not offered", WindowBoxes.At(windows, 250, 50) is null);
    }

    private static void KeyChecks(OverlayWindow window, CaptureSession session)
    {
        Check("arrow keys reach the area", window.Press(Key.Right, ModifierKeys.None, null) && session.Area.Left == 121);
        Check("ten at a time with Ctrl", window.Press(Key.Down, ModifierKeys.Control, null) && session.Area.Top == 77);
        Check("a letter is nobody's", !window.Press(Key.Q, ModifierKeys.None, null));
    }
}
