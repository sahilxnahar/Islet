// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Islet.Core;

namespace Islet.Modules.Palette.Answers;

/// <summary>Puts an answer on the clipboard, and says whether it got there.</summary>
internal static class AnswerClipboard
{
    /// <summary>Where it goes. Replaced by the checks, which have no business on anybody's clipboard.</summary>
    internal static Action<DataObject> Place { get; set; } = data => System.Windows.Clipboard.SetDataObject(data, copy: true);

    public static bool Put(string text, bool isSecret)
    {
        try
        {
            Place(Wrapped(text, isSecret));
            return true;
        }
        catch (ExternalException ex)
        {
            // The type and nothing else: this may have had a password in its hands.
            Log.Write($"Palette: could not copy an answer ({ex.GetType().Name})");
            return false;
        }
    }

    internal static DataObject Wrapped(string text, bool isSecret)
    {
        var data = new DataObject();
        data.SetText(text);
        if (!isSecret) return data;

        // The four ways there are of asking to be left out: of everything, of Windows'
        // own history, of its copy in the cloud, and of Ditto and its like. Islet's
        // history goes by the first two, and text replacement sets the same four.
        foreach (var name in (string[])
                 [
                     "ExcludeClipboardContentFromMonitorProcessing", "CanIncludeInClipboardHistory",
                     "CanUploadToCloudClipboard", "Clipboard Viewer Ignore",
                 ])
        {
            data.SetData(name, new MemoryStream(BitConverter.GetBytes(0)));
        }

        return data;
    }
}
