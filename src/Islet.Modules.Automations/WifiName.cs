// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Automations;

/// <summary>
/// The name of the network Wi-Fi is on, from Windows' own list of networks.
///
/// The Wi-Fi functions would tell it too, and since Windows 11 only to a program that was given
/// the right to know where the PC is. Islet never asks for that. This list is what Settings
/// shows under Network, it is not about radio, and it is open to every program. What it has is
/// Windows' name for the network, which is the Wi-Fi name unless somebody changed it.
/// </summary>
internal static class WifiName
{
    /// <summary>Empty when Wi-Fi is not connected. Not on the UI thread: another program answers.</summary>
    internal static string Read()
    {
        object? manager = null;
        IEnumConnections? connections = null;
        try
        {
            var wireless = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 && n.OperationalStatus == OperationalStatus.Up)
                .Select(n => Guid.TryParse(n.Id, out var id) ? id : Guid.Empty)
                .ToHashSet();
            if (wireless.Count == 0) return "";

            manager = new NetworkListManager();
            connections = ((INetworkListManager)manager).GetNetworkConnections();

            while (connections.Next(1, out var connection, out var got) == 0 && got == 1)
            {
                INetwork? network = null;
                try
                {
                    if (!wireless.Contains(connection.GetAdapterId())) continue;
                    network = connection.GetNetwork();
                    return Rule.Line(network.GetName(), 100);
                }
                finally
                {
                    if (network is not null) Marshal.ReleaseComObject(network);
                    Marshal.ReleaseComObject(connection);
                }
            }

            return "";
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or NetworkInformationException or UnauthorizedAccessException)
        {
            Log.Write($"automations: Windows did not say which network this is ({ex.GetType().Name})");
            return "";
        }
        finally
        {
            if (connections is not null) Marshal.ReleaseComObject(connections);
            if (manager is not null) Marshal.ReleaseComObject(manager);
        }
    }

    // Only as far down each of these as is used. The order is what counts, so what is not called
    // is still here when something after it is.

    [ComImport, Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B")]
    private class NetworkListManager;

    [ComImport, Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetworkListManager
    {
        [return: MarshalAs(UnmanagedType.IUnknown)] object GetNetworks(int flags);

        [return: MarshalAs(UnmanagedType.IUnknown)] object GetNetwork(Guid id);

        IEnumConnections GetNetworkConnections();
    }

    [ComImport, Guid("DCB00006-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IEnumConnections
    {
        [return: MarshalAs(UnmanagedType.IUnknown)] object NewEnum();

        [PreserveSig] int Next(uint wanted, out INetworkConnection connection, out uint got);
    }

    [ComImport, Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetworkConnection
    {
        INetwork GetNetwork();

        [return: MarshalAs(UnmanagedType.VariantBool)] bool IsConnectedToInternet();

        [return: MarshalAs(UnmanagedType.VariantBool)] bool IsConnected();

        int GetConnectivity();

        Guid GetConnectionId();

        Guid GetAdapterId();
    }

    [ComImport, Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetwork
    {
        [return: MarshalAs(UnmanagedType.BStr)] string GetName();
    }
}
