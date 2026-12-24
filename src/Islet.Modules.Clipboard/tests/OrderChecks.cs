// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows.Controls;
using Islet.Core;

namespace Islet.Modules.Clipboard.Tests;

/// <summary>
/// Collecting and pasting in order, with a pretend clipboard, pretend windows and a clock that
/// is moved by hand. The other half, copies that really arrive, is in <see cref="OwnClipboard"/>.
/// </summary>
internal static class OrderChecks
{
    private const string Secret = "Quillfeather";

    /// <summary>A program that is pasted into, and everything round it.</summary>
    private sealed class Desk : TimeProvider
    {
        private readonly List<(TimeSpan When, Action What)> _later = [];
        private TimeSpan _now = TimeSpan.FromHours(1);

        public Desk() => Order = new PasteOrder(
            entry =>
            {
                if (!ClipboardIsFree) return false;
                OnClipboard = entry;
                return true;
            },
            (window, done) =>
            {
                Asked++;
                void Now()
                {
                    if (Takes) Pasted.Add((window, OnClipboard!.Text ?? $"[{OnClipboard.PictureInMemory!.Length}]"));
                    done(Takes);
                }

                if (Slow) Held = Now;
                else Now();
            },
            () => InFront,
            (when, what) => _later.Add((_now + when, what)),
            this);

        public PasteOrder Order { get; }

        public ClipboardEntry? OnClipboard { get; private set; }

        public List<(IntPtr Window, string What)> Pasted { get; } = [];

        public bool ClipboardIsFree { get; set; } = true;

        public bool Takes { get; set; } = true;

        public bool Slow { get; set; }

        public Action? Held { get; private set; }

        public int Asked { get; private set; }

        public IntPtr InFront { get; set; } = 7;

        public string All => string.Join('|', Pasted.Select(static p => p.What));

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _now.Ticks;

        public void Pass(double seconds)
        {
            var until = _now + TimeSpan.FromSeconds(seconds);
            while (_later.Where(l => l.When <= until).OrderBy(static l => l.When).FirstOrDefault() is { What: not null } next)
            {
                _later.Remove(next);
                _now = next.When;
                next.What();
            }

            _now = until;
        }

        public Desk Copy(params string[] things)
        {
            if (!Order.Collecting) Order.Toggle();
            foreach (var thing in things)
            {
                Pass(1);
                Order.Take(new ClipboardEntry { Text = thing });
            }

            return this;
        }

        /// <summary>One press, and as long as anybody takes to press again.</summary>
        public void Press()
        {
            Order.Next(InFront);
            Pass(0.5);
        }
    }

    public static void Run(Action<string, bool> check)
    {
        InOrder(check);
        Quickly(check);
        GoingBack(check);
        AllAtOnce(check);
        WhatGoesWrong(check);
        Collecting(check);
        Keys(check);
        TheModule(check);
        TheNotice(check);
    }

    private static void InOrder(Action<string, bool> check)
    {
        var desk = new Desk();
        check("before it is begun there is nothing", desk.Order is { IsOn: false, Count: 0 });
        desk.Order.Next(7);
        desk.Order.All(7);
        desk.Order.Back();
        check("and nothing can be pasted", desk.Asked == 0 && desk.OnClipboard is null);

        desk.Copy("one", "two", "three");
        check("three copies are three things, and nothing is pasted yet", desk.Order is { Collecting: true, Count: 3, Left: 3 } && desk.Pasted.Count == 0);
        desk.Press();
        check("a press pastes the first, and ends the collecting", desk.All == "one" && desk.Order is { Collecting: false, Left: 2 });
        desk.Order.Take(new ClipboardEntry { Text = "in between" });
        check("a copy in between is not part of the order", desk.Order.Count == 3);
        desk.Press();
        desk.Press();
        check("then the second and the third", desk.All == "one|two|three" && desk.Order.Ended);
        desk.Press();
        check("one press too many pastes nothing", desk.Asked == 3);
        desk.Pass(10);
        check("it ends by itself, and holds nothing", desk.Order is { IsOn: false, Count: 0, At: 0 });
    }

