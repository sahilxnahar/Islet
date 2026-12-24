// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Text;

namespace Islet.Modules.Palette.Answers;

/// <summary>
/// Arithmetic, the way it is typed: 12*(3+4), 2^10, sqrt 2, 15% of 2400, 2400 + 18%.
///
/// It is a sum only if every last character of it makes sense as one and something is
/// actually being worked out. "7zip", "port 3000" and a bare number are not sums, and
/// neither is a date or a telephone number.
/// </summary>
internal sealed class Sums
{
    /// <summary>Decimal places shown. More is noise, and the subtitle says when it was rounded.</summary>
    private const int Places = 10;

    private enum Kind
    {
        Number, Plus, Minus, Times, Divide, Mod, Power, Squared, Cubed, Percent,
        Of, Off, AsPercentOf, SquareRoot, CubeRoot, Open, Close, End,
    }

    private readonly record struct Token(Kind Kind, Number Value = default, string Text = "");

    /// <summary>Longest first where one begins with another.</summary>
    private static readonly (string Words, Kind Kind)[] Phrases =
    [
        ("as a percentage of", Kind.AsPercentOf), ("as a percent of", Kind.AsPercentOf), ("as a % of", Kind.AsPercentOf),
        ("as percentage of", Kind.AsPercentOf), ("as percent of", Kind.AsPercentOf), ("as % of", Kind.AsPercentOf),
        ("is what percentage of", Kind.AsPercentOf), ("is what percent of", Kind.AsPercentOf), ("is what % of", Kind.AsPercentOf),
        ("to the power of", Kind.Power), ("multiplied by", Kind.Times), ("divided by", Kind.Divide),
        ("the square root of", Kind.SquareRoot), ("square root of", Kind.SquareRoot), ("sqrt", Kind.SquareRoot),
        ("the cube root of", Kind.CubeRoot), ("cube root of", Kind.CubeRoot), ("cbrt", Kind.CubeRoot),
        ("per cent", Kind.Percent), ("percent", Kind.Percent), ("squared", Kind.Squared), ("cubed", Kind.Cubed),
        ("plus", Kind.Plus), ("minus", Kind.Minus), ("times", Kind.Times), ("mod", Kind.Mod),
        ("off", Kind.Off), ("of", Kind.Of),
    ];

    private readonly List<Token> _tokens;
    private readonly NumberStyle _style;
    private readonly StringBuilder _read = new();
    private int _at;
    private bool _worked;
    private bool _isShare;

    private Sums(List<Token> tokens, NumberStyle style)
    {
        _tokens = tokens;
        _style = style;
    }

    /// <summary>Null when it is not a sum, or not a finished one.</summary>
    /// <param name="text">Lower case, trimmed, with single spaces.</param>
    public static Answer? For(string text, NumberStyle style)
    {
        if (IsDateOrTelephone(text) || Tokens(text, style) is not { } tokens) return null;

        var sum = new Sums(tokens, style);
        try
        {
            var value = sum.Whole();
            if (value is null || !sum._worked) return null;

            var shown = sum._isShare ? value.Value * Number.Of(100) : value.Value;
            var (written, rounded) = style.Show(shown, Places);
            return new Answer(
                sum._isShare ? written + "%" : written,
                rounded ? $"{sum._read}, rounded" : sum._read.ToString(),
                style.Plain(shown, Places) + (sum._isShare ? "%" : string.Empty));
        }
        catch (NoAnswerException why)
        {
            return Answer.None(why.Message, text);
        }
    }

    // ---- what the characters are ----

    private static List<Token>? Tokens(string text, NumberStyle style)
    {
        var tokens = new List<Token>();
        var i = 0;

        while (i < text.Length)
        {
            var c = text[i];
            if (c == ' ')
            {
                i++;
                continue;
            }

            if (style.TryRead(text, ref i, out var number))
            {
                tokens.Add(new Token(Kind.Number, number));
                continue;
            }

            if (char.IsLetter(c))
            {
                if (Word(text, ref i) is not { } word) return null;
                tokens.Add(word);
                continue;
            }

            if (c == '*' && i + 1 < text.Length && text[i + 1] == '*')
            {
                tokens.Add(new Token(Kind.Power));
                i += 2;
                continue;
            }

            Kind? sign = c switch
            {
                '+' => Kind.Plus,
                '-' or '\u2212' or '\u2013' => Kind.Minus,
                '*' or '×' or '·' => Kind.Times,
                '/' or '÷' => Kind.Divide,
                '^' => Kind.Power,
                '%' => Kind.Percent,
                '²' => Kind.Squared,
                '³' => Kind.Cubed,
                '√' => Kind.SquareRoot,
                '(' => Kind.Open,
                ')' => Kind.Close,
                _ => null,
            };

            if (sign is not { } kind) return null;
            tokens.Add(new Token(kind));
            i++;
        }

        tokens.Add(new Token(Kind.End));
        return tokens;
    }

    private static Token? Word(string text, ref int at)
    {
        // Only with room on both sides: 1920x1080 is a screen, 3 x 4 is a sum.
        if (text[at] == 'x' && at > 0 && text[at - 1] == ' ' && at + 1 < text.Length && text[at + 1] == ' ')
        {
            at++;
            return new Token(Kind.Times);
        }

        if (text[at] == 'π' || Starts(text, at, "pi"))
        {
            at += text[at] == 'π' ? 1 : 2;
            return new Token(Kind.Number, Number.Pi, "π");
        }

        foreach (var (words, kind) in Phrases)
        {
            if (!Starts(text, at, words)) continue;

            at += words.Length;
            return new Token(kind);
        }

        return null;

        static bool Starts(string text, int at, string words) =>
            string.CompareOrdinal(text, at, words, 0, words.Length) == 0
            && (at + words.Length == text.Length || !char.IsLetter(text[at + words.Length]));
    }

