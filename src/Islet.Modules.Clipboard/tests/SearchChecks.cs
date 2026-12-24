// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using Islet.Core;

namespace Islet.Modules.Clipboard.Tests;

/// <summary>
/// Looking through the history from outside its window. The clipboard is never touched
/// and nothing is pasted: what would have been is written down instead.
/// </summary>
internal static class SearchChecks
{
    private const string Secret = "Quillfeather";

    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private static readonly List<(ClipboardEntry Entry, bool Original)> Placed = [];
    private static readonly List<IntPtr> PastedInto = [];
    private static bool _placeWorks = true, _windowComes = true;

    public static void Run(Action<string, bool> check)
    {
        var (place, into) = (Paster.Place, Paster.Into);
        Paster.Place = (entry, original) =>
        {
            Placed.Add((entry, original));
            return _placeWorks;
        };
        Paster.Into = window =>
        {
            PastedInto.Add(window);
            return _windowComes;
        };

        try
        {
            Finding(check);
            PuttingBack(check);
            Pictures(check);
            LeftOut(check);
            Speed(check);
        }
        finally
        {
            (Paster.Place, Paster.Into) = (place, into);
        }
    }

    private static void Finding(Action<string, bool> check)
    {
        var (module, store) = Module(on: false);
        store.Entries.Add(Text(Secret));
        check("switched off, nothing can be found, though the settings page has read it", module.Find(string.Empty, 9).Count == 0 && module.Find(Secret, 9).Count == 0);
        check("nor counted", module.Kept == 0);

        (module, store) = Module();
        check("an empty history finds nothing", module.Find(string.Empty, 9).Count == 0 && module.Kept == 0);

        // Not in the order they are kept, which is not the order they are shown.
        store.Entries.Add(Text("the oldest invoice", hoursAgo: 9));
        store.Entries.Add(Text("a pinned invoice", hoursAgo: 8, pinned: true));
        store.Entries.Add(Text("the newest", hoursAgo: 1));
        store.Entries.Add(Text("another pin", hoursAgo: 5, pinned: true));
        store.Entries.Add(new ClipboardEntry { Kind = ClipboardEntryKind.Image, ImageWidth = 640, ImageHeight = 480, SourceApp = "mspaint", CapturedUtc = Ago(3) });
        store.Entries.Add(new ClipboardEntry { Text = "https://example.com/p", OriginalText = "https://example.com/p?utm_source=" + Secret, CapturedUtc = Ago(4) });

        var all = module.Find(string.Empty, 9);
        check("pinned ones first, then the newest", string.Join('|', all.Select(item => item.Title)) ==
            "another pin|a pinned invoice|the newest|Image · 640 × 480|https://example.com/p|the oldest invoice");
        check("a pinned one says so", all[0].Subtitle.StartsWith("Pinned · ", StringComparison.Ordinal) && !all[2].Subtitle.Contains("Pinned", StringComparison.Ordinal));
        check("no more than were asked for", module.Find(string.Empty, 2).Count == 2 && module.Kept == 6);

        foreach (var typed in new[] { "invoice", "INVOICE", " invoice ", "image", "mspaint", Secret, "example", "zzz", "newest", "%", "'" })
        {
            var expected = store.Entries.Where(entry => entry.Matches(typed.Trim())).Select(entry => entry.Id).Order();
            check($"\"{(typed == Secret ? "the part of a link that was cleaned off" : typed)}\" finds what the history window finds",
                module.Find(typed, 99).Select(item => item.Key).Order().SequenceEqual(expected));
        }

        check("a cleaned link says that it was", module.Find("example", 9)[0].Subtitle.Contains("tracking removed", StringComparison.Ordinal));

        var item = module.Find(Secret, 9)[0];
        check("an item says nothing about itself by accident", !item.ToString()!.Contains("example", StringComparison.Ordinal) && !item.Key.Contains("example", StringComparison.Ordinal));

        store.Entries.Insert(0, Text("first line\r\n\t" + new string('x', 200_000)));
        var longest = module.Find("first", 1)[0];
        check("a long one is handed over as one short line", longest.Title.Length <= 221 && longest.Title.StartsWith("first line x", StringComparison.Ordinal));
    }

    private static void PuttingBack(Action<string, bool> check)
    {
        var (module, store) = Module();
        var entry = Text(Secret);
        store.Entries.Add(entry);
        var item = module.Find(string.Empty, 9)[0];

        Clear();
        check("pasting puts it back and goes to the window it was given", item.Paste(77) is null
            && Placed is [(var put, false)] && ReferenceEquals(put, entry) && PastedInto is [77]);

        Clear();
        check("copying goes to no window, and says it is done", item.Copy() == "Copied." && Placed.Count == 1 && PastedInto.Count == 0);

        Clear();
        check("with no window to go back to it is copied, and says so",
            item.Paste(IntPtr.Zero)!.StartsWith("Copied.", StringComparison.Ordinal) && Placed.Count == 1 && PastedInto.Count == 0);

        Clear();
        _windowComes = false;
        check("a window that will not come forward is said", item.Paste(77)!.Contains("Ctrl+V", StringComparison.Ordinal));
        _windowComes = true;

        Clear();
        _placeWorks = false;
        check("if the clipboard is taken nothing is pasted", item.Paste(77)!.Contains("could not", StringComparison.Ordinal) && PastedInto.Count == 0);
        _placeWorks = true;

        check("putting one back does not move it or add one", store.Entries.Count == 1);

        Clear();
        store.Clear();
        check("one that was forgotten meanwhile is not put back", item.Paste(77)!.Contains("not in the history", StringComparison.Ordinal) && Placed.Count == 0);

        store.Entries.Add(entry);
        Set(module, "_watcher", null);
        check("nor one from a history that was switched off", item.Paste(77) is not null && item.Copy() != "Copied." && Placed.Count == 0);
    }

