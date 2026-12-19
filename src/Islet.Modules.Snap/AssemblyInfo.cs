using System.Runtime.CompilerServices;

// The layout arithmetic and the window-eligibility rules are internal because
// nothing outside this module should depend on them, and they are exactly the
// parts that can be wrong without looking wrong. The live harness under harness\
// starts the module outside the Islet host and snaps real windows with it.
[assembly: InternalsVisibleTo("Islet.Modules.Snap.Harness")]
