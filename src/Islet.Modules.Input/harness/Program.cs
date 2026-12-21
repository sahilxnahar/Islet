// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Input.Harness;

/// <summary>
/// Drives the module against the real desktop.
///
/// Three things here cannot be checked headlessly and are the whole reason it
/// exists: that a swallowed wheel event really is replaced by its opposite in a
/// real window, that our own injected replacement does not come back round for
/// ever, and that a locked keyboard really does unlock again.
///
/// <para><b>It injects input, so read DESKTOP-SAFETY-WARNING.md first.</b> A test
/// harness in this repository once deleted twenty-three items out of the user's
/// profile folder because it checked the foreground window at startup and never
/// again. Every injection below re-checks, immediately before it happens, that the
/// window it is about to reach is this harness's own — and aborts the entire run
/// the first time it is not, rather than carrying on and hoping. See
/// <see cref="TargetUnderCursor"/> and <see cref="TargetIsForeground"/>.</para>
///
/// <para>The wheel tests never move the mouse pointer. The window is placed where
/// the pointer already is, which is both safer and less rude than moving somebody
/// else's cursor.</para>
/// </summary>
internal static class Program
{
    private static int _passed;
    private static int _failed;
    private static bool _aborted;
    private static volatile string _stage = "starting";

    /// <summary>
    /// Says where the run is, for the watchdog.
    ///
    /// This is not belt and braces, it is a lesson: a harness that drives input
    /// hooks can wedge in a way that leaves no output at all, because a hook
    /// callback and the thread waiting on it are the same thread. Without a
    /// watchdog the only symptom is a process that never exits, which says
    /// nothing about where it stopped.
    /// </summary>
    private static void Stage(string what) => _stage = what;

    private static void StartWatchdog(int seconds)
    {
        var thread = new Thread(() =>
        {
            Thread.Sleep(seconds * 1000);
            Console.WriteLine();
            Console.WriteLine($"  WEDGED  no progress for {seconds} s; last stage was: {_stage}");
            Console.Out.Flush();
            Environment.Exit(4);
        })
        {
            IsBackground = true,
            Name = "Islet harness watchdog",
        };

        thread.Start();
    }

