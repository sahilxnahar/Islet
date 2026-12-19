// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Islet.FanProbe;

/// <summary>
/// The pipe name, worked out the same way on both sides.
///
/// This is duplicated in Islet.Core rather than shared, because the helper must
/// not reference the main app's assemblies — it is the elevated process, and its
/// dependency list should stay as short as a person can read in one go. Twelve
/// lines copied is a better trade than a shared library in an administrator
/// process. If you change this, change the copy in Islet.Core/Sensors.cs too.
/// </summary>
internal static class PipeNaming
{
    internal static string For(string userName)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(userName));
        var suffix = string.Concat(digest[..4].Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));
        return "Islet.Sensors." + suffix;
    }
}
