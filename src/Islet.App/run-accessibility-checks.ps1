# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
.SYNOPSIS
    Walks every window Islet has with UI Automation and fails on any control a
    screen reader could not announce.

.DESCRIPTION
    Grepping the XAML for AutomationProperties.Name does not answer the question.
    A button whose content is the word "Reset" needs no Name — WPF derives one —
    while a slider, a text box or a button whose content is a private-use glyph
    has nothing to derive from and is announced as nothing, or as a square.

    So this asks the accessibility tree itself, which is what Narrator reads.

    THREE QUESTIONS ARE ASKED OF EVERY WINDOW.

    1. Every control the keyboard can reach has a name a person could act on. A
       name fails if it is empty, if it is a single character in the private use
       area U+E000-U+F8FF (an icon font glyph, which Narrator reads as nothing or
       as the codepoint), or if it is punctuation alone.

    2. No list row wears the bound object's ToString as its name. This is the
       defect that used to be described here as the kind no script could find.
       Every row of the replacements list once announced as

           Replacement { Trigger = ..., Expansion = ..., Enabled = True, ... }

       because a ListBoxItem with no name of its own falls back to the bound
       object's ToString, and the bound object was a record, so that was the
       compiler's. It is full of letters and digits, so question 1 waves it
       through. It turns out a script can find it after all, by asking a narrower
       question than "is there a name": a name shaped like `Type { Prop = value }`
       or like a bare `Namespace.Type` is a compiler's name, not a person's. That
       is question 2, and it fails the run.

    3. Text that nobody can focus, whose whole name is a glyph. The keyboard
       cannot reach it, so question 1 never asks about it — but if that glyph is
       the only thing carrying a fact, a screen reader user never learns the fact.
       The island's charging icon was exactly this. Reported, never failed on: a
       bare glyph beside a label that already says the thing is decoration and
       correct, and no script can tell the two apart.

    WHAT IS WALKED. The app window, page by page, through the running Islet — and
    every other window the suite has, through src\Islet.A11y.Harness, which builds
    each one directly. That harness exists because the rest of these windows are
    opened by a hot key and nothing here can press a key: this machine guards
    against synthetic keyboard input, and the one harness that did drive the
    desktop by hand deleted twenty-three items out of the user's profile.

    WHAT IS NOT WALKED, which still matters as much as what is. The island, which
    belongs to another session's work and is skipped here deliberately rather than
    forgotten. The webcam window and the watch picker, which turn the camera on
    and start capturing the screen: they are walked only with -Intrusive, and are
    listed as not reached when it is absent. Anything the harness fails to build,
    which is named with the reason. The list of what was not reached is printed on
    every run, pass or fail, because a check that quietly skips what it cannot do
    is worse than no check.

    SOMEBODY ELSE'S DATA. Three of these windows are lists of the user's own
    material, and this machine's replacements list holds bank details and a home
    address. Two things keep it out of the output. The harness never loads it: it
    points the data folder at a fresh folder under TEMP before anything reads it,
    and seeds that with invented rows shaped like the dangerous ones. And nothing
    inside a list row is ever quoted, here or anywhere below — a row reports as a
    location and a count. The window switcher is why the second rule is not
    redundant: its rows are the titles of whatever the user has open, and no
    sandbox can fake those.

.EXAMPLE
    pwsh -File src/Islet.App/run-accessibility-checks.ps1

.EXAMPLE
    pwsh -File src/Islet.App/run-accessibility-checks.ps1 -Intrusive -SelfTest
#>

param(
    [switch]$Quiet,

    # Only the app window, the way this script worked before the harness existed.
    [switch]$AppOnly,

    # Only the harness windows. Does not need Islet to be running.
    [switch]$HarnessOnly,

    # Include the windows that do something to the machine to open: the webcam
    # window turns the camera on, the watch picker starts capturing the screen.
    [switch]$Intrusive,

    # Walk the harness's deliberately broken window and require that it fails.
    # This is the check on the checker: it answers "would this go red if it
    # should", which no number of green runs can.
    [switch]$SelfTest,

    # Use the harness binary that is already built. Without this the script
    # builds it, into TEMP, so that a running Islet.exe cannot block the build.
    [switch]$NoBuild
)

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$ErrorActionPreference = 'Stop'
$auto = [System.Windows.Automation.AutomationElement]
$scope = [System.Windows.Automation.TreeScope]
$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)

