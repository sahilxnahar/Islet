// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Capture.Harness;

/// <summary>
/// live             copy windows of its own from the real screen, and put the overlay on part of it
/// memory           what the module costs before, during and after each tool
/// repeat           twenty screenshots in a row, and whether any is still held
/// film [SECONDS FPS software size=WxH after keep]   record a window of its own and read the film back
/// sound [SECONDS]   whether sound and picture stay together
/// cost      processor, memory and missed pictures at 1080p, and the pointer in the film or not
/// endings   the bar and the ring, pausing, and every way a recording can end
/// ocr              how well drawn text of each size is read, at several enlargements
/// looks FOLDER THEMES   draw each window into a folder, with made-up content. THEMES is src\Islet.App
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Whatever these windows copy is made up, and somebody may be using the real one.
        ClipboardCopy.Place = _ => { };
        return Run(args);
    }

    private static int Run(string[] args) => args switch
    {
        ["live"] => LiveTrial.Run(),
        ["memory"] => MemoryTrial.Run(),
        ["repeat"] => MemoryTrial.Repeat(),
        ["film", .. var rest] => RecordingTrial.Film(rest),
        ["sound", .. var rest] => SoundTrial.Run(rest),
        ["cost", ..] => CostTrial.Run(args[1..]),
        ["clock-window"] => CostTrial.Window(),
        ["copies", var films, var copies] => EndingsTrial.Copies(int.Parse(films, System.Globalization.CultureInfo.InvariantCulture), int.Parse(copies, System.Globalization.CultureInfo.InvariantCulture)),
        ["many", var films] => EndingsTrial.Many(int.Parse(films, System.Globalization.CultureInfo.InvariantCulture)),
        ["endings"] => EndingsTrial.Run(few: false),
        ["endings", "few"] => EndingsTrial.Run(few: true),
        ["until-killed", var folder] => EndingsTrial.UntilKilled(folder),
        ["ocr"] => ReadingTrial.Run(),
        ["looks", var folder, var themes, .. var film] => Looks.Run(folder, themes, film.FirstOrDefault()),
        _ => Usage(),
    };

    private static int Usage()
    {
        Console.WriteLine("live | film [SECONDS FPS software size=WxH after keep] | sound [SECONDS] | endings | cost [SECONDS] | memory | repeat | ocr | looks FOLDER THEMES");
        return 1;
    }
}
