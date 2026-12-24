// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Buffers;
using System.Buffers.Binary;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace Islet.Modules.Palette.Plugins;

/// <summary>
/// Every file of a plug-in, held open so that none can be changed, and what they add up to.
///
/// Held for as long as this lives, which is until the program has ended. Reading them,
/// letting go and then starting it would leave a moment in which what was looked at could
/// be swapped for something else.
///
/// Whole contents are read every time. A date and a size are cheaper to compare, and both
/// can be set to anything.
/// </summary>
internal sealed partial class PluginFiles : IDisposable
{
    internal const int MostFiles = 500;
    internal const long MostBytes = 100L * 1024 * 1024;

    private readonly Dictionary<string, SafeFileHandle> _files = new(StringComparer.OrdinalIgnoreCase);

    private PluginFiles(string folder) => Folder = folder;

    public string Folder { get; }

    /// <summary>The same only for the same files with the same names and the same contents.</summary>
    public string Fingerprint { get; private set; } = string.Empty;

    public long Size { get; private set; }

    public IReadOnlyList<string> Names { get; private set; } = [];

    /// <exception cref="PluginProblem">It is not a folder Islet will run something from.</exception>
    /// <exception cref="IOException">It could not be read just now, which says nothing about whether it has changed.</exception>
    /// <exception cref="UnauthorizedAccessException">The same.</exception>
    public static PluginFiles Hold(string folder)
    {
        var held = new PluginFiles(folder);
        try
        {
            held.Read();
            return held;
        }
        catch
        {
            held.Dispose();
            throw;
        }
    }

    public bool Has(string name) => _files.ContainsKey(name);

    public byte[] Contents(string name, int most)
    {
        var file = _files[name];
        var length = RandomAccess.GetLength(file);
        if (length > most) throw new PluginProblem($"{name} is too large.");

        var contents = new byte[length];
        for (var at = 0; at < contents.Length;)
        {
            var read = RandomAccess.Read(file, contents.AsSpan(at), at);
            if (read == 0) throw new IOException("A file ended early.");
            at += read;
        }

        return contents;
    }

    public void Dispose()
    {
        foreach (var file in _files.Values) file.Dispose();
        _files.Clear();
    }

    private void Read()
    {
        var names = List();
        using var all = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);

        try
        {
            foreach (var name in names)
            {
                // A folder counts by its name. An empty one is a change as well.
                Add(all, name);
                if (name.EndsWith('\\')) continue;

                var file = File.OpenHandle(Whole(name), FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.SequentialScan);
                _files[name] = file;

                using var one = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long at = 0;
                while (RandomAccess.Read(file, buffer, at) is > 0 and var read)
                {
                    one.AppendData(buffer, 0, read);
                    at += read;
                    if ((Size += read) > MostBytes) throw new PluginProblem($"It is larger than {MostBytes / (1024 * 1024)} MB.");
                }

                all.AppendData(one.GetHashAndReset());
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        // One put there while the others were being read would be in none of this.
        if (!List().SequenceEqual(names, StringComparer.Ordinal)) throw new IOException("Its files were changing while they were read.");

        Names = names.Where(name => !name.EndsWith('\\')).ToList();
        Fingerprint = Convert.ToHexString(all.GetHashAndReset());
    }

    /// <summary>What is behind the folder itself begins with the colon, and has no slash before it.</summary>
    private string Whole(string name) => name[0] == ':' ? Folder + name : Path.Combine(Folder, name);

    private static void Add(IncrementalHash hash, string name)
    {
        // How long it is goes first, so that two names cannot run into one another.
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(length, name.Length);
        hash.AppendData(length);
        hash.AppendData(MemoryMarshal.AsBytes(name.AsSpan()));
    }

    /// <summary>
    /// Every file and folder, hidden ones too, in an order that does not depend on the disk.
    /// </summary>
    private List<string> List()
    {
        var names = new List<string>();
        var waiting = new Stack<string>([string.Empty]);
        var everything = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false, ReturnSpecialDirectories = false };

        var top = new DirectoryInfo(Folder);
        if (!top.Exists) throw new PluginProblem("Its folder is not there any more.");
        NoLink(top);

        while (waiting.TryPop(out var inside))
        {
            Behind(names, inside.Length == 0 ? Folder : Path.Combine(Folder, inside), inside);

            foreach (var entry in new DirectoryInfo(Path.Combine(Folder, inside)).EnumerateFileSystemInfos("*", everything))
            {
                NoLink(entry);
                var name = inside + entry.Name;
                if (entry is DirectoryInfo)
                {
                    names.Add(name + "\\");
                    waiting.Push(name + "\\");
                }
                else
                {
                    names.Add(name);
                    Behind(names, entry.FullName, name);
                }

                if (names.Count > MostFiles) throw new PluginProblem($"It has more than {MostFiles} files.");
            }
        }

        names.Sort(StringComparer.Ordinal);
        return names;
    }

    /// <summary>
    /// A link leads to files that are somewhere else, and are not the ones that were looked
    /// at once it leads somewhere different.
    /// </summary>
    private static void NoLink(FileSystemInfo entry)
    {
        if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new PluginProblem($"\"{PlainText.Line(entry.Name, 60)}\" is a link to somewhere else. All of a plug-in has to be in its own folder.");
    }

    // ---- what a file can have behind it ----

    /// <summary>
    /// Windows lets a file, and a folder, have more contents under names of their own that
    /// Explorer never shows. A script can read them, so they are part of the plug-in.
    /// </summary>
    private static void Behind(List<string> names, string path, string name)
    {
        const int NoMore = 38;

        var search = FindFirstStreamW(path, 0, out var found, 0);
        if (search == -1)
        {
            var error = Marshal.GetLastPInvokeError();
            if (error == NoMore) return;
            throw new IOException("Its files could not be looked through.", new Win32Exception(error));
        }

        try
        {
            do
            {
                // ":name:$DATA", and for what is ordinarily there "::$DATA".
                if (found.Name.StartsWith("::", StringComparison.Ordinal)) continue;
                names.Add($"{name.TrimEnd('\\')}{found.Name}");
                if (names.Count > MostFiles) throw new PluginProblem($"It has more than {MostFiles} files.");
            }
            while (FindNextStreamW(search, out found));
        }
        finally
        {
            FindClose(search);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StreamFound
    {
        public long Size;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 296)]
        public string Name;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern nint FindFirstStreamW(string path, int level, out StreamFound found, int flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindNextStreamW(nint search, out StreamFound found);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FindClose(nint search);
}