# ----------------------------------------------------------------------
# The three questions, as functions, so that the app window and every other
# window are held to exactly the same standard rather than to two drifting
# copies of it.

# A name a screen reader can actually say.
function Test-Speakable([string]$name) {
    if ([string]::IsNullOrWhiteSpace($name)) { return $false }
    $t = $name.Trim()
    # Private use area: an icon font glyph with no text behind it.
    if ($t.Length -eq 1 -and [int][char]$t -ge 0xE000 -and [int][char]$t -le 0xF8FF) { return $false }
    if ($t -notmatch '[\p{L}\p{N}]') { return $false }
    return $true
}

# A name that came from the compiler rather than from a person. Returns the kind
# of mistake, or $null when the name is fine.
#
# Both shapes below are what .NET's default ToString produces, and both are what
# a list row falls back to when its template gives the row no name of its own:
# a record prints "Type { Prop = value, ... }", everything else prints the full
# type name. Neither is a sentence anybody would choose to hear read out, and the
# first one reads the row's data out with it.
function Test-MachineName([string]$name) {
    if ([string]::IsNullOrWhiteSpace($name)) { return $null }
    $t = $name.Trim()

    if ($t -match '^(?<type>[A-Za-z_][A-Za-z0-9_`+.<>]*)\s*\{\s*[A-Za-z_][A-Za-z0-9_]*\s*=') {
        return "a record's compiler-generated ToString ($($Matches.type) { ... }), which reads the row's data out with it"
    }

    if ($t -match '^(?:[A-Za-z_][A-Za-z0-9_]*\.){2,}[A-Za-z_][A-Za-z0-9_]*$') {
        return "the bound object's type name ($t), which says nothing about the row"
    }

    return $null
}

# The kinds a person tabs to and acts on. A TabItem or a page's own nav radio is
# excluded: those are the sidebar itself, checked once as a page list.
$interesting = @(
    [System.Windows.Automation.ControlType]::Button,
    [System.Windows.Automation.ControlType]::CheckBox,
    [System.Windows.Automation.ControlType]::ComboBox,
    [System.Windows.Automation.ControlType]::Edit,
    [System.Windows.Automation.ControlType]::Slider,
    [System.Windows.Automation.ControlType]::List,
    [System.Windows.Automation.ControlType]::Hyperlink
)

$rowTypes = @(
    [System.Windows.Automation.ControlType]::ListItem,
    [System.Windows.Automation.ControlType]::DataItem,
    [System.Windows.Automation.ControlType]::TreeItem
)

$containerTypes = @(
    [System.Windows.Automation.ControlType]::List,
    [System.Windows.Automation.ControlType]::DataItem,
    [System.Windows.Automation.ControlType]::ListItem,
    [System.Windows.Automation.ControlType]::Tree,
    [System.Windows.Automation.ControlType]::TreeItem
)

# True when the element is one of WPF's own scroll bar parts.
#
# A ScrollBar is a single control as far as a person is concerned, and the four
# RepeatButtons inside it belong to the framework's template, not to Islet. They
# surface here only because a DISABLED scroll bar reports its parts as not
# keyboard focusable, which is the condition the disabled-control rule below
# looks for. Naming them would mean naming WPF's furniture in twenty windows.
function Test-InScrollBar($element) {
    # By name first. These four are WPF's own part names for the pieces of a
    # ScrollBar template and belong to no application; matching them is exact
    # where walking the tree is not, because a disabled scroll bar does not
    # always report a ScrollBar ancestor in the control view.
    if ($element.Current.AutomationId -in @(
            'PART_LineUpButton', 'PART_LineDownButton',
            'PART_LineLeftButton', 'PART_LineRightButton',
            'PageUp', 'PageDown', 'PageLeft', 'PageRight')) {
        return $true
    }

    $up = $element
    for ($hop = 0; $hop -lt 8 -and $up; $hop++) {
        $up = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($up)
        if ($up -and $up.Current.ControlType -eq [System.Windows.Automation.ControlType]::ScrollBar) { return $true }
    }
    return $false
}

