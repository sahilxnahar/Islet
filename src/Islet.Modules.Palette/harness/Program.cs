// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows;
using Islet.Core;
using Islet.Modules.Palette;

namespace Islet.Modules.Palette.Harness;

/// <summary>
/// Checks the palette against a real Windows rather than against a description of
/// one.
///
/// The thing being proved is narrow and was a real bug: the settings page used to
/// draw the same everything-is-fine line whether or not Windows had actually given
/// Islet the shortcut, because it read a struct whose default reads as success.
/// Arguing that it is fixed is worth nothing; the fix is that a rival really takes
/// Ctrl+Alt+P off this machine, the module really fails to get it, and the page
/// really says so.
///
/// Safe to run by reflex. It claims a combination for a few seconds and gives it
/// back, synthesises no key presses, and writes nothing into %APPDATA%\Islet. With
/// <c>--run</c> or <c>--time</c> it also puts the real palette on the desktop; see
/// <see cref="Desk"/> for what stops that running something by accident.
/// </summary>
internal static class Program
{
    private static int _failed;
    private static int _passed;

    [STAThread]
    public static int Main(string[] args)
    {
        // ThrowawayDataFolder.cs, compiled into every harness, points the log and the
        // settings at a folder of their own before this line runs. Checked rather than
        // trusted: the alternative is writing over the user's palette-settings.json.
        Console.WriteLine("data folder: " + Log.Directory);
        if (!Log.Directory.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("ABORT: the log is still pointed at the real folder.");
            return 2;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var code = 0;

        Theme(app);
        Desk.IgnoreRealInput();

        app.Startup += async (_, _) =>
        {
            try
            {
                if (args.Contains("--time"))
                {
                    await Time();
                    app.Shutdown();
                    return;
                }

                Shortcut();
                Catalogue();
                CoreTrap();

                if (args.Contains("--run"))
                {
                    var at = Array.IndexOf(args, "--pictures");
                    await Live.Run(Check, at >= 0 ? args[at + 1] : null);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("THREW: " + ex);
                _failed++;
            }

            Console.WriteLine();
            Console.WriteLine($"{_passed} passed, {_failed} failed");
            code = _failed == 0 ? 0 : 1;
            app.Shutdown();
        };

        app.Run();
        return code;
    }

    /// <summary>Islet's own palette and styles, so that what is drawn is what ships.</summary>
    private static void Theme(Application app)
    {
        // Software rendering is what the app uses unless told otherwise, and it is
        // the slower of the two, so it is the one worth timing.
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

        foreach (var part in (string[])["Theme.Dark.xaml", "Theme.xaml"])
        {
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("/Islet.Modules.Palette.Harness;component/" + part, UriKind.Relative),
            });
        }
    }

    private static async Task Time()
    {
        var (palette, host) = Live.Assemble();
        await Timing.Run(palette, opens: 21);
        host.StopAll();
    }

