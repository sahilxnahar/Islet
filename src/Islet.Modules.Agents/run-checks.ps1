# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for the agents module.

    The part that matters is the classifier, and specifically its false positives.
    On the machine this was written on there are twenty processes called
    claude.exe, and twelve of them are the Claude desktop app rather than Claude
    Code. A rule that went looking for the word "claude" would report all twenty
    and be believed, because a list of running agents is exactly the kind of thing
    nobody double-checks. So most of what runs here is a table of command lines
    that look like agents and are not: a folder called claude, a program called
    claude-helper, a shell asked to run claude, a project called
    my-claude-code-clone.

    Also covered: that only console programs count — read out of the real PE
    headers of cmd.exe and notepad.exe, and of the two Claude binaries if they are
    installed; the busy/idle threshold and the arithmetic behind it; and that
    nothing beyond the executable survives the classifier, checked by feeding it a
    command line full of fake secrets and then searching every field of what comes
    out.

    It ends with a real scan of this machine, which prints what it found. That part
    asserts only that whatever it found is sane — a machine with no agents on it is
    not a failure.

    Nothing is started, stopped, written or sent anywhere. The only reads are the
    process list and a few hundred bytes of binaries already on disk. Safe to run
    while Islet is live.

    Usage:  .\run-checks.ps1
            .\run-checks.ps1 -Measure    # time WMI against the route that ships
#>

param([switch]$Measure)

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'tests\Islet.Modules.Agents.Tests.csproj'

if ($Measure) {
    # Built and then run directly rather than through `dotnet run`, which does not
    # forward the argument to a WPF-flavoured console project.
    & $dotnet build $project -c Release --nologo | Out-Null
    & (Join-Path $PSScriptRoot "tests\bin\Release\net10.0-windows10.0.19041.0\Islet.Modules.Agents.Tests.exe") measure
}
else { & $dotnet run --project $project -c Release --nologo }

exit $LASTEXITCODE
