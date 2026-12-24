// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Layouts;

/// <summary>
/// Where one window should go: its outer rectangle, how much of that is invisible at the
/// monitor's scale, and the monitor.
/// </summary>
internal readonly record struct Placement(ScreenRect Bounds, Edges Border, SavedScreen Screen);

/// <summary>
/// The arithmetic of putting a window back, in physical pixels throughout.
///
/// On the monitor it was saved from, unchanged, a window goes back to the pixel. On
/// anything else there are two sorts of window. One that was tiled, touching at least
/// two edges of the work area, was placed in relation to the screen, so it keeps its
/// share of it: a left half stays a left half. Any other was given a size for its
/// content, so it keeps that size as the eye sees it, corrected for scaling, and keeps
/// its position between the edges.
///
/// Everything is worked out on the part of the window that can be seen. A window's
/// rectangle reaches several invisible pixels past it, so a window flush with the left
/// of the screen starts at -8, and clamping that to 0 would move it.
/// </summary>
internal static class WindowPlacer
{
    /// <summary>How close to an edge counts as touching it, at 100%. Covers a snap gap.</summary>
    private const int TouchingDiu = 16;

    /// <summary>How much of a window has to be showing for it to be within reach, at 100%.</summary>
    private const int ReachableDiu = 48;

    /// <summary>
    /// Which attached monitor stands in for each saved one, by saved id.
    ///
    /// First by the monitor's own id. Then by model, because the id contains the port:
    /// the same screen on another socket is the same screen to its owner. What is left
    /// goes to monitors no saved one claimed, so two screens at the office stand in for
    /// two at home, and to the primary when there are none.
    /// </summary>
    internal static IReadOnlyDictionary<string, SavedScreen> MapScreens(
        IReadOnlyList<SavedScreen> saved, IReadOnlyList<SavedScreen> attached)
    {
        var map = new Dictionary<string, SavedScreen>(StringComparer.OrdinalIgnoreCase);
        if (attached.Count == 0) return map;

        var free = attached.OrderBy(s => s.Bounds.Left).ThenBy(s => s.Bounds.Top).ToList();
        var primary = attached.FirstOrDefault(s => s.IsPrimary) ?? attached[0];

        void Claim(Func<SavedScreen, SavedScreen?> choose)
        {
            foreach (var screen in saved)
            {
                if (map.ContainsKey(screen.Id) || choose(screen) is not { } found) continue;
                map[screen.Id] = found;
                free.Remove(found);
            }
        }

        Claim(s => free.Find(f => string.Equals(f.Id, s.Id, StringComparison.OrdinalIgnoreCase)));
        Claim(s => Model(s.Id) is { } model
            ? free.Find(f => string.Equals(Model(f.Id), model, StringComparison.OrdinalIgnoreCase))
            : null);
        Claim(s => s.IsPrimary && free.Contains(primary) ? primary : null);
        Claim(_ => free.FirstOrDefault() ?? primary);

        return map;
    }

    /// <summary>GSM5B09, out of \\?\DISPLAY#GSM5B09#5&amp;1d2b3c4&amp;0&amp;UID4353#{…}.</summary>
    internal static string? Model(string id)
    {
        var parts = id.Split('#');
        return parts.Length >= 3 && parts[1].Length > 0 ? parts[1] : null;
    }

    /// <summary>
    /// Where a saved window belongs on the monitors attached now. Null only when there
    /// is no monitor to put it on.
    /// </summary>
    internal static Placement? Place(
        SavedWindow window,
        IReadOnlyList<SavedScreen> saved,
        IReadOnlyList<SavedScreen> attached,
        IReadOnlyDictionary<string, SavedScreen> map)
    {
        if (attached.Count == 0) return null;

        var from = saved.FirstOrDefault(
            s => string.Equals(s.Id, window.ScreenId, StringComparison.OrdinalIgnoreCase));

        if (from is null || !map.TryGetValue(from.Id, out var to))
        {
            // A layout that does not describe the monitor its own window was on has been
            // edited by hand. Showing the window beats refusing to.
            to = attached.FirstOrDefault(s => s.IsPrimary) ?? attached[0];
            return new Placement(KeepOn(window.Bounds, window.Border, window.Resizable, to), window.Border, to);
        }

        return Move(window, from, to);
    }

