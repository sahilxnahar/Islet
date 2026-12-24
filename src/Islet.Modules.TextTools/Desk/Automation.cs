// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.TextTools;

/// <summary>
/// Asks the program that has the keyboard about its text through UI Automation, which is
/// what a screen reader uses. By hand, for the few questions there are: the library that
/// .NET has for it is several megabytes and an older version.
/// </summary>
internal static unsafe partial class Automation
{
    /// <summary>A program that is busy may not answer at all, and somebody is waiting for a bar.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(1.5);

    /// <summary>For one that has begun to answer, and has a whole book selected.</summary>
    private static readonly TimeSpan More = TimeSpan.FromSeconds(4);

    private static readonly Guid Cuia = new("FF48DBA4-60EF-4201-AA87-54103EEF594E");
    private static readonly Guid IidAutomation = new("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE");
    private static readonly Guid IidText = new("32EBA289-3583-42C9-9C59-3B6D9A1E9B6A");
    private static readonly Guid IidValue = new("A94CD8B1-0844-4CD6-9D2D-0537AB1399E9");

    private const int TextPattern = 10014, ValuePattern = 10002, IsReadOnlyText = 40015;

    /// <summary>
    /// Those that say it when nothing is selected. A browser or an editor drawn in one may
    /// have a selection of its own that it does not speak of, so those are tried with a copy.
    /// </summary>
    private static readonly string[] Reliable = ["Win32", "WPF", "XAML", "WinForm", "DirectUI"];

    internal static Field? Ask(Target target)
    {
        if (OldPassword(target.Thread)) return new Field("", true, [], null, true, []);

        var answering = new StrongBox<bool>();
        var asked = Task.Run(() => Look(answering));
        try
        {
            if (asked.Wait(Patience) || (Volatile.Read(ref answering.Value) && asked.Wait(More))) return asked.Result;
        }
        catch (AggregateException ex)
        {
            Log.Write($"text-tools: a program could not be asked about its text ({ex.InnerException?.GetType().Name})");
            return null;
        }

        Log.Write("text-tools: a program did not say what is selected");
        return null;
    }

    private static Field? Look(StrongBox<bool> answering)
    {
        IntPtr automation = IntPtr.Zero, element = IntPtr.Zero;
        try
        {
            if (CoCreateInstance(in Cuia, IntPtr.Zero, 1, in IidAutomation, out automation) < 0) return null;
            if (Get(automation, 8, out element) < 0 || element == IntPtr.Zero) return null;

            int password;
            if (((delegate* unmanaged<IntPtr, int*, int>)Method(element, 35))(element, &password) < 0) return null;
            var id = IdOf(element);
            if (password != 0) return new Field(id, true, [], null, true, []);

            Volatile.Write(ref answering.Value, true);
            var frame = StringOf(element, 40);
            var pattern = PatternOf(automation, element);
            if (pattern == IntPtr.Zero) return new Field(id, false, [], IsWritable(element), false, []);
            try
            {
                var (texts, where, writable) = Selected(pattern);
                return new Field(id, false, texts, writable ?? IsWritable(element), Array.IndexOf(Reliable, frame) >= 0, where);
            }
            finally
            {
                Marshal.Release(pattern);
            }
        }
        finally
        {
            Release(element);
            Release(automation);
        }
    }

    /// <summary>On the element that has the keyboard, or on one that it is a part of: a paragraph has it from its document.</summary>
    private static IntPtr PatternOf(IntPtr automation, IntPtr element)
    {
        var pattern = IntPtr.Zero;
        if (As(element, TextPattern, in IidText, out pattern) >= 0 && pattern != IntPtr.Zero) return pattern;
        if (Get(automation, 14, out var walker) < 0 || walker == IntPtr.Zero) return IntPtr.Zero;

        var at = element;
        Marshal.AddRef(at);
        try
        {
            for (var steps = 0; steps < 6; steps++)
            {
                IntPtr up;
                if (((delegate* unmanaged<IntPtr, IntPtr, IntPtr*, int>)Method(walker, 3))(walker, at, &up) < 0 || up == IntPtr.Zero) return IntPtr.Zero;
                Marshal.Release(at);
                at = up;
                if (As(at, TextPattern, in IidText, out pattern) >= 0 && pattern != IntPtr.Zero) return pattern;
            }

            return IntPtr.Zero;
        }
        finally
        {
            Release(at);
            Marshal.Release(walker);
        }
    }

