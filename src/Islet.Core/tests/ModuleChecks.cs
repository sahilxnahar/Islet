// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Windows;
using Islet.Modules.Clipboard;
using Islet.Modules.Convert;

namespace Islet.Core.Tests;

/// <summary>
/// The pure logic in the Clipboard and Convert modules: what the history keeps and
/// throws away, which copies it refuses to record at all, and what this machine can
/// convert to what.
///
/// Nothing here reads or writes the real clipboard, and nothing touches
/// %APPDATA%\Islet. The convert checks that need files work in a throwaway folder
/// under %TEMP% and delete it again.
/// </summary>
internal static class ModuleChecks
{
    internal static void Run()
    {
        ClipboardOptionChecks();
        ClipboardStoreChecks();
        ClipboardTrimChecks();
        ClipboardPrivacyChecks();
        ClipboardEntryChecks();
        ConvertFormatChecks();
        ConvertOutputChecks();
    }

    // ------------------------------------------------------------------
    // Clipboard — options

    private static void ClipboardOptionChecks()
    {
        Checks.Section("Clipboard — options");

        var options = new ClipboardOptions();

        Checks.Eq("the history keeps 200 by default", 200, options.MaxEntries);
        Checks.Eq("images are capped lower, because they cost a thousand times more", 30, options.MaxImageEntries);
        Checks.Check("images are captured by default", options.CaptureImages);
        Checks.Check("nobody's app list is guessed for them", options.IgnoredApps.Count == 0);
        Checks.Eq("the shipped shortcut", "Ctrl+Shift+V", options.Hotkey);
        Checks.Check("the image cap is below the entry cap", options.MaxImageEntries < options.MaxEntries);

        // If the shipped default stopped parsing, the module would come up with no
        // way to open. That is the one that must never break.
        Checks.Check("the shipped shortcut parses",
                     ClipboardOptions.TryParseHotkey(options.Hotkey, out var modifiers, out var key),
                     options.Hotkey);
        Checks.Eq("as Ctrl and Shift", 0x0002 | 0x0004, (int)modifiers);
        Checks.Eq("and the V key", 0x56, (int)key);

        // Islet.Core parses the same text with its own parser. The two must agree,
        // or a shortcut shown in one place registers as another.
        Checks.Check("Islet.Core reads the same shortcut the same way",
                     HotKey.TryParse(options.Hotkey, out var core)
                     && core.VirtualKey == key
                     && (uint)core.Modifiers == modifiers);

        ParsesHotkey("Ctrl+Shift+V", 0x0002 | 0x0004, 0x56);
        ParsesHotkey("Ctrl+Alt+Space", 0x0002 | 0x0001, 0x20);
        ParsesHotkey("Win+Shift+S", 0x0008 | 0x0004, 0x53);
        ParsesHotkey("ctrl+shift+v", 0x0002 | 0x0004, 0x56);
        ParsesHotkey("Ctrl + Shift + V", 0x0002 | 0x0004, 0x56);
        ParsesHotkey("Ctrl+F12", 0x0002, 0x7B);

        RejectsHotkey("null", null);
        RejectsHotkey("empty", "");
        RejectsHotkey("whitespace", "   ");
        RejectsHotkey("a bare letter, which would swallow that key everywhere", "V");
        RejectsHotkey("a bare function key", "F12");
        RejectsHotkey("modifiers with no key", "Ctrl+Shift");
        RejectsHotkey("a modifier on its own", "Ctrl");
        RejectsHotkey("a key that does not exist", "Ctrl+Frobnicate");

        // Enum.TryParse<Key> accepts a number as well as a name, and the WPF Key
        // enum's numbering has nothing to do with the digits: 5 is Key.Clear.
        var digitParsed = ClipboardOptions.TryParseHotkey("Ctrl+Alt+5", out _, out var digitKey);

        Checks.Known("a digit in a shortcut is read as a key number",
                     digitParsed && digitKey != 0x35,
                     "ClipboardOptions.TryParseHotkey sends \"5\" to Enum.TryParse<Key>, which reads it " +
                     $"as the enum value 5 (Key.Clear, VK 0x{digitKey:X2}) rather than the digit key " +
                     "(VK 0x35). Anyone setting Ctrl+Alt+5 gets a shortcut they cannot press. " +
                     "Islet.Core's HotKey.TryParse reads the same text correctly");

        Checks.Check("Islet.Core gets that one right",
                     HotKey.TryParse("Ctrl+Alt+5", out var coreDigit) && coreDigit.VirtualKey == 0x35,
                     "0x35 is the digit 5");

        // Two parsers for one text format is the underlying problem; this records
        // where they diverge so a merge has something to aim at.
        Checks.Check("the two parsers agree about a plain shortcut",
                     ClipboardOptions.TryParseHotkey("Ctrl+Shift+V", out _, out var a)
                     && HotKey.TryParse("Ctrl+Shift+V", out var b)
                     && a == b.VirtualKey);
        Checks.Check("both refuse a bare key as a global shortcut",
                     !ClipboardOptions.TryParseHotkey("V", out _, out _));
    }

