// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Core.Languages;

/// <summary>
/// Which form of a sentence goes with a count, read from the line every translation file
/// begins with: <c>nplurals=2; plural=(n &gt; 1);</c>.
///
/// It is an expression in the file rather than a table in here so that adding a language
/// needs no code. Poedit writes the line by itself when the language is chosen, and the
/// ones it writes for Russian, Polish or Arabic use everything below.
/// </summary>
internal sealed class PluralRule
{
    private readonly Func<long, long> _which;

    private PluralRule(int count, Func<long, long> which) => (Count, _which) = (count, which);

    /// <summary>How many forms a sentence has in this language.</summary>
    internal int Count { get; }

    /// <summary>The form for a count. Never outside the list, whatever the file says.</summary>
    internal int For(long count) =>
        (int)Math.Clamp(_which(count == long.MinValue ? long.MaxValue : Math.Abs(count)), 0, Count - 1);

    internal static PluralRule? Parse(string? line)
    {
        if (line is null) return null;

        var count = 0;
        Func<long, long>? which = null;

        foreach (var part in line.Split(';'))
        {
            var equals = part.IndexOf('=', StringComparison.Ordinal);
            if (equals < 0) continue;

            var value = part[(equals + 1)..];
            switch (part[..equals].Trim())
            {
                case "nplurals" when int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var read):
                    count = read;
                    break;
                case "plural":
                    which = new Reader(value).Read();
                    break;
                default:
                    break;
            }
        }

        // Arabic has the most, with six.
        return count is >= 1 and <= 10 && which is not null ? new PluralRule(count, which) : null;
    }

    /// <summary>
    /// The arithmetic of C, as far as these lines go: one method per level, loosest first.
    /// Anything it does not know makes the whole rule unreadable rather than half right.
    /// </summary>
    private sealed class Reader(string text)
    {
        private static readonly string[][] Levels =
            [["||"], ["&&"], ["==", "!="], ["<=", ">=", "<", ">"], ["+", "-"], ["*", "/", "%"]];

        /// <summary>Deep enough for any real rule, and not for a file written to exhaust the stack.</summary>
        private const int Deepest = 40;

        private int _at;
        private int _depth;
        private bool _failed;

        internal Func<long, long>? Read()
        {
            var rule = Choice();
            Skip();
            return _failed || _at < text.Length ? null : rule;
        }

        private Func<long, long> Choice()
        {
            if (++_depth > Deepest) return Fail();

            var test = Binary(0);

            if (Take("?"))
            {
                var yes = Choice();
                if (!Take(":")) return Fail();
                var no = Choice();
                var asked = test;
                test = n => asked(n) != 0 ? yes(n) : no(n);
            }

            _depth--;
            return test;
        }

        private Func<long, long> Binary(int level)
        {
            if (level == Levels.Length) return Single();

            var left = Binary(level + 1);

            while (!_failed && Array.Find(Levels[level], Take) is { } sign)
            {
                var (a, b) = (left, Binary(level + 1));
                left = sign switch
                {
                    "||" => n => a(n) != 0 || b(n) != 0 ? 1 : 0,
                    "&&" => n => a(n) != 0 && b(n) != 0 ? 1 : 0,
                    "==" => n => a(n) == b(n) ? 1 : 0,
                    "!=" => n => a(n) != b(n) ? 1 : 0,
                    "<=" => n => a(n) <= b(n) ? 1 : 0,
                    ">=" => n => a(n) >= b(n) ? 1 : 0,
                    "<" => n => a(n) < b(n) ? 1 : 0,
                    ">" => n => a(n) > b(n) ? 1 : 0,
                    "+" => n => a(n) + b(n),
                    "-" => n => a(n) - b(n),
                    "*" => n => a(n) * b(n),
                    "/" => n => b(n) is var by && by != 0 ? a(n) / by : 0,
                    _ => n => b(n) is var by && by != 0 ? a(n) % by : 0,
                };
            }

            return left;
        }

        private Func<long, long> Single()
        {
            if (Take("("))
            {
                var inside = Choice();
                return Take(")") ? inside : Fail();
            }

            if (Take("!"))
            {
                if (++_depth > Deepest) return Fail();
                var inside = Single();
                _depth--;
                return n => inside(n) == 0 ? 1 : 0;
            }

            if (Take("n")) return static n => n;

            var start = _at;
            while (_at < text.Length && char.IsAsciiDigit(text[_at])) _at++;

            return long.TryParse(text.AsSpan(start, _at - start), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                ? _ => number
                : Fail();
        }

        private bool Take(string sign)
        {
            Skip();
            if (string.CompareOrdinal(text, _at, sign, 0, sign.Length) != 0) return false;

            _at += sign.Length;
            return true;
        }

        private void Skip()
        {
            while (_at < text.Length && char.IsWhiteSpace(text[_at])) _at++;
        }

        private Func<long, long> Fail()
        {
            _failed = true;
            _at = text.Length;
            return static _ => 0;
        }
    }
}
