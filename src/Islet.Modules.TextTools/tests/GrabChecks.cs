// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Text;
using Islet.Core;

namespace Islet.Modules.TextTools.Tests;

/// <summary>Reading the selection and putting something in its place, in programs that behave and in programs that do not.</summary>
internal static partial class Checks
{
    private static (Picked? Picked, Trouble Trouble) Read(PretendPc pc, IntPtr window = 0, bool mayCopy = true) => Wait(new Grabber(pc).ReadAsync(window, mayCopy));

    private static Trouble Replace(PretendPc pc, Picked picked, string text) => Wait(new Grabber(pc).ReplaceAsync(picked, text));

    private static void ReadingChecks()
    {
        var pc = new PretendPc();
        var window = pc.Add("some words here");
        (window.From, window.Length) = (5, 5);
        Check("a program that says it is asked, and the clipboard is left alone", Read(pc) is ({ Text: "words", ByCopy: false, Editable: true } picked, Trouble.None) && picked.Where.Count == 1 && pc is { Copies: 0, Sequence: 100 });

        window.Length = 0;
        Is("nothing selected, and it would have said: no key is pressed", (Read(pc).Trouble, pc.Copies), (Trouble.Nothing, 0));
        window.Length = 5;
        window.IsPassword = true;
        window.Tells = window.Knows = false;
        Is("a password box is not read and not copied from", (Read(pc).Trouble, pc.Copies), (Trouble.Password, 0));
        window.IsPassword = false;
        window.Answers = false;
        Is("a program that does not answer may have a password box in it, so nothing is tried", (Read(pc).Trouble, pc.Copies), (Trouble.NoAnswer, 0));
        window.Answers = true;
        window.IsAdministrator = true;
        Is("an administrator's program", Read(pc).Trouble, Trouble.Administrator);
        window.IsAdministrator = false;
        pc.Front = null;
        Is("the desktop", Read(pc).Trouble, Trouble.NoWindow);

        // From the palette, which had the keyboard until now.
        var other = pc.Add("the palette");
        pc.Front = other;
        window.Tells = window.Knows = true;
        Check("a window that was in front is brought back first", Read(pc, window.Target.Window).Picked?.Text == "words" && pc.Front == window);
        (pc.Front, pc.ComesBack) = (other, false);
        Is("and when it does not come, no other window is read", Read(pc, window.Target.Window).Trouble, Trouble.NotInFront);
        Is("one that has closed", Read(pc, 77).Trouble, Trouble.NoWindow);

        pc.Front = window;
        window.Several = ["one", "two"];
        Check("several pieces are read as lines", Read(pc).Picked is { Text: "one\ntwo", Several: true });
        window.Several = ["\uFFFC", " "];
        Is("a picture is not text", Read(pc).Trouble, Trouble.Nothing);
        window.Several = null;
        window.Text = new string('x', Grabber.Longest + 1);
        (window.From, window.Length) = (0, window.Text.Length);
        Is("a whole library is too much", Read(pc).Trouble, Trouble.TooLong);
        (window.Text, window.Length) = (new string('x', Grabber.Longest), Grabber.Longest);
        Is("a long book is not", Read(pc).Picked?.Text.Length, Grabber.Longest);
    }

    /// <summary>A program that has a selection and says nothing about it.</summary>
    private static (PretendPc Pc, PretendWindow Window) Silent(string text = "some words here")
    {
        var pc = new PretendPc();
        var window = pc.Add(text);
        (window.From, window.Length, window.Tells, window.Knows) = (5, 5, false, false);
        pc.Put(new Dictionary<uint, byte[]> { [13] = Encoding.Unicode.GetBytes("what was there"), [49300] = [1, 2, 3], [8] = new byte[5000] }, marked: false);
        pc.InHistory.Clear();
        return (pc, window);
    }

    private static bool Untouched(PretendPc pc) => pc.ClipText == "what was there" && pc.Clip.Count == 3 && pc.Clip[49300].SequenceEqual(new byte[] { 1, 2, 3 }) && pc.Clip[8].Length == 5000 && pc.InHistory.Count == 0;

