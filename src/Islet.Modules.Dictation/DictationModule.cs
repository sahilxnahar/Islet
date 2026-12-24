// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.Dictation;

/// <summary>
/// Speech into text on this computer, typed where the cursor is.
///
/// Off until it is switched on. Switched on, it holds a few small objects and no timer, no
/// process and no microphone. The microphone is open from the shortcut to the end of the
/// sentence, and the engine runs in a process of its own that leaves soon after.
/// </summary>
public sealed partial class DictationModule : IModule, IConfigurableModule, IOffersCommands, IDisposable
{
    private const string EscapeId = "dictation.escape";

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private DictationOptions? _options;
    private EngineStore? _store;
    private DictationNotice? _notice;
    private DispatcherTimer? _timer;
    private bool _watching;

    public string Id => "dictation";

    public string Name => "Dictation";

    public string Description => "Speak, and it is typed where your cursor is. Your voice is turned into text on this computer and is never sent anywhere.";

    /// <summary>Off, because it opens the microphone.</summary>
    public bool EnabledByDefault => false;

    /// <summary>A microphone.</summary>
    private const string Glyph = "\uE720";

    // ---- the outside world, replaced by the checks ----

    internal IMicrophone Microphone { get; init; } = new Microphone();

    internal IDesk Desk { get; init; } = new Desk();

    internal Func<EngineStore, ISpeech> OpenSpeech { get; init; } = static store => new Speech(() => Speech.Program(store));

    internal Func<EngineStore> OpenStore { get; init; } = static () => new EngineStore();

    internal Func<TimeSpan>? Now { get; init; }

    /// <summary>False in the checks, which put no window on anybody's screen and take no key.</summary>
    internal bool ShowsNotice { get; init; } = true;

    // ---- what the page reads ----

    /// <summary>Null while the module is off.</summary>
    internal Dictation? Dictation { get; private set; }

    internal DictationOptions Options => _options ??= DictationOptions.Load();

    internal EngineStore Store => _store ??= OpenStore();

    internal event Action? Changed;

    // ---- the app ----

    public void Start()
    {
        if (Dictation is not null) return;

        Dictation = Now is null
            ? new Dictation(OpenSpeech(Store), Microphone, Desk, Options, Post)
            : new Dictation(OpenSpeech(Store), Microphone, Desk, Options, Post) { Now = Now };
        Dictation.Changed += OnChanged;
        _ = Store.IsReady;
        AddShortcuts();
        Changed?.Invoke();
    }

    public void Stop()
    {
        if (Dictation is null) return;

        RemoveShortcuts();
        Dictation.Dispose();
        Dictation.Changed -= OnChanged;
        Dictation = null;
        _notice?.Close();
        _notice = null;
        Watch(false);
        _timer?.Stop();
        _timer = null;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        Store.StopDownload();
        Stop();
    }

    public object CreateSettingsView() => new DictationSettingsView(this);

    private void Post(Action action) => _dispatcher.BeginInvoke(action);

    // ---- one dictation ----

    /// <summary>The shortcut and the palette.</summary>
    internal void Press(IntPtr window = 0, uint key = 0)
    {
        if (Dictation is not { } dictation) return;
        if (dictation.Stage != Stage.Listening)
        {
            if (Store.IsDownloading)
            {
                dictation.Refuse("The speech engine is still being downloaded.");
                return;
            }

            if (!Store.IsReady)
            {
                dictation.Refuse("There is no speech engine yet. The Dictation page in Islet downloads one.");
                return;
            }
        }

        dictation.Press(window == IntPtr.Zero ? null : Desk.From(window), key);
    }

    /// <summary>For the button that removes the engine: its files are in use until the process has gone.</summary>
    internal void RemoveEngine()
    {
        Dictation?.Cancel();
        Dictation?.LetEngineGo();
        Store.Remove();
    }

    private void OnChanged()
    {
        var dictation = Dictation!;
        var stage = dictation.Stage;

        if (stage == Stage.Idle)
        {
            _notice?.Close();
            _notice = null;
        }
        else if (_notice is not null)
        {
            _notice.Refresh();
        }
        else if (ShowsNotice)
        {
            _notice = new DictationNotice(dictation);
            _notice.Show();
        }

        Watch(stage is Stage.Listening or Stage.Working);
        if (dictation.NeedsTick)
        {
            _timer ??= new DispatcherTimer(DispatcherPriority.Input, _dispatcher);
            _timer.Tick -= OnTick;
            _timer.Tick += OnTick;
            _timer.Interval = stage == Stage.Listening ? TimeSpan.FromMilliseconds(50) : TimeSpan.FromSeconds(1);
            _timer.Start();
        }

        Changed?.Invoke();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        Dictation?.Tick();
        _notice?.Tick();
        if (Dictation is not { NeedsTick: true }) _timer?.Stop();
    }

    /// <summary>Escape is taken from other programs, and Windows is listened to, only while there is something to stop.</summary>
    private void Watch(bool on)
    {
        if (on == _watching) return;
        _watching = on;
        if (!ShowsNotice) return;

        if (on)
        {
            _ = HotKeys.Shared.Register(EscapeId, new HotKey(HotKeyModifiers.None, 0x1B), () => _dispatcher.BeginInvoke(() => Dictation?.Cancel()));
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.PowerModeChanged += OnPower;
        }
        else
        {
            HotKeys.Shared.Unregister(EscapeId);
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.PowerModeChanged -= OnPower;
        }
    }

    // Whoever locked the computer has left, and the microphone must not stay behind.
    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e) => _dispatcher.BeginInvoke(() => Dictation?.Cancel());

    private void OnPower(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) _dispatcher.BeginInvoke(() => Dictation?.Cancel());
    }
}
