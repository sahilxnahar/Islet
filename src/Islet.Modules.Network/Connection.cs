// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Islet.Core;

namespace Islet.Modules.Network;

/// <summary>How the machine is attached to the network. The page says it in these words.</summary>
internal enum LinkKind
{
    None = 0,
    WiFi = 1,
    Cable = 2,
    Other = 3,
}

/// <summary>
/// Everything about the connection that can be had without sending a packet.
///
/// <para>The address fields are kept apart from everything else on purpose: they are the
/// part the copy button leaves out unless the user asks for them. See
/// <see cref="Wording.Copy"/>.</para>
/// </summary>
internal sealed record ConnectionDetails(
    LinkKind Kind,
    string AdapterName,
    string AdapterDescription,
    bool IsUp,
    long LinkSpeedBitsPerSecond,
    IReadOnlyList<string> IPv4,
    IReadOnlyList<string> IPv6,
    IReadOnlyList<string> Gateways,
    IReadOnlyList<string> DnsServers,
    bool DhcpEnabled,
    WirelessLink? Wireless)
{
    /// <summary>What to show when nothing is connected. Not an error: a desktop on a dead port looks like this.</summary>
    internal static ConnectionDetails Offline { get; } = new(
        LinkKind.None, "", "", false, 0,
        [], [], [], [], false, null);

    internal bool HasLink => Kind != LinkKind.None;
}

/// <summary>
/// Reads the connection out of Windows' own tables.
///
/// <para><b>Nothing here sends a packet.</b> <c>NetworkInterface.GetAllNetworkInterfaces</c>
/// and the IP properties hanging off it are a read of the routing and adapter tables the
/// stack already keeps. There is no ping, no DNS lookup, no reverse lookup of anything,
/// and nothing is asked of the router.</para>
/// </summary>
internal static class Connection
{
    internal static ConnectionDetails Read()
    {
        try
        {
            var adapters = NetworkInterface.GetAllNetworkInterfaces();
            var candidates = new List<Candidate>(adapters.Length);
            for (var i = 0; i < adapters.Length; i++) candidates.Add(Describe(adapters[i], i));

            var at = Pick(candidates);
            if (at < 0) return ConnectionDetails.Offline;

            var chosen = adapters[at];
            var kind = KindOf(chosen.NetworkInterfaceType);
            var properties = chosen.GetIPProperties();

            return new ConnectionDetails(
                Kind: kind,
                AdapterName: chosen.Name,
                AdapterDescription: chosen.Description,
                IsUp: chosen.OperationalStatus == OperationalStatus.Up,
                LinkSpeedBitsPerSecond: Speed(chosen),
                IPv4: Addresses(properties, AddressFamily.InterNetwork),
                IPv6: Addresses(properties, AddressFamily.InterNetworkV6),
                Gateways: Clean(properties.GatewayAddresses.Select(g => g.Address)),
                DnsServers: Clean(properties.DnsAddresses),
                DhcpEnabled: Dhcp(properties),
                Wireless: kind == LinkKind.WiFi ? Wireless.Read() : null);
        }
        catch (NetworkInformationException ex)
        {
            Log.Write($"network: could not read the adapter tables: {ex.Message}");
            return ConnectionDetails.Offline;
        }
    }

    /// <summary>
    /// One adapter reduced to the four things the choice turns on.
    ///
    /// <para>It exists so the choosing can be checked. <see cref="NetworkInterface"/> is
    /// abstract with no way to construct one, and so is everything it returns, so a desktop
    /// on a cable, a laptop with both a cable and Wi-Fi up, and a machine whose only live
    /// adapter is a hypervisor's switch cannot be written down as adapters. They can be
    /// written down as these.</para>
    /// </summary>
    internal readonly record struct Candidate(LinkKind Kind, bool Up, bool Routable, bool HasGateway);

    /// <summary>
    /// The adapter the machine is actually using, as an index into the list, or -1.
    ///
    /// <para>The rule is: it must be up, it must not be loopback or a tunnel, and it must
    /// have a gateway — an adapter with addresses but no gateway is a virtual switch for a
    /// hypervisor or a container, which is not how anybody reaches the internet. Of those
    /// left, a cable beats Wi-Fi, because Windows prefers it too.</para>
    /// </summary>
    internal static int Pick(IReadOnlyList<Candidate> candidates)
    {
        var best = -1;
        var bestRank = int.MaxValue;

        for (var i = 0; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            if (!candidate.Up || !candidate.Routable || !candidate.HasGateway) continue;

            var rank = candidate.Kind switch
            {
                LinkKind.Cable => 0,
                LinkKind.WiFi => 1,
                _ => 2,
            };

            if (rank >= bestRank) continue;

            best = i;
            bestRank = rank;
        }

        return best;
    }

    /// <summary>Reduces a real adapter to a <see cref="Candidate"/>. The only impure half.</summary>
    private static Candidate Describe(NetworkInterface adapter, int index)
    {
        _ = index;

        var type = adapter.NetworkInterfaceType;
        var routable = type is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel);

        var gateway = false;
        if (routable && adapter.OperationalStatus == OperationalStatus.Up)
        {
            try
            {
                gateway = adapter.GetIPProperties().GatewayAddresses.Any(g => !IsNowhere(g.Address));
            }
            catch (NetworkInformationException)
            {
                gateway = false;
            }
        }

        return new Candidate(KindOf(type), adapter.OperationalStatus == OperationalStatus.Up, routable, gateway);
    }

    internal static LinkKind KindOf(NetworkInterfaceType type) => type switch
    {
        NetworkInterfaceType.Wireless80211 => LinkKind.WiFi,
        NetworkInterfaceType.Ethernet or NetworkInterfaceType.Ethernet3Megabit
            or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx
            or NetworkInterfaceType.GigabitEthernet => LinkKind.Cable,
        _ => LinkKind.Other,
    };

    /// <summary>
    /// Zero rather than a guess when the driver will not say. A reading that is absent must
    /// never be drawn as a zero, so the page checks this before printing it.
    /// </summary>
    private static long Speed(NetworkInterface adapter)
    {
        try
        {
            var speed = adapter.Speed;
            return speed > 0 ? speed : 0;
        }
        catch (PlatformNotSupportedException)
        {
            return 0;
        }
    }

    private static List<string> Addresses(IPInterfaceProperties properties, AddressFamily family) =>
        properties.UnicastAddresses
            .Select(a => a.Address)
            .Where(a => a.AddressFamily == family && !IsNowhere(a))
            .Select(Text)
            .ToList();

    private static List<string> Clean(IEnumerable<IPAddress> addresses) =>
        addresses.Where(a => !IsNowhere(a)).Select(Text).ToList();

    /// <summary>
    /// An address that means "none". Windows leaves 0.0.0.0 and :: in these tables for an
    /// adapter that has no gateway or no DNS rather than leaving the row out.
    /// </summary>
    internal static bool IsNowhere(IPAddress address) =>
        address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any);

    /// <summary>The scope id on a link-local IPv6 address is an adapter index, not part of the address.</summary>
    private static string Text(IPAddress address) =>
        address.AddressFamily == AddressFamily.InterNetworkV6 && address.ScopeId != 0
            ? new IPAddress(address.GetAddressBytes()).ToString()
            : address.ToString();

    private static bool Dhcp(IPInterfaceProperties properties)
    {
        try
        {
            return properties.GetIPv4Properties()?.IsDhcpEnabled ?? false;
        }
        catch (NetworkInformationException)
        {
            return false;
        }
    }
}