    private static void CopyingChecks()
    {
        var (pc, window) = Silent();
        Check("a program that does not say is copied from", Read(pc) is ({ Text: "words", ByCopy: true }, Trouble.None) && pc.Copies == 1);
        Check("and everything that was on the clipboard is back, with nothing in a history", Untouched(pc));

        (pc, window) = Silent();
        Is("when nobody asked, no key is pressed", (Read(pc, mayCopy: false).Trouble, pc.Copies), (Trouble.Nothing, 0));

        (pc, window) = Silent();
        window.Length = 0;
        Check("nothing selected: the copy does nothing, and nor does Islet", Read(pc).Trouble == Trouble.Nothing && Untouched(pc));
        window.CopiesWholeLine = true;
        Check("an editor that copies the whole line then has nothing selected", Read(pc).Trouble == Trouble.Nothing && Untouched(pc));

        (pc, window) = Silent();
        pc.WhenKeysAreUp = () => window.IsPassword = true;
        Check("the field turns into a password box in between: no copy", Read(pc).Trouble == Trouble.Password && pc.Copies == 0 && Untouched(pc));

        (pc, window) = Silent();
        var other = pc.Add("somebody else's");
        pc.WhenKeysAreUp = () => pc.Front = other;
        Check("another window comes to the front in between: no copy", Read(pc).Trouble == Trouble.NotInFront && pc.Copies == 0 && Untouched(pc));

        (pc, window) = Silent();
        pc.WhenKeysAreUp = () => window.Field = "the next field";
        Check("another field: no copy", Read(pc).Trouble == Trouble.NotInFront && pc.Copies == 0);

        (pc, window) = Silent();
        pc.WhenKeysAreUp = () => (window.Field, window.Tells) = ("its real field", true);
        Check("a browser that begins to say it when it is asked twice: no copy after all", Read(pc) is ({ Text: "words", ByCopy: false, Field: "its real field" }, Trouble.None) && pc.Copies == 0 && Untouched(pc));

        (pc, window) = Silent();
        window.IsTerminal = true;
        Is("a terminal that does not say is left alone", (Read(pc).Trouble, pc.Copies), (Trouble.Terminal, 0));

        (pc, window) = Silent();
        pc.KeysStayDown = true;
        Is("keys that stay down", (Read(pc).Trouble, pc.Copies), (Trouble.KeysHeld, 0));

        (pc, window) = Silent();
        pc.CanKeep = KeepResult.CannotPutBack;
        Is("something on the clipboard that could not go back: it is not touched", (Read(pc).Trouble, pc.Copies), (Trouble.ClipboardFull, 0));
        pc.CanKeep = KeepResult.Busy;
        Is("a clipboard in use", (Read(pc).Trouble, pc.Copies), (Trouble.ClipboardBusy, 0));

        (pc, window) = Silent();
        var during = Array.Empty<uint>();
        pc.AfterCopy = () => during = [.. (uint[])AppContext.GetData(OwnCopies.Name)!];
        var before = pc.Sequence;
        _ = Read(pc);
        var after = (uint[])AppContext.GetData(OwnCopies.Name)!;
        Check("Islet's own history is told while it happens, and what to skip afterwards", during.SequenceEqual(new[] { before, 0u, 0u }) && after.SequenceEqual(new[] { before, pc.Sequence, 1u }), $"{string.Join(',', during)} {string.Join(',', after)}");
    }

