// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Buffers.Binary;
using System.IO;
using System.IO.Enumeration;
using System.Runtime.InteropServices;
using System.Text;

namespace Islet.Modules.Files;

/// <summary>RM_APP_TYPE.</summary>
internal enum ProgramKind { Unknown = 0, Window = 1, OtherWindow = 2, Service = 3, Explorer = 4, Console = 5, Critical = 1000 }

/// <param name="Started">With the number, says which process: Windows uses a number again once it is free.</param>
internal sealed record HoldingProgram(int Id, long Started, string Name, ProgramKind Kind, IReadOnlyList<string> Files);

/// <param name="Programs">Who has it open.</param>
/// <param name="HeldByUnknown">Something has it open and Windows named nobody.</param>
/// <param name="CouldNotTell">Windows did not answer at all, as a sentence, or null.</param>
/// <param name="FilesAsked">In a folder, how many files were asked about.</param>
/// <param name="Partial">Some of a folder was not asked about.</param>
internal sealed record InUseReport(
    string Path, bool IsFolder, IReadOnlyList<HoldingProgram> Programs, bool HeldByUnknown, string? CouldNotTell, int FilesAsked, bool Partial);

/// <summary>
/// Who has a file open, from the Restart Manager: the part of Windows an installer asks
/// before it replaces files. It needs no administrator, and answers for programs that
/// have the file open or are running from it.
///
/// It answers about files only. Of a folder it can say who has the files inside open, not
/// who is sitting in the folder itself, so that is found by trying the door instead.
/// </summary>
internal static class RestartManager
{
    /// <summary>RM_PROCESS_INFO: a process number and start time, two fixed strings, four numbers.</summary>
    private const int InfoSize = 12 + (256 * 2) + (64 * 2) + 16;

    /// <summary>A folder with more than this gets an answer about the first ones, and is told so.</summary>
    internal const int MostFiles = 20_000;

    private const int BatchSize = 500;

    /// <summary>Past this many busy files the list says enough.</summary>
    private const int MostHeld = 200;

    internal static InUseReport Ask(string path, CancellationToken cancel)
    {
        if (!Directory.Exists(path))
        {
            if (!Disk.Exists(path)) return new InUseReport(path, false, [], false, "It is no longer there.", 0, false);

            var (holding, error) = Query([path]);
            var programs = holding.Select(h => h with { Files = [path] }).ToList();
            return new InUseReport(path, false, programs, programs.Count == 0 && IsHeld(path) == true, Say(error), 1, false);
        }

        var (files, partial) = FilesIn(path, cancel);
        var found = new Dictionary<(int, long), (HoldingProgram Program, List<string> Files)>();
        var problem = 0;
        var held = 0;

        foreach (var batch in files.Chunk(BatchSize)) Narrow(batch);

        // Asks about many at once, and halves only where somebody answered. A folder with
        // nothing open in it takes one question for every five hundred files.
        void Narrow(string[] some)
        {
            cancel.ThrowIfCancellationRequested();
            if (held >= MostHeld) { partial = true; return; }

            var (holding, error) = Query(some);
            if (error != 0) problem = error;
            if (holding.Count == 0) return;

            if (some.Length > 1)
            {
                Narrow(some[..(some.Length / 2)]);
                Narrow(some[(some.Length / 2)..]);
                return;
            }

            held++;
            foreach (var program in holding)
            {
                var key = (program.Id, program.Started);
                if (!found.TryGetValue(key, out var known)) found[key] = known = (program, []);
                known.Files.Add(some[0]);
            }
        }

        var all = found.Values.Select(f => f.Program with { Files = f.Files }).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        return new InUseReport(path, true, all, IsHeld(path) == true, Say(problem), files.Count, partial);
    }

    private static string? Say(int error) =>
        error == 0 ? null : $"Windows did not answer (error {error}). That does not mean nothing has it open.";

    private static (List<string> Files, bool Partial) FilesIn(string folder, CancellationToken cancel)
    {
        var files = new List<string>();
        var partial = false;
        var waiting = new Stack<string>([folder]);

        while (waiting.TryPop(out var at))
        {
            try
            {
                var entries = new FileSystemEnumerable<(string Path, FileAttributes Attributes)>(at,
                    static (ref FileSystemEntry e) => (e.ToFullPath(), e.Attributes),
                    new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false });

                foreach (var (path, attributes) in entries)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (Disk.IsLink(path, attributes)) continue;
                    if ((attributes & FileAttributes.Directory) != 0) { waiting.Push(path); continue; }
                    if (files.Count >= MostFiles) return (files, true);
                    files.Add(path);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                partial = true;
            }
        }

        return (files, partial);
    }

    private static (List<HoldingProgram> Programs, int Error) Query(string[] files)
    {
        var key = new char[NativeMethods.SessionKeyLength];
        var error = NativeMethods.RmStartSession(out var session, 0, key);
        if (error != 0) return ([], error);

        try
        {
            error = NativeMethods.RmRegisterResources(session, (uint)files.Length, files, 0, IntPtr.Zero, 0, IntPtr.Zero);
            if (error != 0) return ([], error);

            uint count = 0;
            byte[]? buffer = null;

            // The list can grow between asking how long it is and asking for it.
            for (var attempt = 0; attempt < 5; attempt++)
            {
                error = NativeMethods.RmGetList(session, out var needed, ref count, buffer, out _);
                if (error == 0) return (Parse(buffer, count), 0);
                if (error != NativeMethods.ErrorMoreData) return ([], error);

                count = needed + 4;
                buffer = new byte[count * InfoSize];
            }

            return ([], error);
        }
        finally
        {
            // There are only so many sessions for everybody, installers included.
            _ = NativeMethods.RmEndSession(session);
        }
    }

    private static List<HoldingProgram> Parse(byte[]? buffer, uint count)
    {
        var programs = new List<HoldingProgram>();
        for (var i = 0; buffer is not null && i < count; i++)
        {
            var info = buffer.AsSpan(i * InfoSize, InfoSize);
            var id = BinaryPrimitives.ReadInt32LittleEndian(info);
            var name = Text(info.Slice(12, 512));

            programs.Add(new HoldingProgram(id, BinaryPrimitives.ReadInt64LittleEndian(info[4..]),
                name.Length > 0 ? name : $"Program number {id}",
                (ProgramKind)BinaryPrimitives.ReadInt32LittleEndian(info[652..]), []));
        }

        return programs;
    }

    private static string Text(ReadOnlySpan<byte> bytes)
    {
        var text = Encoding.Unicode.GetString(bytes);
        var end = text.IndexOf('\0', StringComparison.Ordinal);
        return (end < 0 ? text : text[..end]).Trim();
    }

    /// <summary>
    /// Whether anything at all has this open, by asking to open it for deleting with
    /// nobody else allowed in, and closing it again at once. Nothing is deleted. Null when
    /// Windows refuses for another reason, which says nothing either way.
    /// </summary>
    internal static bool? IsHeld(string path)
    {
        using var handle = NativeMethods.CreateFile(Disk.Exact(path), NativeMethods.Delete, NativeMethods.ShareNone, IntPtr.Zero,
            NativeMethods.OpenExisting,
            NativeMethods.FlagBackupSemantics | NativeMethods.FlagOpenReparsePoint | NativeMethods.FlagOpenNoRecall, IntPtr.Zero);

        if (!handle.IsInvalid) return false;
        return Marshal.GetLastPInvokeError() == NativeMethods.ErrorSharingViolation ? true : null;
    }
}
