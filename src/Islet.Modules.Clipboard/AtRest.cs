// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.IO;
using System.Security.Cryptography;

namespace Islet.Modules.Clipboard;

/// <summary>
/// How the history is kept on disk: encrypted by Windows for this account (DPAPI),
/// so that a backup, a synced folder, another account or a disk pulled out of the
/// laptop does not hand over everything somebody copied.
///
/// It does not protect against a program running as the same person. Nothing stored
/// by an ordinary app can: that program could ask Windows to decrypt it too.
/// </summary>
internal static class AtRest
{
    /// <summary>In front of everything written here, so an older plain file is recognisable.</summary>
    private static ReadOnlySpan<byte> Mark => "ISLET-DPAPI-1\n"u8;

    internal static bool IsProtected(ReadOnlySpan<byte> stored) => stored.StartsWith(Mark);

    internal static byte[] Protect(byte[] plain) =>
        [.. Mark, .. ProtectedData.Protect(plain, optionalEntropy: null, DataProtectionScope.CurrentUser)];

    /// <summary>The contents, whichever way they were stored.</summary>
    internal static byte[] Open(byte[] stored) =>
        IsProtected(stored)
            ? ProtectedData.Unprotect(stored[Mark.Length..], optionalEntropy: null, DataProtectionScope.CurrentUser)
            : stored;

    internal static MemoryStream OpenFile(string path) => new(Open(File.ReadAllBytes(path)), writable: false);

    /// <summary>Beside the target and then moved over it, so a crash cannot leave half a file.</summary>
    internal static void WriteFile(string path, byte[] plain)
    {
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, Protect(plain));
        File.Move(temp, path, overwrite: true);
    }
}