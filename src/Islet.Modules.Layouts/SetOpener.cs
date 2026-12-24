// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using Islet.Core;

namespace Islet.Modules.Layouts;

/// <summary>Something that was not opened, and why, to follow "because".</summary>
internal readonly record struct NotOpened(string Name, string Why);

/// <summary>What became of a set, and how to say it.</summary>
internal sealed record SetReport(
    IReadOnlyList<string> Opened, IReadOnlyList<string> AlreadyOpen, IReadOnlyList<NotOpened> Failed,
    IReadOnlyList<string> NoWindowYet, IReadOnlyList<string> NotReached)
{
    /// <summary>
    /// What went wrong first: a notification has room for some two hundred letters, and
    /// what did open can be seen. Every name is said, however many there are.
    /// </summary>
    internal string Describe()
    {
        var said = Failed.Select(f => $"Could not open {f.Name}, because {f.Why}.").ToList();

        if (NotReached.Count > 0) said.Add($"Stopped before {All(NotReached)}.");
        if (Opened.Count > 0) said.Add($"Opened {All(Opened)}.");
        if (NoWindowYet.Count > 0) said.Add($"Started {All(NoWindowYet)}, but no window has appeared yet.");
        if (AlreadyOpen.Count > 0) said.Add($"Already open: {All(AlreadyOpen)}.");

        return said.Count == 0 ? "There is nothing in this set yet." : string.Join(' ', said);

        static string All(IReadOnlyList<string> names) => RestoreReport.List(names, int.MaxValue);
    }
}

/// <summary>
/// Opens what is in a set and not open yet, one thing at a time.
///
/// Each is given time to put a window up before the next is started. Six programs
/// starting at once on a computer that is short of memory take longer than one after
/// another, and leave nothing usable meanwhile; so with little memory free, the wait is
/// longer and there is a pause after it. It never gives up because of memory: the user
/// asked for these, and can stop it.
/// </summary>
internal sealed class SetOpener(IDesktop desktop, ILauncher launcher, TimeSpan pause)
{
    internal const ulong LittleMemory = 2UL * 1024 * 1024 * 1024;

    /// <summary>A share that is not answering, or a question from Windows nobody has seen, holds up one item and no more.</summary>
    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(20);

    /// <param name="progress">Told the name, and which it is of how many, before each.</param>
    internal async Task<SetReport> OpenAsync(AppSet set, Action<string, int>? progress, CancellationToken stop)
    {
        List<string> opened = [], already = [], noWindow = [], notReached = [];
        var failed = new List<NotOpened>();

        var apps = set.Items.Any(i => i.Kind == SetItemKind.App) ? launcher.Apps() : [];
        var folders = set.Items.Any(i => i.Kind == SetItemKind.Folder) ? launcher.OpenFolders() : [];

        for (var i = 0; i < set.Items.Count; i++)
        {
            var item = set.Items[i];
            var app = item.Kind == SetItemKind.App ? Find(apps, item) : null;
            var name = app?.Name ?? SetItems.NameOf(item);

            if (stop.IsCancellationRequested)
            {
                notReached.Add(name);
                continue;
            }

            progress?.Invoke(name, i + 1);

            try
            {
                if (SetItems.Problem(item) is { } problem)
                {
                    failed.Add(new NotOpened(name, problem));
                    continue;
                }

                var before = desktop.Windows();
                if (IsOpen(item, app, before, apps, folders))
                {
                    already.Add(name);
                    continue;
                }

                if (await StartAsync(item, app).ConfigureAwait(false) is { } why)
                {
                    failed.Add(new NotOpened(name, why));
                    continue;
                }

                var seen = await AppearsAsync(item, app, before, apps, stop).ConfigureAwait(false);
                (seen || app is null ? opened : noWindow).Add(name);
            }
            catch (Exception ex)
            {
                // Whatever one of them does, the next has its turn.
                Log.Write($"layouts: part of a set failed ({ex.GetType().Name})");
                failed.Add(new NotOpened(name, "something went wrong. The details are in Islet's log"));
            }
        }

        return new SetReport(opened, already, failed, noWindow, notReached);
    }

    private static InstalledApp? Find(IReadOnlyList<InstalledApp> apps, SetItem item) =>
        apps.FirstOrDefault(a => a.Id.Equals(item.Target, StringComparison.OrdinalIgnoreCase));

    private async Task<string?> StartAsync(SetItem item, InstalledApp? app)
    {
        try
        {
            return await Task.Run(() => launcher.Open(item, app), CancellationToken.None)
                .WaitAsync(Patience, CancellationToken.None).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return "Windows had not finished opening it in time. It may still open";
        }
    }

