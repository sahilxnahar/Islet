// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;

namespace Islet.Modules.Storage.Tests;

/// <summary>The arithmetic: how the map is divided, how programs are put together and how memory adds up.</summary>
internal static partial class Checks
{
    private static void MapChecks()
    {
        var into = new Rect(10, 20, 600, 400);
        var random = new Random(7);
        foreach (var (what, weights) in new (string, long[])[]
        {
            ("the example from the paper", [6, 6, 4, 3, 2, 2, 1]), ("one", [5]), ("two", [1, 1]), ("one huge and many tiny", [1_000_000, .. Enumerable.Repeat(1L, 50)]),
            ("sizes of a drive", [.. Enumerable.Range(0, 60).Select(_ => (long)(Math.Pow(random.NextDouble(), 6) * 1e12) + 1).OrderDescending()]),
        })
        {
            var places = Treemap.Divide(weights, into);
            double all = weights.Sum();
            var wrong = weights.Zip(places).Max(p => Math.Abs((p.Second.Width * p.Second.Height) - (p.First / all * into.Width * into.Height)));
            Check($"{what}: each has the area it is due", wrong < 0.01, $"{wrong:0.000} off");
            Check("inside, and none on top of another", places.All(p => p.Left >= into.Left - 0.001 && p.Top >= into.Top - 0.001 && p.Right <= into.Right + 0.001 && p.Bottom <= into.Bottom + 0.001) && !Overlap(places));
        }

        var paper = Treemap.Divide([6, 6, 4, 3, 2, 2, 1], new Rect(0, 0, 6, 4));
        Is("the paper's own picture", string.Join(" ", paper.Take(4).Select(static p => $"{p.X:0.##},{p.Y:0.##},{p.Width:0.##},{p.Height:0.##}")), "0,0,3,2 0,2,3,2 3,0,1.71,2.33 4.71,0,1.29,2.33");
        Check("nearly square", paper.Max(static p => Math.Max(p.Width / p.Height, p.Height / p.Width)) < 2.8);

        Is("nothing gets nothing", (Treemap.Divide([], into).Length, Treemap.Divide([0, 0], into)[0].Width, Treemap.Divide([5, 0, -3], into)[2].Width), (0, 0.0, 0.0));
        Is("no room is no room", Treemap.Divide([3, 2], new Rect(0, 0, 0, 50))[0], default);
        Is("with nothing after it, one still fills the map", Treemap.Divide([5, 0], into)[0], into);

        // On the map itself: drawn anew for another size, and what is pressed is what is there.
        var map = new MapView("");
        map.Show([new Item("a", "a", 30, ""), new Item("b", "b", 10, "") { Opens = true }]);
        map.Measure(new Size(400, 200));
        map.Arrange(new Rect(0, 0, 400, 200));
        Is("placed once it has a size", (map.Places[0].Place.Width, map.Places[1].Place.Width), (300.0, 100.0));
        map.Measure(new Size(200, 200));
        map.Arrange(new Rect(0, 0, 200, 200));
        Is("and again when it gets another", (map.Places[0].Place.Width, map.Places[1].Place.Width), (150.0, 50.0));
        var pressed = "";
        map.Chosen += i => pressed += $"chosen {i.Key} ";
        map.Opened += i => pressed += $"opened {i.Key} ";
        foreach (var (item, _) in map.Places) map.Press(item);
        Is("a press chooses, or goes in where there is an inside", pressed, "chosen a opened b ");
    }

    private static bool Overlap(Rect[] places)
    {
        for (var i = 0; i < places.Length; i++)
            for (var j = i + 1; j < places.Length; j++)
                if (Rect.Intersect(places[i], places[j]) is { IsEmpty: false, Width: > 0.001, Height: > 0.001 }) return true;
        return false;
    }

    private static void FoldChecks()
    {
        var items = Enumerable.Range(1, 100).Select(static i => new Item($"{i}", $"{i}", 1000 / i, "")).ToList();
        var folded = Item.Fold(items, 10, 0);
        Is("the first ten and the rest as one", (folded.Count, folded[^1].Name, folded[^1].Weight), (11, "90 smaller ones", items.Skip(10).Sum(static i => i.Weight)));
        Is("by how small they are", Item.Fold([new("a", "a", 1000, ""), new("b", "b", 1, ""), new("c", "c", 1, "")], 10, 0.01).Count, 2);
        Is("one left over is shown as itself", Item.Fold([new("a", "a", 1000, ""), new("b", "b", 1, "")], 10, 0.01)[1].Key, "b");
        Is("what nobody could look at is not hidden among the small ones", Item.Fold([new("a", "a", 9, ""), new("b", "b", 0, "") { SizeText = "not known" }, new("c", "c", 0, "")], 1, 0)[1].Detail, "Not all of them could be looked at");
        Is("nothing", Item.Fold([], 10, 0.1).Count, 0);
    }

