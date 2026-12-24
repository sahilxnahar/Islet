// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.FolderRules;

namespace Islet.Modules.FolderRules.Tests;

/// <summary>
/// Headless checks for Folder rules. Safe to run while Islet is live: every file is one that was
/// made here, and the Recycle Bin is a folder beside them.
/// </summary>
internal static partial class Checks
{
    private static int _passed;
    private static int _failed;

    /// <summary>A folder of our own, gone at the end with the throwaway data folder it is in.</summary>
    private static string Folder { get; } = Directory.CreateDirectory(Path.Combine(Log.Directory, "files")).FullName;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-GB");

        // As it is inside a WPF application, where everything here is called from.
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());

        Action[] sections =
        [
            FitChecks, MoveChecks, RenameChecks, TakenNameChecks, LeftAloneChecks, InUseChecks, BelowChecks, PlaceChecks, MoveToChecks,
            BetweenChecks, CircleChecks, OnceChecks, RecycleChecks, UndoChecks, NoUndoChecks, PowerCutChecks, HistoryChecks,
            LimitChecks, AllowChecks, DamagedChecks, KeeperChecks, AgainChecks, ApprovedChecks, WrongChecks, ModuleChecks, PageChecks, SourceChecks,
        ];

        // "2/3" for the second third of them, so that they can be run side by side. Each run has
        // a data folder of its own.
        var (part, parts) = args is [{ Length: 3 } which] && which[1] == '/' ? (which[0] - '0', which[2] - '0') : (1, 1);
        for (var i = part - 1; i < sections.Length; i += parts) Run(sections[i]);

        Console.WriteLine();
        Console.WriteLine(_failed == 0 ? $"All {_passed} checks passed." : $"{_passed} passed, {_failed} FAILED.");
        if (_failed > 0)
            foreach (var log in Directory.GetFiles(Log.Directory, "log.txt")) Console.WriteLine(File.ReadAllText(log));

        return _failed == 0 ? 0 : 1;
    }

    private static void Run(Action section)
    {
        var began = Stopwatch.GetTimestamp();
        Console.WriteLine();
        Console.WriteLine(section.Method.Name);
        try
        {
            section();
        }
        catch (Exception ex)
        {
            Check($"{section.Method.Name} ran to the end", false, ex.ToString());
        }

        Console.WriteLine($"        ({Stopwatch.GetElapsedTime(began).TotalSeconds:0.0} s)");
    }

    private static void Check(string what, bool ok, string? saw = null)
    {
        if (ok) _passed++;
        else _failed++;

        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}{(ok || saw is null ? "" : $"  — saw: {saw}")}");
    }

    private static void Is<T>(string what, T saw, T wanted) => Check(what, EqualityComparer<T>.Default.Equals(saw, wanted), $"{saw}, wanted {wanted}");

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    private static bool PumpUntil(Func<bool> so, double seconds = 20)
    {
        for (var began = Stopwatch.GetTimestamp(); !so(); Thread.Sleep(5))
        {
            if (Stopwatch.GetElapsedTime(began).TotalSeconds > seconds) return false;
            Pump();
        }

        return true;
    }

    private static void PumpFor(double seconds) => PumpUntil(static () => false, seconds);

    // ---- a folder, a clock and a bin of our own ----

    private static int _box;

    /// <summary>A new empty folder for each thing that is checked.</summary>
    private static string Box(string name = "in")
    {
        var path = Path.Combine(Folder, (++_box).ToString(CultureInfo.InvariantCulture), name);
        Directory.CreateDirectory(path);
        return path;
    }

    private static string Make(string folder, string name, string text = "some text")
    {
        var path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>What is in a folder and below, by name, one after the other.</summary>
    private static string In(string folder) => !Directory.Exists(folder) ? "no folder" : string.Join(", ",
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f)).Order(StringComparer.OrdinalIgnoreCase));

    /// <summary>An hour ahead, so that what was made just now has settled. It is turned by hand.</summary>
    private sealed class Pace : IPace
    {
        internal TimeSpan Ahead { get; set; } = TimeSpan.FromHours(1);
        internal Dictionary<string, Action> Watched { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal TimeSpan? Armed { get; private set; }
        internal bool Holds { get; set; }
        private readonly Queue<(Action Work, Action Back)> _held = [];
        private Action? _due;

        public DateTime UtcNow => DateTime.UtcNow + Ahead;

        public void Arm(TimeSpan? after, Action due) => (Armed, _due) = (after, due);

        public void Away(Action work, Action back)
        {
            if (Holds)
            {
                _held.Enqueue((work, back));
                return;
            }

            try { work(); }
            catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException) { }
            back();
        }

        internal void LetGo()
        {
            Holds = false;
            while (_held.TryDequeue(out var one)) Away(one.Work, one.Back);
        }

        public void Here(Action what) => what();

        public IDisposable? Watch(string folder, bool below, Action changed)
        {
            Watched[folder] = changed;
            return new End(() => Watched.Remove(folder));
        }

        /// <summary>Time goes by, and the timer goes off if it was set for then.</summary>
        internal bool Pass(TimeSpan time)
        {
            Ahead += time;
            if (Armed is not { } after || after > time) { if (Armed is { } left) Armed = left - time; return false; }
            Armed = null;
            _due!();
            return true;
        }

        private sealed class End(Action end) : IDisposable
        {
            public void Dispose() => end();
        }
    }

    /// <summary>A folder that is the Recycle Bin, with the names Windows uses in it.</summary>
    private sealed class Bin : IRecycler
    {
        internal string Folder { get; } = Box("$Recycle.Bin");
        internal string? Why { get; set; }
        internal List<string> Sent { get; } = [];

        public string? Refusal(string path, long bytes) => Why;

        public IReadOnlyList<string?> Send(IReadOnlyList<string> paths) => [.. paths.Select(p =>
        {
            Sent.Add(p);
            if (!File.Exists(p)) return null;
            var to = Path.Combine(Folder, $"$R{Sent.Count:000000}{Path.GetExtension(p)}");
            File.Move(p, to);
            return to;
        })];

        public void PutBack(string place) { }
    }

    private static Places OurPlaces(params string[] programs) => new([Path.Combine(Folder, "windows")], Path.Combine(Folder, "own"), () => programs);

    /// <summary>Everything a rule needs, with a new history and no rules but those given.</summary>
    private sealed class World : IDisposable
    {
        internal World(params FolderRule[] on)
        {
            File.Delete(RuleStore.FilePath);
            File.Delete(History.FilePath);
            Store = RuleStore.Load();
            History = History.Load();
            History.Save();
            foreach (var rule in on) Switch(rule);
            Planner = new Planner(OurPlaces(), () => Pace.UtcNow);
            Runner = new Runner(History, Bin, () => Pace.UtcNow) { BeforeEach = i => Between?.Invoke(i) };
            Keeper = new Keeper(Store, History, OurPlaces(), Bin, Pace, Runner);
        }

        internal Pace Pace { get; } = new();
        internal Bin Bin { get; } = new();
        internal RuleStore Store { get; }
        internal History History { get; }
        internal Planner Planner { get; }
        internal Runner Runner { get; }
        internal Keeper Keeper { get; }
        internal Action<int>? Between { get; set; }

        internal void Switch(FolderRule rule)
        {
            rule = rule.Tidied() with { On = true };
            Store.See(rule);
            Store.Put(rule);
        }

        internal Plan Plan(FolderRule rule) => Planner.Make(rule.Tidied(), [.. Store.Active().TakeWhile(r => r.Id != rule.Id)], Store.Rules, History.IsHandled, default);

        /// <summary>Plans and does it, as somebody who has pressed the button.</summary>
        internal Run? Do(FolderRule rule) => Runner.Do(rule.Tidied(), Plan(rule).Steps, asked: true, default);

        public void Dispose() => Keeper.Dispose();
    }

    private static string Names(Plan plan) => plan.Refused ?? string.Join(", ", plan.Steps.Select(static s => s.File.Name));

    private static string Left(Plan plan) => string.Join(", ", plan.LeftAlone.OrderBy(static l => l.Key).Select(static l => $"{l.Key} {l.Value}"));
}