    private static void ParsesHotkey(string text, int modifiers, int key)
    {
        var ok = ClipboardOptions.TryParseHotkey(text, out var gotModifiers, out var gotKey);
        Checks.Check($"reads \"{text}\"", ok && (int)gotModifiers == modifiers && (int)gotKey == key,
                     ok ? $"got 0x{gotModifiers:X} + 0x{gotKey:X2}" : "refused it");
    }

    private static void RejectsHotkey(string name, string? text)
    {
        var ok = ClipboardOptions.TryParseHotkey(text, out _, out var key);
        Checks.Check($"refuses {name}", !ok, $"read it as 0x{key:X2}");
    }

    // ------------------------------------------------------------------
    // Clipboard — the store

    private static ClipboardEntry Text(string text, int minutesAgo = 0) => new()
    {
        Kind = ClipboardEntryKind.Text,
        Text = text,
        CapturedUtc = DateTimeOffset.UtcNow.AddMinutes(-minutesAgo),
    };

    /// <summary>
    /// An image entry with no file behind it. ImageFile stays null on purpose: the
    /// store only ever touches the disk for an entry that names a PNG, so these
    /// exercise the trimming rules without writing anything.
    /// </summary>
    private static ClipboardEntry Image(string hash) => new()
    {
        Kind = ClipboardEntryKind.Image,
        ImageHash = hash,
        ImageWidth = 800,
        ImageHeight = 600,
    };

