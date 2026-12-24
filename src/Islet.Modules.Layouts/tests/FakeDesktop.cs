// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Islet.Core;

namespace Islet.Modules.Layouts.Tests;

/// <summary>A desktop that is a list, on whatever monitors a check wants to have.</summary>
internal sealed class FakeDesktop : IDesktop
{
    internal List<SavedScreen> Attached { get; set; } = [];

    internal List<OpenWindow> Open { get; set; } = [];

    /// <summary>What moving a window answers, by title, for the ones that refuse.</summary>
    internal Dictionary<string, MoveResult> Refusals { get; } = [];

    internal List<string> Started { get; } = [];

    internal List<IntPtr> Stacked { get; } = [];

    internal int Moves { get; private set; }

    /// <summary>What a started program puts on the desktop, by path. Absent means it will not start.</summary>
    internal Dictionary<string, OpenWindow> Installed { get; } = new(StringComparer.OrdinalIgnoreCase);

    public IntPtr Foreground { get; set; }

    public IReadOnlyList<SavedScreen> Screens() => Attached;

    public IReadOnlyList<OpenWindow> Windows() => [.. Open];

    public MoveResult Move(OpenWindow window, SavedWindow wanted, Placement place)
    {
        if (Refusals.TryGetValue(window.Title, out var refusal)) return refusal;

        var i = Open.FindIndex(w => w.Handle == window.Handle);
        if (i < 0) return MoveResult.Gone;

        Moves++;
        Open[i] = Open[i] with
        {
            Facts = Open[i].Facts with
            {
                Bounds = place.Bounds,
                Border = place.Border,
                Shown = wanted.Shown,
                OpensMaximised = wanted.OpensMaximised,
                ScreenId = place.Screen.Id,
            },
        };
        return MoveResult.Moved;
    }

    public void Stack(IReadOnlyList<IntPtr> frontFirst)
    {
        Stacked.Clear();
        Stacked.AddRange(frontFirst);
    }

    public bool Start(SavedWindow window)
    {
        Started.Add(window.Program);
        if (!Installed.TryGetValue(window.Program, out var opens)) return false;
        Open.Add(opens);
        return true;
    }

    internal SavedWindow this[string title] => Open.Single(w => w.Title == title).Facts;

    internal void Drag(string title, int x, int y)
    {
        var i = Open.FindIndex(w => w.Title == title);
        var b = Open[i].Facts.Bounds;
        Open[i] = Open[i] with
        {
            Facts = Open[i].Facts with { Bounds = new ScreenRect(b.Left + x, b.Top + y, b.Right + x, b.Bottom + y) },
        };
    }
}
