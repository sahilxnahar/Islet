// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Islet.App;
using Islet.Core;

namespace Islet.A11y.Harness;

/// <summary>
/// Puts one of Islet's hot-key windows on screen and holds it there, so that
/// run-accessibility-checks.ps1 can walk it with UI Automation.
///
/// <para><b>Why this exists.</b> The checker could only ever walk the app window,
/// because the app window is the only one reachable without pressing a key, and
/// nothing here can press a key: this machine runs a guard against synthetic
/// keyboard input, and the one harness that did drive the desktop by hand once
/// deleted twenty-three items out of the user's profile. So the windows are
/// constructed rather than summoned. <see cref="Catalogue"/> holds one entry per
/// window, each of which knows how to build it.</para>
///
/// <para><b>It never touches the real data folder.</b> The first thing
/// <c>Main</c> does, before anything can read <see cref="Log.Directory"/> and
/// cache it, is point ISLET_TEST_DATA at a fresh folder under TEMP, and
/// ISLET_TEXTREPLACE_LIST at a file inside it. The clipboard history, the
/// replacements list and the shelf are then seeded with obviously-synthetic rows
/// that LOOK like the sensitive things the real ones hold — a bank-account-shaped
/// number, a street address — so that the checker's masking is proved on data
/// whose leaking would cost nothing. The user's own clipboard and replacements
/// are never loaded, never shown, and never walked.</para>
///
/// <para><b>Everything it has to say goes into a file</b>, named by
/// <c>--out</c>. This is a WinExe, so it has no console to write to, and giving
/// it one would mean a console window taking the foreground eighteen times in a
/// run on a machine somebody is using. The file appearing is also the signal the
/// checker waits on, so it is written in one go, last, once the windows are up.
/// </para>
///
/// <para>Usage: <c>--list --out &lt;file&gt;</c> writes one
/// <c>key TAB safe|intrusive TAB title</c> line per window. <c>--open
/// &lt;key&gt; --out &lt;file&gt;</c> opens that window and writes
/// <c>READY</c> followed by one <c>hwnd TAB class TAB title</c> line per window,
/// or a single <c>ERROR</c> line, then idles until killed or until
/// <c>--seconds</c> (default 120) is up.</para>
/// </summary>
internal static class Program
{
    [STAThread]
    [SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "Any failure to build a window is a result the checker must print, not a crash.")]
    private static int Main(string[] args)
    {
        var outPath = Argument(args, "--out");

        // Before Log.Directory is read for the first time by anything at all: it
        // resolves once into a static and keeps the answer for the process.
        var sandbox = Path.Combine(
            Path.GetTempPath(),
            "islet-a11y-" + DateTime.Now.ToString("HHmmssfff", CultureInfo.InvariantCulture));

        Directory.CreateDirectory(sandbox);
        Environment.SetEnvironmentVariable("ISLET_TEST_DATA", sandbox);
        Environment.SetEnvironmentVariable("ISLET_TEXTREPLACE_LIST", Path.Combine(sandbox, "replacements.csv"));
        Environment.SetEnvironmentVariable("ISLET_UPDATE_FEED", "harness");

        if (args.Contains("--list", StringComparer.Ordinal))
        {
            Report(outPath, [.. Catalogue.All.Select(e => string.Create(
                CultureInfo.InvariantCulture,
                $"{e.Key}\t{(e.Intrusive ? "intrusive" : "safe")}\t{e.Title}"))]);

            return 0;
        }

        var key = Argument(args, "--open");
        var seconds = int.TryParse(Argument(args, "--seconds"), CultureInfo.InvariantCulture, out var s) ? s : 120;

        if (key is null || outPath is null)
        {
            Report(outPath, ["ERROR\tUsage\t--list --out <file> | --open <key> --out <file> [--seconds <n>]"]);
            return 2;
        }

        var wanted = Catalogue.Find(key);
        if (wanted is null)
        {
            Report(outPath, [$"ERROR\tUnknownWindow\t'{key}' is not a key --list gives"]);
            return 2;
        }

        // A harness that logged into the real folder would put lines
        // indistinguishable from a running Islet's into the file people are sent
        // to read when something is wrong — and would write over the user's own
        // replacements.csv on the way past.
        if (!string.Equals(Log.Directory, sandbox, StringComparison.OrdinalIgnoreCase))
        {
            Report(outPath, ["ERROR\tNotSandboxed\tthe data folder is still the real one, so nothing was opened"]);
            return 2;
        }

        // Before any window is built, so that nothing WPF complains about is
        // missed. See BindingWatch for why this is worth the trouble.
        var bindings = BindingWatch.Start();

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadTheme(app);

        var code = 0;

        app.Startup += (_, _) =>
        {
            OpenedWindow[] opened;

            try
            {
                Seed.Write(sandbox);
                opened = wanted.Open();
            }
            catch (Exception ex)
            {
                // Reported, not swallowed. A window that cannot be built is a
                // result the checker has to print: "not reached, and here is
                // why" is the output this whole exercise exists to produce.
                Report(outPath, [$"ERROR\t{ex.GetType().Name}\t{OneLine(Explain(ex))}"]);
                code = 3;
                app.Shutdown();
                return;
            }

            if (opened.Length == 0)
            {
                Report(outPath, ["ERROR\tNoWindow\tthe entry built nothing"]);
                code = 3;
                app.Shutdown();
                return;
            }

            // Several of these windows hide themselves the moment they lose
            // activation — correct behaviour for a panel summoned by a hot key,
            // and fatal to a walk, because the user is still using this machine
            // and anything may take the foreground. So every window is shown
            // without activating (a window that is never activated never
            // deactivates, so the handler never runs), and a slow timer puts back
            // any that went away regardless.
            var revive = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(400),
            };

            revive.Tick += (_, _) =>
            {
                foreach (var w in opened)
                {
                    try
                    {
                        if (!w.Window.IsVisible) w.Revive();
                    }
                    catch (Exception)
                    {
                        // The window was closed or torn down under us. The report
                        // still names its handle; the checker finds nothing there
                        // and says the window went away, which is the truth.
                    }
                }
            };

            revive.Start();

            var lines = new List<string> { "READY" };

            lines.AddRange(opened.Select(w => string.Create(
                CultureInfo.InvariantCulture,
                $"{w.Handle.ToInt64()}\t{w.Window.GetType().Name}\t{Safe(w.Window.Title)}")));

            // Whatever WPF said about bindings while the window was being built.
            // Collected after a layout pass, because most of them are raised when
            // the item containers are generated rather than at construction.
            app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
            {
                lines.AddRange(bindings.Complaints.Select(c => "BINDING\t" + c));

                // Written last and in one go: the checker treats the file
                // appearing as the signal that the windows are up, so a
                // half-written file would have it walk something still building.
                Report(outPath, lines);
            });

            var life = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromSeconds(seconds),
            };

            life.Tick += (_, _) => app.Shutdown();
            life.Start();
        };

        app.Run();
        return code;
    }

    /// <summary>
    /// Writes to a temporary name and moves it into place, so that a checker
    /// polling for the file never reads half of one.
    /// </summary>
    private static void Report(string? path, IReadOnlyList<string> lines)
    {
        if (path is null) return;

        var staging = path + ".part";
        File.WriteAllLines(staging, lines);
        File.Move(staging, path, overwrite: true);
    }

    /// <summary>
    /// The window's own title, which on a couple of these is built from whatever
    /// the window is showing. Clipped, because a title is the one piece of a
    /// window's content this harness reports and some of them are file paths.
    /// </summary>
    private static string Safe(string? title) =>
        string.IsNullOrEmpty(title) ? "(untitled)"
        : title.Length <= 40 ? title
        : title[..37] + "...";

    /// <summary>
    /// The whole chain, not just the top. A XamlParseException says only that
    /// something inside a StaticResource threw; the sentence worth reading is
    /// two or three levels down.
    /// </summary>
    private static string Explain(Exception ex)
    {
        var parts = new List<string>();

        for (var e = ex; e is not null && parts.Count < 4; e = e.InnerException)
        {
            parts.Add(e.Message);
        }

        return string.Join("  <- ", parts);
    }

    private static string OneLine(string text) =>
        text.Replace('\r', ' ').Replace('\n', ' ');

    private static string? Argument(string[] args, string name)
    {
        var at = Array.IndexOf(args, name);
        return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
    }

    /// <summary>
    /// The same two dictionaries, in the same order, that App.xaml merges into
    /// Application.Resources at startup.
    ///
    /// <para>Without them nothing resolves. Half the windows here are built from
    /// <c>{StaticResource Card}</c> and friends, and a StaticResource that cannot
    /// be found is not a cosmetic problem: XAML parsing throws, the window is
    /// never built, and the checker would report "could not open" for three
    /// windows that are perfectly healthy in the real app. That is exactly what
    /// the first version of this did, because it looked for the dictionaries on
    /// disk relative to its own binary and the checker builds it into TEMP.</para>
    ///
    /// <para>So they come out of the referenced assembly instead, which is where
    /// the running app gets them too. <see cref="ThemeResources"/> is the palette
    /// slot: its constructor picks dark or light the way the app does and keeps
    /// following the setting, so the windows are walked in whichever theme the
    /// user is actually in.</para>
    /// </summary>
    private static void LoadTheme(Application app)
    {
        app.Resources.MergedDictionaries.Add(new ThemeResources());

        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/Islet;component/Theme.xaml", UriKind.Absolute),
        });
    }
}

/// <summary>One window the harness has put on screen, and how to put it back.</summary>
internal sealed record OpenedWindow(Window Window, IntPtr Handle, Action Revive);