    [STAThread]
    private static int Main(string[] args)
    {
        var mode = args.Length > 0 ? args[0].ToLowerInvariant() : "wheel";
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Theme.Merge(app);
        StartWatchdog(45);

        try
        {
            switch (mode)
            {
                case "wheel":
                    WheelRun();
                    break;

                case "sideways":
                    Sideways();
                    break;

                case "scroll":
                    ScrollRun();
                    break;

                case "super":
                    SuperRun();
                    break;

                case "lock":
                    LockRun(3000);
                    break;

                case "shots":
                    Shots();
                    break;

                case "all":
                    WheelRun();
                    if (!_aborted) ScrollRun();
                    if (!_aborted) Sideways();
                    if (!_aborted) Shots();
                    break;

                default:
                    Console.WriteLine("usage: Islet.Modules.Input.Harness [wheel|sideways|scroll|super|lock|shots|all]");
                    Console.WriteLine();
                    Console.WriteLine("  wheel   invert a real wheel event in a real window (no cursor movement)");
                    Console.WriteLine("  sideways a held key turns a real wheel event into a real sideways one");
                    Console.WriteLine("  scroll  flatten and smooth a real scroll, and measure what the window got");
                    Console.WriteLine("  super   the Windows key against the real shell (the Start menu is opened once)");
                    Console.WriteLine("  lock    lock the real keyboard for three seconds, then prove it came back");
                    Console.WriteLine("  shots   render the settings page and the cleaning panel to PNG");
                    Console.WriteLine("  all     wheel, scroll, sideways, then shots");
                    return 2;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  ABORT  {ex.GetType().Name}: {ex.Message}");
            _failed++;
        }

        Console.WriteLine();
        var code = 1;

        if (_aborted)
        {
            Console.WriteLine("Run ABORTED: the target window was not where it had to be.");
            code = 3;
        }
        else if (_failed == 0)
        {
            Console.WriteLine($"All {_passed} live checks passed.");
            code = 0;
        }
        else
        {
            Console.WriteLine($"{_passed} passed, {_failed} FAILED.");
        }

        Console.Out.Flush();

        // Explicit. This process has WPF windows and a raw-input pump in it, and a
        // harness that will not exit is a harness nobody runs twice.
        Environment.Exit(code);
        return code;
    }

    // =====================================================================
    //  Scroll inversion
    // =====================================================================

    /// <summary>
    /// Proves the swallow-and-replace path end to end, by watching a real
    /// ScrollViewer move the wrong way on purpose.
    ///
    /// Injected input is how this is driven, and injected input is exactly what
    /// the module refuses to touch by default — there is no way to synthesise
    /// something that looks physical, so the alternative was not testing the path
    /// at all. <c>ProcessInjected</c> lifts the refusal for this run only; the
    /// signature guard, which is the one that stops a runaway loop, is left
    /// exactly as it ships and is what the third case measures.
    /// </summary>
    private static void WheelRun()
    {
        Section("Inverting a real wheel event in a real window");

        var target = TargetWindow.AtCursor();
        try
        {
            if (!target.CoversCursor())
            {
                Abort("the harness window is not the one under the pointer");
                return;
            }

            Note($"target window at {target.Bounds}, pointer inside it, nothing was moved");

            var classifier = new WheelClassifier();
            using var watcher = new RawInputWatcher(classifier);
            watcher.Start();

            Note(watcher.IsRunning
                ? $"raw input running, {watcher.Devices.Count} pointing device(s)"
                : $"raw input NOT running: {watcher.Failure}");

            using var inverter = new MouseFilter(classifier, watcher);
            inverter.Start();

            // --- 1. Injected input is left alone, which is the shipped default.
            inverter.ProcessInjected = false;
            inverter.InvertWheel = true;
            inverter.InvertTouchpad = true;
            inverter.InvertUnknown = true;

            Stage("case 1: reading offset");
            var before = target.Offset;
            if (!InjectWheel(target, -120)) return;
            Pump(300);
            var after = target.Offset;

            Check($"the window received the wheel event at all ({target.WheelsReceived})",
                target.WheelsReceived != 0);
            Check($"an injected scroll is passed straight through ({before} to {after})",
                after > before);
            Eq("and nothing was inverted", 0L, inverter.InvertedCount);
            Check("but it was seen and counted as passed", inverter.PassedCount > 0);

            // --- 2. With the refusal lifted, the same event goes the other way.
            inverter.ProcessInjected = true;
            var invertedBefore = inverter.InvertedCount;
            var ownBefore = inverter.OwnInjectionCount;

            target.ScrollTo(600);
            Pump(120);
            before = target.Offset;

            if (!InjectWheel(target, -120)) return;
            Pump(300);
            after = target.Offset;

            Check($"the same scroll now goes the other way ({before} to {after})", after < before);
            Check("and the module says it inverted it", inverter.InvertedCount > invertedBefore);
            Note($"classified as {inverter.LastKind} ({inverter.LastReason})");

            // --- 3. The loop guard. Exactly one re-entry per inversion, no more:
            //        our replacement comes back through our own hook and is
            //        recognised by its signature rather than by its injected flag.
            var inverted = inverter.InvertedCount - invertedBefore;
            var own = inverter.OwnInjectionCount - ownBefore;

            Eq($"one of our own events came back per inversion ({own} for {inverted})", inverted, own);
            Check("so nothing ran away", own < 5);
            Eq("and SendInput never failed", 0L, inverter.InjectFailureCount);

            // --- 4. Several in a row, to be sure a stream does not compound.
            target.ScrollTo(600);
            Pump(120);
            before = target.Offset;

            var invertedAt = inverter.InvertedCount;
            var ownAt = inverter.OwnInjectionCount;

            for (var i = 0; i < 5; i++)
            {
                if (!InjectWheel(target, -120)) return;
                Pump(60);
            }

            Pump(300);
            after = target.Offset;

            Check($"five scrolls all went the other way ({before} to {after})", after < before);
            Eq("five inversions", 5L, inverter.InvertedCount - invertedAt);
            Eq("five re-entries, not twenty-five", 5L, inverter.OwnInjectionCount - ownAt);

            // --- 5. Sideways scrolling is left alone unless it is asked for.
            inverter.InvertHorizontal = false;
            var passedAt = inverter.PassedCount;
            if (!InjectWheel(target, -120, horizontal: true)) return;
            Pump(200);

            Check("a sideways scroll is passed through when it is not asked for",
                inverter.PassedCount > passedAt);

            Note(inverter.Summary());

            inverter.Stop();
            Check("the hook comes out again", !inverter.IsRunning);
        }
        finally
        {
            target.Dispose();
        }
    }

    // =====================================================================
    //  How scrolling feels
    // =====================================================================

    /// <summary>
    /// Linear and smooth scrolling against a real window.
    ///
    /// <para>Neither of these can be checked headlessly past the arithmetic. The
    /// arithmetic is covered in <c>tests\Checks.cs</c> and it is the easy half;
    /// what it cannot answer is what a real window does with the events, and that
    /// turned out to be the whole story. See the smooth-scrolling section below:
    /// the target here is a WPF <c>ScrollViewer</c>, which counts wheel events and
    /// never looks at how big they are, and finding that out is the reason the
    /// shipped glide pays in whole notches.</para>
    ///
    /// <para>Every case is measured against a baseline taken in the same window a
    /// moment earlier with every feature off, so the comparison is against this
    /// machine's own wheel settings rather than a number written down in advance.
    /// </para>
    /// </summary>
    private static void ScrollRun()
    {
        Section("Linear and smooth scrolling, in a real window");

        var target = TargetWindow.AtCursor();
        try
        {
            if (!target.CoversCursor())
            {
                Abort("the harness window is not the one under the pointer");
                return;
            }

            var classifier = new WheelClassifier();
            using var watcher = new RawInputWatcher(classifier);
            watcher.Start();

            using var filter = new MouseFilter(classifier, watcher)
            {
                // The harness cannot produce physical input, so this is the only
                // way any of this code runs here at all.
                ProcessInjected = true,
                InvertWheel = false,
                InvertTouchpad = false,
                InvertUnknown = false,
            };

            filter.Start();

            // --- Baseline: one notch, nothing switched on.
            Stage("baseline");
            target.ScrollTo(600);
            Pump(150);
            target.ResetCounters();

            var baselineBefore = target.Offset;
            if (!InjectWheel(target, -120)) return;
            Pump(400);

            var baseline = target.Offset - baselineBefore;
            Check($"an untouched notch moves the window ({baseline:0.##} px)", baseline > 0);
            Eq("as exactly one event", 1, target.WheelEvents);
            Eq("and nothing was swallowed", 0L, filter.SmoothedCount + filter.FlattenedCount);

            if (baseline <= 0)
            {
                Abort("the baseline scroll did nothing, so nothing below can be measured");
                return;
            }

            // What this window does with a bigger delta, which is the measurement
            // everything below turns on.
            target.ScrollTo(600);
            Pump(150);
            target.ResetCounters();
            var tripleBefore = target.Offset;
            if (!InjectWheel(target, -360)) return;
            Pump(400);

            var triple = target.Offset - tripleBefore;
            var measuresDelta = Math.Abs(triple - baseline * 3) < 2.0;
            Note(measuresDelta
                ? $"this window measures the wheel: three notches in one event moved {triple:0.##} px"
                : $"this window COUNTS wheel events rather than measuring them: three notches " +
                  $"in one event moved {triple:0.##} px, the same as one. A WPF ScrollViewer " +
                  $"calls MouseWheelDown once per event and never reads the delta.");

            // --- 1. Linear scrolling.
            //
            // Only a wheel is ever flattened: a trackpad's fractions of a notch are
            // its own resolution rather than acceleration. This machine has no
            // mouse at all — raw input reports one ELAN touchpad — so what can be
            // shown live is the other half of the rule, that a device which is not
            // a wheel is left alone. The wheel itself is covered in the headless
            // checks, which is the honest division on hardware like this.
            Stage("linear");
            filter.LinearScroll = true;
            target.ScrollTo(600);
            Pump(150);
            target.ResetCounters();
            var flattenedBefore = filter.FlattenedCount;

            if (!InjectWheel(target, -360)) return;
            Pump(400);

            Note($"classified as {filter.LastKind} ({filter.LastReason})");

            if (filter.LastKind == PointerKind.Wheel)
            {
                Check("an accelerated notch from a wheel is flattened",
                    filter.FlattenedCount > flattenedBefore);
            }
            else
            {
                Eq($"a {filter.LastKind} device is never flattened",
                    flattenedBefore, filter.FlattenedCount);
                Note("no mouse on this machine, so the flattening itself is only " +
                     "exercised by the headless checks");
            }

            filter.LinearScroll = false;

            // --- 2. Smooth scrolling as it ships: whole notches, spread out.
            //
            // The claim is that this changes WHEN events arrive and nothing else.
            // One notch must come out as one event at the baseline distance, in
            // every application, whether it measures the wheel or counts it.
            Stage("smooth, whole notches");
            filter.SmoothScroll = true;
            filter.Injector.FineSteps = false;
            filter.Exclusions.Text = "";
            target.ScrollTo(600);
            Pump(150);
            target.ResetCounters();

            var before = target.Offset;
            if (!InjectWheel(target, -120)) return;
            for (var i = 0; i < 60 && filter.Injector.Outstanding != 0; i++) Pump(20);
            Pump(200);

            Eq("one notch comes out as exactly one event", 1, target.WheelEvents);
            Eq("carrying the whole notch", -120, target.WheelDeltaTotal);
            Check($"and moves the window exactly as far as before " +
                  $"({target.Offset - before:0.##} against {baseline:0.##})",
                Math.Abs(target.Offset - before - baseline) < 1.0);

            // Three notches in one event: a fast flick. These are spread over time
            // rather than arriving together, and the distance is unchanged.
            Stage("smooth, a burst");
            target.ScrollTo(600);
            Pump(150);
            target.ResetCounters();

            before = target.Offset;
            var startedMs = Environment.TickCount64;
            if (!InjectWheel(target, -360)) return;
            for (var i = 0; i < 60 && filter.Injector.Outstanding != 0; i++) Pump(20);
            Pump(200);

            var spreadMs = Environment.TickCount64 - startedMs;
            Eq("a three-notch flick arrives as three events", 3, target.WheelEvents);
            Eq("carrying three whole notches", -360, target.WheelDeltaTotal);
            Check($"spread over time rather than at once ({spreadMs} ms)", spreadMs >= 50);
            Check($"and moving as far as three notches would ({target.Offset - before:0.##})",
                Math.Abs(target.Offset - before - (measuresDelta ? baseline * 3 : baseline * 3)) < 3.0);
            Eq("with nothing left owing", 0, filter.Injector.Outstanding);

            // --- 3. Fine steps, which is the real glide and the unsafe one.
            //
            // The arithmetic is exact — the deltas add up to the notch that went
            // in — and in this window the page still goes thirteen times too far,
            // because this window counts events. That is the measurement; it is
            // reported rather than asserted, because which way it comes out is a
            // property of the application, not of this module.
            Stage("smooth, fine steps");
            filter.Injector.FineSteps = true;
            target.ScrollTo(600);
            Pump(150);
            target.ResetCounters();

            before = target.Offset;
            startedMs = Environment.TickCount64;
            if (!InjectWheel(target, -120)) return;

            var firstSeenMs = 0L;
            for (var i = 0; i < 60 && filter.Injector.Outstanding != 0; i++)
            {
                Pump(20);
                if (firstSeenMs == 0 && target.WheelEvents > 0) firstSeenMs = Environment.TickCount64;
            }

            Pump(200);
            var glided = target.Offset - before;

            Check($"one notch arrived as several events ({target.WheelEvents})",
                target.WheelEvents > 2);
            Check($"the first of them arrived promptly ({firstSeenMs - startedMs} ms)",
                firstSeenMs != 0 && firstSeenMs - startedMs < 150);
            Check($"the glide finished in {Environment.TickCount64 - startedMs} ms",
                Environment.TickCount64 - startedMs < 800);
            Eq("and delivered exactly one notch, to the unit", -120, target.WheelDeltaTotal);
            Eq("with nothing left owing", 0, filter.Injector.Outstanding);

            if (Math.Abs(glided - baseline) < 1.0)
            {
                Check($"and this window ends where a whole notch would have put it " +
                      $"({glided:0.##})", true);
            }
            else
            {
                Note($"THIS IS THE LIMITATION: the deltas added up to exactly one notch and " +
                     $"this window moved {glided:0.##} px instead of {baseline:0.##} — " +
                     $"{glided / baseline:0.#} times too far, one notch per event received. " +
                     $"Fine steps ship off for this reason.");
            }

            filter.Injector.FineSteps = false;

            // --- 4. A program on the exclusion list is left completely alone.
            Stage("exclusions");
            filter.Exclusions.Text = SelfName();
            target.ScrollTo(600);
            Pump(150);
            target.ResetCounters();

            before = target.Offset;
            if (!InjectWheel(target, -120)) return;
            Pump(400);

            Eq("a program that smooths its own scrolling gets one event, not several",
                1, target.WheelEvents);
            Check($"and the same distance ({target.Offset - before:0.##})",
                Math.Abs(target.Offset - before - baseline) < 1.0);
            Eq("and nothing was smoothed for it", 0, filter.Injector.Outstanding);

            Note(filter.Summary());
            filter.Stop();
            Check("the hook comes out again", !filter.IsRunning);
        }
        finally
        {
            target.Dispose();
        }
    }

    /// <summary>This program's name, as the exclusion list would spell it.</summary>
    private static string SelfName() =>
        Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "Islet.Modules.Input.Harness");

