// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.Palette.Answers;

namespace Islet.Modules.Palette;

/// <summary>
/// The palette itself: a search box and a list, over whatever you were doing.
///
/// Built once and then shown and hidden rather than created each time. Creating a
/// WPF window costs tens of milliseconds, which is exactly the delay that makes a
/// launcher feel slow, and it would also mean a new window handle every time —
/// so the shortcut's target would keep moving.
/// </summary>
public partial class PaletteWindow : Window
{
    private readonly PaletteSettings _settings;
    private readonly DispatcherTimer _closeAfterMessage;
    private readonly Func<PaletteHost?> _host;
    private readonly PortReadings _ports = new();

    private List<PaletteCommand> _catalogue = [];

    /// <summary>Set while a command is waiting for its confirmation.</summary>
    private PaletteCommand? _awaitingConfirmation;

    /// <summary>
    /// Set between Show() and the window really having focus, so the Deactivated
    /// that sometimes arrives during that handover does not close it again.
    /// </summary>
    private bool _opening;

    private bool _showingMessage;

    /// <summary>Set while a command that opens a window is on its way to doing so.</summary>
    private bool _handingOver;

    /// <summary>
    /// A closed WPF window can never be shown again, and one of the commands here
    /// switches the palette itself off.
    /// </summary>
    private bool _closed;

    public PaletteWindow(PaletteSettings settings, Func<PaletteHost?>? host = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _host = host ?? (() => null);

        InitializeComponent();

        _closeAfterMessage = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
        _closeAfterMessage.Tick += (_, _) => HidePalette();

        Query.TextChanged += (_, _) => OnQueryChanged();
        Results.PreviewMouseLeftButtonUp += OnResultClicked;
        Deactivated += (_, _) =>
        {
            if (!_opening) HidePalette();
        };
        Closed += (_, _) => _closed = true;
    }

    public bool IsOpen => IsVisible;

    public void Toggle()
    {
        if (IsVisible) HidePalette();
        else ShowPalette();
    }

    public void ShowPalette()
    {
        _opening = true;

        // Asked before anything here is shown, because afterwards it is this window.
        Load(GetForegroundWindow());

        // Shown invisibly first so that the layout pass has run and the height is
        // known before it is placed — otherwise it appears in one spot and jumps.
        Opacity = 0;
        Show();
        UpdateLayout();
        PlaceOnTheScreenInUse();
        Opacity = 1;

        Activate();
        TakeForeground();
        Query.Focus();
        Keyboard.Focus(Query);

        // Clear the guard once this message has been dealt with, by which point
        // the activation handover is over.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _opening = false);
    }

    /// <summary>Everything about opening that does not need a screen.</summary>
    internal void Load(IntPtr windowInFront)
    {
        _showingMessage = false;
        _handingOver = false;
        _awaitingConfirmation = null;
        _closeAfterMessage.Stop();

        // Rebuilt every time: half of these commands are toggles whose wording
        // depends on how the machine is set right now, and what the modules offer
        // depends on what they are in the middle of.
        Answering.Refresh();
        _catalogue = Commands.Build();
        if (_host() is { } host) _catalogue.AddRange(host.Commands(windowInFront));

        Query.Text = string.Empty;
        ResetFooter();
        Filter();
    }

    public void HidePalette()
    {
        _closeAfterMessage.Stop();
        _awaitingConfirmation = null;
        _showingMessage = false;
        if (IsVisible) Hide();

        // Nothing kept for a window nobody can see. The next opening asks again.
        _catalogue = [];
        _ports.Forget();
    }

    // ---- searching ----

    private void OnQueryChanged()
    {
        Placeholder.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        // Typing is an answer to the confirmation question, and the answer is no.
        if (_awaitingConfirmation is not null)
        {
            _awaitingConfirmation = null;
            ResetFooter();
        }

        Filter();
    }

    private void Filter()
    {
        var query = Query.Text.Trim();

        var results = Ranking.Rank(
            Commands.ForQuery(query, _settings.ConfirmRiskyCommands, _ports.Read),
            _catalogue,
            query,
            _settings.RecencyOf,
            _settings.MaxResults);

        Results.ItemsSource = results;
        Results.SelectedIndex = results.Count > 0 ? 0 : -1;

        var any = results.Count > 0;
        Results.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        Divider.Visibility = Visibility.Visible;
    }

    // ---- keys ----

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPreviewKeyDown(e);