    private static void Pictures(Action<string, bool> check)
    {
        var (module, store) = Module();
        Directory.CreateDirectory(ClipboardStore.ImageDirectory);
        byte[] png = [1, 2, 3, 4, 5];
        AtRest.WriteFile(Path.Combine(ClipboardStore.ImageDirectory, "one.dat"), png);
        store.Entries.Add(new ClipboardEntry { Kind = ClipboardEntryKind.Image, ImageFile = "one.dat", CapturedUtc = Ago(1) });
        store.Entries.Add(new ClipboardEntry { Kind = ClipboardEntryKind.Image, ImageFile = "gone.dat", CapturedUtc = Ago(2) });
        store.Entries.Add(Text("text", hoursAgo: 3));

        var items = module.Find(string.Empty, 9);
        check("a picture can be read", items[0].Picture!()!.SequenceEqual(png));
        check("one whose file is gone is none, and no crash", items[1].Picture!() is null);
        check("text has no picture", items[2].Picture is null);

        File.WriteAllBytes(Path.Combine(ClipboardStore.ImageDirectory, "one.dat"), [.. File.ReadAllBytes(Path.Combine(ClipboardStore.ImageDirectory, "one.dat"))[..30], 9, 9]);
        check("a damaged one is none either", items[0].Picture!() is null);
    }

    /// <summary>A copy that is not kept is not there to find. What decides is asked directly.</summary>
    private static void LeftOut(Action<string, bool> check)
    {
        var judge = typeof(ClipboardWatcher).GetMethod("MayBeRecorded", Hidden)!;
        bool Kept(string? format, object? value)
        {
            var data = new DataObject();
            data.SetData(DataFormats.UnicodeText, Secret);
            if (format is not null) data.SetData(format, value!);
            return (bool)judge.Invoke(null, [data])!;
        }

        check("an ordinary copy is kept", Kept(null, null));
        check("one a password manager marked is not", !Kept("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream([0])));
        check("nor one marked to stay out of histories", !Kept("CanIncludeInClipboardHistory", new MemoryStream([0, 0, 0, 0])));

        var written = File.Exists(Log.FilePath) ? File.ReadAllText(Log.FilePath) : string.Empty;
        check("none of it is in the log", !written.Contains(Secret, StringComparison.OrdinalIgnoreCase) && !written.Contains("invoice", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The fullest a history can be, and something that is in none of it, so that every
    /// letter is looked at. The limit is generous, because this is run on busy machines.
    /// </summary>
    private static void Speed(Action<string, bool> check)
    {
        var (module, store) = Module();
        for (var i = 0; i < 200; i++) store.Entries.Add(Text(string.Concat(Enumerable.Repeat($"word{i:000} ", 256 * 1024 / 8))));

        module.Find("nothing like it", 9);
        var times = new List<double>();
        foreach (var typed in new[] { "w0rd", "zebra", "word999", "word0000", "d 1", "ord199 w", "q", "xylophone", "word 1" })
        {
            var started = Stopwatch.GetTimestamp();
            module.Find(typed, 9);
            times.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }

        times.Sort();
        Console.WriteLine($"    the fullest history there can be: {times[times.Count / 2]:n1} ms a search, {times[^1]:n1} at worst");
        check("a full history is searched between two keys", times[times.Count / 2] < 100);
    }

    // ---- helpers ----

    /// <summary>A module that thinks it is running. Its watcher was never started, so it watches nothing.</summary>
    private static (ClipboardModule Module, ClipboardStore Store) Module(bool on = true)
    {
        var module = new ClipboardModule();
        var options = new ClipboardOptions();
        var store = new ClipboardStore(options);
        Set(module, "_store", store);
        if (on) Set(module, "_watcher", new ClipboardWatcher(options, store));
        return (module, store);
    }

    private static void Set(ClipboardModule module, string field, object? value) =>
        typeof(ClipboardModule).GetField(field, Hidden)!.SetValue(module, value);

    private static ClipboardEntry Text(string text, int hoursAgo = 1, bool pinned = false) =>
        new() { Text = text, CapturedUtc = Ago(hoursAgo), IsPinned = pinned, SourceApp = "notepad" };

    private static DateTimeOffset Ago(int hours) => DateTimeOffset.UtcNow.AddHours(-hours);

    private static void Clear()
    {
        Placed.Clear();
        PastedInto.Clear();
    }
}
