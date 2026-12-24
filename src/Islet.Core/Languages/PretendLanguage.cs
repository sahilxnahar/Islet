// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Text;

namespace Islet.Core.Languages;

/// <summary>
/// A made-up language that shows what is wrong with a page before anybody translates it.
///
/// Every sentence that goes through <see cref="Words"/> comes out accented, a third longer
/// and between brackets: <c>[Šţåŕţ å ƒöçûš ƀļöçķ ~~~~~]</c>. So plain English on a page is
/// text that was missed, a sentence without its closing bracket is one that was cut off,
/// and two pairs of brackets in one line are a sentence somebody built out of pieces.
///
/// It is chosen by writing its code into language.json, and is offered to nobody.
/// </summary>
internal static class PretendLanguage
{
    /// <summary>What Windows calls its own made-up language.</summary>
    internal const string Code = "qps-ploc";

    private const string Plain = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";
    private const string Accented = "ÅƁÇÐÉƑĜĤÎĴĶĻṀÑÖÞǪŔŠŢÛṼŴẊÝŽåƀçðéƒĝĥîĵķļɱñöþǫŕšţûṽŵẋýž";

    internal static string Say(string pattern)
    {
        // Text can come past twice, once from the page and once from whatever filled it in.
        if (pattern.Length == 0 || pattern[0] == '[') return pattern;

        var said = new StringBuilder("[", (pattern.Length * 2) + 4);

        for (var i = 0; i < pattern.Length; i++)
        {
            // A value: the marker and the character after it, both left alone.
            if (pattern[i] == Sentence.Hole && i + 1 < pattern.Length)
            {
                said.Append(pattern[i]).Append(pattern[++i]);
                continue;
            }

            var which = Plain.IndexOf(pattern[i], StringComparison.Ordinal);
            said.Append(which < 0 ? pattern[i] : Accented[which]);
        }

        // Short text grows the most in translation, so it is given at least three.
        return said.Append(' ').Append('~', Math.Max(3, pattern.Length / 3)).Append(']').ToString();
    }
}
