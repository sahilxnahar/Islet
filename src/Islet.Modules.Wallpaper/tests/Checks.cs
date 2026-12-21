// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using Islet.Modules.Wallpaper;

namespace Islet.Modules.Wallpaper.Tests;

/// <summary>
/// Checks for the wallpaper tool. The interesting ones touch the real desktop,
/// and every one of those puts the user's own wallpaper back.
/// </summary>
internal static class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    internal static int Main()
    {
        Section("Which pictures the desktop will actually show");
        Check("JPEG is usable", Pictures.LooksUsable(@"C:\a\b.jpg"));
        Check("PNG is usable", Pictures.LooksUsable(@"C:\a\b.PNG"));
        Check("BMP is usable", Pictures.LooksUsable(@"C:\a\b.bmp"));

        // Explorer shows these and the desktop will not set them. Offering them
        // would mean a rotation that skips pictures with no error anywhere.
        Check("WebP is not offered", !Pictures.LooksUsable(@"C:\a\b.webp"));
        Check("HEIC is not offered", !Pictures.LooksUsable(@"C:\a\b.heic"));
        Check("a text file is not a picture", !Pictures.LooksUsable(@"C:\a\b.txt"));
        Check("no extension at all", !Pictures.LooksUsable(@"C:\a\b"));

        Section("Reading a folder");
        var dir = Path.Combine(Path.GetTempPath(), "islet-wp-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "b.jpg"), "x");
            File.WriteAllText(Path.Combine(dir, "a.png"), "x");
            File.WriteAllText(Path.Combine(dir, "notes.txt"), "x");
            Directory.CreateDirectory(Path.Combine(dir, "inner"));
            File.WriteAllText(Path.Combine(dir, "inner", "deep.jpg"), "x");

            var found = Pictures.In(dir);
            Eq("only the pictures are listed", 2, found.Count);
            Check("in a stable order", Path.GetFileName(found[0]) == "a.png");
            Check("a folder inside is not walked",
                !found.Any(f => f.Contains("inner", StringComparison.OrdinalIgnoreCase)));

            Section("Choosing the next one");
            Eq("the first, from nothing", "a.png", Path.GetFileName(Pictures.Next(found, null)!));
            Eq("then the second", "b.jpg", Path.GetFileName(Pictures.Next(found, found[0])!));
            Eq("and it wraps", "a.png", Path.GetFileName(Pictures.Next(found, found[1])!));
            Eq("a picture from somewhere else starts again",
                "a.png", Path.GetFileName(Pictures.Next(found, @"C:\gone\x.jpg")!));
            Check("an empty folder yields nothing", Pictures.Next([], null) is null);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }

        Check("a folder that does not exist is empty, not an error",
            Pictures.In(@"C:\no\such\folder\here").Count == 0);
        Check("an empty path is empty", Pictures.In("").Count == 0);

        Section("Settings survive a round trip");
        var path = WallpaperOptions.FilePath;
        var saved = File.Exists(path) ? File.ReadAllText(path) : null;
        try
        {
            new WallpaperOptions
            {
                Folder = @"C:\pics", EveryMinutes = 7, DifferentPerScreen = true, Layout = Fit.Span,
            }.Save();

            var back = WallpaperOptions.Load();
            Eq("folder", @"C:\pics", back.Folder);
            Eq("interval", 7, back.EveryMinutes);
            Check("per screen", back.DifferentPerScreen);
            Eq("layout", Fit.Span, back.Layout);

            File.WriteAllText(path, "");
            Eq("an empty file gives defaults, not an error", 0, WallpaperOptions.Load().EveryMinutes);
        }
        finally
        {
            if (saved is null) File.Delete(path); else File.WriteAllText(path, saved);
        }

        Section("The real desktop");
        var screens = Wallpapers.Screens();
        Console.WriteLine($"  note  {screens.Count} screen(s): " +
            string.Join(", ", screens.Select(s => s.Describe())));
        Check("at least one screen answered", screens.Count > 0);
        Check("every screen has a device path", screens.All(s => !string.IsNullOrWhiteSpace(s.Id)));
        Check("every screen has a real size", screens.All(s => s.Width > 0 && s.Height > 0));

        var before = Wallpapers.Current(null);
        Console.WriteLine($"  note  your wallpaper now: {Describe(before)}");

        // Not every desktop has a wallpaper file. A solid colour has none, and
        // Windows Spotlight keeps its picture where the shell will not name it, so
        // Current() answering null is a correct answer rather than a failure. The
        // check here used to insist on a path, which made this suite go red on an
        // ordinary Windows setup and made the skip branch below unreachable. What
        // must hold on every desktop is weaker and more useful: the answer is a
        // file that is really there, or nothing at all - never a blank string or a
        // path that leads nowhere, either of which a caller would try to open.
        Check("the wallpaper is either a real file or nothing",
            before is null || (before.Trim().Length > 0 && File.Exists(before)));

        if (before is not null && File.Exists(before) && screens.Count > 0)
        {
            // Setting the user's own wallpaper to the picture already on it: the
            // call is real, the COM round trip is real, and the desktop does not
            // change. Writing a test picture would have proved the same thing and
            // left a flicker on someone's actual screen for no gain.
            var ok = Wallpapers.Set(screens[0].Id, before);
            Check("setting one screen by its device path is accepted", ok);
            Eq("and it reads back the same", before, Wallpapers.Current(screens[0].Id) ?? "");
        }
        else
        {
            Console.WriteLine("  note  the current wallpaper is not a file on disk (a solid colour, or");
            Console.WriteLine("  note  a Spotlight picture), so set-and-read-back was skipped rather");
            Console.WriteLine("  note  than run against a path that does not exist.");
        }

        var layout = Wallpapers.Layout;
        Console.WriteLine($"  note  layout is {layout}");
        Wallpapers.Layout = layout;
        Eq("the layout survives being set to what it already was", layout, Wallpapers.Layout);

        Console.WriteLine(_failed == 0
            ? $"\nAll {_passed} checks passed."
            : $"\n{_passed} passed, {_failed} FAILED.");
        return _failed == 0 ? 0 : 1;
    }

    private static string Describe(string? path) =>
        path is null ? "(the desktop would not say)"
        : path.Length == 0 ? "(a solid colour)"
        : Path.GetFileName(path);

    private static void Section(string title) => Console.WriteLine($"== {title}");

    private static void Check(string name, bool ok)
    {
        if (ok) { _passed++; Console.WriteLine($"  ok    {name}"); }
        else { _failed++; Console.WriteLine($"  FAIL  {name}"); }
    }

    private static void Eq<T>(string name, T expected, T actual)
    {
        if (Equals(expected, actual)) { _passed++; Console.WriteLine($"  ok    {name}"); }
        else { _failed++; Console.WriteLine($"  FAIL  {name}  -> expected {expected}, got {actual}"); }
    }
}
