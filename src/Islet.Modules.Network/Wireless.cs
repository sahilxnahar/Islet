// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Islet.Core;

namespace Islet.Modules.Network;

/// <summary>What the Wi-Fi radio says about the network it is on. Null fields mean "not reported".</summary>
/// <param name="NetworkName">The SSID. Recent Windows may withhold it; see <see cref="Wireless.NameWithheld"/>.</param>
/// <param name="AccessPoint">The BSSID — the access point's hardware address. Treated as an address, not a name.</param>
/// <param name="Signal">Quality, 0 to 100. Not dBm; see <see cref="Wifi.Signal"/>.</param>
/// <param name="Rssi">The measured signal in dBm, when the beacon list had one. Null falls back to an estimate.</param>
/// <param name="CentreKilohertz">The access point's centre frequency, when the beacon list had one.</param>
/// <param name="Channel">0 when the radio would not say.</param>
/// <param name="Band">Worked out from the frequency where one could be had, otherwise from the channel.</param>
/// <param name="BandIsCertain">False when the band was inferred from a channel number that two bands share.</param>
internal sealed record WirelessLink(
    string? NetworkName,
    string? AccessPoint,
    uint Signal,
    int? Rssi,
    uint? CentreKilohertz,
    int Channel,
    string? Band,
    bool BandIsCertain,
    uint PhyType,
    uint AuthAlgorithm,
    uint CipherAlgorithm,
    bool Secured,
    uint ReceiveKbps,
    uint TransmitKbps);

/// <summary>
/// The Wi-Fi half of the connection page, through wlanapi.dll.
///
/// <para><b>Nothing here sends a packet.</b> Every call reads state the radio and the
/// service already hold: the association it is in, the channel it is on, and the beacon
/// list it last heard. <c>WlanGetNetworkBssList</c> returns the cached list and does not
/// start a scan.</para>
///
/// <para><b>On the network name.</b> Windows 11 made the SSID and the BSSID location data.
/// An app that has not been granted location access gets an empty SSID and a zeroed BSSID
/// from the same call that fills in everything else — no error, no distinguishable failure.
/// Islet never asks for location and never switches it on, so the page's job is to notice
/// the blank and say why it is blank, which is what <see cref="NameWithheld"/> is for.</para>
/// </summary>
internal static partial class Wireless
{
    private const uint ClientVersion = 2;
    private const int Success = 0;

    private const uint OpcodeCurrentConnection = 7;
    private const uint OpcodeChannelNumber = 8;

