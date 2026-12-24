// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Islet.Modules.Network;

/// <summary>
/// Every sentence the page says, as functions of their arguments.
///
/// <para>It is a file of its own because this laptop is on one network, over Wi-Fi, on
/// 5 GHz, with WPA2 and a name Windows is willing to give up. Every other case — the
/// desktop on a cable, the machine with no link at all, the band that cannot be told from
/// the channel, the name Windows withholds, the test that only half finished — exists only
/// here, where it can be checked.</para>
/// </summary>
internal static class Wording
{
    private static readonly CultureInfo Here = CultureInfo.CurrentCulture;

    // ---- the connection ----

    internal static string Kind(LinkKind kind) => kind switch
    {
        LinkKind.WiFi => "Wi-Fi",
        LinkKind.Cable => "Cable",
        LinkKind.Other => "Something else",
        _ => "Not connected",
    };

    internal static string Headline(ConnectionDetails details) => details.Kind switch
    {
        LinkKind.None => "Nothing is connected",
        LinkKind.WiFi => "On Wi-Fi",
        LinkKind.Cable => "On a cable",
        _ => "Connected",
    };

    /// <summary>
    /// The adapter's negotiated speed. Zero means the driver would not say, which is not
    /// the same as nothing and must not be drawn as "0 Mbps".
    /// </summary>
    internal static string LinkSpeed(long bitsPerSecond)
    {
        if (bitsPerSecond <= 0) return "Not reported";

        var megabits = bitsPerSecond / 1_000_000.0;
        if (megabits >= 1000)
        {
            var gigabits = megabits / 1000.0;
            return gigabits.ToString("0.##", Here) + " Gbps";
        }

        return megabits.ToString(megabits >= 100 ? "0.#" : "0.##", Here) + " Mbps";
    }

    /// <summary>
    /// The band, and whether it is known or worked out. Channels 1 to 14 exist in both
    /// 2.4 GHz and 6 GHz, so when the frequency was not to be had the page says it is a
    /// guess rather than printing a number it cannot stand behind.
    /// </summary>
    internal static string Band(string? band, bool certain)
    {
        if (band is null) return "Not reported";

        return certain ? band : band + " — worked out from the channel, which both bands number the same way";
    }

    /// <summary>Measured dBm when the beacon list had one, otherwise the rough figure the quality implies.</summary>
    internal static string Strength(uint quality, int? measured)
    {
        var words = Wifi.Signal(quality);

        return measured is { } dbm
            ? $"{words}, {dbm.ToString(Here)} dBm"
            : $"{words}, about {Wifi.DecibelMilliwatts(quality).ToString(Here)} dBm";
    }

    internal static string Channel(int channel) =>
        channel <= 0 ? "Not reported" : channel.ToString(Here);

    internal static string List(IReadOnlyList<string> values) =>
        values.Count == 0 ? "None" : string.Join(", ", values);

    // ---- what the copy button puts on the clipboard ----

