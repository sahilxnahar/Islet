// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Capture.Harness;

/// <summary>
/// live             copy windows of its own from the real screen, and put the overlay on part of it
/// memory           what the module costs before, during and after each tool
/// repeat           twenty screenshots in a row, and whether any is still held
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
        ["ocr"] => ReadingTrial.Run(),
        ["looks", var folder, var themes] => Looks.Run(folder, themes),
        _ => Usage(),
    };

    private static int Usage()
    {
        Console.WriteLine("live | memory | repeat | ocr | looks FOLDER THEMES");
        return 1;
    }
}
