// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.FolderRules;

/// <summary>
/// Rules that keep folders tidy: files like this, in that folder, are moved, renamed or sent to
/// the Recycle Bin.
///
/// Off by default, because it moves things nobody is holding. A rule does nothing until somebody
/// has seen a list of what it would do and switched it on, and everything it does can be undone
/// from the page, also after a restart.
/// </summary>
public sealed class FolderRulesModule : IModule, IWorkspaceModule, IConfigurableModule, IOffersCommands, IDisposable
{
    private RuleStore? _store;
    private History? _history;
    private Keeper? _keeper;
    private FolderNotice? _notice;
    private Action<string>? _openPage;

    public string Id => "folder-rules";

    public string Name => Tr("Folder rules");

    public string Description => Tr("Keeps folders such as Downloads tidy by rules you choose. You see what a rule would do before it does anything.");

    public bool EnabledByDefault => false;

    /// <summary>A folder with a line under it.</summary>
    public string Glyph => "\uE8DE";

    // ---- the outside world, replaced by the checks ----

    internal Func<Places> OpenPlaces { get; init; } = Places.OfThisPc;

    internal Func<IPace> OpenPace { get; init; } = static () => new WindowsPace();

    internal IRecycler Recycler { get; init; } = new Recycler();

    /// <summary>Null for the real notice.</summary>
    internal Action<string>? ShowNotice { get; init; }

    // ---- read the first time somebody looks or the module is switched on, and not before ----

    internal RuleStore Store
    {
        get
        {
            Open();
            return _store!;
        }
    }

    internal History History
    {
        get
        {
            Open();
            return _history!;
        }
    }

    internal IPace Pace => field ??= OpenPace();

    internal Keeper Keeper
    {
        get
        {
            if (_keeper is not null) return _keeper;
            _keeper = new Keeper(Store, History, OpenPlaces(), Recycler, Pace);
            _keeper.Changed += OnChanged;
            _keeper.Tidied += (rule, run) =>
            {
                if (Store.Tell) Say(Wording.Did(rule, run.Done), run);
            };
            _keeper.Asks += (rule, count) => Say(Wording.Asks(rule, count), null);
            return _keeper;
        }
    }

    private void Open()
    {
        if (_store is not null) return;
        _store = RuleStore.Load();

        // A rule that was on has a history, if only an empty one. Without it nobody knows which
        // files were dealt with, and a rule that renames would do it all again.
        var there = System.IO.File.Exists(History.FilePath);
        _history = History.Load();
        if (_history.WasDamaged || !there) _store.HistoryIsLost();
    }

    /// <summary>Anything the page shows may be different.</summary>
    internal event Action? Changed;

    internal bool IsOn { get; private set; }

    private void OnChanged() => Changed?.Invoke();

    /// <param name="openPage">Opens the Islet window at the page with this title. For the button in a notice.</param>
    public void Connect(Action<string> openPage) => _openPage = openPage;

    public void Start()
    {
        if (IsOn) return;
        IsOn = true;
        Keeper.Start();
        OnChanged();
    }

    public void Stop()
    {
        if (!IsOn) return;
        IsOn = false;
        _keeper?.Dispose();
        _notice?.Close();
        OnChanged();
    }

    public void Dispose() => Stop();

    public object CreateWorkspaceView() => new FolderRulesView(this);

    public object CreateSettingsView() => new FolderRulesSettingsView(this);

    // ---- changing the rules ----

    /// <summary>Kept, and does nothing.</summary>
    internal void SaveOff(FolderRule rule)
    {
        ForgetIfDifferent(rule);
        Store.Put(rule.Tidied() with { On = false });
        AfterChange(rule);
    }

    /// <summary>
    /// Somebody has seen what the rule would do now. Either that is done, or those files stay
    /// where they are for good and the rule is about new ones.
    /// </summary>
    internal void SwitchOn(FolderRule rule, Plan seen, bool doThem, Action<Lately>? done = null)
    {
        rule = rule.Tidied() with { On = true };
        ForgetIfDifferent(rule);
        if (!doThem) foreach (var step in seen.Steps) History.Handled(rule.Id, step.Id.ToString());
        if (!History.Save())
        {
            done?.Invoke(new Lately(Pace.UtcNow, Tr("Nothing was done, because Islet could not write down first what it was going to do."), 0, 0, 0));
            return;
        }

        Store.See(rule);
        Store.Put(rule);
        if (doThem && seen.Steps.Count > 0 && IsOn) Keeper.Do(rule, seen, how => done?.Invoke(how));
        AfterChange(rule);
    }

    internal void SwitchOff(FolderRule rule)
    {
        if (Store.Find(rule.Id) is not { } now) return;
        Store.Put(now with { On = false });
        AfterChange(rule);
    }

    internal void Remove(FolderRule rule)
    {
        Store.Remove(rule.Id);
        History.Forget(rule.Id);
        AfterChange(rule);
    }

    internal void Move(FolderRule rule, int by)
    {
        Store.Swap(rule.Id, by);
        AfterChange(rule);
    }

    private void ForgetIfDifferent(FolderRule rule)
    {
        if (Store.Find(rule.Id) is { } before && before.Substance != rule.Tidied().Substance) History.Forget(rule.Id);
    }

    private void AfterChange(FolderRule rule)
    {
        Keeper.Forget(rule.Id);
        Keeper.Refresh();
        OnChanged();
    }

    internal void Undo(Run run, Action<Run, IReadOnlyList<(Entry File, NoUndo Why)>>? done = null) => Keeper.Undo(run, (after, not) => done?.Invoke(after, not));

    // ---- telling ----

    private void Say(string text, Run? run)
    {
        if (ShowNotice is not null)
        {
            ShowNotice(text);
            return;
        }

        if (_notice is null)
        {
            _notice = new FolderNotice(UndoFromNotice, _openPage is null ? null : () => _openPage(Name));
            _notice.Closed += (_, _) => _notice = null;
            _notice.Say(text, run);
            _notice.Show();
        }
        else
        {
            _notice.Say(text, run);
        }
    }

    private void UndoFromNotice(Run run) => Undo(run, (after, not) => Say(Wording.Undone(after, not.Count), null));

    // ---- what the palette and the automations can ask for ----

    public IEnumerable<ModuleCommand> Commands()
    {
        if (!IsOn) yield break;

        yield return new ModuleCommand
        {
            Id = "folder-rules.now",
            Title = Tr("Tidy folders now"),
            Subtitle = Tr("By the rules that are switched on"),
            Glyph = Glyph,
            Keywords = TrKeywords("clean sort organise organize downloads files rules move"),
            Run = _ =>
            {
                if (Store.Active().Count == 0) return Tr("No rule is switched on.");
                Keeper.LookNow();
                return null;
            },
        };

        if (LastRun() is not { } last) yield break;
        yield return new ModuleCommand
        {
            Id = "folder-rules.undo",
            Title = Tr("Put back the files that were tidied last"),
            Subtitle = Wording.Of(last, Store.Find(last.Rule), Pace.UtcNow),
            Glyph = "\uE7A7",
            Keywords = TrKeywords("undo restore back folder rules files moved renamed recycled"),
            Run = _ =>
            {
                if (LastRun() is not { } run) return Tr("There is nothing to put back.");
                UndoFromNotice(run);
                return null;
            },
        };
    }

    internal Run? LastRun() => History.Runs.LastOrDefault(static r => r.Done > 0);
}
