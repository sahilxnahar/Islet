// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Buffers.Binary;

namespace Islet.Modules.Startup;

/// <summary>
/// The twelve bytes Windows keeps for each startup entry somebody has switched.
///
/// Explorer, Task Manager and the Settings app all read the same record, under
/// <c>...\Explorer\StartupApproved</c>: four bytes of state, then the time it was
/// switched off as a FILETIME, or zeros. The format is not documented. What is
/// written here was compared with what the Settings app itself writes for the same
/// switch; the README has the bytes.
///
/// Only the lowest bit means on or off. The rest are kept as they were found: this
/// laptop has 04 on Windows Security's entry, which does start, and a reader that
/// only knew 02 and 03 would have called it neither.
/// </summary>
internal static class ApprovalRecord
{
    internal const int Length = 12;

    private const uint OffBit = 1;
    private const uint UsualOn = 2;

    /// <summary>No record at all means on: that is an entry nobody has ever switched.</summary>
    internal static bool IsOn(byte[]? record) =>
        record is null || record.Length == 0 || (record[0] & OffBit) == 0;

    /// <summary>When it was switched off, if the record says.</summary>
    internal static DateTime? SwitchedOffAt(byte[]? record)
    {
        if (record is null || record.Length < Length || IsOn(record)) return null;

        var stamp = BinaryPrimitives.ReadInt64LittleEndian(record.AsSpan(4, 8));
        if (stamp <= 0 || stamp > DateTime.MaxValue.ToFileTimeUtc()) return null;

        return DateTime.FromFileTimeUtc(stamp);
    }

    /// <summary>The record to write, given the one that is there now, if any.</summary>
    internal static byte[] Switched(byte[]? current, bool on, DateTime utcNow)
    {
        var state = current is { Length: >= 4 }
            ? BinaryPrimitives.ReadUInt32LittleEndian(current)
            : UsualOn;

        state = on ? state & ~OffBit : state | OffBit;
        if (state == 0) state = UsualOn;

        var record = new byte[Length];
        BinaryPrimitives.WriteUInt32LittleEndian(record, state);
        if (!on) BinaryPrimitives.WriteInt64LittleEndian(record.AsSpan(4, 8), utcNow.ToFileTimeUtc());

        return record;
    }
}
