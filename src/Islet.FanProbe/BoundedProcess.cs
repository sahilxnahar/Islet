// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;

namespace Islet.FanProbe;

/// <summary>
/// Runs another program and gives up on it after a fixed time.
///
/// The order is the whole point. Reading the output to its end first and waiting
/// for the exit afterwards looks bounded and is not: a program that hangs with its
/// output still open never lets the read finish, so the timeout is never reached.
/// Both streams are therefore read in the background while this waits, and both are
/// read, because a program that fills an unread error pipe stops as well.
/// </summary>
internal static class BoundedProcess
{
    internal static string? Run(string exe, string arguments, TimeSpan limit, out string? error)
    {
        var name = Path.GetFileNameWithoutExtension(exe);

        try
        {
            using var process = Process.Start(new ProcessStartInfo(exe, arguments)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });

            if (process is null)
            {
                error = $"{name} did not start";
                return null;
            }

            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();

            // The second wait covers a child of the program that outlives it and
            // still holds the pipe open.
            if (!process.WaitForExit(limit) || !Task.WaitAll([output, errors], limit))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception ex) when (ex is InvalidOperationException
                                              or System.ComponentModel.Win32Exception
                                              or AggregateException)
                {
                    // Already gone, or not ours to end. Either way we stop waiting.
                }

                error = $"{name} did not answer within {limit.TotalSeconds:0.#} seconds";
                return null;
            }

            error = process.ExitCode == 0 ? null : $"{name} exited with {process.ExitCode}";
            return process.ExitCode == 0 ? output.Result : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception
                                      or InvalidOperationException
                                      or IOException
                                      or AggregateException)
        {
            error = ex.Message;
            return null;
        }
    }
}