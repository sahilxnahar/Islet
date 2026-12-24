// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Islet.Core;
using Islet.Modules.Capture.Recording;

namespace Islet.Modules.Capture.Tests;

/// <summary>
/// The parts of recording that need no screen, no graphics card and no sound: the clock, the
/// sound's place in time, colours, names, words and the GIF. The rest is in the harness.
/// </summary>
internal static partial class Checks
{
    private static void RecordingChecks()
    {
        Clock();
        Formats();
        Colours();
        Sound();
        Files();
        Gifs();
        Words();
    }

    private static void Clock()
    {
        Console.WriteLine("The clock of a recording");
        const long Second = RecordingClock.Second;

        var clock = new RecordingClock(1000 * Second, 30);
        var due = Enumerable.Range(0, 300).Count(_ => clock.Take(clock.Due) is not null);
        Check("thirty pictures a second for ten seconds, none missed", due == 300 && clock.Next == 300 && clock.Missed == 0 && clock.TimeOf(300) == 10 * Second);
        Check("and none before it is due", clock.Take(clock.Due - 1) is null);

        var late = clock.Take(clock.Due + (Second / 10));
        Check("one that comes a tenth of a second late goes where it belongs, and three are counted", late == 303 && clock.Missed == 3);

        var at = (1000 * Second) + (12 * Second);
        clock.Take(at);
        clock.Pause(at);
        Check("nothing is due in a pause, and the film stands still", clock.Take(at + (5 * Second)) is null && clock.Film(at + (5 * Second)) == 12 * Second);
        clock.Resume(at + (60 * Second));
        var (missed, next) = (clock.Missed, clock.Take(at + (60 * Second) + (Second / 30) + 1));
        Check("and it goes on where it stopped", next == 361 && clock.Missed == missed && clock.Film(at + (61 * Second)) == 13 * Second);
    }

    private static void Formats()
    {
        Console.WriteLine("Size and quality");

        var odd = FilmFormat.For(1281, 721, 30, RecordingQuality.Balanced, false);
        Check("both sides are made even", odd is { Width: 1280, Height: 720, Saved: (1280, 720) });
        Check("something tiny is made large enough for an encoder", FilmFormat.For(40, 30, 30, RecordingQuality.Balanced, false) is { Width: 128, Height: 128 });
        var wide = FilmFormat.For(5120, 1440, 60, RecordingQuality.High, false).Saved;
        Check($"something enormous is made smaller in proportion: {wide.Width} x {wide.Height}", wide is { Width: 4096, Height: 1152 });

        var rates = Enum.GetValues<RecordingQuality>().Select(q => FilmFormat.For(1920, 1080, 30, q, false).Bitrate).ToList();
        Check($"better quality is more: {string.Join(", ", rates.Select(r => r / 1_000_000.0))} million bits a second", rates[0] < rates[1] && rates[1] < rates[2]);
        Check("and sixty pictures are more than thirty, but not twice", FilmFormat.For(1920, 1080, 60, RecordingQuality.Balanced, false).Bitrate is var sixty && sixty > rates[1] && sixty < 2 * rates[1]);

        ScreenRect[] screens = [Rect(0, 0, 1920, 1080), Rect(-1280, 100, 1280, 1024)];
        Check("an area across two screens is on the one that has most of it",
            ScreenSource.MostOf(Rect(-100, 200, 400, 300), screens) == 0 && ScreenSource.MostOf(Rect(-300, 200, 400, 300), screens) == 1);
        Check("and one on neither is not a crash", ScreenSource.MostOf(Rect(9000, 9000, 10, 10), screens) == 0);

        Check("a whole picture is told from a change to one",
            FilmCopy.IsWhole([0, 0, 0, 1, 9, 16, 0, 0, 1, 6, 5, 4, 0, 0, 1, 0x65, 1]) &&
            !FilmCopy.IsWhole([0, 0, 0, 1, 9, 48, 0, 0, 1, 0x41, 1]) &&
            !FilmCopy.IsWhole([1, 2, 3]));
    }

