// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using Islet.Core;

namespace Islet.Modules.Planner;

internal enum Loaded
{
    /// <summary>There is no file.</summary>
    Nothing,
    Read,

    /// <summary>The file was damaged, and the copy before it was read instead.</summary>
    Older,

    /// <summary>Damaged, and so was the copy, if there was one.</summary>
    Damaged,

    /// <summary>Something else has it open, or Windows will not let it be read. It may be perfectly good.</summary>
    Locked,
}

/// <summary>
/// A file with something in it that somebody wrote.
///
/// One that is damaged is put to one side under another name, every time under a new one, and
/// never written over. One that cannot be opened at the moment is left alone, and nothing is
/// saved until it can be: what is in it is not known, and an empty list on top of it would be
/// the end of it. What is in it never goes in the log.
/// </summary>
/// <param name="what">For the log, in English.</param>
internal sealed class KeptFile<T>(string path, string what, Func<string, T> parse)
    where T : class
{
    private const string Backup = ".bak";

    /// <summary>What happened at the last <see cref="Load"/>.</summary>
    internal Loaded Outcome { get; private set; }

    /// <summary>The name a damaged one was given, for the page to say.</summary>
    internal string? SetAsideAs { get; private set; }

    internal T? Load()
    {
        SetAsideAs = null;
        var main = Read(path, out var book);
        if (main is Loaded.Read or Loaded.Locked)
        {
            Outcome = main;
            return book;
        }

        // Windows can stop between the two halves of a save, on a disk that cannot swap files.
        // Then the copy is all there is.
        var copy = Read(path + Backup, out var older);
        if (copy == Loaded.Locked)
        {
            Outcome = copy;
            return null;
        }

        if (main == Loaded.Damaged && !SetAside(path))
        {
            // Still in the way of the next save, which would write over it.
            Outcome = Loaded.Locked;
            return null;
        }

        if (copy == Loaded.Damaged) SetAside(path + Backup);
        Outcome = copy switch
        {
            Loaded.Read => Loaded.Older,
            Loaded.Nothing => main,
            _ => Loaded.Damaged,
        };
        if (Outcome == Loaded.Older) Log.Write($"planner: used the previous copy of the {what}");
        return older;
    }

    private Loaded Read(string file, out T? book)
    {
        book = null;
        if (!File.Exists(file)) return Loaded.Nothing;
        try
        {
            book = parse(File.ReadAllText(file));
            return Loaded.Read;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return Loaded.Nothing;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException or FormatException)
        {
            Log.Write($"planner: the {what} could not be understood ({ex.GetType().Name})");
            return Loaded.Damaged;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"planner: the {what} could not be opened ({ex.GetType().Name})");
            return Loaded.Locked;
        }
    }

    private bool SetAside(string file)
    {
        for (var n = 1; n < 100; n++)
        {
            var aside = $"{path}.unreadable{(n == 1 ? "" : $"-{n}")}";
            if (File.Exists(aside)) continue;
            try
            {
                File.Move(file, aside, overwrite: false);
                SetAsideAs ??= Path.GetFileName(aside);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Write($"planner: the {what} could not be set aside ({ex.GetType().Name})");
                return false;
            }
        }

        return false;
    }

    /// <param name="json">Null for nothing to keep, and then there is no file.</param>
    internal bool Save(string? json)
    {
        if (Outcome == Loaded.Locked) return false;
        try
        {
            if (json is null)
            {
                File.Delete(path);
                File.Delete(path + Backup);
            }
            else
            {
                AtomicFile.WriteAllText(path, json);
            }

            return true;
        }
        catch (DirectoryNotFoundException) when (json is null)
        {
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"planner: the {what} could not be saved ({ex.GetType().Name})");
            return false;
        }
    }
}
