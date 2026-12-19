// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.Versioning;
using Windows.Networking.Connectivity;

namespace Islet.Core;

/// <summary>
/// Whether this machine is on a connection somebody is paying for by the megabyte.
///
/// <para>
/// It gates the background update check only. Pressing the button in the settings
/// window is an explicit instruction and is never second-guessed — a person tethered
/// to their phone who deliberately asks for an update has already weighed the cost,
/// and an app that refused them would just be in the way.
/// </para>
/// <para>
/// Windows answers <see cref="NetworkCostType.Unknown"/> more often than one would
/// like, and on a desktop with a plain Ethernet connection it sometimes answers
/// nothing at all. "Cannot tell" is treated as "not metered", because the only call
/// at stake is a few kilobytes of JSON once a day; the download, which is 60 to 200
/// MB, never starts without somebody pressing a button.
/// </para>
/// </summary>
public static class MeteredConnection
{
    [SupportedOSPlatform("windows10.0.10240.0")]
    public static bool IsMetered()
    {
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            if (profile is null) return false;

            var cost = profile.GetConnectionCost();
            if (cost is null) return false;

            // Roaming is its own answer whatever the cost type says: a connection that
            // is unmetered at home can be ruinous abroad.
            if (cost.Roaming || cost.OverDataLimit) return true;

            return cost.NetworkCostType is NetworkCostType.Fixed or NetworkCostType.Variable;
        }
        catch (Exception ex)
        {
            // The WinRT connectivity APIs throw on machines with unusual network
            // stacks — VPN clients that present a virtual adapter, some Hyper-V
            // configurations. Not being able to tell is not a reason to stop working.
            Log.Write($"Could not read the connection cost: {ex.Message}");
            return false;
        }
    }
}
