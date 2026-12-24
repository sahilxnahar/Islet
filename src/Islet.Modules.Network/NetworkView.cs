// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Network;

/// <summary>
/// The connection, and a speed test that only ever runs because somebody pressed Run.
///
/// Three rules it keeps:
///
/// 1. The top of the page is free. Everything above the speed test is read out of tables
///    Windows already holds — no packet leaves this machine to draw it, and the page says
///    so where the user can see it.
/// 2. The speed test names the host and the size before the first press, every time, and
///    says plainly on a metered connection that a run would spend data. There is no
///    setting that can start it, because a setting that phones out while nobody is looking
///    is the thing Islet promises not to have.
/// 3. The copy button leaves out the network's name and every address unless the user ticks
///    them. The ticks start off each time the page opens: a redaction you have to remember
///    to turn back on is not one.
/// </summary>
internal sealed class NetworkView : UserControl
{
    private readonly StackPanel _root = new() { Margin = new Thickness(0, 0, 0, 24) };
    private readonly Results _results = Results.Load();

    private ConnectionDetails _details = ConnectionDetails.Offline;
    private bool _includeName;
    private bool _includeAddresses;

    private CancellationTokenSource? _running;
    private TextBlock? _stage;
    private TextBlock? _outcome;
    private TextBlock? _copied;
    private Button? _run;
    private Button? _cancel;
    private StackPanel? _history;

    internal NetworkView()
    {
        if (Application.Current?.TryFindResource("ThinScrollBar") is Style thin)
        {
            Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = thin;
        }

        Content = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _root,
        };

