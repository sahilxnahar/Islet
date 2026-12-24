// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.App.Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main(string[] args)
    {
        // Text replacements keeps its list in the person's own Documents folder.
        Environment.SetEnvironmentVariable("ISLET_TEXTREPLACE_LIST", System.IO.Path.Combine(System.IO.Path.GetTempPath(), "islet-checks", "none.csv"));

        // As Islet does. The other way costs about 90 MB for no speed.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));

        // A language is settled the first time anything is said, so this one needs a run of
        // its own. The made-up one puts brackets round everything that can be translated.
        var pretend = args.Contains("--pretend");
        if (pretend) LanguageChecks.Choose();
        Stage.Open();

        var draw = Array.IndexOf(args, "--draw");
        if (draw >= 0)
        {
            Drawing.All(args[draw + 1], args.Skip(draw + 2).ToHashSet(StringComparer.OrdinalIgnoreCase));
            Environment.Exit(0);
        }

        // Any of the names below runs only that part, so that the parts can be run side by side.
        foreach (var (name, run) in (IEnumerable<(string Name, Action Run)>)
        (pretend ? [("In another language", LanguageChecks.Run)] :
        [
            ("Contrast", ContrastChecks.Run),
            ("Switches and folds", LookChecks.Run),
            ("What each module is for", CatalogueChecks.Run),
            ("Setups", SetupChecks.Run),
            ("Features page", FeatureChecks.Run),
            ("Sidebar", SidebarChecks.Run),
            ("Home", HomeChecks.Run),
            ("Every page", SidebarChecks.EveryPage),
        ]))
        {
            if (!pretend && args.Length > 0 && !args.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            Console.WriteLine();
            Console.WriteLine(name);
            try
            {
                run();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Check(false, $"{name} ran to the end: {ex}");
            }
        }

        Console.WriteLine();
        Console.WriteLine($"{_passed} passed, {_failed} failed");

        if (_passed == 0) Console.WriteLine("Nothing was checked. Is that the name of a part? " + string.Join(" ", args));

        // The windows are cloaked and close by hiding, so the process is ended here.
        // Having checked nothing is not the same as having found nothing wrong.
        Environment.Exit(_failed == 0 && _passed > 0 ? 0 : 1);
        return 0;
    }

    internal static void Check(bool ok, string what)
    {
        if (ok) _passed++; else _failed++;
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
    }

    /// <summary>Something worth reading that is nobody's mistake.</summary>
    internal static void Note(string what) => Console.WriteLine($"  note {what}");
}