    // =====================================================================
    //  The super key
    // =====================================================================

    /// <summary>
    /// The Windows key, on the real desktop, with the real shell listening.
    ///
    /// <para>This is the one feature in the module whose whole claim is about
    /// something <em>not</em> happening — the Start menu must not open — and there
    /// is no way to check that without the real shell. Two Windows shortcuts are
    /// registered on keys nothing else uses, F13 and F14, so that every path can be
    /// driven without triggering anything of Windows's own.</para>
    ///
    /// <para>The third case deliberately does let the Start menu open: that is the
    /// escape hatch, and a hatch that has never been opened is a claim rather than
    /// a fact. Escape is sent afterwards and the foreground is checked.</para>
    /// </summary>
    private static void SuperRun()
    {
        Section("The Windows key on its own, against the real shell");
        Console.WriteLine("  Two harness shortcuts are registered on F13 and F14, which nothing uses.");
        Console.WriteLine("  The Start menu is opened once on purpose, and closed again.");
        Console.WriteLine();

        const ushort f13 = 0x7C;
        const ushort f14 = 0x7D;

        var registry = ShortcutRegistry.Shared;
        var tapped = 0;
        var combined = 0;

        // Control and Shift, not Control and Alt: pressing and releasing Alt on
        // its own activates a window's menu, which is the last thing to synthesise
        // in a test whose other half is about who has the foreground.
        registry.Add(
            new ShortcutAction("harness.tap", "Harness", "What a lone tap opens",
                new HotKey(HotKeyModifiers.Control | HotKeyModifiers.Shift, f13)),
            () => tapped++);

        // Windows keeps most of the Win+key space for the shell, and exactly which
        // of it RegisterHotKey will part with differs between machines and between
        // what else is running. So ask for several and use the first one granted,
        // rather than reporting the feature broken because Windows said no to the
        // combination this test happened to pick first.
        var candidates = new[]
        {
            HotKeyModifiers.Windows,
            HotKeyModifiers.Windows | HotKeyModifiers.Shift,
            HotKeyModifiers.Windows | HotKeyModifiers.Control,
            HotKeyModifiers.Windows | HotKeyModifiers.Alt,
        };

        var comboMods = HotKeyModifiers.None;
        var comboText = "";

        foreach (var mods in candidates)
        {
            registry.Add(
                new ShortcutAction("harness.combo", "Harness", "A Windows combination",
                    new HotKey(mods, f14)),
                () => combined++);

            var binding = Binding(registry, "harness.combo");
            if (binding is { IsLive: true })
            {
                comboMods = mods;
                comboText = binding.Current.ToString();
                break;
            }

            registry.Remove("harness.combo");
        }

        // Without this, a shortcut Windows refused looks exactly like a feature
        // that does not work.
        var tapBinding = Binding(registry, "harness.tap");
        Check("Windows granted " + tapBinding?.Current + " for the tap target ("
              + tapBinding?.Message + ")", tapBinding is { IsLive: true });

        if (comboMods == HotKeyModifiers.None)
        {
            Note("Windows would not part with any Win+F14 combination on this machine, "
                 + "so the half of the combination case that watches Windows receive it "
                 + "is skipped; the half that watches the module hand the press over still runs");
        }
        else
        {
            Note("the combination case is using " + comboText);
        }

        var target = TargetWindow.WithTextBox();

        try
        {
            if (!Refocus(target)) return;

            var ours = target.Handle;

            using var keys = new KeyInjector();
            using var filter = new KeyboardFilter(keys)
            {
                ProcessInjected = true,
                SuperKey = true,
                SuperKeyTarget = "harness.tap",
            };

            filter.Super.TapMs = 400;
            filter.Start();

            // --- 1. A lone tap. Islet's action runs, the shell hears nothing.
            Stage("lone tap");
            SendKey((ushort)NativeMethods.VkLwin, down: true, extended: true);
            Pump(80);
            SendKey((ushort)NativeMethods.VkLwin, down: false, extended: true);
            Pump(600);

            Check("a lone tap ran Islet's action (" + tapped + ")", tapped == 1);
            Eq("the watcher counted one tap", 1L, filter.Super.FiredCount);
            Eq("and handed nothing to Windows", 0L, filter.Super.HandedOverCount);
            Check("the Start menu did not open — the foreground is "
                  + Describe(TargetWindow.ForegroundWindow(), ours),
                TargetWindow.ForegroundWindow() == ours);

            // --- 2. A combination. It has to reach Windows as the combination it
            //        is, which means the module replaying the super key it held
            //        back, in front of the key that followed.
            Stage("combination");
            if (!Refocus(target)) return;

            var extra = Extras(comboMods);

            SendKey((ushort)NativeMethods.VkLwin, down: true, extended: true);
            Pump(60);
            foreach (var modifier in extra) { SendKey(modifier, down: true); Pump(30); }
            SendKey(f14, down: true);
            Pump(60);
            SendKey(f14, down: false);
            Pump(60);
            for (var i = extra.Length - 1; i >= 0; i--) { SendKey(extra[i], down: false); Pump(30); }
            SendKey((ushort)NativeMethods.VkLwin, down: false, extended: true);
            Pump(600);

            if (comboMods != HotKeyModifiers.None)
            {
                Check(comboText + " still reaches Windows (" + combined + ")", combined == 1);
            }

            Eq("and the press was handed over rather than held", 1L, filter.Super.HandedOverCount);
            Eq("no second tap fired", 1L, filter.Super.FiredCount);
            Check("and the foreground is " + Describe(TargetWindow.ForegroundWindow(), ours),
                TargetWindow.ForegroundWindow() == ours);

            // --- 3. The escape hatch. Held past the tap window, the key is handed
            //        straight back, which means the Start menu opens exactly as it
            //        always did. That is the point, so it is allowed to happen and
            //        then closed again.
            Stage("escape hatch");
            if (!Refocus(target)) return;

            SendKey((ushort)NativeMethods.VkLwin, down: true, extended: true);
            Pump(600);
            SendKey((ushort)NativeMethods.VkLwin, down: false, extended: true);
            Pump(900);

            Eq("a long press was handed to Windows", 2L, filter.Super.HandedOverCount);
            Eq("and did not fire Islet's action", 1L, filter.Super.FiredCount);

            var opened = TargetWindow.ForegroundWindow() != ours;
            Note(opened
                ? "the shell took the foreground ("
                  + Describe(TargetWindow.ForegroundWindow(), ours)
                  + "), which is the escape hatch working"
                : "the shell did not take the foreground; the hatch sent the key but "
                  + "nothing opened — harmless, but worth knowing");

            SendKey((ushort)NativeMethods.VkEscape, down: true);
            Pump(60);
            SendKey((ushort)NativeMethods.VkEscape, down: false);
            Pump(900);

            var regained = false;
            for (var attempt = 0; attempt < 6 && !regained; attempt++)
            {
                target.Raise();
                Pump(250);
                regained = TargetIsForeground(target);
            }

            Check("and Escape puts things back — the foreground is "
                  + Describe(TargetWindow.ForegroundWindow(), ours), regained);

            // --- 4. Ordinary typing, with the feature on, is untouched.
            Stage("ordinary typing");
            if (!Refocus(target)) return;
            var typedBefore = target.Text;

            for (var i = 0; i < 4; i++)
            {
                if (!TargetIsForeground(target)) { Abort("something else took the foreground"); return; }
                SendKey((ushort)(0x41 + i), down: true);
                Pump(20);
                SendKey((ushort)(0x41 + i), down: false);
                Pump(60);
            }

            Pump(400);
            Check("four letters typed with the super key on arrive as four ('"
                  + target.Text + "')", target.Text.Length - typedBefore.Length == 4);
            Eq("and nothing was queued that failed", 0L, filter.InjectFailureCount);

            Note(keys.SentCount + " keystroke(s) injected, " + keys.FailedCount
                 + " refused, " + keys.DroppedCount + " dropped");

            filter.Stop();
            Check("the hook comes out again", !filter.IsRunning);
        }
        finally
        {
            registry.Remove("harness.tap");
            registry.Remove("harness.combo");
            target.Dispose();
        }
    }

