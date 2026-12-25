// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;
using Islet.Modules.Palette.Search;

namespace Islet.Modules.Palette;

/// <summary>
/// The rest of Islet, as the palette sees it: the modules, a way to open a page, and
/// a way to remember that one was switched on or off.
///
/// Handed over by the app through <see cref="PaletteModule.Connect"/>, so that this
/// module knows none of the others and does not reach for a window it did not make.
/// </summary>
public sealed class PaletteHost
{
    /// <summary>
    /// Below an action, so that "clipboard" offers the history before the page about
    /// it, and the page before the switch that turns it off. By this much because a
    /// module's page always has its name in the title, and what it does often has it
    /// only among the keywords: "pomodoro" should start a focus block.
    /// </summary>
    internal const int PageWeight = -80, SwitchWeight = -95;

    private const string GlyphPage = "\uE713";
    private const string GlyphSwitch = "\uE7E8";

    private readonly ModuleHost _modules;
    private readonly Action<string> _openPage;
    private readonly Action<IModule, bool> _remember;

    /// <param name="modules">Every module, running or not.</param>
    /// <param name="openPage">Opens the Islet window at the page with this title.</param>
    /// <param name="remember">Saves that a module is now on or off, so it is still so tomorrow.</param>
    public PaletteHost(ModuleHost modules, Action<string> openPage, Action<IModule, bool> remember)
    {
        _modules = modules ?? throw new ArgumentNullException(nameof(modules));
        _openPage = openPage ?? throw new ArgumentNullException(nameof(openPage));
        _remember = remember ?? throw new ArgumentNullException(nameof(remember));
    }

    /// <summary>Titles of the pages that belong to the app rather than to a module.</summary>
    public IReadOnlyList<string> Pages { get; init; } = [];

    /// <summary>The module that keeps what was copied, on or off, if there is one.</summary>
    internal IPrivateHistory? History => _modules.Modules.OfType<IPrivateHistory>().FirstOrDefault();

    internal bool IsOn(IModule module) => _modules.IsRunning(module.Id);

    internal void OpenPage(string title) => _openPage(title);

    /// <summary>Everything there is to offer at this moment.</summary>
    /// <param name="windowInFront">What the person was working in when they asked.</param>
    internal List<PaletteCommand> Commands(IntPtr windowInFront)
    {
        var context = new ModuleCommandContext(windowInFront, _openPage);
        var found = new List<PaletteCommand>();

        foreach (var command in ModuleCommands.From(_modules.Modules, _modules.IsRunning)) found.Add(ToRow(command, context));

        // There when it is off as well, which is when somebody most needs telling.
        if (History is not null) found.Add(Clips.WayIn);

        foreach (var title in Pages) found.Add(Page(title, "A page of the Islet window", GlyphPage, weight: 0));

        foreach (var module in _modules.Modules)
        {
            var glyph = module is IWorkspaceModule tool ? tool.Glyph : GlyphPage;
            found.Add(Page(module.Name, module.Description, glyph, PageWeight));

            // The state the host recorded, not IsAvailable: some modules answer that
            // by asking the hardware, and this list is built while somebody waits.
            if (_modules.StateOf(module.Id) != ModuleState.Unavailable) found.Add(Switch(module));
        }

        return found;
    }

    /// <summary>What the modules make of the words as they stand: "timer 90s".</summary>
    internal List<PaletteCommand> Answers(string typed, IntPtr windowInFront)
    {
        var context = new ModuleCommandContext(windowInFront, _openPage);
        return [.. ModuleCommands.Answers(_modules.Modules, _modules.IsRunning, typed).Select(answer => ToRow(answer, context) with { KeptOutOfRecent = true })];
    }

    private static PaletteCommand ToRow(ModuleCommand command, ModuleCommandContext context) => new()
    {
        Id = command.Id,
        Title = command.Title,
        Subtitle = command.Subtitle,
        Glyph = command.Glyph,
        Keywords = command.Keywords,
        Confirm = command.Confirm,
        OpensWindow = command.OpensWindow,
        Run = () => Said(command.Run(context)),
    };

    private PaletteCommand Page(string title, string subtitle, string glyph, int weight) => new()
    {
        Id = "page." + title,
        Title = "Open " + title,
        Subtitle = subtitle,
        Glyph = glyph,
        Keywords = "page settings options configure " + subtitle,
        Weight = weight,
        OpensWindow = true,
        Run = () =>
        {
            _openPage(title);
            return CommandOutcome.Done;
        },
    };

    private PaletteCommand Switch(IModule module)
    {
        var running = _modules.IsRunning(module.Id);

        return new PaletteCommand
        {
            Id = "module." + module.Id,
            Title = $"Turn {module.Name} {(running ? "off" : "on")}",
            Subtitle = module.Description,
            Glyph = GlyphSwitch,
            Keywords = "enable disable switch start stop module " + module.Description,
            Weight = SwitchWeight,

            // The one switch that takes away the thing it was pressed in.
            Confirm = running && module is PaletteModule
                ? "Turn the palette off? It comes back from the tray menu or the Islet window."
                : null,
            Run = () => CommandOutcome.Say(Set(module, on: !running)),
        };
    }

    private string Set(IModule module, bool on)
    {
        if (on) _modules.Start(module);
        else _modules.Stop(module);

        // What happened, not what was asked for: a module that failed to start is
        // not one to try again at every sign-in.
        var running = _modules.IsRunning(module.Id);
        _remember(module, running);

        if (on && !running) return $"{module.Name} would not start. The log says why.";
        return $"{module.Name} is {(running ? "on" : "off")}.";
    }

    private static CommandOutcome Said(string? message) =>
        string.IsNullOrWhiteSpace(message) ? CommandOutcome.Done : CommandOutcome.Say(message);
}
