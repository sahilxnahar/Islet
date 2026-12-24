// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Controls;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Automations;

/// <summary>
/// Rules of the form "when this happens, if this is also true, do these things".
///
/// Off by default, because it does things nobody pressed a button for. With no rule switched on
/// it holds the list of rules and nothing else: no hook, no timer and nothing listened to.
/// </summary>
public sealed partial class AutomationsModule : IModule, IWorkspaceModule, IConfigurableModule, IOffersCommands, IDisposable
{
    private RuleStore? _store;
    private RunLog? _log;
    private IPc? _pc;
    private RuleNotice? _notice;

    public string Id => "automations";

    public string Name => "Automations";

    public string Description => "When something happens on this PC, do something about it. You choose both from lists.";

    public bool EnabledByDefault => false;

    /// <summary>Two arrows going round: one thing leads to another.</summary>
    public string Glyph => "\uE895";

    // ---- the outside world, replaced by the checks ----

    internal Func<IPc> OpenPc { get; init; } = static () => new WindowsPc();

    internal IOpener Opener { get => field ??= new Opener(); init; }

    /// <summary>Null for the real notice.</summary>
    internal Action<string>? ShowNotice { get; init; }

    // ---- what the page reads ----

    /// <summary>Null while the module is off.</summary>
    internal Engine? Engine { get; private set; }

    /// <summary>The rest of Islet, or null until <see cref="Connect"/>.</summary>
    internal OtherModules? Others { get; private set; }

    /// <summary>Read the first time somebody looks or the module is switched on, and not before.</summary>
    internal RuleStore Store => _store ??= RuleStore.Load();

    internal RunLog Runs => _log ??= RunLog.Load();

    /// <summary>For the page to ask what is plugged in. It listens to nothing unless there is an engine.</summary>
    internal IPc Pc => _pc ??= OpenPc();

    /// <summary>For the list of apps to choose from. Reads what each program calls itself from its file.</summary>
    internal Func<List<(string Key, string Name)>> OpenAppsByName { get; init; } = static () => new Apps().OpenByName();

    /// <summary>Anything the page shows may be different.</summary>
    internal event Action? Changed;

    // ---- the app ----

    /// <summary>
    /// Introduces the other modules, whose commands a rule can run. Called once, before anything
    /// is started.
    /// </summary>
    /// <param name="openPage">Opens the Islet window at the page with this title.</param>
    public void Connect(ModuleHost host, Action<string>? openPage)
    {
        ArgumentNullException.ThrowIfNull(host);
        Others = new OtherModules(host, openPage, this);
    }

    /// <summary>
    /// Islet has started, and every module with it. Called once by the app. Not the same as
    /// <see cref="Start"/>, which is also somebody switching this on in the afternoon.
    /// </summary>
    public void IsletStarted() => Engine?.IsletStarted();

    public void Start()
    {
        if (Engine is not null) return;

        Engine = new Engine(Pc, Others, Opener, ShowNotice ?? Say, Store, Runs);
        Engine.Changed += OnChanged;
        OnChanged();
    }

    public void Stop()
    {
        if (Engine is null) return;

        Engine.Changed -= OnChanged;
        Engine.Dispose();
        Engine = null;
        _pc = null;
        _notice?.Close();
        OnChanged();
    }

    public void Dispose() => Stop();

    public object CreateWorkspaceView() => new AutomationsView(this);

    public object CreateSettingsView() => new AutomationsSettingsView();

    private void OnChanged() => Changed?.Invoke();

    private void Say(string text)
    {
        if (_notice is null)
        {
            _notice = new RuleNotice(() => Pc.Idle);
            _notice.Closed += (_, _) => _notice = null;
            _notice.Say(text);
            _notice.Show();
        }
        else
        {
            _notice.Say(text);
        }
    }

    /// <summary>For the checks: the files as they are now, as after a restart. While it is off.</summary>
    internal void ReadAgain() => (_store, _log) = (null, null);

    // ---- changing the rules ----

    /// <summary>Written or edited here, so whatever it opens was chosen on this PC.</summary>
    internal void Put(Rule rule)
    {
        Store.Allow(rule);
        Store.Put(rule);

        // Edited, so what stopped it before may be mended.
        if (Engine is null) ClearStopped(rule.Id);
        else Engine.StartAgain(rule.Id);
        OnChanged();
    }

