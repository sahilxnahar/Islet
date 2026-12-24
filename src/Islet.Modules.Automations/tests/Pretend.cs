// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Automations.Tests;

/// <summary>A PC with a cable to pull out, a clock to move and programs to start.</summary>
internal sealed class FakePc : IPc
{
    /// <summary>A Wednesday, at noon in London in winter, where the clock on the wall is UTC.</summary>
    internal static readonly DateTime Noon = new(2026, 1, 14, 12, 0, 0, DateTimeKind.Utc);

    private readonly List<OpenApp> _apps = [];
    private TimeSpan? _ring;
    private TimeSpan _touched;
    private int _nextWindow = 100;

    public TimeSpan Elapsed { get; private set; } = TimeSpan.FromHours(3);

    /// <summary>What the clock on the wall says apart from time passing.</summary>
    internal DateTime ClockAtStart { get; set; } = Noon - TimeSpan.FromHours(3);

    public DateTime UtcNow => ClockAtStart + Elapsed;

    public TimeZoneInfo Zone { get; set; } = TimeZoneInfo.FindSystemTimeZoneById("GMT Standard Time");

    public TimeSpan Idle => Elapsed - _touched;

    public bool IsScreenHeldOn { get; set; }

    public BatteryStatus Power { get; set; } = Battery(80, PowerSource.Mains);

    public IReadOnlyList<OpenApp> OpenApps() => [.. _apps];

    internal OpenApp? InFront { get; set; } = new OpenApp("", default);

    public OpenApp? Front() => InFront;

    internal HashSet<string> WithoutAWindow { get; } = [];

    public bool IsRunning(string key) => _apps.Exists(a => a.Key == key) || WithoutAWindow.Contains(key);

    public IReadOnlyList<Thing> Monitors { get; set; } = [new("LAPTOP", "Built-in")];

    public IReadOnlyList<Thing> SoundDevices { get; set; } = [new("SPEAKERS", "Speakers")];

    public string Wifi { get; set; } = "Home";

    internal IntPtr Beneath { get; set; } = 7;

    public IntPtr WindowInFront(bool beneathIslet) => beneathIslet ? Beneath : InFront?.Window ?? IntPtr.Zero;

    public bool Belongs(IntPtr window, string key) => _apps.Exists(a => a.Key == key && a.Window == window);

    internal Source Listening { get; private set; }

    public void Listen(Source wanted) => Listening = wanted;

    public event Action<Source>? Changed;

    /// <summary>Whether a timer is set.</summary>
    internal bool HasTimer => _ring is not null;

    internal TimeSpan? RingsIn => _ring - Elapsed;

    /// <summary>How often the timer went off, which is what waiting costs.</summary>
    internal int Rings { get; private set; }

    public void RingIn(TimeSpan? time) => _ring = Elapsed + time;

    public event Action? Rang;

    internal bool IsDisposed { get; private set; }

    public void Dispose() => IsDisposed = true;

    // ---- what the checks do to it ----

    internal static BatteryStatus Battery(int percent, PowerSource source) =>
        new() { HasBattery = true, PercentRemaining = percent, Source = source };

    /// <summary>Windows says something changed there, to whoever asked to be told.</summary>
    internal void Say(Source what)
    {
        if (Listening.HasFlag(what)) Changed?.Invoke(what);
    }

    /// <summary>Time passes, with the timer going off when it should.</summary>
    internal void Pass(TimeSpan time)
    {
        var end = Elapsed + time;
        for (var turns = 0; _ring is { } at && at <= end; turns++)
        {
            if (turns > 100_000) throw new InvalidOperationException("The timer goes round for ever.");
            if (at > Elapsed) Elapsed = at;
            Ring();
        }

        Elapsed = end;
    }

    internal void Pass(double seconds) => Pass(TimeSpan.FromSeconds(seconds));

    private void Ring()
    {
        _ring = null;
        Rings++;
        Rang?.Invoke();
    }

    /// <summary>Time passes and nothing runs. Then Windows says so, and a timer that is overdue goes off.</summary>
    internal void Sleep(TimeSpan time, bool timerFirst = false)
    {
        Elapsed += time;
        if (timerFirst && _ring <= Elapsed) Ring();
        Say(Source.Wake);
        if (_ring <= Elapsed) Ring();
    }

    internal void Touch() => _touched = Elapsed;

    internal void Plug(bool into)
    {
        Power = Battery(Power.PercentRemaining, into ? PowerSource.Mains : PowerSource.Battery);
        Say(Source.Cable);
    }

    internal void Charge(int percent)
    {
        Power = Battery(percent, Power.Source);
        Say(Source.Battery);
    }

    internal IntPtr StartApp(string key, bool toTheFront = true)
    {
        var app = new OpenApp(key, (IntPtr)_nextWindow++);
        _apps.Add(app);
        if (toTheFront) InFront = app;
        Say(Source.Windows);
        return app.Window;
    }

    internal void CloseApp(string key)
    {
        _apps.RemoveAll(a => a.Key == key);
        if (InFront?.Key == key) InFront = new OpenApp("", default);
        Say(Source.Windows);
    }

    internal void Bring(string key)
    {
        InFront = _apps.Find(a => a.Key == key);
        Say(Source.Windows);
    }
}

