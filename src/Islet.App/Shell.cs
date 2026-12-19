// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using Islet.Core;

namespace Islet.App;

/// <summary>Opening folders and links, without repeating the ceremony each time.</summary>
internal static class Shell
{
    public static void Open(string target)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(target)) return;

            System.IO.Directory.CreateDirectory(Log.Directory);

            using var _ = Process.Start(new ProcessStartInfo
            {
                FileName = target,

                // Without this the shell is bypassed and only an executable would
                // start: a folder path or an https link would simply fail.
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            Log.Write($"Could not open '{target}': {ex.Message}");
        }
    }
}
