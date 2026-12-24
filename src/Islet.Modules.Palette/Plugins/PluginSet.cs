// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using Islet.Core;

namespace Islet.Modules.Palette.Plugins;

/// <summary>A folder in the plug-ins folder, as it was found just now.</summary>
/// <param name="Manifest">Null when it is not a plug-in that could be used, and then <paramref name="Problem"/> says why.</param>
/// <param name="CommandLine">Exactly what would be started.</param>
/// <param name="WasChanged">It was on, and its files are not the ones that were looked at.</param>
internal sealed record FoundPlugin(
    string Folder, string Path, PluginManifest? Manifest, string? Problem, string Fingerprint, string CommandLine,
    IReadOnlyList<string> Files, long Size, bool IsOn, bool WasChanged);

/// <summary>What was typed for a plug-in: only what came after its keyword.</summary>
internal sealed record AskedPlugin(Approval Plugin, string Keyword, string Typed);

/// <summary>What came of asking one.</summary>
/// <param name="Problem">What went wrong, in Islet's words.</param>
/// <param name="IsOff">It is off now, because it is not what was looked at any more.</param>
/// <param name="Stopped">Nobody is waiting for it.</param>
internal sealed record PluginReply(
    IReadOnlyList<PluginResult> Results, string Message = "", string? Problem = null, bool IsOff = false, bool Stopped = false);

/// <summary>
/// The plug-ins: which there are, which are on, and asking one something.
///
/// Off until switched on, and while it is off nothing is looked at but whether the file that
/// says so exists. Turned on, it knows what each plug-in is called and answers to from when
/// it was looked at; its folder is read when the page is open, and when it is about to run.
/// </summary>
/// <param name="folder">Where plug-ins are put.</param>
/// <param name="file">Where it is kept which are on.</param>
internal sealed class PluginSet(string folder, string file)
{
    /// <summary>For an answer somebody is waiting for with the palette open.</summary>
    internal static readonly TimeSpan AnswerLimit = TimeSpan.FromSeconds(5);

    /// <summary>For doing something after Enter.</summary>
    internal static readonly TimeSpan RunLimit = TimeSpan.FromSeconds(10);

    private const int MostPlugins = 50, Elevation = 740, NotAProgram = 193, WrongProgram = 216;

    private readonly Lock _gate = new();
    private PluginState? _state;

    public PluginSet()
        : this(Path.Combine(Log.Directory, "plugins"), Path.Combine(Log.Directory, "plugins.dat"))
    {
    }

    public string Folder => folder;

    /// <summary>Shorter in the checks, which would otherwise spend their time waiting for it.</summary>
    internal TimeSpan? Limit { get; init; }

    /// <summary>
    /// Whether Islet has an administrator's rights. Whatever it starts would have them too, and
    /// Windows, which refuses a program that asks for them, would have nothing left to refuse.
    /// </summary>
    internal bool IsAdministrator { get; init; } = Environment.IsPrivilegedProcess;

    public bool IsOn => State.On;

    /// <summary>Set while the palette is switched off, when whatever still runs has to end.</summary>
    private volatile bool _stopped;

    public void Start() => _stopped = false;

    public void Stop() => _stopped = true;

    public IReadOnlyList<Approval> Active => State is { On: true, Approved: var approved } ? approved : [];

    private PluginState State
    {
        get
        {
            lock (_gate) return _state ??= PluginApprovals.Load(file);
        }
    }

    private bool Keep(Func<PluginState, PluginState> change)
    {
        lock (_gate)
        {
            _state = change(_state ??= PluginApprovals.Load(file));
            return PluginApprovals.Save(file, _state);
        }
    }