    internal void Switch(Rule rule, bool on)
    {
        if (Store.Find(rule.Id) is not { } now || now.On == on) return;
        Store.Put(now with { On = on });

        // Off and on again is what people try first with anything that has stopped.
        if (on && Engine is not null) Engine.StartAgain(rule.Id);
        else if (on) ClearStopped(rule.Id);
        else Engine?.Refresh();
        OnChanged();
    }

    /// <summary>Somebody was shown what a rule from somewhere else opens, and said yes.</summary>
    internal void Allow(Rule rule)
    {
        Store.Allow(rule);
        Store.Save();
        Engine?.Refresh();
        OnChanged();
    }

    internal void StartAgain(Rule rule)
    {
        if (Engine is null) ClearStopped(rule.Id);
        else Engine.StartAgain(rule.Id);
        OnChanged();
    }

    internal void Remove(Rule rule)
    {
        Store.Remove(rule.Id);
        if (Engine is null) Runs.Forget(rule.Id);
        else Engine.Forget(rule.Id);
        OnChanged();
    }

    private void ClearStopped(Guid rule)
    {
        if (Runs.Of(rule) is { Stopped.Length: > 0 } run) Runs.Put(rule, run with { Stopped = "" });
    }

    // ---- what the palette can ask for ----

    /// <summary>
    /// One for each rule, switched on or not. A rule is never offered these, so that a rule
    /// cannot run a rule: see <see cref="OtherModules"/>.
    /// </summary>
    public IEnumerable<ModuleCommand> Commands()
    {
        if (Engine is not { } engine) yield break;

        foreach (var rule in Store.Rules)
        {
            yield return new ModuleCommand
            {
                Id = $"automations.run.{rule.Id:N}",
                Title = "Run " + Wording.NameOf(rule),
                Subtitle = rule.Name.Length > 0 ? "A rule of yours, run now whatever its conditions say" : "Run now, whatever its conditions say",
                Glyph = Glyph,
                Keywords = "automation rule trigger when if then",
                Run = context => Store.Find(rule.Id) is { } still ? engine.RunByHand(still, context.WindowInFront) : "That rule is no longer there.",
            };
        }
    }
}

/// <summary>What rules never do. There is nothing to set: the rules are on the other half of the page.</summary>
internal sealed class AutomationsSettingsView : UserControl
{
    internal AutomationsSettingsView()
    {
        var page = new StackPanel();
        Content = page;

        Card("WHAT A RULE NEVER DOES",
            "It never answers a question for you. Some things in Islet ask first, such as forgetting the clipboard history, because " +
            "they cannot be undone. Nobody may be there to answer when a rule runs, so those are not in the list to choose from, and " +
            "a rule that meets one stops and says so.",
            "It never starts anything as administrator, and opens nothing at all while Islet itself runs as administrator.",
            "It never opens anything on this PC that was not chosen or allowed on this PC. A rule from a backup that opens something, " +
            "or that switches on the camera, the microphone or a recording, waits here until you allow it.",
            "If part of a rule is missing, such as a feature that is switched off, the whole rule does nothing and says why. It never " +
            "tries something similar instead.");

        Card("RULES THAT GO ROUND IN CIRCLES",
            "What a rule does can set the same rule off again. For five seconds after each step, whatever that step may have caused does " +
            "not run the rule a second time.",
            $"A rule that goes off more than {LoopGuard.MostInAMinute} times in a minute, {LoopGuard.MostInAnHour} times in an hour, or " +
            $"{LoopGuard.MostAlone} times in an hour with nobody at the PC is stopped. Its row says so, with a button to start it again.");

        Card("WHAT IT CAN AND CANNOT NOTICE",
            "Apps are noticed by their windows. A program that starts without one is not noticed, and one that goes to the tray when you " +
            "close it counts as closed.",
            "Changes to the cable, the monitors, the sound devices and Wi-Fi count once they have lasted two or three seconds.",
            "Nothing here wakes the PC. A time of day that goes by while it is asleep, or while Islet is closed, is not made up for later.",
            "A film or a call that keeps the screen on counts as somebody being there.",
            "Conditions are looked at once, when the rule is set off, and not again after a wait.");

        void Card(string heading, params string[] lines)
        {
            var card = Look.Card(page, heading);
            foreach (var line in lines) card.Children.Add(Look.Hint(line));
        }
    }
}
