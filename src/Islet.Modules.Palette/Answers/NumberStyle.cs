// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Numerics;
using System.Text;

namespace Islet.Modules.Palette.Answers;

/// <summary>
/// How numbers are written where this person lives: which mark is the decimal point, and
/// how the thousands, or the lakhs, are set apart.
///
/// Read from the Windows region. Any region may group either way, 1,20,000 or 120,000,
/// because people paste both.
/// </summary>
internal sealed class NumberStyle
{
    private readonly CultureInfo _culture;
    private readonly bool _commaIsPoint;
    private readonly char _group;

    public NumberStyle(CultureInfo culture)
    {
        _culture = culture;
        var format = culture.NumberFormat;

        // Two marks and no others. A keyboard has these, whatever a region prints.
        _commaIsPoint = format.NumberDecimalSeparator == ",";
        Point = _commaIsPoint ? ',' : '.';

        _group = format.NumberGroupSeparator is [var mark] && mark != Point ? mark : (_commaIsPoint ? '.' : ',');
    }

    public char Point { get; }

    // ---- reading ----

    /// <summary>
    /// Reads the number at <paramref name="at"/>, moving past it.
    ///
    /// Something that could be a number with the marks in the wrong places, like 1,2
    /// where the comma groups, is not one: a guess would be out by a factor of ten.
    /// </summary>
    public bool TryRead(string text, ref int at, out Number number)
    {
        number = default;
        var groups = new List<string>();
        string? fraction = null;
        char? grouping = null;
        var i = at;

        var first = Digits(text, ref i);
        if (first.Length == 0)
        {
            // ".5", but not "." on its own.
            if (i >= text.Length || text[i] != Point || !IsDigit(text, i + 1)) return false;
        }

        groups.Add(first);

        while (first.Length > 0 && i < text.Length && IsGroupMark(text[i]) && (grouping is null || grouping == text[i])
               && IsDigit(text, i + 1))
        {
            var next = i + 1;
            var digits = Digits(text, ref next);

            // A space is only a grouping mark between groups. "5 000" is, "5 7 in" is not.
            if (IsSpace(text[i]) && digits.Length != 3) break;

            // A full stop is not the decimal point here, but plenty of people write 1.5
            // all the same. Taken as one wherever it cannot be this region's grouping.
            if (text[i] == '.' && _commaIsPoint && grouping is null && (digits.Length != 3 || _group != '.')
                && (next >= text.Length || text[next] is not ('.' or ',')))
            {
                fraction = digits;
                i = next;
                break;
            }

            grouping = text[i];
            groups.Add(digits);
            i = next;
        }

        if (!AreGroups(groups)) return false;

        if (fraction is null && i < text.Length && text[i] == Point)
        {
            i++;
            fraction = Digits(text, ref i);
        }

        // 1.2.3 is a version, 192.168.1.1 an address and 1,2,3 a list.
        if (i < text.Length && text[i] is '.' or ',') return false;

        var whole = string.Concat(groups) + fraction;
        number = Number.Of(
            BigInteger.Parse(whole.Length == 0 ? "0" : whole, CultureInfo.InvariantCulture),
            BigInteger.Pow(10, fraction?.Length ?? 0));
        at = i;
        return true;
    }

    private static bool AreGroups(List<string> groups)
    {
        if (groups.Count == 1) return true;
        if (groups[^1].Length != 3) return false;

        var western = groups[0].Length is >= 1 and <= 3;
        var indian = groups[0].Length is 1 or 2;
        for (var i = 1; i < groups.Count - 1; i++)
        {
            western &= groups[i].Length == 3;
            indian &= groups[i].Length == 2;
        }

        return western || indian;
    }

    private bool IsGroupMark(char c) =>
        c == (_commaIsPoint ? '.' : ',') || c == _group
        || (IsSpace(_group) && IsSpace(c))
        || (_group is '\'' or '\u2019' && c is '\'' or '\u2019');

    private static bool IsSpace(char c) => c is ' ' or '\u00A0' or '\u202F' or '\u2009';

    private static bool IsDigit(string text, int at) => at < text.Length && char.IsAsciiDigit(text[at]);

    private static string Digits(string text, ref int at)
    {
        var from = at;
        while (IsDigit(text, at)) at++;
        return text[from..at];
    }

    // ---- writing ----

    /// <summary>For the screen: grouped the way the region groups.</summary>
    public (string Text, bool Rounded) Show(Number number, int places)
    {
        var (digits, exponent, rounded) = number.Write(places);
        if (exponent != 0) return ($"{WithPoint(digits)} × 10^{exponent.ToString(CultureInfo.InvariantCulture)}", rounded);

        var negative = digits[0] == '-';
        if (negative) digits = digits[1..];

        var point = digits.IndexOf('.', StringComparison.Ordinal);
        var whole = point < 0 ? digits : digits[..point];
        var rest = point < 0 ? string.Empty : Point + digits[(point + 1)..];
        return ((negative ? "-" : string.Empty) + Grouped(whole) + rest, rounded);
    }

    /// <summary>For the clipboard: no grouping, which a spreadsheet or a form may not take.</summary>
    public string Plain(Number number, int places)
    {
        var (digits, exponent, _) = number.Write(places);
        return WithPoint(digits) + (exponent == 0 ? string.Empty : "E" + exponent.ToString(CultureInfo.InvariantCulture));
    }

    private string WithPoint(string digits) => digits.Replace('.', Point);

    private string Grouped(string digits)
    {
        var sizes = _culture.NumberFormat.NumberGroupSizes;
        if (sizes.Length == 0) return digits;

        var text = new StringBuilder(digits);
        var end = digits.Length;

        for (var i = 0; ; i++)
        {
            // The last size repeats, and a nought at the end means the rest is left alone.
            var size = sizes[Math.Min(i, sizes.Length - 1)];
            if (size == 0 || end <= size) return text.ToString();

            end -= size;
            text.Insert(end, _group);
        }
    }
}