    /// <summary>One action's binding, or null if the registry has no such action.</summary>
    private static ShortcutBinding? Binding(ShortcutRegistry registry, string id)
    {
        foreach (var binding in registry.Bindings)
        {
            if (string.Equals(binding.Action.Id, id, StringComparison.Ordinal)) return binding;
        }

        return null;
    }

    /// <summary>
    /// The modifiers of a shortcut other than the super key itself, as virtual
    /// keys to press. The super key is sent separately, because it is the one
    /// under test.
    /// </summary>
    private static ushort[] Extras(HotKeyModifiers modifiers)
    {
        var keys = new List<ushort>(3);
        if (modifiers.HasFlag(HotKeyModifiers.Control)) keys.Add(0x11);
        if (modifiers.HasFlag(HotKeyModifiers.Shift)) keys.Add(0x10);
        if (modifiers.HasFlag(HotKeyModifiers.Alt)) keys.Add(0x12);
        return keys.ToArray();
    }

    /// <summary>
    /// Takes the foreground back before a case that depends on having it, and
    /// gives up rather than injecting keystrokes at somebody else's window.
    /// </summary>
    private static bool Refocus(TargetWindow target)
    {
        // Six attempts rather than one. Immediately after the Start menu has been
        // open, or while another program is finishing its own activation, the first
        // request is routinely declined and the second granted; a single try turns
        // that into a failed test about the Windows key, which it is not.
        for (var attempt = 0; attempt < 6; attempt++)
        {
            target.Raise();
            Pump(250);
            if (TargetIsForeground(target)) return true;
        }

        Abort("the harness window could not take the foreground back; "
              + Describe(TargetWindow.ForegroundWindow(), target.Handle) + " has it");

        return false;
    }

