// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;

namespace Islet.Core;

/// <summary>
/// A module with things somebody might want to do by name: start a focus block, open
/// the mixer, put the window in front into half the screen.
///
/// Optional, and separate from <see cref="IModule"/>, because most of what a module
/// does is not a command. Nothing here knows who is asking: the command palette is
/// the first to, and a module that implements this does not depend on it.
/// </summary>
public interface IOffersCommands : IModule
{
    /// <summary>
    /// What can be done right now, in the words that are true right now: "Pause the
    /// focus block" while one is running, "Start a focus block" when none is.
    ///
    /// Called on the UI thread each time a list is about to be shown, only while the
    /// module is running, and the answer is thrown away when the list closes. So it
    /// must be quick. Read fields; do not ask a monitor, a radio or a folder. What
    /// can only be found out slowly belongs in <see cref="ModuleCommand.Run"/>.
    ///
    /// Titles and subtitles are drawn on a screen other people may be looking at, and
    /// are written nowhere else. Never put what somebody copied, typed, or saved as a
    /// replacement in one.
    /// </summary>
    IEnumerable<ModuleCommand> Commands();
}

/// <summary>
/// A module that understands something typed as it stands: "timer 90s". Optional, like
/// <see cref="IOffersCommands"/>, and for what no list could hold.
/// </summary>
public interface IAnswersTyping : IModule
{
    /// <summary>
    /// What to do about it, or null, which is nearly always the answer. Asked on the UI thread
    /// for every letter, so as quick as reading the text. Only for something that is certain:
    /// this comes first in the list, and Enter does it.
    /// </summary>
    ModuleCommand? Answer(string typed);
}

/// <summary>One thing a module offers to do.</summary>
public sealed record ModuleCommand
{
    /// <summary>
    /// Stable, and unique across Islet: start it with the module's own id. What was
    /// used last is remembered by this, so it stays the same when the title changes.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>What will happen, as an instruction.</summary>
    public required string Title { get; init; }

    public string Subtitle { get; init; } = string.Empty;

    /// <summary>A Segoe Fluent Icons glyph.</summary>
    public string Glyph { get; init; } = "\uE945";

    /// <summary>Other words people would look for this under, separated by spaces.</summary>
    public string Keywords { get; init; } = string.Empty;

    /// <summary>
    /// The question to ask first, or null for anything that can simply be done again
    /// to undo it. Part of the command rather than decoration: a non-null value means
    /// running it unasked destroys something or is awkward to take back.
    /// </summary>
    public string? Confirm { get; init; }

    /// <summary>
    /// True when running this puts a window of its own on screen, so that whatever
    /// offered the command knows to get out of the way first.
    /// </summary>
    public bool OpensWindow { get; init; }

    /// <summary>
    /// Does it, on the UI thread. Returns a short sentence to show, or null when what
    /// happened is plain to see.
    /// </summary>
    public required Func<ModuleCommandContext, string?> Run { get; init; }
}

/// <summary>What was going on when the list was opened.</summary>
/// <param name="WindowInFront">
/// The window the person was working in, or zero when there was none. By the time a
/// command runs the list has had the focus, so asking Windows what is in front would
/// name the list and not their work.
/// </param>
/// <param name="OpenPage">
/// Opens a page of the Islet window by its title, which for a module is its
/// <see cref="IModule.Name"/>. Null when there is no such window to open.
/// </param>
public readonly record struct ModuleCommandContext(IntPtr WindowInFront, Action<string>? OpenPage = null);

/// <summary>Asks the modules, and does not let one of them spoil it for the rest.</summary>
public static class ModuleCommands
{
    /// <summary>Slower than this and somebody is waiting for a window because of it.</summary>
    private const double SlowMs = 25;

    /// <summary>What the running modules make of something typed.</summary>
    public static List<ModuleCommand> Answers(IEnumerable<IModule> modules, Func<string, bool> isRunning, string typed)
    {
        ArgumentNullException.ThrowIfNull(modules);
        ArgumentNullException.ThrowIfNull(isRunning);

        var found = new List<ModuleCommand>();
        foreach (var module in modules)
        {
            if (module is not IAnswersTyping answering || !isRunning(module.Id)) continue;

            try
            {
                if (answering.Answer(typed) is { } answer) found.Add(answer);
            }
            catch (Exception ex)
            {
                // The sort of mistake and no more: its message may have what was typed in it.
                Log.Write($"commands: {module.Id} could not answer ({ex.GetType().Name})");
            }
        }

        return found;
    }

    /// <summary>
    /// Every command the running modules offer. A module that throws loses the ones
    /// it had not got to yet, and is named in the log; the others are unaffected.
    /// </summary>
    public static List<ModuleCommand> From(IEnumerable<IModule> modules, Func<string, bool> isRunning)
    {
        ArgumentNullException.ThrowIfNull(modules);
        ArgumentNullException.ThrowIfNull(isRunning);

        var found = new List<ModuleCommand>();
        var ids = new HashSet<string>(StringComparer.Ordinal);

        foreach (var module in modules)
        {
            if (module is not IOffersCommands offering || !isRunning(module.Id)) continue;

            var began = Stopwatch.GetTimestamp();

            try
            {
                foreach (var command in offering.Commands())
                {
                    if (ids.Add(command.Id)) found.Add(command);
                    else Log.Write($"commands: {module.Id} offered '{command.Id}', which is already taken");
                }
            }
            catch (Exception ex)
            {
                // Any module, any mistake: a list with one module missing is still a
                // list, and the alternative is a shortcut that appears to do nothing.
                Log.Write($"commands: {module.Id} could not list its commands ({ex.GetType().Name}: {ex.Message})");
            }

            var took = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
            if (took > SlowMs) Log.Write($"commands: {module.Id} took {took:n0} ms to list its commands");
        }

        return found;
    }
}
