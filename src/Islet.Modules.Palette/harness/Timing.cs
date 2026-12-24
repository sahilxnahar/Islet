// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.Palette;

namespace Islet.Modules.Palette.Harness;

/// <summary>
/// How long somebody waits: from the shortcut to a rendered window, and from a
/// keystroke to a laid-out list. Run with <c>--time</c>.
/// </summary>
internal static class Timing
{
    private static readonly string[] Typed =
        ["keep awake", "display", "mute", "shf", "focus block", "port 3", "mixer", "left half", "zzz"];

    public static async Task Run(PaletteModule module, int opens)
    {
        await Desk.WaitForQuiet();

        var toOpen = new List<double>();
        for (var i = 0; i < opens; i++)
        {
            var began = Stopwatch.GetTimestamp();
            Desk.PressShortcut();
            var window = await Desk.UntilOpen();
            toOpen.Add(Stopwatch.GetElapsedTime(began).TotalMilliseconds);

            await Task.Delay(60);
            window.HidePalette();
            await Task.Delay(120);
        }

        Console.WriteLine($"shortcut to visible, first : {toOpen[0],7:n1} ms");
        Report("shortcut to visible, after", toOpen.Skip(1));

        module.Toggle();
        var open = await Desk.UntilOpen();
        var perKey = new List<double>();
        var valid = true;

        // The first pass warms the JIT and is thrown away, the same before and after.
        for (var pass = 0; pass < 6; pass++)
        {
            foreach (var word in Typed)
            {
                for (var length = 1; length <= word.Length; length++)
                {
                    var began = Stopwatch.GetTimestamp();
                    open.Query.Text = word[..length];

                    // Forced, not awaited: WPF puts a render off until the next frame is
                    // due, so awaiting one measures either the screen's refresh or nothing.
                    open.UpdateLayout();
                    if (pass > 0) perKey.Add(Stopwatch.GetElapsedTime(began).TotalMilliseconds);
                    valid &= open.IsVisible;
                    await Task.Delay(15);
                }

                open.Query.Text = string.Empty;
                await Dispatcher.Yield(DispatcherPriority.Loaded);
            }
        }

        // A click elsewhere closes the palette, and a hidden window renders nothing
        // and looks wonderfully fast.
        if (!valid) Console.WriteLine("INVALID: the palette was closed part way through.");
        Report("keystroke to laid-out list", perKey);
        open.HidePalette();

        // What the numbers above are made of.
        Report("  of which: own commands", Sample(() => Commands.Build()));
        Report("  of which: port table", Sample(() => Ports.Listening()));
        Report("  of which: Recycle Bin", Sample(() => QuickActions.RecycleBinSize()));
    }

    private static IEnumerable<double> Sample(Action what)
    {
        for (var i = 0; i < 20; i++)
        {
            var began = Stopwatch.GetTimestamp();
            what();
            yield return Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        }
    }

    private static void Report(string what, IEnumerable<double> taken)
    {
        var sorted = taken.Order().ToList();
        Console.WriteLine(
            $"{what,-27}: median {sorted[sorted.Count / 2],6:n1} ms, " +
            $"95th {sorted[(int)(sorted.Count * 0.95)],6:n1} ms, worst {sorted[^1],6:n1} ms  (n={sorted.Count})");
    }
}