    private static void ReplacingChecks()
    {
        foreach (var silent in (bool[])[false, true])
        {
            var how = silent ? "copied from" : "asked";
            var (pc, window) = Silent();
            window.Tells = window.Knows = !silent;
            var picked = Read(pc).Picked!;
            Check($"{how}: the new text is where the old one was", Replace(pc, picked, "WORDS") == Trouble.None && window.Text == "some WORDS here", window.Text);
            Check($"{how}: one Undo brings the old text back", window.Undo.Count == 1 && window.Undo.Peek() == "some words here");
            Check($"{how}: the clipboard is as it was, and no history has seen a thing", Untouched(pc));

            (pc, window) = Silent();
            window.Tells = window.Knows = !silent;
            picked = Read(pc).Picked!;
            var other = pc.Add("another");
            pc.Front = other;
            Check($"{how}: another window in front, nothing is replaced anywhere", Replace(pc, picked, "X") == Trouble.Moved && window.Text == "some words here" && other.Text == "another" && pc.Pastes == 0);
            pc.Front = window;
            window.Field = "next";
            Check($"{how}: another field, nothing is replaced", Replace(pc, picked, "X") == Trouble.Moved && pc.Pastes == 0);
            window.Field = "field 1";
            pc.BeforePaste = () => pc.Front = other;
            Check($"{how}: the window changes at the last moment, nothing is pasted and the clipboard is as it was", Replace(pc, picked, "X") == Trouble.Moved && pc.Pastes == 0 && other.Text == "another" && Untouched(pc));
            (pc.Front, pc.BeforePaste) = (window, () => window.IsPassword = true);
            Check($"{how}: it turns into a password box at the last moment", Replace(pc, picked, "X") == Trouble.Password && pc.Pastes == 0 && Untouched(pc));
            (window.IsPassword, pc.BeforePaste) = (false, null);
            window.Editable = false;
            Check($"{how}: text that cannot be changed", Replace(pc, picked, "X") == Trouble.ReadOnly && pc.Pastes == 0);
            window.Editable = null;
            window.TakesPaste = false;
            Check($"{how}: a program that ignores a paste", Replace(pc, picked, "X") == Trouble.NotTaken && Untouched(pc));
            window.TakesPaste = true;
            pc.AfterPaste = () => pc.Put("copied by the person just now");
            Check($"{how}: something copied in the meantime is not lost", Replace(pc, picked, "X") == Trouble.None && pc.ClipText == "copied by the person just now");
        }

        var (one, field) = Silent();
        field.Tells = field.Knows = true;
        var first = Read(one).Picked!;
        (field.From, field.Length) = (0, 4);
        Check("something else is selected by now: nothing is replaced", Replace(one, first, "X") == Trouble.Moved && field.Text == "some words here");
        (field.From, field.Length) = (5, 5);
        field.Answers = false;
        Check("a program that stops answering: nothing is replaced", Replace(one, first, "X") == Trouble.NoAnswer && one.Pastes == 0);
        field.Answers = true;
        field.Several = ["a", "b"];
        Check("several pieces: nothing is replaced", Replace(one, Read(one).Picked!, "X") == Trouble.Several && one.Pastes == 0);
        field.Several = null;
        field.IsTerminal = true;
        Check("in a terminal it would be typed at the prompt: nothing is replaced", Replace(one, Read(one).Picked!, "X") == Trouble.ReadOnly && one.Pastes == 0);
        field.IsTerminal = false;
        var book = string.Concat(Enumerable.Repeat("long ", 90_000));
        (field.Text, field.From, field.Length) = (book, 0, book.Length);
        Check("a long text", Replace(one, Read(one).Picked!, TextOps.Upper(book)) == Trouble.None && field.Text == TextOps.Upper(book) && Untouched(one));
        (field.Text, field.From, field.Length) = ("a b", 0, 3);
        Check("line breaks are pasted the way Windows writes them", Replace(one, Read(one).Picked!, "a\nb") == Trouble.None && field.Text == "a\r\nb");
        foreach (var trouble in Enum.GetValues<Trouble>())
            if (trouble != Trouble.None) Check($"there are words for {trouble}", BarControl.Explain(trouble).Length > 5);
    }

    // ---- Windows' own clipboard functions, on a clipboard that nobody else has ----

    private static unsafe void ClipboardChecks()
    {
        var station = CreateWindowStation(null, 0, 0x037F, IntPtr.Zero);
        if (station == IntPtr.Zero || SetProcessWindowStation(station) == 0 || CreateDesktop("checks", null, IntPtr.Zero, 0, 0x01FF, IntPtr.Zero) is var desktop && desktop == IntPtr.Zero)
        {
            Check("there is a clipboard to try on", false, $"{Marshal.GetLastPInvokeError()}");
            return;
        }

        Exception? thrown = null;
        var thread = new Thread(() =>
        {
            // One at a time: every program that this person starts out of sight shares the clipboard.
            using var alone = new Mutex(false, "Islet.TextTools.ClipboardChecks");
            try
            {
                _ = alone.WaitOne(TimeSpan.FromSeconds(60));
                var letters = stackalloc char[200];
                _ = GetUserObjectInformation(GetProcessWindowStation(), 2, letters, 400, out _);
                var name = new string(letters);
                Check("this is not the clipboard that you use", SetThreadDesktop(desktop) != 0 && !name.Equals("WinSta0", StringComparison.OrdinalIgnoreCase), name);
                if (_failed > 0) return;

                var pc = new Pc();
                var had = pc.Keep(out var there) == KeepResult.Kept;
                OnOwnClipboard(pc);
                if (had) _ = pc.Swap(there!, out _);
            }
            catch (Exception ex)
            {
                thrown = ex;
            }
        });
        thread.Start();
        thread.Join();
        if (thrown is not null) throw thrown;
    }

