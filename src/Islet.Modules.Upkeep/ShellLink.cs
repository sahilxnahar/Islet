// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text;

namespace Islet.Modules.Upkeep;

/// <summary>
/// Reading where a <c>.lnk</c> points, by reading the file.
///
/// The usual way to do this is to ask the shell through COM, which means
/// <c>IShellLink</c>, an apartment, and a dependency on the shell being willing to
/// talk to a desktop app about a file that may no longer resolve. The format is
/// published (MS-SHLLINK) and the one field this module needs — the local path the
/// shortcut was made against — sits at a fixed place behind two offsets. So it is
/// read directly, from bytes, with no COM and no resolution: a shortcut to a
/// program that has just been uninstalled is precisely the case where asking the
/// shell to resolve it is the wrong idea, because the shell will go looking for a
/// replacement and may well find one.
///
/// Null for anything it does not completely understand. A shortcut whose target
/// cannot be read is a shortcut this module will not claim belongs to anybody.
/// </summary>
internal static class ShellLink
{
    private static readonly byte[] LinkClsid =
    [
        0x01, 0x14, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46,
    ];

    /// <summary>
    /// The path a shortcut was made against, or null.
    ///
    /// This is the path as it was written, not where it leads now: no link is
    /// followed, no working directory is applied, and a missing target is a
    /// perfectly good answer — it is the answer that says the program is gone.
    /// </summary>
    internal static string? TargetOf(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        byte[] bytes;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return null;

            // A shortcut is a few kilobytes. Anything enormous with a .lnk on the
            // end is not one, and is not read into memory to find out.
            if (info.Length is < 76 or > 1024 * 1024) return null;

            bytes = File.ReadAllBytes(path);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (System.Security.SecurityException) { return null; }

        if (bytes.Length < 76) return null;
        if (ReadUInt32(bytes, 0) != 0x4C) return null;

        for (var i = 0; i < LinkClsid.Length; i++)
        {
            if (bytes[4 + i] != LinkClsid[i]) return null;
        }

        var flags = ReadUInt32(bytes, 20);
        var hasIdList = (flags & 0x1) != 0;
        var hasLinkInfo = (flags & 0x2) != 0;

        if (!hasLinkInfo) return null;

        var offset = 76L;

        if (hasIdList)
        {
            if (offset + 2 > bytes.Length) return null;

            var idListSize = ReadUInt16(bytes, (int)offset);
            offset += 2 + idListSize;
        }

        if (offset + 24 > bytes.Length) return null;

        var linkInfoStart = (int)offset;
        var headerSize = ReadUInt32(bytes, linkInfoStart + 4);
        var linkInfoFlags = ReadUInt32(bytes, linkInfoStart + 8);

        // Bit 0: there is a volume id and a local base path. Without it the target
        // is on a network share, which this module has nothing to say about.
        if ((linkInfoFlags & 0x1) == 0) return null;

        // A header of 0x24 or more carries the Unicode copies of the offsets, which
        // are the ones to use: the ANSI copy is in the machine's code page and
        // mangles any target path with a character outside it.
        if (headerSize >= 0x24)
        {
            var unicodeBase = ReadUInt32(bytes, linkInfoStart + 28);
            var unicodeSuffix = ReadUInt32(bytes, linkInfoStart + 32);

            var basePath = ReadUnicodeZ(bytes, linkInfoStart + (int)unicodeBase);
            var suffix = ReadUnicodeZ(bytes, linkInfoStart + (int)unicodeSuffix);

            return Join(basePath, suffix);
        }

        var ansiBase = ReadUInt32(bytes, linkInfoStart + 16);
        var ansiSuffix = ReadUInt32(bytes, linkInfoStart + 24);

        return Join(
            ReadAnsiZ(bytes, linkInfoStart + (int)ansiBase),
            ReadAnsiZ(bytes, linkInfoStart + (int)ansiSuffix));
    }

    private static string? Join(string? basePath, string? suffix)
    {
        if (string.IsNullOrWhiteSpace(basePath)) return null;

        return string.IsNullOrEmpty(suffix) ? basePath : basePath + suffix;
    }

    private static uint ReadUInt32(byte[] bytes, int at) =>
        at < 0 || at + 4 > bytes.Length
            ? 0
            : (uint)(bytes[at] | (bytes[at + 1] << 8) | (bytes[at + 2] << 16) | (bytes[at + 3] << 24));

    private static ushort ReadUInt16(byte[] bytes, int at) =>
        at < 0 || at + 2 > bytes.Length ? (ushort)0 : (ushort)(bytes[at] | (bytes[at + 1] << 8));

    private static string? ReadAnsiZ(byte[] bytes, int at)
    {
        if (at <= 0 || at >= bytes.Length) return null;

        var end = at;
        while (end < bytes.Length && bytes[end] != 0) end++;

        return end == at ? null : Encoding.Default.GetString(bytes, at, end - at);
    }

    private static string? ReadUnicodeZ(byte[] bytes, int at)
    {
        if (at <= 0 || at + 1 >= bytes.Length) return null;

        var end = at;
        while (end + 1 < bytes.Length && (bytes[end] != 0 || bytes[end + 1] != 0)) end += 2;

        return end == at ? null : Encoding.Unicode.GetString(bytes, at, end - at);
    }
}
