// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Security.Cryptography;

namespace Islet.Modules.Palette.Answers;

/// <summary>
/// Something random: a password, or a UUID. Both from the cryptographic source.
///
/// The password is never on the screen, because a palette is opened in meetings, and is
/// not made until Enter is pressed. All that is known before that is how long it will be.
/// </summary>
internal static class Generators
{
    private const int UsualLength = 20;
    private const int Shortest = 8;
    private const int Longest = 128;

    // Without the ones that pass for each other: I and l and 1, O and o and 0.
    private const string Capitals = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const string Small = "abcdefghijkmnpqrstuvwxyz";
    private const string Digits = "23456789";
    private const string Marks = "!#$%&*+-=?@_";

    /// <param name="text">Lower case, trimmed, with single spaces.</param>
    public static Answer? For(string text)
    {
        foreach (var opening in (string[])["generate ", "make ", "new ", "a ", "random ", "strong "])
        {
            if (text.StartsWith(opening, StringComparison.Ordinal)) text = text[opening.Length..];
        }

        if (text is "uuid" or "guid")
        {
            var made = Uuid().ToString();
            return new Answer(made, "A random UUID, version 4", made) { Glyph = "\uE8EC" };
        }

        if (Length(text) is not { } length) return null;

        const string About = "Letters, digits and marks. Not shown, and kept out of clipboard history";
        return length is < Shortest or > Longest
            ? Answer.None($"A password can have {Shortest} to {Longest} characters", "Type password 24, say, for one that long")
            : new Answer($"Copy a random password, {length} characters", About, null)
            {
                Glyph = "\uE8D7",
                Secret = () => Password(length),
            };
    }

    /// <summary>"password", "password 24" and "24 character password".</summary>
    private static int? Length(string text)
    {
        if (text == "password") return UsualLength;

        var words = text.Split(' ');
        var figure = words switch
        {
            ["password", var last] => last,
            [var first, "character" or "characters" or "char", "password"] => first,
            _ => null,
        };

        if (figure is null || figure.Length == 0 || !figure.All(char.IsAsciiDigit)) return null;
        return figure.Length > 4 ? int.MaxValue : int.Parse(figure, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// One with none of some kind is thrown away and made again, rather than mended:
    /// putting a digit in afterwards would make some passwords likelier than others.
    /// </summary>
    internal static string Password(int length)
    {
        while (true)
        {
            var made = RandomNumberGenerator.GetString(Capitals + Small + Digits + Marks, length);
            if (((string[])[Capitals, Small, Digits, Marks]).All(kind => made.Any(kind.Contains)))
            {
                return made;
            }
        }
    }

    /// <summary>
    /// Not Guid.NewGuid, whose documentation promises only that it is unlikely to repeat.
    /// </summary>
    internal static Guid Uuid()
    {
        Span<byte> bytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(bytes);

        // The version and the variant, which is where RFC 9562 has them.
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x40);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }
}
