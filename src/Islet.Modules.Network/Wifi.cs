// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.Network;

/// <summary>
/// Turning the numbers the WLAN API answers with into words, and nothing else.
///
/// Every method is a function of its arguments. That is not tidiness: this laptop is on
/// one access point, on one channel, in one band, with one kind of security, and it will
/// still be on that one tomorrow. Every other radio — 2.4 GHz, 6 GHz, an open network, an
/// enterprise network, 802.11b through 802.11be — can only be reached by handing these
/// functions the numbers such a radio would produce, which is what the checks do.
/// </summary>
internal static class Wifi
{
    /// <summary>DOT11_PHY_TYPE, which is what a person means by "Wi-Fi 6".</summary>
    internal static string PhyType(uint type) => type switch
    {
        1 => "FHSS",
        2 => "DSSS",
        3 => "Infrared",
        4 => "802.11a / 802.11g (OFDM)",
        5 => "802.11b",
        6 => "802.11g",
        7 => "802.11n (Wi-Fi 4)",
        8 => "802.11ac (Wi-Fi 5)",
        // 9 and 10 are dot11_phy_type_dmg and dot11_phy_type_he in the published header.
        9 => "802.11ad (WiGig)",
        10 => "802.11ax (Wi-Fi 6)",
        11 => "802.11be (Wi-Fi 7)",
        _ => "Not reported",
    };

    /// <summary>
    /// DOT11_AUTH_ALGORITHM. The names people meet in their router's own settings page,
    /// not the names in the header: nobody has ever gone looking for "RSNA_PSK".
    /// </summary>
    internal static string Security(uint algorithm, bool secured) => algorithm switch
    {
        1 => "Open, with no password",
        2 => "Shared key (WEP)",
        3 => "WPA (Enterprise)",
        4 => "WPA (password)",
        5 => "WPA, no encryption",
        6 => "WPA2 (Enterprise)",
        7 => "WPA2 (password)",
        // 8 is DOT11_AUTH_ALGO_WPA3, which the header also spells WPA3_ENT_192 — the same
        // number means both. 12 upwards are vendor-specific and have no name worth printing.
        8 => "WPA3 (Enterprise, 192-bit)",
        9 => "WPA3 (password, SAE)",
        10 => "Opportunistic Wireless Encryption",
        11 => "WPA3 (Enterprise)",
        _ => secured ? "Encrypted, kind not reported" : "Open, with no password",
    };

    /// <summary>DOT11_CIPHER_ALGORITHM.</summary>
    internal static string Cipher(uint algorithm) => algorithm switch
    {
        0x00 => "None",
        0x01 => "WEP-40",
        0x02 => "TKIP",
        0x04 => "CCMP (AES)",
        0x05 => "WEP-104",
        0x06 => "BIP",
        0x08 => "GCMP",
        0x09 => "GCMP-256",
        0x0A => "CCMP-256",
        0x100 => "WPA (vendor)",
        0x101 => "WEP",
        _ => "Not reported",
    };

    /// <summary>
    /// Which band a centre frequency is in. Exact, and the reason the BSS list is worth
    /// reading at all: the channel number on its own cannot tell 2.4 GHz from 6 GHz,
    /// because 6 GHz numbers its channels from 1 as well.
    /// </summary>
    /// <param name="kilohertz">As WLAN_BSS_ENTRY.ulChCenterFrequency reports it.</param>
    internal static string? BandFromFrequency(uint kilohertz) => kilohertz switch
    {
        >= 2_400_000 and <= 2_500_000 => "2.4 GHz",
        >= 4_900_000 and <= 5_900_000 => "5 GHz",
        >= 5_925_000 and <= 7_125_000 => "6 GHz",
        >= 57_000_000 => "60 GHz",
        _ => null,
    };

    /// <summary>
    /// Which band a channel number is in, when no frequency could be had.
    ///
    /// <para>Channels 1 to 14 are the ambiguity. They are 2.4 GHz on every radio made
    /// before Wi-Fi 6E and they are also the bottom of the 6 GHz band, which numbers from
    /// 1. There is no way to tell from the number alone, so this answers 2.4 GHz — which is
    /// right far more often — and <see cref="BandIsCertain"/> tells the page to say the
    /// band is a guess rather than printing it as a fact.</para>
    /// </summary>
    internal static string? BandFromChannel(int channel) => channel switch
    {
        <= 0 => null,
        <= 14 => "2.4 GHz",
        <= 196 => "5 GHz",
        <= 233 => "6 GHz",
        _ => null,
    };

    /// <summary>False only where a channel number could mean two bands.</summary>
    internal static bool BandIsCertain(int channel) => channel is <= 0 or > 14;

    /// <summary>
    /// A signal quality, 0 to 100, as Windows' own four bars plus the number.
    ///
    /// Windows calls this a quality rather than a strength and it is not dBm: the WLAN API
    /// maps -100 dBm to 0 and -50 dBm to 100 and spreads the rest linearly between them.
    /// Saying "87%" with no word beside it invites somebody to read it as a percentage of
    /// something.
    /// </summary>
    internal static string Signal(uint quality) => quality switch
    {
        >= 80 => $"{quality}% — excellent",
        >= 60 => $"{quality}% — good",
        >= 40 => $"{quality}% — fair",
        >= 20 => $"{quality}% — weak",
        _ => $"{quality}% — very weak",
    };

    /// <summary>
    /// The rough dBm behind a quality, for people who think in dBm. Marked as rough on the
    /// page because the mapping throws information away: every quality covers half a dBm.
    /// </summary>
    internal static int DecibelMilliwatts(uint quality) => (int)(quality / 2.0) - 100;

    /// <summary>"866.7 Mbps", from the kilobits per second the API answers with.</summary>
    internal static string? LinkRate(uint kilobitsPerSecond)
    {
        if (kilobitsPerSecond == 0) return null;

        var megabits = kilobitsPerSecond / 1000.0;
        var figure = megabits.ToString(megabits >= 100 ? "0.#" : "0.##", CultureInfo.CurrentCulture);
        return figure + " Mbps";
    }
}
