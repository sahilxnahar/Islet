// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Numerics;

namespace Islet.Modules.Palette.Answers;

/// <summary>Why something typed correctly still has no answer. The message is shown.</summary>
internal sealed class NoAnswerException(string message) : Exception(message);

/// <summary>
/// A number, kept as an exact fraction for as long as that is possible.
///
/// So 0.1 + 0.2 is 0.3 and 1 / 3 * 3 is 1, neither of which a double manages and the
/// second of which a decimal does not either. Roots that do not come out even, and
/// numbers too long to be worth keeping exactly, become doubles, and everything worked
/// out from them stays one.
/// </summary>
internal readonly struct Number
{
    /// <summary>
    /// How long either half of a fraction may get, in bits: three hundred digits, which
    /// still fits a double. Past it nobody is reading them, and 9^9^9 must not be
    /// worked out in full.
    /// </summary>
    private const long LongestExact = 1000;

    private readonly BigInteger _top;
    private readonly BigInteger _bottom;
    private readonly double _rough;

    private Number(BigInteger top, BigInteger bottom)
    {
        _top = top;
        _bottom = bottom;
        IsExact = true;
    }

    private Number(double rough) => _rough = rough;

    public bool IsExact { get; }

    public bool IsZero => IsExact ? _top.IsZero : _rough == 0;

    public bool IsNegative => IsExact ? _top.Sign < 0 : _rough < 0;

    public static Number Zero { get; } = Of(0);

    public static Number One { get; } = Of(1);

    public static Number Pi { get; } = new(Math.PI);

    public static Number Of(long value) => new(value, BigInteger.One);

    public static Number Of(BigInteger top, BigInteger bottom)
    {
        if (bottom.IsZero) throw new NoAnswerException("Nothing can be divided by zero");

        if (bottom.Sign < 0)
        {
            top = -top;
            bottom = -bottom;
        }

        var shared = BigInteger.GreatestCommonDivisor(top, bottom);
        if (!shared.IsOne)
        {
            top /= shared;
            bottom /= shared;
        }

        return top.GetBitLength() > LongestExact || bottom.GetBitLength() > LongestExact
            ? Rough(Divide(top, bottom), isZero: top.IsZero)
            : new Number(top, bottom);
    }

    /// <summary>From digits as they are written in code, "0.0254". For the tables.</summary>
    public static Number Parse(string digits)
    {
        var point = digits.IndexOf('.', StringComparison.Ordinal);
        if (point < 0) return new Number(BigInteger.Parse(digits, CultureInfo.InvariantCulture), BigInteger.One);

        return Of(
            BigInteger.Parse(digits.Remove(point, 1), CultureInfo.InvariantCulture),
            BigInteger.Pow(10, digits.Length - point - 1));
    }

    public static Number operator +(Number a, Number b) => a.IsExact && b.IsExact
        ? Of((a._top * b._bottom) + (b._top * a._bottom), a._bottom * b._bottom)
        : Rough(a.ToDouble() + b.ToDouble());

    public static Number operator -(Number a, Number b) => a + -b;

    public static Number operator -(Number a) => a.IsExact ? new(-a._top, a._bottom) : new(-a._rough);

    public static Number operator *(Number a, Number b) => a.IsExact && b.IsExact
        ? Of(a._top * b._top, a._bottom * b._bottom)
        : Rough(a.ToDouble() * b.ToDouble(), a.IsZero || b.IsZero);

    public static Number operator /(Number a, Number b)
    {
        if (b.IsZero) throw new NoAnswerException("Nothing can be divided by zero");

        return a.IsExact && b.IsExact
            ? Of(a._top * b._bottom, a._bottom * b._top)
            : Rough(a.ToDouble() / b.ToDouble(), a.IsZero);
    }

    /// <summary>What is left over, with the sign of what is being divided by: -1 mod 5 is 4.</summary>
    public static Number Mod(Number a, Number b) => a - (b * (a / b).Floor());

    public Number Floor()
    {
        if (!IsExact) return Rough(Math.Floor(_rough));

        var whole = BigInteger.DivRem(_top, _bottom, out var left);
        return new Number(left.Sign < 0 ? whole - 1 : whole, BigInteger.One);
    }

    public Number Abs() => IsNegative ? -this : this;

    public static Number Power(Number a, Number b)
    {
        if (a.IsZero && b.IsNegative) throw new NoAnswerException("Nothing can be divided by zero");

        if (a.IsExact && b.IsExact && b._bottom.IsOne)
        {
            var size = BigInteger.Abs(a._top);
            var longer = Math.Max(size.GetBitLength(), a._bottom.GetBitLength());
            var times = BigInteger.Abs(b._top);

            // One and minus one stay short however often they are multiplied.
            if (size <= 1 && a._bottom.IsOne)
            {
                return a.IsZero ? (times.IsZero ? One : Zero) : a.IsNegative && !times.IsEven ? a : One;
            }

            if (times * longer <= LongestExact)
            {
                var top = BigInteger.Pow(a._top, (int)times);
                var bottom = BigInteger.Pow(a._bottom, (int)times);
                return b.IsNegative ? Of(bottom, top) : Of(top, bottom);
            }
        }

        // The roots people write as powers, so that 16^0.5 is 4 and not nearly 4.
        if (a.IsExact && b.IsExact && b._top.IsOne && (b._bottom == 2 || b._bottom == 3))
            return Root(a, (int)b._bottom);

        return Rough(Math.Pow(a.ToDouble(), b.ToDouble()), a.IsZero);
    }

    /// <summary>The square or the cube root, exactly when there is an exact one.</summary>
    public static Number Root(Number a, int which)
    {
        if (which == 2 && a.IsNegative) throw new NoAnswerException("A negative number has no real square root");

        if (a.IsExact && Whole(a._top, which) is { } top && Whole(a._bottom, which) is { } bottom)
            return Of(top, bottom);

        return Rough(which == 2 ? Math.Sqrt(a.ToDouble()) : Math.Cbrt(a.ToDouble()));

        static BigInteger? Whole(BigInteger value, int which)
        {
            var size = (double)BigInteger.Abs(value);
            if (size > 1e30) return null;

            var guess = new BigInteger(Math.Round(which == 2 ? Math.Sqrt(size) : Math.Cbrt(size))) * value.Sign;
            return BigInteger.Pow(guess, which) == value ? guess : null;
        }
    }

    public double ToDouble() => IsExact ? Divide(_top, _bottom) : _rough;

    /// <summary>Null when it is not a whole number, or not one that fits.</summary>
    public int? ToWhole() =>
        IsExact && _bottom.IsOne && _top >= int.MinValue && _top <= int.MaxValue ? (int)_top : null;

    /// <summary>
    /// Digits with a point and no grouping, and whether anything was lost on the way.
    /// </summary>
    /// <param name="places">
    /// How many decimal places for a number of one or more. A smaller one gets that many
    /// digits that mean something instead, or 0.00012 would be shown as nothing.
    /// </param>
    public (string Digits, int Exponent, bool Rounded) Write(int places)
    {
        if (IsZero) return ("0", 0, !IsExact);

        var size = Math.Abs(ToDouble());

        // Written out while that is still something a person can read, which for an
        // exact whole number is a good deal longer than for one that has been rounded.
        var readable = IsExact && _bottom.IsOne ? 1e30 : 1e15;
        if (size >= readable || size < 1e-9) return Scientific();

        if (size < 1) places += (int)Math.Floor(-Math.Log10(size));

        if (!IsExact)
        {
            // Fifteen digits is all a double has, and asking for more shows the noise.
            var before = size < 1 ? 0 : (int)Math.Floor(Math.Log10(size)) + 1;
            places = Math.Min(places, Math.Max(0, 14 - before) + (size < 1 ? (int)Math.Floor(-Math.Log10(size)) : 0));
            return (Trim(_rough.ToString("F" + places, CultureInfo.InvariantCulture)), 0, true);
        }

        var scale = BigInteger.Pow(10, places);
        var whole = BigInteger.DivRem(BigInteger.Abs(_top) * scale, _bottom, out var left);
        if (left * 2 >= _bottom) whole += 1;

        var digits = whole.ToString(CultureInfo.InvariantCulture).PadLeft(places + 1, '0');
        if (places > 0) digits = digits.Insert(digits.Length - places, ".");
        return (Trim((IsNegative ? "-" : string.Empty) + digits), 0, !left.IsZero);

        static string Trim(string digits) =>
            digits.Contains('.', StringComparison.Ordinal) ? digits.TrimEnd('0').TrimEnd('.') : digits;
    }

    private (string Digits, int Exponent, bool Rounded) Scientific()
    {
        var written = ToDouble().ToString("E11", CultureInfo.InvariantCulture);
        var at = written.IndexOf('E', StringComparison.Ordinal);
        var digits = written[..at].TrimEnd('0').TrimEnd('.');
        var exponent = int.Parse(written[(at + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

        var shown = Parse(digits) * Power(Of(10), Of(exponent));
        return (digits, exponent, !(IsExact && shown.IsExact && (this - shown).IsZero));
    }

    /// <param name="isZero">Whether nothing at all is the right answer, rather than what a double ran out at.</param>
    private static Number Rough(double value, bool isZero = true)
    {
        if (double.IsNaN(value)) throw new NoAnswerException("That has no real answer");
        if (double.IsInfinity(value)) throw new NoAnswerException("That is too large to work out");
        if (value == 0 && !isZero) throw new NoAnswerException("That is too small to work out");
        return new Number(value);
    }

    /// <summary>
    /// Both halves can be too big for a double while what they come to is not, so both
    /// lose the same number of bits first.
    /// </summary>
    private static double Divide(BigInteger top, BigInteger bottom)
    {
        var spare = Math.Min(top.GetBitLength(), bottom.GetBitLength()) - 128;
        if (spare > 0)
        {
            top >>= (int)spare;
            bottom >>= (int)spare;
        }

        return (double)top / (double)bottom;
    }
}
