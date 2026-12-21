# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for the Audio module.

    What matters here is the output priority policy and the duck, and the reason
    both are pure functions over a described situation is this machine: it has one
    speaker and one microphone array. The priority list is a feature about several
    devices appearing and disappearing, and the duck is a feature about what
    happens between two of them — so on this hardware neither could be exercised
    at all. The checks walk both through the cases the laptop cannot produce:

      - which device wins for a given list and a given set present, including when
        the top choice is absent and when the device in use is not on the list;
      - what happens when none of the listed devices is present (nothing — Windows'
        own choice is left alone, because switching to an absent device is
        switching to silence);
      - what happens when the list is empty (nothing);
      - that a device the user picked by hand is not immediately overridden, and
        that the override lapses when that device is unplugged;
      - that nothing at all happens unless a device actually arrived or left, which
        is the single rule that keeps the policy from fighting the Sound flyout;
      - that the duck lowers the idle outputs *before* the unplug rather than
        after it, restores a device the user chose, and deliberately does not
        restore one inherited from a device that was pulled out.

    Also covered: the settings round trip, including a corrupt file, an empty one,
    one from a newer version, and one listing the same device twice.

    PER-APP OUTPUT is checked the same way and for the same reason — this machine
    has one active output, so "music on the speakers while the call keeps the
    headset" cannot be performed here at all. What the checks walk through:

      - the conversion between an endpoint id and the device-interface path the
        undocumented call demands, both directions, plus the malformed inputs that
        must be refused rather than quietly mangled;
      - which applications to move and where, for a given set of pairings, running
        applications and plugged-in devices;
      - a paired device that has been unplugged: nothing is called and THE PAIRING
        IS KEPT, which is the behaviour somebody notices only when it is wrong;
      - a saved device id for a device that no longer exists at all;
      - going back to default: that it clears the override rather than pinning the
        application to whatever the default is today, that a release for a closed
        application waits rather than being lost, and that pairing an application
        again cancels a release that had not happened yet;
      - the saved pairings through the real loader: duplicates, empty rows, a
        pending release that contradicts a pairing, and the write path.

    No sound device is touched, nothing is muted, no volume is changed, no window
    is opened and nothing goes near the network. The only writes are into a
    throwaway folder under %TEMP%, which is deleted again — the real
    %APPDATA%\Islet\audio-settings.json is never read or written. Safe to run
    while Islet is live and while somebody is on a call.

    FOR THE HALF THIS CANNOT REACH, use the probe instead. It really does mute the
    microphone, really does change the default device and really does re-route a
    running application, and it puts all three back:

        probe\bin\Release\net10.0-windows10.0.19041.0\Islet.Modules.Audio.Probe.exe list
        ...                                                                        mute
        ...                                                                        duck
        ...                                                                        switch <n>
        ...                                                                        watch [seconds]
        ...                                                                        policy
        ...                                                                        apps
        ...                                                                        route <app> <device>

    `policy` is the one to run first on a new machine: it reports whether the
    undocumented per-application interface is there at all, and then hands it three
    things it must refuse and one it must accept, because a wrong vtable slot can
    return S_OK and look like success. It leaves nothing changed.

    Usage:  .\run-checks.ps1
#>

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'tests\Islet.Modules.Audio.Tests.csproj'

& $dotnet run --project $project -c Release --nologo
exit $LASTEXITCODE
