// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Islet.Core;

namespace Islet.Modules.TextTools;

/// <summary>
/// The clipboard, by Windows' own functions. .NET's keep only the kinds of content they
/// know, and what goes back here has to be what was there, whoever made it.
/// </summary>
internal sealed unsafe partial class Pc
{
    /// <summary>More than a photograph. It is held in memory twice while the text is read.</summary>
    internal const long MostKept = 64_000_000;

    /// <summary>A program may make its content only when it is asked for, and take its time.</summary>
    private static readonly TimeSpan KeepPatience = TimeSpan.FromSeconds(2);

    /// <summary>How long a program gets to copy something.</summary>
    private static readonly TimeSpan CopyPatience = TimeSpan.FromMilliseconds(700);

    /// <summary>How long a program gets to take what is pasted.</summary>
    private static readonly TimeSpan PastePatience = TimeSpan.FromSeconds(2.5);

    /// <summary>Some look at it several times over, first for one kind of content and then for another.</summary>
    private static readonly TimeSpan AfterTaken = TimeSpan.FromMilliseconds(150), AfterKey = TimeSpan.FromMilliseconds(400);

    private const uint Text = 1, Bitmap = 2, MetafilePicture = 3, Dib = 8, Palette = 9, UnicodeText = 13, EnhancedMetafile = 14, DibV5 = 17;

    /// <summary>Asks every history not to keep it: Windows' own, by its three names, and the older name that other programs look for. Not translated: they are names.</summary>
    private static readonly string[] Marks =
        ["ExcludeClipboardContentFromMonitorProcessing", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard", "Clipboard Viewer Ignore"];

    public uint Sequence => GetClipboardSequenceNumber();

    public bool WaitForCopy(uint before)
    {
        // Told by Windows at the moment it happens. Whoever keeps a history is told then too.
        var told = false;
        using var window = new Hidden(message => told |= message == ClipboardUpdate);
        _ = AddClipboardFormatListener(window.Handle);
        var began = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(began) < CopyPatience)
        {
            if (Sequence != before && (told || Stopwatch.GetElapsedTime(began) > CopyPatience / 2)) break;
            Hidden.Answer(20);
        }

        _ = RemoveClipboardFormatListener(window.Handle);
        return Sequence != before;
    }

    public KeepResult Keep(out Kept? kept)
    {
        kept = null;
        using var window = new Hidden(null);
        if (!Open(window.Handle)) return KeepResult.Busy;

        var formats = new List<(uint, byte[])>();
        var pictures = new List<(uint, IntPtr)>();
        var good = false;
        try
        {
            var began = Stopwatch.GetTimestamp();
            var all = new List<uint>();
            for (var format = EnumClipboardFormats(0); format != 0; format = EnumClipboardFormats(format)) all.Add(format);

            var size = 0L;
            foreach (var format in all)
            {
                switch (format)
                {
                    // Windows makes each of these from another one that is there too.
                    case Bitmap when all.Contains(Dib) || all.Contains(DibV5):
                    case Dib when all.IndexOf(DibV5) is >= 0 and var other && other < all.IndexOf(Dib):
                    case DibV5 when all.IndexOf(Dib) is >= 0 and var first && first < all.IndexOf(DibV5):
                    case MetafilePicture:
                    case Palette:

                    // Only for the window that put them there.
                    case >= 0x80 and <= 0x8E:
                    case >= 0x200 and <= 0x3FF:
                        continue;
                }

                var name = NameOf(format);

                // Files that exist only as a promise by the program that copied them, such as out of a mail or a zip.
                if (name is "FileContents" or "FileGroupDescriptorW" or "FileGroupDescriptor") return KeepResult.CannotPutBack;

                // The program's own object, which goes with the program and not with the content.
                if (name is "DataObject" or "Ole Private Data") continue;

                if (Stopwatch.GetElapsedTime(began) > KeepPatience) return KeepResult.CannotPutBack;
                var handle = GetClipboardData(format);
                if (handle == IntPtr.Zero) continue;

                if (format is Bitmap or EnhancedMetafile)
                {
                    var copy = format == Bitmap ? CopyImage(handle, 0, 0, 0, 0) : CopyEnhMetaFile(handle, null);
                    if (copy != IntPtr.Zero) pictures.Add((format, copy));
                    continue;
                }

                size += (long)GlobalSize(handle);
                if (size > MostKept) return KeepResult.CannotPutBack;
                formats.Add((format, Bytes(handle)));
            }

            kept = new Kept(formats, pictures);
            good = true;
            return KeepResult.Kept;
        }
        finally
        {
            CloseClipboard();
            if (!good) LetGo(new Kept([], pictures));
        }
    }