    private static void Colours()
    {
        Console.WriteLine("Colours as an encoder has them");

        // From the numbers in BT.709 itself.
        (Rgb Colour, int Y, int Cb, int Cr)[] known =
        [
            (new Rgb(255, 255, 255), 235, 128, 128), (Rgb.Black, 16, 128, 128), (new Rgb(255, 0, 0), 63, 102, 240),
            (new Rgb(0, 255, 0), 173, 42, 26), (new Rgb(0, 0, 255), 32, 240, 118), (new Rgb(128, 128, 128), 126, 128, 128),
        ];

        foreach (var (colour, y, cb, cr) in known)
        {
            var rows = new byte[32];
            for (var i = 0; i < 8; i++) (rows[i * 4], rows[(i * 4) + 1], rows[(i * 4) + 2]) = (colour.B, colour.G, colour.R);
            byte[] upper = new byte[4], lower = new byte[4], both = new byte[4];
            Nv12.TwoRows(rows.AsSpan(0, 16), rows.AsSpan(16), upper, lower, both);
            Check($"{ColourText.Write(colour, ColourFormat.Hex)} is {y}, {cb}, {cr}",
                upper.Concat(lower).All(v => Math.Abs(v - y) <= 1) && Math.Abs(both[0] - cb) <= 1 && Math.Abs(both[1] - cr) <= 1 && both[2] == both[0] && both[3] == both[1]);
        }

        Check("there is room for all of it", Nv12.Bytes(640, 360) == 345600);
    }

    private static void Sound()
    {
        Console.WriteLine("Sound in its place");
        const int Packet = 480;

        // Every sample says when it was taken, so where it ends up can be compared.
        foreach (var wrong in (double[])[0, 300e-6, -300e-6])
        {
            var line = new SoundTimeline();
            var (rate, read, worst, taken) = (1 + wrong, 0L, 0.0, 0L);
            for (; taken * Packet < 48000 * 600; taken++)
            {
                line.Add(taken * Packet / rate, Stamped(taken * Packet, rate));
                if (taken % 5 != 4) continue;

                var mix = new float[Packet * 4 * 2];
                if ((read + (Packet * 4)) > (taken * Packet) - 24000) continue;
                line.MixInto(read, mix);
                for (var i = 0; i < Packet * 4; i += 97) if (read > 48000) worst = Math.Max(worst, Math.Abs(mix[i * 2] - (read + i)));
                read += Packet * 4;
            }

            Check($"ten minutes from a device {wrong * 1e6:0} parts in a million out: never more than {worst / 48:0.00} ms from its place", worst < 48);
        }

        var gap = new SoundTimeline();
        gap.Add(0, Flat(480, 0.5f));
        gap.Add(9600, Flat(480, 0.25f));
        var heard = new float[10080 * 2];
        gap.MixInto(0, heard);
        Check("nothing playing is silence of the right length", heard[0] == 0.5f && heard[479 * 2] == 0.5f && heard[480 * 2] == 0 && heard[9599 * 2] == 0 && heard[9600 * 2] == 0.25f && heard[(10079 * 2) + 1] == 0.25f);

        gap.Add(5000, Flat(480, 1));
        var after = new float[960 * 2];
        gap.MixInto(10080, after);
        Check("what comes too late to be used is left out", after.All(v => v == 0));

        var early = new SoundTimeline();
        early.Add(-4000, Flat(4800, 0.5f));
        var start = new float[960 * 2];
        early.MixInto(0, start);
        Check("and what was heard before the beginning is cut off", start[0] == 0.5f && start[799 * 2] == 0.5f && start[800 * 2] == 0);

        var two = new float[4];
        var (one, other) = (new SoundTimeline(), new SoundTimeline());
        one.Add(0, Flat(2, 0.75f));
        other.Add(0, Flat(2, 0.75f));
        one.MixInto(0, two);
        other.MixInto(0, two);
        var last = new short[4];
        SoundTimeline.ToSixteenBit(two, last);
        Check("two together that are too loud are as loud as can be, and not a crackle", two[0] == 1.5f && last.All(v => v == 32767));

        static float[] Flat(int frames, float value) => [.. Enumerable.Repeat(value, frames * 2)];

        static float[] Stamped(long first, double rate)
        {
            var sound = new float[Packet * 2];
            for (var i = 0; i < Packet; i++) sound[i * 2] = sound[(i * 2) + 1] = (float)((first + i) / rate);
            return sound;
        }
    }