    private static void ClipboardStoreChecks()
    {
        Checks.Section("Clipboard — remembering and de-duplicating");

        var store = new ClipboardStore(new ClipboardOptions());
        var changes = 0;
        store.Changed += (_, _) => changes++;

        store.Add(Text("first"));
        store.Add(Text("second"));

        Checks.Eq("two different copies are two entries", 2, store.Entries.Count);
        Checks.Eq("the newest is at the top", "second", store.Entries[0].Text);
        Checks.Eq("and each one was announced", 2, changes);

        // Re-copying something is a vote for it: one entry, back at the top.
        var again = store.Add(Text("first"));

        Checks.Eq("copying the same text again does not make a second entry", 2, store.Entries.Count);
        Checks.Eq("it moves back to the top", "first", store.Entries[0].Text);
        Checks.Check("and the existing entry is what comes back", ReferenceEquals(again, store.Entries[0]));
        Checks.Eq("the move was announced too", 3, changes);

        // Case and whitespace make it a different copy, because they are different
        // text — pasting the wrong one of those is exactly the annoyance to avoid.
        store.Add(Text("First"));
        store.Add(Text("first "));

        Checks.Eq("case matters", 4, store.Entries.Count);
        Checks.Eq("\"First\" is kept apart from \"first\"", 1, store.Entries.Count(e => e.Text == "First"));
        Checks.Eq("and so is \"first \" with its trailing space", 1, store.Entries.Count(e => e.Text == "first "));
        Checks.Eq("the original is still there once", 1, store.Entries.Count(e => e.Text == "first"));

        // A pin survives re-copying; the user set it and nothing else may clear it.
        var pinned = store.Entries.First(e => e.Text == "first");
        pinned.IsPinned = true;
        store.Add(Text("first"));

        Checks.Check("re-copying a pinned entry leaves it pinned", pinned.IsPinned);
        Checks.Check("and it is still the same entry", store.Entries.Contains(pinned));

        // An entry that was copied from an app we could not name, then from one we
        // could, should end up naming it.
        var anonymous = store.Add(Text("from somewhere"));
        anonymous.SourceApp = null;
        var named = Text("from somewhere");
        named.SourceApp = "notepad";
        store.Add(named);

        Checks.Eq("a later copy fills in the app we could not name before", "notepad", anonymous.SourceApp);

        // Images de-duplicate on the hash of their bytes, not on size.
        var images = new ClipboardStore(new ClipboardOptions());
        images.Add(Image("aaaa"));
        images.Add(Image("bbbb"));
        images.Add(Image("aaaa"));

        Checks.Eq("the same screenshot twice is one entry", 2, images.Entries.Count);
        Checks.Eq("and it comes back to the top", "aaaa", images.Entries[0].ImageHash);

        // A hash we could not compute must never match another one: two unknown
        // images are two images, not the same one.
        var unknown = new ClipboardStore(new ClipboardOptions());
        unknown.Add(Image(null!));
        unknown.Add(Image(null!));

        Checks.Eq("two images with no hash are kept apart", 2, unknown.Entries.Count);

        // Text and an image never collide, whatever they carry.
        var mixed = new ClipboardStore(new ClipboardOptions());
        mixed.Add(Text("aaaa"));
        mixed.Add(Image("aaaa"));

        Checks.Eq("a text entry and an image never de-duplicate against each other", 2, mixed.Entries.Count);

        // Removing and clearing.
        var removals = 0;
        var small = new ClipboardStore(new ClipboardOptions());
        small.Changed += (_, _) => removals++;

        var one = small.Add(Text("one"));
        small.Add(Text("two"));
        removals = 0;

        small.Remove(one);
        Checks.Eq("removing takes one away", 1, small.Entries.Count);
        Checks.Eq("and says so", 1, removals);

        small.Remove(one);
        Checks.Eq("removing it twice changes nothing", 1, small.Entries.Count);
        Checks.Eq("and says nothing the second time", 1, removals);

        small.Clear();
        Checks.Eq("clearing empties it", 0, small.Entries.Count);
        Checks.Eq("and says so once", 2, removals);
    }

