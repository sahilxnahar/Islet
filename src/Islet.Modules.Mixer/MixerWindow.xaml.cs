// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Islet.Core;
using Islet.Core.Audio;

namespace Islet.Modules.Mixer;

/// <summary>
/// The per-app volume mixer: what Windows' own volume flyout should have been.
///
/// Rows are reused rather than rebuilt on every tick. Rebuilding the list once a
/// second would throw away the slider you are in the middle of dragging, which is
/// the single most annoying thing a mixer can do.
/// </summary>
public partial class MixerWindow : Window
{
    private readonly DispatcherTimer _tick;

    // Frozen and shared: the old code built two new brushes on every tick, and an
    // unfrozen brush makes WPF watch it for changes it will never get.
    private static readonly SolidColorBrush MutedBrush =
        CreateFrozen(Color.FromRgb(0xF8, 0x71, 0x71));

    private static readonly SolidColorBrush NormalBrush =
        CreateFrozen(Color.FromRgb(0xB9, 0xC1, 0xD1));

    private static SolidColorBrush CreateFrozen(Color colour)
    {
        var brush = new SolidColorBrush(colour);
        brush.Freeze();
        return brush;
    }
    private readonly Dictionary<uint, SessionRow> _rows = [];
    private bool _dragging;
    private bool _updating;
    private bool _hasBeenFocused;

    public MixerWindow()
    {
        InitializeComponent();

        _tick = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(900),
        };
        _tick.Tick += (_, _) => Refresh();

        MasterSlider.ValueChanged += (_, e) =>
        {
            if (_updating) return;
            AudioMixer.SetMasterVolume((float)e.NewValue);
            MasterValue.Text = Percent(e.NewValue);
        };

        MasterSlider.PreviewMouseDown += (_, _) => _dragging = true;
        MasterSlider.PreviewMouseUp += (_, _) => _dragging = false;

        MasterMute.Click += (_, _) =>
        {
            AudioMixer.SetMasterMute(!AudioMixer.MasterMuted());
            Refresh();
        };

        Loaded += (_, _) =>
        {
            Refresh();
            _tick.Start();
        };

        // Close-on-click-away, but only once the window has actually held focus.
        // Without the guard, showing it while another app is busy taking focus
        // back makes it vanish in the same frame it appeared.
        Activated += (_, _) => _hasBeenFocused = true;
        Deactivated += (_, _) =>
        {
            if (_hasBeenFocused) Hide();
        };
        // Apps come and go while the mixer is open, so its height changes under
        // it; keep the bottom edge pinned rather than letting it grow downwards
        // off the screen.
        SizeChanged += (_, _) =>
        {
            if (IsVisible) Reposition();
        };