    private static void Quickly(Action<string, bool> check)
    {
        var desk = new Desk().Copy("a", "b", "c", "d");
        for (var i = 0; i < 4; i++) desk.Order.Next(7);
        check("four presses at once: the first goes, the others wait", desk.All == "a");
        desk.Pass(0.29);
        check("a program has time to read the clipboard before it changes", desk.All == "a");
        desk.Pass(3);
        check("and all four come, each one once", desk.All == "a|b|c|d");

        desk = new Desk().Copy("a", "b");
        for (var i = 0; i < 9; i++) desk.Order.Next(7);
        desk.Pass(3);
        check("no more than there are", desk.All == "a|b" && desk.Asked == 2);

        desk = new Desk().Copy("a", "b", "c");
        desk.Order.Next(7);
        desk.Order.Next(7);
        desk.InFront = 8;
        desk.Pass(3);
        check("pressed twice and then somewhere else: the second is not pasted there, nor behind", desk.All == "a" && desk.Order.Left == 2);

        desk = new Desk().Copy("a", "b", "c");
        desk.Order.Next(7);
        desk.Order.All(7);
        desk.Pass(1);
        check("all the rest straight after one", desk.All == "a|b\r\nc");
    }

    private static void GoingBack(Action<string, bool> check)
    {
        var desk = new Desk().Copy("a", "b", "c");
        desk.Press();
        desk.Press();
        desk.Order.Back();
        check("back one: the second is next again", desk.Order is { At: 1, Left: 2 });
        desk.Press();
        desk.Press();
        check("and goes in again", desk.All == "a|b|b|c");

        desk.Order.Back();
        desk.Pass(20);
        check("back after the last one keeps it open", desk.Order is { IsOn: true, Left: 1 });
        desk.Press();
        desk.Pass(20);
        check("until that is pasted too", !desk.Order.IsOn && desk.All == "a|b|b|c|c");

        desk = new Desk().Copy("a", "b", "c");
        desk.Press();
        desk.Order.All(7);
        desk.Pass(1);
        desk.Order.Back();
        check("back after pasting all is back to where that began", desk.Order.At == 1);
        desk.Order.Back();
        desk.Order.Back();
        check("and not further than the first", desk.Order.At == 0);
    }

    private static void AllAtOnce(Action<string, bool> check)
    {
        var desk = new Desk().Copy("a", "b\r\n", "two\r\nlines", "c");
        desk.Order.All(7);
        check("all, one per line, with no empty line for a copy that ended in one", desk.All == "a\r\nb\r\ntwo\r\nlines\r\nc" && desk.Order.Ended);

        desk = new Desk().Copy("a", "b", "c");
        desk.Press();
        desk.Order.All(7);
        check("what is pasted already is not pasted again", desk.All == "a|b\r\nc");

        desk = new Desk().Copy("a");
        desk.Order.Take(Picture(10));
        desk.Order.Take(Picture(11));
        desk.Order.All(7);
        check("pictures have no line, and that is said", desk.All == "a" && desk.Order.Message.StartsWith("2 pictures", StringComparison.Ordinal));

        desk = new Desk().Copy();
        desk.Order.Take(Picture(10));
        desk.Order.All(7);
        check("only pictures: nothing happens but words", desk.Asked == 0 && desk.Order is { Left: 1, Message.Length: > 0 });
        desk.Press();
        check("one at a time they can be pasted", desk.All == "[10]");
    }

    private static void WhatGoesWrong(Action<string, bool> check)
    {
        var desk = new Desk().Copy("a", "b");
        desk.ClipboardIsFree = false;
        desk.Press();
        check("another program has the clipboard: it is said, and no key is pressed", desk.Asked == 0 && desk.Order is { Left: 2, Message.Length: > 0 });
        desk.ClipboardIsFree = true;
        desk.Order.Next(IntPtr.Zero);
        check("no window: nor then", desk.Asked == 0 && desk.Order is { Left: 2, Message.Length: > 0 });
        desk.Takes = false;
        desk.Press();
        check("a window that went away: the same one is still next", desk.Pasted.Count == 0 && desk.Order is { Left: 2, Message.Length: > 0 });
        desk.Takes = true;
        desk.Press();
        check("and goes in the next time, with the words gone", desk.All == "a" && desk.Order.Message.Length == 0);

        desk = new Desk { Slow = true }.Copy("a", "b");
        desk.Order.Next(7);
        desk.Order.Cancel();
        desk.Copy("new");
        desk.Held!();
        check("cancelled while a paste is under way: the new list is not touched by it", desk.Order is { Count: 1, At: 0, Collecting: true });

        desk = new Desk().Copy("a", "b");
        desk.Press();
        desk.Order.Cancel();
        desk.Pass(20);
        check("cancelled halfway, it holds nothing and pastes nothing", desk.Order is { IsOn: false, Count: 0 } && desk.All == "a");
        foreach (var field in typeof(PasteOrder).GetFields(BindingFlags.NonPublic | BindingFlags.Instance))
            if (field.GetValue(desk.Order) is System.Collections.ICollection held) check($"nothing is left in {field.Name}", held.Count == 0);
    }