    public bool Swap(Kept kept, out string? text)
    {
        text = null;
        using var window = new Hidden(null);
        if (!Open(window.Handle)) return false;
        try
        {
            if (!IsWholeLine())
            {
                var handle = GetClipboardData(UnicodeText);
                if (handle != IntPtr.Zero) text = TextIn(Bytes(handle));
            }

            Restore(kept);
            return true;
        }
        finally
        {
            CloseClipboard();
        }
    }

    public void LetGo(Kept kept)
    {
        foreach (var (format, handle) in kept.Pictures)
        {
            // Those that went back belong to Windows, and are not in here any more.
            _ = format == Bitmap ? DeleteObject(handle) : DeleteEnhMetaFile(handle);
        }
    }

    /// <summary>With the clipboard open. What was empty stays empty, without marks.</summary>
    private static void Restore(Kept kept)
    {
        _ = EmptyClipboard();
        if (kept.Formats.Count == 0 && kept.Pictures.Count == 0) return;

        var there = new HashSet<uint>();
        foreach (var (format, data) in kept.Formats)
        {
            Put(format, data);
            there.Add(format);
        }

        foreach (var (format, handle) in kept.Pictures)
        {
            // A copy, so that this can be done again, and so that letting go is always right.
            var copy = format == Bitmap ? CopyImage(handle, 0, 0, 0, 0) : CopyEnhMetaFile(handle, null);
            if (copy == IntPtr.Zero || SetClipboardData(format, copy) != IntPtr.Zero) continue;
            _ = format == Bitmap ? DeleteObject(copy) : DeleteEnhMetaFile(copy);
        }

        foreach (var mark in Marks)
        {
            // One that its owner put there says what its owner meant.
            var format = RegisterClipboardFormat(mark);
            if (!there.Contains(format)) Put(format, new byte[4]);
        }
    }

    public bool Copy(string text)
    {
        using var window = new Hidden(null);
        if (!Open(window.Handle)) return false;
        try
        {
            return EmptyClipboard() && Put(UnicodeText, BytesOf(text));
        }
        finally
        {
            CloseClipboard();
        }
    }

    public Offered Offer(string text, Kept kept, Func<bool> paste)
    {
        var (pressed, taken, takenByOther) = (0L, 0L, false);
        var data = BytesOf(text);

        // The text is handed over only when a program asks for it, which is how it is known
        // that the paste has happened and that the old content can go back.
        using var window = new Hidden(message =>
        {
            if (message != RenderFormat) return;
            Put(UnicodeText, data);
            GetWindowThreadProcessId(GetOpenClipboardWindow(), out var asking);
            _ = GetWindowThreadProcessId(GetForegroundWindow(), out var front);

            // A clipboard manager that does not mind the marks may ask before the program does.
            if (Volatile.Read(ref pressed) == 0 || (asking != 0 && asking != front)) takenByOther = true;
            else taken = Stopwatch.GetTimestamp();
        });

        if (!Open(window.Handle)) return Offered.NotOffered;
        _ = EmptyClipboard();
        foreach (var mark in Marks) Put(RegisterClipboardFormat(mark), new byte[4]);
        _ = SetClipboardData(UnicodeText, IntPtr.Zero);
        CloseClipboard();

        // On another thread, because this one has to go on answering while it happens. The
        // program that is asked something may itself be waiting for what is on the clipboard.
        var going = Task.Run(() =>
        {
            var done = paste();
            if (done) Volatile.Write(ref pressed, Stopwatch.GetTimestamp());
            return done;
        });
        while (!going.IsCompleted) Hidden.Answer(5);

        var result = Offered.NotOffered;
        if (going.Result)
        {
            while (true)
            {
                Hidden.Answer(10);
                var since = Stopwatch.GetElapsedTime(pressed);
                if (taken != 0 && since > AfterKey && Stopwatch.GetElapsedTime(taken) > AfterTaken)
                {
                    result = Offered.Taken;
                    break;
                }

                // Once another program has had it, nobody has to ask any more, and there is only the clock.
                if (takenByOther && since > 2 * AfterKey)
                {
                    result = Offered.Taken;
                    break;
                }

                if (since <= PastePatience) continue;
                result = Offered.NotTaken;
                break;
            }
        }

        // While this window still has the clipboard, or what another program put there is lost.
        if (!Open(window.Handle))
        {
            Log.Write("text-tools: the clipboard could not be put back");
            return result;
        }

        if (GetClipboardOwner() == window.Handle) Restore(kept);
        CloseClipboard();
        return result;
    }