    /// <summary>Names a window well enough to say what has the foreground.</summary>
    private static string Describe(IntPtr window, IntPtr ours)
    {
        if (window == ours) return "ours";
        if (window == IntPtr.Zero) return "nothing";

        var text = new char[128];
        var length = GetClassName(window, text, text.Length);
        var name = length > 0 ? new string(text, 0, length) : "?";
        return "class " + name;
    }

    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetClassName(IntPtr window, [Out] char[] text, int count);


    /// <summary>
    /// One synthesised key event, carrying nobody's mark so the module's own hook
    /// treats it as typed.
    /// </summary>
    private static void SendKey(ushort virtualKey, bool down, bool extended = false)
    {
        var flags = 0u;
        if (!down) flags |= NativeMethods.KeyeventfKeyup;
        if (extended) flags |= NativeMethods.KeyeventfExtendedkey;

        var inputs = new NativeMethods.Input[1];
        inputs[0].type = NativeMethods.InputKeyboard;
        inputs[0].u.ki = new NativeMethods.KeybdInput { wVk = virtualKey, dwFlags = flags };

        // From a thread of its own, never from this one: this thread owns a hook,
        // and SendInput from a hook's own thread while it is not pumping deadlocks
        // inside the kernel in a way that survives TerminateProcess. That is not a
        // theory; it cost this project four unkillable processes and a restart.
        var sender = new Thread(() =>
            NativeMethods.SendInput(1, inputs, Marshal.SizeOf<NativeMethods.Input>()));

        sender.Start();
        sender.Join(1000);
    }

    // =====================================================================
    //  Cleaning mode
    // =====================================================================

    /// <summary>
    /// Locks the real keyboard, types into a real text box while it is locked,
    /// and proves that nothing arrived — then proves that it does arrive once the
    /// lock is over, which is the half of the claim that actually matters.
    /// </summary>
    private static void LockRun(int milliseconds)
    {
        Section($"Locking the real keyboard for {milliseconds} ms");
        Console.WriteLine();

        var target = TargetWindow.WithTextBox();
        try
        {
            target.Activate();
            Pump(400);

            if (!TargetIsForeground(target))
            {
                Abort("the harness window did not take the foreground");
                return;
            }

            using var input = new InputLock();
            using var overlay = new CleaningOverlay();
            overlay.Show(milliseconds / 1000);

            var rendered = false;
            var progress = 0;
            input.EscapeProgress += (_, value) => progress = value;
            input.Tick += (_, countdown) =>
            {
                overlay.Update(countdown, Environment.TickCount64, progress);

                // Captured mid-lock, from the real panel the real code put on the
                // real screen, rather than a rebuilt copy of it.
                if (rendered) return;
                rendered = true;
                Shot.SaveOverlay(overlay, Note);
            };

            // Types while the UI thread is inside the lock's nested frame. Every
            // keystroke re-checks the foreground window first and gives up rather
            // than letting anything land anywhere else.
            var typed = 0;
            var aborted = false;
            var typist = new Thread(() =>
            {
                Thread.Sleep(600);
                for (var i = 0; i < 3; i++)
                {
                    if (!TargetIsForeground(target)) { aborted = true; return; }
                    SendKey(0x41 + i);   // A, B, C
                    typed++;
                    Thread.Sleep(80);
                }
            })
            {
                IsBackground = true,
                Name = "Islet harness typist",
            };

            typist.Start();

            var outcome = input.RunMilliseconds(milliseconds);
            Pump(300);

            if (aborted)
            {
                Abort("the foreground moved away while the lock was held");
                return;
            }

            Eq("the lock expired on its own", LockOutcome.Expired, outcome);
            Check("input is unlocked again", !input.IsLocked);
            Eq($"nothing reached the text box while it was locked (typed {typed})",
                string.Empty, target.Text);
            Check($"and the lock swallowed events ({input.SwallowedCount})", input.SwallowedCount >= typed);

            overlay.Dispose();
            Pump(200);

            // The half that matters: input really did come back.
            target.Activate();
            Pump(300);

            if (!TargetIsForeground(target))
            {
                Abort("the harness window lost the foreground before the unlock check");
                return;
            }

            SendKey(0x5A);   // Z
            Pump(400);

            Eq("typing works again afterwards", "Z", target.Text);
        }
        finally
        {
            target.Dispose();
        }
    }


