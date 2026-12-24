// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Text;

namespace Islet.Modules.Palette.Search;

/// <summary>A file or folder, as the index has it.</summary>
internal sealed record FoundFile(string Path, bool IsFolder, DateTime Changed)
{
    public string Name { get; } = System.IO.Path.GetFileName(Path.TrimEnd('\\'));

    /// <summary>
    /// The name to put on the screen: the whole of it, ending and all, and without the
    /// invisible marks that turn text round. With one of those "cod.exe" can be made to
    /// look like "exe.doc".
    /// </summary>
    public string Shown => Plain(Name);

    public string Where => Plain(System.IO.Path.GetDirectoryName(Path.TrimEnd('\\')) ?? string.Empty);

    private static string Plain(string text) =>
        text.All(c => CharUnicodeInfo.GetUnicodeCategory(c) is not (UnicodeCategory.Format or UnicodeCategory.Control))
            ? text
            : string.Concat(text.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) is not (UnicodeCategory.Format or UnicodeCategory.Control)));
}

/// <summary>What was typed, as something to look for among file names.</summary>
internal sealed class FileQuery
{
    /// <summary>One letter is most of the disk.</summary>
    private const int Shortest = 2;

    /// <summary>Longer than any name worth typing, and far shorter than something pasted.</summary>
    private const int Longest = 100;

    private const int MostWords = 6;

    private const CompareOptions Loosely = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    private FileQuery(string text, string[] words)
    {
        Text = text;
        Words = words;
    }

    public string Text { get; }

    public IReadOnlyList<string> Words { get; }

    /// <summary>Null when it is not worth asking about.</summary>
    public static FileQuery? From(string typed)
    {
        typed = typed.Trim();
        if (typed.Length is < Shortest or > Longest) return null;

        // The three no file name can have in it, and which mean something to the index.
        var text = string.Concat(typed.Select(c => c is '"' or '*' or '?' || char.IsControl(c) || char.IsSurrogate(c) ? ' ' : c));
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        if (words.Length is 0 or > MostWords || words.Sum(word => word.Count(char.IsLetterOrDigit)) < Shortest) return null;
        return new FileQuery(string.Join(' ', words), words);
    }

    /// <summary>
    /// How good a match a file is, or null for none: every word typed has to be somewhere
    /// in the name. The index is asked the same thing, and this is what decides, so that a
    /// row already on show can be kept or dropped at the next key without asking again.
    /// </summary>
    public int? Score(FoundFile file, DateTime now)
    {
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        var name = file.Name;
        var score = 0;

        foreach (var word in Words)
        {
            var at = compare.IndexOf(name, word, Loosely);
            if (at < 0) return null;
            if (at > 0 && !char.IsLetterOrDigit(name[at - 1])) score += 15;
        }

        if (compare.Compare(name, Text, Loosely) == 0
            || compare.Compare(System.IO.Path.GetFileNameWithoutExtension(name), Text, Loosely) == 0) score += 100;
        else if (compare.IsPrefix(name, Text, Loosely)) score += 50;
        else if (compare.IndexOf(name, Text, Loosely) >= 0) score += 20;

        var age = now - file.Changed;
        if (age < TimeSpan.FromDays(7)) score += 12;
        else if (age < TimeSpan.FromDays(60)) score += 6;

        // What a compiler or a package manager put there is hardly ever what is meant.
        if (IsMachinery(file.Path)) score -= 120;

        return score - Math.Min(name.Length / 8, 8) - Math.Min(file.Path.Count(c => c == '\\'), 12);
    }

    private static readonly string[] Machinery =
        ["\\node_modules\\", "\\.git\\", "\\obj\\", "\\bin\\", "\\AppData\\", "\\__pycache__\\", "\\site-packages\\", "\\.vs\\"];

    private static bool IsMachinery(string path) =>
        Array.Exists(Machinery, part => path.Contains(part, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Which names to look for.</summary>
internal enum Reach
{
    /// <summary>With a word beginning with each word typed. What the index is made for.</summary>
    Words,

    /// <summary>Called exactly that, with any ending. However old the file is.</summary>
    Exactly,

    /// <summary>With it anywhere, like the "port" in "myreport". The slow one.</summary>
    Anywhere,
}

/// <summary>Why there may be files that were not found.</summary>
internal enum Trouble
{
    None,
    SwitchedOff,
    StillIndexing,
    Paused,
    NoAnswer,
}

/// <summary>Something that knows the names of files. Windows', or a pretend one in the checks.</summary>
internal interface IFileIndex : IDisposable
{
    /// <summary>Throws <see cref="IndexException"/> when it cannot say.</summary>
    IReadOnlyList<FoundFile> Named(FileQuery query, Reach reach, int most);

    /// <summary>How the index is, for when little or nothing was found.</summary>
    Trouble State();

    /// <summary>The places somebody would keep a file that it does not cover.</summary>
    IReadOnlyList<string> NotCovered();
}

internal sealed class IndexException(Trouble trouble) : Exception
{
    public Trouble Trouble { get; } = trouble;
}