    // ---- what is on it ----

    /// <summary>
    /// Two editors copy the whole line when nothing is selected, and each leaves a note of
    /// it. That line is not something the person chose.
    /// </summary>
    private static bool IsWholeLine()
    {
        if (IsClipboardFormatAvailable(RegisterClipboardFormat("VisualStudioEditorOperationsLineCutCopyClipboardTag"))) return true;
        // Not translated: what Chromium calls it.
        var custom = RegisterClipboardFormat("Chromium Web Custom MIME Data Format");
        if (!IsClipboardFormatAvailable(custom)) return false;
        var handle = GetClipboardData(custom);
        return handle != IntPtr.Zero && Encoding.Unicode.GetString(Bytes(handle)).Contains("\"isFromEmptySelection\":true", StringComparison.Ordinal);
    }

    /// <summary>Up to the nought at its end. What is after that is whatever was in memory.</summary>
    internal static string TextIn(byte[] data)
    {
        var text = Encoding.Unicode.GetString(data);
        var end = text.IndexOf('\0', StringComparison.Ordinal);
        return end < 0 ? text : text[..end];
    }

    private static byte[] BytesOf(string text) => Encoding.Unicode.GetBytes(text + "\0");

    private static byte[] Bytes(IntPtr handle)
    {
        var size = (int)GlobalSize(handle);
        var from = GlobalLock(handle);
        if (from is null) return [];
        try
        {
            return new ReadOnlySpan<byte>(from, size).ToArray();
        }
        finally
        {
            _ = GlobalUnlock(handle);
        }
    }

    private static bool Put(uint format, byte[] data)
    {
        // Of nothing at all Windows makes no handle that it would then take.
        var handle = GlobalAlloc(Movable | Zeroed, (nuint)Math.Max(1, data.Length));
        if (handle == IntPtr.Zero) return false;
        var to = GlobalLock(handle);
        data.CopyTo(new Span<byte>(to, data.Length));
        _ = GlobalUnlock(handle);
        if (SetClipboardData(format, handle) != IntPtr.Zero) return true;
        _ = GlobalFree(handle);
        return false;
    }

    private static string NameOf(uint format)
    {
        if (format < 0xC000) return "";
        var name = stackalloc char[128];
        return new string(name, 0, GetClipboardFormatName(format, name, 128));
    }

    /// <summary>One program at a time has it open, for a moment as a rule.</summary>
    private static bool Open(IntPtr window)
    {
        var began = Stopwatch.GetTimestamp();
        while (!OpenClipboard(window))
        {
            if (Stopwatch.GetElapsedTime(began).TotalSeconds > 1) return false;
            Thread.Sleep(1);
        }

        return true;
    }

    /// <summary>
    /// A window that is never seen. Windows wants to know who has the clipboard, and tells
    /// this one when somebody asks for the text. Made, used and closed on one thread.
    /// </summary>
    private sealed partial class Hidden : IDisposable
    {
        private readonly Action<uint>? _hear;

        internal IntPtr Handle { get; }