    private static void OnOwnClipboard(Pc pc)
    {
        Fill();
        Check("an empty clipboard is kept and put back empty", pc.Keep(out var nothing) == KeepResult.Kept && pc.Copy("x") && pc.Swap(nothing!, out _) && CountClipboardFormats() == 0);

        // Several kinds of content at once, one of them a kind that only its own program knows.
        var (own, rtf) = (RegisterClipboardFormat("Islet checks: own format"), RegisterClipboardFormat("Rich Text Format"));
        var bitmap = new byte[40 + (4 * 64)];
        BitConverter.GetBytes(40).CopyTo(bitmap, 0);
        BitConverter.GetBytes(8).CopyTo(bitmap, 4);
        BitConverter.GetBytes(8).CopyTo(bitmap, 8);
        (bitmap[12], bitmap[14]) = (1, 32);
        for (var i = 40; i < bitmap.Length; i++) bitmap[i] = (byte)i;
        Fill((13, Encoding.Unicode.GetBytes("before\0")), (own, [9, 8, 7, 6, 5, 4, 3, 2, 1]), (rtf, Encoding.ASCII.GetBytes("{\\rtf1 before}\0")), (8, bitmap), (15, Encoding.UTF8.GetBytes("a list of files would be here")));
        var was = All();
        Is("what was there is kept", pc.Keep(out var kept), KeepResult.Kept);
        _ = pc.Copy("SECRET");
        Check("the copied text is read, and the old content is there again", pc.Swap(kept!, out var text) && text == "SECRET");
        var now = All();
        Check("every kind of content is back, byte for byte", was.All(f => now.TryGetValue(f.Key, out var data) && data.AsSpan().StartsWith(f.Value)), string.Join(' ', was.Where(f => !now.TryGetValue(f.Key, out var d) || !d.AsSpan().StartsWith(f.Value)).Select(f => f.Key)));
        Check("with the marks that keep it out of the histories", Marked(now));
        Check("the text that was copied is nowhere on it", !now.Values.Any(d => Encoding.Unicode.GetString(d).Contains("SECRET", StringComparison.Ordinal)));
        pc.LetGo(kept!);

        Fill((13, Encoding.Unicode.GetBytes("a line\r\n\0")), (RegisterClipboardFormat("Chromium Web Custom MIME Data Format"), Encoding.Unicode.GetBytes("""....vscode-editor-data{"version":1,"isFromEmptySelection":true}""")));
        _ = pc.Keep(out kept);
        Check("the whole line that an editor copies is not a selection", pc.Swap(kept!, out text) && text is null);
        Fill((2, null));
        Check("a picture without text is no text", pc.Swap(kept!, out text) && text is null);
        pc.LetGo(kept!);

        Fill((RegisterClipboardFormat("FileGroupDescriptorW"), [1]), (RegisterClipboardFormat("FileContents"), [1]));
        Is("files that are only a promise cannot be put back, so they are left alone", pc.Keep(out _), KeepResult.CannotPutBack);
        Fill((own, new byte[Pc.MostKept + 1000]));
        Is("nor is something enormous", pc.Keep(out _), KeepResult.CannotPutBack);

        // Somebody who pastes, on another thread, as a program would.
        Fill((13, Encoding.Unicode.GetBytes("before\0")));
        _ = pc.Keep(out kept);
        string? pasted = null;
        var offered = pc.Offer("NEW TEXT", kept!, () =>
        {
            pasted = TextOf(All());
            return true;
        });
        Check("a paste gets the new text", pasted == "NEW TEXT" && offered == Offered.Taken, $"{pasted} {offered}");
        Check("and then the old one is there again, with the marks", TextOf(All()) == "before" && Marked(All()));
        var began = System.Diagnostics.Stopwatch.GetTimestamp();
        offered = pc.Offer("NEW TEXT", kept!, static () => true);
        Check("a program that takes nothing is waited for, and not for ever", offered == Offered.NotTaken && System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalSeconds is > 2 and < 4, $"{offered}");
        Check("the old content goes back then too", TextOf(All()) == "before");
        offered = pc.Offer("NEW TEXT", kept!, static () => false);
        Check("a paste that is called off", offered == Offered.NotOffered && TextOf(All()) == "before");
        _ = pc.Offer("NEW TEXT", kept!, () =>
        {
            _ = TextOf(All());
            return pc.Copy("copied by somebody else");
        });
        Is("somebody copies something in the middle: it stays", TextOf(All()), "copied by somebody else");
        pc.LetGo(kept!);

        var hold = new ManualResetEventSlim();
        var held = new ManualResetEventSlim();
        var other = new Thread(() =>
        {
            _ = OpenClipboard(IntPtr.Zero);
            held.Set();
            hold.Wait();
            _ = CloseClipboard();
        });
        other.Start();
        held.Wait();
        Is("another program has it open: nothing is done", pc.Keep(out _), KeepResult.Busy);
        hold.Set();
        other.Join();

        static bool Marked(Dictionary<uint, byte[]> all) => Array.TrueForAll((string[])["ExcludeClipboardContentFromMonitorProcessing", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard"], m => all.ContainsKey(RegisterClipboardFormat(m)));
    }

    private static string TextOf(Dictionary<uint, byte[]> all) => all.TryGetValue(13, out var text) ? Pc.TextIn(text) : "";

    private static unsafe void Fill(params (uint Format, byte[]? Data)[] content)
    {
        for (var tries = 0; OpenClipboard(IntPtr.Zero) == 0 && tries < 200; tries++) Thread.Sleep(5);
        _ = EmptyClipboard();
        foreach (var (format, data) in content)
        {
            // Without data: a bitmap made by Windows.
            var handle = data is null ? CreateBitmap(4, 4, 1, 32, null) : GlobalAlloc(2, (nuint)data.Length);
            if (data is not null)
            {
                data.CopyTo(new Span<byte>(GlobalLock(handle), data.Length));
                _ = GlobalUnlock(handle);
            }

            if (SetClipboardData(format, handle) == IntPtr.Zero) throw new InvalidOperationException($"format {format} was not taken");
        }

        _ = CloseClipboard();
    }

    private static unsafe Dictionary<uint, byte[]> All()
    {
        var all = new Dictionary<uint, byte[]>();
        for (var tries = 0; OpenClipboard(IntPtr.Zero) == 0 && tries < 200; tries++) Thread.Sleep(5);
        for (var format = EnumClipboardFormats(0); format != 0; format = EnumClipboardFormats(format))
        {
            if (format is 2 or 9) continue;
            var handle = GetClipboardData(format);
            var at = GlobalLock(handle);
            if (at is null) continue;
            all[format] = new ReadOnlySpan<byte>(at, (int)GlobalSize(handle)).ToArray();
            _ = GlobalUnlock(handle);
        }

        _ = CloseClipboard();
        return all;
    }

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowStationW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial IntPtr CreateWindowStation(string? name, uint flags, uint access, IntPtr security);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int SetProcessWindowStation(IntPtr station);

    [LibraryImport("user32.dll", EntryPoint = "CreateDesktopW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial IntPtr CreateDesktop(string name, string? device, IntPtr mode, uint flags, uint access, IntPtr security);

    [LibraryImport("user32.dll")]
    private static partial int SetThreadDesktop(IntPtr desktop);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetProcessWindowStation();

    [LibraryImport("user32.dll", EntryPoint = "GetUserObjectInformationW")]
    private static unsafe partial int GetUserObjectInformation(IntPtr thing, int kind, char* name, int size, out int needed);

    [LibraryImport("user32.dll")]
    private static partial int CountClipboardFormats();

    [LibraryImport("user32.dll")]
    private static partial uint EnumClipboardFormats(uint format);

    [LibraryImport("user32.dll")]
    private static partial int OpenClipboard(IntPtr window);

    [LibraryImport("user32.dll")]
    private static partial int CloseClipboard();

    [LibraryImport("user32.dll")]
    private static partial int EmptyClipboard();

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetClipboardData(uint format);

    [LibraryImport("user32.dll")]
    private static partial IntPtr SetClipboardData(uint format, IntPtr handle);

    [LibraryImport("user32.dll", EntryPoint = "RegisterClipboardFormatW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterClipboardFormat(string name);

    [LibraryImport("gdi32.dll")]
    private static unsafe partial IntPtr CreateBitmap(int width, int height, uint planes, uint bits, void* data);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr GlobalAlloc(uint flags, nuint size);

    [LibraryImport("kernel32.dll")]
    private static unsafe partial void* GlobalLock(IntPtr handle);

    [LibraryImport("kernel32.dll")]
    private static partial int GlobalUnlock(IntPtr handle);

    [LibraryImport("kernel32.dll")]
    private static partial nuint GlobalSize(IntPtr handle);
}