    private static (List<string> Texts, List<ScreenRect> Where, bool? Writable) Selected(IntPtr pattern)
    {
        var texts = new List<string>();
        var where = new List<ScreenRect>();
        bool? writable = null;
        if (Get(pattern, 5, out var ranges) < 0 || ranges == IntPtr.Zero) return (texts, where, null);

        try
        {
            int count;
            if (((delegate* unmanaged<IntPtr, int*, int>)Method(ranges, 3))(ranges, &count) < 0) return (texts, where, null);

            // A table with a hundred columns selected is a hundred pieces. That is enough of them.
            for (var i = 0; i < Math.Min(count, 100); i++)
            {
                IntPtr range;
                if (((delegate* unmanaged<IntPtr, int, IntPtr*, int>)Method(ranges, 4))(ranges, i, &range) < 0 || range == IntPtr.Zero) continue;
                try
                {
                    IntPtr text;
                    if (((delegate* unmanaged<IntPtr, int, IntPtr*, int>)Method(range, 12))(range, Grabber.Longest + 1, &text) < 0 || text == IntPtr.Zero) continue;
                    var said = Marshal.PtrToStringBSTR(text);
                    Marshal.FreeBSTR(text);
                    if (said.Length == 0) continue;
                    texts.Add(said);
                    where.AddRange(Rectangles(range));
                    writable ??= IsWritableText(range);
                }
                finally
                {
                    Marshal.Release(range);
                }
            }

            return (texts, where, writable);
        }
        finally
        {
            Marshal.Release(ranges);
        }
    }

    private static List<ScreenRect> Rectangles(IntPtr range)
    {
        var found = new List<ScreenRect>();
        SafeArray* array;
        if (((delegate* unmanaged<IntPtr, SafeArray**, int>)Method(range, 10))(range, &array) < 0 || array is null) return found;
        if (array->Dimensions == 1 && array->ElementSize == sizeof(double))
        {
            var numbers = new ReadOnlySpan<double>(array->Data, (int)array->Count);
            for (var i = 0; i + 3 < numbers.Length && found.Count < 500; i += 4)
            {
                if (numbers[i + 2] < 1 || numbers[i + 3] < 1 || !double.IsFinite(numbers[i] + numbers[i + 1])) continue;
                found.Add(new ScreenRect((int)numbers[i], (int)numbers[i + 1], (int)(numbers[i] + numbers[i + 2]), (int)(numbers[i + 1] + numbers[i + 3])));
            }
        }

        _ = SafeArrayDestroy(array);
        return found;
    }

    private static bool? IsWritableText(IntPtr range)
    {
        Variant value = default;
        if (((delegate* unmanaged<IntPtr, int, Variant*, int>)Method(range, 9))(range, IsReadOnlyText, &value) < 0) return null;

        // Anything but a yes or a no is "partly" or "I do not know".
        bool? writable = value.Kind == 11 ? (short)value.Value == 0 : null;
        _ = VariantClear(&value);
        return writable;
    }

    private static bool? IsWritable(IntPtr element)
    {
        if (As(element, ValuePattern, in IidValue, out var value) < 0 || value == IntPtr.Zero) return null;
        int readOnly;
        var known = ((delegate* unmanaged<IntPtr, int*, int>)Method(value, 5))(value, &readOnly) >= 0;
        Marshal.Release(value);
        return known ? readOnly == 0 : null;
    }