    /// <summary>
    /// The sideways-key feature, proved on a real wheel event in a real window.
    ///
    /// <para>The unit checks settle what <c>PlanWheel</c> decides. They cannot
    /// settle whether the replacement actually leaves as a sideways message, because
    /// that depends on the injector, on Windows routing and on the key really being
    /// down when the hook looks. WPF raises no event for WM_MOUSEHWHEEL, so the
    /// window counts those off its own window procedure.</para>
    /// </summary>
    private static void Sideways()
    {
        Section("Turning a real wheel event sideways while a key is held");

        var target = TargetWindow.AtCursor();
        try
        {
            if (!target.CoversCursor())
            {
                Abort("the harness window is not the one under the pointer");
                return;
            }

            var classifier = new WheelClassifier();
            using var watcher = new RawInputWatcher(classifier);
            watcher.Start();

            using var keys = new KeyInjector();
            using var filter = new MouseFilter(classifier, watcher)
            {
                ProcessInjected = true,
                InvertWheel = false,
                InvertTouchpad = false,
                InvertUnknown = false,
                SmoothScroll = false,
                LinearScroll = false,
                SidewaysScroll = true,
                SidewaysScrollModifier = NativeMethods.VkShift,
            };
            filter.Start();

            // --- 1. Key up. The scroll must stay vertical, or the feature would be
            // stealing every scroll rather than the ones asked for.
            target.ResetCounters();
            Stage("case 1: key up");
            if (!InjectWheel(target, -120)) return;
            Pump(300);

            Eq("with the key up nothing goes sideways", 0, target.HorizontalWheels);
            Check($"and the vertical scroll arrives ({target.WheelEvents} event(s))",
                target.WheelEvents > 0);

            // --- 2. Key down. The same injected event must arrive sideways instead.
            target.ResetCounters();
            Stage("case 2: Shift held");

            if (!keys.Queue(new KeyStroke((ushort)NativeMethods.VkShift, true, false)))
            {
                Abort("could not press Shift");
                return;
            }

            Pump(120);
            var sent = InjectWheel(target, -120);
            Pump(400);

            // Released before anything is asserted. A harness that leaves Shift
            // stuck down would wreck whatever the person does next.
            keys.Queue(new KeyStroke((ushort)NativeMethods.VkShift, false, false));
            Pump(120);

            if (!sent) return;

            Check($"the wheel left sideways ({target.HorizontalWheels} message(s))",
                target.HorizontalWheels > 0);
            Eq("and not also vertically", 0, target.WheelEvents);
            Check($"the filter swallowed the original ({filter.SeenCount} seen)",
                filter.SeenCount > 0);

            Note("Shift was released; it is not left down.");
        }
        finally
        {
            target.Dispose();
        }
    }
    // =====================================================================
    //  Pictures
    // =====================================================================

    private static void Shots()
    {
        Section("Rendering the pages");

        var module = new InputModule();
        try
        {
            Shot.SaveSettings(module, Note, Fail);

            using var overlay = new CleaningOverlay();
            overlay.Show(30);
            overlay.Update(Countdown.FromSeconds(Environment.TickCount64 - 7000, 30),
                Environment.TickCount64, 1);

            Pump(300);
            Shot.SaveOverlay(overlay, Note);
        }
        finally
        {
            module.Dispose();
        }
    }

    // =====================================================================
    //  Injection, each call guarded
    // =====================================================================

    /// <summary>
    /// Sends one wheel event — <b>from another thread, and that is not optional.</b>
    ///
    /// Calling SendInput from the thread that owns the WH_MOUSE_LL hook, while
    /// that thread is not pumping, deadlocks: Windows asks the hooking thread to
    /// run the callback and the hooking thread is inside SendInput waiting for
    /// Windows. Doing it that way wedged this harness so thoroughly that the
    /// process survived TerminateProcess as a husk and went on holding its own
    /// DLLs open. Measured, twice, on this machine.
    ///
    /// Injecting from a worker while the UI thread pumps is both the fix and the
    /// honest arrangement: real input comes from outside the hooking thread too.
    /// </summary>
    private static bool InjectWheel(TargetWindow target, int delta, bool horizontal = false)
    {
        Stage($"injecting wheel delta {delta} (horizontal {horizontal})");

        // The guard, immediately before the event and not a moment earlier. A
        // wheel event can be routed either by the pointer or by focus depending on
        // a Windows setting, so BOTH have to be ours before anything is sent.
        if (!target.CoversCursor())
        {
            Abort("something else is under the pointer");
            return false;
        }

        if (TargetWindow.ForegroundWindow() != target.Handle)
        {
            Abort("something else took the foreground");
            return false;
        }

        uint sent = 0;
        var done = new ManualResetEventSlim();

        var sender = new Thread(() =>
        {
            var inputs = new NativeMethods.Input[1];
            inputs[0].type = NativeMethods.InputMouse;
            inputs[0].u.mi = new NativeMethods.MouseInput
            {
                mouseData = unchecked((uint)delta),
                dwFlags = horizontal ? NativeMethods.MouseeventfHwheel : NativeMethods.MouseeventfWheel,
            };

            sent = NativeMethods.SendInput(1, inputs, Marshal.SizeOf<NativeMethods.Input>());
            done.Set();
        })
        {
            IsBackground = true,
            Name = "Islet harness injector",
        };

        sender.Start();

        // Pump while it goes out: the hook callback lands on this thread, and a
        // thread that stops pumping is a thread Windows takes the hook away from.
        var waited = 0;
        while (!done.IsSet && waited < 2000)
        {
            PumpCore(20);
            waited += 20;
        }

        if (sent == 1) return true;

        Fail("injection", $"SendInput sent {sent} of 1 (Win32 error {Marshal.GetLastWin32Error()})");
        return false;
    }

