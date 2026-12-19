// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Navigation;
using Islet.Core;

namespace Islet.App;

/// <summary>
/// The update half of the General page: the version you are on, whether a newer one
/// exists, and one button that walks the whole way from "Download" to "Restart to
/// finish".
///
/// <para>
/// The button text is the entire user interface for this feature, so it says what is
/// happening rather than what to press — "Downloading… 24.1 MB of 59.1 MB", with a
/// bar under it. A release is 60 MB as an installer and 84 MB as a zip, which is half
/// a minute on a good connection and several on a bad one, and half a minute of a
/// button that says nothing is indistinguishable from a program that has hung.
/// </para>
/// <para>
/// Everything it shows comes from <see cref="UpdateController"/>; this class holds no
/// state of its own beyond the controls. That is deliberate: the tray menu and the
/// background check can change what is going on while this card is on screen, and a
/// view with its own idea of the state would quietly go stale.
/// </para>
/// </summary>
internal sealed class UpdateCardView : StackPanel
{
    private readonly UpdateController _updates;

    private readonly TextBlock _version = new()
    {
        Style = (Style)Application.Current.FindResource("Hint"),
        Margin = new Thickness(0, 2, 0, 0),
        TextWrapping = TextWrapping.Wrap,
    };

    private readonly TextBlock _status = new()
    {
        Style = (Style)Application.Current.FindResource("Hint"),
        Margin = new Thickness(0, 10, 0, 0),
        TextWrapping = TextWrapping.Wrap,
    };

    private readonly ProgressBar _bar = new()
    {
        Height = 4,
        Minimum = 0,
        Maximum = 100,
        BorderThickness = new Thickness(0),
        Margin = new Thickness(0, 10, 0, 0),
        Visibility = Visibility.Collapsed,
        Background = (System.Windows.Media.Brush)Application.Current.FindResource("Filled"),
        Foreground = (System.Windows.Media.Brush)Application.Current.FindResource("Accent"),
    };

    private readonly Button _act = new()
    {
        Style = (Style)Application.Current.FindResource("GhostButton"),
        Margin = new Thickness(0, 0, 8, 0),
    };

    private readonly Button _skip = new()
    {
        Content = "Skip this version",
        Style = (Style)Application.Current.FindResource("GhostButton"),
        Margin = new Thickness(0, 0, 8, 0),
        Visibility = Visibility.Collapsed,
    };

    private readonly TextBlock _notes = new()
    {
        Margin = new Thickness(0, 10, 0, 0),
        Visibility = Visibility.Collapsed,
    };

    private readonly StackPanel _buttons = new()
    {
        Orientation = Orientation.Horizontal,
        Margin = new Thickness(0, 12, 0, 0),
    };

    public UpdateCardView(UpdateController updates)
    {
        _updates = updates;

        _act.Click += async (_, _) => await OnActAsync().ConfigureAwait(true);
        _skip.Click += (_, _) => _updates.Skip();

        _buttons.Children.Add(_act);
        _buttons.Children.Add(_skip);

        Children.Add(_version);
        Children.Add(_notes);
        Children.Add(_status);
        Children.Add(_bar);
        Children.Add(_buttons);

        // Subscribe on Loaded, not in the constructor. MainWindow keeps every page it
        // has built and swaps them in and out of one host, so this view is unloaded
        // whenever the user visits another page and loaded again when they come back.
        // Subscribing once and unsubscribing on Unloaded leaves a card that is frozen
        // at whatever it last said — which, for a card whose whole job is to report
        // progress, is the one failure that looks exactly like the feature working.
        Loaded += (_, _) =>
        {
            _updates.Changed -= OnChanged;
            _updates.Changed += OnChanged;
            Render();
        };

        Unloaded += (_, _) => _updates.Changed -= OnChanged;

        Render();
    }

