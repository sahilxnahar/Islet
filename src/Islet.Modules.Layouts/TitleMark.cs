// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Security.Cryptography;
using System.Text;

namespace Islet.Modules.Layouts;

/// <summary>
/// The only trace of a window title that is ever written down.
///
/// Two File Explorer windows are the same program, the same class and often the same
/// size. Once Explorer has been closed and opened again, the title is the only thing
/// left that says which folder belongs on the left. But a title is also a document
/// name, a web page or the person being written to, so it is not stored.
///
/// What is stored is sixteen bits of an HMAC of it. Nothing can be read back out of
/// that: one in 65,536 of all possible titles gives the same number. It is not proof
/// against somebody who has the file AND already suspects one particular title; they
/// could check their guess and be wrong once in 65,536 times. Sixteen bits rather than
/// the whole hash is what keeps a list of likely titles from being checked with
/// certainty, and it is ample for telling a handful of windows apart.
/// </summary>
internal static class TitleMark
{
    internal const int None = -1;

    internal static string NewSalt() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    internal static int Of(string? title, string? salt)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrEmpty(salt)) return None;

        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(salt), Encoding.UTF8.GetBytes(title.Trim()));
        return (hash[0] << 8) | hash[1];
    }
}
