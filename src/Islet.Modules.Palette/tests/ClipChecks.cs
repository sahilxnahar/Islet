// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.Palette.Search;
using static Islet.Modules.Palette.Tests.Checks;

namespace Islet.Modules.Palette.Tests;

/// <summary>
/// Checks for searching what was copied: that it is there when it is asked for and
/// nowhere when it is not. The history is a pretend one, and no clipboard is touched.
/// </summary>
internal static class ClipChecks
{
    /// <summary>Copied, and so to be seen only where it was asked for.</summary>
    private const string Secret = "Marrowbone";

    public static void Run(IReadOnlyList<PaletteCommand> everything)
    {
        WayInChecks(everything);
        UnaskedChecks();
        AskedChecks();
        EnterChecks();
        NothingChecks();
        PictureChecks();
        KeptChecks();
    }

    private static void WayInChecks(IReadOnlyList<PaletteCommand> everything)
    {
        Section("Finding the way in to the clipboard history");

        foreach (var typed in new[] { "clip", "clipboard", "search clip", "copied", "paste", "clips" })
        {
            var got = Ranking.Rank([], everything, typed, _ => -1, 9);
            var at = got.FindIndex(row => row.Id == Clips.WayIn.Id);
            Check($"\"{typed}\" shows it near the top", at is 0 or 1 or 2, string.Join(" | ", got.Select(row => row.Title)));
        }

        var history = new Pretend(Clip("one"));
        var window = Window(history);
        window.Query.Text = "search the clipboard";
        Check("the row is there", window.Results.SelectedItem is PaletteCommand { Id: "clipboard.search" }, Titles(window));
        Check("and says what to type next time", Shown(window)[0].Subtitle.Contains("clip:", StringComparison.Ordinal));
        window.Accept();
        Check("Enter types it, and the clips are there", window.Query.Text == "clip: " && Shown(window) is [{ Title: "one" }], window.Query.Text);
        Check("with the caret after it", window.Query.CaretIndex == window.Query.Text.Length);
        window.Close();

        window = Window(new Pretend { On = false });
        window.Query.Text = "search the clipboard";
        Check("it is there with the history off too", Shown(window).Exists(row => row.Id == "clipboard.search"));
        window.Close();

        window = Open(null);
        window.Query.Text = "clip: one";
        Check("without a history it is an ordinary search", window.Empty.Text == "Nothing matches that.");
        window.Close();
    }

    private static void UnaskedChecks()
    {
        Section("What was copied is not shown unasked");

        var history = new Pretend(Clip(Secret), Clip("clip studio licence"), Clip("clipboard thing"), Clip("12+12"), Clip("port 80"));
        var window = Window(history);
        foreach (var typed in new[]
                 {
                     "", "c", "cl", "clip", "clip ", "clip studio", "clipboard", "clipping", "paste", "copied", Secret, Secret[..4],
                     "12+12", "port 80", ":80", "licence", "my clip: licence", "clip;", "clip : licence",
                 })
        {
            window.Query.Text = typed;
            Check($"not for \"{(typed.StartsWith(Secret[..4], StringComparison.Ordinal) ? "the very thing" : typed)}\"",
                Shown(window).TrueForAll(row => row.Id != "clip"), Titles(window));
        }

        Check("the history was not even asked", history.Asked.Count == 0, string.Join(", ", history.Asked));
        window.Close();
    }

    private static void AskedChecks()
    {
        Section("What was copied is shown when it is asked for");

        var history = new Pretend(Clip("excel tip"), Clip(Secret), Clip("12+12"));
        var index = new Asked();
        var apps = new AppList(() => [AppList.Described("x!App", "Excel", null)]);
        apps.Refresh(() => { });
        Until(() => apps.Apps.Count == 1);
        var window = Window(history, apps: apps, index: () => index);

        foreach (var typed in new[] { "clip:", "clip: ", "CLIP:", "  clip:  " })
        {
            window.Query.Text = typed;
            Check($"\"{typed}\" shows the lot, in the order it came", Titles(window) == $"excel tip | {Secret} | 12+12", Titles(window));
        }

        window.Query.Text = "clip:excel";
        Settle();
        Check("only clips: no app, no command and no file", Titles(window) == "excel tip", Titles(window));
        window.Query.Text = "clip: 12+12";
        Settle();
        Check("and no sum", Titles(window) == "12+12", Titles(window));
        Check("what is typed there never goes to the index", index.Count == 0, $"{index.Count}");
        Check("only what comes after the colon is looked for", history.Asked[^2..].SequenceEqual(["excel", "12+12"]), string.Join(", ", history.Asked));
        Check("the first is chosen", window.Results.SelectedIndex == 0);
        Check("it is said aloud with both things it can do", Shown(window)[0].Spoken == "12+12. notepad · just now. Control Enter to only copy", Shown(window)[0].Spoken);

        window.Query.Text = "clip";
        Check("without the colon they are gone at once", Shown(window).TrueForAll(row => row.Id != "clip"), Titles(window));
        window.Close();

        var many = new Pretend(Enumerable.Range(0, 50).Select(i => Clip($"clip {i}")).ToArray());
        window = Window(many);
        window.Query.Text = "clip:";
        Check("no more rows than anywhere else", Shown(window).Count == new PaletteSettings().MaxResults);
        window.Close();

        // The list of apps, turning up while clips are on show.
        var gate = new ManualResetEventSlim();
        var late = new AppList(() =>
        {
            gate.Wait(5000);
            return [AppList.Described("x!App", "clip: excel", null)];
        });
        window = Window(history, apps: late);
        window.Query.Text = "clip: excel";
        gate.Set();
        Until(() => late.Apps.Count == 1);
        Settle();
        Check("nothing that arrives late gets in among them", Titles(window) == "excel tip", Titles(window));
        window.Close();
    }

