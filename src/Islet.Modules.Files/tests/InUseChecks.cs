// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using static Islet.Modules.Files.Tests.Checks;

namespace Islet.Modules.Files.Tests;

/// <summary>Files held open by this program started a second time, never by anything of the user's.</summary>
internal static class InUseChecks
{
    internal static void Run()
    {
        Section("What is using a file");
        using var box = new Sandbox();
        var file = box.File("in\\held.txt");
        for (var i = 0; i < 1200; i++) box.File($"in\\many\\{i}.txt", "x");

        InUseReport Ask(string path) => RestartManager.Ask(path, CancellationToken.None);

        Ok("nothing", Ask(file) is { Programs.Count: 0, HeldByUnknown: false, CouldNotTell: null });
        Ok("gone", Ask(box.At("nowhere")).CouldNotTell is not null);

        using (var holder = Held("--hold", file))
        {
            var report = Ask(file);
            Ok("the program that has it open", report.Programs.Any(p => p.Id == holder.Id), string.Join(",", report.Programs));
            Ok("its files are still its own", File.Exists(file));

            var watch = Stopwatch.StartNew();
            var folder = Ask(box.At("in"));
            Ok($"found from the folder, among {folder.FilesAsked} files ({watch.ElapsedMilliseconds} ms)",
                folder.Programs.Any(p => p.Id == holder.Id && p.Files.SequenceEqual([file])));
            Ok("no window, so no way to ask it", ProgramCloser.WhyNot(report.Programs.First(p => p.Id == holder.Id)) is not null);
            Done(holder);
        }

        Ok("let go again", Ask(file).Programs.Count == 0);

        using (var sitting = Held("--sit-in", box.At("in\\many")))
        {
            var report = Ask(box.At("in\\many"));
            Ok("a program sitting in a folder is noticed, and Windows not naming it is said", report is { HeldByUnknown: true, Programs.Count: 0 });
            Done(sitting);
        }

        Section("Asking a program to close");
        using (var polite = Held("--window", file))
        {
            var program = Ask(file).Programs.Single(p => p.Id == polite.Id);
            Ok("it can be asked", ProgramCloser.WhyNot(program) is null, ProgramCloser.WhyNot(program));
            Ok("a number used again by another program is not mistaken for it", !ProgramCloser.Ask(program with { Started = program.Started + 1 }).Asked && !polite.HasExited);
            Ok("asked", ProgramCloser.Ask(program).Asked);
            Ok("and it closed", ProgramCloser.WaitForEnd(program, TimeSpan.FromSeconds(10)).GetAwaiter().GetResult());
            Ok("asking again says it has gone", !ProgramCloser.Ask(program).Asked);
        }

        using (var stubborn = Held("--window", file, "stubborn"))
        {
            var program = Ask(file).Programs.Single(p => p.Id == stubborn.Id);
            Ok("one with unsaved work is asked", ProgramCloser.Ask(program).Asked && Said(stubborn) == "asked");
            Ok("and is not made to", !ProgramCloser.WaitForEnd(program, TimeSpan.FromSeconds(1)).GetAwaiter().GetResult() && !stubborn.HasExited);
            Done(stubborn);
        }

        using (var busy = Held("--window", file, "busy"))
        {
            var program = Ask(file).Programs.Single(p => p.Id == busy.Id);
            Ok("one waiting in a dialog box is left to it", !ProgramCloser.Ask(program).Asked && !busy.HasExited);
            Done(busy);
        }

        foreach (var kind in new[] { ProgramKind.Explorer, ProgramKind.Service, ProgramKind.Critical })
            Ok($"never offered for {kind}", ProgramCloser.WhyNot(new HoldingProgram(4, 0, "x", kind, [])) is not null);
        Ok("nor for Islet", ProgramCloser.WhyNot(new HoldingProgram(Environment.ProcessId, 0, "x", ProgramKind.Window, [])) is not null);
    }

    private static Process Held(params string[] args)
    {
        var process = Helpers.Start(args);
        if (Said(process) != "ready") throw new InvalidOperationException($"{args[0]} did not get going");
        return process;
    }

    /// <summary>Its next line, or null after twenty seconds: a check that waits for ever is no use to anybody.</summary>
    private static string? Said(Process process)
    {
        var line = process.StandardOutput.ReadLineAsync();
        return line.Wait(TimeSpan.FromSeconds(20)) ? line.Result : null;
    }

    private static void Done(Process process)
    {
        process.StandardInput.Close();
        if (!process.WaitForExit(5000)) process.Kill();
    }
}
