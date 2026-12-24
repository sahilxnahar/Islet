// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using static Islet.Core.Tests.Checks;

namespace Islet.Core.Tests;

/// <summary>Where notices go in the corner. Numbers only: there is no window in this.</summary>
internal static class CornerChecks
{
    private static string At((int X, int Y) spot) => $"{spot.X},{spot.Y}";

    internal static void Run()
    {
        Section("Notices in the corner");

        var screen = new ScreenRect(0, 0, 1920, 1040);
        var moves = new List<string>();
        CornerPlace New(string name) => new(() => moves.Add(name));

        var reminder = New("reminder");
        var limit = New("limit");
        Eq("the first is in the corner", "1524,874", At(reminder.Take(screen, 380, 150, 16)));
        Eq("the second is above it, with the same gap", "1564,738", At(limit.Take(screen, 340, 120, 16)));
        Eq("and neither had to move", 0, moves.Count);
        Eq("asked again, each stays where it is", "1524,874", At(reminder.Take(screen, 380, 150, 16)));

        reminder.Take(screen, 380, 300, 16);
        Eq("the lower one grows, and the upper one makes room", "limit", string.Join(' ', moves));
        Eq("above it", "1564,588", At(limit.Spot));
        reminder.Take(screen, 380, 150, 16);
        Eq("it shrinks again, and nothing moves under anybody's hand", "1564,588", At(limit.Spot));

        reminder.Leave();
        Eq("nor when it closes", "1564,588", At(limit.Spot));
        var next = New("next");
        Eq("the next to come has the corner", "1524,874", At(next.Take(screen, 380, 150, 16)));
        limit.Leave();
        next.Leave();

        // The other way round, and on two screens.
        limit.Take(screen, 340, 120, 16);
        reminder.Take(screen, 380, 150, 16);
        Eq("whichever came first", "1564,904 1524,738", $"{At(limit.Spot)} {At(reminder.Spot)}");
        moves.Clear();
        limit.Take(screen, 340, 60, 16);
        limit.Take(screen, 340, 120, 16);
        Eq("growing where there is room moves nobody", 0, moves.Count);
        var left = new ScreenRect(-1280, 0, 0, 1024);
        Eq("another screen has a corner of its own", "-396,858", At(next.Take(left, 380, 150, 16)));
        moves.Clear();
        limit.Take(screen, 340, 121, 16);
        next.Take(left, 380, 400, 16);
        Eq("and what grows there moves nobody here", "", string.Join(' ', moves));
        next.Leave();

        // More than there is room for above.
        var small = new ScreenRect(0, 0, 1024, 400);
        var many = Enumerable.Range(0, 4).Select(i => New($"{i}")).ToList();
        foreach (var one in many) one.Take(small, 300, 150, 16);
        Eq("a full column starts another beside it", "708,234 708,68 392,234 392,68", string.Join(' ', many.Select(m => At(m.Spot))));
        many[1].Take(small, 300, 250, 16);
        Check("one that no longer fits above goes where it does, or to the corner", many[1].Spot.Y >= 0);
        foreach (var one in many) one.Leave();
        limit.Leave();
        reminder.Leave();
        Eq("and with all of them gone the corner is free", "1524,874", At(next.Take(screen, 380, 150, 16)));
        next.Leave();
    }
}
