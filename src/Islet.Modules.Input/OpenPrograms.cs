// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Diagnostics;

namespace Islet.Modules.Input;

/// <summary>A program somebody has a window of. <paramref name="Name"/> is what the list holds.</summary>
internal sealed record OpenProgram(string Name, string Label);

/// <summary>What is open, for the button beside the list of programs to leave alone.</summary>
internal static class OpenPrograms
{
    /// <summary>Longer than this and a window title pushes the menu across the screen.</summary>
    internal const int LongestTitle = 48;

    /// <summary>
    /// Every program with a window of its own, once each, in order. Islet itself is
    /// left out: it is the one program these features have to go on working in, or
    /// there would be no page left to scroll to take it off the list again.
    /// </summary>
    internal static IReadOnlyList<OpenProgram> Now()
    {
        var found = new List<(string, string)>();

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id == Environment.ProcessId || process.MainWindowHandle == IntPtr.Zero) continue;
                    found.Add((process.ProcessName, process.MainWindowTitle));
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                {
                    // It closed while it was being asked. It is not open, then.
                }
            }
        }

        return Listed(found);
    }

    /// <summary>The menu for a set of programs and their window titles. Pure, for the checks.</summary>
    internal static IReadOnlyList<OpenProgram> Listed(IEnumerable<(string Name, string Title)> windows) =>
        [.. windows
            .Where(w => w.Name.Length > 0 && w.Title.Length > 0)
            .GroupBy(w => w.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new OpenProgram(g.First().Name, $"{g.First().Name}  \u2014  {Short(g.First().Title)}"))
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>The list with one more name on a line of its own, and what was typed kept as it was.</summary>
    internal static string AddTo(string? text, string name)
    {
        if (ScrollExclusions.Parse(text).Contains(name)) return text ?? "";

        var kept = (text ?? "").TrimEnd();
        return kept.Length == 0 ? name : kept + Environment.NewLine + name;
    }

    private static string Short(string title) =>
        title.Length <= LongestTitle ? title : title[..(LongestTitle - 1)].TrimEnd() + "\u2026";
}
