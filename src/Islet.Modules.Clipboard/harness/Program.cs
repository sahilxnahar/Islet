// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.Clipboard;
using WpfClipboard = System.Windows.Clipboard;

namespace Islet.Modules.Clipboard.Harness;

/// <summary>
/// The live harness: the module's own <see cref="ClipboardWatcher"/> and
/// <see cref="ClipboardAutoClear"/>, started outside the Islet host, driving the
/// real Windows clipboard.
///
/// <para>The table checks in tests\ prove what <see cref="UrlCleaner"/> computes.
/// They cannot prove that the rewritten link actually lands on the clipboard, that
/// the module's own write does not come straight back round as a new copy, or that
/// a session-lock notification really arrives on this machine. Those need the real
/// thing, which is this.</para>
///
/// <para><b>This program changes your clipboard.</b> It saves whatever text is on
/// it at the start and puts it back at the end, including after a Ctrl+C, but a
/// non-text clipboard (an image, a file list) cannot be saved and is lost. With
/// <c>-lock</c> it also locks the workstation, which is why that is a switch and
/// not the default.</para>
///
/// <para><b>It writes nothing into <c>%APPDATA%\Islet</c>.</b> The first thing
/// <c>Main</c> does is point <see cref="Log.Directory"/> at a fresh folder under
/// TEMP, so the log, and any settings or history file a future change might cause
/// this to save, land there. It also never calls <c>Save()</c> on the store or the
/// options — but that is now a second line of defence rather than the only one.
/// A real Islet may be running against the real folder and reading those files
/// while this runs, and its log must not have test lines interleaved into it:
/// a "cleared automatically (timer)" line from here is indistinguishable from the
/// product doing it, and has already been read that way once.</para>
/// </summary>
internal static class Program
{
    private const string UndoUrl = "https://example.com/article?utm_source=newsletter&utm_medium=email&id=42&fbclid=IwAR0harnesstest";

    /// <summary>
    /// Sends everything this process writes — the log, and any settings or history
    /// file a future change might cause it to save — to a fresh folder under TEMP,
    /// using the seam <see cref="Log"/> documents for exactly this.
    ///
    /// <para>Both variables are required by <see cref="Log"/>, deliberately: one
    /// switch to be wrong about rather than two. The folder is left behind on
    /// purpose, because the log in it is the record of the run.</para>
    /// </summary>
    private static void UseAThrowawayDataDirectory()
    {
        var folder = Path.Combine(
            Path.GetTempPath(),
            "islet-clipboard-harness",
            DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));

        Directory.CreateDirectory(folder);

        Environment.SetEnvironmentVariable("ISLET_UPDATE_FEED", "harness");
        Environment.SetEnvironmentVariable("ISLET_TEST_DATA", folder);

        // Read it back from Log rather than trusting the two variables above: if
        // the seam ever stops honouring them this prints %APPDATA%\Islet and the
        // run is visibly not isolated, instead of quietly writing where it should
        // not.
        Console.WriteLine($"  data directory: {Log.Directory}");

        if (!string.Equals(Log.Directory, folder, StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("  WARNING: not isolated — this run would write to the real Islet folder.");
        }
    }

    private static int _passed;
    private static int _failed;

    private static Dispatcher _ui = null!;
    private static string? _savedClipboard;

    [STAThread]
    private static int Main(string[] args)
    {
        // Before anything else, and before anything touches Islet.Core.Log: this is
        // what points every file this process could write at a throwaway folder
        // rather than at %APPDATA%\Islet. Log.Directory is a static readonly
        // resolved on first use, so it has to happen here or not at all.
        //
        // The harness already avoided calling Save on the store and the options,
        // but "we are careful not to write" is the wrong guarantee when a real
        // Islet may be running against the same folder and reading those files.
        // One wrong line here could hand a live instance a settings file it never
        // had. This makes that impossible rather than unlikely.
        //
        // It also stops the harness logging into the user's log.txt, which matters
        // more than it sounds: those lines are indistinguishable from the product's
        // own, and a teammate reading log.txt has no way to tell that a
        // "cleared automatically (timer)" line came from a test and not from the
        // feature misbehaving on their machine.
        UseAThrowawayDataDirectory();

        var lockTest = args.Any(a => string.Equals(a, "-lock", StringComparison.OrdinalIgnoreCase));

        // A WPF Application so that the toast, if it is ever shown, has somewhere
        // to look for resources. ShutdownMode means closing a window does not take
        // the harness down with it.
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        _ui = Dispatcher.CurrentDispatcher;

        var exit = 0;
        var worker = new Thread(() =>
        {
            try
            {
                exit = Run(lockTest);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  harness crashed: {ex}");
                exit = 2;
            }
            finally
            {
                RestoreClipboard();
                _ui.InvokeShutdown();
            }
        });

        worker.Start();
        Dispatcher.Run();
        worker.Join();

        return exit;
    }

