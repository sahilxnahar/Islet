// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;

namespace Islet.Modules.FolderRules;

/// <summary>Rules, sizes, times and reasons in words.</summary>
internal static class Wording
{
    internal static string NameOf(FolderRule rule) => rule.Name.Length > 0 ? rule.Name : What(rule);

    internal static string FolderName(string path) => Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } name ? name : path;

    /// <summary>What it does, in one line.</summary>
    internal static string What(FolderRule rule)
    {
        var from = FolderName(rule.Folder);
        var to = FolderName(rule.To);
        return rule.Do switch
        {
            Deed.Rename => Tr($"Rename files in {from} to “{rule.Pattern}”"),
            Deed.Recycle => Plural(rule.Days, $"Send files in {from} to the Recycle Bin after {rule.Days} day", $"Send files in {from} to the Recycle Bin after {rule.Days} days"),
            _ => rule.Sub switch
            {
                SubFolder.Month => Tr($"Move files from {from} to {to}, into a folder for each month"),
                SubFolder.Type => Tr($"Move files from {from} to {to}, into a folder for each type"),
                _ => Tr($"Move files from {from} to {to}"),
            },
        };
    }

    /// <summary>Which files, one condition after another.</summary>
    internal static IReadOnlyList<string> Which(FolderRule rule)
    {
        var parts = new List<string>();
        var types = rule.Groups.Select(NameOf).Concat(rule.Endings.Select(static e => "." + e)).ToList();
        var typeList = string.Join(", ", types);
        parts.Add(types.Count == 0 ? Tr("Any type of file") : typeList);
        var words = string.Join(", ", rule.Words);
        if (words.Length > 0) parts.Add(Tr($"With any of these in the name: {words}"));
        var (least, most) = (Size(rule.LeastBytes), Size(rule.MostBytes));
        if (rule.LeastBytes > 0) parts.Add(Tr($"At least {least}"));
        if (rule.MostBytes > 0) parts.Add(Tr($"At most {most}"));
        if (rule.Days > 0 && rule.Do != Deed.Recycle) parts.Add(Plural(rule.Days, $"Not new or changed for {rule.Days} day", $"Not new or changed for {rule.Days} days"));
        var sites = string.Join(", ", rule.Sites);
        if (sites.Length > 0) parts.Add(Tr($"Downloaded from {sites}"));
        if (rule.Below) parts.Add(Tr("Also in the folders inside it"));
        return parts;
    }

    internal static string NameOf(Group group) => group switch
    {
        Group.Pictures => Tr("Pictures"),
        Group.Videos => Tr("Videos"),
        Group.Sound => Tr("Music and sound"),
        Group.Documents => Tr("Documents"),
        Group.Archives => Tr("Archives such as zip"),
        _ => Tr("Installers and programs"),
    };

    internal static string Files(int count) => Plural(count, $"{count:N0} file", $"{count:N0} files");

    // ---- what was done ----

    internal static string Did(FolderRule rule, int count)
    {
        var name = NameOf(rule);
        return Plural(count, $"{count} file tidied. {name}", $"{count} files tidied. {name}");
    }

    internal static string Asks(FolderRule rule, int count)
    {
        var name = NameOf(rule);
        return Plural(count, $"“{name}” wants to deal with {count} file, which is more than it may without asking. Nothing was done.",
            $"“{name}” wants to deal with {count} files, which is more than it may without asking. Nothing was done.");
    }

    internal static string Went(Lately how)
    {
        if (how.Done == 0 && how.NotDone == 0) return Tr("Nothing to do.");
        var done = Plural(how.Done, $"{how.Done} file tidied.", $"{how.Done} files tidied.");
        return how.NotDone == 0 ? done : done + " " + Plural(how.NotDone, $"{how.NotDone} had changed or was in use, and stays where it is.", $"{how.NotDone} had changed or were in use, and stay where they are.");
    }

    internal static string Undone(Run run, int not)
    {
        var back = run.Files.Count(static f => f.State == EntryState.Undone);
        var done = Plural(back, $"{back} file is back where it was.", $"{back} files are back where they were.");
        var rest = not == 0 ? "" : Plural(not, $"{not} could not be put back.", $"{not} could not be put back.");
        return rest.Length == 0 ? done : done + " " + rest;
    }

    /// <summary>One run in the history.</summary>
    internal static string Of(Run run, FolderRule? rule, DateTime now)
    {
        var count = run.Files.Count(static f => f.State is EntryState.Done or EntryState.Undone);
        var when = When(run.Utc, now);
        var what = run.Did switch
        {
            Deed.Rename => Plural(count, $"{when}: {count} file renamed", $"{when}: {count} files renamed"),
            Deed.Recycle => Plural(count, $"{when}: {count} file sent to the Recycle Bin", $"{when}: {count} files sent to the Recycle Bin"),
            _ => Plural(count, $"{when}: {count} file moved", $"{when}: {count} files moved"),
        };
        return rule is null ? what : what + ". " + NameOf(rule);
    }

    internal static string Of(Left why, int count) => why switch
    {
        Left.Arriving => Plural(count, $"{count} has only just arrived, or is still being downloaded", $"{count} have only just arrived, or are still being downloaded"),
        Left.InUse => Plural(count, $"{count} is open in a program", $"{count} are open in a program"),
        Left.OnlineOnly => Plural(count, $"{count} is only online", $"{count} are only online"),
        Left.Hidden => Plural(count, $"{count} is hidden or belongs to Windows", $"{count} are hidden or belong to Windows"),
        Left.Shortcut => Plural(count, $"{count} is a shortcut or a link", $"{count} are shortcuts or links"),
        Left.WebPage => Plural(count, $"{count} is a saved web page with its folder", $"{count} are saved web pages with their folders"),
        Left.Handled => Plural(count, $"{count} was dealt with before, and this rule leaves it where you put it", $"{count} were dealt with before, and this rule leaves them where you put them"),
        Left.NotAllowed => Plural(count, $"{count} is not Islet's to change", $"{count} are not Islet's to change"),
        _ => Plural(count, $"{count} changed or went while Islet was looking", $"{count} changed or went while Islet was looking"),
    };

    internal static string Of(NoUndo why) => why switch
    {
        NoUndo.Gone => Tr("It was moved, renamed or deleted since."),
        NoUndo.Replaced => Tr("There is another file in its place now."),
        NoUndo.NoFolder => Tr("The folder it came from is gone."),
        NoUndo.NameTaken => Tr("There is another file with its old name now."),
        NoUndo.InUse => Tr("Another program has it open."),
        _ => Tr("Windows did not allow it."),
    };

    internal static string Size(long bytes)
    {
        var value = (double)bytes;
        var (short1, unit) = value >= 1L << 30 ? (value / (1L << 30), 3) : value >= 1L << 20 ? (value / (1L << 20), 2) : value >= 1024 ? (value / 1024, 1) : (value, 0);
        var text = short1.ToString(short1 >= 10 || unit == 0 ? "N0" : "0.#", CultureInfo.CurrentCulture);
        return unit switch
        {
            3 => Tr($"{text} GB"),
            2 => Tr($"{text} MB"),
            1 => Tr($"{text} KB"),
            _ => Tr($"{text} bytes"),
        };
    }

    internal static string When(DateTime utc, DateTime nowUtc)
    {
        var (then, now) = (utc.ToLocalTime(), nowUtc.ToLocalTime());
        var time = then.ToString("t", CultureInfo.CurrentCulture);
        var day = then.ToString("d MMM", CultureInfo.CurrentCulture);
        return then.Date == now.Date ? Tr($"Today at {time}") : then.Date == now.Date.AddDays(-1) ? Tr($"Yesterday at {time}") : Tr($"{day} at {time}");
    }
}
