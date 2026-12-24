// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using Islet.Core;

namespace Islet.Modules.Capture;

/// <summary>Puts things on the clipboard, and says whether they got there.</summary>
internal static class ClipboardCopy
{
    /// <summary>Where it goes. Replaced by the checks and the harness, which have no business on anybody's clipboard.</summary>
    internal static Action<DataObject> Place { get; set; } = data => Clipboard.SetDataObject(data, copy: true);

    internal static bool Put(string text)
    {
        var data = new DataObject();
        data.SetText(text);
        return Put(data);
    }

    internal static bool Put(BitmapSource picture)
    {
        var data = new DataObject();
        data.SetImage(picture);
        return Put(data);
    }

    private static bool Put(DataObject data)
    {
        try
        {
            Place(data);
            return true;
        }
        catch (ExternalException ex)
        {
            // The type and nothing else. What was being copied is nobody's business.
            Log.Write($"capture: the clipboard was busy ({ex.GetType().Name})");
            return false;
        }
    }
}