    private static void Files()
    {
        Console.WriteLine("Files of recordings");
        var folder = Path.Combine(Log.Directory, "recordings");
        Directory.CreateDirectory(folder);
        var when = new DateTime(2026, 12, 24, 9, 5, 7, DateTimeKind.Local);

        var path = RecordingFile.NewPath(folder, when);
        Check("named for the moment", Path.GetFileName(path) == "Recording 2026-12-24 09.05.07.mp4");
        File.WriteAllText(path + RecordingFile.Unfinished, "one that is being made");
        Check("and never for one that is being made", Path.GetFileName(RecordingFile.NewPath(folder, when)) == "Recording 2026-12-24 09.05.07 (2).mp4");

        File.WriteAllBytes(path + RecordingFile.Unfinished, new byte[9000]);
        File.WriteAllText(path + RecordingFile.Copying, "half");
        File.WriteAllText(Path.Combine(folder, "Recording small.mp4" + RecordingFile.Unfinished), "nothing in it");
        File.WriteAllText(Path.Combine(folder, "somebody's.mp4" + RecordingFile.Unfinished), "not ours");
        File.WriteAllText(Path.Combine(folder, "Recording other.txt"), "not ours");
        using (File.OpenRead(path + RecordingFile.Unfinished))
            Check("one that somebody has open is left alone", RecordingFile.Rescue(folder).Count == 0 && File.Exists(path + RecordingFile.Unfinished));

        var saved = RecordingFile.Rescue(folder);
        var left = Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
        Check("what was cut short is given a name", saved.Count == 1 && Path.GetFileName(saved[0]) == "Recording 2026-12-24 09.05.07 (interrupted).mp4");
        Check("what has nothing in it goes, and what is not ours stays",
            left.SequenceEqual(["Recording 2026-12-24 09.05.07 (interrupted).mp4", "Recording other.txt", "somebody's.mp4.unfinished"]));
        Check("a folder that is not there is not a crash", RecordingFile.Rescue(Path.Combine(folder, "nowhere")).Count == 0);
        Check("there is an answer about room", RecordingFile.SpaceLeft(folder) is > 0 && RecordingFile.SpaceLeft(@"Q:\nowhere") is null);
    }

    private static void Gifs()
    {
        Console.WriteLine("GIF");

        // Every colour is there once, in no order: the worst there is for the compression.
        var random = new Random(5);
        var noise = Pixels.Blank(320, 200);
        for (var y = 0; y < 200; y++)
            for (var x = 0; x < 320; x++) noise.Set(x, y, new Rgb((byte)(random.Next(6) * 51), (byte)(random.Next(6) * 51), (byte)(random.Next(6) * 51)));

        var changed = Pixels.Blank(320, 200);
        noise.Data.CopyTo(changed.Data, 0);
        changed.Fill(Rect(100, 50, 30, 20), new Rgb(255, 0, 255));
        var nearly = Pixels.Blank(320, 200);
        changed.Data.CopyTo(nearly.Data, 0);
        for (var i = 0; i < nearly.Data.Length; i++) nearly.Data[i] = (byte)Math.Clamp(nearly.Data[i] + random.Next(-3, 4), 0, 255);

        var stream = new MemoryStream();
        using (var gif = new GifWriter(stream, 320, 200))
        {
            gif.Add(noise, 8);
            gif.Add(noise, 8);
            gif.Add(changed, 8);
            gif.Add(nearly, 8);
            gif.Add(noise, 8);
            Check("pictures that are the same, or nearly, are one", gif.Frames == 3);
        }

        stream.Position = 0;
        var read = new GifBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        Check("Windows reads it", read.Frames.Count == 3 && read.Frames[0].PixelWidth == 320);
        var first = Pixels.From(read.Frames[0]);
        Check("up to 255 colours are exact, through every length of code", Enumerable.Range(0, 64000).All(i => first.At(i % 320, i / 320) == noise.At(i % 320, i / 320)));

        var second = (BitmapMetadata)read.Frames[1].Metadata;
        Check("each is shown for as long as it should be",
            Delay(read.Frames[0]) == 16 && Delay(read.Frames[1]) == 16 && Delay(read.Frames[2]) == 8);
        Check("and only what changed is written", Convert.ToInt32(second.GetQuery("/imgdesc/Left"), null) == 100 && Convert.ToInt32(second.GetQuery("/imgdesc/Width"), null) == 30);

        var smooth = Pixels.Blank(256, 128);
        for (var y = 0; y < 128; y++)
            for (var x = 0; x < 256; x++) smooth.Set(x, y, new Rgb((byte)x, (byte)(y * 2), (byte)(255 - x)));
        var many = new MemoryStream();
        using (var gif = new GifWriter(many, 256, 128)) gif.Add(smooth, 8);
        many.Position = 0;
        var back = Pixels.From(new GifBitmapDecoder(many, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0]);
        var most = 0;
        for (var y = 0; y < 128; y++)
            for (var x = 0; x < 256; x++) most = Math.Max(most, Math.Max(Math.Abs(back.At(x, y).R - x), Math.Abs(back.At(x, y).G - (y * 2))));
        Check($"with thousands of colours, none is further than {most} from its own", most <= 24);

        static int Delay(BitmapFrame frame) => Convert.ToInt32(((BitmapMetadata)frame.Metadata).GetQuery("/grctlext/Delay"), null);
    }