    private static void EnterChecks()
    {
        Section("Putting one back");

        var history = new Pretend(Clip("first"), Clip(Secret));
        var window = Window(history, inFront: 4321);
        window.Query.Text = "clip: marrow";
        Check("the footer says what Enter and Ctrl+Enter do",
            window.Footer.Text.Contains("Enter to paste", StringComparison.Ordinal) && window.Footer.Text.Contains("Ctrl+Enter to only copy", StringComparison.Ordinal), window.Footer.Text);
        window.Accept();
        Check("Enter pastes it where they were", history.Done is [("paste", Secret, 4321)]);
        Check("and the palette is done", Shown(window).Count == 0);

        window.Load(8765);
        window.Query.Text = "clip: marrow";
        window.Accept(second: true);
        Check("Ctrl+Enter only copies it, and says so", history.Done is [_, ("copy", Secret, 0)] && window.Footer.Text == "Copied.", window.Footer.Text);
        window.Accept();
        Check("Enter while it says so does nothing more", history.Done.Count == 2);
        window.Close();

        window = Window(history);
        window.Query.Text = "clip:";
        Check("with no window to go back to it does not promise to paste", window.Footer.Text.Contains("Enter to copy", StringComparison.Ordinal), window.Footer.Text);
        window.Close();
    }

    private static void NothingChecks()
    {
        Section("When there is nothing to show");

        var off = new Pretend(Clip(Secret)) { On = false };
        var opened = new List<string>();
        var window = Window(off, opened: opened);
        window.Query.Text = "clip: marrow";
        Check("a history that is off says so", Shown(window) is [{ Id: "clips-off" } row] && row.Title.EndsWith("is off", StringComparison.Ordinal), Titles(window));
        Check("and is not looked through", off.Asked.Count == 0);
        window.Accept();
        Settle();
        Check("Enter opens its page", opened is ["Pretend history"], string.Join(", ", opened));
        window.Close();

        window = Window(new Pretend());
        window.Query.Text = "clip:";
        Check("an empty one says so", Shown(window).Count == 0 && window.Empty.Text == "Nothing copied yet.", window.Empty.Text);
        window.Close();

        window = Window(new Pretend(Clip("one")));
        window.Query.Text = "clip: zzz";
        Check("so does one with nothing like it", Shown(window).Count == 0 && window.Empty.Text == "Nothing you copied matches that.", window.Empty.Text);
        window.Accept();
        window.Query.Text = "zzzq";
        Check("and an ordinary search says the ordinary thing again", window.Empty.Text == "Nothing matches that.", window.Empty.Text);
        window.Close();

        window = Window(new Pretend(Clip("one")) { Throws = true });
        window.Query.Text = "clip: one";
        Check("one that fails is nothing found, and no crash", Shown(window).Count == 0);
        window.Close();
    }

    private static void PictureChecks()
    {
        Section("Pictures that were copied");

        var reads = 0;
        var history = new Pretend(
            Clip("wide", () =>
            {
                Interlocked.Increment(ref reads);
                return Png(1600, 20);
            }),
            Clip("tall", () => Png(30, 900)),
            Clip("tiny", () => Png(16, 16)),
            Clip("damaged", () => [1, 2, 3]),
            Clip("worse", () => [.. Png(40, 40)[..60]]),
            Clip("gone", () => null),
            Clip("text"));
        var window = Window(history);
        window.Query.Text = "clip:";
        var rows = Shown(window);
        Check("the rows do not wait for them", rows.Count == 7 && !rows[0].Picture!.HasImage);
        Check("then they are there", Until(() => rows[..3].TrueForAll(row => row.Picture!.HasImage)));
        Settle();

        static (int, int) Size(PaletteCommand row) => ((int)((BitmapSource)row.Picture!.Image!).Width, ((BitmapSource)row.Picture.Image).PixelHeight);
        Check("small, whichever way they are long", rows[..3].TrueForAll(row => ((BitmapSource)row.Picture!.Image!) is { PixelWidth: <= 192, PixelHeight: <= 68 }),
            string.Join(", ", rows[..3].Select(Size)));
        Check("and no larger than they were", ((BitmapSource)rows[2].Picture!.Image!).PixelWidth == 16);
        Check("one that cannot be read is a row without one", rows[3..6].TrueForAll(row => !row.Picture!.HasImage));
        Check("text has none", rows[6].Picture is null);

        window.Query.Text = "clip: wide";
        Settle();
        Check("the next key does not read it again", reads == 1 && Shown(window)[0].Picture!.HasImage, $"{reads}");
        window.HidePalette();
        window.Load(0);
        window.Query.Text = "clip: wide";
        Check("closing lets go of them", !Shown(window)[0].Picture!.HasImage);
        Until(() => reads == 2);
        window.Close();
        Settle();
    }