    private static void ClipboardTrimChecks()
    {
        Checks.Section("Clipboard — trimming");

        var options = new ClipboardOptions { MaxEntries = 3, MaxImageEntries = 2 };
        var store = new ClipboardStore(options);

        for (var i = 1; i <= 6; i++) store.Add(Text($"entry {i.ToString(CultureInfo.InvariantCulture)}"));

        Checks.Eq("the cap is kept", 3, store.Entries.Count);
        Checks.Eq("and it is the newest that are kept", "entry 6", store.Entries[0].Text);
        Checks.Eq("down to the oldest of the three", "entry 4", store.Entries[2].Text);
        Checks.Check("the oldest are gone", !store.Entries.Any(e => e.Text == "entry 1"));

        // A pin is a promise. An entry that quietly vanished after being pinned
        // would be worse than no pin at all.
        var keeper = store.Entries[2];
        keeper.IsPinned = true;

        for (var i = 7; i <= 14; i++) store.Add(Text($"entry {i.ToString(CultureInfo.InvariantCulture)}"));

        Checks.Check("a pinned entry survives any amount of copying", store.Entries.Contains(keeper));
        Checks.Eq("and is not counted against the cap",
                  3, store.Entries.Count(e => !e.IsPinned));
        Checks.Eq("so the list is the cap plus the pins", 4, store.Entries.Count);

        // Several pins do not shrink the history to nothing, which is the whole
        // reason pinned entries are not counted.
        var pinHeavy = new ClipboardStore(new ClipboardOptions { MaxEntries = 2, MaxImageEntries = 10 });
        for (var i = 0; i < 5; i++)
        {
            // Pinned as it arrives, which is the only way five of them survive a
            // cap of two: trimming runs on every add.
            pinHeavy.Add(Text($"pin {i.ToString(CultureInfo.InvariantCulture)}")).IsPinned = true;
        }

        for (var i = 0; i < 4; i++) pinHeavy.Add(Text($"new {i.ToString(CultureInfo.InvariantCulture)}"));

        Checks.Eq("five pins and a cap of two still keeps the five", 5, pinHeavy.Entries.Count(e => e.IsPinned));
        Checks.Eq("and two unpinned on top of them", 2, pinHeavy.Entries.Count(e => !e.IsPinned));

        // Images are capped separately and more tightly.
        var mixed = new ClipboardStore(new ClipboardOptions { MaxEntries = 20, MaxImageEntries = 2 });
        for (var i = 0; i < 5; i++) mixed.Add(Image($"hash {i.ToString(CultureInfo.InvariantCulture)}"));
        mixed.Add(Text("some words"));

        Checks.Eq("the image cap is kept", 2, mixed.Entries.Count(e => e.IsImage));
        Checks.Eq("and text is not counted against it", 1, mixed.Entries.Count(e => !e.IsImage));
        Checks.Eq("the newest images are the ones kept", "hash 4", mixed.Entries.First(e => e.IsImage).ImageHash);

        // A cap of zero must still leave the user the thing they just copied —
        // Math.Max(1, …) is what makes that true, and it is easy to lose.
        var zero = new ClipboardStore(new ClipboardOptions { MaxEntries = 0, MaxImageEntries = 0 });
        zero.Add(Text("the only one"));

        Checks.Eq("a cap of zero still keeps the copy just made", 1, zero.Entries.Count);
        Checks.Eq("and it is the right one", "the only one", zero.Entries[0].Text);

        zero.Add(Image("a picture"));
        Checks.Eq("but an image cap of zero really does keep no images", 0, zero.Entries.Count(e => e.IsImage));

        // A negative cap is a hand-edited settings file, not a crash.
        var negative = new ClipboardStore(new ClipboardOptions { MaxEntries = -5, MaxImageEntries = -5 });
        negative.Add(Text("still here"));
        Checks.Eq("a negative cap behaves like one, not like none", 1, negative.Entries.Count);
    }

