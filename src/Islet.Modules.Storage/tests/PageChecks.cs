// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Islet.Core;

namespace Islet.Modules.Storage.Tests;

/// <summary>The module and its two pages, in a window far off the screen where they need one.</summary>
internal static partial class Checks
{
    private static IEnumerable<T> All<T>(DependencyObject under, bool hidden = false) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(under).OfType<DependencyObject>())
        {
            if (!hidden && child is UIElement { Visibility: not Visibility.Visible }) continue;
            if (child is T found) yield return found;
            foreach (var deeper in All<T>(child, hidden)) yield return deeper;
        }
    }

    private static void Press(DependencyObject page, string label)
    {
        var button = All<Button>(page).FirstOrDefault(b => (string)b.Content == label && b.IsEnabled);
        Check($"there is “{label}” to press", button is not null, string.Join(", ", All<Button>(page).Select(static b => $"{b.Content}{(b.IsEnabled ? "" : " (off)")}")));
        button?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump();
    }

    private static string Said(DependencyObject page) => string.Join(" / ", All<TextBlock>(page).Select(static t => t.Text));

    private static string Shown(Pair pair) => string.Join(", ", pair.List.Shown.Select(static i => i.Name));

    private static StorageModule Module(PretendBin? bin = null, Func<Func<(IReadOnlyList<ProcessRow>, MemoryLists?)>>? memory = null) => new()
    {
        OpenPlaces = Anywhere,
        Recycler = bin ?? new PretendBin(),
        OpenMemory = memory ?? (static () => static () => ([], null)),
    };

    private static Window Around(FrameworkElement view)
    {
        var window = new Window
        {
            Content = view, Width = 800, Height = 900, Left = -30000, Top = -30000, WindowStyle = WindowStyle.None,
            ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
        };
        window.Show();
        Pump();
        return window;
    }

    private static DiskView Looked(StorageView view, string folder)
    {
        var disk = view.Disk!;
        disk.Choose(folder);
        disk.Begin();
        Check("it looks through and ends", PumpUntil(() => disk.Scan is { Finished.IsCompleted: true }));
        Pump();
        return disk;
    }

    private static void ModuleChecks()
    {
        var module = Module();
        Is("off until somebody wants it", (module.EnabledByDefault, module.Id), (false, "storage"));
        var commands = module.Commands().ToList();
        Is("two commands", string.Join(" ", commands.Select(static c => c.Id)), "storage.disk storage.memory");

        var view = (StorageView)module.CreateWorkspaceView();
        Check("switched off, the page says so and holds nothing", Said(view).Contains("This is switched off", StringComparison.Ordinal) && view.Disk is null && view.Memory is null);
        module.Start();
        Pump();
        Check("switched on, the open page wakes up", view.Disk is not null && !Said(view).Contains("This is switched off", StringComparison.Ordinal));

        var opened = "";
        Is("the command opens the page", (commands[1].Run!(new ModuleCommandContext(0, id => opened = id)), opened), (null, "storage"));
        Pump();
        Check("at what it said", view.Memory is not null);
        Check("and so does a page made after it", ((StorageView)module.CreateWorkspaceView()).Memory is not null);
        module.Stop();
        Pump();
        Check("switched off again, it lets go", view.Disk is null && view.Memory is null);
    }

    private static void DiskPageChecks()
    {
        var box = Box();
        Make(box, @"films\one.mp4", 6);
        Make(box, @"films\series\two.mkv", 3);
        Make(box, @"photos\three.jpg", 2);
        Make(box, "notes.txt", 1);
        File.SetLastAccessTimeUtc(Path.Combine(box, @"photos\three.jpg"), DateTime.UtcNow.AddYears(-3));
        File.SetLastWriteTimeUtc(Path.Combine(box, @"photos\three.jpg"), DateTime.UtcNow.AddYears(-3));
        File.SetCreationTimeUtc(Path.Combine(box, @"photos\three.jpg"), DateTime.UtcNow.AddYears(-3));

        var module = Module();
        module.Start();
        var view = (StorageView)module.CreateWorkspaceView();
        Check("nothing is looked at by itself", view.Disk!.Scan is null && !Said(view).Contains("WHAT TAKES THE SPACE", StringComparison.Ordinal));
        Check("for clearing caches it points to Upkeep", Said(view).Contains("the Disk space page in Upkeep", StringComparison.Ordinal));
        var window = Around(view);
        var disk = Looked(view, box);
        var again = All<Button>(disk).Single(static b => (string)b.Content == "Look again");
        disk.Choose(Path.GetTempPath());
        Is("another place has not been looked at yet, and the button says so", (string)again.Content, "Look at it");
        disk.Choose(box);
        Is("back at the one on show it is again", (string)again.Content, "Look again");
        Check("it says what it found", Said(disk).Contains("Done: 4 files in 3 folders, 768 KB.", StringComparison.Ordinal), Said(disk));
        Is("folders and files, biggest first", Shown(disk.Pair), "films, photos, notes.txt");
        Is("the map has the same", string.Join(", ", disk.Pair.Map.Places.Select(static p => p.Item.Name)), "films, photos, notes.txt");
        Check("and they have room on it", disk.Pair.Map.Places.All(static p => p.Place.Width > 0 && p.Place.Height > 0));
        Check("each row can be read out", disk.Pair.List.Items.OfType<ListBoxItem>().All(static r => AutomationProperties.GetName(r).Length > 0) && disk.Pair.List.Shown.First().Spoken == "films, 576 KB, 2 files, 75%", disk.Pair.List.Shown.First().Spoken);

        disk.Pair.Map.Press(disk.Pair.Map.Places[0].Item);
        Is("pressed on the map, it goes in", Shown(disk.Pair), "one.mp4, series");
        disk.Pair.List.SelectedIndex = 1;
        Key(disk.Pair.List, System.Windows.Input.Key.Enter);
        Is("Enter in the list does too", Shown(disk.Pair), "two.mkv");
        Is("the way back out is there", string.Join(" ", All<Button>(disk).Select(static b => AutomationProperties.GetName(b)).Where(static n => n.StartsWith("Back to", StringComparison.Ordinal))), $"Back to {Path.GetFileName(box)} Back to films");
        Key(disk.Pair.List, System.Windows.Input.Key.Back);
        Is("Backspace goes up one", Shown(disk.Pair), "one.mp4, series");
        Press(disk, Path.GetFileName(box));
        Is("and the first button to the top", Shown(disk.Pair), "films, photos, notes.txt");

        disk.Pick(DiskList.BigFiles);
        Is("largest files", Shown(disk.Pair), "one.mp4, two.mkv, three.jpg, notes.txt");
        disk.Pick(DiskList.BigFolders);
        Is("largest folders", Shown(disk.Pair), "films, series, photos");
        disk.Pick(DiskList.Old);
        Is("not touched for a year", Shown(disk.Pair), "three.jpg");
        disk.Pick(DiskList.Kinds);
        Is("by kind", Shown(disk.Pair), "Video, Pictures, Documents");
        disk.Go(disk.Pair.List.Shown.First());
        Is("into a kind", Shown(disk.Pair), "one.mp4, two.mkv");
        Press(disk, "All kinds");
        Is("and out", Shown(disk.Pair), "Video, Pictures, Documents");
        disk.Pick(DiskList.BigFolders);
        disk.Go(disk.Pair.List.Shown.Last());
        Is("from another list into the folder itself", Shown(disk.Pair), "three.jpg");
        window.Close();
    }

    private static void Key(UIElement on, Key key)
    {
        on.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(on)!, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
        Pump();
    }

    private static void RemovePageChecks()
    {
        var box = Box();
        Make(box, @"old\a.zip", 4);
        Make(box, @"keep\b.zip", 2);
        Make(box, "c.iso", 9);
        var bin = new PretendBin();
        var module = Module(bin);
        module.Start();
        var view = (StorageView)module.CreateWorkspaceView();
        var window = Around(view);
        var disk = Looked(view, box);
        Button Move() => All<Button>(disk).Single(static b => ((string)b.Content).StartsWith("Move to", StringComparison.Ordinal));
        Check("nothing is chosen, so there is nothing to move", !Move().IsEnabled);

        disk.Pair.List.SelectedIndex = 1;
        Pump();
        Is("on the map it is marked too", disk.Pair.Map.Selected, disk.Pair.List.Current!.Key);
        Press(disk, "Move to the Recycle Bin…");
        Check("first it is looked at", PumpUntil(() => disk.Working.IsCompleted) && disk.Question is not null, disk.Said);
        Check("then asked, with how much, how many and which", disk.Question!.Contains("1 file in it, 256 KB", StringComparison.Ordinal) && disk.Question.Contains(Path.Combine(box, "old"), StringComparison.Ordinal) && disk.Question.Contains("put it back", StringComparison.Ordinal), disk.Question);
        Check("the keyboard is on the harmless answer", window.IsActive is false || Keyboard.FocusedElement is Button { Content: "Cancel" });
        Press(disk, "Cancel");
        Is("Cancel leaves it", (disk.Question, bin.Sent.Count), (null, 0));

        Press(disk, "Move to the Recycle Bin…");
        PumpUntil(() => disk.Working.IsCompleted);
        disk.Pair.List.SelectedIndex = 0;
        Pump();
        Is("choosing something else takes the question back", disk.Question, null);
        disk.Remove();
        Pump();
        Is("and then there is nothing to say yes to", bin.Sent.Count, 0);

        disk.Pair.List.SelectedIndex = 1;
        Press(disk, "Move to the Recycle Bin…");
        PumpUntil(() => disk.Working.IsCompleted);
        Press(disk, "Move it to the Recycle Bin");
        Check("moved", PumpUntil(() => disk.Working.IsCompleted) && bin.Sent.SequenceEqual([Path.Combine(box, "old")]), string.Join(" ", bin.Sent));
        Is("it is off the page, and the page says where it is", (Shown(disk.Pair), disk.Said), ("c.iso, keep", "It is in the Recycle Bin. Emptying that gives 256 KB back."));
        Check("what is on the way out is still on the drive", disk.Notes.Any(static n => n.StartsWith("256 KB went to the Recycle Bin", StringComparison.Ordinal)), string.Join(" / ", disk.Notes));

        disk.Pair.List.SelectedIndex = 0;
        bin.Full = "The bin is full.";
        Press(disk, "Move to the Recycle Bin…");
        PumpUntil(() => disk.Working.IsCompleted);
        Is("a refusal is said, and there is no question", (disk.Said, disk.Question, bin.Sent.Count), ("This stays where it is. The bin is full.", null, 1));
        window.Close();
    }

    private static void ForgetChecks()
    {
        var box = Box();
        Make(box, @"private\diary.txt");
        var module = Module();
        module.Start();
        var view = (StorageView)module.CreateWorkspaceView();
        var window = Around(view);
        var tree = Kept(view, box);
        Collect();
        Check("while the window is open it is there", tree.IsAlive);
        window.Hide();
        Pump();
        Check("once the window is closed the page is gone", view.Disk is null);
        Collect();
        Check("and what was found with it", !tree.IsAlive);
        window.Show();
        Pump();
        Check("opened again it starts from nothing", view.Disk is { Scan: null });
        window.Close();
        Check("and nothing was written down", !Directory.EnumerateFiles(Log.Directory).Any(static f => Path.GetFileName(f) != "log.txt"));

        // In a method of its own, so that nothing here holds on to it.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static WeakReference Kept(StorageView view, string folder) => new(Looked(view, folder).Scan!.Tree);

        static void Collect()
        {
            for (var i = 0; i < 3; i++)
            {
                Pump();
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }
    }

    private static void MemoryPageChecks()
    {
        var reads = 0;
        var more = 0L;
        var module = Module(memory: () => () =>
        {
            Interlocked.Increment(ref reads);
            return ([Row(1, 0, "web.exe", 500 + more), Row(2, 1, "web.exe", 300), Row(3, 0, "mail.exe", 200), Row(9, 0, "Memory Compression", 400, path: false)], new MemoryLists(4000 * Mega, 600 * Mega, 1000 * Mega, 4096 * Mega));
        });
        module.Start();
        var view = (StorageView)module.CreateWorkspaceView();
        view.Show(StoragePage.Memory);
        Pump();
        Is("not in a window, it reads nothing", reads, 0);
        var window = Around(view);
        var page = view.Memory!;
        Check("in one, it does", PumpUntil(() => page.Now is not null));
        Is("programs and all the rest, biggest first", Shown(page.Pair), "Files kept ready, Windows itself, and what is shared, Web, Free, Compressed memory, Mail");
        Is("the map is all of the memory", page.Pair.List.Shown.Sum(static i => i.Weight), 4000 * Mega);
        Check("and how it adds up is below", Said(page).Contains("1000 MB", StringComparison.Ordinal) && Said(page).Contains("2.3 GB of 3.9 GB in use", StringComparison.Ordinal), Said(page));

        page.Pair.List.SelectedIndex = 2;
        Pump();
        Check("a program with no window cannot be asked to close, but its file can be shown", Said(page).Contains("It has no window to close", StringComparison.Ordinal)
            && All<Button>(page).Select(static b => b.IsEnabled).SequenceEqual([false, true]));
        more = 900;
        var row = page.Pair.List.SelectedItem;
        var before = reads;
        Check("it looks again by itself", PumpUntil(() => page.Now!.Programs > 1500 * Mega));
        Check("the same row is still chosen, though it has moved up", ReferenceEquals(row, page.Pair.List.SelectedItem) && page.Pair.List.SelectedIndex == 0 && reads > before, $"{page.Pair.List.SelectedIndex}");
        page.Pair.List.SelectedItem = page.Pair.List.Items.OfType<ListBoxItem>().Single(static r => AutomationProperties.GetName(r).StartsWith("Windows itself", StringComparison.Ordinal));
        Pump();
        Check("Windows itself is explained, and nothing can be done to it", Said(page).Contains("The rest of what is in use", StringComparison.Ordinal) && All<Button>(page).All(static b => !b.IsEnabled));

        view.Show(StoragePage.Disk);
        Pump();
        Is("on the other tab it stops", page.IsFollowing, false);
        view.Show(StoragePage.Memory);
        Pump();
        Is("and goes on when it is back", page.IsFollowing, true);
        window.Hide();
        Pump();
        Is("with the window closed it stops, and is let go of", (page.IsFollowing, view.Memory), (false, null));
        PumpUntil(static () => false, 0.3);
        before = reads;
        PumpUntil(static () => false, 2.6);
        Is("for good", reads, before);
        window.Close();

        // One that says nothing.
        module = Module();
        module.Start();
        view = (StorageView)module.CreateWorkspaceView();
        view.Show(StoragePage.Memory);
        window = Around(view);
        Check("when Windows says nothing the page says that", PumpUntil(() => Said(view).Contains("Windows did not say", StringComparison.Ordinal)));
        window.Close();

        // One that breaks.
        module = Module(memory: static () => static () => throw new InvalidOperationException("no"));
        module.Start();
        view = (StorageView)module.CreateWorkspaceView();
        view.Show(StoragePage.Memory);
        window = Around(view);
        Check("a reading that breaks stops the page and nothing else", PumpUntil(() => !view.Memory!.IsFollowing));
        window.Close();
    }

    /// <summary>The figures come again every second or two, under somebody who has scrolled down to look for one.</summary>
    private static void ScrollChecks()
    {
        static List<Item> Sixty(Func<int, long> weight) => [.. Enumerable.Range(0, 60).Select(i => new Item($"k{i}", $"n{i}", weight(i), "")).OrderByDescending(static i => i.Weight)];

        var list = new ItemList("a list") { Height = 300 };
        var window = Around(list);
        list.Show(Sixty(static i => 1000 - i));
        Pump();
        var scroll = Scroller(list)!;
        scroll.ScrollToVerticalOffset(20);
        Pump();
        Is("scrolled down to the twentieth", scroll.VerticalOffset, 20.0);

        for (var round = 0; round < 6; round++)
        {
            var now = round;
            list.Show(Sixty(i => 1000 - i + ((i * 7 + now * 13) % 5 * 3)));
            Pump();
        }

        void Wheel()
        {
            var over = (UIElement)list.Items[(int)scroll.VerticalOffset + 1];
            over.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = UIElement.MouseWheelEvent });
            Pump();
        }

        scroll.ScrollToTop();
        Pump();
        var places = new List<double>();
        for (var turn = 0; turn < 4; turn++)
        {
            Wheel();
            places.Add(scroll.VerticalOffset);
            list.Show(Sixty(i => 1000 - i + turn), mayMove: turn % 2 == 0);
            Pump();
        }

        Is("every turn of the wheel moves it", string.Join(" ", places), "3 6 9 12");
        scroll.ScrollToVerticalOffset(20);
        Pump();
        Is("figures that change places above do not scroll the list", scroll.VerticalOffset, 20.0);

        list.Show([new Item("new", "new", 5000, ""), .. Sixty(static i => 1000 - i)]);
        Pump();
        Is("nor does one that is new at the top", scroll.VerticalOffset, 20.0);

        // Part of how the list is drawn, and so not among what is in it.
        static ScrollViewer? Scroller(DependencyObject under)
        {
            for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(under); i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(under, i);
                if ((child as ScrollViewer ?? Scroller(child)) is { } found) return found;
            }

            return null;
        }

        string Top() => ((ItemList.Row)list.Items[(int)scroll.VerticalOffset]).Item.Key;
        var top = Top();
        list.Show(Sixty(static i => 1000 - i), mayMove: false);
        Pump();
        Is("with the pointer on it, the row at the top stays there when one above goes", Top(), top);
        list.Show([new Item("new", "new", 5000, ""), new Item("too", "too", 4000, ""), .. Sixty(static i => 1000 - i)], mayMove: false);
        Pump();
        Is("  and when two come", Top(), top);
        list.Show([new Item("a", "a", 2, ""), new Item("b", "b", 1, "")]);
        Pump();
        Check("a list that is short now begins at its beginning", scroll.VerticalOffset == 0, $"{scroll.VerticalOffset}");
        window.Close();
    }

    /// <summary>What a screen reader has to go by.</summary>
    private static void NameChecks()
    {
        var box = Box();
        Make(box, @"a\b.zip", 2);
        var module = Module(memory: static () => static () => ([Row(1, 0, "web.exe", 500)], new MemoryLists(4000 * Mega, 600 * Mega, 1000 * Mega, 0)));
        module.Start();
        var view = (StorageView)module.CreateWorkspaceView();
        var window = Around(view);
        var disk = Looked(view, box);
        disk.Pick(DiskList.Old);
        Unnamed("the disk page", view);
        view.Show(StoragePage.Memory);
        PumpUntil(() => view.Memory!.Now is not null);
        Unnamed("the memory page", view);
        Check("the map says what it is and that the list has the same", new[] { disk.Pair.Map, view.Memory!.Pair.Map }.All(static m => System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(m).GetName().Contains("list beside it", StringComparison.Ordinal)));
        window.Close();

        static void Unnamed(string page, DependencyObject under)
        {
            var controls = All<Control>(under, hidden: true).Where(static c => c is ButtonBase or Selector or ListBoxItem or ComboBoxItem or ProgressBar).ToList();
            var without = controls.Where(static c => AutomationProperties.GetName(c).Length == 0 && c is not ComboBoxItem { Content: string { Length: > 0 } }).Select(static c => c.GetType().Name).ToList();
            Check($"{page}: every one of {controls.Count} controls has a name", controls.Count > 5 && without.Count == 0, string.Join(", ", without));
        }
    }
}
