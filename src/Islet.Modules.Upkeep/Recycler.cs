// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Upkeep;

/// <summary>What the Recycle Bin currently holds.</summary>
internal readonly record struct RecycleBinState(long Bytes, long Items, bool Known);

/// <summary>
/// Moving things to the Recycle Bin, and emptying it.
///
/// Recycling rather than deleting is the default everywhere it is honest to do so.
/// It is not honest everywhere: putting five gigabytes of temporary files in the
/// Recycle Bin frees nothing, and a cleanup page that then reports five gigabytes
/// freed is lying. So the catalogue says per category which of the two it is, and
/// the only categories that delete outright are the ones where the Recycle Bin
/// would just be a different folder on the same disk.
/// </summary>
internal static class Recycler
{
    /// <summary>
    /// Sends a batch of paths to the Recycle Bin in one shell call. Returns false if
    /// the shell refused the whole operation or the person cancelled the warning
    /// about something too big to recycle.
    ///
    /// One call for the batch rather than one per item: it is much faster, and if
    /// something cannot be recycled the person is asked once instead of ninety times.
    /// </summary>
    internal static bool SendToRecycleBin(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0) return true;

        // SHFileOperation wants the paths as one block of text, each terminated by a
        // null, and the block terminated by another. StringToHGlobalUni appends the
        // last one itself, so the string ends with a single explicit null.
        var block = string.Join('\0', paths) + '\0';

        var from = nint.Zero;
        try
        {
            from = Marshal.StringToHGlobalUni(block);

            var operation = new NativeMethods.SHFILEOPSTRUCT
            {
                hwnd = nint.Zero,
                wFunc = NativeMethods.FO_DELETE,
                pFrom = from,
                pTo = nint.Zero,
                fFlags = NativeMethods.FOF_ALLOWUNDO
                       | NativeMethods.FOF_NOCONFIRMATION
                       | NativeMethods.FOF_NOCONFIRMMKDIR
                       | NativeMethods.FOF_NOERRORUI
                       | NativeMethods.FOF_SILENT
                       | NativeMethods.FOF_NO_CONNECTED_ELEMENTS
                       | NativeMethods.FOF_WANTNUKEWARNING,
            };

            var result = NativeMethods.SHFileOperation(ref operation);

            if (result != 0)
            {
                Log.Write($"upkeep: the shell refused a recycle batch of {paths.Count}, code 0x{result:X}");
                return false;
            }

            if (operation.fAnyOperationsAborted != 0)
            {
                Log.Write("upkeep: a recycle batch was stopped part-way");
                return false;
            }

            return true;
        }
        finally
        {
            if (from != nint.Zero) Marshal.FreeHGlobal(from);
        }
    }

    /// <summary>
    /// What the Recycle Bin holds across every drive. <c>Known</c> is false when the
    /// shell would not say, in which case the page shows nothing rather than a zero
    /// that looks like an answer.
    /// </summary>
    internal static RecycleBinState Query()
    {
        var info = new NativeMethods.SHQUERYRBINFO
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.SHQUERYRBINFO>(),
        };

        // A null root asks about every drive at once. S_OK or nothing: there is no
        // partial answer to salvage, so a failure reports Known = false.
        var result = NativeMethods.SHQueryRecycleBin(null, ref info);
        if (result != 0) return new RecycleBinState(0, 0, Known: false);

        return new RecycleBinState(info.i64Size, info.i64NumItems, Known: true);
    }

    /// <summary>
    /// Empties the Recycle Bin on every drive. There is no undo; the page says so
    /// before the button is pressed and the button says so on its face.
    /// </summary>
    internal static bool Empty()
    {
        var flags = NativeMethods.SHERB_NOCONFIRMATION
                  | NativeMethods.SHERB_NOPROGRESSUI
                  | NativeMethods.SHERB_NOSOUND;

        var result = NativeMethods.SHEmptyRecycleBin(nint.Zero, null, flags);

        // S_FALSE comes back when it was already empty, which is a success.
        if (result is 0 or 1) return true;

        Log.Write($"upkeep: emptying the Recycle Bin returned 0x{result:X}");
        return false;
    }

    /// <summary>
    /// Deletes one entry, quietly skipping it if something has it open.
    ///
    /// A file in use is not retried, not force-unlocked, and not reported as an
    /// error. It is somebody's open document or a running program's log, and the
    /// right response to that is to leave it alone and say how many were left.
    /// </summary>
    internal static bool DeleteOutright(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                // Clear the read-only bit on the folder only. Walking the tree to
                // clear it on everything inside would be a cleaner deciding it knows
                // better than the person who set it.
                var info = new DirectoryInfo(path);
                if ((info.Attributes & FileAttributes.ReadOnly) != 0)
                {
                    info.Attributes &= ~FileAttributes.ReadOnly;
                }

                Directory.Delete(path, recursive: true);
                return true;
            }

            if (File.Exists(path))
            {
                File.Delete(path);
                return true;
            }

            // Already gone. Nothing to do and nothing to report.
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        catch (System.Security.SecurityException) { return false; }
    }
}