    private static Placement Move(SavedWindow window, SavedScreen from, SavedScreen to)
    {
        if (IsUnchanged(from, to))
        {
            var moved = Shift(window.Bounds, to.Bounds.Left - from.Bounds.Left, to.Bounds.Top - from.Bounds.Top);

            // Somebody may keep a window half off the edge, and it goes back there.
            // Entirely off is an accident, usually one that a monitor going away caused.
            return new Placement(
                IsReachable(window.Border.Inside(moved), to)
                    ? moved
                    : KeepOn(moved, window.Border, window.Resizable, to),
                window.Border,
                to);
        }

        var seen = window.Border.Inside(window.Bounds);
        var ratio = from.Scale > 0 && to.Scale > 0 ? to.Scale / from.Scale : 1.0;

        var target = window.Resizable && IsTiled(seen, from)
            ? InProportion(seen, from.WorkArea, to.WorkArea)
            : AtSameSize(seen, from.WorkArea, to.WorkArea, ratio);

        var border = window.Border.Scaled(ratio);
        return new Placement(KeepOn(border.Around(target), border, window.Resizable, to), border, to);
    }

    /// <summary>Same size, same scale and the same strips taken by task bars. Only its place among the others may differ.</summary>
    private static bool IsUnchanged(SavedScreen from, SavedScreen to) =>
        Math.Abs(from.Scale - to.Scale) < 0.001 &&
        Shift(from.Bounds, -from.Bounds.Left, -from.Bounds.Top) == Shift(to.Bounds, -to.Bounds.Left, -to.Bounds.Top) &&
        Shift(from.WorkArea, -from.Bounds.Left, -from.Bounds.Top) == Shift(to.WorkArea, -to.Bounds.Left, -to.Bounds.Top);

    internal static bool IsTiled(ScreenRect seen, SavedScreen screen)
    {
        var near = TouchingDiu * screen.Scale;
        var work = screen.WorkArea;

        var touching = 0;
        if (Math.Abs(seen.Left - work.Left) <= near) touching++;
        if (Math.Abs(seen.Top - work.Top) <= near) touching++;
        if (Math.Abs(seen.Right - work.Right) <= near) touching++;
        if (Math.Abs(seen.Bottom - work.Bottom) <= near) touching++;
        return touching >= 2;
    }

    /// <summary>
    /// Each edge is mapped by itself rather than a corner and a size, so that two
    /// windows that shared an edge still share one after rounding.
    /// </summary>
    private static ScreenRect InProportion(ScreenRect seen, ScreenRect from, ScreenRect to)
    {
        int X(int x) => to.Left + Round((double)(x - from.Left) / Math.Max(1, from.Width) * to.Width);
        int Y(int y) => to.Top + Round((double)(y - from.Top) / Math.Max(1, from.Height) * to.Height);

        return new ScreenRect(X(seen.Left), Y(seen.Top), X(seen.Right), Y(seen.Bottom));
    }

    private static ScreenRect AtSameSize(ScreenRect seen, ScreenRect from, ScreenRect to, double ratio)
    {
        var width = Round(seen.Width * ratio);
        var height = Round(seen.Height * ratio);

        var left = to.Left + Along(seen.Left - from.Left, from.Width - seen.Width, to.Width - width);
        var top = to.Top + Along(seen.Top - from.Top, from.Height - seen.Height, to.Height - height);
        return new ScreenRect(left, top, left + width, top + height);
    }

    /// <summary>
    /// How far along the spare room a window sat, applied to the spare room there is
    /// now. Hard left stays hard left, centred stays centred.
    /// </summary>
    private static int Along(int offset, int roomBefore, int roomNow)
    {
        if (roomBefore <= 0 || roomNow <= 0) return 0;
        return Round(Math.Clamp((double)offset / roomBefore, 0, 1) * roomNow);
    }

    /// <summary>Brings the visible part of a window inside the work area.</summary>
    internal static ScreenRect KeepOn(ScreenRect outer, Edges border, bool resizable, SavedScreen screen)
    {
        var seen = border.Inside(outer);
        return border.Around(resizable
            ? Screens.Fit(seen, screen.WorkArea)
            : Screens.Fit(seen, screen.WorkArea, seen.Width, seen.Height));
    }

    /// <summary>
    /// Whether enough of the top of a window is showing to take hold of it. The top,
    /// because that is where the title bar is: a window with only its bottom edge on
    /// the screen cannot be dragged back.
    /// </summary>
    internal static bool IsReachable(ScreenRect seen, SavedScreen screen)
    {
        var need = Round(ReachableDiu * screen.Scale);
        var work = screen.WorkArea;

        var across = Math.Min(seen.Right, work.Right) - Math.Max(seen.Left, work.Left);
        return across >= Math.Min(need, seen.Width) &&
               seen.Top >= work.Top - Round(TouchingDiu * screen.Scale) &&
               seen.Top <= work.Bottom - need / 2;
    }

    private static ScreenRect Shift(ScreenRect r, int x, int y) =>
        new(r.Left + x, r.Top + y, r.Right + x, r.Bottom + y);

    private static int Round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
}