        // The window is hidden, not closed, so without this the tick kept running
        // for the rest of the session after the first time the mixer was opened —
        // enumerating every audio session over COM, 900 ms apart, behind a window
        // nobody could see. Measured at 5.5 ms a go.
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true)
            {
                Refresh();
                _tick.Start();
            }
            else
            {
                _tick.Stop();
            }
        };
        Closed += (_, _) => _tick.Stop();
    }

    /// <summary>Puts the window near the tray, where a volume flyout belongs.</summary>
    public void ShowNearTray()
    {
        _hasBeenFocused = false;

        // Invisible for the one frame between appearing and being placed, so the
        // window does not flash at WPF's default position first.
        Opacity = 0;

        // Position AFTER showing. With SizeToContent the height is not known
        // until WPF has laid the window out, and measuring a window that has
        // never been rendered yields zero — which silently parks the whole
        // thing just below the bottom of the screen.
        Show();
        Activate();

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Reposition);
    }

    private void Reposition()
    {
        var work = SystemParameters.WorkArea;
        var height = ActualHeight > 0 ? ActualHeight : 320;

        Left = work.Right - ActualWidth - 12;
        Top = Math.Max(work.Top + 12, work.Bottom - height - 12);
        Opacity = 1;
    }

    private static string Percent(double value) =>
        Math.Round(value * 100).ToString("0", CultureInfo.CurrentCulture) + "%";

    private void Refresh()
    {
        if (_dragging) return;

        _updating = true;
        try
        {
            MasterSlider.Value = AudioMixer.MasterVolume();
            MasterValue.Text = Percent(MasterSlider.Value);
            // One COM round-trip, not two: MasterMuted() was being asked twice
            // per tick, and each ask costs about 0.4 ms.
            var muted = AudioMixer.MasterMuted();
            MasterMute.Content = muted ? "" : "";
            MasterMute.Foreground = muted ? MutedBrush : NormalBrush;
            var sessions = AudioMixer.Sessions();
            var seen = new HashSet<uint>();

            foreach (var session in sessions)
            {
                seen.Add(session.ProcessId);

                if (!_rows.TryGetValue(session.ProcessId, out var row))
                {
                    row = new SessionRow(
                        session.ProcessId,
                        (Style)FindResource("Slim"),
                        (Style)FindResource("IconButton"));
                    _rows[session.ProcessId] = row;
                    SessionList.Children.Add(row.Root);
                }

                row.Update(session);
            }

            // Drop rows for apps that have gone away.
            foreach (var pid in _rows.Keys.Where(k => !seen.Contains(k)).ToList())
            {
                SessionList.Children.Remove(_rows[pid].Root);
                _rows.Remove(pid);
            }

            EmptyNote.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _updating = false;
        }
    }

    /// <summary>
    /// One app's row. A small class rather than a UserControl: it is five
    /// controls, and a UserControl would mean another XAML file to keep in step.
    /// </summary>
    private sealed class SessionRow
    {
        private readonly uint _pid;
        private readonly TextBlock _name;
        private readonly TextBlock _value;
        private readonly Slider _slider;
        private readonly Button _mute;
        private readonly Border _peak;

        internal Grid Root { get; }

        internal SessionRow(uint pid, Style sliderStyle, Style buttonStyle)
        {
            _pid = pid;

            Root = new Grid { Margin = new Thickness(0, 4, 0, 8) };
            Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Root.RowDefinitions.Add(new RowDefinition());
            Root.RowDefinitions.Add(new RowDefinition());

            _name = new TextBlock
            {
                Foreground = new SolidColorBrush(Color.FromRgb(0xD8, 0xDE, 0xE9)),
                FontSize = 12,
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                Margin = new Thickness(2, 0, 0, 3),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            Grid.SetColumn(_name, 1);
            Root.Children.Add(_name);

            // A thin level meter under the name: it shows which app is making the
            // noise, which is usually why the mixer is open at all.
            _peak = new Border
            {
                Height = 2,
                Width = 0,
                CornerRadius = new CornerRadius(1),
                Background = new SolidColorBrush(Color.FromRgb(0xA7, 0x8B, 0xFA)),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(2, 0, 0, 1),
            };
            Grid.SetColumn(_peak, 1);
            Root.Children.Add(_peak);

            _mute = new Button
            {
                Content = "",
                Style = buttonStyle,
                VerticalAlignment = VerticalAlignment.Bottom,
            };
            Grid.SetColumn(_mute, 0);
            Grid.SetRow(_mute, 1);
            Root.Children.Add(_mute);

            _slider = new Slider
            {
                Minimum = 0,
                Maximum = 1,
                IsMoveToPointEnabled = true,
                Margin = new Thickness(8, 0, 0, 0),
                Style = sliderStyle,
            };
            Grid.SetColumn(_slider, 1);
            Grid.SetRow(_slider, 1);
            Root.Children.Add(_slider);

            _value = new TextBlock
            {
                Width = 38,
                TextAlignment = TextAlignment.Right,
                Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA3, 0xB5)),
                FontSize = 11.5,
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(_value, 2);
            Grid.SetRow(_value, 1);
            Root.Children.Add(_value);

            _slider.ValueChanged += (_, e) =>
            {
                if (_suppress) return;
                AudioMixer.SetVolume(_pid, (float)e.NewValue);
                _value.Text = Percent(e.NewValue);
            };

            _mute.Click += (_, _) =>
            {
                AudioMixer.SetMute(_pid, !_muted);
                _muted = !_muted;
                ApplyMuteLook();
            };
        }

        private bool _muted;
        private bool _suppress;

        internal void Update(AudioSession session)
        {
            _name.Text = session.Name;

            _suppress = true;
            try
            {
                if (Math.Abs(_slider.Value - session.Volume) > 0.004) _slider.Value = session.Volume;
            }
            finally
            {
                _suppress = false;
            }

            _value.Text = Percent(session.Volume);
            _muted = session.Muted;
            ApplyMuteLook();

            // Peak is 0..1 of full scale and jumps about; the width is capped so a
            // loud moment cannot push the meter past its row.
            _peak.Width = Math.Min(session.Peak * 180, 180);
        }

        private void ApplyMuteLook()
        {
            _mute.Content = _muted ? "" : "";
            _mute.Foreground = _muted
                ? new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71))
                : new SolidColorBrush(Color.FromRgb(0xB9, 0xC1, 0xD1));
            _name.Opacity = _muted ? 0.5 : 1.0;
        }
    }
}