    private static int Run(bool lockTest)
    {
        Console.WriteLine("Islet — clipboard module LIVE harness");
        Console.WriteLine("This writes to the real clipboard. Current contents are restored at the end.");
        Console.WriteLine();

        _savedClipboard = OnUi(() => WpfClipboard.ContainsText() ? WpfClipboard.GetText() : null);
        Console.WriteLine(_savedClipboard is null
            ? "  (nothing text-shaped on the clipboard to save)"
            : $"  saved {_savedClipboard.Length} characters of clipboard text to restore afterwards");

        // Short timer so the harness finishes in a reasonable time. The settings
        // page floors this at ten seconds for a human; the model does not, because
        // the floor is a UI judgement rather than a safety one.
        var options = new ClipboardOptions
        {
            CleanLinks = true,
            AnnounceCleanedLinks = false,
            AutoClearAfterSeconds = 4,
            AutoClearOnLock = lockTest,
            AutoClearOnSleep = false,
        };

        var store = new ClipboardStore(options);

        ClipboardWatcher? watcher = null;
        ClipboardAutoClear? autoClear = null;

        try
        {
            CleaningPhases(options, store, ref watcher, ref autoClear);
            TimerPhases(options, store, ref watcher, ref autoClear);
            DefaultsNeverClear(store);
            ModuleSaysWhatHappened();
            MidPasteSignal();
            UiSmoke(options, store);

            if (lockTest) LockPhase(options, store, watcher!, autoClear!);
            else Console.WriteLine("\n  (lock test skipped — pass -lock to run it)");
        }
        finally
        {
            OnUi(() =>
            {
                autoClear?.Dispose();
                watcher?.Dispose();
                return 0;
            });
        }

        Console.WriteLine();
        Console.WriteLine($"{_passed} passed, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------

    private static void CleaningPhases(
        ClipboardOptions options, ClipboardStore store,
        ref ClipboardWatcher? watcher, ref ClipboardAutoClear? autoClear)
    {
        Section("Cleaning a real link on the real clipboard");

        Start(options, store, ref watcher, ref autoClear);

        // A link with tracking in it, copied as the user would copy it.
        var left = Copy(UndoUrl);
        Is("the tracking parameters are gone from the clipboard",
            left, "https://example.com/article?id=42");

        Is("the history entry holds the cleaned link",
            store.Entries.FirstOrDefault()?.Text, "https://example.com/article?id=42");
        Is("the history entry holds the original, so there is an undo",
            store.Entries.FirstOrDefault()?.OriginalText, UndoUrl);
        Check("the history entry is marked as cleaned",
            store.Entries.FirstOrDefault()?.WasCleaned == true);

        // Islet's own rewrite comes back round as a clipboard change. If that were
        // treated as a fresh copy it would be cleaned again, for ever.
        Check("the rewrite did not land in the history as a second entry",
            store.Entries.Count == 1);

        Is("a load-bearing si on Spotify is left alone",
            Copy("https://open.spotify.com/track/4cOdK2wGLETKBW3PvgPWqT?si=harnesstest"),
            "https://open.spotify.com/track/4cOdK2wGLETKBW3PvgPWqT?si=harnesstest");

        Is("si goes and the timestamp stays on a youtu.be link",
            Copy("https://youtu.be/dQw4w9WgXcQ?si=harnesstest&t=43"),
            "https://youtu.be/dQw4w9WgXcQ?t=43");

        Is("an ordinary link is untouched",
            Copy("https://example.com/plain?a=1"), "https://example.com/plain?a=1");

        Is("ordinary text is untouched",
            Copy("not a link at all"), "not a link at all");

        // The undo path the toast's button and Ctrl+Enter both go through.
        var entry = store.Entries.LastOrDefault(e => e.WasCleaned);
        Check("there is a cleaned entry to undo", entry is not null);

        if (entry?.OriginalText is { } original)
        {
            var live = watcher!;
            OnUi(() => live.RestoreToClipboard(original));
            Settle();

            Is("Undo puts the original link back on the clipboard", Read(), original);
            Check("and the restored link was not re-cleaned into a new entry",
                !store.Entries.Any(e => string.Equals(e.Text, original, StringComparison.Ordinal)));
        }

        Stop(ref watcher, ref autoClear);
    }

    private static void TimerPhases(
        ClipboardOptions options, ClipboardStore store,
        ref ClipboardWatcher? watcher, ref ClipboardAutoClear? autoClear)
    {
        Section("Clearing on a timer, and refusing to");

        // Something Islet never saw arrive: on the clipboard BEFORE anything is
        // listening. This is the "copied before Islet started" case, and the guard
        // that stops auto-clear destroying it.
        OnUi(() => { WpfClipboard.SetText("harness: copied before Islet was watching"); return 0; });
        Settle();

        Start(options, store, ref watcher, ref autoClear);

        Console.WriteLine($"    waiting {options.AutoClearAfterSeconds + 3}s for the timer not to fire …");
        Thread.Sleep(TimeSpan.FromSeconds(options.AutoClearAfterSeconds + 3));

        Is("content Islet did not watch arrive is NOT cleared",
            Read(), "harness: copied before Islet was watching");

        // Now a copy it did see.
        _ = Copy("harness: a secret the timer should take away");
        Is("it is on the clipboard before the timer",
            Read(), "harness: a secret the timer should take away");
        Console.WriteLine($"    waiting {options.AutoClearAfterSeconds + 3}s for the timer to fire …");
        Thread.Sleep(TimeSpan.FromSeconds(options.AutoClearAfterSeconds + 3));

        var after = Read();
        Check("content Islet watched arrive IS cleared by the timer",
            string.IsNullOrEmpty(after));

        if (!string.IsNullOrEmpty(after))
            Console.WriteLine($"            clipboard still holds {after.Length} characters");

        Stop(ref watcher, ref autoClear);
    }

    /// <summary>
    /// What the log actually says about the hotkey, read back off disk.
    ///
    /// <para>The bug this exists for: the watcher correctly logged that Windows had
    /// refused the combination, and then the module logged "watching, hotkey 'X'"
    /// on the next line regardless. Two lines contradicting each other, and the
    /// second one is the one that reads like the summary — so anyone asked why
    /// Ctrl+Alt+V does nothing was told it was working.</para>
    ///
    /// <para>This starts and stops a real <see cref="ClipboardModule"/> and greps
    /// the log it wrote. Only safe to do because the log now goes to a throwaway
    /// folder: against the real one this would be writing test lines into the
    /// user's log, which is the other half of what went wrong here.</para>
    /// </summary>
    private static void ModuleSaysWhatHappened()
    {
        Section("The startup log tells the truth about the hotkey");

        // Whatever this machine happens to be doing. Usually granted, and then this
        // only proves the ordinary line still reads correctly.
        StartAModuleAndReadTheLog("as the machine is");

        // And now the case that was broken, made to happen rather than waited for:
        // take Ctrl+Alt+V first, so the module genuinely cannot have it. Windows
        // gives a combination to one window, so this is the real refusal the user
        // hits when another app got there first — not a stubbed flag.
        var blocker = OnUi(() =>
        {
            var source = new System.Windows.Interop.HwndSource(
                new System.Windows.Interop.HwndSourceParameters("Islet clipboard harness hotkey blocker")
                {
                    ParentWindow = new IntPtr(-3),
                    WindowStyle = 0,
                });

            var took = NativeHelpers.RegisterHotKey(
                source.Handle, 0x4242, NativeHelpers.ModControl | NativeHelpers.ModAlt, NativeHelpers.VkV);

            return (source, took);
        });

        Check("the harness could take Ctrl+Alt+V for itself", blocker.took);

        try
        {
            if (blocker.took)
            {
                StartAModuleAndReadTheLog("with the hotkey taken");
                SettingsPageAgainstARealRefusal();
            }
        }
        finally
        {
            OnUi(() =>
            {
                if (blocker.took) _ = NativeHelpers.UnregisterHotKey(blocker.source.Handle, 0x4242);
                blocker.source.Dispose();
                return 0;
            });
        }
    }

    /// <summary>
    /// The settings page built by the module itself, while the hotkey really is
    /// held elsewhere.
    ///
    /// <para>The UI smoke phase drives the same page with a stub, which proves the
    /// control is wired up. This proves the wiring reaches the real watcher — that
    /// the page a user opens after the shortcut stopped working actually says so.
    /// That page showing the combination exactly as it does when it works was the
    /// second half of the bug, and the half the user would have hit.</para>
    /// </summary>
    private static void SettingsPageAgainstARealRefusal()
    {
        Check("the settings page warns when the module's own hotkey was refused", OnUi(() =>
        {
            var module = new ClipboardModule();

            try
            {
                module.Start();

                if (!ModuleHotkeyRefused(module))
                {
                    Console.WriteLine("      (skipped: the module got the hotkey after all)");
                    return true;
                }

                var page = (ClipboardSettingsView)module.CreateSettingsView();
                var warning = (System.Windows.Controls.TextBlock)page.FindName("HotkeyWarning");

                var shown = warning.Visibility == System.Windows.Visibility.Visible;
                if (shown) Console.WriteLine($"      page says: {warning.Text}");

                return shown;
            }
            finally
            {
                module.Stop();
                module.Dispose();
            }
        }));
    }

    /// <summary>
    /// Starts a real module, stops it, and asserts that what it wrote to the log
    /// matches what actually happened with the hotkey.
    /// </summary>
    private static void StartAModuleAndReadTheLog(string label)
    {
        var before = File.Exists(Log.FilePath) ? File.ReadAllLines(Log.FilePath).Length : 0;

        var refused = OnUi(() =>
        {
            var module = new ClipboardModule();
            module.Start();

            // Ask the module's own watcher, so the expectation below is built from
            // the same answer the log line was built from rather than from a guess
            // about what this machine is holding.
            var unavailable = ModuleHotkeyRefused(module);

            module.Stop();
            module.Dispose();
            return unavailable;
        });

        var written = File.ReadAllLines(Log.FilePath).Skip(before).ToArray();

        var plain = written.Any(l => l.Contains("clipboard: watching, hotkey", StringComparison.Ordinal));
        var warned = written.Any(l => l.Contains("is held by another app", StringComparison.Ordinal));
        var failed = written.Any(l => l.Contains("could not claim the hotkey", StringComparison.Ordinal));

        Console.WriteLine($"    {label}: Ctrl+Alt+V was {(refused ? "REFUSED" : "granted")}");

        Check($"{label}: exactly one 'watching' line was written", plain ^ warned);

        // The actual regression, stated as the shape it had: the failure line and
        // the everything-is-fine line must never appear together.
        Check($"{label}: the log never both reports the failure and claims the hotkey",
            !(failed && plain));

        if (refused)
        {
            Check($"{label}: a refused hotkey is reported as held by another app", warned);
            Check($"{label}: and the failure line is there too", failed);
        }
        else
        {
            Check($"{label}: a granted hotkey is reported plainly", plain);
            Check($"{label}: with no failure line", !failed);
        }

        foreach (var line in written.Where(l => l.Contains("hotkey", StringComparison.OrdinalIgnoreCase) || l.Contains("watching", StringComparison.Ordinal)))
            Console.WriteLine($"      log: {line.Trim()}");
    }

    /// <summary>
    /// Whether the module's watcher was refused the hotkey. Reaches for the private
    /// field because the alternative is duplicating the module's wiring here and
    /// testing the copy instead of the thing.
    /// </summary>
    private static bool ModuleHotkeyRefused(ClipboardModule module)
    {
        var field = typeof(ClipboardModule).GetField(
            "_watcher",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        return field?.GetValue(module) is ClipboardWatcher w && w.HotkeyUnavailable;
    }

    /// <summary>
    /// The claim everything else rests on: <b>a default install never clears the
    /// clipboard.</b>
    ///
    /// <para>Every other phase here runs with the timer deliberately switched on
    /// and short, which is the opposite of how the feature ships. That leaves the
    /// one case nobody was testing — the one every user is actually in — resting on
    /// reading the guards and believing them. It is also the only failure in this
    /// feature that would destroy something while the feature is switched off, so
    /// it is the one worth a live check rather than an argument.</para>
    ///
    /// <para>Fresh <see cref="ClipboardOptions"/>, nothing set: every trigger off,
    /// as a machine with no clipboard-settings.json would have it.</para>
    /// </summary>
    private static void DefaultsNeverClear(ClipboardStore store)
    {
        Section("A default install never clears anything");

        var defaults = new ClipboardOptions();

        Check("the timer is off in a fresh ClipboardOptions", defaults.AutoClearAfterSeconds == 0);
        Check("on-lock is off", !defaults.AutoClearOnLock);
        Check("on-sleep is off", !defaults.AutoClearOnSleep);
        Check("so nothing would be hooked", !defaults.AnyAutoClear);

        ClipboardWatcher? watcher = null;
        ClipboardAutoClear? autoClear = null;

        Start(defaults, store, ref watcher, ref autoClear);

        // A copy the watcher sees and arms on — the exact path that would start a
        // countdown if the interval were not being checked before the timer is
        // started. Twelve seconds is longer than any plausible accidental interval
        // and far longer than a zero one, which would fire on the next tick.
        const string Secret = "harness: this must still be here in twelve seconds";
        _ = Copy(Secret);

        Console.WriteLine("    waiting 12s for a clear that must not come …");
        Thread.Sleep(TimeSpan.FromSeconds(12));

        Is("a copy is untouched with every trigger off", Read(), Secret);

        Stop(ref watcher, ref autoClear);
    }

    /// <summary>
    /// Not the deferral itself — that needs a real paste to be in flight — but the
    /// signal the deferral is built on, confirmed to work on this machine. A
    /// mid-paste guard whose signal never fires is inert, which is the worst way
    /// for a guard to be wrong: it looks present and does nothing.
    ///
    /// <para>This is also where the guard's original form was caught being
    /// exactly that. <c>GetOpenClipboardWindow</c> answers zero while a process
    /// that called <c>OpenClipboard(NULL)</c> holds the clipboard, so a guard
    /// built on it alone would miss that holder entirely. The probe below — try to
    /// open it and see — catches every holder, and is what the module now
    /// uses.</para>
    /// </summary>
    private static void MidPasteSignal()
    {
        Section("The mid-paste signal");

        Check("nothing holds the clipboard to start with",
            NativeHelpers.GetOpenClipboardWindow() == IntPtr.Zero && CanOpenClipboard());

        // Held open the way a real application holds it during a paste: by one of
        // its own windows, on another thread from the one asking.
        var named = IntPtr.Zero;
        var probeRefused = false;

        var holder = OnUi(() =>
        {
            var source = new System.Windows.Interop.HwndSource(
                new System.Windows.Interop.HwndSourceParameters("Islet clipboard harness holder")
                {
                    ParentWindow = new IntPtr(-3),
                    WindowStyle = 0,
                });

            return (source, opened: NativeHelpers.OpenClipboard(source.Handle));
        });

        try
        {
            Check("a window opened the clipboard for the test", holder.opened);

            named = NativeHelpers.GetOpenClipboardWindow();
            probeRefused = !CanOpenClipboard();
        }
        finally
        {
            // Unconditional, and on the thread that opened it. A harness that left
            // the clipboard open would freeze copy and paste for the whole machine.
            OnUi(() =>
            {
                if (holder.opened) _ = NativeHelpers.CloseClipboard();
                holder.source.Dispose();
                return 0;
            });
        }

        Check("GetOpenClipboardWindow names the window holding it", named != IntPtr.Zero);
        Check("and the open probe is refused while it is held", probeRefused);
        Check("the clipboard is free again once it is released", CanOpenClipboard());

        // Reported rather than asserted: this is about what Windows does, not
        // about what the module does, and the module's guard treats both signals
        // as advisory anyway.
        ReportNullHandleHolder();
    }

    private static void ReportNullHandleHolder()
    {
        if (!NativeHelpers.OpenClipboard(IntPtr.Zero))
        {
            Console.WriteLine("    note  could not open the clipboard with a NULL handle to check");
            return;
        }

        var named = NativeHelpers.GetOpenClipboardWindow();
        var othersBlocked = !CanOpenClipboardFromAnotherThread();

        _ = NativeHelpers.CloseClipboard();

        Console.WriteLine($"    note  held open with a NULL window handle: " +
                          $"GetOpenClipboardWindow says {(named == IntPtr.Zero ? "nothing" : "a window")}, " +
                          $"other threads are {(othersBlocked ? "blocked" : "NOT blocked")}");
    }

    private static bool CanOpenClipboard()
    {
        if (!NativeHelpers.OpenClipboard(IntPtr.Zero)) return false;
        _ = NativeHelpers.CloseClipboard();
        return true;
    }

    /// <summary>
    /// OpenClipboard succeeds again for a thread that already holds it, so the
    /// probe has to be asked from somewhere else to mean anything.
    /// </summary>
    private static bool CanOpenClipboardFromAnotherThread()
    {
        var result = false;
        var thread = new Thread(() => result = CanOpenClipboard());
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return result;
    }

    /// <summary>
    /// Builds each piece of UI once.
    ///
    /// <para>A XAML mistake — a misspelled resource key, an <c>x:Name</c> the
    /// code-behind expects and the markup does not have, a binding to a property
    /// that is not there — compiles perfectly and throws the first time the thing
    /// is opened. For the settings page that is the first thing a user does with
    /// this feature, so "it compiles" is not enough to claim it works.</para>
    ///
    /// <para>Nothing is left on screen: the toast is shown, because showing it is
    /// the part that can fail, and closed again immediately.</para>
    /// </summary>
    private static void UiSmoke(ClipboardOptions options, ClipboardStore store)
    {
        Section("The UI is built at least once");

        Check("the settings page builds", OnUi(() =>
        {
            try
            {
                _ = new ClipboardSettingsView(options, () => { }, () => { }, () => { }, () => false);
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"            {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }));

        // The surface the user looks at when the shortcut does nothing. It used to
        // render identically whether or not Windows had given us the combination,
        // which answered the question wrongly rather than not at all.
        Check("the settings page says so when the hotkey was refused", OnUi(() =>
        {
            try
            {
                var page = new ClipboardSettingsView(options, () => { }, () => { }, () => { }, () => true);
                var warning = (System.Windows.Controls.TextBlock)page.FindName("HotkeyWarning");

                return warning.Visibility == System.Windows.Visibility.Visible
                       && warning.Text.Contains(options.Hotkey, StringComparison.Ordinal);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"            {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }));

        Check("and stays quiet when it was not", OnUi(() =>
        {
            var page = new ClipboardSettingsView(options, () => { }, () => { }, () => { }, () => false);
            var warning = (System.Windows.Controls.TextBlock)page.FindName("HotkeyWarning");

            return warning.Visibility != System.Windows.Visibility.Visible;
        }));

        Check("the history window builds, with a cleaned entry in it", OnUi(() =>
        {
            ClipboardHistoryWindow? window = null;
            try
            {
                var w = new ClipboardWatcher(options, store);
                window = new ClipboardHistoryWindow(store, w);
                w.Dispose();
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"            {ex.GetType().Name}: {ex.Message}");
                return false;
            }
            finally
            {
                window?.Close();
            }
        }));

        Check("the cleaned-link toast shows and closes", OnUi(() =>
        {
            try
            {
                CleanedLinkToast.Show(["utm_source", "fbclid"], () => { });
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"            {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }));

        Thread.Sleep(600);
        OnUi(() => { CleanedLinkToast.CloseAny(); return 0; });
        Thread.Sleep(400);
    }

    private static void LockPhase(
        ClipboardOptions options, ClipboardStore store,
        ClipboardWatcher watcher, ClipboardAutoClear autoClear)
    {
        Section("Clearing on session lock");

        ClipboardWatcher? w = watcher;
        ClipboardAutoClear? a = autoClear;

        // No timer in this phase: the clear under test has to be the lock's doing.
        options.AutoClearAfterSeconds = 0;
        Start(options, store, ref w, ref a);

        var locked = 0;
        void OnSwitch(object s, Microsoft.Win32.SessionSwitchEventArgs e)
        {
            Console.WriteLine($"    session event: {e.Reason}");
            if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock) Interlocked.Exchange(ref locked, 1);
        }

        Microsoft.Win32.SystemEvents.SessionSwitch += OnSwitch;

        try
        {
            _ = Copy("harness: a secret the lock should take away");
            Is("it is on the clipboard before the lock",
                Read(), "harness: a secret the lock should take away");

            Console.WriteLine();
            Console.WriteLine("    locking the workstation now. Log back in to let the harness finish.");
            Console.WriteLine();

            // Give the console a moment to flush before the screen goes.
            Thread.Sleep(1500);

            if (!NativeHelpers.LockWorkStation())
            {
                Console.WriteLine("    LockWorkStation refused; cannot test this path.");
                _failed++;
                return;
            }

            // The handler runs while the session is locked. Waiting past that is
            // waiting for the user to come back.
            var waited = 0;
            while (Volatile.Read(ref locked) == 0 && waited < 120)
            {
                Thread.Sleep(500);
                waited++;
            }

            Check("a SessionLock notification arrived", Volatile.Read(ref locked) == 1);

            // Give the posted clear a moment, then look.
            Thread.Sleep(1500);

            var after = Read();
            Check("the clipboard was emptied on lock", string.IsNullOrEmpty(after));

            if (!string.IsNullOrEmpty(after))
                Console.WriteLine($"            clipboard still holds {after.Length} characters");
        }
        finally
        {
            Microsoft.Win32.SystemEvents.SessionSwitch -= OnSwitch;
            Stop(ref w, ref a);
        }
    }

    // ------------------------------------------------------------------

    private static void Start(
        ClipboardOptions options, ClipboardStore store,
        ref ClipboardWatcher? watcher, ref ClipboardAutoClear? autoClear)
    {
        if (watcher is not null) return;

        var w = OnUi(() =>
        {
            var clear = new ClipboardAutoClear(options, _ui, isUserBusy: () => false, beforeClear: () => { });
            clear.Refresh(options);

            var created = new ClipboardWatcher(options, store);
            created.ClipboardSeen += (_, sequence) => clear.Arm(sequence);
            created.Start();

            return (created, clear);
        });

        watcher = w.created;
        autoClear = w.clear;
        Settle();
    }

    private static void Stop(ref ClipboardWatcher? watcher, ref ClipboardAutoClear? autoClear)
    {
        var w = watcher;
        var a = autoClear;

        OnUi(() =>
        {
            a?.Dispose();
            w?.Dispose();
            return 0;
        });

        watcher = null;
        autoClear = null;
    }

    /// <summary>Puts text on the clipboard as a user's copy, then returns what is left there.</summary>
    private static string? Copy(string text)
    {
        OnUi(() => { WpfClipboard.SetText(text); return 0; });
        Settle();
        return Read();
    }

    private static string? Read() =>
        OnUi(() => WpfClipboard.ContainsText() ? WpfClipboard.GetText() : null);

    /// <summary>
    /// Long enough for WM_CLIPBOARDUPDATE to be delivered and handled, and for the
    /// module's own rewrite to go round the same loop a second time.
    /// </summary>
    private static void Settle() => Thread.Sleep(450);

    private static T OnUi<T>(Func<T> work) => _ui.Invoke(work, DispatcherPriority.Send);

    private static void RestoreClipboard()
    {
        if (_savedClipboard is null) return;

        try
        {
            _ui.Invoke(() => WpfClipboard.SetText(_savedClipboard), DispatcherPriority.Send);
            Console.WriteLine();
            Console.WriteLine("  your clipboard has been put back.");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  could not restore your clipboard ({ex.GetType().Name}).");
        }
    }

    // ------------------------------------------------------------------

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine($"  {title}");
        Console.WriteLine($"  {new string('-', title.Length)}");
    }

    private static void Is(string label, string? got, string? want)
    {
        if (string.Equals(got, want, StringComparison.Ordinal))
        {
            Pass(label);
            return;
        }

        _failed++;
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"    FAIL  {label}"));
        Console.WriteLine($"            got:  {got ?? "(nothing)"}");
        Console.WriteLine($"            want: {want ?? "(nothing)"}");
    }

    private static void Check(string label, bool condition)
    {
        if (condition) Pass(label);
        else
        {
            _failed++;
            Console.WriteLine($"    FAIL  {label}");
        }
    }

    private static void Pass(string label)
    {
        _passed++;
        Console.WriteLine($"    ok    {label}");
    }
}

/// <summary>
/// The handful of Win32 calls the harness needs for itself. Deliberately not in
/// the module: nothing in Islet locks the workstation, and nothing in Islet opens
/// the clipboard by hand.
/// </summary>
internal static partial class NativeHelpers
{
    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetOpenClipboardWindow();

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool OpenClipboard(IntPtr hwnd);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseClipboard();

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool LockWorkStation();

    // Used to take Ctrl+Alt+V away from the module on purpose, so the "another
    // app is holding it" path can be tested on a machine where nothing happens to
    // be holding it.
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnregisterHotKey(IntPtr hwnd, int id);

    internal const uint ModAlt = 0x0001;
    internal const uint ModControl = 0x0002;
    internal const uint ModShift = 0x0004;
    internal const uint VkV = 0x56;
}