    /// <summary>
    /// The three states the shortcut can be in, each against a real registration,
    /// and each read off the settings page the user would be looking at.
    /// </summary>
    private static void Shortcut()
    {
        Console.WriteLine("--- the shortcut, and what the settings page says about it ---");

        // Not the shipped Ctrl+Alt+P. A running Islet already holds that one, so a
        // harness testing against it cannot tell "another program has it" from "we
        // have it", and the live case silently never runs — which is exactly what
        // the first version of this did. F24 with every modifier is on no keyboard
        // anybody is using and is free on any machine.
        const string Spare = "Ctrl+Alt+Shift+F24";

        // Never started. This is the case the old code got wrong: nothing had been
        // asked of Windows, and the page said everything was fine.
        var off = new PaletteModule();
        off.Settings.Shortcut = Spare;
        var wanted = Spare;

        Check("a module that never started is ModuleOff",
            off.ShortcutState == PaletteShortcutState.ModuleOff);

        var offText = PageText(off);
        Check("...and its page names the combination", offText.Contains(wanted, StringComparison.Ordinal));
        Check("...and does not claim the combination works",
            !offText.Contains("opens the palette", StringComparison.Ordinal));

        // Blocked. A second service instance is another window as far as Windows is
        // concerned, so the refusal is real rather than a stubbed flag.
        using var rival = new HotKeys();
        var claim = rival.Register("rival", wanted, () => { });
        Check($"a rival really took {wanted}", claim.Ok);

        var blocked = new PaletteModule();
        blocked.Settings.Shortcut = Spare;
        blocked.Start();

        Check("a module refused the combination is Blocked",
            blocked.ShortcutState == PaletteShortcutState.Blocked);

        var blockedText = PageText(blocked);
        Check("...and its page names the combination",
            blockedText.Contains(wanted, StringComparison.Ordinal));
        Check("...and says somebody else has it",
            blockedText.Contains("another program", StringComparison.OrdinalIgnoreCase));
        Check("...and does not claim the combination works",
            !blockedText.Contains("opens the palette", StringComparison.Ordinal));

        blocked.Stop();
        rival.Unregister("rival");

        // Live.
        var live = new PaletteModule();
        live.Settings.Shortcut = Spare;
        live.Start();

        Check("a module that got the combination is Live",
            live.ShortcutState == PaletteShortcutState.Live);

        var liveText = PageText(live);
        Check("...and its page says so", liveText.Contains("opens the palette", StringComparison.Ordinal));

        live.Stop();

        // The shape of the bug, asserted directly: two states that differ must
        // never read the same on the surface somebody looks at.
        Check("off, blocked and live never read the same",
            offText != liveText && blockedText != liveText && offText != blockedText);

        Console.WriteLine("    off     : " + offText);
        Console.WriteLine("    blocked : " + blockedText);
        Console.WriteLine("    live    : " + liveText);
    }

    /// <summary>
    /// The surface the radial menu was given access to, checked from this side of
    /// the boundary so that a change here shows up here.
    /// </summary>
    private static void Catalogue()
    {
        Console.WriteLine();
        Console.WriteLine("--- the command list, as another module sees it ---");

        var all = Commands.Build();
        Check("the palette has commands", all.Count > 0);

        var refill = all.Where(c => c.RefillsSearchOnly)
            .Select(c => c.Id)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToList();

        Check("exactly the two search-fillers are flagged, so nobody has to match ids",
            refill.Count == 2 && refill[0] == "ports" && refill[1] == "ports-all");

        foreach (var command in all.Where(c => c.RefillsSearchOnly))
        {
            Check($"'{command.Id}' really only refills the box",
                command.Run().FillQuery is not null);
        }

        var asks = all.Where(c => c.Confirm is not null).Select(c => c.Id).ToList();
        Console.WriteLine("    commands that ask before they act: " + string.Join(", ", asks));
        Check("sleeping and emptying the bin both ask",
            asks.Contains("sleep", StringComparer.Ordinal) &&
            asks.Contains("recycle-bin", StringComparer.Ordinal));

        // Structural, not incidental: Build takes nothing, so it cannot reach the
        // recent-commands list or anything else the user typed. A caller given
        // access to it is given access to the machine's state, not to theirs.
        Check("Commands.Build takes no arguments, so it cannot see palette history",
            typeof(Commands).GetMethod(nameof(Commands.Build))!.GetParameters().Length == 0);
    }

    /// <summary>
    /// Not a defect in this module, but the reason a defect in it was easy to
    /// write. Fixed in Islet.Core since, and kept here so it stays fixed.
    /// </summary>
    private static void CoreTrap()
    {
        Console.WriteLine();
        Console.WriteLine("--- Islet.Core ---");

        var untouched = default(HotKeyResult);
        Console.WriteLine(
            $"    default(HotKeyResult): Outcome={untouched.Outcome}, Ok={untouched.Ok}");
        Console.WriteLine(
            "    A never-asked result used to read as a success. It must not again.");
        if (untouched.Ok) throw new InvalidOperationException("default(HotKeyResult) reads as success");
    }

    private static string PageText(PaletteModule module)
    {
        var view = (PaletteSettingsView)module.CreateSettingsView();
        return view.ShortcutStatus.Text;
    }

    private static void Check(string what, bool ok)
    {
        if (ok) _passed++;
        else _failed++;

        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}");
    }
}