# True when the element sits inside a list row, which makes its text the person's
# own data rather than the application's chrome.
function Test-InRow($element) {
    $up = $element
    for ($hop = 0; $hop -lt 8 -and $up; $hop++) {
        $up = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($up)
        if ($up -and $up.Current.ControlType -in $containerTypes) { return $true }
    }
    return $false
}

# Waits for a subtree to stop changing, rather than sleeping a fixed 900 ms and
# hoping. That hope was wrong: a page still building when the walk began had its
# controls filed under the *previous* page's heading, and some never appeared at
# all — another session found eleven of its twenty-two missing until the settle
# was lengthened. A misfiled heading is a nuisance; a control that never appears
# is a silent pass, which is the one thing this script must never produce.
function Wait-Settled($root, [int]$maxTicks = 30) {
    $settled = -1
    for ($wait = 0; $wait -lt $maxTicks; $wait++) {
        Start-Sleep -Milliseconds 200
        try {
            $now = $root.FindAll($scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition).Count
        } catch {
            return $false
        }
        if ($now -eq $settled -and $wait -ge 2) { return $true }
        $settled = $now
    }
    return $true
}

# Walks one subtree and adds to the result lists. $heading is what the findings
# are filed under: a page name for the app window, a window name otherwise.
function Invoke-Walk($root, [string]$heading, $violations, $mute, [ref]$checked) {
    foreach ($el in $root.FindAll($scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
        try { $ct = $el.Current.ControlType } catch { continue }

        # Question 3: a glyph with no words, on something nobody can focus.
        if ($ct -eq [System.Windows.Automation.ControlType]::Text -and
            -not $el.Current.IsKeyboardFocusable)
        {
            $t = $el.Current.Name
            if ($t -and $t.Trim().Length -le 2 -and $t.Trim() -notmatch '[\p{L}\p{N}]') {
                # Never quote text that came out of a list row. That is the
                # person's own data — this machine's replacements list holds bank
                # account numbers and home addresses, and the window switcher
                # lists whatever they have open — and a check has no business
                # putting any of it on stdout, still less into a CI log. The
                # length filter above makes a real leak unlikely rather than
                # impossible, and "unlikely" is the wrong standard for somebody
                # else's data. So a row reports as a location and a count; only
                # chrome is quoted.
                $inRow = Test-InRow $el
                $null = $mute.Add([pscustomobject]@{
                    Page   = $heading
                    Text   = if ($inRow) { $null } else { $t.Trim() }
                    InData = $inRow
                })
            }
            continue
        }

        # Question 2: a list row wearing the compiler's name for its contents.
        if ($ct -in $rowTypes) {
            $fault = Test-MachineName $el.Current.Name
            if ($fault) {
                # The name itself is never printed: on the replacements list it
                # IS the user's bank details. Only the shape of the mistake is.
                $null = $violations.Add([pscustomobject]@{
                    Page   = $heading
                    Kind   = 'ListRow'
                    Id     = $el.Current.AutomationId
                    Reason = "announces $fault"
                })
            }
            continue
        }

        # Question 1: a focusable control with no name a person could act on.
        if ($interesting -notcontains $ct) { continue }

        # A disabled control reports IsKeyboardFocusable as false, which used to
        # take it out of this check entirely — and a disabled control is exactly
        # the one most likely to be unnamed, because nobody tabs to it while
        # testing. Narrator still reads it, and it becomes enabled the moment the
        # checkbox above it is ticked. So: focusable, or only unfocusable because
        # it is switched off.
        if (-not $el.Current.IsKeyboardFocusable -and $el.Current.IsEnabled) { continue }
        if (-not $el.Current.IsKeyboardFocusable -and (Test-InScrollBar $el)) { continue }
        $checked.Value++
        if (Test-Speakable $el.Current.Name) { continue }
        $null = $violations.Add([pscustomobject]@{
            Page   = $heading
            Kind   = ($ct.ProgrammaticName -replace '^ControlType\.', '')
            Id     = $el.Current.AutomationId
            Reason = 'has no name a screen reader can say'
        })
    }
}

# ----------------------------------------------------------------------

$violations = [System.Collections.ArrayList]::new()
$mute = [System.Collections.ArrayList]::new()
$unreached = [System.Collections.ArrayList]::new()
$bindingFaults = [System.Collections.ArrayList]::new()
$checked = 0
$surfaces = 0
$pages = @()

# ----------------------------------------------------------------------
# The app window, page by page.

function Get-IsletWindow {
    $p = @(Get-Process Islet -ErrorAction SilentlyContinue)
    if (-not $p.Count) { throw 'Islet is not running. Start it, then run this again.' }
    $byPid = New-Object System.Windows.Automation.PropertyCondition($auto::ProcessIdProperty, [int]$p[0].Id)
    $radio = New-Object System.Windows.Automation.PropertyCondition(
        $auto::ControlTypeProperty, [System.Windows.Automation.ControlType]::RadioButton)
    foreach ($w in $auto::RootElement.FindAll($scope::Children, $byPid)) {
        # The app window is the one with a sidebar, whose rows are radio buttons that
        # say they are pages. The island and the menu bar are windows of the same process.
        foreach ($r in $w.FindAll($scope::Descendants, $radio)) {
            if ($r.Current.AutomationId -like 'page.*') { return $w }
        }
    }
    throw 'The Islet window is not open. Run Islet.exe --open, then run this again.'
}

if (-not $HarnessOnly) {
    $window = Get-IsletWindow
    $radio = New-Object System.Windows.Automation.PropertyCondition(
        $auto::ControlTypeProperty, [System.Windows.Automation.ControlType]::RadioButton)

    # A row under a closed heading is not there to be found, so every heading is opened
    # first. Islet remembers which are open, so the ones opened here are closed afterwards.
    $expand = [System.Windows.Automation.ExpandCollapsePattern]::Pattern
    $byClass = New-Object System.Windows.Automation.PropertyCondition($auto::ClassNameProperty, 'GroupHeading')
    $opened = @()
    foreach ($h in $window.FindAll($scope::Descendants, $byClass)) {
        $fold = $h.GetCurrentPattern($expand)
        if ($fold.Current.ExpandCollapseState -eq 'Collapsed') { $fold.Expand(); $opened += $fold }
    }
    $null = Wait-Settled $window

    foreach ($r in $window.FindAll($scope::Descendants, $radio)) {
        if ($r.Current.AutomationId -like 'page.*') { $pages += $r.Current.Name }
    }

    foreach ($page in $pages) {
        # Select the page, then let it build.
        foreach ($r in $window.FindAll($scope::Descendants, $radio)) {
            if ($r.Current.Name -eq $page -and $r.Current.AutomationId -like 'page.*') {
                try { $r.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() } catch { }
                break
            }
        }

        # Pages that load data — agents, running apps, displays — take longer than
        # a constant can predict, and a constant large enough for the slowest would
        # make every run crawl.
        $null = Wait-Settled $window
        Invoke-Walk $window $page $violations $mute ([ref]$checked)
        $surfaces++
    }

    foreach ($fold in $opened) { try { $fold.Collapse() } catch { } }

    # The other windows of the running process: the menu bar strip, which is a
    # window and not a page, and the island. The island is another session's work
    # and is skipped by name — said out loud at the end, not quietly dropped.
    $byPid = New-Object System.Windows.Automation.PropertyCondition(
        $auto::ProcessIdProperty, [int]@(Get-Process Islet)[0].Id)

    foreach ($w in $auto::RootElement.FindAll($scope::Children, $byPid)) {
        try {
            $name = $w.Current.Name
            $class = $w.Current.ClassName
        } catch { continue }

        if ($w.Current.NativeWindowHandle -eq $window.Current.NativeWindowHandle) { continue }

        if ($class -match 'IslandWindow' -or $name -match 'island') {
            $null = $unreached.Add([pscustomobject]@{
                What = 'The island'
                Why  = 'another session owns src\Islet.Modules.DynamicIsland; walking it here would collide with their work'
            })
            continue
        }

        # Hidden windows of a WPF process are real HWNDs with nothing in them.
        if ($w.FindAll($scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition).Count -eq 0) { continue }

        $heading = if ($name) { "$name (window)" } else { "$class (window)" }
        $null = Wait-Settled $w 12
        Invoke-Walk $w $heading $violations $mute ([ref]$checked)
        $surfaces++
    }
}

# ----------------------------------------------------------------------
# Every other window, built by the harness.

$harnessExe = $null

if (-not $AppOnly) {
    $buildRoot = Join-Path $env:TEMP 'islet-a11y-build'
    $harnessExe = Join-Path $buildRoot 'Debug\net10.0-windows10.0.19041.0\Islet.A11y.Harness.exe'
    $project = Join-Path $repoRoot 'src\Islet.A11y.Harness\Islet.A11y.Harness.csproj'

    if (-not $NoBuild) {
        # Built into TEMP on purpose. The harness references Islet.App, and MSBuild
        # cannot write Islet.exe while Islet.exe is running — which it has to be,
        # for the app-window half of this script. Two output folders is the whole
        # of the fix.
        # The private install first, and the one on PATH second. On this machine
        # the PATH `dotnet` is the Windows app-execution stub, which answers
        # `dotnet build` with "No .NET SDKs were found" and sends you to a
        # download page — so preferring PATH makes the check fail for a reason
        # that has nothing to do with accessibility.
        $dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
        if (-not (Test-Path $dotnet)) { $dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source }

        if (-not $dotnet -or -not (Test-Path $dotnet)) {
            throw "No .NET SDK found. Build $project yourself and run this again with -NoBuild."
        }

        if (-not $Quiet) { "Building the window harness..." }
        $log = & $dotnet build $project -c Debug --nologo "-p:BaseOutputPath=$buildRoot\" 2>&1
        if ($LASTEXITCODE -ne 0) {
            $log | Select-Object -Last 20
            throw "The window harness did not build, so no window but the app window was walked."
        }
    }

    if (-not (Test-Path $harnessExe)) {
        throw "The window harness is not built: $harnessExe"
    }
}

# Runs the harness for one window key and hands back its report lines.
function Invoke-Harness([string]$key, [int]$seconds) {
    $out = Join-Path $env:TEMP ("islet-a11y-{0}-{1}.txt" -f $key, $PID)
    Remove-Item $out -ErrorAction SilentlyContinue

    $process = Start-Process -FilePath $harnessExe -PassThru -WindowStyle Hidden `
        -ArgumentList '--open', $key, '--out', $out, '--seconds', $seconds

    $waited = 0
    while (-not (Test-Path $out) -and -not $process.HasExited -and $waited -lt 300) {
        Start-Sleep -Milliseconds 100
        $waited++
    }

    $lines = if (Test-Path $out) { @(Get-Content $out) } else { @() }
    Remove-Item $out -ErrorAction SilentlyContinue

    return [pscustomobject]@{ Process = $process; Lines = $lines }
}

function Stop-Harness($process) {
    try { if (-not $process.HasExited) { $process.Kill() } } catch { }
    try { $process.WaitForExit(3000) | Out-Null } catch { }
}

# Walks every window one harness run put on screen.
function Invoke-HarnessWalk([string]$key, [string]$title, $violations, $mute, $unreached, $bindingFaults, [ref]$checked, [ref]$surfaces) {
    $run = Invoke-Harness $key 90

    try {
        if ($run.Lines.Count -eq 0) {
            $null = $unreached.Add([pscustomobject]@{
                What = $title
                Why  = 'the harness said nothing within 30 seconds'
            })
            return
        }

        if ($run.Lines[0] -like 'ERROR*') {
            $f = $run.Lines[0] -split "`t"
            $null = $unreached.Add([pscustomobject]@{
                What = $title
                Why  = "the harness could not build it: $($f[1]) — $($f[2])"
            })
            return
        }

        foreach ($line in $run.Lines | Select-Object -Skip 1) {
            $f = $line -split "`t"

            # A binding WPF could not resolve. Not a control with a bad name —
            # a label that is not there at all, and the one kind of defect that
            # leaves no trace on screen beyond a blank space. The switcher's
            # subtitle line was blank for this reason and nobody noticed.
            if ($f[0] -eq 'BINDING') {
                $null = $bindingFaults.Add([pscustomobject]@{
                    Page = $title
                    Text = ($f[1..($f.Count - 1)] -join ' ')
                })
                continue
            }

            try {
                $root = $auto::FromHandle([IntPtr][int64]$f[0])
            } catch {
                $null = $unreached.Add([pscustomobject]@{
                    What = "$title — $($f[1])"
                    Why  = 'the window went away before it could be walked'
                })
                continue
            }

            $null = Wait-Settled $root 20

            # A window that has gone empty is one that hid itself between the
            # harness reporting it and this walk. Reported, not counted as clean:
            # "nothing found" and "nothing looked at" must never print the same.
            $size = $root.FindAll($scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition).Count
            if ($size -eq 0) {
                $null = $unreached.Add([pscustomobject]@{
                    What = "$title — $($f[1])"
                    Why  = 'it was on screen but its automation tree was empty when walked'
                })
                continue
            }

            Invoke-Walk $root $title $violations $mute $checked
            $surfaces.Value++
        }
    } finally {
        Stop-Harness $run.Process
    }
}

