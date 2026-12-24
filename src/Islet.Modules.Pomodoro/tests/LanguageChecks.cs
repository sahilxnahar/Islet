// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Islet.Core;
using Islet.Core.Languages;
using Islet.Modules.DynamicIsland;

namespace Islet.Modules.Pomodoro.Tests;

/// <summary>
/// The module in English, in Hindi, and in the pretend language that marks everything it
/// was given to translate. How translating works is checked in Islet.Languages; this is
/// whether all of what this module says goes through it, and nothing else does.
/// </summary>
internal static partial class Checks
{
    private static void LanguageChecks()
    {
        try
        {
            Section("What it says, in three languages");

            var english = Speaking("en", Everything);
            var hindi = Speaking("hi", Everything);
            var pretend = Speaking(PretendLanguage.Code, Everything);

            Eq("the same number of things each time", (english.Count, english.Count), (hindi.Count, pretend.Count));
            Check("all of them marked by the pretend language, so none is outside it",
                pretend.All(static t => t.StartsWith('[') && t.EndsWith(']')));
            Check("all of them in Hindi", hindi.All(static t => t.Any(static c => c is >= '\u0900' and <= '\u097F')));
            Check("no value lost on the way", hindi.Concat(pretend).All(static t => !t.Contains('{') && !t.Contains('}')));
            Check("nothing in English is marked", english.All(static t => t.All(static c => c != '[' && c is < '\u0900' or > '\u097F')));

            Eq("English, to the letter: a block done", "Focus block done|A 5-minute break has started.", Speaking("en", static () => Said(PomodoroEvent.FocusEnded, 1)));
            Eq("the long break", "Focus block done \u2014 take the long break|A 15-minute break has started.", Speaking("en", static () => Said(PomodoroEvent.FocusEnded, 4)));
            Eq("a break over", "Break over|A 25-minute focus is ready when you are.", Speaking("en", static () => Said(PomodoroEvent.BreakEnded, 1)));
            Eq("away", "The focus block ended while you were away|Nothing was started in its place.", Speaking("en", static () => Said(PomodoroEvent.Lapsed, 1)));
            Eq("and in Hindi the number is in its own place", "फ़ोकस सेशन पूरा हुआ|5 मिनट का ब्रेक शुरू हो गया है।", Speaking("hi", static () => Said(PomodoroEvent.FocusEnded, 1)));

            Section("What stays as it is, whatever the language");

            Check("the command names a shortcut or a script may hold",
                Speaking("hi", Ids).SequenceEqual(Speaking("en", Ids)) && Speaking("hi", Ids)[0] == "pomodoro.toggle");
            Check("the English words still find it",
                Speaking("hi", static () => Commands(static m => m.Commands().First().Keywords)).StartsWith("pomodoro timer countdown", StringComparison.Ordinal));
            Check("and so do Hindi ones", Speaking("hi", static () => Commands(static m => m.Commands().First().Keywords)).Contains("टाइमर", StringComparison.Ordinal));
            Eq("the lengths on disk", Speaking("en", static () => JsonSerializer.Serialize(new PomodoroOptions())),
                Speaking("hi", static () => JsonSerializer.Serialize(new PomodoroOptions())));
            Eq("the settings file holds no Hindi either", 0, Speaking("hi", SavedFile).Count(static c => c > '\u007F'));
        }
        finally
        {
            LanguageChoice.Use("en");
        }
    }

    private static T Speaking<T>(string language, Func<T> what)
    {
        LanguageChoice.Use(language);
        return what();
    }

    /// <summary>The names, the menu's three wordings, every command and every notice.</summary>
    private static List<string> Everything()
    {
        var all = new List<string>();

        void Add(params string?[] texts) => all.AddRange(texts.Where(static t => !string.IsNullOrEmpty(t))!);

        void AddCommands(PomodoroModule module)
        {
            Add(module.MenuText);
            foreach (var command in module.Commands()) Add(command.Title, command.Subtitle, command.Confirm);
        }

        Commands(module =>
        {
            Add(module.Name, module.Description);

            AddCommands(module);                    // nothing running
            module.Toggle();
            AddCommands(module);                    // a block
            module.Toggle();
            AddCommands(module);                    // a block, held
            IslandTimer.Send(IslandTimerCommand.Skip);
            AddCommands(module);                    // the break
            Add(module.Commands().Last().Run(new ModuleCommandContext()) is { } done ? done : null);

            return 0;
        });

        foreach (var (what, blocks) in ((PomodoroEvent, int)[])[(PomodoroEvent.FocusEnded, 1), (PomodoroEvent.FocusEnded, 4), (PomodoroEvent.BreakEnded, 1), (PomodoroEvent.Lapsed, 1)])
            Add(Said(what, blocks).Split('|'));

        return all;
    }

    private static List<string> Ids() => Commands(static module =>
    {
        module.Toggle();
        return module.Commands().Select(static c => c.Id).ToList();
    });

    /// <summary>
    /// A module of its own, started and stopped again. Do Not Disturb is left out of it: the
    /// real switch is one this program has no business touching.
    /// </summary>
    private static T Commands<T>(Func<PomodoroModule, T> what)
    {
        var module = new PomodoroModule { SuppliedOptions = new PomodoroOptions { SilenceNotifications = false } };
        module.Start();
        try { return what(module); }
        finally { module.Stop(); }
    }

    /// <summary>The notice for the end of this many blocks, or of the break after them.</summary>
    private static string Said(PomodoroEvent what, int blocks)
    {
        var clock = NewClock();
        clock.StartOrResume(Start);
        for (var i = 1; i < blocks; i++)
        {
            clock.Skip(Start);
            clock.Skip(Start);
            clock.StartOrResume(Start);
        }

        var end = Start + clock.Total;
        clock.Tick(end);
        if (what == PomodoroEvent.BreakEnded) clock.Tick(end + clock.Total);

        var notice = PomodoroModule.Notice(what, clock);
        return $"{notice.Title}|{notice.Detail}";
    }

    private static string SavedFile()
    {
        new PomodoroOptions { FocusMinutes = 50 }.Save();
        return File.ReadAllText(Path.Combine(Log.Directory, "pomodoro.json"));
    }
}
