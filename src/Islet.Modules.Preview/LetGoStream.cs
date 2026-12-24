// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.InteropServices;
using ComTypes = System.Runtime.InteropServices.ComTypes;

namespace Islet.Modules.Preview;

/// <summary>
/// A file that is never kept open.
///
/// Each time more of it is wanted it is opened, a piece is read, and it is closed again. So while
/// somebody looks at page three of a document or plays a film, the file can be renamed, moved,
/// deleted or saved over, its folder can be renamed, and the USB stick it is on can be taken out.
/// Allowing others to delete the file while holding it open is not enough for the last two.
///
/// It is told to stop through the token, which is the only way into a picture or a page
/// that Windows is in the middle of decoding: the next piece it asks for never comes.
/// </summary>
internal sealed class LetGoStream : Stream
{
    internal const int Piece = 256 * 1024;
    private const int Kept = 4;

    private readonly string _path;
    private readonly CancellationToken _stop;
    private readonly Lock _gate = new();
    private readonly List<(long At, byte[] Bytes)> _pieces = [];
    private readonly DateTime _written;
    private long _position;
    private bool _disposed;

    internal LetGoStream(string path, CancellationToken stop)
    {
        _path = Disk.Exact(path);
        _stop = stop;
        using var file = Disk.OpenToRead(_path);
        Length = RandomAccess.GetLength(file);
        _written = File.GetLastWriteTimeUtc(file);
    }

    /// <summary>How often the file was opened, for the checks.</summary>
    internal int Opened { get; private set; } = 1;

    public override long Length { get; }

    public override bool CanRead => true;

    public override bool CanSeek => true;

    public override bool CanWrite => false;

    public override long Position { get => _position; set => _position = Math.Max(0, value); }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        lock (_gate)
        {
            _stop.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(_disposed, this);

            var read = 0;
            while (read < buffer.Length && _position < Length)
            {
                var start = _position / Piece * Piece;
                var piece = PieceAt(start).AsSpan((int)(_position - start));
                if (piece.IsEmpty) break;

                var take = Math.Min(piece.Length, buffer.Length - read);
                piece[..take].CopyTo(buffer[read..]);
                read += take;
                _position += take;
            }

            return read;
        }
    }

    private byte[] PieceAt(long start)
    {
        var at = _pieces.FindIndex(p => p.At == start);
        if (at >= 0)
        {
            var found = _pieces[at];
            _pieces.RemoveAt(at);
            _pieces.Add(found);
            return found.Bytes;
        }

        _stop.ThrowIfCancellationRequested();
        using var file = Disk.OpenToRead(_path);
        Opened++;

        // Something was saved over it meanwhile. Half of one file and half of another is worse than an end.
        if (RandomAccess.GetLength(file) != Length || File.GetLastWriteTimeUtc(file) != _written) throw new IOException("The file has changed.");

        var bytes = new byte[(int)Math.Min(Piece, Length - start)];
        var got = 0;
        while (got < bytes.Length && RandomAccess.Read(file, bytes.AsSpan(got), start + got) is var n and > 0) got += n;
        if (got < bytes.Length) throw new EndOfStreamException();

        if (_pieces.Count == Kept) _pieces.RemoveAt(0);
        _pieces.Add((start, bytes));
        return bytes;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        lock (_gate)
        {
            return Position = offset + origin switch { SeekOrigin.Current => _position, SeekOrigin.End => Length, _ => 0 };
        }
    }

    protected override void Dispose(bool disposing)
    {
        _disposed = true;
        _pieces.Clear();
        base.Dispose(disposing);
    }

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>The same, in the shape Windows' own film player reads from.</summary>
internal sealed class ComStream(Stream inner) : ComTypes.IStream
{
    private readonly Lock _gate = new();

    public void Read(byte[] buffer, int count, IntPtr read)
    {
        int got;
        lock (_gate) got = inner.ReadAtLeast(buffer.AsSpan(0, count), count, throwOnEndOfStream: false);
        if (read != IntPtr.Zero) Marshal.WriteInt32(read, got);
    }

    public void Seek(long move, int origin, IntPtr position)
    {
        lock (_gate)
        {
            var at = inner.Seek(move, (SeekOrigin)origin);
            if (position != IntPtr.Zero) Marshal.WriteInt64(position, at);
        }
    }

    public void Stat(out ComTypes.STATSTG stat, int flags) => stat = new ComTypes.STATSTG { type = 2, cbSize = inner.Length };

    public void Clone(out ComTypes.IStream copy) => throw new NotSupportedException();

    public void Commit(int flags)
    {
    }

    public void CopyTo(ComTypes.IStream to, long count, IntPtr read, IntPtr written) => throw new NotSupportedException();

    public void LockRegion(long offset, long count, int kind) => throw new NotSupportedException();

    public void Revert()
    {
    }

    public void SetSize(long size) => throw new NotSupportedException();

    public void UnlockRegion(long offset, long count, int kind) => throw new NotSupportedException();

    public void Write(byte[] buffer, int count, IntPtr written) => throw new NotSupportedException();
}
