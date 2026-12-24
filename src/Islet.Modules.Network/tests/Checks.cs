// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Islet.Modules.Network.Tests;

/// <summary>
/// Headless checks for the Connection page.
///
/// Nothing here opens a window, writes a setting, or goes to the internet. The machines
/// these ask about are written out by hand, because the one real machine available answers
/// a single set of questions — Wi-Fi, 5 GHz, WPA2, a name Windows is willing to give up —
/// and every interesting answer belongs to a machine it is not.
/// </summary>
internal static partial class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        RadioWordChecks();
        BandChecks();
        SignalChecks();
        WithheldNameChecks();
        AdapterChoiceChecks();
        WordingChecks();
        CopyChecks();
        ArithmeticChecks();
        ResultsChecks();
        LoopbackChecks();

        Console.WriteLine();
        if (_failed == 0)
        {
            Console.WriteLine($"All {_passed} checks passed.");
            return 0;
        }

        Console.WriteLine($"{_passed} passed, {_failed} FAILED.");
        return 1;
    }

    // ------------------------------------------------------------------

    private static void RadioWordChecks()
    {
        Section("Numbers the WLAN API answers with, turned into words");

        Eq("802.11n", "802.11n (Wi-Fi 4)", Wifi.PhyType(7));
        Eq("802.11ac", "802.11ac (Wi-Fi 5)", Wifi.PhyType(8));
        Eq("802.11ad is 9, not 802.11ax", "802.11ad (WiGig)", Wifi.PhyType(9));
        Eq("802.11ax", "802.11ax (Wi-Fi 6)", Wifi.PhyType(10));
        Eq("802.11be", "802.11be (Wi-Fi 7)", Wifi.PhyType(11));

        // A radio nobody has written a name for yet must not come out blank, and must not
        // be guessed at either.
        Eq("a radio with no name yet", "Not reported", Wifi.PhyType(4242));

        // The WPA3 numbers are the ones worth pinning: they run 8, 9, 10, 11 in the header
        // and an off-by-one here tells somebody their WPA3 network is WPA2 without
        // encryption, which is a frightening thing to read and wrong.
        Eq("WPA2 Enterprise is 6", "WPA2 (Enterprise)", Wifi.Security(6, true));
        Eq("WPA2 with a password is 7", "WPA2 (password)", Wifi.Security(7, true));
        Eq("WPA3 Enterprise 192-bit is 8", "WPA3 (Enterprise, 192-bit)", Wifi.Security(8, true));
        Eq("WPA3 with a password is 9", "WPA3 (password, SAE)", Wifi.Security(9, true));
        Eq("OWE is 10", "Opportunistic Wireless Encryption", Wifi.Security(10, true));
        Eq("WPA3 Enterprise is 11", "WPA3 (Enterprise)", Wifi.Security(11, true));

        // The one that matters most: an open network must say so in words a person reads
        // as a warning, not as a blank.
        Check("an open network says it is open",
            Wifi.Security(1, false).Contains("Open", StringComparison.OrdinalIgnoreCase));
        Check("a network of an unknown kind that is not encrypted still says so",
            Wifi.Security(999, false).Contains("Open", StringComparison.OrdinalIgnoreCase));
        Check("a network of an unknown kind that is encrypted does not claim to be open",
            !Wifi.Security(999, true).Contains("Open", StringComparison.OrdinalIgnoreCase));

        Eq("CCMP", "CCMP (AES)", Wifi.Cipher(4));
    }

    private static void BandChecks()
    {
        Section("Which band, and whether we actually know");

        // The frequency is exact. 5180 MHz is channel 36, which is what this laptop is on.
        Eq("5180 MHz is 5 GHz", "5 GHz", Wifi.BandFromFrequency(5_180_000));
        Eq("2462 MHz is 2.4 GHz", "2.4 GHz", Wifi.BandFromFrequency(2_462_000));
        Eq("6175 MHz is 6 GHz", "6 GHz", Wifi.BandFromFrequency(6_175_000));
        Eq("a frequency in no band at all is refused", null, Wifi.BandFromFrequency(1_000_000));

        // The channel is not exact, and this is the whole reason the frequency is read at
        // all: 6 GHz numbers its channels from 1, exactly as 2.4 GHz does.
        Eq("channel 36 is 5 GHz", "5 GHz", Wifi.BandFromChannel(36));
        Eq("channel 6 reads as 2.4 GHz", "2.4 GHz", Wifi.BandFromChannel(6));
        Check("channel 36 is certain", Wifi.BandIsCertain(36));
        Check("channel 6 is NOT certain, because 6 GHz has one too", !Wifi.BandIsCertain(6));
        Check("channel 1 is NOT certain", !Wifi.BandIsCertain(1));
        Check("no channel at all is not a certainty either way", Wifi.BandIsCertain(0));

        // And the page has to say so rather than print a band it cannot stand behind.
        Check("an uncertain band is marked as worked out",
            Wording.Band("2.4 GHz", certain: false).Contains("worked out", StringComparison.Ordinal));
        Eq("a certain band is said plainly", "5 GHz", Wording.Band("5 GHz", certain: true));
        Eq("no band at all is not drawn as a band", "Not reported", Wording.Band(null, certain: true));
    }

    private static void SignalChecks()
    {
        Section("Signal");

        Check("87% reads as excellent", Wifi.Signal(87).Contains("excellent", StringComparison.Ordinal));
        Check("20% reads as weak", Wifi.Signal(20).Contains("weak", StringComparison.Ordinal));
        Eq("the estimate from 87% quality", -57, Wifi.DecibelMilliwatts(87));

        // A measured reading is not an estimate, and the page must not pass one off as the
        // other. On this laptop the beacon list says -52 where the quality implies -57.
        Check("a measured dBm is given plainly", Wording.Strength(87, -52).Contains("-52 dBm", StringComparison.Ordinal));
        Check("a measured dBm is not hedged", !Wording.Strength(87, -52).Contains("about", StringComparison.Ordinal));
        Check("an estimated dBm is hedged", Wording.Strength(87, null).Contains("about", StringComparison.Ordinal));

        Eq("866700 kbps", "866.7 Mbps", Wifi.LinkRate(866_700));
        Eq("a rate of nothing is nothing, not 0 Mbps", null, Wifi.LinkRate(0));
    }

    private static void WithheldNameChecks()
    {
        Section("The network name Windows may refuse to give up");

        // This machine cannot produce the refused case: location is allowed on it, and
        // Islet will not switch that either way to find out. So the sentence is a function
        // of the consent value, and the consent value is handed to it here.
        Eq("a name that is there needs no explanation", null,
            Wireless.NameWithheld("somenetwork", connected: true, locationAllowed: true));
        Eq("nothing to explain when nothing is connected", null,
            Wireless.NameWithheld(null, connected: false, locationAllowed: false));

        var refused = Wireless.NameWithheld(null, connected: true, locationAllowed: false);
        Check("a refused name says Windows hid it", refused?.Contains("Hidden by Windows", StringComparison.Ordinal) == true);
        Check("a refused name says Islet will not ask", refused?.Contains("will not ask", StringComparison.Ordinal) == true);

        var empty = Wireless.NameWithheld("", connected: true, locationAllowed: true);
        Check("an empty name with location allowed is a hidden network, not a refusal",
            empty is not null && !empty.Contains("Hidden by Windows", StringComparison.Ordinal));
    }

    private static void AdapterChoiceChecks()
    {
        Section("Which adapter the machine is actually using");

        var cable = new Connection.Candidate(LinkKind.Cable, Up: true, Routable: true, HasGateway: true);
        var wifi = new Connection.Candidate(LinkKind.WiFi, Up: true, Routable: true, HasGateway: true);
        var hypervisor = new Connection.Candidate(LinkKind.Other, Up: true, Routable: true, HasGateway: false);
        var vpn = new Connection.Candidate(LinkKind.Other, Up: true, Routable: false, HasGateway: true);
        var deadPort = new Connection.Candidate(LinkKind.Cable, Up: false, Routable: true, HasGateway: true);

        Eq("a desktop on a cable", 0, Connection.Pick([cable]));
        Eq("a laptop on Wi-Fi with a virtual switch up", 1, Connection.Pick([hypervisor, wifi]));
        Eq("both up: the cable wins, as it does in Windows", 1, Connection.Pick([wifi, cable]));
        Eq("a tunnel is not the connection", 1, Connection.Pick([vpn, wifi]));
        Eq("a cable that is plugged in but dark is not up", 1, Connection.Pick([deadPort, wifi]));
        Eq("nothing routable at all", -1, Connection.Pick([hypervisor, vpn, deadPort]));
        Eq("no adapters at all", -1, Connection.Pick([]));
    }

    private static void WordingChecks()
    {
        Section("What the page says");

        Eq("nothing connected", "Nothing is connected", Wording.Headline(ConnectionDetails.Offline));
        Eq("on Wi-Fi", "On Wi-Fi", Wording.Headline(Laptop));
        Eq("on a cable", "On a cable", Wording.Headline(Desktop));

        // A speed the driver would not report is not a speed of zero.
        Eq("a link speed that was not reported", "Not reported", Wording.LinkSpeed(0));
        Eq("866.7 Mbps", "866.7 Mbps", Wording.LinkSpeed(866_700_000));
        Eq("a gigabit port", "1 Gbps", Wording.LinkSpeed(1_000_000_000));
        Eq("2.5 gigabit", "2.5 Gbps", Wording.LinkSpeed(2_500_000_000));

        Eq("no addresses is None, not an empty line", "None", Wording.List([]));

        // A figure a run did not get is a dash. Drawing it as 0 Mbps would be a lie about
        // the line rather than an absence.
        Eq("a figure that was not measured", "—", Wording.Mbps(null));
        Eq("a measured figure", "94.2 Mbps", Wording.Mbps(94.23));
        Eq("a fast line loses the decimal", "412 Mbps", Wording.Mbps(412.4));
        Eq("a delay that was not measured", "—", Wording.Milliseconds(null));

        Check("the promise names the host", Wording.Promise("speed.cloudflare.com", 1024 * 1024).Contains("speed.cloudflare.com", StringComparison.Ordinal));
        Check("the promise names the size", Wording.Promise("speed.cloudflare.com", 26L * 1024 * 1024).Contains("26 MB", StringComparison.Ordinal));
        Check("a metered connection is said out loud", Wording.Metered(true).Contains("metered", StringComparison.Ordinal));
        Eq("an unmetered one says nothing", "", Wording.Metered(false));

        var now = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
        Eq("a run a moment ago", "just now", Wording.When(now.AddSeconds(-5), now));
        Eq("a run a minute ago", "a minute ago", Wording.When(now.AddMinutes(-1), now));
        Eq("a run twenty minutes ago", "20 minutes ago", Wording.When(now.AddMinutes(-20), now));
        Eq("a run an hour ago", "an hour ago", Wording.When(now.AddHours(-1), now));
        Eq("a run five hours ago", "5 hours ago", Wording.When(now.AddHours(-5), now));
    }

    private static void CopyChecks()
    {
        Section("What the copy button leaves out");

        // The reason this is the longest section: the usual thing done with copied
        // connection details is to paste them to a stranger who is helping.
        var plain = Wording.Copy(Laptop, includeName: false, includeAddresses: false);

        Check("the network's name is not in it", !plain.Contains("somenetwork", StringComparison.Ordinal));
        Check("this machine's address is not in it", !plain.Contains("192.168.1.24", StringComparison.Ordinal));
        Check("the router's address is not in it", !plain.Contains("192.168.1.1", StringComparison.Ordinal));
        Check("the DNS server is not in it", !plain.Contains("192.168.1.1", StringComparison.Ordinal));
        Check("the access point's address is not in it", !plain.Contains("a4:b1", StringComparison.Ordinal));
        Check("the IPv6 address is not in it", !plain.Contains("fe80::1", StringComparison.Ordinal));

        // What is left has to still be worth pasting, and has to say where the gaps are
        // rather than pretending there were none.
        Check("the radio is still there", plain.Contains("802.11ac", StringComparison.Ordinal));
        Check("the signal is still there", plain.Contains("87%", StringComparison.Ordinal));
        Check("the security is still there", plain.Contains("WPA2", StringComparison.Ordinal));
        Check("the gaps are marked", plain.Contains("(left out)", StringComparison.Ordinal));

        var named = Wording.Copy(Laptop, includeName: true, includeAddresses: false);
        Check("ticking the name puts the name in", named.Contains("somenetwork", StringComparison.Ordinal));
        Check("ticking the name does not put the addresses in", !named.Contains("192.168.1.24", StringComparison.Ordinal));

        var addressed = Wording.Copy(Laptop, includeName: false, includeAddresses: true);
        Check("ticking the addresses puts them in", addressed.Contains("192.168.1.24", StringComparison.Ordinal));
        Check("ticking the addresses puts the router in", addressed.Contains("192.168.1.1", StringComparison.Ordinal));
        Check("ticking the addresses does not put the name in", !addressed.Contains("somenetwork", StringComparison.Ordinal));

        // A machine with no link must not produce a block of empty headings.
        var nothing = Wording.Copy(ConnectionDetails.Offline, includeName: true, includeAddresses: true);
        Check("nothing connected copies one short line", nothing.Contains("Not connected", StringComparison.Ordinal));
        Check("nothing connected has no Wi-Fi section", !nothing.Contains("Wi-Fi", StringComparison.Ordinal));
    }

    private static void ArithmeticChecks()
    {
        Section("The speed test's arithmetic");

        // 1 MB in one second is 8.388 Mbps, in the decimal megabits every line is sold in.
        Eq("a megabyte a second", "8.4", Round(SpeedTest.Megabits(1024 * 1024, TimeSpan.FromSeconds(1))));
        Eq("ten megabytes in two seconds", "41.9", Round(SpeedTest.Megabits(10 * 1024 * 1024, TimeSpan.FromSeconds(2))));
        Eq("no time at all is not an infinite line", 0.0, SpeedTest.Megabits(1000, TimeSpan.Zero));

        // The lowest round trip, not the average: an average measures the queue behind the
        // slowest one as much as it measures the line.
        Eq("the lowest round trip", 11.0, SpeedTest.Lowest([19.0, 11.0, 14.0]));
        Eq("no round trips at all", null, SpeedTest.Lowest([]));

        // Jitter is the mean step from one trip to the next.
        Eq("a steady line has no jitter", 0.0, SpeedTest.Spread([10.0, 10.0, 10.0]));
        Eq("an unsteady one", 7.5, SpeedTest.Spread([10.0, 20.0, 15.0]));
        Eq("one round trip cannot show a spread", null, SpeedTest.Spread([10.0]));

        Section("Where the speed test is allowed to go");

        Check("the real host", SpeedTest.IsAllowed("https://speed.cloudflare.com"));
        Check("this computer, for the checks", SpeedTest.IsAllowed("http://localhost:1234"));
        Check("this computer by address", SpeedTest.IsAllowed("http://127.0.0.1:1234"));
        Check("plain http to anywhere else is refused", !SpeedTest.IsAllowed("http://example.com"));
        Check("a file path is refused", !SpeedTest.IsAllowed("file:///C:/somewhere"));
        Check("nonsense is refused", !SpeedTest.IsAllowed("not a url"));
    }

    private static void ResultsChecks()
    {
        Section("The list of past runs");

        Eq("no file at all", 0, Results.Parse(null).Runs.Count);
        Eq("an empty file", 0, Results.Parse("").Runs.Count);
        Eq("a file somebody broke", 0, Results.Parse("{ not json").Runs.Count);
        Eq("a file that is not the right shape", 0, Results.Parse("[1,2,3]").Runs.Count);
        Eq("a list that is null", 0, Results.Parse("{\"Runs\":null}").Runs.Count);
        Eq("a run that is null", 0, Results.Parse("{\"Runs\":[null]}").Runs.Count);

        var kept = new Results();
        for (var i = 0; i < Results.Keep + 5; i++)
        {
            kept.Add(new SpeedResult(
                new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(i),
                100, 20, 12, 2, 1000, 500));
        }

        Eq("the list stays short", Results.Keep, kept.Runs.Count);
        Eq("the newest run is first", new DateTime(2026, 12, 1, 14, 0, 0, DateTimeKind.Utc), kept.Runs[0].TakenUtc);

        kept.Clear();
        Eq("clearing empties it", 0, kept.Runs.Count);

        // A file that grew somehow — hand-edited, or written by an older build — is trimmed
        // when it is read rather than kept and quietly grown.
        var many = new Results();
        for (var i = 0; i < 40; i++)
        {
            many.Add(new SpeedResult(
                new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(i), 1, 1, 1, 1, 1, 1));
        }

        var json = System.Text.Json.JsonSerializer.Serialize(many);
        Eq("a long file is trimmed on the way in", Results.Keep, Results.Parse(json).Runs.Count);

        // A run with no time on it is not a run.
        Eq("a run with no time is dropped",
            0, Results.Parse("{\"Runs\":[{\"DownMbps\":10}]}").Runs.Count);

        Eq("a stored run reads back as a sentence",
            "100 Mbps down, 20.0 Mbps up, 12 ms — just now",
            Wording.Summary(
                new Results.Stored
                {
                    TakenUtc = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc),
                    DownMbps = 100,
                    UpMbps = 20,
                    LatencyMs = 12,
                },
                new DateTime(2026, 12, 24, 12, 0, 10, DateTimeKind.Utc)));
    }

    // ---- machines written out by hand ----

    /// <summary>
    /// This laptop's shape, with invented values everywhere a real one would be. The
    /// addresses and the name here are made up on purpose: the real ones must not be in
    /// the repository, and a check that used them would put them there.
    /// </summary>
    private static ConnectionDetails Laptop { get; } = new(
        Kind: LinkKind.WiFi,
        AdapterName: "Wi-Fi",
        AdapterDescription: "Some Wireless Adapter",
        IsUp: true,
        LinkSpeedBitsPerSecond: 866_700_000,
        IPv4: ["192.168.1.24"],
        IPv6: ["fe80::1"],
        Gateways: ["192.168.1.1"],
        DnsServers: ["192.168.1.1"],
        DhcpEnabled: true,
        Wireless: new WirelessLink(
            NetworkName: "somenetwork",
            AccessPoint: "a4:b1:00:00:00:01",
            Signal: 87,
            Rssi: -52,
            CentreKilohertz: 5_180_000,
            Channel: 36,
            Band: "5 GHz",
            BandIsCertain: true,
            PhyType: 8,
            AuthAlgorithm: 6,
            CipherAlgorithm: 4,
            Secured: true,
            ReceiveKbps: 866_700,
            TransmitKbps: 866_700));

    /// <summary>A machine this session has never seen: a desktop on a cable, with no radio.</summary>
    private static ConnectionDetails Desktop { get; } = new(
        Kind: LinkKind.Cable,
        AdapterName: "Ethernet",
        AdapterDescription: "Some Gigabit Controller",
        IsUp: true,
        LinkSpeedBitsPerSecond: 1_000_000_000,
        IPv4: ["10.0.0.5"],
        IPv6: [],
        Gateways: ["10.0.0.1"],
        DnsServers: ["10.0.0.1"],
        DhcpEnabled: false,
        Wireless: null);

    // ---- helpers ----

    private static string Round(double value) => value.ToString("0.0", CultureInfo.InvariantCulture);

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine(title);
        Console.WriteLine(new string('-', title.Length));
    }

    private static void Check(string what, bool ok)
    {
        if (ok) { _passed++; Console.WriteLine($"  ok    {what}"); }
        else { _failed++; Console.WriteLine($"  FAIL  {what}"); }
    }

    private static void Eq<T>(string what, T expected, T actual)
    {
        if (EqualityComparer<T>.Default.Equals(expected, actual))
        {
            _passed++;
            Console.WriteLine($"  ok    {what}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"  FAIL  {what}: expected {expected}, got {actual}");
        }
    }
}
