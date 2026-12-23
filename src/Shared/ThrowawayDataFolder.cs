// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace Islet.Testing;

/// <summary>
/// Gives a checks program a data folder of its own, before any of its code runs.
///
/// Compiled into every *.Tests and *.Harness project by Directory.Build.targets, so
/// that it cannot be forgotten. The checks used to share %APPDATA%\Islet with the
/// copy of Islet the person running them was using.
/// </summary>
internal static class ThrowawayDataFolder
{
    [ModuleInitializer]
    internal static void Use()
    {
        var folder = Path.Combine(Path.GetTempPath(), "islet-checks", Guid.NewGuid().ToString("N"));
        AppContext.SetData("Islet.DataDirectory", folder);

        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Something still has a file open. It is under TEMP; let it go.
            }
        };
    }
}