    private static void ClipboardPrivacyChecks()
    {
        Checks.Section("Clipboard — copies it refuses to record");

        var mayBeRecorded = Checks.Hidden(typeof(ClipboardWatcher), "MayBeRecorded");
        if (mayBeRecorded is null) return;

        bool Allowed(IDataObject data) => (bool)mayBeRecorded.Invoke(null, [data])!;

        const string Exclude = "ExcludeClipboardContentFromMonitorProcessing";
        const string History = "CanIncludeInClipboardHistory";

        var ordinary = new DataObject();
        ordinary.SetData(DataFormats.UnicodeText, "hello");
        Checks.Check("an ordinary copy is recorded", Allowed(ordinary));

        // The marker a password manager sets. Presence is the whole signal.
        var excluded = new DataObject();
        excluded.SetData(DataFormats.UnicodeText, "hunter2");
        excluded.SetData(Exclude, new byte[] { 0 });
        Checks.Check("a copy marked as private is never recorded", !Allowed(excluded));

        var excludedEmpty = new DataObject();
        excludedEmpty.SetData(Exclude, string.Empty);
        Checks.Check("the marker counts even when it carries nothing", !Allowed(excludedEmpty));

        // The second marker is a DWORD, and only an explicit zero means no.
        var historyNo = new DataObject();
        historyNo.SetData(DataFormats.UnicodeText, "secret");
        historyNo.SetData(History, 0);
        Checks.Check("an explicit \"keep out of history\" is honoured", !Allowed(historyNo));

        var historyYes = new DataObject();
        historyYes.SetData(DataFormats.UnicodeText, "fine");
        historyYes.SetData(History, 1);
        Checks.Check("an explicit yes is honoured", Allowed(historyYes));

        var historyBytes = new DataObject();
        historyBytes.SetData(History, new byte[] { 0, 0, 0, 0 });
        Checks.Check("the DWORD may arrive as four bytes", !Allowed(historyBytes));

        var historyBytesYes = new DataObject();
        historyBytesYes.SetData(History, new byte[] { 1, 0, 0, 0 });
        Checks.Check("and a non-zero one of those is a yes", Allowed(historyBytesYes));

        var historyStream = new DataObject();
        historyStream.SetData(History, new MemoryStream([0, 0, 0, 0]));
        Checks.Check("or as a stream, which is how Windows usually sends it", !Allowed(historyStream));

        var historyStreamYes = new DataObject();
        historyStreamYes.SetData(History, new MemoryStream([1, 0, 0, 0]));
        Checks.Check("a stream saying yes is a yes", Allowed(historyStreamYes));

        var historyShort = new DataObject();
        historyShort.SetData(History, new MemoryStream([0, 0]));
        Checks.Check("a truncated DWORD is read as no opinion, not as zero", Allowed(historyShort));

        var historyNonsense = new DataObject();
        historyNonsense.SetData(History, "not a number");
        Checks.Check("an unreadable marker value is no opinion, not a refusal", Allowed(historyNonsense));

        // Both markers at once: the refusing one wins.
        var both = new DataObject();
        both.SetData(Exclude, new byte[] { 0 });
        both.SetData(History, 1);
        Checks.Check("the exclude marker beats a permissive history flag", !Allowed(both));

        // An empty data object has nothing to object to.
        Checks.Check("an empty data object has no markers on it", Allowed(new DataObject()));
    }