    /// <summary>
    /// The details as text.
    ///
    /// <para><b>The network's name and every address are left out unless the user asks for
    /// them.</b> The usual reason to copy this is to paste it to somebody who is helping —
    /// a forum, a support chat, a colleague — and the name of the network and the addresses
    /// on it say where this computer is and what else is on it. The ticks that put them back
    /// are on the page, off each time it opens.</para>
    /// </summary>
    internal static string Copy(ConnectionDetails details, bool includeName, bool includeAddresses)
    {
        var text = new StringBuilder();
        text.AppendLine("Connection");
        text.AppendLine(Here, $"  Kind: {Kind(details.Kind)}");

        if (!details.HasLink) return text.ToString();

        text.AppendLine(Here, $"  Adapter: {details.AdapterDescription}");
        text.AppendLine(Here, $"  Link speed: {LinkSpeed(details.LinkSpeedBitsPerSecond)}");
        text.AppendLine(Here, $"  Addresses from DHCP: {(details.DhcpEnabled ? "Yes" : "No")}");

        if (details.Wireless is { } wifi)
        {
            text.AppendLine();
            text.AppendLine("Wi-Fi");
            text.AppendLine(Here, $"  Network: {(includeName ? wifi.NetworkName ?? "Not reported" : "(left out)")}");
            text.AppendLine(Here, $"  Access point: {(includeAddresses ? wifi.AccessPoint ?? "Not reported" : "(left out)")}");
            text.AppendLine(Here, $"  Signal: {Strength(wifi.Signal, wifi.Rssi)}");
            text.AppendLine(Here, $"  Band: {Band(wifi.Band, wifi.BandIsCertain)}");
            text.AppendLine(Here, $"  Channel: {Channel(wifi.Channel)}");
            text.AppendLine(Here, $"  Radio: {Wifi.PhyType(wifi.PhyType)}");
            text.AppendLine(Here, $"  Security: {Wifi.Security(wifi.AuthAlgorithm, wifi.Secured)}, {Wifi.Cipher(wifi.CipherAlgorithm)}");
            text.AppendLine(Here, $"  Receiving at: {Wifi.LinkRate(wifi.ReceiveKbps) ?? "Not reported"}");
            text.AppendLine(Here, $"  Sending at: {Wifi.LinkRate(wifi.TransmitKbps) ?? "Not reported"}");
        }

        text.AppendLine();
        text.AppendLine("Addresses");

        if (!includeAddresses)
        {
            text.AppendLine("  (left out)");
            return text.ToString();
        }

        text.AppendLine(Here, $"  This computer (IPv4): {List(details.IPv4)}");
        text.AppendLine(Here, $"  This computer (IPv6): {List(details.IPv6)}");
        text.AppendLine(Here, $"  Router: {List(details.Gateways)}");
        text.AppendLine(Here, $"  DNS: {List(details.DnsServers)}");

        return text.ToString();
    }

    // ---- the speed test ----

    /// <summary>What a run costs, rounded up, for the sentence the user reads before pressing.</summary>
    internal static string Budget(long bytes)
    {
        var megabytes = bytes / 1024.0 / 1024.0;
        return "about " + Math.Ceiling(megabytes).ToString("0", Here) + " MB";
    }

    internal static string Promise(string host, long bytes) =>
        $"Pressing Run contacts {host} and nothing else. It downloads and uploads {Budget(bytes)} of " +
        "meaningless bytes to time the line. No account, no identifier and nothing about this " +
        "computer is sent, and the result is kept here.";

    internal static string Metered(bool metered) =>
        metered
            ? "Windows says this connection is metered. A run would spend data you may be paying for."
            : "";

    internal static string Stage(SpeedStage stage) => stage switch
    {
        SpeedStage.Latency => "Timing the round trip…",
        SpeedStage.Download => "Measuring download…",
        SpeedStage.Upload => "Measuring upload…",
        SpeedStage.Done => "Done.",
        _ => "",
    };

    /// <summary>A figure the run did not get is "—", never a zero.</summary>
    internal static string Mbps(double? value) =>
        value is null ? "—" : value.Value.ToString(value.Value >= 100 ? "0" : "0.0", Here) + " Mbps";

    internal static string Milliseconds(double? value) =>
        value is null ? "—" : value.Value.ToString("0", Here) + " ms";

    internal static string Used(long bytes) =>
        (bytes / 1024.0 / 1024.0).ToString("0.#", Here) + " MB used";

    /// <summary>
    /// When a run happened, in words. Stored in UTC and shown in local time, so a machine
    /// that travels does not show yesterday's test as tomorrow's.
    /// </summary>
    internal static string When(DateTime takenUtc, DateTime nowUtc)
    {
        var gap = nowUtc - takenUtc;

        if (gap < TimeSpan.Zero) return takenUtc.ToLocalTime().ToString("d MMMM, HH:mm", Here);
        if (gap < TimeSpan.FromMinutes(1)) return "just now";
        if (gap < TimeSpan.FromHours(1))
        {
            var minutes = (int)gap.TotalMinutes;
            return minutes == 1 ? "a minute ago" : $"{minutes.ToString(Here)} minutes ago";
        }

        if (gap < TimeSpan.FromDays(1))
        {
            var hours = (int)gap.TotalHours;
            return hours == 1 ? "an hour ago" : $"{hours.ToString(Here)} hours ago";
        }

        return takenUtc.ToLocalTime().ToString("d MMMM, HH:mm", Here);
    }

    internal static string Summary(Results.Stored run, DateTime nowUtc) =>
        $"{Mbps(run.DownMbps)} down, {Mbps(run.UpMbps)} up, {Milliseconds(run.LatencyMs)} — {When(run.TakenUtc, nowUtc)}";
}