    private static void Collecting(Action<string, bool> check)
    {
        var desk = new Desk();
        desk.Order.Take(new ClipboardEntry { Text = "x" });
        desk.Order.LeaveOut(true);
        check("while it is off a copy is nobody's business", desk.Order is { IsOn: false, Message: "" });

        desk.Copy("same");
        desk.Pass(0.1);
        desk.Order.Take(new ClipboardEntry { Text = "same" });
        check("one copy that arrives twice is one", desk.Order.Count == 1);
        desk.Pass(1);
        desk.Order.Take(new ClipboardEntry { Text = "same" });
        check("the same thing copied again on purpose is two", desk.Order.Count == 2);

        desk.Order.LeaveOut(isPrivate: true);
        check("a private one is not collected, and it is said", desk.Order.Count == 2 && desk.Order.Message.Contains("private", StringComparison.Ordinal));
        desk.Copy("next");
        check("the words go with the next copy", desk.Order is { Count: 3, Message: "" });

        desk.Order.Toggle();
        check("stopping keeps what there is", desk.Order is { Collecting: false, Count: 3 });
        desk.Press();
        desk.Copy("later");
        check("collecting again adds to the end", desk.Order is { Collecting: true, Count: 4, At: 1 });

        desk = new Desk();
        desk.Order.Toggle();
        desk.Order.Toggle();
        check("begun and stopped with nothing copied, it is off", !desk.Order.IsOn);

        desk = new Desk().Copy("a");
        desk.Press();
        desk.Copy("b");
        check("begun again at the end, it is a new list", desk.Order is { Count: 1, At: 0 });
        desk.Pass(20);
        check("which the end of the old one does not close", desk.Order.IsOn);

        desk = new Desk().Copy([.. Enumerable.Range(0, PasteOrder.Most + 5).Select(static i => $"{i}")]);
        check("there is an end to how many", desk.Order.Count == PasteOrder.Most && desk.Order.Message.Length > 0);
        desk = new Desk().Copy();
        for (var i = 0; i < 5; i++) desk.Order.Take(Picture((int)(PasteOrder.MostBytes / 3) + i));
        check("and to how much", desk.Order.Count == 2 && desk.Order.Message.Length > 0);

        var kept = new ClipboardEntry { Text = "as copied" };
        desk = new Desk().Copy();
        desk.Order.Take(kept);
        kept.Text = "changed by the history";
        desk.Press();
        check("what the history does with its own does not matter", desk.All == "as copied");
    }

    /// <summary>What Windows is told to press, and how it leaves the keys that are held.</summary>
    private static void Keys(Action<string, bool> check)
    {
        const int Shift = 0xA0, Control = 0xA2, RightControl = 0xA3, Alt = 0xA4, RightAlt = 0xA5, Win = 0x5B, V = 0x56;
        foreach (var held in (int[][])[[], [Control], [Shift], [Alt], [Win], [Shift, Control, Alt], [RightControl, RightAlt], [Control, RightAlt], [Win, Shift], [Shift, Control, Alt, Win]])
        {
            var down = new HashSet<int>(held);
            var pastes = 0;
            var typed = 0;
            foreach (var (key, isDown) in Paster.KeysFor(held))
            {
                if (key == V && isDown)
                {
                    if (down.All(static k => k is Control or RightControl) && down.Count > 0) pastes++;
                    else typed++;
                }

                if (isDown) down.Add(key);
                else down.Remove(key);
            }

            check($"held {string.Join('+', held.Select(static k => k.ToString("X2", null)))}: one paste, nothing typed, and the keys are held as before", pastes == 1 && typed == 0 && down.SetEquals(held.Where(static k => k != Win)));
        }
    }

