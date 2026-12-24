// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Buffers.Binary;

namespace Islet.Dictation.Worker;

/// <summary>What one message between Islet and the speech process is.</summary>
internal enum Kind : byte
{
    /// <summary>To the process: a new dictation. The language it is in, or nothing to work it out.</summary>
    Begin = (byte)'B',

    /// <summary>To the process: sound, 16-bit, one channel, 16 kHz.</summary>
    Sound = (byte)'S',

    /// <summary>To the process: that was all of it.</summary>
    End = (byte)'E',

    /// <summary>From the process: the model is loaded.</summary>
    Ready = (byte)'R',

    /// <summary>From the process: everything that was said.</summary>
    Text = (byte)'T',

    /// <summary>From the process: a word from <see cref="Faults"/>. Never what was said.</summary>
    Fault = (byte)'F',
}

/// <summary>Why the speech process could not do it.</summary>
internal static class Faults
{
    /// <summary>The engine's files are missing or are not the ones that were downloaded.</summary>
    internal const string Files = "files";

    /// <summary>Microsoft's Visual C++ runtime is not on this computer.</summary>
    internal const string Runtime = "runtime";

    internal const string Model = "model";

    internal const string Memory = "memory";

    internal const string Engine = "engine";
}

/// <summary>
/// Messages over the process's own input and output, which nothing else can listen to and
/// which close by themselves when either end is gone.
/// </summary>
internal static class Frames
{
    internal const int SampleRate = 16000;

    /// <summary>More than any dictation. A longer one means that the pipe holds something else.</summary>
    internal const int Longest = 32 * 1024 * 1024;

    internal static void Write(Stream to, Kind kind, ReadOnlySpan<byte> body = default)
    {
        Span<byte> head = stackalloc byte[5];
        head[0] = (byte)kind;
        BinaryPrimitives.WriteInt32LittleEndian(head[1..], body.Length);
        to.Write(head);
        to.Write(body);
        to.Flush();
    }

    /// <summary>Null when the other end has closed.</summary>
    /// <exception cref="InvalidDataException">What came is not a message.</exception>
    internal static (Kind Kind, byte[] Body)? Read(Stream from)
    {
        Span<byte> head = stackalloc byte[5];
        var got = from.ReadAtLeast(head, 5, throwOnEndOfStream: false);
        if (got < 5) return null;

        var kind = (Kind)head[0];
        var length = BinaryPrimitives.ReadInt32LittleEndian(head[1..]);
        if (!Enum.IsDefined(kind) || length is < 0 or > Longest) throw new InvalidDataException();

        var body = new byte[length];
        return from.ReadAtLeast(body, length, throwOnEndOfStream: false) < length ? null : (kind, body);
    }
}
