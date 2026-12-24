// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;

namespace Islet.Modules.Capture;

/// <summary>
/// Hands back the memory a picture took. One screen is eight megabytes and reading its text
/// makes several copies three times the size. The runtime collects when it next needs room,
/// and an application that then sits idle never does: three readings left four hundred
/// megabytes behind. So it is asked, once, when a capture is over.
/// </summary>
internal static class Tidy
{
    internal static void Soon() =>
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, static () => Task.Run(Now));

    internal static void Now()
    {
        // Twice, because a bitmap's own memory goes when it is finalised, after the first.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }
}
