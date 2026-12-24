// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Presenter.Tests;

internal static partial class Checks
{
    /// <summary>A keyboard: which keys are down, and which write something with Ctrl and Alt.</summary>
    private sealed class PretendKeys : IKeyFacts
    {
        internal HashSet<int> Down { get; } = [];

        internal HashSet<int> Writing { get; } = [];

        public bool IsHeld(int key) => Down.Contains(key);

        public bool Writes(int key, int scan, bool shift) => Writing.Contains(key);
    }

    /// <summary>Presses keys as Windows tells of them, and says what would be shown.</summary>
    private sealed class Typist
    {
        internal PretendKeys Keys { get; } = new();

        private readonly KeyRule _rule;

        internal Typist() => _rule = new KeyRule(Keys);

        internal string? Down(int key, bool extended = false)
        {
            foreach (var same in Same(key, extended)) Keys.Down.Add(same);
            return _rule.Heard(key, 0, extended, true);
        }

        internal string? Up(int key, bool extended = false)
        {
            foreach (var same in Same(key, extended)) Keys.Down.Remove(same);
            return _rule.Heard(key, 0, extended, false);
        }

        internal string? With(int[] held, int key, bool extended = false)
        {
            foreach (var one in held) Down(one);
            var shown = Down(key, extended);
            Up(key, extended);
            foreach (var one in held) Up(one);
            return shown;
        }

        private static int[] Same(int key, bool extended) => key switch
        {
            0x10 => [0x10, 0xA0],
            0x11 => [0x11, extended ? 0xA3 : 0xA2],
            0x12 => [0x12, extended ? 0xA5 : 0xA4],
            _ => [key],
        };
    }

    private static void KeyChecks()
    {
        const int shift = 0x10, control = 0x11, alt = 0x12, win = 0x5B;

        var typist = new Typist();
        var shown = 0;
        for (var key = 0; key < 256; key++)
        {
            if (key is shift or control or alt or win or 0x5C or (>= 0xA0 and <= 0xA5)) continue;
            if (typist.With([], key) is not null) shown++;
            if (typist.With([shift], key) is not null) shown++;
        }

        Check("no key is shown by itself or with Shift, not one of them", shown == 0, $"{shown}");

        Check("Ctrl and C", typist.With([control], 'C') == "Ctrl+C");
        Check("Ctrl, Shift and Escape", typist.With([control, shift], 0x1B) == "Ctrl+Shift+Escape");
        Check("Alt and Tab", typist.With([alt], 0x09) == "Alt+Tab");
        Check("Windows and E", typist.With([win], 'E') == "Win+E");
        Check("Ctrl, Alt and Delete-like combinations that write nothing", typist.With([control, alt], 'K') == "Ctrl+Alt+K");
        Check("the keys in between are shown neither", typist.Down(control) is null && typist.Down(shift) is null && typist.Up(shift) is null && typist.Up(control) is null);
        Check("and typing goes on unseen afterwards", typist.With([], 'S') is null);

        // The right Alt key: a German or Polish keyboard writes @ and ż with it.
        typist = new Typist();
        typist.Down(control);
        typist.Down(alt, extended: true);
        Check("AltGr and Q is typing", typist.Down('Q') is null);
        typist = new Typist();
        typist.Down(alt, extended: true);
        Check("and so is the right Alt by itself", typist.Down('L') is null);

        typist = new Typist();
        typist.Keys.Writing.Add('Q');
        Check("Ctrl and Alt with a key that writes is typing too", typist.With([control, alt], 'Q') is null);
        Check("while the same key with Ctrl is a shortcut", typist.With([control], 'Q') == "Ctrl+Q");

        Check("Alt and numbers on the pad write a character", typist.With([alt], 0x61) is null);
        Check("also without Num Lock", typist.With([alt], 0x23) is null);
        Check("but Alt and the arrow between them is a shortcut", typist.With([alt], 0x25, extended: true) == "Alt+Left");

        // Released while a program run as administrator was in front: nobody told us.
        typist = new Typist();
        typist.Down(control);
        typist.Keys.Down.Clear();
        Check("a Ctrl that was let go unseen is not believed", typist.Down('P') is null);
        typist.Down(control);
        typist.Up('P');
        Check("until it is pressed again", typist.Down('P') == "Ctrl+P");

        typist = new Typist();
        typist.Keys.Down.Add(0xA2);
        Check("a Ctrl that was never heard of is not believed either", typist.Down('P') is null);

        typist = new Typist();
        Check("letters sent by a program that types are not shown", typist.With([control], 0xE7) is null);
        Check("nor a key that has no name", typist.With([control], 0x97) is null);
    }

    private static void InUseChecks()
    {
        var desk = new Dictionary<IntPtr, WindowFacts>
        {
            [1] = new("Notepad", true, false, 0, IntPtr.Zero),
            [2] = new("#32770", true, false, 0, 1),
            [3] = new("Shell_TrayWnd", true, false, 0, IntPtr.Zero),
            [4] = new("Progman", true, false, 0, IntPtr.Zero),
            [5] = new("Chrome", true, true, 0, IntPtr.Zero),
            [6] = new("HwndWrapper", true, false, NativeMethods.WsExNoActivate | NativeMethods.WsExToolWindow, IntPtr.Zero),
            [7] = new("HwndWrapper", true, false, 0, 8),
            [8] = new("Hidden owner", false, false, 0, IntPtr.Zero),
            [9] = new("Loop", true, false, 0, 10),
            [10] = new("Loop", true, false, 0, 9),
            [11] = new("#32770", true, false, 0, 2),
        };
        IntPtr? Behind(int window) => InUse.BehindWhich(window, w => desk[w]);

        Check("the sheet goes behind the window in use", Behind(1) == 1);
        Check("behind a window and the question it asks, so both are bright", Behind(2) == 1 && Behind(11) == 1);
        Check("the Start menu and the taskbar change nothing", Behind(3) is null);
        Check("nor does a moment with no window at all", Behind(0) is null);
        Check("with the desktop in front nothing is dimmed", Behind(4) == IntPtr.Zero);
        Check("nor with a window that is minimised", Behind(5) == IntPtr.Zero);
        Check("our own toolbar is not a window in use", Behind(6) is null);
        Check("an owner nobody sees does not count", Behind(7) == 7);
        Check("windows that own each other do not hang it", Behind(9) is not null);
    }
}
