// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Controls;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Network;

/// <summary>
/// The settings page, which has no settings.
///
/// <para>That is not an oversight. The only switch this module could plausibly offer is one
/// that lets the speed test run by itself, and that switch is exactly what Islet promises
/// not to have: a stored flag that sends traffic while nobody is watching. So this page
/// says what the module contacts, when, and what it sends — the thing a settings page is
/// really for — and gives the one control that is safe to have here, which empties the list
/// of past results.</para>
/// </summary>
internal sealed class NetworkSettings : UserControl
{
    internal NetworkSettings()
    {
        var page = new StackPanel();

        var card = Look.Card(page, "What this contacts");

        card.Children.Add(Look.Text(
            "Reading your connection — Wi-Fi or cable, signal, band, channel, addresses, the router and " +
            "the DNS servers — sends nothing. It is read from tables Windows already keeps.",
            "Muted"));

        var test = Look.Text(
            $"The speed test is the only part that contacts anything. It contacts {SpeedTest.Host} and " +
            $"nothing else, it uses {Wording.Budget(SpeedTest.BudgetBytes)} a run, and it runs only when you " +
            "press Run on the page. There is no timer, nothing at start-up, and no setting that can start it.",
            "Muted");
        test.Margin = new Thickness(0, Space.Md, 0, 0);
        card.Children.Add(test);

        var sent = Look.Text(
            "What is sent: an HTTPS request carrying the bare word \"Islet\" as its user agent — the same " +
            "one the update check sends, identical for every copy. No account, no key, no identifier, no " +
            "cookie and nothing about this computer.",
            "Muted");
        sent.Margin = new Thickness(0, Space.Md, 0, 0);
        card.Children.Add(sent);

        var results = Look.Card(page, "Past results");
        var kept = Look.Text(
            $"Up to {Results.Keep} runs are kept in {Results.FileName}, beside Islet's other settings. Each " +
            "one records its figures and the time, and nothing about the network it ran on.",
            "Muted");
        results.Children.Add(kept);

        var done = Look.Text("", "Good", TypeScale.Caption);
        done.Margin = new Thickness(0, Space.Sm, 0, 0);
        done.Visibility = Visibility.Collapsed;

        var clear = Look.Button("Clear the list", "Delete every past speed test result", () =>
        {
            var results = Results.Load();
            results.Clear();
            results.Save();
            Look.Say(done, "Cleared.");
        });
        clear.Margin = new Thickness(0, Space.Md, 0, 0);
        results.Children.Add(clear);
        results.Children.Add(done);

        Content = page;
    }
}