/// <summary>Another module, whose commands only write down that they were run.</summary>
internal sealed class FakeModule(string id, string name) : IModule, IOffersCommands
{
    public string Id => id;

    public string Name => name;

    public string Description => "";

    public bool EnabledByDefault => true;

    public bool IsAvailable { get; init; } = true;

    public string? UnavailableReason => IsAvailable ? null : "No.";

    internal bool FailsToStart { get; init; }

    internal List<ModuleCommand> Offers { get; } = [];

    /// <summary>What was run, in order, and on which window.</summary>
    internal List<(string Title, IntPtr Window)> Ran { get; } = [];

    /// <summary>Something else to happen when a command runs.</summary>
    internal Action<string>? OnRun { get; set; }

    public void Start()
    {
        if (FailsToStart) throw new InvalidOperationException("No.");
    }

    public void Stop()
    {
    }

    public IEnumerable<ModuleCommand> Commands() => Offers;

    internal FakeModule With(string command, string title, string? confirm = null, string? says = null, string keywords = "")
    {
        Offers.Add(Make(command, title, confirm, says, keywords));
        return this;
    }

    internal ModuleCommand Make(string command, string title, string? confirm = null, string? says = null, string keywords = "") => new()
    {
        Id = command,
        Title = title,
        Confirm = confirm,
        Keywords = keywords,
        Run = context =>
        {
            Ran.Add((title, context.WindowInFront));
            OnRun?.Invoke(command);
            return says;
        },
    };
}

/// <summary>Opens nothing. Answers at once, or when told to.</summary>
internal sealed class FakeOpener : IOpener
{
    internal List<string> Opened { get; } = [];

    internal List<string> LookedAt { get; } = [];

    /// <summary>What is wrong with a path.</summary>
    internal Dictionary<string, string> Problems { get; } = [];

    /// <summary>Goes wrong only when it is really opened.</summary>
    internal string? FailsWith { get; set; }

    internal Action<string>? OnOpen { get; set; }

    /// <summary>Not null to keep the answers back, as a drive that has gone to sleep does.</summary>
    internal Queue<Action>? Later { get; set; }

    public void Open(string path, Action<string?> done)
    {
        Opened.Add(path);
        OnOpen?.Invoke(path);
        Answer(() => done(FailsWith));
    }

    public void Look(string path, Action<string?> done)
    {
        LookedAt.Add(path);
        Answer(() => done(Problems.GetValueOrDefault(path)));
    }

    private void Answer(Action answer)
    {
        if (Later is null) answer();
        else Later.Enqueue(answer);
    }
}

/// <summary>All of it put together the way the app does, with the real host.</summary>
internal sealed class Bench : IDisposable
{
    internal FakePc Pc { get; } = new();

    internal ModuleHost Host { get; } = new();

    internal FakeModule Lamp { get; } = new FakeModule("lamp", "Lamp").With("lamp.on", "Light the lamp").With("lamp.off", "Put the lamp out", says: "It is dark.");

    internal FakeOpener Opener { get; } = new();

    internal List<string> Notices { get; } = [];

    internal AutomationsModule Module { get; }

    internal Bench(params FakeModule[] others)
    {
        // Every bench is a PC on which this was never used.
        Clear();
        Module = new AutomationsModule
        {
            OpenPc = () => Pc,
            Opener = Opener,
            ShowNotice = Notices.Add,
            OpenAppsByName = () => [("notepad.exe", "Notepad"), ("code.exe", "Visual Studio Code")],
        };
        Host.Register(Lamp);
        foreach (var other in others) Host.Register(other);
        Host.Register(Module);
        Module.Connect(Host, _ => { });
        Host.StartAll();
    }

    internal Engine Engine => Module.Engine!;

    /// <summary>A rule that is on, and lights the lamp unless it is told to do something else.</summary>
    internal Rule Add(Trigger when, Conditions? also = null, params Step[] steps)
    {
        var rule = new Rule { On = true, When = when, If = also ?? new Conditions(), Do = steps.Length > 0 ? steps : [Light] }.Tidied();
        Module.Put(rule);
        return rule;
    }

    internal Rule Add(Happening on, params Step[] steps) => Add(new Trigger { On = on }, null, steps);

    internal static Step Light => new() { Do = StepKind.Command, Module = "lamp", ModuleName = "Lamp", Command = "lamp.on", Title = "Light the lamp" };

    internal static Step Dark => new() { Do = StepKind.Command, Module = "lamp", ModuleName = "Lamp", Command = "lamp.off", Title = "Put the lamp out" };

    internal static Step Notice(string text) => new() { Do = StepKind.Notice, Text = text };

    internal static Step Opens(string path) => new() { Do = StepKind.Open, Path = path };

    /// <summary>How often the lamp was lit since this was last asked.</summary>
    internal int Lit()
    {
        var times = Lamp.Ran.Count(r => r.Title == "Light the lamp");
        Lamp.Ran.Clear();
        return times;
    }

    internal string Row(Rule rule) => Standing.Of(Module, Module.Store.Find(rule.Id)!, new Dictionary<string, string?>()).Text;

    public void Dispose()
    {
        Host.StopAll();
        Clear();
    }

    private static void Clear()
    {
        foreach (var file in System.IO.Directory.Exists(Log.Directory) ? System.IO.Directory.GetFiles(Log.Directory, "automations*") : [])
            System.IO.File.Delete(file);
    }
}