    private static void WordingChecks()
    {
        foreach (var (bytes, said) in new[] { (0L, "0 bytes"), (1L, "1 byte"), (1023L, "1023 bytes"), (1024L, "1.0 KB"), (10_239L, "10 KB"), (1_048_575L, "1.0 MB"), (1L << 40, "1.0 TB"), (-2048L, "−2.0 KB") })
            Is($"{bytes}", Wording.Size(bytes), said);
        var now = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        foreach (var (days, said) in new[] { (0, "0 days ago"), (1, "1 day ago"), (59, "59 days ago"), (61, "2 months ago"), (729, "24 months ago"), (800, "2 years ago"), (-5, "0 days ago") })
            Is($"{days} days", Wording.Ago(now.AddDays(-days).ToFileTimeUtc(), now), said);
        Is("a file with no time", Wording.Ago(0, now), "time unknown");
        Is("shares", (Wording.Share(1, 3), Wording.Share(1, 1000), Wording.Share(0, 5), Wording.Share(1, 0)), ("33%", "under 1%", "0%", ""));
    }

    // ---- programs ----

    private const long Mega = 1 << 20;

    private static ProcessRow Row(int id, int parent, string name, long mega, long started = 0, bool path = true) =>
        new(id, parent, started == 0 ? id : started, name, path ? $@"C:\Apps\{name}" : null, mega * Mega);

    private static void GroupChecks()
    {
        static string Of(string path) => System.IO.Path.GetFileNameWithoutExtension(path).ToUpperInvariant();
        string Grouped(params ProcessRow[] rows) => string.Join(", ", Programs.Group(rows, Of).Programs.Select(static p => $"{p.Name} {p.Private / Mega} [{string.Join(' ', p.Ids)}]"));

        Is("many processes of one program are one", Grouped(Row(1, 0, "web.exe", 50), Row(2, 1, "web.exe", 30), Row(3, 9, "mail.exe", 60)), "WEB 80 [1 2], MAIL 60 [3]");
        Is("the same name somewhere else is another program", Grouped(Row(1, 0, "a.exe", 5), new ProcessRow(2, 0, 1, "a.exe", @"D:\a.exe", 3 * Mega)), "A 5 [1], A 3 [2]");
        Is("capitals do not matter", Grouped(Row(1, 0, "a.exe", 5), new ProcessRow(2, 0, 1, "A.EXE", @"c:\apps\A.EXE", 3 * Mega)), "A 8 [1 2]");
        Is("a helper counts with the one it works for, through others", Grouped(Row(1, 0, "chat.exe", 10), Row(2, 1, "msedgewebview2.exe", 100), Row(3, 2, "msedgewebview2.exe", 200)), "CHAT 310 [1 2 3]");
        Is("but not with one that only started it", Grouped(Row(1, 0, "svchost.exe", 10), Row(2, 1, "msedgewebview2.exe", 100)), "MSEDGEWEBVIEW2 100 [2], SVCHOST 10 [1]");
        Is("nor with one that has its parent's number and is younger", Grouped(Row(1, 0, "new.exe", 10, started: 99), Row(2, 1, "conhost.exe", 7)), "NEW 10 [1], CONHOST 7 [2]");
        Is("two helpers that are each other's parent end", Grouped(Row(1, 2, "conhost.exe", 1, started: 5), Row(2, 1, "conhost.exe", 1, started: 5)), "CONHOST 2 [1 2]");

        var (programs, compressed) = Programs.Group([Row(4, 0, "System", 1, path: false), Row(100, 4, "Registry", 9, path: false), Row(200, 4, "Memory Compression", 700, path: false), Row(300, 4, "vmmemWSL", 900, path: false), Row(301, 1, "thing.exe", 3, path: false)], Of);
        Is("Windows' own are not programs, and what is squeezed is by itself", (string.Join(", ", programs.Select(static p => p.Name)), compressed / Mega), ("Virtual machines, such as Linux on Windows, Thing", 700L));
        Is("a program cannot call itself that", Programs.IsCompressed(Row(9, 0, "Memory Compression", 1)), false);
    }

