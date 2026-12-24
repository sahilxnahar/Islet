// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Islet.Core;

namespace Islet.Modules.Palette.Search;

/// <summary>One thing the Start menu can start.</summary>
/// <param name="Id">Its name in the shell's AppsFolder, which is what starts it.</param>
/// <param name="Program">The file name of the program behind it, "WINWORD", when there is one.</param>
/// <param name="CanElevate">Whether running it as administrator means anything.</param>
internal sealed record InstalledApp(string Id, string Name, string Program, bool CanElevate)
{
    /// <summary>
    /// What it is remembered by. Not the id, which for a program that registered none is
    /// the path of a file, and the list of recent commands is no place for those.
    /// </summary>
    public string CommandId { get; } = "app." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Id)), 0, 8);
}

/// <summary>
/// The installed apps, as the Start menu has them.
///
/// Read again on a thread each time the palette opens, with the last list standing in
/// until it is done. That is what keeps it right after something is installed: no timer,
/// no watcher, and nothing at all while the palette is closed.
/// </summary>
internal sealed class AppList(Func<IReadOnlyList<InstalledApp>>? source = null)
{
    private readonly Func<IReadOnlyList<InstalledApp>> _source = source ?? Installed;
    private volatile IReadOnlyList<InstalledApp> _apps = [];
    private int _reading;

    public IReadOnlyList<InstalledApp> Apps => _apps;

    /// <param name="changed">Called on the reading thread, and only if the list is different.</param>
    public void Refresh(Action changed)
    {
        if (Interlocked.Exchange(ref _reading, 1) == 1) return;

        var thread = new Thread(() =>
        {
            try
            {
                var found = _source();

                // Nothing at all is the shell not answering, not a computer without apps.
                if (found.Count == 0 || found.SequenceEqual(_apps)) return;

                _apps = found;
                changed();
            }
            catch (Exception ex)
            {
                Log.Write($"Palette: could not list the installed apps ({ex.GetType().Name})");
            }
            finally
            {
                Volatile.Write(ref _reading, 0);
            }
        }) { IsBackground = true, Name = "Palette: apps" };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>Those that fit what was typed, with how well, on the scale the commands use.</summary>
    public IEnumerable<(PaletteCommand Command, int Score)> For(string query, Func<string, int> recencyOf, Func<InstalledApp, RowIcon?> iconOf)
    {
        foreach (var app in _apps)
        {
            var recency = recencyOf(app.CommandId);

            // With nothing typed, only the ones used lately. The list is of what Islet does.
            if (query.Length == 0)
            {
                if (recency >= 0) yield return (Row(app, iconOf), 1000 - recency);
                continue;
            }

            if (AppMatch.Score(app, query) is not { } score) continue;
            yield return (Row(app, iconOf), score + (recency >= 0 ? Math.Max(0, 14 - recency) : 0));
        }
    }

    private static PaletteCommand Row(InstalledApp app, Func<InstalledApp, RowIcon?> iconOf) => new()
    {
        Id = app.CommandId,
        Title = app.Name,
        Subtitle = "App",
        Glyph = "\uECAA",
        Icon = iconOf(app),
        TakesItsTime = true,
        Run = () => Opening.App(app.Id, asAdministrator: false),
        Second = app.CanElevate
            ? new SecondAction("run as administrator", () => Opening.App(app.Id, asAdministrator: true))
            : null,
    };

    // ---- asking the shell ----

    internal static IReadOnlyList<InstalledApp> Installed()
    {
        var apps = new List<InstalledApp>();
        if (Native.SHGetKnownFolderItem(Native.AppsFolder, 0, IntPtr.Zero, typeof(Native.IShellItem2).GUID, out var folder) != 0 || folder is null)
            return apps;

        var opened = folder.BindToHandler(IntPtr.Zero, Native.EnumItems, typeof(Native.IEnumShellItems).GUID, out var items);
        Marshal.ReleaseComObject(folder);
        if (opened != 0 || items is not Native.IEnumShellItems each) return apps;

        while (each.Next(1, out var item, out _) == 0 && item is not null)
        {
            if (item.GetDisplayName(Native.NormalDisplay, out var name) == 0 && !string.IsNullOrWhiteSpace(name)
                && item.GetDisplayName(Native.ParentRelativeParsing, out var id) == 0 && !string.IsNullOrEmpty(id))
            {
                var target = item.GetString(Native.LinkTarget, out var path) == 0 ? path : null;
                var packaged = item.GetUInt32(Native.HostEnvironment, out var kind) == 0 && kind == Native.PackagedDesktop;
                apps.Add(Described(id, name, target, packaged));
            }

            Marshal.ReleaseComObject(item);
        }

        Marshal.ReleaseComObject(each);
        return apps;
    }

    /// <param name="packagedDesktop">An ordinary program that came as a package, like Notepad.</param>
    internal static InstalledApp Described(string id, string name, string? target, bool packagedDesktop = false)
    {
        // Windows does not offer it for the other sort of Store app, which is kept in a
        // box of its own, nor for a link to a web page or a manual.
        var extension = Path.GetExtension(target ?? string.Empty);
        var program = extension.Equals(".exe", StringComparison.OrdinalIgnoreCase);
        var elevates = packagedDesktop || program || extension.ToUpperInvariant() is ".BAT" or ".CMD" or ".MSC";
        return new InstalledApp(id, name, program ? Path.GetFileNameWithoutExtension(target)! : string.Empty, elevates);
    }
}

/// <summary>
/// Whether an app is what was typed: words from its name, or what it is short for.
///
/// Stricter than the commands, where "shf" may be any three letters in order. Among two
/// hundred names that somebody else chose, that would find something for everything.
/// </summary>
internal static class AppMatch
{
    public static int? Score(InstalledApp app, string query)
    {
        var words = Words(app.Name);
        foreach (var typed in query.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Fits(app, words, typed)) return null;
        }

