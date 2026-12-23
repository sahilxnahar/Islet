// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Core.Tests;

/// <summary>
/// That Islet never leaves a machine silenced, and never un-silences one it did not
/// silence. Against a stand-in for Windows, so the real setting is not touched.
/// </summary>
internal static class DoNotDisturbChecks
{
    private sealed class Pretend : IQuietSwitch
    {
        public string? Profile = DoNotDisturb.Off;
        public bool Refuses;
        public bool NoteWasThereFirst;
        public string Note = "";

        public string? Read() => Profile;

        public bool Write(string profile)
        {
            if (Refuses) return false;
            if (profile == DoNotDisturb.Quiet) NoteWasThereFirst = File.Exists(Note);
            Profile = profile;
            return true;
        }
    }

    internal static void Run()
    {
        Console.WriteLine();
        Console.WriteLine("Do Not Disturb");

        var folder = Path.Combine(Path.GetTempPath(), "islet-dnd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var note = Path.Combine(folder, "note.txt");

        try
        {
            void Case(Action<Pretend, DoNotDisturb> body)
            {
                File.Delete(note);
                var windows = new Pretend { Note = note };
                body(windows, new DoNotDisturb(windows, note));
            }

            Case((w, d) =>
            {
                Checks.Check("quiet is switched on", d.Begin("focus") && w.Profile == DoNotDisturb.Quiet);
                Checks.Check("the note is on disk before the setting changes", w.NoteWasThereFirst);
                d.End("focus");
                Checks.Eq("and off again afterwards", DoNotDisturb.Off, w.Profile);
                Checks.Check("with the note gone", !File.Exists(note));
            });

            Case((w, d) =>
            {
                d.Begin("focus");
                d.Begin("game mode");
                d.End("focus");
                Checks.Eq("one of two finishing leaves the other quiet", DoNotDisturb.Quiet, w.Profile);
                d.End("focus");
                Checks.Eq("finishing twice does not count twice", DoNotDisturb.Quiet, w.Profile);
                d.End("game mode");
                Checks.Eq("the last one out switches it off", DoNotDisturb.Off, w.Profile);
            });

            Case((w, d) =>
            {
                w.Profile = DoNotDisturb.Quiet;
                Checks.Check("already on counts as quiet", d.Begin("focus"));
                Checks.Check("and leaves no note, because nothing was changed", !File.Exists(note));
                d.End("focus");
                Checks.Eq("and is still on afterwards, as the user had it", DoNotDisturb.Quiet, w.Profile);
            });

            Case((w, d) =>
            {
                d.Begin("focus");
                w.Profile = "Microsoft.QuietHoursProfile.AlarmsOnly";
                d.End("focus");
                Checks.Eq("a change made by hand halfway through is kept",
                    "Microsoft.QuietHoursProfile.AlarmsOnly", w.Profile);
                Checks.Check("and the note does not linger to undo it later", !File.Exists(note));
            });

            Case((w, d) =>
            {
                d.Begin("focus");
                new DoNotDisturb(w, note).RecoverIfInterrupted();
                Checks.Eq("killed mid-block: the next start puts it back", DoNotDisturb.Off, w.Profile);
                Checks.Check("and clears the note", !File.Exists(note));
            });

            Case((w, d) =>
            {
                d.Begin("focus");
                w.Profile = null;
                var next = new DoNotDisturb(w, note);
                next.RecoverIfInterrupted();
                Checks.Check("if Windows will not answer at startup the note is kept", File.Exists(note));
                w.Profile = DoNotDisturb.Quiet;
                next.Begin("focus");
                next.End("focus");
                Checks.Eq("and our own leftover is not mistaken for the user's choice", DoNotDisturb.Off, w.Profile);
            });

            Case((w, d) =>
            {
                w.Profile = DoNotDisturb.Quiet;
                d.RecoverIfInterrupted();
                Checks.Eq("no note means nothing to undo", DoNotDisturb.Quiet, w.Profile);
            });

            Case((w, d) =>
            {
                w.Refuses = true;
                Checks.Check("a refusal is reported", !d.Begin("focus"));
                Checks.Check("and leaves no note", !File.Exists(note));
                w.Profile = null;
                Checks.Check("a Windows without it says so", !d.Begin("focus") && !d.IsAvailable);
            });
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
