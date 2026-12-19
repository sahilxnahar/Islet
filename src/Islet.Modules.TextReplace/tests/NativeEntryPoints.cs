// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Modules.TextReplace.Tests;

/// <summary>
/// Resolves every P/Invoke the module declares, without calling any of them.
///
/// This check exists because of a real bug. LibraryImport generates its import
/// with ExactSpelling, so it never tries the "W" suffix that DllImport with
/// CharSet.Auto used to add — and "MapVirtualKeyEx" is not an export, only
/// "MapVirtualKeyExW" is. Nothing caught it until a keystroke went through the
/// hook and threw EntryPointNotFoundException, at which point every expansion
/// silently stopped working. Prelinking turns that into a check that runs in a
/// second with no keyboard involved.
/// </summary>
internal static class NativeEntryPoints
{
    /// <summary>
    /// Forces every DllImport on the module's native surface to bind, and returns
    /// the ones that could not. The generator compiles each LibraryImport into a
    /// local function carrying a real DllImport attribute, so PrelinkAll reaches
    /// them along with the hand-written ones.
    /// </summary>
    internal static List<string> Unresolved()
    {
        var failures = new List<string>();

        foreach (var type in new[] { typeof(NativeMethods) })
        {
            foreach (var method in type.GetMethods(
                         System.Reflection.BindingFlags.Static
                         | System.Reflection.BindingFlags.Public
                         | System.Reflection.BindingFlags.NonPublic
                         | System.Reflection.BindingFlags.DeclaredOnly))
            {
                if ((method.Attributes & System.Reflection.MethodAttributes.PinvokeImpl) == 0) continue;

                try
                {
                    Marshal.Prelink(method);
                }
                catch (EntryPointNotFoundException ex)
                {
                    failures.Add($"{method.Name}: {ex.Message}");
                }
                catch (DllNotFoundException ex)
                {
                    failures.Add($"{method.Name}: {ex.Message}");
                }
            }
        }

        return failures;
    }
}
