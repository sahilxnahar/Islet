// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Clipboard;

/// <summary>
/// The notice that goes up when a copied link has been rewritten.
///
/// <para><b>Why a toast, and why this one.</b> Changing what somebody copied is
/// defensible right up to the moment they notice it and had not been told — then it
/// stops being a feature and becomes the app doing something behind their back.
/// That ruled out the quiet options. A mark on the history entry is a good record
/// but nobody sees it unless they go looking, and the whole risk is in the gap
/// between the substitution and the user finding out. So the notice has to reach
/// them at the moment it happens, which means something on screen.</para>
///
/// <para>Both are here, doing different jobs: this toast is the <i>alert</i>, and
/// the badge on the history entry is the <i>record</i>. The toast names the
/// parameters that went, so the claim is checkable rather than a vague "cleaned",
/// and carries Undo, so the fastest possible reaction to "no, I wanted that link"
/// is one click in the place the user is already looking. After six seconds it is
/// gone and the history entry is the remaining trail.</para>
///
/// <para>What it must not do is interrupt. It never takes the foreground — not on
/// show, and not when the Undo button is clicked — because a notice that stole the
/// caret from whatever the user was typing into would be a far bigger interruption
/// than the thing it is reporting. That is <c>WS_EX_NOACTIVATE</c>, applied once
/// the handle exists; <c>ShowActivated="False"</c> alone covers the first case but
/// not the click.</para>
/// </summary>
public partial class CleanedLinkToast : Window
{
    private static readonly TimeSpan Linger = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan FadeOut = TimeSpan.FromMilliseconds(220);

    /// <summary>One at a time. A burst of copied links should not stack up a wall.</summary>
    private static CleanedLinkToast? _current;

    private readonly DispatcherTimer _life;
    private readonly CornerPlace _place;
    private Action? _undo;
    private double _scaleX = 1;
    private double _scaleY = 1;

    private CleanedLinkToast()
    {
        InitializeComponent();
        _place = new CornerPlace(MoveThere);

        _life = new DispatcherTimer(DispatcherPriority.Background) { Interval = Linger };
        _life.Tick += (_, _) => Dismiss();

        UndoButton.Click += (_, _) => RunUndo();
        MouseEnter += (_, _) => _life.Stop();
        MouseLeave += (_, _) => _life.Start();

        SourceInitialized += OnSourceInitialized;
    }

    /// <summary>
    /// Puts up the notice. Safe to call when no undo is available — the button is
    /// hidden rather than present and dead.
    /// </summary>
    /// <param name="removed">The parameter names taken out. Names only, never values.</param>
    /// <param name="undo">Restores the original to the clipboard, or null.</param>
    internal static void Show(IReadOnlyList<string> removed, Action? undo)
    {
        try
        {
            _current?.Dismiss();

            var toast = new CleanedLinkToast();
            _current = toast;

            toast.DetailText.Text = Describe(removed);
            toast._undo = undo;
            toast.UndoButton.Visibility = undo is null ? Visibility.Collapsed : Visibility.Visible;

            toast.PlaceBottomRight();
            toast.Show();
            toast._life.Start();
        }
        catch (Exception ex)
        {
            // A notice that cannot be shown must not take the copy down with it.
            Log.Write($"clipboard: could not show the cleaned-link notice ({ex.GetType().Name})");
        }
    }

    /// <summary>Takes any notice off the screen. Called when the module stops.</summary>
    internal static void CloseAny() => _current?.Dismiss();

    // ------------------------------------------------------------------

    private static string Describe(IReadOnlyList<string> removed)
    {
        if (removed.Count == 0) return "A tracking parameter was removed.";

        // Four names is as much as reads at a glance. Past that the count is the
        // useful part and the list is wallpaper.
        var names = removed.Count <= 4
            ? string.Join(", ", removed)
            : string.Join(", ", removed.Take(4)) +
              string.Create(CultureInfo.CurrentCulture, $" and {removed.Count - 4} more");

        var count = removed.Count == 1 ? "1 tracking parameter" :
            string.Create(CultureInfo.CurrentCulture, $"{removed.Count} tracking parameters");

        return $"{count} removed: {names}";
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;

        var style = NativeMethods.GetWindowLong(handle, NativeMethods.GwlExstyle);
        _ = NativeMethods.SetWindowLong(handle, NativeMethods.GwlExstyle,
            style | NativeMethods.WsExNoactivate | NativeMethods.WsExToolwindow);
    }

    /// <summary>
    /// Bottom right of the work area of whichever monitor the pointer is on, above
    /// the taskbar. The pointer is the best available guess at where the user is
    /// looking, and it is the same guess the history window makes.
    /// </summary>
    private void PlaceBottomRight()
    {
        const double Margin = 18;

        // SizeToContent means Width and Height are NaN until a measure pass has
        // run. Forcing one here is what makes the first placement right instead of
        // a window that appears and then jumps.
        Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = DesiredSize;

        if (!NativeMethods.GetCursorPos(out var cursor)) return;

        var monitor = NativeMethods.MonitorFromPoint(cursor, NativeMethods.MonitorDefaulttonearest);
        if (monitor == IntPtr.Zero) return;

        var info = new NativeMethods.MonitorInfo();
        info.cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MonitorInfo>();
        if (!NativeMethods.GetMonitorInfo(monitor, ref info)) return;

        var source = PresentationSource.FromVisual(this);
        var scaleX = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1.0;
        var scaleY = source?.CompositionTarget?.TransformFromDevice.M22 ?? 1.0;

        var work = info.rcWork;
        (_scaleX, _scaleY) = (scaleX, scaleY);

        // The corner, or next to whatever Islet has there already: the control for pasting in
        // order is up at the very moment links are copied.
        _place.Take(
            new ScreenRect(work.Left, work.Top, work.Right, work.Bottom),
            (int)Math.Ceiling(size.Width / scaleX),
            (int)Math.Ceiling(size.Height / scaleY),
            (int)Math.Round(Margin / scaleX));
        MoveThere();
    }

    private void MoveThere()
    {
        Left = _place.Spot.X * _scaleX;
        Top = _place.Spot.Y * _scaleY;
    }

    private void RunUndo()
    {
        var undo = _undo;
        _undo = null;

        try
        {
            undo?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Write($"clipboard: could not restore the original link ({ex.GetType().Name})");
        }

        // Say that it worked rather than just vanishing: an Undo button that closes
        // the window is indistinguishable from an Undo button that did nothing.
        DetailText.Text = "The original link is back on your clipboard.";
        UndoButton.Visibility = Visibility.Collapsed;
        FootnoteText.Text = string.Empty;

        _life.Stop();
        _life.Interval = TimeSpan.FromSeconds(2.5);
        _life.Start();
    }

    private void Dismiss()
    {
        _life.Stop();

        if (!IsVisible)
        {
            Finish();
            return;
        }

        var fade = new DoubleAnimation(0, FadeOut);
        fade.Completed += (_, _) => Finish();
        BeginAnimation(OpacityProperty, fade);
    }

    private void Finish()
    {
        if (ReferenceEquals(_current, this)) _current = null;

        BeginAnimation(OpacityProperty, null);
        _place.Leave();
        Close();
    }
}