        var score = Ranking.Score(app.Name, app.Program, query) ?? 0;
        return IsShortFor(words, query) ? Math.Max(score, Ranking.ShortFor(app.Name, query)) : score;
    }

    private static bool Fits(InstalledApp app, List<string> words, string typed) =>
        words.Exists(word => word.StartsWith(typed, StringComparison.OrdinalIgnoreCase))
        || app.Program.StartsWith(typed, StringComparison.OrdinalIgnoreCase)
        || (typed.Length >= 3 && app.Name.Contains(typed, StringComparison.OrdinalIgnoreCase))
        || IsShortFor(words, typed);

    /// <summary>
    /// The beginnings of words that follow one another: "vsc" and "vscode" for Visual
    /// Studio Code, "todo" for To Do.
    /// </summary>
    private static bool IsShortFor(List<string> words, string typed)
    {
        for (var from = 0; from < words.Count - 1; from++)
        {
            if (Continues(words, from, typed, 0) is > 1) return true;
        }

        return false;
    }

    /// <summary>How many words it took, or null when they ran out first.</summary>
    private static int? Continues(List<string> words, int word, string typed, int at)
    {
        if (at == typed.Length) return 0;
        if (word == words.Count) return null;

        var same = 0;
        while (same < words[word].Length && at + same < typed.Length
               && char.ToUpperInvariant(words[word][same]) == char.ToUpperInvariant(typed[at + same])) same++;

        // The longest first, and shorter if that leaves something nothing else begins with.
        for (; same > 0; same--)
        {
            if (Continues(words, word + 1, typed, at + same) is { } more) return more + 1;
        }

        return null;
    }

    /// <summary>"PowerToys" is two words here, as it is to whoever types "pt".</summary>
    private static List<string> Words(string name)
    {
        var words = new List<string>();
        var from = -1;

        for (var i = 0; i <= name.Length; i++)
        {
            var inside = i < name.Length && char.IsLetterOrDigit(name[i]);
            var breaks = inside && from >= 0 && char.IsUpper(name[i]) && char.IsLower(name[i - 1]);

            if (from >= 0 && (!inside || breaks))
            {
                words.Add(name[from..i]);
                from = -1;
            }

            if (inside && from < 0) from = i;
        }

        return words;
    }
}
