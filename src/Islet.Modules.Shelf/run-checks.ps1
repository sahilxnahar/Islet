# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
    Builds and runs the headless checks for the shelf and scratchpad module.

    The two that earn their keep:

      * Clearing the shelf must not touch a single file. It is the one bug in this
        module that would cost somebody their work rather than their time, so it is
        checked against real files with real contents in a temporary folder, not
        against a mock.

      * A scratchpad write killed half way must leave the previous note whole. The
        check re-runs the test program as a child process with an argument that
        makes it write the temporary file and then kill itself before the move.
        Expect to see a child process start and die; that is the check working.

    Also covered: the shelf's persistence round trip including corrupt, empty and
    newer-than-us files, paths that have gone missing, the same path added twice in
    half a dozen spellings, the debounce, the atomic write, and a buffer with a
    two-million-character line.

    No window is opened, nothing is written to %APPDATA% and nothing goes near the
    network. The only writes are into a throwaway folder under %TEMP%, which is
    deleted again. Safe to run while Islet is live.

    -ShellDrop adds fourteen more. They hand the shelf's real drag-out payload to
    Explorer's own drop handler for a folder — SHBindToObject to an IShellFolder,
    then CreateViewObject for IID_IDropTarget, which is the same object the shell
    uses for a real drop into one of its windows — and check that a move moves and
    a copy copies. They are opt-in because, unlike everything else here, they reach
    into the live shell, really move files about, and can put a progress window on
    screen. The folders they work in are still throwaway ones under %TEMP%.

    Usage:  .\run-checks.ps1
            .\run-checks.ps1 -ShellDrop
#>

[CmdletBinding()]
param(
    [switch] $ShellDrop
)

$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$project = Join-Path $PSScriptRoot 'tests\Islet.Modules.Shelf.Tests.csproj'

if ($ShellDrop) {
    & $dotnet run --project $project -c Release --nologo -- --shell-drop
}
else {
    & $dotnet run --project $project -c Release --nologo
}

exit $LASTEXITCODE