    private static void SendKey(int virtualKey)
    {
        var inputs = new NativeMethods.Input[2];

        inputs[0].type = NativeMethods.InputKeyboard;
        inputs[0].u.ki = new NativeMethods.KeybdInput { wVk = (ushort)virtualKey };

        inputs[1].type = NativeMethods.InputKeyboard;
        inputs[1].u.ki = new NativeMethods.KeybdInput
        {
            wVk = (ushort)virtualKey,
            dwFlags = 0x0002,   // KEYEVENTF_KEYUP
        };

        NativeMethods.SendInput(2, inputs, Marshal.SizeOf<NativeMethods.Input>());
    }

    private static bool TargetIsForeground(TargetWindow target) =>
        TargetWindow.ForegroundWindow() == target.Handle;

    // =====================================================================
    //  Helpers
    // =====================================================================

    /// <summary>
    /// Pumps the dispatcher for a while. The hook is installed on this thread, and
    /// Windows takes a low-level hook away from a thread that stops pumping — so
    /// sleeping here would not merely be slow, it would uninstall the thing under
    /// test.
    /// </summary>
    private static void Pump(int milliseconds)
    {
        Stage($"pumping {milliseconds} ms");
        PumpCore(milliseconds);
    }

    private static void PumpCore(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(milliseconds),
        };

        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine(title);
        Console.WriteLine(new string('-', title.Length));
    }

    private static void Note(string what) => Console.WriteLine($"  --    {what}");

    private static void Check(string what, bool ok)
    {
        if (ok) { _passed++; Console.WriteLine($"  ok    {what}"); }
        else { _failed++; Console.WriteLine($"  FAIL  {what}"); }
    }

    private static void Eq<T>(string what, T expected, T actual)
    {
        if (EqualityComparer<T>.Default.Equals(expected, actual))
        {
            _passed++;
            Console.WriteLine($"  ok    {what}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"  FAIL  {what}: expected {expected}, got {actual}");
        }
    }

    private static void Fail(string what, string why)
    {
        _failed++;
        Console.WriteLine($"  FAIL  {what}: {why}");
    }

    /// <summary>
    /// Stops the whole run rather than the current case. The lesson from
    /// DESKTOP-SAFETY-WARNING.md is that a harness which carries on after losing
    /// its target starts acting on somebody else's window.
    /// </summary>
    private static void Abort(string why)
    {
        _aborted = true;
        Console.WriteLine($"  ABORT  {why}");
    }
}