    /// <summary>All of it. What was turned on one by one stays known, and does nothing while this is off.</summary>
    public bool Switch(bool on)
    {
        try
        {
            if (on) Directory.CreateDirectory(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Palette: the plug-ins folder could not be made ({ex.GetType().Name})");
        }

        return Keep(state => state with { On = on });
    }

    // ---- the page ----

    /// <summary>
    /// Looks through the folder, which takes a while and is not for the UI thread. One that
    /// is on and has changed is off when this returns.
    /// </summary>
    public IReadOnlyList<FoundPlugin> Look()
    {
        if (!IsOn || !Directory.Exists(folder)) return [];

        var folders = new DirectoryInfo(folder)
            .EnumerateDirectories("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true })
            .OrderBy(found => found.Name, StringComparer.OrdinalIgnoreCase)
            .Take(MostPlugins)
            .ToList();

        // One whose folder is gone does not come back on because a folder of that name does.
        var gone = State.Approved.Where(known => !folders.Exists(found => Same(found.Name, known.Folder))).ToList();
        foreach (var known in gone) SwitchOff(known, changed: false);

        return folders.ConvertAll(found => LookAt(found.Name));
    }

    private FoundPlugin LookAt(string name)
    {
        var path = Path.Combine(folder, name);
        var known = State.Approved.FirstOrDefault(plugin => Same(plugin.Folder, name));

        FoundPlugin Unusable(string problem, string fingerprint = "") =>
            new(name, path, null, problem, fingerprint, string.Empty, [], 0, false, State.Changed.Contains(name, StringComparer.OrdinalIgnoreCase));

        try
        {
            using var files = PluginFiles.Hold(path);
            if (known is not null && known.Fingerprint != files.Fingerprint)
            {
                SwitchOff(known, changed: true);
                known = null;
            }

            try
            {
                var manifest = Manifest(files);
                return new FoundPlugin(
                    name, path, manifest, null, files.Fingerprint, Start(path, manifest.Run).CommandLine, files.Names, files.Size,
                    known is not null, State.Changed.Contains(name, StringComparer.OrdinalIgnoreCase));
            }
            catch (PluginProblem problem)
            {
                return Unusable(problem.Message, files.Fingerprint);
            }
        }
        catch (PluginProblem problem)
        {
            if (known is not null) SwitchOff(known, changed: true);
            return Unusable(problem.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not a change. A file somebody has open in an editor is no reason to switch it off.
            return Unusable("One of its files is in use or cannot be read.") with { IsOn = known is not null };
        }
    }

    /// <summary>
    /// Turns on what was on the page, and not what is in the folder by now.
    /// </summary>
    /// <returns>Why not, or null when it is on.</returns>
    public string? TurnOn(FoundPlugin seen)
    {
        var now = LookAt(seen.Folder);
        if (now.Manifest is not { } manifest) return now.Problem;
        if (now.Fingerprint != seen.Fingerprint) return "Its files have changed while you were looking at it. Look at it again.";
        if (now.IsOn) return null;

        foreach (var other in State.Approved)
        {
            if (PluginManifest.LooksLike(other.Name) == PluginManifest.LooksLike(manifest.Name))
                return $"Another plug-in that is on is called \"{other.Name}\" as well. Turn that one off first.";

            foreach (var command in other.Commands)
            {
                if (manifest.Commands.Any(mine => mine.Keyword == command.Keyword))
                    return $"\"{command.Keyword}:\" is used by \"{other.Name}\" already. Turn that one off first.";
            }
        }

        var approval = new Approval(seen.Folder, manifest.Name, manifest.Run, now.Fingerprint, manifest.Commands);
        return Keep(state => state with
        {
            Approved = [.. state.Approved, approval],
            Changed = [.. state.Changed.Where(name => !Same(name, seen.Folder))],
        })
            ? null
            : "It is on until Islet is closed. That could not be saved.";
    }

    public void TurnOff(string name)
    {
        if (State.Approved.FirstOrDefault(plugin => Same(plugin.Folder, name)) is { } known) SwitchOff(known, changed: false);
    }

    private void SwitchOff(Approval known, bool changed)
    {
        if (changed) Log.Write("Palette: a plug-in is not what it was when it was turned on, so it is off");

        Keep(state => state with
        {
            Approved = [.. state.Approved.Where(plugin => plugin != known)],
            Changed = [.. state.Changed.Where(name => !Same(name, known.Folder)), .. changed ? [known.Folder] : Array.Empty<string>()],
        });
    }

    // ---- the palette ----

    /// <summary>
    /// Whether what is in the box is for a plug-in: a keyword of one that is on, and a colon.
    ///
    /// With a colon for the reason "clip:" has one. "note" is the beginning of a good many
    /// things, and whoever is typing the name of a file has not asked for it to be handed
    /// to a program that somebody else wrote.
    /// </summary>
    public AskedPlugin? IsAskedFor(string query)
    {
        var active = Active;
        if (active.Count == 0) return null;

        var colon = query.IndexOf(':', StringComparison.Ordinal);
        if (colon is < 2 or > 20) return null;

        foreach (var plugin in active)
        {
            foreach (var command in plugin.Commands)
            {
                if (query.AsSpan(0, colon).Equals(command.Keyword, StringComparison.OrdinalIgnoreCase))
                    return new AskedPlugin(plugin, command.Keyword, query[(colon + 1)..].Trim());
            }
        }

        return null;
    }

    /// <summary>What it has for what was typed. Slow, and not for the UI thread.</summary>
    public PluginReply Ask(AskedPlugin asked, Func<bool> stale)
    {
        if (asked.Typed.Length > PluginAnswer.LongestTyped) return Failed(asked.Plugin, "was not asked, because that is too long to hand over");

        return Run(asked.Plugin, PluginAnswer.Question(asked.Keyword, asked.Typed), Limit ?? AnswerLimit, stale,
            said => new PluginReply(PluginAnswer.Results(said)));
    }

    /// <summary>Tells it that a result was chosen which it wanted to hear about. Slow as well.</summary>
    public PluginReply Tell(Approval plugin, string keyword, string run) =>
        Run(plugin, PluginAnswer.Order(keyword, run), Limit ?? RunLimit, static () => false, said => new PluginReply([], PluginAnswer.Message(said)));

    private PluginReply Run(Approval plugin, byte[] line, TimeSpan limit, Func<bool> stale, Func<byte[], PluginReply> read)
    {
        // Switched off while it was waiting for its turn, or while it runs.
        bool Unwanted() => stale() || _stopped || !Active.Contains(plugin);
        if (Unwanted()) return new PluginReply([], Stopped: true);
        if (IsAdministrator) return Failed(plugin, "was not started, because Islet is running as administrator, and plug-ins never get that");

        try
        {
            using var files = PluginFiles.Hold(Path.Combine(folder, plugin.Folder));
            if (files.Fingerprint != plugin.Fingerprint) return Changed(plugin);

            var (program, commandLine) = Start(files.Folder, plugin.Run);
            var ran = PluginProcess.Run(program, commandLine, files.Folder, line, limit, PluginAnswer.MostBytes, Unwanted);

            return ran.Ending switch
            {
                Ending.Finished when ran.Output.Length == 0 && ran.ExitCode != 0 => Failed(plugin, $"ended with error {ran.ExitCode} and no answer"),
                Ending.Finished => read(ran.Output),
                Ending.Stopped => new PluginReply([], Stopped: true),
                Ending.TooLong => Failed(plugin, $"took more than {limit.TotalSeconds:0.#} seconds, so it was stopped"),
                Ending.TooMuch => Failed(plugin, $"said more than {PluginAnswer.MostBytes / 1024} KB, so it was stopped"),
                _ => Failed(plugin, ran.Error switch
                {
                    Elevation => "wants an administrator, which plug-ins never get",
                    NotAProgram or WrongProgram => "is not a program that runs on this computer",
                    _ => $"could not be started (error {ran.Error})",
                }),
            };
        }
        catch (PluginProblem problem) when (Active.Contains(plugin))
        {
            // Either what it said, or a folder that is not fit to be run from any more.
            return IsStillWhatItWas(plugin) ? Failed(plugin, "gave no answer Islet can use", problem.Message) : Changed(plugin);
        }
        catch (PluginProblem)
        {
            return new PluginReply([], Stopped: true);
        }
        catch (Exception ex)
        {
            Log.Write($"Palette: a plug-in could not be run ({ex.GetType().Name})");
            return Failed(plugin, ex is IOException or UnauthorizedAccessException
                ? "could not be run just now, because one of its files is in use or cannot be read"
                : "could not be run just now");
        }
    }

    private bool IsStillWhatItWas(Approval plugin)
    {
        try
        {
            using var files = PluginFiles.Hold(Path.Combine(folder, plugin.Folder));
            return files.Fingerprint == plugin.Fingerprint;
        }
        catch (PluginProblem)
        {
            return false;
        }
    }

    private PluginReply Changed(Approval plugin)
    {
        SwitchOff(plugin, changed: true);
        return new PluginReply([], Problem: $"\"{plugin.Name}\" has changed since you looked at it, so it is off now", IsOff: true);
    }

    /// <summary>Neither what was typed nor what it said goes in the log.</summary>
    private static PluginReply Failed(Approval plugin, string how, string detail = "") =>
        new([], Message: detail, Problem: $"\"{plugin.Name}\" {how}");

    // ---- one of them ----

    private static PluginManifest Manifest(PluginFiles files)
    {
        if (!files.Has(PluginManifest.FileName)) throw new PluginProblem($"There is no {PluginManifest.FileName} in it.");

        var manifest = PluginManifest.Read(files.Contents(PluginManifest.FileName, PluginManifest.LargestFile));
        return files.Has(manifest.Run) ? manifest : throw new PluginProblem($"\"{PlainText.Line(manifest.Run, 60)}\", which it says to run, is not in its folder.");
    }

    /// <summary>
    /// What is started, whole paths and all. For a script that is the PowerShell that comes
    /// with Windows, from Windows' own folder and not from wherever PATH leads.
    ///
    /// The policy that keeps scripts from running is set aside for this one, because the
    /// person has just been shown it and said yes. One set by whoever runs the computer
    /// goes above it and still holds.
    /// </summary>
    internal static (string Program, string CommandLine) Start(string path, string run)
    {
        var whole = Path.Combine(path, run);
        if (!PluginManifest.IsScript(run)) return (whole, $"\"{whole}\"");

        var powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        return (powershell, $"\"{powershell}\" -NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{whole}\"");
    }

    private static bool Same(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
}