    private static void AddUpChecks()
    {
        var lists = new MemoryLists(16000, 1000, 3000, 16384);
        Is("Windows itself is the rest", MemoryNow.From(lists, 5000, 2000), new MemoryNow(16000, 5000, 5000, 2000, 3000, 1000, 384));
        foreach (var (what, now) in new[]
        {
            ("as usual", MemoryNow.From(lists, 5000, 2000)), ("programs that come to more than there is", MemoryNow.From(lists, 50_000, 2000)), ("squeezed that does", MemoryNow.From(lists, 5, 90_000)),
            ("a cache that does", MemoryNow.From(lists with { Cache = 99_000 }, 5, 5)), ("nothing free", MemoryNow.From(lists with { Free = 0, Cache = 0 }, 1, 1)),
        }) Check($"{what}: the parts are the whole, and none is less than nothing", now.Programs + now.System + now.Compressed + now.Cache + now.Free == now.Total && new[] { now.Programs, now.System, now.Compressed, now.Cache, now.Free, now.KeptForDevices }.All(static p => p >= 0), $"{now}");
        Is("less said to be installed than there is", MemoryNow.From(lists with { Installed = 0 }, 1, 1).KeptForDevices, 0L);
    }

    private static void ThisPcChecks()
    {
        var table = new ProcessTable();
        var rows = table.Read();
        var me = rows.SingleOrDefault(static r => r.Id == Environment.ProcessId);
        Check("this process is in the list, with its file and what it uses", me.Path?.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) == true && me.Private > Mega, $"{me.Path is not null}, {me.Private}");
        Check("so are those of Windows, which nobody else may open", rows.Count > 20 && rows.Any(static r => r.Name == "csrss.exe" && r is { Private: > 0, Path: not null }));
        Check("a second look finds the same file", table.Read().Single(static r => r.Id == Environment.ProcessId).Path == me.Path);
        var lists = MemoryNow.Lists();
        Check("Windows says where its memory is", lists is { Total: > 0, Cache: >= 0, Free: >= 0 } l && l.Cache + l.Free < l.Total);
        Is("an ordinary program's name is the one in its file", new ProgramNames().Of(System.IO.Path.Combine(Environment.SystemDirectory, "notepad.exe")) is { Length: > 0 } and not "notepad.exe", true);
        Is("a file that is gone is called by its name", new ProgramNames().Of(@"C:\nowhere\thing.exe"), "Thing");
    }

    // ---- asking one to close ----

    private static void CloseChecks()
    {
        static ProgramUse Use(string path, params int[] ids) => new(path, "It", path, 1, ids);
        Check("not Islet", Closer.WhyNot(Use(@"C:\a.exe", Environment.ProcessId), 1)?.Contains("Islet itself", StringComparison.Ordinal) == true);
        Check("not what shows the task bar", Closer.WhyNot(Use(@"C:\Windows\explorer.exe", 1), 5)?.Contains("Windows shows on the screen", StringComparison.Ordinal) == true);
        Check("not one with no window", Closer.WhyNot(Use(@"C:\a.exe", 1), 0)?.Contains("no window", StringComparison.Ordinal) == true);
        Is("any other", Closer.WhyNot(Use(@"C:\a.exe", 1), 1), null);

        // Number 4 is always Windows' own and never has a window, whatever the page thought it was.
        var (asked, said) = Closer.Ask(Use(@"C:\a.exe", 4), static () => [new ProcessRow(4, 0, 0, "b.exe", @"C:\b.exe", 1)]);
        Check("a number that is another program's by now is not asked", !asked && said.Contains("no window", StringComparison.Ordinal), said);

        // A window of our own, in this process, far off the screen.
        var window = new Window { Width = 100, Height = 100, Left = -30000, Top = -30000, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.ToolWindow, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        Is("a window is found by its process", Closer.WindowsOf(new HashSet<int> { Environment.ProcessId }).Count, 1);
        window.Hide();
        Is("one that does not show is none", Closer.WindowsOf(new HashSet<int> { Environment.ProcessId }).Count, 0);
        window.Close();
    }
}
