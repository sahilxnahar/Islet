// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Planner.Tests;

internal static partial class Checks
{
    /// <summary>A note that is only written down as one.</summary>
    private sealed class PretendNote : INoteWindow
    {
        internal Note? Note;
        internal ScreenRect Where;
        internal int Moves, Entered;
        internal bool Closed;

        public void Show(Note note) => Note = note;

        public void MoveTo(ScreenRect where) => (Where, Moves) = (where, Moves + 1);

        public void Enter() => Entered++;

        public void Close() => Closed = true;
    }

    private static ScreenInfo Screen(string id, int left, int top, int width, int height, double scale = 1, bool primary = false) => new()
    {
        Id = id, DeviceName = id, Number = 1, IsPrimary = primary, Scale = scale,
        Bounds = new ScreenRect(left, top, left + width, top + height),
        WorkArea = new ScreenRect(left, top, left + width, top + height - (int)(48 * scale)),
    };

    private static void NoteChecks()
    {
        var disk = "";
        var saves = 0;
        var works = true;
        var windows = new Dictionary<Guid, PretendNote>();
        List<ScreenInfo> screens = [Screen("laptop", 0, 0, 1920, 1080, 1.25, primary: true), Screen("desk", 1920, -200, 2560, 1440)];
        NotesKeeper Open(NoteBook? book = null, bool shown = true)
        {
            windows.Clear();
            return new NotesKeeper(book ?? new NoteBook(), shown, b =>
            {
                saves++;
                if (works) disk = NotesFile.ToJson(b);
                return works;
            }, (_, n) => windows[n.Id] = new PretendNote(), () => screens);
        }

        var notes = Open();
        Check("with no notes there is no window", notes.OnDesktop == 0 && saves == 0);
        var one = notes.New()!;
        var two = notes.New(NoteColour.Blue)!;
        Check("a new one is on the desktop with the keyboard in it", notes.OnDesktop == 2 && windows[two.Id] is { Entered: 1, Note.Colour: NoteColour.Blue });
        Check("and not wholly over the one before", windows[one.Id].Where != windows[two.Id].Where && windows[two.Id].Where.FitsInside(screens[0].WorkArea), $"{windows[one.Id].Where} {windows[two.Id].Where}");

        // Saving.
        saves = 0;
        foreach (var typed in new[] { "s", "sh", "shop", "shopping" }) notes.Write(one.Id, typed);
        Check("typing does not save at every key", saves == 0 && notes.IsUnsaved);
        Pump(1.4);
        Check("a second after the last key it is saved, once", saves == 1 && !notes.IsUnsaved && disk.Contains("shopping", StringComparison.Ordinal), $"{saves}");
        notes.Write(one.Id, "shopping: milk");
        notes.Flush();
        Check("and at once when the note is left", saves == 2 && disk.Contains("milk", StringComparison.Ordinal));
        notes.Flush();
        Check("leaving it again saves nothing", saves == 2);

        // Moving.
        notes.Moved(one.Id, new ScreenRect(2000, 100, 2400, 400), screens[1]);
        var place = notes.Find(one.Id)!.Place;
        Check("where it is let go is written down, from the corner of its monitor", place == new NotePlace("desk", 80, 300, 400, 300), $"{place}");
        notes.SetOnTop(one.Id, true);
        notes.Paint(one.Id, NoteColour.Pink);
        Check("its colour and being on top are as well", windows[one.Id].Note is { OnTop: true, Colour: NoteColour.Pink });

        // A restart.
        notes.Write(two.Id, "typed just before closing");
        notes.Dispose();
        Check("closing Islet closes the windows and saves what was just typed", windows.Values.All(w => w.Closed) && disk.Contains("just before", StringComparison.Ordinal));
        notes = Open(NotesFile.Parse(disk));
        Check("after a restart it is where it was", windows[one.Id].Where == new ScreenRect(2000, 100, 2400, 400) && windows[one.Id].Note is { Text: "shopping: milk", OnTop: true }, $"{windows[one.Id].Where}");
        Check("and does not take the keyboard", windows.Values.All(w => w.Entered == 0));

        // The monitor goes.
        saves = 0;
        var desk = screens[1];
        screens.RemoveAt(1);
        notes.PlaceAll();
        Check("without its monitor it is on the main one, all of it", windows[one.Id].Where.FitsInside(screens[0].WorkArea), $"{windows[one.Id].Where}");
        Check("and the place it was given is not forgotten", saves == 0 && notes.Find(one.Id)!.Place == place);
        notes.Dispose();
        notes = Open(NotesFile.Parse(disk));
        Check("nor by a restart without it", windows[one.Id].Where.FitsInside(screens[0].WorkArea) && notes.Find(one.Id)!.Place == place);
        screens.Add(desk);
        notes.PlaceAll();
        Check("back again, the note goes back", windows[one.Id].Where == new ScreenRect(2000, 100, 2400, 400));
        var all = screens.ToArray();
        screens.Clear();
        var moves = windows[one.Id].Moves;
        notes.PlaceAll();
        Check("with no monitor at all for a moment, nothing is moved", windows[one.Id].Moves == moves);
        screens.AddRange(all);

        // Away, deleted, back.
        notes.PutAway(one.Id);
        Check("put away it is off the desktop and still a note", !windows.TryGetValue(one.Id, out var w1) || w1.Closed);
        Check("  and on the page", notes.Find(one.Id) is { Away: true, Place: not null });
        notes.GoTo(one.Id);
        Check("put back it is where it was, with the keyboard in it", windows[one.Id] is { Closed: false, Entered: 1 } back && back.Where == new ScreenRect(2000, 100, 2400, 400));
        notes.Delete(one.Id);
        Check("deleted it is gone, from the disk too", notes.Find(one.Id) is null && !disk.Contains("shopping", StringComparison.Ordinal) && notes.CanUndo);
        notes.Undo();
        Check("and can be brought back as it was", notes.Book.Notes[0] is { Text: "shopping: milk", OnTop: true } && windows[one.Id].Where == new ScreenRect(2000, 100, 2400, 400) && !notes.CanUndo);

        var empty = notes.New()!;
        notes.PutAway(empty.Id);
        Check("an empty one that is closed is not kept", notes.Find(empty.Id) is null);
        notes.Delete(notes.New()!.Id);
        Check("nor is one that is deleted there to be brought back", !notes.CanUndo);

        notes.Show(false);
        Check("all of them hidden, there is no window", notes.OnDesktop == 0 && windows.Values.All(w => w.Closed));
        notes.Undo();
        notes.Show(true);
        Check("and shown again, all are there", notes.OnDesktop == 2);

        works = false;
        notes.Write(two.Id, "x");
        notes.Flush();
        Check("a save that fails is known", notes.SaveFailed);
        works = true;
        notes.Write(two.Id, "xy");
        notes.Flush();
        Check("until one works", !notes.SaveFailed);

        while (notes.New() is not null)
        {
        }

        Check($"{NoteBook.Most} and no more", notes.Book.Notes.Count == NoteBook.Most && windows.Values.All(w => w.Where.FitsInside(screens[0].Bounds) || w.Where.FitsInside(screens[1].Bounds)));
        notes.Dispose();

        // The file.
        var odd = NotesFile.Parse("""{"Notes":[null,{"Text":null,"Colour":77},{"Text":"a","Place":{"Screen":"x","X":1e300,"Y":0,"Width":5,"Height":5}},{"Text":"b","Place":{"Screen":null,"Width":5,"Height":5}}]}""");
        Check("a file somebody edited is made sense of", odd.Notes is [{ Text: "", Colour: NoteColour.Yellow }, { Text: "a", Place: null }, { Text: "b", Place: null }]);
        File.WriteAllText(NotesFile.FilePath, "{\"Notes\":[{\"Text\":\"half a no");
        var file = NotesFile.Open();
        Check("a damaged file is kept, and not written over", file.Load() is null && file.Outcome == Loaded.Damaged && file.Save(new NoteBook { Notes = [new Note { Text = "new" }] })
            && File.ReadAllText(NotesFile.FilePath + ".unreadable").EndsWith("half a no", StringComparison.Ordinal));
        foreach (var left in Directory.GetFiles(Log.Directory, "notes.json*")) File.Delete(left);

        Check("the first line is what a note is called", new Note { Text = "\r\n  Shopping \r\nmilk" }.Heading() == "Shopping");
        Check("cut short, but not through an emoji", new Note { Text = new string('x', 59) + "😀😀" }.Heading() is { } cut && !char.IsSurrogate(cut[^2]) && cut.EndsWith('…'));

        // Every colour, by day and by night, is easy to read.
        var poor = new List<string>();
        foreach (var colour in Enum.GetValues<NoteColour>())
        {
            foreach (var dark in new[] { false, true })
            {
                var (paper, strip, _) = NotePaint.Colours(colour, dark);
                var ink = dark ? 0xF2F0EA : 0x1F1D17;
                if (Contrast(ink, paper) < 7 || Contrast(ink, strip) < 7) poor.Add($"{colour} {(dark ? "dark" : "light")} {Contrast(ink, paper):0.0} {Contrast(ink, strip):0.0}");
            }
        }

        Check("ink on every paper is seven to one or better", poor.Count == 0, string.Join(", ", poor));

        static double Contrast(int a, int b)
        {
            var (x, y) = (Light(a), Light(b));
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);

            static double Light(int rgb) => (0.2126 * Part(rgb >> 16)) + (0.7152 * Part(rgb >> 8)) + (0.0722 * Part(rgb));

            static double Part(int value)
            {
                var part = (value & 255) / 255.0;
                return part <= 0.04045 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4);
            }
        }
    }

    private static void PlaceChecks()
    {
        // Any place on any monitor, at any scale, comes back to the pixel.
        var random = new Random(3);
        var wrong = new List<string>();
        for (var n = 0; n < 20_000; n++)
        {
            var scale = new[] { 1, 1.25, 1.5, 1.75, 2, 2.25, 3 }[random.Next(7)];
            var screen = Screen("a", random.Next(-4000, 4000), random.Next(-3000, 3000), random.Next(1000, 5000), random.Next(900, 3000), scale, primary: true);
            var (width, height) = (random.Next((int)(160 * scale), 700), random.Next((int)(110 * scale), 500));
            var left = random.Next(screen.WorkArea.Left, Math.Max(screen.WorkArea.Left + 1, screen.WorkArea.Right - width));
            var top = random.Next(screen.WorkArea.Top, Math.Max(screen.WorkArea.Top + 1, screen.WorkArea.Bottom - height));
            var window = new ScreenRect(left, top, left + width, top + height);
            if (!window.FitsInside(screen.WorkArea)) continue;
            if (NotePlaces.Where(NotePlaces.Of(window, screen), [screen]) != window) wrong.Add($"{window} {scale}");
        }

        Check("a place put back is the same place, at every scale", wrong.Count == 0, string.Join("; ", wrong.Take(3)));

        // And whatever became of the monitors, a note can be got hold of.
        wrong.Clear();
        for (var n = 0; n < 20_000; n++)
        {
            var place = random.Next(4) == 0 ? null : new NotePlace(random.Next(2) == 0 ? "a" : "gone", random.Next(-9000, 9000), random.Next(-9000, 9000), random.Next(1, 9000), random.Next(1, 9000));
            var screen = Screen("a", random.Next(-4000, 4000), random.Next(-3000, 3000), random.Next(640, 5000), random.Next(480, 3000), 1 + random.NextDouble(), primary: random.Next(2) == 0);
            var where = NotePlaces.Where(place, [screen], random.Next(50))!.Value;
            if (!where.FitsInside(screen.WorkArea)) wrong.Add($"{place} on {screen.WorkArea}: {where}");
        }

        Check("whatever happened to the monitors, all of a note is on one", wrong.Count == 0, string.Join("; ", wrong.Take(3)));
        Check("a scale that changed keeps the size it looked", NotePlaces.Where(new NotePlace("a", 100, 100, 240, 220), [Screen("a", 0, 0, 3840, 2160, 2)]) == new ScreenRect(200, 200, 680, 640));
        Check("no monitor, no place", NotePlaces.Where(null, []) is null);
    }

    /// <summary>Lets timers go off for a while.</summary>
    private static void Pump(double seconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromSeconds(seconds), DispatcherPriority.Background, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }
}
