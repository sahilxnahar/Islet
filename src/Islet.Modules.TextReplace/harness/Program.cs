// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using Islet.Core;

namespace Islet.Modules.TextReplace.Harness;

/// <summary>
/// Starts the module for real and drives Notepad with it.
///
/// This exists because the interesting failures in this module are all failures
/// of timing against a live window: a paste that lands as a bare "v", a clipboard
/// restored before the target read it, a hook that never saw the key. None of
/// those can be reproduced headlessly.
///
/// Usage:  Islet.Modules.TextReplace.Harness.exe &lt;results-file&gt;
/// It writes the outcome of every case to that file and then exits.
/// </summary>
internal static class Program
{
    private static readonly StringBuilder Report = new();

    private static string _resultsPath = string.Empty;
    private static string _shotDirectory = string.Empty;
    private static int _passed;
    private static int _failed;

    private static string _mode = "live";

    [STAThread]
    private static int Main(string[] args)
    {
        _mode = args.Length > 0 ? args[0] : "live";

        _resultsPath = args.Length > 1
            ? args[1]
            : Path.Combine(Path.GetTempPath(), "islet-text-replace-live.txt");

        _shotDirectory = args.Length > 2
            ? args[2]
            : Path.GetDirectoryName(_resultsPath) ?? Path.GetTempPath();

        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        application.Startup += (_, _) =>
        {
            // In "external" mode the hook under test is the running Islet process's,
            // so starting one here would mean two hooks and every trigger expanding
            // twice.
            if (_mode is "live" or "migration") SeedFixtureList();

            var module = _mode == "external" ? null : new TextReplaceModule();

            // The hook has to go on a thread with a message loop. This is it.
            module?.Start();

            var driver = new Thread(() =>
            {
                if (_mode == "external") DriveExternal(application);
                else if (_mode == "migration") DriveMigration(module!, application);
                else Drive(module!, application);
            })
            {
                IsBackground = true,
                Name = "Harness.Driver",
            };

            driver.SetApartmentState(ApartmentState.STA);
            driver.Start();
        };

        return application.Run();
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// Points the module at a list of our own and fills it in.
    ///
    /// Without this the harness starts a real module, which loads the user's own
    /// replacements. That cannot pass — none of the cases below are in it — but
    /// the real problem is worse: a test trigger that collides with a real one
    /// would type the user's own expansion into Notepad and copy it into the
    /// results file. "addr" is in this fixture as a London tourist attraction;
    /// on a real list it is somebody's home address.
    /// </summary>
    private static void SeedFixtureList()
    {
        var path = Path.Combine(Path.GetTempPath(), "islet-harness-replacements.csv");
        Environment.SetEnvironmentVariable("ISLET_TEXTREPLACE_LIST", path);

        if (_mode == "migration")
        {
            // That run is about a first run with no list of ours at all.
            if (File.Exists(path)) File.Delete(path);
            return;
        }

        List<Replacement> fixture =
        [
            new("omw", "On my way!"),
            new("url", "https://example.com"),
            new("rl", "rocket league"),
            new("np", "No problem "),
            new("addr", "221B Baker Street\nMarylebone\nLondon NW1 6XE"),
            new("inr", "₹"),
            new("see you soon", "See you soon!"),
            new("ty", "thank you"),
            new("ty so much", "thank you so very much"),
            new("-->", "→", Mode: TriggerMode.Immediate),
            new("(c)", "©", Mode: TriggerMode.Immediate),
            new("tm2", "™", Mode: TriggerMode.Anywhere),
            new("off1", "should never appear", Enabled: false),
            new("vb", "as stored", Case: CaseMode.Verbatim),
            new("sc", "smart one", Case: CaseMode.SmartCase),
            new("dt", "year {date:yyyy}"),
            new("cur", "Dear {cursor}, bye"),
            new("clp", "[{clipboard}]"),
        ];

        File.WriteAllText(path, CsvFile.Write(fixture));
    }

    private static void Drive(TextReplaceModule module, Application application)
    {
        Process? notepad = null;

        try
        {
            Line($"Islet text-replace live run — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            Line($"List: {ReplacementStore.DefaultPath}");
            Line("");

            notepad = StartNotepad();
            if (notepad is null)
            {
                Line("FAIL  Notepad did not come to the foreground; nothing else was run.");
                return;
            }

            var options = TextReplaceOptions.Load();

            // The driver can only produce injected input, so the guard has to come
            // off for the cases that are about expansion itself. It goes back on
            // for the two cases that are about the guard.
            options.IgnoreSyntheticInput = false;
            module.ApplyOptions(options);

            Line("-- With the synthetic-input guard OFF (so the driver's own typing counts)");

            Case("simple expansion", "omw ", "On my way! ");
            Case("ALL CAPS trigger", "OMW ", "ON MY WAY! ");
            Case("capitalised trigger", "Omw ", "On my way! ");
            Case("longer trigger, not a prefix match", "url ", "https://example.com ");
            Case("curl does not fire the url trigger", "curl ", "curl ");
            Case("whirl does not fire the rl trigger", "whirl ", "whirl ");
            Case("trailing space inside the expansion is kept", "np ", "No problem  ");
            Case("multi-line expansion",
                 "addr ", "221B Baker Street\nMarylebone\nLondon NW1 6XE ");
            Case("non-ASCII expansion", "inr ", "₹ ");
            Case("trigger inside a word is inert", "homw ", "homw ");
            Case("Return as the boundary key", "omw\n", "On my way!\n");

            Line("");
            Line("-- Phrase triggers and per-entry rules");

            Case("multi-word trigger", "see you soon ", "See you soon! ");
            Case("a word of the phrase alone is inert", "soon ", "soon ");
            Case("short trigger waits while a longer one is reachable", "ty ", "ty ");
            Case("the longer trigger fires once completed", "ty so much ", "thank you so very much ");
            Case("instant trigger fires with no boundary key", "-->", "→");
            Case("instant trigger still needs a word start", "a-->", "a-->");
            Case("instant trigger ending in a boundary character", "(c)", "©");
            Case("anywhere trigger fires mid-word", "atm2", "a™");
            Case("a switched-off entry does not fire", "off1 ", "off1 ");
            Case("per-entry verbatim ignores typed capitals", "VB ", "as stored ");
            Case("per-entry smart case still capitalises", "SC ", "SMART ONE ");

            Line("");
            Line("-- Placeholders");

            Case("date placeholder",
                 "dt ", "year " + DateTime.Now.Year.ToString(CultureInfo.InvariantCulture) + " ");

            // Typed in two parts: the caret only matters once the expansion has landed.
            CaseThen("cursor placeholder leaves the caret mid-text", "cur ", "Bob", "Dear Bob, bye ");

            SetClipboard("CLIP");
            Case("clipboard placeholder", "clp ", "[CLIP] ");

            // VK_PACKET, guard still off: dictated text SHOULD expand when the user
            // has explicitly chosen that.
            Case("Unicode-injected text expands when the guard is off",
                 "omw ", "On my way! ", unicodeInjection: true);

            Line("");
            Line("-- With the synthetic-input guard ON (the default)");

            options.IgnoreSyntheticInput = true;
            module.ApplyOptions(options);

            Case("Unicode-injected text does NOT expand",
                 "omw ", "omw ", unicodeInjection: true);
            Case("key-code-injected text does NOT expand either",
                 "omw ", "omw ");

            Line("");
            Line("-- The two views, loaded and rendered");

            var shots = application.Dispatcher.Invoke(() => UiShot.Capture(module, _shotDirectory));
            Line(shots);
            if (shots.Contains("FAIL", StringComparison.Ordinal)) _failed++; else _passed += 2;

            Line("");
            Line(_failed == 0
                ? $"All {_passed} live cases passed."
                : $"{_passed} passed, {_failed} FAILED.");
        }
        catch (Exception ex)
        {
            Line($"FAIL  the run threw: {ex}");
        }
        finally
        {
            try
            {
                if (notepad is not null && !notepad.HasExited)
                {
                    // Empty it before closing, so nothing is left for Notepad to
                    // offer to restore next time it opens.
                    ClearTarget();
                    notepad.Kill();
                }
            }
            catch (InvalidOperationException) { }

            File.WriteAllText(_resultsPath, Report.ToString(), new UTF8Encoding(false));

            application.Dispatcher.Invoke(() =>
            {
                module.Stop();
                application.Shutdown(_failed == 0 ? 0 : 1);
            });
        }
    }

    /// <summary>
    /// The one-time "copy your list over?" question. The point of checking it live
    /// is the negative: the standalone app may be running right now, and its file
    /// must be exactly as it was afterwards, whatever the answer.
    /// </summary>
    private static void DriveMigration(TextReplaceModule module, Application application)
    {
        try
        {
            Line($"Islet text-replace migration check — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            Line($"Old list: {LegacyList.DefaultPath}");
            Line("");

            if (!File.Exists(LegacyList.DefaultPath))
            {
                Line("  skip  the standalone app has no list on this machine.");
                return;
            }

            var hashBefore = Dialogs.Sha256Of(LegacyList.DefaultPath);
            var stampBefore = File.GetLastWriteTimeUtc(LegacyList.DefaultPath);

            var dialog = Dialogs.WaitForOwnDialog(20_000);

            if (dialog is null)
            {
                _failed++;
                Line("  FAIL  the first-run question never appeared.");
                return;
            }

            _passed++;
            Line($"  pass  the first-run question appeared, titled \"{dialog.Value.Title}\"");

            Dialogs.AnswerNo(dialog.Value.Handle);
            Thread.Sleep(1500);

            Expect("answering No copies nothing",
                   !File.Exists(ReplacementStore.DefaultPath)
                   || CsvFile.ReadFile(ReplacementStore.DefaultPath, out _).Count == 0);

            Expect("the old list is byte-for-byte unchanged",
                   Dialogs.Sha256Of(LegacyList.DefaultPath) == hashBefore);

            Expect("the old list was not even re-stamped",
                   File.GetLastWriteTimeUtc(LegacyList.DefaultPath) == stampBefore);

            Expect("the question is recorded as asked, so it will not come back",
                   TextReplaceOptions.Load().MigrationOffered);

            Line("");
            Line(_failed == 0
                ? $"All {_passed} migration cases passed."
                : $"{_passed} passed, {_failed} FAILED.");
        }
        catch (Exception ex)
        {
            _failed++;
            Line($"FAIL  the migration check threw: {ex}");
        }
        finally
        {
            File.WriteAllText(_resultsPath, Report.ToString(), new UTF8Encoding(false));

            application.Dispatcher.Invoke(() =>
            {
                module.Stop();
                application.Shutdown(_failed == 0 ? 0 : 1);
            });
        }
    }

    private static void Expect(string name, bool condition)
    {
        if (condition) { _passed++; Line($"  pass  {name}"); }
        else { _failed++; Line($"  FAIL  {name}"); }
    }


    /// <summary>
    /// Drives Notepad against whatever is ALREADY hooking the keyboard — the real
    /// Islet process — and starts no module of its own.
    ///
    /// Two hooks at once would expand everything twice, so this mode exists
    /// precisely so that the shipped app can be tested without the harness
    /// competing with it. It uses a trigger put into the list for the test, so
    /// nothing about the user's own entries is typed, read back or reported.
    /// </summary>
    private static void DriveExternal(Application application)
    {
        Process? notepad = null;

        try
        {
            Line($"Islet text-replace — against the running Islet — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            Line("No module started here: the hook under test belongs to Islet.exe.");
            Line("");

            notepad = StartNotepad();
            if (notepad is null)
            {
                Line("FAIL  Notepad did not come to the foreground; nothing else was run.");
                return;
            }

            Case("the shipped app expands", "isletcheck ", "it works ");
            Case("and leaves other words alone", "ordinary ", "ordinary ");
        }
        finally
        {
            Report.AppendLine();
            Report.AppendLine(_failed == 0
                ? $"All {_passed} cases passed."
                : $"{_passed} passed, {_failed} FAILED.");

            try { File.WriteAllText(_resultsPath, Report.ToString()); } catch (IOException) { }

            try { notepad?.Kill(); } catch (InvalidOperationException) { }

            application.Dispatcher.Invoke(application.Shutdown);
        }
    }
    private static Process? StartNotepad()
    {
        var notepad = Process.Start(new ProcessStartInfo("notepad.exe") { UseShellExecute = true });
        if (notepad is null) return null;

        // Notepad on Windows 11 launches a new process and hands off to a running
        // one, so the handle we get may exit immediately. Wait for the foreground
        // window to actually belong to a notepad process instead.
        for (var attempt = 0; attempt < 60; attempt++)
        {
            Thread.Sleep(250);

            var foreground = Input.GetForegroundWindow();
            if (foreground == IntPtr.Zero) continue;

            Input.GetWindowThreadProcessId(foreground, out var processId);
            if (processId == 0) continue;

            try
            {
                using var owner = Process.GetProcessById((int)processId);
                if (!owner.ProcessName.Equals("notepad", StringComparison.OrdinalIgnoreCase)) continue;

                Thread.Sleep(600);   // let the text area take focus
                return Process.GetProcessById((int)processId);
            }
            catch (ArgumentException) { }
        }

        return null;
    }

    // ------------------------------------------------------------------

    private static void Case(string name, string typed, string expected, bool unicodeInjection = false)
    {
        if (TargetLost(name)) return;
        ClearTarget();

        if (unicodeInjection) Input.TypeAsUnicode(typed);
        else Input.TypeAsKeys(typed);

        // The expansion is asynchronous: backspaces, a settle, the paste, then the
        // clipboard restore. Generously past the worst case.
        Thread.Sleep(1800);

        var actual = ReadTarget();

        // Notepad hands back CRLF; the module only ever inserts LF.
        var normalised = actual.Replace("\r\n", "\n", StringComparison.Ordinal);

        if (string.Equals(normalised, expected, StringComparison.Ordinal))
        {
            _passed++;
            Line($"  pass  {name}");
        }
        else
        {
            _failed++;
            Line($"  FAIL  {name}");
            Line($"          typed    [{Show(typed)}]");
            Line($"          expected [{Show(expected)}]");
            Line($"          got      [{Show(normalised)}]");
        }
    }

    /// <summary>
    /// A case in two parts: type the trigger, let the expansion finish, then type
    /// more. The only way to see where {cursor} actually left the caret — typing it
    /// all in one go would race the expansion, which is asynchronous.
    /// </summary>
    private static void CaseThen(string name, string typed, string after, string expected)
    {
        if (TargetLost(name)) return;
        ClearTarget();

        Input.TypeAsKeys(typed);
        Thread.Sleep(1800);
        if (!TargetIsFocused()) { _aborted = true; _failed++; Line($"  ABORT mid-case '{name}': focus was lost."); return; }

        Input.TypeAsKeys(after);
        Thread.Sleep(500);

        var normalised = ReadTarget().Replace("\r\n", "\n", StringComparison.Ordinal);

        if (string.Equals(normalised, expected, StringComparison.Ordinal))
        {
            _passed++;
            Line($"  pass  {name}");
        }
        else
        {
            _failed++;
            Line($"  FAIL  {name}");
            Line($"          typed    [{Show(typed)}] then [{Show(after)}]");
            Line($"          expected [{Show(expected)}]");
            Line($"          got      [{Show(normalised)}]");
        }
    }

    private static bool _aborted;

    /// <summary>
    /// Confirms the keystrokes are about to reach Notepad and nothing else.
    ///
    /// This is a safety check, not a convenience. <see cref="ClearTarget"/> sends
    /// Ctrl+A and then Delete before every case. If anything steals the foreground
    /// mid-run those two keystrokes land in whatever window is in front instead —
    /// and in File Explorer they mean select everything and delete it.
    ///
    /// That is not hypothetical. A stray "Location is not available" dialog took
    /// the foreground during a run on this machine and twenty-three items went out
    /// of the user's profile folder into the Recycle Bin, the Desktop folder among
    /// them. They were recovered. The run now stops dead instead.
    /// </summary>
    private static bool TargetIsFocused()
    {
        var foreground = Input.GetForegroundWindow();
        if (foreground == IntPtr.Zero) return false;

        Input.GetWindowThreadProcessId(foreground, out var processId);
        if (processId == 0) return false;

        try
        {
            using var owner = Process.GetProcessById((int)processId);
            return owner.ProcessName.Equals("notepad", StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; }
    }

    /// <summary>
    /// True when the run must not continue. Gives the desktop one moment to settle
    /// first, because a window can legitimately be mid-switch for a few frames.
    /// </summary>
    private static bool TargetLost(string name)
    {
        if (_aborted) return true;
        if (TargetIsFocused()) return false;

        Thread.Sleep(400);
        if (TargetIsFocused()) return false;

        _aborted = true;
        _failed++;
        Line($"  ABORT before '{name}': Notepad is no longer in the foreground.");
        Line("          Nothing further was typed. Keys must never reach another window.");
        return true;
    }

    private static void ClearTarget()
    {
        // Never send Ctrl+A and Delete to a window that is not ours.
        if (!TargetIsFocused()) { _aborted = true; return; }

        Input.Chord(Input.VkControl, Input.VkA);
        Input.Tap(Input.VkDelete);
        Thread.Sleep(150);
    }

    private const string EmptySentinel = "<<islet-harness-empty>>";

    private static string ReadTarget()
    {
        // Copying an empty document leaves the clipboard untouched, so an empty
        // result would otherwise read back as whatever was copied last. Park a
        // sentinel there first: if it survives, the document really was empty.
        SetClipboard(EmptySentinel);

        Input.Chord(Input.VkControl, Input.VkA);
        Input.Chord(Input.VkControl, Input.VkC);
        Thread.Sleep(400);

        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                if (!System.Windows.Clipboard.ContainsText()) return string.Empty;

                var text = System.Windows.Clipboard.GetText();
                return string.Equals(text, EmptySentinel, StringComparison.Ordinal) ? string.Empty : text;
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                Thread.Sleep(80);
            }
        }

        return "<clipboard unreadable>";
    }

    private static void SetClipboard(string text)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try { System.Windows.Clipboard.SetText(text); return; }
            catch (System.Runtime.InteropServices.ExternalException) { Thread.Sleep(80); }
        }
    }

    private static string Show(string value) =>
        value.Replace("\n", "\\n", StringComparison.Ordinal)
             .Replace("\r", "\\r", StringComparison.Ordinal)
             .Replace("\t", "\\t", StringComparison.Ordinal);

    private static void Line(string text)
    {
        Report.AppendLine(text);
        Log.Write($"harness: {text}");
    }
}