    private static void Words()
    {
        Console.WriteLine("What is said about a recording");

        var saved = new RecordingResult(@"C:\Films\Recording 1.mp4", StopReason.Asked, TimeSpan.FromSeconds(72));
        Check("its name and length", RecordingControl.Words(saved) is ("Recording saved", "Recording 1.mp4, 1:12."));
        Check("why it stopped, whenever nobody asked it to",
            Enum.GetValues<StopReason>().Where(r => r is not (StopReason.Asked or StopReason.Leaving)).Select(r => RecordingControl.Words(saved with { Reason = r })!.Value).ToList() is var all &&
            all.TrueForAll(w => w.Text.StartsWith("Recording stopped", StringComparison.Ordinal) && w.Detail!.Contains("Recording 1.mp4", StringComparison.Ordinal)) && all.Select(w => w.Text).Distinct().Count() == all.Count);
        Check("nothing when it was called off", RecordingControl.Words(new RecordingResult(null, StopReason.Asked, TimeSpan.Zero)) is null);
        Check("and that it failed when it did", RecordingControl.Words(new RecordingResult(null, StopReason.Failed, TimeSpan.Zero)) is not null);
        Check("hours are said once there are any", RecordingBar.Clock(new TimeSpan(1, 2, 3)) == "1:02:03" && RecordingBar.Clock(TimeSpan.FromSeconds(9)) == "0:09");

        Check("the microphone is always named when it is on",
            RecordingControl.Heard(new RecordingPlan(new RecordingTarget(IntPtr.Zero, default), "") { Microphone = true }).Contains("microphone", StringComparison.Ordinal) &&
            RecordingControl.Heard(new RecordingPlan(new RecordingTarget(IntPtr.Zero, default), "") { Microphone = true, SystemSound = true }).Contains("microphone", StringComparison.Ordinal));
        Check("the line round an area is outside it", RecordingRing.Outside(Rect(100, 50, 200, 100), 4) == new ScreenRect(96, 46, 304, 154));
    }

    /// <summary>The windows of recording, for somebody who cannot see them.</summary>
    private static void RecordingPageChecks()
    {
        var options = new CaptureOptions();
        Check("sound and microphone are off until somebody switches them on", options is { RecordingSound: false, RecordingMicrophone: false, RecordingRate: 30, RecordingCountdown: true, RecordingPointer: true });
        Check("a rate or quality that does not exist is put right", CaptureOptions.Parse("""{ "RecordingRate": 144, "RecordingQuality": 9, "RecordingFolder": null }""") is { RecordingRate: 30, RecordingQuality: RecordingQuality.Balanced, RecordingFolder: "" });

        var page = new CaptureSettingsView(options);
        Lay(page);
        var microphone = Find<CheckBox>(page).Single(c => (string)c.Content == "Record the microphone");
        ((IToggleProvider)new CheckBoxAutomationPeer(microphone)).Toggle();
        Check("a screen reader's press on the microphone counts", options.RecordingMicrophone);

        var (pauses, stops) = (0, 0);
        var bar = new RecordingBar(null, Rect(0, 0, 10, 10), () => pauses++, () => stops++);
        Lay((FrameworkElement)bar.Content);
        Check("every control on the recording bar has a name", Unnamed((FrameworkElement)bar.Content).Count == 0);
        Check("it does not say it is recording before it is", bar.State == "Getting ready");
        bar.Show(RecorderState.Recording, false, TimeSpan.FromSeconds(65));
        Check("then it does, and for how long", bar is { State: "Recording", Time: "1:05" });
        bar.Show(RecorderState.Recording, true, TimeSpan.FromSeconds(65));
        Check("a pause is said, and the button says the opposite", bar.State == "Paused" && Find<Button>((FrameworkElement)bar.Content).Any(b => AutomationProperties.GetName(b) == "Go on recording"));
        foreach (var button in Find<Button>((FrameworkElement)bar.Content)) ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();
        Settle();
        Check("both buttons work for a screen reader", pauses == 1 && stops == 1);
        bar.Close();

        var edit = new EditWindow(@"C:\nowhere\film.mp4");
        Lay((FrameworkElement)edit.Content);
        Check($"\"{edit.Title}\" has names for all of it", Unnamed((FrameworkElement)edit.Content).Count == 0);
        Check("and nothing can be saved before the film is open", Find<Button>((FrameworkElement)edit.Content).Where(b => AutomationProperties.GetName(b).StartsWith("Save", StringComparison.Ordinal)).All(b => !b.IsEnabled));
        edit.Close();
    }

    private static void Settle() => System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(static () => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
}
