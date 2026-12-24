// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.TextTools;

/// <summary>What happens when an action is chosen.</summary>
internal enum Kind
{
    /// <summary>Opens something in the browser or the mail program.</summary>
    Open,

    /// <summary>Puts other text in place of the selected text.</summary>
    Change,

    /// <summary>Says something about it.</summary>
    Tell,

    Copy,

    Read,
}

/// <summary>One thing that can be done with selected text.</summary>
/// <param name="Id">In the settings file, so it never changes.</param>
/// <param name="Name">What it is called on the bar and on the page. A function, because the language is not known when this list is made.</param>
/// <param name="Command">The same as an instruction, for the palette.</param>
/// <param name="Sign">A Segoe Fluent Icons glyph, or a letter or two.</param>
/// <param name="Suits">Whether it makes sense for this text.</param>
internal sealed record TextAction(string Id, Kind Kind, Func<string> Name, Func<string> Command, string Sign, Func<string, bool> Suits)
{
    /// <summary>For <see cref="Kind.Change"/>.</summary>
    internal Func<string, string>? Make { get; init; }

    internal bool IsGlyph => Sign.Length == 1 && Sign[0] is >= '\uE000' and <= '\uF8FF';
}

internal static class TextActions
{
    /// <summary>
    /// All of them, in the order they start in. A sum and a change of units belong here too,
    /// and wait for the palette's calculator to be somewhere that a module can reach; README.md
    /// says what has to move.
    /// </summary>
    internal static readonly TextAction[] All =
    [
        new("link", Kind.Open, static () => Tr("Open the link"), static () => Tr("Open the selected link"), "\uE71B", static text => Links.Page(text) is not null),
        new("email", Kind.Open, static () => Tr("Write an email"), static () => Tr("Write an email to the selected address"), "\uE715", static text => Links.Email(text) is not null),
        new("search", Kind.Open, static () => Tr("Search the web"), static () => Tr("Search the web for the selected text"), "\uE721", static _ => true),
        new("copy", Kind.Copy, static () => Tr("Copy as plain text"), static () => Tr("Copy the selected text as plain text"), "\uE8C8", static _ => true),
        new("read", Kind.Read, static () => Tr("Read aloud"), static () => Tr("Read the selected text aloud"), "\uE767", static _ => true),
        Change("upper", static () => Tr("UPPER CASE"), static () => Tr("Make the selected text UPPER CASE"), "AB", TextOps.Upper),
        Change("lower", static () => Tr("lower case"), static () => Tr("Make the selected text lower case"), "ab", TextOps.Lower),
        // Not translated: the sign shows what is done to the letters.
        Change("title", static () => Tr("Title Case"), static () => Tr("Make the selected text Title Case"), "Ab", TextOps.Title),
        Change("sentence", static () => Tr("Sentence case"), static () => Tr("Make the selected text Sentence case"), "A.", TextOps.Sentence),
        Change("spaces", static () => Tr("Tidy the spaces"), static () => Tr("Tidy the spaces in the selected text"), "\uE75D", TextOps.TidySpaces),
        Change("lines", static () => Tr("Join broken lines"), static () => Tr("Join the broken lines in the selected text"), "\uE751", TextOps.JoinLines) with
        {
            Suits = static text => TextOps.Plain(text).Trim('\n').Contains('\n', StringComparison.Ordinal) && Differs(text, TextOps.JoinLines),
        },
        new("count", Kind.Tell, static () => Tr("Count words and characters"), static () => Tr("Count the words and characters in the selected text"), "\uE8EF", static _ => true),
        Change("quotes", static () => Tr("Put in quotes"), static () => Tr("Put the selected text in quotes"), "“ ”", static text => TextOps.Wrap(text, "\"", "\"")),
        Change("brackets", static () => Tr("Put in brackets"), static () => Tr("Put the selected text in brackets"), "( )", static text => TextOps.Wrap(text, "(", ")")),
    ];

    internal static TextAction? Find(string id) => Array.Find(All, a => a.Id == id);

    /// <summary>One that would change nothing is not offered. Hindi has no capitals, and most text has tidy spaces.</summary>
    private static TextAction Change(string id, Func<string> name, Func<string> command, string sign, Func<string, string> make) =>
        new(id, Kind.Change, name, command, sign, text => Differs(text, make)) { Make = make };

    private static bool Differs(string text, Func<string, string> make) => text.Length > LongestTried || TextOps.Plain(make(text)) != TextOps.Plain(text);

    /// <summary>Every change is tried before the bar appears, which must not be felt. Longer text gets all of them.</summary>
    private const int LongestTried = 20_000;
}