if (-not $AppOnly) {
    $listOut = Join-Path $env:TEMP "islet-a11y-list-$PID.txt"
    Remove-Item $listOut -ErrorAction SilentlyContinue
    $listing = Start-Process -FilePath $harnessExe -PassThru -WindowStyle Hidden `
        -ArgumentList '--list', '--out', $listOut
    $listing.WaitForExit(30000) | Out-Null

    $catalogue = @(Get-Content $listOut | ForEach-Object {
        $f = $_ -split "`t"
        [pscustomobject]@{ Key = $f[0]; Intrusive = ($f[1] -eq 'intrusive'); Title = $f[2] }
    })
    Remove-Item $listOut -ErrorAction SilentlyContinue

    foreach ($entry in $catalogue) {
        if ($entry.Intrusive -and -not $Intrusive) {
            $null = $unreached.Add([pscustomobject]@{
                What = $entry.Title
                Why  = 'opening it uses the hardware (camera, screen capture); run with -Intrusive to include it'
            })
            continue
        }

        # "(window)" on the end, the same as the live process's own windows get.
        # Several of these share a name with a page of the app window — there is
        # a Clipboard history page and a Clipboard history window — and findings
        # from the two were landing under one heading, which reads as one place
        # having a defect it does not have.
        Invoke-HarnessWalk $entry.Key "$($entry.Title) (window)" `
            $violations $mute $unreached $bindingFaults ([ref]$checked) ([ref]$surfaces)
    }
}

# ----------------------------------------------------------------------
# The check on the checker. A run that is green because it looked at nothing
# looks exactly like a run that is green because everything is right, and the
# only way to tell them apart is to give it something that must come back red.

$selfTestFailed = $false
$selfTestWhy = ''

if ($SelfTest -and -not $AppOnly) {
    # The broken window holds exactly three named faults — an unlabelled text
    # box, a glyph-only button, two list rows with no name of their own — and
    # one unresolvable binding. Three findings is the floor rather than the
    # exact number because the two list rows are two findings, not one.
    $expected = 3
    $found = [System.Collections.ArrayList]::new()
    $ignored = [System.Collections.ArrayList]::new()
    $skipped = [System.Collections.ArrayList]::new()
    $bindingsSeen = [System.Collections.ArrayList]::new()
    $seen = 0
    $surfacesSeen = 0

    Invoke-HarnessWalk 'broken' 'Self-test' `
        $found $ignored $skipped $bindingsSeen ([ref]$seen) ([ref]$surfacesSeen)

    if ($skipped.Count -gt 0) {
        $selfTestFailed = $true
        $selfTestWhy = "the broken window could not be opened — $($skipped[0].Why)"
    } elseif ($found.Count -lt $expected) {
        $selfTestFailed = $true
        $selfTestWhy = "the deliberately broken window produced $($found.Count) finding(s), not $expected"
    } elseif ($bindingsSeen.Count -eq 0) {
        $selfTestFailed = $true
        $selfTestWhy = "the broken window's unresolvable binding was not reported, so the binding watch is not listening"
    }
}

