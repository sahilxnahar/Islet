// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Machine;

/// <summary>
/// "This machine" — what this computer can actually do, and why a switch you were
/// expecting is not there.
///
/// <para><b>It registers its probes in its constructor, not in Start.</b> That is
/// the one unusual thing about this module and it is deliberate. The two answers
/// Islet.Core cannot reach on its own — is there a Bluetooth radio, will any screen
/// give up a backlight range — live in modules, and the capability service reports
/// them as "not asked" until something supplies them. If that only happened when
/// this module were switched on, then turning the page off would quietly turn two
/// other modules' answers into Unknown, and a feature elsewhere in the suite would
/// change its behaviour because of a page nobody was looking at. Constructing the
/// module is enough; the app constructs every module at startup whether or not it
/// enables it.</para>
///
/// <para>On by default, and it has to be: it is the page that explains the absences,
/// so it cannot itself be one of them. It costs nothing until opened — Start does
/// not probe, and the first probe happens when somebody looks at the page.</para>
/// </summary>
public sealed class MachineModule : IModule, IWorkspaceModule
{
    private bool _running;

    public MachineModule() => MachineProbes.Register();

    public string Id => "machine";

    public string Name => "This machine";

    public string Description =>
        "What this computer is, what it can do, and why anything Islet cannot offer here is missing.";

    /// <summary>
    /// Available everywhere. A page about what the hardware supports that greyed
    /// itself out on unusual hardware would be a joke at the user's expense.
    /// </summary>
    public bool IsAvailable => true;

    public string? UnavailableReason => null;

    public bool EnabledByDefault => true;

    /// <summary>
    /// Nothing happens here. The probes cost two registry enumerations and a device
    /// sweep, and most sessions never open the page; the first look is what pays for
    /// them, through <see cref="Capabilities.Current"/>.
    /// </summary>
    public void Start() => _running = true;

    public void Stop() => _running = false;

    /// <summary>Whether the host has started this module. Nothing on the page depends on it.</summary>
    internal bool IsRunning => _running;

    /// <summary>A laptop.</summary>
    public string Glyph => "\uE7F8";

    /// <summary>
    /// The page is built when somebody looks at it, and it probes on first use.
    /// It is shown whether or not the module is running, because a page that
    /// explains absences must not itself be one.
    /// </summary>
    public object CreateWorkspaceView() => new MachineView();
}
