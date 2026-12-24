// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using Islet.Core;

namespace Islet.Modules.Palette;

/// <summary>
/// The TCP table, read once for a burst of typing rather than once a letter.
///
/// Reading it means asking Windows the name of every process that holds a port,
/// which took 93 ms on the laptop this was written on. Two seconds is short enough
/// that a server started while looking at the list turns up at the next key.
/// </summary>
internal sealed class PortReadings(Func<IReadOnlyList<ListeningPort>>? source = null)
{
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(2);

    private readonly Func<IReadOnlyList<ListeningPort>> _source = source ?? Ports.Listening;
    private IReadOnlyList<ListeningPort>? _last;
    private long _readAt;

    public IReadOnlyList<ListeningPort> Read()
    {
        if (_last is not null && Stopwatch.GetElapsedTime(_readAt) < Fresh) return _last;

        _last = _source();
        _readAt = Stopwatch.GetTimestamp();
        return _last;
    }

    public void Forget() => _last = null;
}