    /// <summary>
    /// Whether the SSID came back empty for the reason Windows usually withholds it.
    ///
    /// <para>Read-only, out of the consent store the Settings app writes. Islet does not
    /// change it and does not offer to: a utility that talks you into switching location on
    /// to read a network name has made the trade for you.</para>
    /// </summary>
    internal static bool LocationIsAllowed()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location");
            return key?.GetValue("Value") as string == "Allow";
        }
        catch (Exception ex)
        {
            Log.Write($"network: could not read the location consent value: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// The sentence to put where the network name would be, or null when there is a name.
    /// Pure, so that the case this machine cannot produce — location refused — is checkable.
    /// </summary>
    internal static string? NameWithheld(string? name, bool connected, bool locationAllowed)
    {
        if (!connected) return null;
        if (!string.IsNullOrEmpty(name)) return null;

        return locationAllowed
            ? "The radio did not report a name. A hidden network has none to report."
            : "Hidden by Windows. Since Windows 11, the network name counts as location data, "
              + "and Islet has not been granted location access. Islet will not ask for it and does "
              + "not need it: nothing on this page depends on the name. Turn location on in Windows "
              + "Settings yourself if you want to see it.";
    }

    /// <summary>
    /// Everything the radio will say, or null when there is no Wi-Fi adapter, the service
    /// is not running, or nothing is associated.
    /// </summary>
    internal static WirelessLink? Read()
    {
        var opened = WlanOpenHandle(ClientVersion, IntPtr.Zero, out _, out var client);
        if (opened != Success || client == IntPtr.Zero)
        {
            // ERROR_SERVICE_NOT_ACTIVE (1062) on a machine with the WLAN service stopped,
            // which is every desktop without a wireless card. Not a fault.
            if (opened != 1062) Log.Write($"network: WlanOpenHandle returned {opened}");
            return null;
        }

        try
        {
            var guid = FirstInterface(client);
            return guid is null ? null : ReadLink(client, guid.Value);
        }
        finally
        {
            _ = WlanCloseHandle(client, IntPtr.Zero);
        }
    }

    private static Guid? FirstInterface(IntPtr client)
    {
        if (WlanEnumInterfaces(client, IntPtr.Zero, out var list) != Success || list == IntPtr.Zero) return null;

        try
        {
            var count = Marshal.ReadInt32(list, 0);
            if (count <= 0) return null;

            // WLAN_INTERFACE_INFO_LIST: dwNumberOfItems, dwIndex, then the array.
            // WLAN_INTERFACE_INFO is a GUID, 256 wide characters of description and a state.
            var info = Marshal.PtrToStructure<WlanInterfaceInfo>(list + 8);
            return info.InterfaceGuid;
        }
        finally
        {
            WlanFreeMemory(list);
        }
    }

    private static WirelessLink? ReadLink(IntPtr client, Guid adapter)
    {
        if (WlanQueryInterface(client, ref adapter, OpcodeCurrentConnection, IntPtr.Zero,
                out _, out var data, IntPtr.Zero) != Success || data == IntPtr.Zero)
        {
            return null;
        }

        WlanConnectionAttributes connection;
        try
        {
            connection = Marshal.PtrToStructure<WlanConnectionAttributes>(data);
        }
        finally
        {
            WlanFreeMemory(data);
        }

        // 1 is wlan_interface_state_connected. Anything else and there is no link to describe.
        if (connection.State != 1) return null;

        var association = connection.Association;
        var name = SsidText(association.SsidLength, association.Ssid);
        var bssid = MacText(association.Bssid);

        var channel = Channel(client, adapter);
        var beacon = BeaconOf(client, adapter, association.Bssid);
        var frequency = beacon?.Kilohertz;

        var band = frequency is { } khz ? Wifi.BandFromFrequency(khz) : null;
        var certain = band is not null;
        band ??= Wifi.BandFromChannel(channel);
        certain = certain || Wifi.BandIsCertain(channel);

        return new WirelessLink(
            NetworkName: name,
            AccessPoint: bssid,
            Signal: association.SignalQuality,
            Rssi: beacon?.Rssi,
            CentreKilohertz: frequency,
            Channel: channel,
            Band: band,
            BandIsCertain: certain,
            PhyType: association.PhyType,
            AuthAlgorithm: connection.Security.AuthAlgorithm,
            CipherAlgorithm: connection.Security.CipherAlgorithm,
            Secured: connection.Security.SecurityEnabled != 0,
            ReceiveKbps: association.ReceiveRate,
            TransmitKbps: association.TransmitRate);
    }

    private static int Channel(IntPtr client, Guid adapter)
    {
        if (WlanQueryInterface(client, ref adapter, OpcodeChannelNumber, IntPtr.Zero,
                out var size, out var data, IntPtr.Zero) != Success || data == IntPtr.Zero)
        {
            return 0;
        }

        try
        {
            return size >= 4 ? Marshal.ReadInt32(data) : 0;
        }
        finally
        {
            WlanFreeMemory(data);
        }
    }

    // ---- the beacon list, for the one thing a channel number cannot say ----

    /// <summary>
    /// sizeof(WLAN_BSS_ENTRY) on a 64-bit build. The entries are read by offset rather than
    /// marshalled, because the struct carries a rate set of 126 shorts in the middle of it
    /// that nothing here wants.
    ///
    /// <para>Measured, not assumed: on this machine the list reported 16 entries whose first
    /// <c>ulIeOffset</c> was 5760, which is 16 × 360 — the information elements sit in one
    /// blob after the array, so the entries themselves are a fixed 360 apart even though the
    /// list's <c>dwTotalSize</c> is much larger than 360 each.</para>
    /// </summary>
    private const int BssEntrySize = 360;

    /// <summary>WLAN_BSS_LIST is dwTotalSize and dwNumberOfItems, then the entries.</summary>
    private const int BssListHeader = 8;

    /// <summary>ulIeOffset, the last-but-one field. Read only to check the layout still holds.</summary>
    private const int IeOffsetOffset = 352;

    /// <summary>DOT11_SSID is 36 bytes, then uPhyId, so the BSSID starts here.</summary>
    private const int BssidOffset = 40;

    /// <summary>lRssi, the measured signal in dBm. 36 + 4 + 6 + 2 pad + 4 BSS type + 4 phy type.</summary>
    private const int RssiOffset = 56;

    /// <summary>
    /// ulChCenterFrequency, in kHz. 36 SSID + 4 phy id + 6 BSSID + 2 pad + 4 BSS type +
    /// 4 phy type + 4 RSSI + 4 quality + 1 in-domain + 1 pad + 2 beacon + 4 pad +
    /// 8 timestamp + 8 host timestamp + 2 capability + 2 pad.
    /// </summary>
    private const int FrequencyOffset = 92;

    /// <summary>What the beacon list had to say about the access point we are on.</summary>
    private readonly record struct Beacon(uint Kilohertz, int Rssi);

    /// <summary>
    /// The centre frequency and the measured signal of the access point we are associated
    /// with, or null.
    ///
    /// <para>This exists for one reason: a channel number cannot tell 2.4 GHz from 6 GHz,
    /// because 6 GHz numbers its channels from 1 as well. A frequency can.</para>
    ///
    /// <para>The entries are walked by offset, so the layout is checked before it is trusted:
    /// the list must be big enough to hold the entries at this stride, and the first entry's
    /// <c>ulIeOffset</c> must point past the end of an entry, which it cannot if the struct
    /// has moved. If a future Windows grows it, this returns null rather than reading a
    /// frequency out of the middle of a rate set, and the page falls back to the channel and
    /// says the band is a guess. Even if a wrong layout slipped through both checks, the
    /// number would not land in any Wi-Fi band and <see cref="Wifi.BandFromFrequency"/> would
    /// refuse it.</para>
    /// </summary>
    private static Beacon? BeaconOf(IntPtr client, Guid adapter, byte[] bssid)
    {
        if (WlanGetNetworkBssList(client, ref adapter, IntPtr.Zero, 3, false, IntPtr.Zero, out var list) != Success
            || list == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var total = (uint)Marshal.ReadInt32(list, 0);
            var count = Marshal.ReadInt32(list, 4);
            if (count <= 0) return null;

            if (total < BssListHeader + ((long)count * BssEntrySize)
                || Marshal.ReadInt32(list + BssListHeader, IeOffsetOffset) < BssEntrySize)
            {
                Log.Write($"network: the BSS list of {count} entries in {total} bytes does not match the " +
                          "layout this reads; the band will be taken from the channel instead");
                return null;
            }

            for (var i = 0; i < count; i++)
            {
                var entry = list + BssListHeader + (i * BssEntrySize);

                var same = true;
                for (var b = 0; b < 6; b++)
                {
                    if (Marshal.ReadByte(entry, BssidOffset + b) != bssid[b]) { same = false; break; }
                }

                if (same)
                {
                    return new Beacon(
                        (uint)Marshal.ReadInt32(entry, FrequencyOffset),
                        Marshal.ReadInt32(entry, RssiOffset));
                }
            }

            return null;
        }
        finally
        {
            WlanFreeMemory(list);
        }
    }


    // ---- turning bytes into text ----

    /// <summary>
    /// The SSID is up to 32 bytes with no encoding attached to them. UTF-8 is what every
    /// router in practice puts there and what Windows itself assumes.
    /// </summary>
    private static string? SsidText(uint length, byte[] ssid)
    {
        if (length == 0 || length > 32) return null;

        var text = Encoding.UTF8.GetString(ssid, 0, (int)length).Trim('\0');
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    /// <summary>Null for the all-zero address Windows substitutes when it withholds the real one.</summary>
    private static string? MacText(byte[] address)
    {
        if (address.Length < 6) return null;

        var empty = true;
        foreach (var b in address)
        {
            if (b != 0) { empty = false; break; }
        }

        return empty ? null : string.Join(':', address.Take(6).Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
    }

    // ---- wlanapi.dll ----

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WlanInterfaceInfo
    {
        public Guid InterfaceGuid;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Description;

        public uint State;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WlanAssociationAttributes
    {
        public uint SsidLength;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] Ssid;

        public uint BssType;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)]
        public byte[] Bssid;

        public uint PhyType;
        public uint PhyIndex;
        public uint SignalQuality;
        public uint ReceiveRate;
        public uint TransmitRate;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WlanSecurityAttributes
    {
        public int SecurityEnabled;
        public int OneXEnabled;
        public uint AuthAlgorithm;
        public uint CipherAlgorithm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WlanConnectionAttributes
    {
        public uint State;
        public uint ConnectionMode;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string ProfileName;

        public WlanAssociationAttributes Association;
        public WlanSecurityAttributes Security;
    }

    [DllImport("wlanapi.dll")]
    private static extern int WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiated, out IntPtr client);

    [DllImport("wlanapi.dll")]
    private static extern int WlanCloseHandle(IntPtr client, IntPtr reserved);

    [DllImport("wlanapi.dll")]
    private static extern int WlanEnumInterfaces(IntPtr client, IntPtr reserved, out IntPtr list);

    [DllImport("wlanapi.dll")]
    private static extern int WlanQueryInterface(
        IntPtr client, ref Guid adapter, uint opCode, IntPtr reserved,
        out uint dataSize, out IntPtr data, IntPtr valueType);

    [DllImport("wlanapi.dll")]
    private static extern int WlanGetNetworkBssList(
        IntPtr client, ref Guid adapter, IntPtr ssid, uint bssType,
        [MarshalAs(UnmanagedType.Bool)] bool securityEnabled, IntPtr reserved, out IntPtr list);

    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr memory);
}