    private static void TheModule(Action<string, bool> check)
    {
        check("it is off until somebody asks for it", !new ClipboardOptions().PasteInOrder);
        var json = JsonSerializer.Serialize(new ClipboardOptions { PasteInOrder = true }, ClipboardOptionsJson.Default.ClipboardOptions);
        check("the choice is remembered", JsonSerializer.Deserialize(json, ClipboardOptionsJson.Default.ClipboardOptions)!.PasteInOrder);
        check("settings from before it can be read", !JsonSerializer.Deserialize("{ \"maxEntries\": 9 }", ClipboardOptionsJson.Default.ClipboardOptions)!.PasteInOrder);
        check("a picture in memory is never saved", !JsonSerializer.Serialize(new ClipboardEntry { Text = "t", PictureInMemory = [1, 2, 3] }).Contains("icture", StringComparison.Ordinal));

        var both = new[] { ClipboardModule.CollectKey, ClipboardModule.NextKey };
        check("its two shortcuts are two, and neither is a Windows key", both.Distinct().Count() == 2 && both.All(static k => !k.IsEmpty && (k.Modifiers & HotKeyModifiers.Windows) == 0));

        var module = new ClipboardModule();
        check("switched off, it offers no commands", !module.Commands().Any(static c => c.Id is "clipboard.collect" or "clipboard.next" or "clipboard.all"));

        // The sequence numbers another part of Islet leaves behind.
        try
        {
            AppContext.SetData(PassingThrough.Name, null);
            check("nobody else has used the clipboard", !PassingThrough.Has(5) && !PassingThrough.PutBack(4, 5));
            AppContext.SetData(PassingThrough.Name, new uint[] { 10, 0, 0 });
            check("while somebody does, every change is theirs, and what was there before is not", PassingThrough.Has(11) && PassingThrough.Has(99) && !PassingThrough.Has(10) && !PassingThrough.PutBack(10, 11));
            AppContext.SetData(PassingThrough.Name, new uint[] { 10, 14, 1 });
            check("afterwards only theirs", PassingThrough.Has(11) && PassingThrough.Has(14) && !PassingThrough.Has(15) && !PassingThrough.Has(10) && !PassingThrough.Has(9));
            check("and what was there is there again", PassingThrough.PutBack(10, 14) && !PassingThrough.PutBack(9, 14) && !PassingThrough.PutBack(10, 13));
            AppContext.SetData(PassingThrough.Name, new uint[] { uint.MaxValue - 1, 2, 1 });
            check("also where the numbers begin again", PassingThrough.Has(uint.MaxValue) && PassingThrough.Has(1) && !PassingThrough.Has(3));
            AppContext.SetData(PassingThrough.Name, "nonsense");
            check("anything else is nobody", !PassingThrough.Has(11));
        }
        finally
        {
            AppContext.SetData(PassingThrough.Name, null);
        }
    }

    private static void TheNotice(Action<string, bool> check)
    {
        var desk = new Desk();
        var asked = new List<bool>();
        desk.Order.Toggle();
        var notice = new PasteOrderNotice(desk.Order, static () => "Ctrl+Alt+Shift+V", asked.Add);
        desk.Order.Changed += notice.Refresh;
        try
        {
            check("with nothing copied it says what to do, and there is nothing to paste", Words(notice).Contains("Copy things", StringComparison.Ordinal) && Buttons(notice).Count(static b => b.IsEnabled) == 1);
            desk.Copy(Secret, Secret + " two", Secret + " three");
            check("it counts them", Words(notice).Contains("3 so far", StringComparison.Ordinal) && Words(notice).Contains("Ctrl+Alt+Shift+V", StringComparison.Ordinal));
            check("and never shows them", !Words(notice).Contains(Secret, StringComparison.Ordinal));
            desk.Press();
            check("how many are left", Words(notice).Contains("2 left", StringComparison.Ordinal) && Words(notice).Contains("Number 2 of 3", StringComparison.Ordinal) && Buttons(notice).All(static b => b.IsEnabled));
            desk.Press();
            desk.Press();
            check("and that it is done", Words(notice).Contains("All 3 pasted", StringComparison.Ordinal));
            check("every button says what it does to somebody who cannot see it", Buttons(notice).All(static b => System.Windows.Automation.AutomationProperties.GetName(b).Length > 5));
            foreach (var button in Buttons(notice).Take(2)) button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            check("the first button is for one and the second for all", asked is [false, true]);
        }
        finally
        {
            notice.Close();
        }

        check("none of it is in the log", !File.Exists(Log.FilePath) || !File.ReadAllText(Log.FilePath).Contains(Secret, StringComparison.Ordinal));
    }

    private static ClipboardEntry Picture(int size) => new() { Kind = ClipboardEntryKind.Image, PictureInMemory = new byte[size] };

    private static string Words(System.Windows.DependencyObject from) => string.Join('\n', Below(from).OfType<TextBlock>().Select(static t => t.Text));

    private static List<Button> Buttons(System.Windows.DependencyObject from) => [.. Below(from).OfType<Button>()];

    private static IEnumerable<System.Windows.DependencyObject> Below(System.Windows.DependencyObject from) =>
        System.Windows.LogicalTreeHelper.GetChildren(from).OfType<System.Windows.DependencyObject>().SelectMany(static child => Below(child).Prepend(child));
}