        Unloaded += (_, _) => Cancel();
        Load();
    }

    /// <summary>
    /// Reads the adapter tables away from the UI thread. It is quick, but
    /// <c>GetAllNetworkInterfaces</c> can block for a moment on a machine with a lot of
    /// virtual adapters, and the page should not be the thing that stutters.
    /// </summary>
    private async void Load()
    {
        try
        {
            _details = await Task.Run(Network.Connection.Read).ConfigureAwait(true);
            Build();
        }
        catch (Exception ex)
        {
            Log.Write($"network: the page could not read the connection: {ex.Message}");
            _root.Children.Clear();
            _root.Children.Add(Look.Text("Islet could not read this machine's connection.", "Bad"));
        }
    }

    private void Build()
    {
        _root.Children.Clear();

        DrawConnection();
        if (_details.Wireless is not null) DrawWireless();
        DrawAddresses();
        DrawSpeed();
        DrawHistory();
    }

    // ---- the connection ----

    private void DrawConnection()
    {
        var card = Look.Card(_root, Wording.Headline(_details));

        if (!_details.HasLink)
        {
            card.Children.Add(Look.Text(
                "No adapter is up with a route off this machine. A cable that is plugged in but dark, " +
                "or Wi-Fi that is switched off, both look like this.",
                "Muted"));
            card.Children.Add(Look.Button("Look again", "Read the connection again", Load));
            return;
        }

        card.Children.Add(Row("Kind", Wording.Kind(_details.Kind)));
        card.Children.Add(Row("Adapter", _details.AdapterDescription));
        card.Children.Add(Row("Link speed", Wording.LinkSpeed(_details.LinkSpeedBitsPerSecond)));
        card.Children.Add(Row("Addresses from DHCP", _details.DhcpEnabled ? "Yes" : "No, set by hand"));

        card.Children.Add(Look.Hint(
            "Everything above and below is read from tables Windows already keeps. Drawing this page " +
            "sends nothing anywhere."));

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, Space.Md, 0, 0),
        };
        buttons.Children.Add(Look.Button("Look again", "Read the connection again", Load));
        buttons.Children.Add(Look.Button("Copy details", "Copy the connection details to the clipboard", Copy));
        card.Children.Add(buttons);

        _copied = Look.Text("", "Good", TypeScale.Caption);
        _copied.Margin = new Thickness(0, Space.Sm, 0, 0);
        _copied.Visibility = Visibility.Collapsed;
        card.Children.Add(_copied);

        card.Children.Add(Look.Tick(
            "Include the network's name when copying",
            _includeName,
            on => _includeName = on));
        card.Children.Add(Look.Tick(
            "Include this machine's addresses, the router and the DNS servers when copying",
            _includeAddresses,
            on => _includeAddresses = on));
        card.Children.Add(Look.Hint(
            "Left off, the copied text says where those lines were without saying what was in them. " +
            "They are the part that says where this computer is."));
    }

    private void Copy()
    {
        var text = Wording.Copy(_details, _includeName, _includeAddresses);

        try
        {
            Clipboard.SetText(text);
            if (_copied is not null) Look.Say(_copied, "Copied.");
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            // Another program holds the clipboard. Common, and not worth a dialog.
            Log.Write($"network: the clipboard refused the details: {ex.Message}");
            if (_copied is not null) Look.Say(_copied, "Something else is using the clipboard. Try again.");
        }
    }

    // ---- Wi-Fi ----

    private void DrawWireless()
    {
        if (_details.Wireless is not { } wifi) return;

        var card = Look.Card(_root, "Wi-Fi");

        var withheld = Wireless.NameWithheld(wifi.NetworkName, true, Wireless.LocationIsAllowed());
        if (withheld is null)
        {
            card.Children.Add(Row("Network", wifi.NetworkName ?? "Not reported"));
        }
        else
        {
            card.Children.Add(Row("Network", "Not shown"));
            var why = Look.Text(withheld, "Muted", TypeScale.Caption);
            why.Margin = new Thickness(0, Space.Xs, 0, Space.Sm);
            card.Children.Add(why);
        }

        card.Children.Add(Row("Signal", Wording.Strength(wifi.Signal, wifi.Rssi)));
        card.Children.Add(Row("Band", Wording.Band(wifi.Band, wifi.BandIsCertain)));
        card.Children.Add(Row("Channel", Wording.Channel(wifi.Channel)));
        card.Children.Add(Row("Radio", Wifi.PhyType(wifi.PhyType)));
        card.Children.Add(Row("Security", $"{Wifi.Security(wifi.AuthAlgorithm, wifi.Secured)}, {Wifi.Cipher(wifi.CipherAlgorithm)}"));
        card.Children.Add(Row("Receiving at", Wifi.LinkRate(wifi.ReceiveKbps) ?? "Not reported"));
        card.Children.Add(Row("Sending at", Wifi.LinkRate(wifi.TransmitKbps) ?? "Not reported"));

        card.Children.Add(Look.Hint(
            "Receiving and sending are what the radio negotiated with the access point, not how fast the " +
            "internet behind it is. The speed test below measures that."));
    }

    // ---- addresses ----

    private void DrawAddresses()
    {
        if (!_details.HasLink) return;

        var card = Look.Card(_root, "Addresses");

        card.Children.Add(Row("This computer (IPv4)", Wording.List(_details.IPv4)));
        card.Children.Add(Row("This computer (IPv6)", Wording.List(_details.IPv6)));
        card.Children.Add(Row("Router", Wording.List(_details.Gateways)));
        card.Children.Add(Row("DNS servers", Wording.List(_details.DnsServers)));

        card.Children.Add(Look.Hint(
            "These are addresses on your own network, not the address the internet sees. Islet does not " +
            "ask anybody what that is."));
    }

    // ---- the speed test ----

    private void DrawSpeed()
    {
        var card = Look.Card(_root, "Speed test");

        card.Children.Add(Look.Text(Wording.Promise(SpeedTest.Host, SpeedTest.BudgetBytes), "Muted"));

        var metered = Wording.Metered(MeteredConnection.IsMetered());
        if (metered.Length > 0)
        {
            var warn = Look.Text(metered, "Warn");
            warn.Margin = new Thickness(0, Space.Sm, 0, 0);
            AutomationProperties.SetName(warn, metered);
            card.Children.Add(warn);
        }

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, Space.Md, 0, 0),
        };

        _run = Look.Button("Run", "Run the speed test now", Run, primary: true);
        _cancel = Look.Button("Stop", "Stop the speed test", Cancel);
        _cancel.Visibility = Visibility.Collapsed;

        buttons.Children.Add(_run);
        buttons.Children.Add(_cancel);
        card.Children.Add(buttons);

        _stage = Look.Text("", "Muted", TypeScale.Caption);
        _stage.Margin = new Thickness(0, Space.Sm, 0, 0);
        _stage.Visibility = Visibility.Collapsed;
        card.Children.Add(_stage);

        _outcome = Look.Text("", "Ink", TypeScale.Subtitle);
        _outcome.Margin = new Thickness(0, Space.Sm, 0, 0);
        _outcome.Visibility = Visibility.Collapsed;
        card.Children.Add(_outcome);
    }

    private async void Run()
    {
        if (_running is not null) return;

        var token = new CancellationTokenSource();
        _running = token;

        if (_run is not null) _run.IsEnabled = false;
        if (_cancel is not null) _cancel.Visibility = Visibility.Visible;
        if (_outcome is not null) _outcome.Visibility = Visibility.Collapsed;

        try
        {
            // The report lands on a worker thread, so it is marshalled here rather than
            // left to the caller to get right.
            void Report(SpeedStage stage) =>
                Dispatcher.BeginInvoke(() =>
                {
                    if (_stage is not null) Look.Say(_stage, Wording.Stage(stage));
                });

            var result = await Task.Run(() => SpeedTest.RunAsync(Report, token.Token), token.Token)
                .ConfigureAwait(true);

            _results.Add(result);
            _results.Save();

            if (_outcome is not null)
            {
                var line = $"{Wording.Mbps(result.DownMbps)} down · {Wording.Mbps(result.UpMbps)} up · " +
                           $"{Wording.Milliseconds(result.LatencyMs)}";
                Look.Say(_outcome, line, AutomationLiveSetting.Assertive);
                _outcome.Visibility = Visibility.Visible;
            }

            if (_stage is not null)
            {
                Look.Say(_stage, $"{Wording.Milliseconds(result.JitterMs)} of jitter · {Wording.Used(result.BytesUsed)}");
            }

            Redraw();
        }
        catch (OperationCanceledException)
        {
            if (_stage is not null) Look.Say(_stage, "Stopped. Nothing was kept.");
        }
        catch (Exception ex)
        {
            Log.Write($"network: the speed test failed: {ex.Message}");
            if (_stage is not null) Look.Say(_stage, "The test could not finish. The connection may be down.");
        }
        finally
        {
            token.Dispose();
            _running = null;
            if (_run is not null) _run.IsEnabled = true;
            if (_cancel is not null) _cancel.Visibility = Visibility.Collapsed;
        }
    }

    private void Cancel() => _running?.Cancel();

    // ---- what has been run before ----

    private void DrawHistory()
    {
        _history = Look.Card(_root, "Past runs");
        Redraw();
    }

    private void Redraw()
    {
        if (_history is null) return;

        // Keep the heading, which Look.Card put in first.
        while (_history.Children.Count > 1) _history.Children.RemoveAt(1);

        if (_results.Runs.Count == 0)
        {
            _history.Children.Add(Look.Text("Nothing yet.", "Muted"));
            _history.Children.Add(Look.Hint(
                $"Runs are kept in {Results.FileName}, beside Islet's settings. A run records its figures and " +
                "the time, and nothing about the network it ran on."));
            return;
        }

        var now = DateTime.UtcNow;
        foreach (var run in _results.Runs)
        {
            var line = Look.Text(Wording.Summary(run, now), "Ink");
            line.Margin = new Thickness(0, Space.Sm, 0, 0);
            AutomationProperties.SetName(line, Wording.Summary(run, now));
            _history.Children.Add(line);
        }

        var clear = Look.Button("Clear the list", "Delete every past speed test result", () =>
        {
            _results.Clear();
            _results.Save();
            Redraw();
        });
        clear.Margin = new Thickness(0, Space.Md, 0, 0);
        _history.Children.Add(clear);
    }

    // ---- bits of layout ----

    private static Grid Row(string label, string value)
    {
        var row = new Grid { Margin = new Thickness(0, Space.Sm, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var name = Look.Text(label, "Muted");
        var said = Look.Text(value, "Ink");
        Grid.SetColumn(said, 1);

        row.Children.Add(name);
        row.Children.Add(said);

        AutomationProperties.SetName(row, $"{label}: {value}");
        return row;
    }
}
