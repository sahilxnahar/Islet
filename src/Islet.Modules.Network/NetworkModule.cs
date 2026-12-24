// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Network;

/// <summary>
/// "Connection" — what this machine is attached to, and how fast the line behind it is.
///
/// <para><b>On being the second thing in Islet that can contact anything.</b> The update
/// check was the first, and the rule it set is the rule this keeps: nothing leaves the
/// machine unless somebody pressed something, the page names what will be contacted before
/// the press, and no setting exists that could do it unattended. Everything above the
/// speed test — the adapter, the radio, the addresses — is read from tables Windows already
/// holds and sends nothing at all.</para>
///
/// <para><b>Start does nothing.</b> There is no timer, no watcher and no subscription to
/// Windows' network-change events: an idle Islet with this module on costs exactly what an
/// idle Islet with it off costs. The page reads when it is opened and when the user asks
/// it to, and that is the whole of it.</para>
///
/// <para>On by default. Reading what you are connected to is the harmless half, and it is
/// the half people open the page for.</para>
/// </summary>
public sealed partial class NetworkModule : IModule, IWorkspaceModule, IConfigurableModule
{
    private bool _running;

    public string Id => "network";

    public string Name => "Connection";

    public string Description =>
        "What this machine is connected to — Wi-Fi or cable, signal, band, addresses — and a speed test you press to run.";

    public bool IsAvailable => true;

    public string? UnavailableReason => null;

    public bool EnabledByDefault => true;

    /// <summary>Nothing to start. Said plainly because the absence is the point.</summary>
    public void Start() => _running = true;

    public void Stop() => _running = false;

    internal bool IsRunning => _running;

    /// <summary>Signal bars.</summary>
    public string Glyph => "\uE701";

    public object CreateWorkspaceView() => new NetworkView();

    public object CreateSettingsView() => new NetworkSettings();
}