    /// <summary>Waits for something to show for it. False when nothing did, or it was told to stop.</summary>
    private async Task<bool> AppearsAsync(
        SetItem item, InstalledApp? app, IReadOnlyList<OpenWindow> before, IReadOnlyList<InstalledApp> apps, CancellationToken stop)
    {
        var known = before.Select(w => w.Handle).ToHashSet();
        var tight = launcher.FreeMemory() < LittleMemory;

        // In quarters of a second. A page usually opens in a browser that is already
        // there, where nothing can be seen to happen.
        var looks = item.Kind == SetItemKind.Address ? 8 : 32;
        if (tight) looks = looks * 5 / 2;

        var seen = false;
        for (var look = 0; look < looks && !seen; look++)
        {
            if (!await RestAsync(1, stop).ConfigureAwait(false)) return false;

            var now = desktop.Windows();
            seen = app is not null
                ? IsOpen(item, app, now, apps, [])
                : now.Any(w => !known.Contains(w.Handle)) || IsOpen(item, null, now, apps, []);
        }

        // A window comes up well before the program behind it has finished loading.
        await RestAsync(tight ? 12 : 2, stop).ConfigureAwait(false);
        return seen;
    }

    private async Task<bool> RestAsync(int times, CancellationToken stop)
    {
        try
        {
            await Task.Delay(pause * times, stop).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    // ---- whether it is open ----

    private bool IsOpen(
        SetItem item, InstalledApp? app, IReadOnlyList<OpenWindow> windows, IReadOnlyList<InstalledApp> apps, IReadOnlyList<string> folders)
    {
        switch (item.Kind)
        {
            case SetItemKind.App:
                return app is not null && windows.Any(w => IsWindowOf(app, w.Facts, apps));

            case SetItemKind.Folder:
                var wanted = SetItems.PathOf(item).TrimEnd('\\');
                return folders.Any(f => f.TrimEnd('\\').Equals(wanted, StringComparison.OrdinalIgnoreCase));

            case SetItemKind.File:
                var path = SetItems.PathOf(item);
                return Launcher.IsProgram(path)
                    ? windows.Any(w => w.Facts.Program.Equals(path, StringComparison.OrdinalIgnoreCase))
                    : windows.Any(w => Shows(w, path));

            default:
                // Which pages a browser has open is the browser's business.
                return false;
        }
    }

    /// <summary>
    /// By the id Windows groups the window under, or by its program. The program alone is
    /// not enough where the window belongs to something else in the Start menu, as a web
    /// app's does to the browser, or where several entries start the same program.
    /// </summary>
    internal static bool IsWindowOf(InstalledApp app, SavedWindow window, IReadOnlyList<InstalledApp> apps)
    {
        if (window.AppId.Length > 0)
        {
            if (window.AppId.Equals(app.Id, StringComparison.OrdinalIgnoreCase)) return true;
            if (apps.Any(a => a.Id.Equals(window.AppId, StringComparison.OrdinalIgnoreCase))) return false;
        }

        if (app.Program.Length == 0 || ProgramName.Stable(app.Program) != ProgramName.Stable(window.Program)) return false;
        return !app.HasArguments || apps.Count(a => ProgramName.Stable(a.Program) == ProgramName.Stable(app.Program)) == 1;
    }

    /// <summary>
    /// Whether a window's title says it has this file open. Programs do not tell anybody
    /// else, and most put the name there. Windows can be set to hide endings, so the name
    /// without one counts too, but only in the program that opens such files.
    /// </summary>
    private bool Shows(OpenWindow window, string path)
    {
        if (Names(window.Title, Path.GetFileName(path))) return true;
        if (!Names(window.Title, Path.GetFileNameWithoutExtension(path))) return false;

        var program = launcher.OpensWith(Path.GetExtension(path));
        return program.Length > 0 && ProgramName.Stable(program) == ProgramName.Stable(window.Facts.Program);
    }

    /// <summary>
    /// Whether a title names a file, rather than having it inside another name: "notes.txt"
    /// is in "● notes.txt - Notepad" and not in "My notes.txt" or "notes.txt.bak".
    /// </summary>
    internal static bool Names(string title, string file)
    {
        if (file.Length == 0) return false;

        for (var at = title.IndexOf(file, StringComparison.OrdinalIgnoreCase); at >= 0;
             at = title.IndexOf(file, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var before = title.AsSpan(0, at).TrimEnd();
            var after = title.AsSpan(at + file.Length).TrimStart();

            if ((before.IsEmpty || "-–—|/\\*●•[(\":".Contains(before[^1], StringComparison.Ordinal)) &&
                (after.IsEmpty || "-–—|*●•])\"[(:".Contains(after[0], StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }
}
