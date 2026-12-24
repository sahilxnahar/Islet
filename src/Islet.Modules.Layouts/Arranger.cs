// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Layouts;

/// <summary>What became of one window of a layout.</summary>
internal readonly record struct WindowOutcome(string AppName, MoveResult Result);

/// <summary>What became of a whole layout, and how to say it.</summary>
internal sealed record RestoreReport(
    IReadOnlyList<WindowOutcome> Windows, IReadOnlyList<string> NotOpen, IReadOnlyList<string> NotStarted)
{
    internal int Restored => Windows.Count(w => w.Result is MoveResult.Moved or MoveResult.AlreadyThere);

    /// <summary>True when a window that is open could not be put back.</summary>
    internal bool HasFailures =>
        Windows.Any(w => w.Result is MoveResult.NeedsAdministrator or MoveResult.NotResponding or MoveResult.Refused);

    internal bool IsComplete => !HasFailures && NotOpen.Count == 0 && NotStarted.Count == 0;

    /// <summary>
    /// The whole result in sentences. Every window that is not where it should be is
    /// accounted for, with the reason, because the alternative is a person wondering
    /// whether the feature works.
    /// </summary>
    internal string Describe()
    {
        var said = new List<string>();

        said.Add(Restored switch
        {
            0 when Windows.Count == 0 && NotOpen.Count > 0 => "None of the windows in this layout are open.",
            0 => "No windows were put back.",
            1 => "1 window is in its place.",
            _ => $"{Restored} windows are in their places.",
        });

        Add(MoveResult.NeedsAdministrator, names =>
            $"Windows does not let Islet move {names}, because it is running as administrator.",
            names => $"Windows does not let Islet move {names}, because they are running as administrator.");
        Add(MoveResult.NotResponding, names => $"{names} is not responding, so it was left alone.",
            names => $"{names} are not responding, so they were left alone.");
        Add(MoveResult.Refused, names => $"{names} would not move.", names => $"{names} would not move.");

        if (NotStarted.Count > 0) said.Add($"Could not start {List(NotStarted)}.");
        if (NotOpen.Count > 0 && Windows.Count > 0) said.Add($"Not open: {List(NotOpen)}.");

        return string.Join(' ', said);

        void Add(MoveResult result, Func<string, string> one, Func<string, string> several)
        {
            var names = Windows.Where(w => w.Result == result).Select(w => w.AppName).Distinct().ToList();
            if (names.Count > 0) said.Add(names.Count == 1 ? one(names[0]) : several(List(names)));
        }
    }

    internal static string List(IReadOnlyList<string> names, int most = 5)
    {
        var distinct = names.Distinct().ToList();

        if (distinct.Count > most)
            return string.Join(", ", distinct.Take(most)) + $" and {distinct.Count - most} more";

        return distinct.Count < 2
            ? string.Concat(distinct)
            : string.Join(", ", distinct.Take(distinct.Count - 1)) + " and " + distinct[^1];
    }
}

/// <summary>Saves an arrangement and puts one back. Everything it knows it asks the desktop.</summary>
internal static class Arranger
{
    internal static SavedLayout Capture(IDesktop desktop, string id, string name, DateTime utc)
    {
        // Monitors first: if one goes while the windows are being read, the caller can
        // tell by asking again, and the list still belongs to the set it is filed under.
        var screens = desktop.Screens();
        var salt = TitleMark.NewSalt();

        return new SavedLayout
        {
            Id = id,
            Name = name,
            SavedUtc = utc,
            Salt = salt,
            Screens = screens,
            Windows = [.. desktop.Windows().Select(w => w.Facts with { Mark = TitleMark.Of(w.Title, salt) })],
        };
    }

