// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.TextTools;

/// <summary>
/// Actions for the text that is selected in any program, and reading aloud.
///
/// Off until it is switched on. Switched on, it waits for a shortcut: no timer, no hook, no
/// window and no speech engine until there is something to do.
/// </summary>
public sealed partial class TextToolsModule : IModule, IConfigurableModule, IOffersCommands, IDisposable
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private TextToolsOptions? _options;
    private BarWindow? _window;
    private BarInput? _input;
    private DispatcherTimer? _leave;
    private MouseSelections? _selections;
    private ReadingNotice? _notice;
    private bool _drawn;
    private bool _watching;

    public string Id => "text-tools";

    public string Name => Tr("Text Tools");

    public string Description => Tr("Select text anywhere and press a shortcut: search for it, change its case, tidy it, count it, or have it read aloud.");

    /// <summary>Off, because it reads what is selected in other programs.</summary>
    public bool EnabledByDefault => false;

    private const string Glyph = "\uE8AC";

    // ---- the outside world, replaced by the checks ----

    internal IPc Pc { get; init; } = new Pc();

    internal Func<ISpeaker> OpenSpeaker { get; init; } = static () => new Sapi();

    internal Func<IReadOnlyList<Voice>> InstalledVoices { get; init; } = Voices.Installed;

    internal Action<string> Launch { get; init; } = static address =>
    {
        try
        {
            using var started = Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            // Not the address, which is made of what was selected.
            Log.Write($"text-tools: Windows could not open it ({ex.GetType().Name})");
        }
    };

    /// <summary>False in the checks, which put no window on anybody's screen and take no key.</summary>
    internal bool ShowsWindows { get; init; } = true;

    // ---- what the page and the windows read ----

    /// <summary>Null while the module is off.</summary>
    internal BarControl? Bar { get; private set; }

    internal Reader? Reader { get; private set; }

    internal TextToolsOptions Options => _options ??= TextToolsOptions.Load();

    internal event Action? Changed;

    // ---- the app ----

    public void Start()
    {
        if (Bar is not null) return;

        Reader = new Reader(OpenSpeaker, InstalledVoices, Options, action => _dispatcher.BeginInvoke(action));
        Reader.Changed += OnReading;
        Bar = new BarControl(Pc, new Grabber(Pc), Options, Launch, Reader.Start);
        Bar.Changed += OnBar;
        AddShortcuts();
        WatchMouse();
        Changed?.Invoke();
    }

    public void Stop()
    {
        if (Bar is null) return;

        RemoveShortcuts();
        Bar.Close();
        Bar.Changed -= OnBar;
        Bar = null;
        Reader!.Stop();
        Reader.Changed -= OnReading;
        Reader.Dispose();
        Reader = null;
        WatchMouse();
        Changed?.Invoke();
    }

    public void Dispose() => Stop();

    public object CreateSettingsView() => new TextToolsSettingsView(this);

    /// <summary>For the page: the bar comes by itself, or not any more.</summary>
    internal void ShowByItself(bool on)
    {
        Options.ShowByItself = on;
        Options.Save();
        WatchMouse();
    }

    private void WatchMouse()
    {
        var wanted = ShowsWindows && Bar is not null && Options.ShowByItself;
        if (wanted == _selections is not null) return;
        _selections?.Dispose();
        _selections = wanted ? new MouseSelections((x, y) => _ = Bar?.OfferAsync(x, y)) : null;
    }

    // ---- the bar ----

    private void OnBar()
    {
        var bar = Bar!;
        if (!ShowsWindows) return;
        if (bar.Stage is BarStage.Hidden or BarStage.Working)
        {
            CloseBar();
            return;
        }

        if (_window is not null && _drawn == (bar.Stage == BarStage.Choosing) && bar.Items.Count == _window.Frames.Count)
        {
            _window.Mark();
            if (bar.HasKeys) _input?.TakeKeys();
        }
        else
        {
            // Another kind of content is another window, and the keys may have changed with it.
            CloseBar();
            _drawn = bar.Stage == BarStage.Choosing;
            var window = _window = new BarWindow(bar);
            _ = GetCursorPos(out var mouse);
            window.PlaceBy(bar.Picked?.Where ?? [], (mouse.X, mouse.Y));
            window.Show();
            _input = new BarInput(bar.HasKeys, () => window.Covers, key => _dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                // From before this window, or after it.
                if (_window == window) Bar?.Press(key);
            }));
        }

        if (bar.GoesAfter is not { } time)
        {
            _leave?.Stop();
            return;
        }

        if (_leave is null)
        {
            _leave = new DispatcherTimer(DispatcherPriority.Background, _dispatcher);
            _leave.Tick += (_, _) =>
            {
                _leave!.Stop();
                if (Bar?.GoesAfter is not null) Bar.Close();
            };
        }

        _leave.Stop();
        _leave.Interval = time;
        _leave.Start();
    }

    private void CloseBar()
    {
        _leave?.Stop();
        _input?.Dispose();
        _input = null;
        _window?.Close();
        _window = null;
    }

    // ---- reading aloud ----

    /// <summary>
    /// Reads any text, for other parts of Islet. On the UI thread. Does nothing while the
    /// module is off. The text is not kept and not logged.
    /// </summary>
    public void ReadAloud(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Reader?.Start(text);
    }

    internal void SetSpeed(double speed)
    {
        Options.Speed = speed;
        Options.Save();
        Reader?.Again();
        Changed?.Invoke();
    }

    internal void OpenSpeechSettings() => Launch("ms-settings:speech");

    private void OnReading()
    {
        var state = Reader!.State;
        if (state == Reading.Nothing)
        {
            _notice?.Close();
            _notice = null;
        }
        else if (_notice is not null)
        {
            _notice.Refresh();
        }
        else if (ShowsWindows)
        {
            _notice = new ReadingNotice(this, Reader);
            _notice.Show();
        }

        Listen(state is Reading.Reading or Reading.Paused);
        Changed?.Invoke();
    }

    /// <summary>To Windows, only while something is read: whoever locks the computer has stopped listening.</summary>
    private void Listen(bool on)
    {
        if (on == _watching || !ShowsWindows) return;
        _watching = on;
        if (on)
        {
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.PowerModeChanged += OnPower;
        }
        else
        {
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.PowerModeChanged -= OnPower;
        }
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect) _dispatcher.BeginInvoke(() => Reader?.Pause());
    }

    private void OnPower(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) _dispatcher.BeginInvoke(() => Reader?.Pause());
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X, Y;
    }

    [LibraryImport("user32.dll")]
    private static partial int GetCursorPos(out Point point);
}
