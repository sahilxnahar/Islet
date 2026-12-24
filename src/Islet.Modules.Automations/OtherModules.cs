// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Automations;

/// <summary>One command and whose it is.</summary>
internal readonly record struct Offer(IModule Module, ModuleCommand Command);

/// <summary>What looking for a rule's command came to.</summary>
/// <param name="Found">The command, to be run now, or null.</param>
/// <param name="Problem">Why it cannot be run, as a sentence, or null.</param>
/// <param name="Already">
/// It is there, and right now it does the opposite, or the next thing along. So the one the
/// rule asked for has nothing to do, and that is not a failure.
/// </param>
internal readonly record struct Lookup(ModuleCommand? Found, string? Problem, string? Already = null);

/// <summary>
/// The rest of Islet, as a rule sees it: what the other modules offer, by id. Never this
/// module's own commands, or a rule could run a rule.
/// </summary>
internal sealed class OtherModules(ModuleHost host, Action<string>? openPage, IModule self)
{
    internal Action<string>? OpenPage => openPage;

    /// <summary>A module was switched on or off.</summary>
    internal event Action<IModule>? StateChanged
    {
        add => host.StateChanged += value;
        remove => host.StateChanged -= value;
    }

    private IEnumerable<IModule> Others => host.Modules.Where(m => m != self && m is IOffersCommands);

    /// <summary>Everything the running modules offer now.</summary>
    internal List<Offer> All() =>
        [.. Others.SelectMany(m => ModuleCommands.From([m], host.IsRunning).Select(c => new Offer(m, c)))];

    /// <summary>The ones that offer commands when they are on, and are not.</summary>
    internal IReadOnlyList<string> SwitchedOff() =>
        [.. Others.Where(m => !host.IsRunning(m.Id)).Select(m => m.Name).Order(StringComparer.CurrentCulture)];

    /// <summary>
    /// The command a rule asks for, or what is in the way of it. By its id and nothing else:
    /// something with a similar name is something else.
    /// </summary>
    internal Lookup Find(Step step)
    {
        var name = step.ModuleName.Length > 0 ? step.ModuleName : step.Module;
        var module = Others.FirstOrDefault(m => m.Id == step.Module);

        if (module is null) return new Lookup(null, $"“{step.Title}” belongs to {name}, which this Islet does not have.");

        switch (host.StateOf(module.Id))
        {
            case ModuleState.Running: break;
            case ModuleState.Unavailable: return new Lookup(null, $"“{step.Title}” needs {module.Name}, which does not work on this PC.");
            case ModuleState.Failed: return new Lookup(null, $"“{step.Title}” needs {module.Name}, which could not start.");
            default: return new Lookup(null, $"“{step.Title}” needs {module.Name}, which is switched off.");
        }

        var command = ModuleCommands.From([module], host.IsRunning).Find(c => c.Id == step.Command);
        if (command is null) return new Lookup(null, $"{module.Name} does not offer “{step.Title}” at the moment.");

        if (!KnownCommands.MeansTheSame(step.Command, step.Title, command.Title))
        {
            return KnownCommands.AreBothWays(step.Command, step.Title, command.Title)
                ? new Lookup(null, null, $"“{step.Title}” had nothing to do: right now {module.Name} offers “{command.Title}”.")
                : new Lookup(null, $"“{step.Title}” is now called “{command.Title}”, which may be something else. Edit the rule and choose it again.");
        }

        // Asked now, not when the rule was written: the same command can need asking about one
        // minute and not the next.
        return command.Confirm is null
            ? new Lookup(command, null)
            : new Lookup(null, $"Islet asks before “{command.Title}”, and a rule never answers for you.");
    }
}