    /// <param name="bringForward">
    /// Also put the windows in front of everything else, in their saved order. Right for
    /// a layout somebody asked for; wrong for a monitor coming back.
    /// </param>
    /// <param name="startMissing">Start programs with no window open at all.</param>
    /// <param name="pause">How long to wait between looks for a started program's window.</param>
    /// <param name="stillComing">
    /// Windows of this layout are on their way, because something else has just started
    /// their programs. Waits for them until they are all placed or no more arrive.
    /// </param>
    internal static async Task<RestoreReport> RestoreAsync(
        IDesktop desktop, SavedLayout layout, bool bringForward, bool startMissing, TimeSpan pause, int looks,
        bool stillComing = false)
    {
        var foreground = desktop.Foreground;
        var outcomes = new WindowOutcome?[layout.Windows.Count];
        var handles = new IntPtr[layout.Windows.Count];

        var open = desktop.Windows();
        PutBack(open);

        var notStarted = new List<string>();
        if (startMissing) await StartMissingAsync().ConfigureAwait(false);
        if (stillComing) await WaitForTheRestAsync().ConfigureAwait(false);

        if (bringForward)
        {
            // A minimised window has no place in the stack until it is opened.
            desktop.Stack([.. handles.Where((h, i) =>
                h != IntPtr.Zero && layout.Windows[i].Shown != ShownAs.Minimised &&
                outcomes[i]?.Result is MoveResult.Moved or MoveResult.AlreadyThere)]);
        }

        // Maximising a window activates it. Whoever was typing gets the keyboard back.
        if (foreground != IntPtr.Zero && desktop.Foreground != foreground) desktop.Foreground = foreground;

        var missing = layout.Windows.Where((_, i) => outcomes[i] is null).Select(w => w.AppName)
            .Except(notStarted).ToList();

        return new RestoreReport([.. outcomes.OfType<WindowOutcome>()], missing, notStarted);

        void PutBack(IReadOnlyList<OpenWindow> windows)
        {
            var screens = desktop.Screens();
            var map = WindowPlacer.MapScreens(layout.Screens, screens);

            // Those already dealt with are left out of the matching, or a second pass
            // could give a window that has arrived to a different place.
            var waiting = Enumerable.Range(0, layout.Windows.Count).Where(i => outcomes[i] is null).ToList();
            var rest = layout with { Windows = [.. waiting.Select(i => layout.Windows[i])] };
            var candidates = windows.Where(w => !handles.Contains(w.Handle)).ToList();

            // Back to front, so that a program which raises its window on being moved
            // leaves the front-most one in front.
            foreach (var match in WindowMatcher.Match(rest, candidates).Reverse())
            {
                var wanted = rest.Windows[match.Saved];
                var window = candidates[match.Open];
                if (WindowPlacer.Place(wanted, layout.Screens, screens, map) is not { } place) continue;

                var result = desktop.Move(window, wanted, place);
                if (result == MoveResult.Gone) continue;

                outcomes[waiting[match.Saved]] = new WindowOutcome(wanted.AppName, result);
                handles[waiting[match.Saved]] = window.Handle;
            }
        }

        async Task WaitForTheRestAsync()
        {
            const int QuietLooks = 10;
            var seen = open.Select(w => w.Handle).ToHashSet();

            for (int look = 0, quiet = 0; look < looks && quiet < QuietLooks && outcomes.Contains(null); look++)
            {
                await Task.Delay(pause).ConfigureAwait(false);

                var windows = desktop.Windows();
                var arrived = windows.Count(w => seen.Add(w.Handle));
                quiet = arrived > 0 ? 0 : quiet + 1;
                if (arrived > 0) PutBack(windows);
            }
        }

        async Task StartMissingAsync()
        {
            // Once per program, however many windows it had, and never one that is
            // already open: a second copy of a running program is not what was saved.
            var wanted = layout.Windows
                .Where((w, i) => outcomes[i] is null && !open.Any(o => ProgramName.IsSame(w, o.Facts)))
                .DistinctBy(w => ProgramName.Stable(w.Program) + "|" + w.AppId.ToUpperInvariant())
                .ToList();

            var expected = new List<SavedWindow>();
            foreach (var window in wanted)
            {
                if (desktop.Start(window)) expected.Add(window);
                else notStarted.Add(window.AppName);
            }

            for (var look = 0; look < looks && expected.Count > 0; look++)
            {
                await Task.Delay(pause).ConfigureAwait(false);
                PutBack(desktop.Windows());

                expected.RemoveAll(e => layout.Windows.Where((w, i) => outcomes[i] is not null && ProgramName.IsSame(w, e)).Any());
            }
        }
    }
}