    private static string IdOf(IntPtr element)
    {
        SafeArray* array;
        if (((delegate* unmanaged<IntPtr, SafeArray**, int>)Method(element, 4))(element, &array) < 0 || array is null) return "";
        var id = array->Dimensions == 1 && array->ElementSize == sizeof(int) ? string.Join('.', new ReadOnlySpan<int>(array->Data, (int)array->Count).ToArray()) : "";
        _ = SafeArrayDestroy(array);
        return id;
    }

    private static string StringOf(IntPtr element, int slot)
    {
        if (Get(element, slot, out var text) < 0 || text == IntPtr.Zero) return "";
        var said = Marshal.PtrToStringBSTR(text);
        Marshal.FreeBSTR(text);
        return said;
    }

    private static int Get(IntPtr self, int slot, out IntPtr value)
    {
        IntPtr got = IntPtr.Zero;
        var result = ((delegate* unmanaged<IntPtr, IntPtr*, int>)Method(self, slot))(self, &got);
        value = got;
        return result;
    }

    private static int As(IntPtr element, int pattern, in Guid iid, out IntPtr made)
    {
        IntPtr got = IntPtr.Zero;
        int result;
        fixed (Guid* id = &iid) result = ((delegate* unmanaged<IntPtr, int, Guid*, IntPtr*, int>)Method(element, 14))(element, pattern, id, &got);
        made = got;
        return result;
    }

    private static void Release(IntPtr thing)
    {
        if (thing != IntPtr.Zero) Marshal.Release(thing);
    }

    private static void* Method(IntPtr self, int slot) => (*(void***)self)[slot];

    // ---- the older kind of password box ----

    /// <summary>Asked for as well, because this answer comes from Windows and not from the program.</summary>
    private static bool OldPassword(uint thread)
    {
        var info = new GuiThread { Size = sizeof(GuiThread) };
        if (GetGUIThreadInfo(thread, &info) == 0 || info.Focus == IntPtr.Zero) return false;
        if (!Pc.ClassOf(info.Focus).Contains("Edit", StringComparison.OrdinalIgnoreCase)) return false;
        if ((GetWindowLong(info.Focus, Style) & PasswordStyle) != 0) return true;

        // Some mask what is typed without saying so in the style.
        _ = SendMessageTimeout(info.Focus, GetPasswordChar, IntPtr.Zero, IntPtr.Zero, AbortIfHung, 100, out var mask);
        return mask != IntPtr.Zero;
    }

    /// <summary>Only the older kind of program has one that Windows knows of.</summary>
    internal static ScreenRect? Caret(uint thread)
    {
        var info = new GuiThread { Size = sizeof(GuiThread) };
        if (GetGUIThreadInfo(thread, &info) == 0 || info.Caret == IntPtr.Zero || info.Bottom <= info.Top) return null;
        var corner = new Point { X = info.Left, Y = info.Top };
        return ClientToScreen(info.Caret, &corner) == 0 ? null : new ScreenRect(corner.X, corner.Y, corner.X + Math.Max(1, info.Right - info.Left), corner.Y + info.Bottom - info.Top);
    }

    private const int Style = -16;
    private const int PasswordStyle = 0x0020;
    private const uint GetPasswordChar = 0x00D2;
    private const uint AbortIfHung = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThread
    {
        public int Size, Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SafeArray
    {
        public ushort Dimensions, Features;
        public uint ElementSize, Locks;
        public void* Data;
        public uint Count;
        public int Lowest;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Variant
    {
        public ushort Kind, One, Two, Three;
        public long Value;
        public IntPtr More;
    }

    [LibraryImport("user32.dll")]
    private static partial int GetGUIThreadInfo(uint thread, GuiThread* info);

    [LibraryImport("user32.dll")]
    private static partial int ClientToScreen(IntPtr window, Point* point);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static partial int GetWindowLong(IntPtr window, int index);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static partial IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid kind, IntPtr outer, int context, in Guid iid, out IntPtr made);

    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayDestroy(SafeArray* array);

    [LibraryImport("oleaut32.dll")]
    private static partial int VariantClear(Variant* variant);
}
