// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Interop;
using Islet.Core;

namespace Islet.Modules.Capture.Recording;

/// <summary>Keeps a window of Islet's own out of recordings and screenshots. It is on the screen as usual.</summary>
internal static class LeftOut
{
    internal static void Of(Window window) => window.SourceInitialized += (_, _) =>
    {
        // Windows 10 before version 2004 does not have it. The bar is in the picture there.
        if (!NativeMethods.SetWindowDisplayAffinity(new WindowInteropHelper(window).Handle, NativeMethods.AffinityLeftOut))
            Log.Write("capture: this Windows cannot leave a window out of a recording");
    };
}
