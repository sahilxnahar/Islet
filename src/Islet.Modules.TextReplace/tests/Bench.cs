// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using Islet.Core;
using Islet.Modules.TextReplace;

namespace Islet.Modules.TextReplace.Tests;

/// <summary>
/// The keyboard hook's hot path, measured.
///
/// This matters more than it looks. Windows gives a low-level hook callback
/// LowLevelHooksTimeout â 300 ms by default â and silently unhooks a callback that
/// overruns it. Worse, the hook runs on the UI thread of the whole app, so every
/// allocation here is a garbage collection the user feels as a stutter while they
/// are typing.
///
/// What is measured is per keystroke, because that is the unit the user pays:
/// FindMatch runs on every boundary character (every space), and the instant-mode
/// check runs on literally every key.
/// </summary>
internal static class Bench
{
    private const int Iterations = 200_000;

    internal static int Run()
    {
        Console.WriteLine("Hot path, per call. Lower is better on both columns.");
        Console.WriteLine();

        var store = RealisticStore();

        // A buffer the matcher has to work through: the trailing word is NOT a
        // trigger, which is the common case and the expensive one, because every
        // candidate length gets tried before it gives up.
        const string miss = "here is a sentence that ends in something ordinary";
        const string hit = "here is a sentence that ends in omw";

        Measure("FindMatch, no match (every space you type)", () =>
        {
            ExpansionEngine.FindMatch(store, miss, CaseMode.SmartCase, out _);
        });

        Measure("FindMatch, match found", () =>
        {
            ExpansionEngine.FindMatch(store, hit, CaseMode.SmartCase, out _);
        });

        // The instant index is consulted on every key, not every space. With an
        // ordinary list it is empty and the engine never gets this far, so the
        // honest thing to measure is a list that actually has instant entries.
        var instant = RealisticStore();
        instant.Add(new Replacement("-->", "→", Mode: TriggerMode.Immediate));

        Measure("LookupInstant, instant entries present (every key)", () =>
        {
            instant.LookupInstant("ordinary".AsSpan(), CaseMode.SmartCase, atWordStart: true);
        });

        Console.WriteLine();
        Console.WriteLine($"  longest trigger: {store.MaxTriggerLength} chars " +
                          $"({store.Count} entries) â FindMatch tries each length down from there");

        return 0;
    }

    /// <summary>
    /// 49 short triggers, as the real list has, plus the phrase triggers that made
    /// the search deeper. The phrase is what makes this worth measuring: the longest
    /// trigger sets how many candidate lengths every single space has to try.
    /// </summary>
    private static ReplacementStore RealisticStore()
    {
        var items = new List<Replacement>();

        for (var i = 0; i < 49; i++) items.Add(new Replacement($"t{i:D2}", $"expansion {i}"));

        items.Add(new Replacement("omw", "On my way!"));
        items.Add(new Replacement("see you soon", "See you soon!"));
        items.Add(new Replacement("talk to you tomorrow", "Talk to you tomorrow!"));

        var store = new ReplacementStore();
        store.SetAll(items);
        return store;
    }


    /// <summary>
    /// What the menu bar does once a second, for as long as the machine is on.
    /// Each of these is on the UI thread, so the cost is paid in responsiveness
    /// and, on a laptop, in battery.
    /// </summary>
    internal static int RunCore()
    {
        Console.WriteLine("Menu bar's per-second work. Lower is better on both columns.");
        Console.WriteLine();

        // Far fewer iterations: these are real syscalls, not dictionary lookups.
        Measure("SystemStats.Read (CPU + memory)", () => { SystemStats.Read(); }, 2_000);
        Measure("DiskAndNetwork.Disk (cached 30 s)", () => { DiskAndNetwork.Disk(); }, 2_000);
        Measure("DiskAndNetwork.Network (every tick)", () => { DiskAndNetwork.Network(); }, 500);

        // Which half of Network() costs: enumerating the adapters, or reading each
        // one's counters?
        Measure("  - GetAllNetworkInterfaces alone", () =>
        {
            _ = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces();
        }, 500);
        var nics = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces();

        Measure($"  - GetIPStatistics on {nics.Length} cached adapters", () =>
        {
            foreach (var nic in nics) _ = nic.GetIPStatistics();
        }, 500);

        // The mixer's 900 ms tick, which keeps running whenever its window has
        // ever been shown -- hidden or not.
        Measure("AudioMixer.Sessions (mixer tick)", () => { Islet.Core.Audio.AudioMixer.Sessions(); }, 300);
        Measure("AudioMixer.MasterVolume", () => { Islet.Core.Audio.AudioMixer.MasterVolume(); }, 2_000);

        var now = DateTime.Now;
        Measure("clock + date formatting", () =>
        {
            _ = now.ToString("HH:mm", CultureInfo.CurrentCulture);
            _ = now.ToString("ddd d MMM", CultureInfo.CurrentCulture);
        }, 20_000);

        return 0;
    }
    private static void Measure(string name, Action action, int iterations = Iterations)
    {
        // Warm up: JIT, and let the dictionary's buckets settle.
        for (var i = 0; i < Math.Min(10_000, iterations); i++) action();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var before = GC.GetAllocatedBytesForCurrentThread();
        var collections = GC.CollectionCount(0);
        var watch = Stopwatch.StartNew();

        for (var i = 0; i < iterations; i++) action();

        watch.Stop();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        var gcs = GC.CollectionCount(0) - collections;

        var nanoseconds = watch.Elapsed.TotalNanoseconds / iterations;
        var bytes = (double)allocated / iterations;

        Console.WriteLine($"  {name,-48} {nanoseconds,8:F1} ns   {bytes,7:F1} B   ({gcs} gen0 GCs)");
    }
}