    /// <summary>15/3/2026, 2026-12-24 and 022-2345-678 are all perfectly good sums that nobody means.</summary>
    private static bool IsDateOrTelephone(string text)
    {
        var mark = text.Contains('/', StringComparison.Ordinal) ? '/' : '-';
        foreach (var c in text)
        {
            if (!char.IsAsciiDigit(c) && c != mark) return false;
        }

        var parts = text.Split(mark);
        if (mark == '-' && parts.Any(part => part.Length > 1 && part[0] == '0')) return true;
        if (parts is not [var first, var second, var third]) return false;

        return (first.Length == 4 && second.Length is 1 or 2 && third.Length is 1 or 2)
               || (first.Length is 1 or 2 && second.Length is 1 or 2
                   && (third.Length == 4 || (mark == '/' && third.Length == 2 && IsDay(first, second))));

        static bool IsDay(string a, string b)
        {
            var (x, y) = (int.Parse(a, null), int.Parse(b, null));
            return Math.Min(x, y) is >= 1 and <= 12 && Math.Max(x, y) <= 31;
        }
    }

    // ---- what they add up to ----
    //
    // Null from any of these means it does not read as a sum. Whatever is read is also
    // written down, tidied, so that the answer can say what it is the answer to.

    private Number? Whole()
    {
        if (Sum() is not { } value) return null;

        if (Next is Kind.AsPercentOf)
        {
            Take(" as a percentage of ");
            if (Sum() is not { } whole) return null;

            value /= whole;
            _worked = true;
            _isShare = true;
        }

        return Next is Kind.End ? value : null;
    }

    private Number? Sum()
    {
        if (Term() is not var (left, _)) return null;

        while (Next is Kind.Plus or Kind.Minus)
        {
            var adding = Next is Kind.Plus;
            Take(adding ? " + " : " − ");
            if (Term() is not var (right, isPercent)) return null;

            // 2400 + 18% is what a shop means by it, not 2400.18.
            if (isPercent) right = left * right;

            left = adding ? left + right : left - right;
            _worked = true;
        }

        return left;
    }

    private (Number Value, bool IsPercent)? Term()
    {
        if (Factor() is not var (left, isPercent)) return null;

        while (true)
        {
            var next = Next;
            switch (next)
            {
                case Kind.Times:
                    Take(" × ");
                    break;
                case Kind.Divide:
                    Take(" ÷ ");
                    break;
                case Kind.Mod:
                    Take(" mod ");
                    break;
                case Kind.Of when isPercent:
                    Take(" of ");
                    break;
                case Kind.Off when isPercent:
                    Take(" off ");
                    break;

                // 2(3 + 4), 2 sqrt 9 and 2pi, multiplied without saying so.
                case Kind.Open or Kind.SquareRoot or Kind.CubeRoot when !isPercent:
                case Kind.Number when _tokens[_at].Text.Length > 0 && !isPercent:
                    _read.Append(" × ");
                    break;

                default:
                    return (left, isPercent);
            }

            if (Factor() is not var (right, _)) return null;

            left = next switch
            {
                Kind.Divide => left / right,
                Kind.Mod when right.IsZero => throw new NoAnswerException("Nothing can be divided by zero"),
                Kind.Mod => Number.Mod(left, right),
                Kind.Off => right - (left * right),
                _ => left * right,
            };
            isPercent = false;
            _worked = true;
        }
    }

    /// <summary>A power with its sign, and whether it is so many per cent.</summary>
    private (Number Value, bool IsPercent)? Factor()
    {
        if (Signed() is not { } value) return null;
        if (Next is not Kind.Percent) return (value, false);

        Take("%");
        return (value / Number.Of(100), true);
    }

    private Number? Signed()
    {
        var negative = false;
        while (Next is Kind.Plus or Kind.Minus)
        {
            negative ^= Next is Kind.Minus;
            Take(Next is Kind.Minus ? "−" : string.Empty);
        }

        if (Power() is not { } value) return null;
        return negative ? -value : value;
    }

    private Number? Power()
    {
        if (Item() is not { } value) return null;

        while (Next is Kind.Squared or Kind.Cubed)
        {
            var times = Next is Kind.Squared ? 2 : 3;
            Take(times == 2 ? "²" : "³");
            value = Number.Power(value, Number.Of(times));
            _worked = true;
        }

        if (Next is not Kind.Power) return value;

        Take(" ^ ");

        // From the right, 2^3^2 being 2^9, and with a sign of its own for 10^-3.
        if (Signed() is not { } by) return null;

        _worked = true;
        return Number.Power(value, by);
    }

    private Number? Item()
    {
        var token = _tokens[_at];
        switch (token.Kind)
        {
            case Kind.Number:
                Take(token.Text.Length > 0 ? token.Text : _style.Show(token.Value, 30).Text);
                return token.Value;

            case Kind.SquareRoot or Kind.CubeRoot:
                Take(token.Kind is Kind.SquareRoot ? "√" : "∛");
                if (Item() is not { } of) return null;

                _worked = true;
                return Number.Root(of, token.Kind is Kind.SquareRoot ? 2 : 3);

            case Kind.Open:
                Take("(");
                if (Sum() is not { } inside) return null;

                // A bracket not closed yet is closed at the end, so that the answer
                // does not come and go while the last of them is on its way.
                if (Next is Kind.End) _read.Append(')');
                else if (Next is Kind.Close) Take(")");
                else return null;

                return inside;

            default:
                return null;
        }
    }

    private Kind Next => _tokens[_at].Kind;

    private void Take(string written)
    {
        _read.Append(written);
        _at++;
    }
}