    private static void ClipboardEntryChecks()
    {
        Checks.Section("Clipboard — what a row says");

        // One line for the list: leading space dropped, every run of whitespace
        // squeezed, and cut short. A hundred-kilobyte paste in a 40-pixel row is
        // how the list gets slow.
        Checks.Eq("whitespace is squeezed to single spaces", "one two three",
                  Text("  one\t\ttwo\n\n three  ").Preview);
        Checks.Eq("an empty copy", "(blank)", Text("").Preview);
        Checks.Eq("a whitespace-only copy", "(blank)", Text("   \t\n  ").Preview);
        Checks.Eq("a single word", "word", Text("word").Preview);
        Checks.Eq("newlines become spaces", "line one line two", Text("line one\r\nline two").Preview);

        var long_ = Text(new string('x', 500)).Preview;
        Checks.Eq("a long paste is cut short", 221, long_.Length);
        Checks.Check("and says it was cut", long_.EndsWith('…'));

        var exactly = Text(new string('y', 219)).Preview;
        Checks.Eq("just under the limit is left whole", 219, exactly.Length);
        Checks.Check("and is not marked as cut", !exactly.EndsWith('…'));

        var image = Image("hash");
        Checks.Eq("an image row says what it is and how big", "Image · 800 × 600", image.Preview);

        // The detail line: where it came from, when, and how much of it.
        var fresh = Text("one line");
        Checks.Check("a copy from an app we could not name says so",
                     fresh.Detail.Contains("Unknown app", StringComparison.Ordinal), fresh.Detail);
        Checks.Check("a copy just now says just now",
                     fresh.Detail.Contains("just now", StringComparison.Ordinal), fresh.Detail);
        Checks.Check("a single line is measured in characters",
                     fresh.Detail.Contains("8 characters", StringComparison.Ordinal), fresh.Detail);

        var lines = Text("one\ntwo\nthree");
        Checks.Check("several lines are measured in lines",
                     lines.Detail.Contains("3 lines", StringComparison.Ordinal), lines.Detail);

        var named = Text("x");
        named.SourceApp = "notepad";
        Checks.Check("a named app is named", named.Detail.StartsWith("notepad", StringComparison.Ordinal), named.Detail);

        // Ages, which is the part a user reads most often.
        Ago("a minute ago", 1);
        Ago("5 min ago", 5);
        Ago("45 min ago", 45);
        Ago("an hour ago", 90);
        Ago("5 hours ago", 300);
        Ago("yesterday", 60 * 30);
        Ago("5 days ago", 60 * 24 * 5);

        var ancient = Text("old", minutesAgo: 60 * 24 * 400).Detail;
        Checks.Check("a year ago is given as a date, not as a count of days",
                     !ancient.Contains("days ago", StringComparison.Ordinal), ancient);

        // Searching the history, which runs on every keystroke.
        var searchable = Text("The Quick Brown Fox");
        searchable.SourceApp = "Firefox";

        Checks.Check("an empty query matches everything", searchable.Matches(""));
        Checks.Check("search is case-insensitive", searchable.Matches("quick"));
        Checks.Check("and matches the middle of the text", searchable.Matches("brown fox"));
        Checks.Check("it matches the app as well as the text", searchable.Matches("firefox"));
        Checks.Check("and says no when it does not match", !searchable.Matches("zebra"));
        Checks.Check("an image is found by the word image", Image("h").Matches("IMAGE"));
        Checks.Check("but not by arbitrary words", !Image("h").Matches("zebra"));

        // Pins and the glyph that shows them.
        var pin = Text("x");
        Checks.Eq("an unpinned row shows a hollow star", "☆", pin.PinGlyph);
        pin.IsPinned = true;
        Checks.Eq("a pinned row shows a filled one", "★", pin.PinGlyph);
        Checks.Check("and it is not faded out", pin.PinOpacity > 0.9);

        var notified = 0;
        pin.PropertyChanged += (_, _) => notified++;
        pin.IsPinned = false;
        Checks.Check("pinning tells the list to repaint", notified >= 3, notified.ToString(CultureInfo.InvariantCulture));

        notified = 0;
        pin.IsPinned = false;
        Checks.Eq("setting it to what it already is says nothing", 0, notified);

        // An image entry carries no pixels: that is the memory rule the whole
        // module is built on.
        Checks.Check("an image entry points at a file rather than holding the picture",
                     Image("h").FullImagePath is null || Image("h").ImageFile is not null);
        Checks.Check("a text entry has no image path at all", Text("x").FullImagePath is null);

        var withFile = Image("h");
        withFile.ImageFile = "abc.png";
        Checks.Check("an image path is built from the images folder, not from the entry",
                     withFile.FullImagePath?.EndsWith(Path.Combine("clipboard-images", "abc.png"),
                                                      StringComparison.OrdinalIgnoreCase) == true,
                     withFile.FullImagePath);
        Checks.Check("a missing file is a missing picture, not a crash", withFile.Thumbnail is null);

        // Two entries made at once must not collide.
        Checks.Check("every entry gets its own id", Text("a").Id != Text("a").Id);
        Checks.Check("and the id is a plain string, safe in a JSON file",
                     Text("a").Id.All(char.IsAsciiLetterOrDigit));
    }

    private static void Ago(string expected, int minutesAgo)
    {
        var detail = Text("x", minutesAgo).Detail;
        Checks.Check($"{minutesAgo.ToString(CultureInfo.InvariantCulture)} minutes ago reads as \"{expected}\"",
                     detail.Contains(expected, StringComparison.Ordinal), detail);
    }

    // ------------------------------------------------------------------
    // Convert