        switch (e.Key)
        {
            case Key.Escape:
                if (_awaitingConfirmation is not null)
                {
                    _awaitingConfirmation = null;
                    ResetFooter();
                }
                else
                {
                    HidePalette();
                }

                e.Handled = true;
                return;

            case Key.Down:
                Move(1);
                e.Handled = true;
                return;

            case Key.Up:
                Move(-1);
                e.Handled = true;
                return;

            case Key.PageDown:
                Move(5);
                e.Handled = true;
                return;

            case Key.PageUp:
                Move(-5);
                e.Handled = true;
                return;

            case Key.Enter:
                Accept();
                e.Handled = true;
                return;

            default:
                return;
        }
    }

    private void Move(int by)
    {
        if (Results.Items.Count == 0) return;

        // Deliberately clamped rather than wrapped: wrapping from the last result
        // back to the first means holding Down never tells you that you have run out.
        var next = Math.Clamp(Results.SelectedIndex + by, 0, Results.Items.Count - 1);
        Results.SelectedIndex = next;
        Results.ScrollIntoView(Results.Items[next]);
    }

    private void OnResultClicked(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source) return;
        if (Results.ContainerFromElement(source) is not ListBoxItem container) return;

        Results.SelectedItem = container.DataContext;
        Accept();
        e.Handled = true;
    }

    /// <summary>What Enter does.</summary>
    internal void Accept()
    {
        if (_showingMessage || _handingOver) return;

        if (_awaitingConfirmation is { } pending)
        {
            _awaitingConfirmation = null;
            Execute(pending);
            return;
        }

        if (Results.SelectedItem is not PaletteCommand command) return;

        if (command.Confirm is { } question && _settings.ConfirmRiskyCommands)
        {
            _awaitingConfirmation = command;
            Footer.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
            Footer.Text = question + "    Enter to confirm · Esc to back out";
            return;
        }

        Execute(command);
    }

    private void Execute(PaletteCommand command)
    {
        if (!command.KeptOutOfRecent)
        {
            _settings.Remember(command.Id);
            _settings.Save();
        }

        if (!command.OpensWindow)
        {
            Finish(RunSafely(command));
            return;
        }

        // Invisible rather than hidden until the other window is up. Windows lets a
        // program bring a window to the front only while it is itself in front, so
        // hiding first would leave the mixer opening behind the browser.
        //
        // And after this key press has been dealt with, not during it: two of these
        // commands do not come back until somebody has finished with a dialog.
        _handingOver = true;
        Opacity = 0;
        Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            var outcome = RunSafely(command);
            _handingOver = false;
            HidePalette();

            // Only when it went wrong, or there was nothing to open after all.
            if (outcome.Message is not null && !_closed)
            {
                ShowPalette();
                Finish(outcome);
            }
        });
    }

    private static CommandOutcome RunSafely(PaletteCommand command)
    {
        try
        {
            return command.Run();
        }
        catch (Exception ex)
        {
            // A command that throws should say so in the palette rather than take
            // the whole tray process down with it.
            Log.Write($"Palette: '{command.Id}' threw — {ex}");
            return CommandOutcome.Say("That did not work: " + ex.Message);
        }
    }

    private void Finish(CommandOutcome outcome)
    {
        if (_closed) return;

        // Whatever it did may have changed what is listening.
        _ports.Forget();

        if (outcome.FillQuery is { } fill)
        {
            Query.Text = fill;
            Query.CaretIndex = fill.Length;
            Query.Focus();
            return;
        }

        if (outcome.Message is { } message)
        {
            _showingMessage = true;
            Footer.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            Footer.Text = message;
            _closeAfterMessage.Start();
            return;
        }

        HidePalette();
    }

    private void ResetFooter()
    {
        Footer.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
        Footer.Text = "↑ ↓ to move    Enter to run    Esc to close";
    }

    // ---- where it appears ----

    /// <summary>
    /// Centres on whichever screen the pointer is on, not on the primary one. On a
    /// laptop with an external monitor the primary screen is often the one you are
    /// not looking at, and a launcher that opens behind you is useless.
    /// </summary>
    private void PlaceOnTheScreenInUse()
    {
        var work = WorkAreaUnderCursor();
        var scale = VisualTreeHelper.GetDpi(this);

        var left = work.Left / scale.DpiScaleX;
        var top = work.Top / scale.DpiScaleY;
        var width = (work.Right - work.Left) / scale.DpiScaleX;
        var height = (work.Bottom - work.Top) / scale.DpiScaleY;

        // Vertically centred on a nominal height rather than the real one, so that
        // the window does not creep up the screen as results are typed away.
        const double NominalHeight = 430;

        Left = left + ((width - Width) / 2);
        Top = top + ((height - NominalHeight) / 2);
    }

    private static NativeRect WorkAreaUnderCursor()
    {
        const uint MonitorDefaultToNearest = 2;

        if (GetCursorPos(out var cursor))
        {
            var monitor = MonitorFromPoint(cursor, MonitorDefaultToNearest);
            if (monitor != IntPtr.Zero)
            {
                var info = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
                if (GetMonitorInfoW(monitor, ref info)) return info.rcWork;
            }
        }

        // No cursor position means no monitor to pick; the primary screen's work
        // area is the only sensible fallback and WPF already knows it.
        var fallback = SystemParameters.WorkArea;
        return new NativeRect
        {
            Left = (int)fallback.Left,
            Top = (int)fallback.Top,
            Right = (int)fallback.Right,
            Bottom = (int)fallback.Bottom,
        };
    }

    /// <summary>
    /// WPF's Activate() is a request, and Windows refuses it when the foreground
    /// window belongs to another process. It allows this one because the user just
    /// pressed a hot key that this process owns.
    /// </summary>
    private void TakeForeground()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero) SetForegroundWindow(handle);
    }

    // ---- interop ----

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int cbSize;
        public NativeRect rcMonitor;
        public NativeRect rcWork;
        public uint dwFlags;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out NativePoint point);

    [LibraryImport("user32.dll")]
    private static partial IntPtr MonitorFromPoint(NativePoint point, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();
}
