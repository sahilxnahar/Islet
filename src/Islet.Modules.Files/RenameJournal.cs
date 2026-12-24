// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.Files;

/// <summary>One file in a rename: what it was called before Islet touched it, and what it is being called.</summary>
/// <param name="Now">Its name when this record was written. After a failed undo that is neither of the others.</param>
/// <param name="Id">Which file it is, for telling two files apart that have changed places.</param>
internal sealed record JournalFile(string Folder, string Original, string New, string Now, string Id);

/// <summary>One change of name. A file going by way of a temporary name has two.</summary>
internal sealed record JournalStep(int File, string From, string To);

internal sealed record JournalPlan(DateTime WhenUtc, IReadOnlyList<JournalFile> Files, IReadOnlyList<JournalStep> Steps);

/// <summary>What is on record: the plan, how much of it was done, and whether it got to the end.</summary>
internal sealed record JournalState(JournalPlan Plan, IReadOnlySet<int> Done, bool Finished)
{
    /// <summary>
    /// What each file is called now, going by the record, and by the file itself where the
    /// two could disagree: a power cut can lose the last note, never the last rename.
    /// </summary>
    internal string NameNow(int file)
    {
        var entry = Plan.Files[file];
        var noted = entry.Now;
        List<string> others = [];

        for (var i = 0; i < Plan.Steps.Count; i++)
        {
            var step = Plan.Steps[i];
            if (step.File != file) continue;
            if (Done.Contains(i)) noted = step.To;
            others.Add(step.To);
        }

        var now = entry.Id.Length == 0 || IdAt(entry.Folder, noted) == entry.Id ? noted
            : others.Append(entry.Now).FirstOrDefault(name => IdAt(entry.Folder, name) == entry.Id) ?? noted;

        // "photo" finds "Photo" as well. When that is the whole of the change, ask how it is spelled.
        return others.Append(entry.Now).Any(name => name != now && name.Equals(now, StringComparison.OrdinalIgnoreCase))
            ? Disk.Spelling(entry.Folder, now) ?? now
            : now;
    }

    private static string IdAt(string folder, string name) => Disk.IdOf(Path.Combine(folder, name)).ToString();

    internal int StillRenamed => Enumerable.Range(0, Plan.Files.Count)
        .Count(i => !string.Equals(NameNow(i), Plan.Files[i].Original, StringComparison.Ordinal));
}

/// <summary>
/// The record that makes a rename possible to undo, written before the first name changes.
///
/// The first line is the whole plan. After that one line is added for each step as it is
/// done ("+3"), or taken back ("-3"), and "ok" at the end. So an Islet that is killed
/// halfway leaves behind exactly which files got new names, and the page offers to put
/// them back. It holds file names, which is why nothing of it goes in the log.
/// </summary>
internal sealed class RenameJournal
{
    private readonly string _path;

    internal RenameJournal(string? path = null) =>
        _path = path ?? Path.Combine(Log.Directory, "rename-undo.jsonl");

    /// <summary>Null when there is nothing on record, or what is there cannot be read.</summary>
    internal JournalState? Read()
    {
        try
        {
            if (!File.Exists(_path)) return null;

            using var reader = new StreamReader(new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            if (reader.ReadLine() is not { } first
                || JsonSerializer.Deserialize(first, JournalJson.Default.JournalPlan) is not { Files: not null, Steps: not null } plan
                || !Sound(plan))
            {
                return null;
            }

            var done = new HashSet<int>();
            var finished = false;
            while (reader.ReadLine() is { } line)
            {
                if (line == "ok") finished = true;
                else if (line.Length > 1
                    && int.TryParse(line.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var step)
                    && step < plan.Steps.Count)
                {
                    if (line[0] == '+') done.Add(step);
                    else if (line[0] == '-') done.Remove(step);
                }
            }

            return new JournalState(plan, done, finished);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Write($"files: the undo record could not be read ({ex.GetType().Name})");
            return null;
        }
    }

    /// <summary>The names go straight to Windows, so a damaged or edited record may only name things in the folder it says.</summary>
    private static bool Sound(JournalPlan plan)
    {
        static bool Plain(string? name) => name is not null && NameCheck.Problem(name) is null;

        return plan.Files.All(f => f is { Folder: not null, Id: not null } && Path.IsPathFullyQualified(f.Folder)
                && Plain(f.Original) && Plain(f.New) && Plain(f.Now))
            && plan.Steps.All(s => s.File >= 0 && s.File < plan.Files.Count && Plain(s.From) && Plain(s.To));
    }

    /// <summary>Puts the plan on disk and returns the open file for the notes. Throws when it cannot.</summary>
    internal Notes Begin(JournalPlan plan)
    {
        AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(plan, JournalJson.Default.JournalPlan) + "\n");
        return new Notes(new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read));
    }

    /// <summary>Everything in the record, for putting back if the next rename comes to nothing.</summary>
    internal string? Keep()
    {
        try { return File.Exists(_path) ? File.ReadAllText(_path) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    internal void PutBack(string? kept)
    {
        try
        {
            if (kept is null) Clear();
            else AtomicFile.WriteAllText(_path, kept);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"files: the undo record could not be put back ({ex.GetType().Name})");
        }
    }

    internal void Clear()
    {
        foreach (var path in new[] { _path, _path + ".bak", _path + ".tmp" })
        {
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Write($"files: the undo record could not be removed ({ex.GetType().Name})");
            }
        }
    }

    internal sealed class Notes(FileStream file) : IDisposable
    {
        internal void Did(int step) => Write($"+{step.ToString(CultureInfo.InvariantCulture)}\n");

        internal void TookBack(int step) => Write($"-{step.ToString(CultureInfo.InvariantCulture)}\n");

        internal void Finished()
        {
            Write("ok\n");
            file.Flush(flushToDisk: true);
        }

        /// <summary>
        /// Handed to Windows at once, so it survives Islet being killed. Not forced onto the
        /// disk each time, which would cost more than the rename: after a power cut the
        /// files themselves are asked. See <see cref="JournalState.NameNow"/>.
        /// </summary>
        private void Write(string line)
        {
            file.Write(Encoding.ASCII.GetBytes(line));
            file.Flush();
        }

        public void Dispose() => file.Dispose();
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(JournalPlan))]
internal sealed partial class JournalJson : JsonSerializerContext;