# ----------------------------------------------------------------------
# What it found.

function Write-Mute {
    if ($mute.Count -eq 0) { return }
    ""
    "{0} glyph(s) with no words, which a screen reader reads as nothing:" -f $mute.Count
    $mute | Group-Object Page | ForEach-Object {
        "  {0}: {1}" -f $_.Name, (($_.Group | ForEach-Object {
            if ($_.InData) { "<a row of your own data>" } else { $_.Text }
        } | Select-Object -Unique) -join " ")
    }
    "Each is a defect only if it carries a fact no nearby text repeats. Where it"
    "does, give it AutomationProperties.Name saying the fact, not the shape."
}

function Write-Bindings {
    if ($bindingFaults.Count -eq 0) { return }
    ""
    "{0} binding(s) WPF could not resolve, each one a label or value that is simply" -f $bindingFaults.Count
    "not there. These never throw and never show: the control comes up empty, which"
    "looks like a design choice. WPF writes them to a trace source nobody listens to."
    $bindingFaults | Group-Object Page | ForEach-Object {
        "  {0}" -f $_.Name
        $_.Group | ForEach-Object { "      {0}" -f $_.Text } | Select-Object -Unique
    }
}

function Write-Unreached {
    if ($unreached.Count -eq 0) {
        ""
        "Nothing was skipped: every window in the catalogue was opened and walked."
        return
    }

    ""
    "{0} thing(s) this run did NOT walk. A green tick above says nothing about these:" -f $unreached.Count
    $unreached | ForEach-Object { "  {0}`n      {1}" -f $_.What, $_.Why }
}

