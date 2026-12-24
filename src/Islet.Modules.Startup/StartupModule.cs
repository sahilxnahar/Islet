// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Startup;

/// <summary>
/// "At sign-in" — what starts when you sign in, and what each one costs.
///
/// Start does nothing. The list is read when somebody opens the page, on a thread
/// that ends when the reading is done, so an Islet whose page is never opened pays
/// for one small object.
/// </summary>
public sealed partial class StartupModule : IModule, IWorkspaceModule
{
    public string Id => "startup";

    public string Name => "At sign-in";

    public string Description =>
        "What starts when you sign in, what each one has cost, and a switch for the ones you do not need.";

    public bool IsAvailable => true;

    public string? UnavailableReason => null;

    /// <summary>On, because it only shows you something until you press a switch on it.</summary>
    public bool EnabledByDefault => true;

    public void Start()
    {
        // Nothing to start: see the remark on the class.
    }

    public void Stop()
    {
        // Nothing was started.
    }

    /// <summary>The power symbol.</summary>
    public string Glyph => "\uE7E8";

    public object CreateWorkspaceView() => new StartupView();
}