        internal Hidden(Action<uint>? hear)
        {
            _hear = hear;
            Handle = CreateWindowEx(0, "STATIC", null, 0, 0, 0, 0, 0, MessageOnly, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (hear is null || Handle == IntPtr.Zero) return;
            _own = Hear;
            _before = SetWindowLongPtr(Handle, WindowProcedure, Marshal.GetFunctionPointerForDelegate(_own));
        }

        private readonly Procedure? _own;
        private readonly IntPtr _before;

        private delegate IntPtr Procedure(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        private IntPtr Hear(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
        {
            _hear!(message);
            return CallWindowProc(_before, window, message, wParam, lParam);
        }

        /// <summary>Lets the messages in for a while. Returns as soon as there was one.</summary>
        internal static void Answer(uint milliseconds)
        {
            _ = MsgWaitForMultipleObjectsEx(0, null, milliseconds, AnyInput, 0);
            Message message;
            while (PeekMessage(&message, IntPtr.Zero, 0, 0, Remove) != 0) _ = DispatchMessage(&message);
        }

        public void Dispose()
        {
            _ = DestroyWindow(Handle);
            GC.KeepAlive(_own);
        }

        private static readonly IntPtr MessageOnly = new(-3);
        private const int WindowProcedure = -4;
        private const uint AnyInput = 0x04FF;
        private const uint Remove = 1;

        [StructLayout(LayoutKind.Sequential)]
        private struct Message
        {
            public IntPtr Window;
            public uint Kind;
            public IntPtr W, L;
            public uint Time;
            public int X, Y, Private;
        }

        [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16)]
        private static partial IntPtr CreateWindowEx(uint exStyle, string kind, string? title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr module, IntPtr data);

        [LibraryImport("user32.dll")]
        private static partial int DestroyWindow(IntPtr window);

        [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        private static partial IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);

        [LibraryImport("user32.dll", EntryPoint = "CallWindowProcW")]
        private static partial IntPtr CallWindowProc(IntPtr procedure, IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [LibraryImport("user32.dll")]
        private static partial uint MsgWaitForMultipleObjectsEx(uint count, IntPtr* handles, uint milliseconds, uint wake, uint flags);

        [LibraryImport("user32.dll", EntryPoint = "PeekMessageW")]
        private static partial int PeekMessage(Message* message, IntPtr window, uint first, uint last, uint remove);

        [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")]
        private static partial IntPtr DispatchMessage(Message* message);
    }

    // ---- Windows' part ----

    private const uint RenderFormat = 0x0305;
    private const uint ClipboardUpdate = 0x031D;
    private const uint Movable = 0x0002;
    private const uint Zeroed = 0x0040;

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenClipboard(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseClipboard();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EmptyClipboard();

    [LibraryImport("user32.dll")]
    private static partial uint EnumClipboardFormats(uint format);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsClipboardFormatAvailable(uint format);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetClipboardData(uint format);

    [LibraryImport("user32.dll")]
    private static partial IntPtr SetClipboardData(uint format, IntPtr handle);

    [LibraryImport("user32.dll")]
    private static partial int AddClipboardFormatListener(IntPtr window);

    [LibraryImport("user32.dll")]
    private static partial int RemoveClipboardFormatListener(IntPtr window);

    [LibraryImport("user32.dll")]
    private static partial uint GetClipboardSequenceNumber();

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetClipboardOwner();

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetOpenClipboardWindow();

    [LibraryImport("user32.dll", EntryPoint = "RegisterClipboardFormatW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterClipboardFormat(string name);

    [LibraryImport("user32.dll", EntryPoint = "GetClipboardFormatNameW")]
    private static partial int GetClipboardFormatName(uint format, char* name, int length);

    [LibraryImport("user32.dll")]
    private static partial IntPtr CopyImage(IntPtr image, uint kind, int width, int height, uint flags);

    [LibraryImport("gdi32.dll", EntryPoint = "CopyEnhMetaFileW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr CopyEnhMetaFile(IntPtr picture, string? file);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteEnhMetaFile(IntPtr picture);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteObject(IntPtr thing);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr GlobalAlloc(uint flags, nuint size);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr GlobalFree(IntPtr handle);

    [LibraryImport("kernel32.dll")]
    private static partial void* GlobalLock(IntPtr handle);

    [LibraryImport("kernel32.dll")]
    private static partial int GlobalUnlock(IntPtr handle);

    [LibraryImport("kernel32.dll")]
    private static partial nuint GlobalSize(IntPtr handle);
}