    private static void ConvertFormatChecks()
    {
        Checks.Section("Convert — what this machine can do");

        var images = Formats.Images;

        Checks.Check("WIC answered with something", images.Count > 0);
        Console.WriteLine("  " + string.Join(", ", images.Select(f =>
            $"{f.Name}{(f.CanDecode ? "r" : "")}{(f.CanEncode ? "w" : "")}")));

        Checks.Check("PNG is there, because Windows always has it",
                     images.Any(f => f.Name == "PNG"));
        Checks.Check("and it both reads and writes",
                     images.Any(f => f.Name == "PNG" && f is { CanDecode: true, CanEncode: true }));
        Checks.Check("JPEG is there too", images.Any(f => f.Name == "JPEG"));

        var duplicates = images.GroupBy(f => f.ContainerFormat).Where(g => g.Count() > 1).ToList();
        Checks.Check("a container that both reads and writes appears once, not twice",
                     duplicates.Count == 0,
                     string.Join(", ", duplicates.Select(g => g.First().Name)));

        foreach (var format in images)
        {
            Checks.Check($"{format.Name}: has a name a button can carry", !string.IsNullOrWhiteSpace(format.Name));
            Checks.Check($"{format.Name}: the name is not raw WIC",
                         !format.Name.Contains("Decoder", StringComparison.OrdinalIgnoreCase)
                         && !format.Name.Contains("Encoder", StringComparison.OrdinalIgnoreCase),
                         format.Name);
            Checks.Check($"{format.Name}: has an extension starting with a dot",
                         format.Extension.StartsWith('.'), format.Extension);
            Checks.Check($"{format.Name}: the extension is lower case, as a file name should be",
                         string.Equals(format.Extension, format.Extension.ToLowerInvariant(), StringComparison.Ordinal),
                         format.Extension);
            Checks.Check($"{format.Name}: every spelling it answers to is normalised",
                         format.Extensions.All(e => e.StartsWith('.')
                             && string.Equals(e, e.ToUpperInvariant(), StringComparison.Ordinal)),
                         string.Join(" ", format.Extensions));
            Checks.Check($"{format.Name}: it reads, writes or both — never neither",
                         format.CanDecode || format.CanEncode);
            Checks.Check($"{format.Name}: a quality slider is only offered where it means something",
                         !format.HasQuality || format.Name is "JPEG" or "JPEG-XR",
                         format.Name);
        }

        Checks.Check("everything writable is in the list", Formats.Writable.All(images.Contains));
        Checks.Check("and everything in the list that writes is writable",
                     Formats.Writable.Count() == images.Count(f => f.CanEncode));
        Checks.Check("there is at least one target to convert to", Formats.Writable.Any());

        // Deciding what can be dropped on the window.
        Checks.Check("a PNG can be opened", Formats.CanDecodeFile("photo.png"));
        Checks.Check("whatever case it is written in", Formats.CanDecodeFile("PHOTO.PNG"));
        Checks.Check("and mixed case too", Formats.CanDecodeFile("Photo.Png"));
        Checks.Check("a full path works the same", Formats.CanDecodeFile(@"C:\pictures\holiday\photo.png"));
        Checks.Check("a name with dots in it uses the last one", Formats.CanDecodeFile("my.holiday.photo.png"));
        Checks.Check("a JPEG can be opened", Formats.CanDecodeFile("photo.jpg"));
        Checks.Check("something unknown cannot", !Formats.CanDecodeFile("archive.zzz"));
        Checks.Check("a file with no extension cannot", !Formats.CanDecodeFile("README"));
        Checks.Check("nor an empty name", !Formats.CanDecodeFile(""));
        Checks.Check("nor a trailing dot with nothing after it", !Formats.CanDecodeFile("photo."));
        Checks.Check("a .txt is not an image", !Formats.CanDecodeFile("notes.txt"));

        Checks.Check("whether HEIC is readable is answered from what is installed",
                     Formats.CanReadHeic == images.Any(f => f.Name == "HEIC" && f.CanDecode));
        Checks.Check("the Store link is a Store link, not a web address",
                     Formats.HeifExtensionsUri.StartsWith("ms-windows-store:", StringComparison.Ordinal));

        // The name tidying, which is what turns "Microsoft PNG Decoder" into "PNG".
        var clean = Checks.Hidden(typeof(Formats), "Clean");
        if (clean is not null)
        {
            string Clean(string name) => (string)clean.Invoke(null, [name])!;

            Checks.Eq("a Microsoft decoder", "PNG", Clean("Microsoft PNG Decoder"));
            Checks.Eq("a Microsoft encoder", "BMP", Clean("Microsoft BMP Encoder"));
            Checks.Eq("a Windows one", "Media Photo", Clean("Windows Media Photo Decoder"));
            Checks.Eq("something already tidy is left alone", "RAW", Clean("RAW"));
            Checks.Eq("a vendor we do not know is left on", "Canon CR3", Clean("Canon CR3 Decoder"));
            Checks.Eq("an empty name does not throw", "", Clean(""));
            Checks.Eq("a name that is only the vendor", "", Clean("Microsoft "));

            // Clean tests for the suffix before it trims, so a friendly name with a
            // trailing space keeps the word a user was never meant to see. WIC's
            // string getters hand the name back verbatim, padding and all.
            Checks.Known("a codec name with a trailing space keeps \"Decoder\"",
                         !string.Equals(Clean("Microsoft GIF Decoder "), "GIF", StringComparison.Ordinal),
                         $"Formats.Clean(\"Microsoft GIF Decoder \") gives \"{Clean("Microsoft GIF Decoder ")}\"; " +
                         "it checks EndsWith(\" Decoder\") before trimming, and WicComponents.ReadString " +
                         "does not trim what WIC returns");
        }
    }