if (-not $Quiet) {
    "Pages walked      : {0}" -f $pages.Count
    "Surfaces walked   : {0}  (sidebar pages, plus one per window)" -f $surfaces
    "Controls checked  : {0}" -f $checked
    ""
}

if ($violations.Count -eq 0 -and -not $selfTestFailed) {
    "All {0} focusable controls across {1} surfaces have a name a screen reader can say," -f $checked, $surfaces
    "and no list row announces itself with the compiler's name for its contents."

    if ($SelfTest) {
        ""
        "Self-test: the deliberately broken window was caught, so a real break would be too."
    }

    Write-Mute
    Write-Bindings
    Write-Unreached

    ""
    "The pages walked are the ones the sidebar lists, and the sidebar lists only"
    "modules that are switched on. Turn more on and the count rises; the number is"
    "not a stable denominator and two runs are comparable only at equal settings."
    ""
    "A name that is present, well formed and says the WRONG thing is still only"
    "partly caught: question 2 finds the compiler's names, not a human one that is"
    "simply inaccurate. Read the automation tree of a page you have just changed"
    "with your own eyes."
    exit 0
}

if ($selfTestFailed) {
    "SELF-TEST FAILED: {0}." -f $selfTestWhy
    "This script cannot be trusted to go red when it should, so its green runs"
    "mean nothing either until that is fixed."
    ""
}

if ($violations.Count -gt 0) {
    "{0} control(s) a screen reader cannot announce correctly:" -f $violations.Count
    ""
    $violations | Group-Object Page | ForEach-Object {
        "  {0}" -f $_.Name
        $_.Group | ForEach-Object {
            "      {0,-10} {1}" -f $_.Kind, $(if ($_.Id) { "id=$($_.Id)" } else { '(no AutomationId)' })
            "                 {0}" -f $_.Reason
        }
    }
    ""
    "Give each one AutomationProperties.Name, or a label linked with"
    "AutomationProperties.LabeledBy. A slider should also carry its unit, since"
    "Narrator reads the value and not what the value means. A list row needs"
    "AutomationProperties.Name on the row's template, built from the fields a"
    "person would want read out — never left to the bound object's ToString."
}

Write-Mute
Write-Bindings
Write-Unreached
exit 1