/// <summary>
/// The window this harness injects into: borderless, topmost, and placed where the
/// pointer already is so that nothing has to be moved.
/// </summary>
internal sealed partial class TargetWindow : IDisposable
{
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out CursorPoint point);

    [LibraryImport("user32.dll")]
    private static partial IntPtr WindowFromPoint(CursorPoint point);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetAncestor(IntPtr window, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetForegroundWindow")]
    private static partial IntPtr GetForegroundWindowCore();

    /// <summary>
    /// Declared here rather than borrowed from the module: the harness is the only
    /// thing that needs it, and the module's Win32 surface is kept to what the
    /// module itself uses.
    /// </summary>
    internal static IntPtr ForegroundWindow() => GetForegroundWindowCore();

    /// <summary>
    /// A POINT of this assembly's own. The source generator will not marshal a
    /// struct from another assembly without runtime marshalling being switched off
    /// for the whole project, which is a large change to make for two fields.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint
    {
        public int X;
        public int Y;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private const uint GaRoot = 2;

    private readonly Window _window;
    private readonly ScrollViewer? _scroller;
    private readonly TextBox? _box;

    internal IntPtr Handle { get; private set; }

    internal string Bounds { get; private set; } = "";

    /// <summary>Net wheel events the window itself saw: +1 up, -1 down.</summary>
    internal int WheelsReceived { get; private set; }

    /// <summary>How many wheel events the window saw, which is what smoothing changes.</summary>
    internal int WheelEvents { get; private set; }

    /// <summary>
    /// Sideways wheel messages the window received. WPF raises no event for
    /// WM_MOUSEHWHEEL, so this is counted straight off the window procedure.
    /// It is the only way to prove a vertical gesture really left as a sideways
    /// one rather than merely being swallowed.
    /// </summary>
    internal int HorizontalWheels { get; private set; }

    /// <summary>Their deltas added up. A glide has to add up to the notch it replaced.</summary>
    internal int WheelDeltaTotal { get; private set; }

    /// <summary>Forgets all three, so one case cannot read another case's numbers.</summary>
    internal void ResetCounters()
    {
        WheelsReceived = 0;
        WheelEvents = 0;
        WheelDeltaTotal = 0;
        HorizontalWheels = 0;
    }

    private TargetWindow(Window window, ScrollViewer? scroller, TextBox? box)
    {
        _window = window;
        _scroller = scroller;
        _box = box;
    }

    /// <summary>A scrollable window, placed under the pointer without moving it.</summary>
    internal static TargetWindow AtCursor()
    {
        var content = new StackPanel();
        for (var i = 0; i < 120; i++)
        {
            content.Children.Add(new TextBlock
            {
                Text = $"line {i.ToString(CultureInfo.InvariantCulture)}",
                Foreground = Brushes.Gainsboro,
                FontSize = 16,
                Margin = new Thickness(12, 2, 0, 2),
            });
        }

        var scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
            Content = content,
        };

        var window = Shell("Islet input harness — scroll target", scroller);
        var target = new TargetWindow(window, scroller, null);
        target.Place();

        // Counts what the window actually receives, so a run that proves nothing
        // says so instead of looking like a failed inversion.
        scroller.PreviewMouseWheel += (_, e) =>
        {
            target.WheelsReceived += Math.Sign(e.Delta);
            target.WheelEvents++;
            target.WheelDeltaTotal += e.Delta;
        };

        // Activated on purpose. Windows routes WM_MOUSEWHEEL to the focused
        // window unless "scroll inactive windows on hover" is on, and whether it
        // is, is a setting belonging to whoever owns the machine — not something a
        // test should depend on. Taking the foreground makes the delivery certain,
        // and every injection re-checks that this window still has it.
        window.Activate();
        scroller.Focus();

        scroller.ScrollToVerticalOffset(600);
        window.UpdateLayout();
        return target;
    }

    /// <summary>A window with a focused text box, for the lock run.</summary>
    internal static TargetWindow WithTextBox()
    {
        var box = new TextBox
        {
            FontSize = 22,
            Margin = new Thickness(20),
            MinHeight = 60,
        };

        var window = Shell("Islet input harness — lock target", box);
        var target = new TargetWindow(window, null, box);
        target.Place();

        box.Focus();
        return target;
    }

    private static Window Shell(string title, UIElement content) => new()
    {
        Title = title,
        WindowStyle = WindowStyle.None,
        ResizeMode = ResizeMode.NoResize,
        ShowInTaskbar = false,
        Topmost = true,

        // Activated, unlike the module's own panels: Windows routes a wheel event
        // to the focused window unless the machine's owner has switched on
        // hover-scrolling, and a harness must not depend on their settings.
        ShowActivated = true,
        Background = new SolidColorBrush(Color.FromRgb(0x1D, 0x1C, 0x24)),
        Width = 520,
        Height = 380,
        Content = content,
    };

    /// <summary>
    /// Puts the window around the pointer, in physical pixels, without moving the
    /// pointer. The process is per-monitor v2 aware, so these are the same
    /// coordinates <c>GetCursorPos</c> reported.
    /// </summary>
    private void Place()
    {
        _window.Show();
        Handle = new WindowInteropHelper(_window).Handle;

        // WPF has no event for a sideways wheel, so it is taken off the window
        // procedure directly. Nothing is handled here: the message is counted and
        // passed on exactly as it arrived.
        if (Handle != IntPtr.Zero && HwndSource.FromHwnd(Handle) is { } source)
        {
            source.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool _) =>
            {
                if (msg == 0x020E) HorizontalWheels++;
                return IntPtr.Zero;
            });
        }

        if (!GetCursorPos(out var cursor)) return;

        const uint SwpShowwindow = 0x0040;
        const int Width = 520;
        const int Height = 380;

        // Kept on the screen the pointer is on. A window hanging off the top of
        // the desktop still receives input, but a screenshot of it is useless and
        // a half-visible test target invites the wrong diagnosis.
        var screen = Islet.Core.Screens.All().FirstOrDefault(s => s.Bounds.Contains(cursor.X, cursor.Y))
                     ?? Islet.Core.Screens.Primary();

        var left = cursor.X - (Width / 2);
        var top = cursor.Y - (Height / 2);

        if (screen is not null)
        {
            left = Math.Clamp(left, screen.Bounds.Left, Math.Max(screen.Bounds.Left, screen.Bounds.Right - Width));
            top = Math.Clamp(top, screen.Bounds.Top, Math.Max(screen.Bounds.Top, screen.Bounds.Bottom - Height));

            // Clamping may have moved the window off the pointer. Nothing is
            // injected unless CoversCursor agrees, so this merely improves the
            // odds; it never lets an injection through on its own.
        }

        SetWindowPos(Handle, new IntPtr(-1), left, top, Width, Height, SwpShowwindow);

        Bounds = $"{left},{top} {Width}x{Height}";
        _window.UpdateLayout();
    }

    /// <summary>
    /// True when this window really is the one the pointer is over. Asked again
    /// before every single injection, never once at startup.
    /// </summary>
    internal bool CoversCursor()
    {
        if (Handle == IntPtr.Zero) return false;
        if (!GetCursorPos(out var cursor)) return false;

        var under = WindowFromPoint(cursor);
        if (under == IntPtr.Zero) return false;

        // WindowFromPoint returns the child, so compare roots.
        var root = GetAncestor(under, GaRoot);
        return root == Handle || under == Handle;
    }

    internal void Activate()
    {
        _window.Show();
        _window.Activate();
        _box?.Focus();
    }

    /// <summary>
    /// Asks for the foreground the insistent way. A process that does not already
    /// hold the foreground is only granted it at Windows's discretion, so
    /// <see cref="Activate"/> is a request rather than a result; going briefly
    /// topmost is what makes it stick. The caller still has to pump and then check,
    /// because this cannot promise anything either.
    /// </summary>
    internal void Raise()
    {
        _window.Show();
        _window.Topmost = true;
        _window.Activate();
        _window.Topmost = false;
        _box?.Focus();
    }

    internal double Offset => _scroller?.VerticalOffset ?? 0;

    internal void ScrollTo(double offset) => _scroller?.ScrollToVerticalOffset(offset);

    internal string Text => _box?.Text ?? "";

    internal Window Window => _window;

    public void Dispose()
    {
        try { _window.Close(); }
        catch (InvalidOperationException) { }
    }
}

/// <summary>
/// Islet's real theme, loaded as loose XAML from the repository.
///
/// Since the colours became DynamicResource, a page rendered without them comes
/// out unstyled — and a DynamicResource whose key is missing falls back silently
/// rather than throwing, so a screenshot taken without this quietly stops
/// resembling what anybody sees.
/// </summary>
internal static class Theme
{
    internal static void Merge(Application app)
    {
        var root = RepositoryRoot();
        if (root is null) return;

        foreach (var name in new[] { "Theme.xaml", "Theme.Dark.xaml" })
        {
            var path = Path.Combine(root, "src", "Islet.App", name);
            if (!File.Exists(path)) continue;

            try
            {
                app.Resources.MergedDictionaries.Add(
                    new ResourceDictionary { Source = new Uri(path, UriKind.Absolute) });
            }
            catch (Exception ex) when (ex is IOException or UriFormatException or XamlLoadFailure)
            {
                Console.WriteLine($"  --    theme {name} not loaded: {ex.Message}");
            }
        }
    }

    private static string? RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Islet.slnx"))) return directory.FullName;
            directory = directory.Parent;
        }

        return null;
    }
}

/// <summary>A loader failure worth naming rather than catching everything.</summary>
internal sealed class XamlLoadFailure : Exception
{
    public XamlLoadFailure() { }

    public XamlLoadFailure(string message) : base(message) { }

    public XamlLoadFailure(string message, Exception inner) : base(message, inner) { }
}