    private static void KeptChecks()
    {
        Section("What is not kept of it");

        var settings = new PaletteSettings();
        var history = new Pretend(Clip(Secret)) { FailsToPaste = true };
        var window = Window(history, settings: settings);
        window.Query.Text = "search the clipboard";
        window.Accept();
        window.Query.Text = "clip: " + Secret;
        window.Accept(second: true);
        window.HidePalette();
        window.Load(1);
        window.Query.Text = "clip: " + Secret;
        window.Accept();
        Check("a clip is never remembered, only the way in", settings.Recent is ["clipboard.search"], string.Join(", ", settings.Recent));

        window.HidePalette();
        Check("what was typed is gone from the box when the palette closes", window.Query.Text.Length == 0);
        Check("and the rows with it", Shown(window).Count == 0);
        window.Load(1);
        Check("Ctrl+Z at the next opening brings nothing back", !window.Query.CanUndo && !window.Query.Undo() && window.Query.Text.Length == 0, window.Query.Text);
        window.Close();

        var written = Directory.EnumerateFiles(Log.Directory, "*", SearchOption.AllDirectories).Select(path =>
        {
            using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            return reader.ReadToEnd();
        }).ToList();
        Check("something went wrong and was written down", written.Exists(text => text.Contains("'clip' threw", StringComparison.Ordinal)));
        Check("without a word of what was copied or typed", written.TrueForAll(text => !text.Contains(Secret, StringComparison.OrdinalIgnoreCase)));
    }

    // ---- helpers ----

    private static (string Title, Func<byte[]?>? Picture) Clip(string title, Func<byte[]?>? picture = null) => (title, picture);

    private static string Titles(PaletteWindow window) => string.Join(" | ", Shown(window).Select(row => row.Title));

    private static PaletteWindow Window(
        Pretend history, PaletteSettings? settings = null, nint inFront = 0, AppList? apps = null,
        Func<IFileIndex>? index = null, List<string>? opened = null)
    {
        var modules = new ModuleHost();
        modules.Register(history);
        if (history.On) modules.Start(history);
        var host = new PaletteHost(modules, page => opened?.Add(page), (_, _) => { });
        var window = new PaletteWindow(settings ?? new PaletteSettings(), () => host, apps, index, pause: TimeSpan.Zero);
        window.Load(inFront);
        return window;
    }

    private static bool Until(Func<bool> done)
    {
        var until = Environment.TickCount64 + 4000;
        while (!done())
        {
            if (Environment.TickCount64 > until) return false;
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Thread.Sleep(1);
        }

        return true;
    }

    private static void Settle()
    {
        var until = Environment.TickCount64 + 80;
        Until(() => Environment.TickCount64 > until);
    }

    private static byte[] Png(int width, int height)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, new byte[width * 3 * height], width * 3)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>A history that writes down what it is asked.</summary>
    private sealed class Pretend(params (string Title, Func<byte[]?>? Picture)[] clips) : IPrivateHistory
    {
        public string Id => "pretend";
        public string Name => "Pretend history";
        public string Description => "A stand-in.";
        public bool EnabledByDefault => false;
        public bool On { get; init; } = true;
        public bool Throws { get; init; }
        public bool FailsToPaste { get; init; }
        public List<string> Asked { get; } = [];
        public List<(string What, string Clip, nint Window)> Done { get; } = [];

        public int Kept => clips.Length;

        public void Start()
        {
        }

        public void Stop()
        {
        }

        public IReadOnlyList<PrivateItem> Find(string typed, int most)
        {
            Asked.Add(typed);
            if (Throws) throw new InvalidOperationException(Secret);
            return clips.Where(clip => clip.Title.Contains(typed, StringComparison.OrdinalIgnoreCase)).Take(most).Select(clip => new PrivateItem
            {
                Key = clip.Title.GetHashCode(StringComparison.Ordinal).ToString(System.Globalization.CultureInfo.InvariantCulture),
                Title = clip.Title,
                Subtitle = "notepad · just now",
                Picture = clip.Picture,
                Paste = window =>
                {
                    if (FailsToPaste) throw new InvalidOperationException(clip.Title);
                    Done.Add(("paste", clip.Title, window));
                    return null;
                },
                Copy = () =>
                {
                    Done.Add(("copy", clip.Title, 0));
                    return "Copied.";
                },
            }).ToList();
        }
    }

    /// <summary>An index that only counts.</summary>
    private sealed class Asked : IFileIndex
    {
        private int _count;

        public int Count => _count;

        public IReadOnlyList<FoundFile> Named(FileQuery query, Reach reach, int most)
        {
            Interlocked.Increment(ref _count);
            return [];
        }

        public Trouble State() => Trouble.None;

        public IReadOnlyList<string> NotCovered() => [];

        public void Dispose()
        {
        }
    }
}
