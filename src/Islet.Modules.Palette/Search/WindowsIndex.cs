// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Palette.Search;

/// <summary>
/// The index Windows keeps already, asked in the SQL it understands.
///
/// Through ADO, which is part of Windows, called by name: the alternative is a package,
/// and this needs four calls. Everything here has to be on one single-threaded thread.
/// </summary>
internal sealed class WindowsIndex : IFileIndex
{
    private const string Provider = "Provider=Search.CollatorDSO;Extended Properties='Application=Windows';";

    /// <summary>Seconds. A name takes hundredths of one, so past this something is wrong.</summary>
    private const int Patience = 3;

    private const int Hidden = 0x2;

    private const int StatePaused = 1, StateFirstCrawl = 3;

    private object? _connection;

    public IReadOnlyList<FoundFile> Named(FileQuery query, Reach reach, int most)
    {
        object? records = null;
        try
        {
            records = Call(Connection(), "Execute", BindingFlags.InvokeMethod, Question(query, reach, most));
            if (records is null || Call(records, "EOF", BindingFlags.GetProperty) is true) return [];

            // Columns first, then rows, all of them in one call.
            return Call(records, "GetRows", BindingFlags.InvokeMethod) is object?[,] rows ? Read(rows) : [];
        }
        catch (Exception ex) when (ex is COMException or TargetInvocationException or InvalidOperationException or InvalidCastException)
        {
            // The number and no more: the message quotes the question, and so what was typed.
            var code = (ex.InnerException ?? ex).HResult;
            Log.Write($"Palette: the search index did not answer (0x{code:X8})");
            Close();

            var state = State();
            throw new IndexException(state is Trouble.None ? Trouble.NoAnswer : state);
        }
        finally
        {
            if (records is not null) Marshal.FinalReleaseComObject(records);
        }
    }

    internal static string Question(FileQuery query, Reach reach, int most)
    {
        var where = reach switch
        {
            Reach.Exactly => $"(System.FileName = '{Quoted(query.Text)}' OR System.FileName LIKE '{Literal(query.Text)}.%')",
            Reach.Words => string.Join(" AND ", query.Words.Select(word => $"CONTAINS(System.FileName, '\"{Quoted(word)}*\"')")),
            _ => string.Join(" AND ", query.Words.Select(word => $"System.FileName LIKE '%{Literal(word)}%'")),
        };

        return $"SELECT TOP {most} System.ItemUrl, System.ItemType, System.DateModified, System.FileAttributes " +
               $"FROM SystemIndex WHERE SCOPE='file:' AND {where} ORDER BY System.DateModified DESC";

        // FileQuery has taken out the double quotes and the stars already.
        static string Quoted(string text) => text.Replace("'", "''", StringComparison.Ordinal);

        static string Literal(string text) => Quoted(text)
            .Replace("[", "[[]", StringComparison.Ordinal)
            .Replace("%", "[%]", StringComparison.Ordinal)
            .Replace("_", "[_]", StringComparison.Ordinal);
    }

    private static List<FoundFile> Read(object?[,] rows)
    {
        var found = new List<FoundFile>();
        for (var i = 0; i <= rows.GetUpperBound(1); i++)
        {
            if (rows[0, i] is not string url || PathOf(url) is not { } path) continue;
            if (rows[3, i] is { } marks and not DBNull && (Convert.ToInt64(marks, null) & Hidden) != 0) continue;

            found.Add(new FoundFile(
                path,
                rows[1, i] is "Directory",
                rows[2, i] is DateTime changed ? DateTime.SpecifyKind(changed, DateTimeKind.Utc) : DateTime.MinValue));
        }

        return found;
    }

    /// <summary>
    /// "file:C:/Users/..." The path to show people is in the index too, but in it some
    /// folders have the names they have in the person's language, and not the real ones.
    /// </summary>
    internal static string? PathOf(string url)
    {
        if (!url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return null;

        var path = url[5..].Replace('/', '\\');
        if (path.StartsWith("\\\\\\", StringComparison.Ordinal)) path = path[3..];
        return Path.IsPathFullyQualified(path) ? path : null;
    }

    // ---- how the index is ----

    public Trouble State()
    {
        object? manager = null;
        try
        {
            if (Catalogue(out manager) is not { } catalogue) return Trouble.SwitchedOff;
            if (catalogue.GetCatalogStatus(out var status, out _) != 0) return Trouble.SwitchedOff;

            return status switch
            {
                StatePaused => Trouble.Paused,
                StateFirstCrawl => Trouble.StillIndexing,
                _ => Trouble.None,
            };
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // A service that is disabled cannot be made to answer even this.
            return Trouble.SwitchedOff;
        }
        finally
        {
            if (manager is not null) Marshal.FinalReleaseComObject(manager);
        }
    }

    public IReadOnlyList<string> NotCovered()
    {
        object? manager = null;
        try
        {
            if (Catalogue(out manager) is not { } catalogue || catalogue.GetCrawlScopeManager(out var scopes) != 0 || scopes is null) return [];

            return Places()
                .Where(place => scopes.IncludedInCrawlScope("file:///" + place.Path.TrimEnd('\\') + "\\", out var covered) == 0 && covered == 0)
                .Select(place => place.Name)
                .ToList();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return [];
        }
        finally
        {
            if (manager is not null) Marshal.FinalReleaseComObject(manager);
        }
    }

    /// <summary>
    /// The folders everybody has, and every other drive. Not the whole of the drive
    /// Windows is on, most of which is Windows.
    /// </summary>
    private static List<(string Name, string Path)> Places()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        List<(string Name, string Path)> places =
        [
            ("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)),
            ("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
            ("Downloads", Path.Combine(home, "Downloads")),
            ("Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)),
            ("Music", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)),
            ("Videos", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)),
        ];

        var system = Path.GetPathRoot(Environment.SystemDirectory);
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType is DriveType.Fixed && !drive.Name.Equals(system, StringComparison.OrdinalIgnoreCase))
                places.Add(("drive " + drive.Name.TrimEnd('\\'), drive.Name));
        }

        return places.Where(place => place.Path.Length > 0).ToList();
    }

    private static Native.ISearchCatalogManager? Catalogue(out object? manager)
    {
        manager = Type.GetTypeFromCLSID(Native.SearchManager) is { } type ? Activator.CreateInstance(type) : null;
        return manager is Native.ISearchManager search && search.GetCatalog("SystemIndex", out var catalogue) == 0 ? catalogue : null;
    }

    // ---- ADO ----

    private object Connection()
    {
        if (_connection is not null) return _connection;

        var type = Type.GetTypeFromProgID("ADODB.Connection") ?? throw new InvalidOperationException();
        var connection = Activator.CreateInstance(type) ?? throw new InvalidOperationException();
        _connection = connection;

        Call(connection, "CommandTimeout", BindingFlags.SetProperty, Patience);
        Call(connection, "Open", BindingFlags.InvokeMethod, Provider);
        return connection;
    }

    private static object? Call(object on, string what, BindingFlags how, params object[] with) =>
        on.GetType().InvokeMember(what, how, null, on, with, System.Globalization.CultureInfo.InvariantCulture);

    private void Close()
    {
        if (_connection is null) return;

        // Let go of rather than closed first: closing one that never opened throws.
        Marshal.FinalReleaseComObject(_connection);
        _connection = null;
    }

    public void Dispose() => Close();
}