    private void OnChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Render);

    private async Task OnActAsync()
    {
        switch (_updates.State)
        {
            case UpdateState.Ready:
                _updates.RestartNow();
                break;

            case UpdateState.Available when _updates.Site.Kind == InstallKind.Unknown:
                // Could not work out how this copy was installed, so nothing is
                // written: the release page in a browser is the honest answer.
                if (_updates.Found is { } offered) Shell.Open(offered.PageUrl);
                break;

            case UpdateState.Available:
                await _updates.DownloadAsync().ConfigureAwait(true);
                break;

            case UpdateState.Downloading:
                _updates.Cancel();
                break;

            default:
                await _updates.CheckAsync(userAsked: true).ConfigureAwait(true);
                break;
        }
    }

    private void Render()
    {
        _version.Inlines.Clear();
        _version.Inlines.Add(new Run($"You are running Islet {Updater.Current.ToString(3)}."));

        if (!string.IsNullOrEmpty(_updates.LastOutcome))
        {
            _version.Inlines.Add(new Run(" " + _updates.LastOutcome));
        }

        if (Updater.UsingTestFeed)
        {
            // Visible on purpose. If the test seam is on, the user is not being told
            // about GitHub's releases and has a right to know which is which.
            _version.Inlines.Add(new LineBreak());
            _version.Inlines.Add(new Run($"Updates are being read from a test feed: {Updater.Feed}"));
        }

        _status.Text = _updates.Status;
        _status.Visibility = string.IsNullOrWhiteSpace(_updates.Status)
            ? Visibility.Collapsed
            : Visibility.Visible;

        RenderNotesLink();
        RenderProgress();
        RenderButtons();
    }

    private void RenderNotesLink()
    {
        if (_updates.Found is not { } update || string.IsNullOrWhiteSpace(update.PageUrl))
        {
            _notes.Visibility = Visibility.Collapsed;
            return;
        }

        var link = new Hyperlink(new Run($"What changed in {update.Version.ToString(3)}"))
        {
            NavigateUri = new Uri(update.PageUrl),
        };
        link.RequestNavigate += OnNavigate;

        _notes.Inlines.Clear();
        _notes.Inlines.Add(link);
        _notes.Visibility = Visibility.Visible;
    }

    private static void OnNavigate(object sender, RequestNavigateEventArgs e)
    {
        Shell.Open(e.Uri.ToString());
        e.Handled = true;
    }

    private void RenderProgress()
    {
        if (_updates.State != UpdateState.Downloading)
        {
            _bar.Visibility = Visibility.Collapsed;
            return;
        }

        _bar.Visibility = Visibility.Visible;

        // An unpacking step that reports no percentage, or a server that sent no
        // Content-Length, gets an indeterminate bar rather than a bar stuck at zero.
        if (_updates.Percent is { } percent)
        {
            _bar.IsIndeterminate = false;
            _bar.Value = percent;
        }
        else
        {
            _bar.IsIndeterminate = true;
        }
    }

    private void RenderButtons()
    {
        _skip.Visibility = _updates.HasOffer && _updates.State == UpdateState.Available
            ? Visibility.Visible
            : Visibility.Collapsed;

        switch (_updates.State)
        {
            case UpdateState.Checking:
                _act.Content = "Checking…";
                _act.IsEnabled = false;
                _act.Style = (Style)Application.Current.FindResource("GhostButton");
                break;

            case UpdateState.Available when _updates.Site.Kind == InstallKind.Unknown:
                _act.Content = "Open the download page";
                _act.IsEnabled = true;
                _act.Style = (Style)Application.Current.FindResource("GhostButton");
                break;

            case UpdateState.Available:
                _act.Content = $"Download and install {_updates.Found?.Version.ToString(3)}";
                _act.IsEnabled = true;
                _act.Style = (Style)Application.Current.FindResource("PrimaryButton");
                break;

            case UpdateState.Downloading:
                _act.Content = "Stop";
                _act.IsEnabled = true;
                _act.Style = (Style)Application.Current.FindResource("GhostButton");
                break;

            case UpdateState.Ready:
                _act.Content = "Restart to finish";
                _act.IsEnabled = true;
                _act.Style = (Style)Application.Current.FindResource("PrimaryButton");
                break;

            default:
                _act.Content = "Check for updates now";
                _act.IsEnabled = true;
                _act.Style = (Style)Application.Current.FindResource("GhostButton");
                break;
        }
    }
}