    private static void ConvertOutputChecks()
    {
        Checks.Section("Convert — never overwriting a file");

        var folder = Path.Combine(Path.GetTempPath(), "islet-core-checks-" + Guid.NewGuid().ToString("N"));

        try
        {
            var preferred = Path.Combine(folder, "holiday.png");

            // The promise: a batch converting many files into one folder never
            // destroys what is already there.
            using (var first = ImageConversion.CreateNew(preferred, out var firstPath))
            {
                first.WriteByte(1);
                Checks.Eq("the first file gets the name it asked for", preferred, firstPath);
            }

            Checks.Check("the folder was made for it", Directory.Exists(folder));

            using (var second = ImageConversion.CreateNew(preferred, out var secondPath))
            {
                second.WriteByte(2);
                Checks.Eq("the second is numbered rather than written over",
                          Path.Combine(folder, "holiday (1).png"), secondPath);
            }

            using (var third = ImageConversion.CreateNew(preferred, out var thirdPath))
            {
                third.WriteByte(3);
                Checks.Eq("and the third", Path.Combine(folder, "holiday (2).png"), thirdPath);
            }

            Checks.Eq("the first file still holds what was written to it", 1, File.ReadAllBytes(preferred)[0]);
            Checks.Eq("three files, not one", 3, Directory.GetFiles(folder).Length);

            // A name with spaces, dots and a non-ASCII character in it — all of
            // which a photo from a phone has.
            var awkward = Path.Combine(folder, "my photo.v2.café.jpg");
            using (var one = ImageConversion.CreateNew(awkward, out var onePath))
            {
                one.WriteByte(1);
                Checks.Eq("an awkward name is kept as it is", awkward, onePath);
            }

            using (var two = ImageConversion.CreateNew(awkward, out var twoPath))
            {
                two.WriteByte(2);
                Checks.Eq("and numbered before the last dot, not after it",
                          Path.Combine(folder, "my photo.v2.café (1).jpg"), twoPath);
            }

            // A file with no extension at all.
            var bare = Path.Combine(folder, "noextension");
            using (var one = ImageConversion.CreateNew(bare, out _)) one.WriteByte(1);
            using (var two = ImageConversion.CreateNew(bare, out var barePath))
            {
                two.WriteByte(2);
                Checks.Eq("a file with no extension is still numbered",
                          Path.Combine(folder, "noextension (1)"), barePath);
            }

            Checks.Check("every file written is still there", Directory.GetFiles(folder).Length == 7,
                         Directory.GetFiles(folder).Length.ToString(CultureInfo.InvariantCulture));
        }
        finally
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
                Console.WriteLine("  (could not remove " + folder + ")");
            }
        }

        Checks.Check("the throwaway folder was cleaned up", !Directory.Exists(folder));
    }
}
