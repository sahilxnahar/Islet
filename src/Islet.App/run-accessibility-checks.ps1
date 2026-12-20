# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

<#
.SYNOPSIS
    Walks the running app with UI Automation and fails on any control a screen
    reader could not announce.

.DESCRIPTION
    Grepping the XAML for AutomationProperties.Name does not answer the question.
    A button whose content is the word "Reset" needs no Name — WPF derives one —
    while a slider, a text box or a button whose content is a private-use glyph
    has nothing to derive from and is announced as nothing, or as a square.

    So this asks the accessibility tree itself, which is what Narrator reads.
    Every page in the sidebar is opened in turn, and every control that the
    keyboard can reach is required to have a name that a person could act on.

    A name fails if it is empty, if it is a single character in the private use
    area U+E000-U+F8FF (an icon font glyph, which Narrator reads as nothing or
    as the codepoint), or if it is punctuation alone.

    A THIRD KIND OF DEFECT THIS CANNOT FIND, and probably no script can. A name
    that is present, well formed, and says the wrong thing. Every row of the
    replacements list once announced as

        Replacement { Trigger = ..., Expansion = ..., Enabled = True, ... }

    because a ListBoxItem with no name of its own falls back to the bound
    object's ToString, and the bound object was a record, so that was the
    compiler's. It is full of letters and digits, so the speakability rule below
    would wave it through, and ListItem is not in the list of types asked about
    anyway. Both would have had to be wrong for it to be caught, and fixing
    either would not have been enough.

    This is the argument for the glyph pass reporting rather than failing, and
    for reading the automation tree of a page you have just changed with your own
    eyes. That habit has now found two defects — this one and an unnamed charging
    icon — that several thousand lines of checking did not.

    WHAT THIS DOES NOT COVER, which matters as much as what it does. It walks the
    pages of the app window, reached by selecting each entry in the sidebar. It
    never sees a window that is not that one: the quick panel, the clipboard
    history, the window switcher, the volume mixer, the shelf, the scratchpad,
    the command palette, the ports window, the first-run screen, the island
    itself, and the toasts and confirmations. Those are roughly forty more
    controls, and they are the surface people touch most often, because they are
    the ones bound to hot keys.

    So "all controls have a name" from this script means "every control on a page
    of the app window", and reading it as "Islet is accessible" would be exactly
    the mistake this script exists to prevent elsewhere. Each of those windows
    needs opening before it can be walked, which is why they are not here yet.
    Run it against a running Islet:  pwsh -File src/Islet.App/run-accessibility-checks.ps1
#>

param([switch]$Quiet)

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$ErrorActionPreference = 'Stop'
$auto = [System.Windows.Automation.AutomationElement]
$scope = [System.Windows.Automation.TreeScope]

function Get-IsletWindow {
    $p = @(Get-Process Islet -ErrorAction SilentlyContinue)
    if (-not $p.Count) { throw 'Islet is not running. Start it, then run this again.' }
    $byPid = New-Object System.Windows.Automation.PropertyCondition($auto::ProcessIdProperty, [int]$p[0].Id)
    $radio = New-Object System.Windows.Automation.PropertyCondition(
        $auto::ControlTypeProperty, [System.Windows.Automation.ControlType]::RadioButton)
    foreach ($w in $auto::RootElement.FindAll($scope::Children, $byPid)) {
        # The app window is the one with a sidebar: more than a handful of radio
        # buttons. The island and the menu bar are windows of the same process.
        if ($w.FindAll($scope::Descendants, $radio).Count -ge 6) { return $w }
    }
    throw 'The Islet window is not open. Run Islet.exe --open, then run this again.'
}

# A name a screen reader can actually say.
function Test-Speakable([string]$name) {
    if ([string]::IsNullOrWhiteSpace($name)) { return $false }
    $t = $name.Trim()
    # Private use area: an icon font glyph with no text behind it.
    if ($t.Length -eq 1 -and [int][char]$t -ge 0xE000 -and [int][char]$t -le 0xF8FF) { return $false }
    if ($t -notmatch '[\p{L}\p{N}]') { return $false }
    return $true
}

$window = Get-IsletWindow
$radio = New-Object System.Windows.Automation.PropertyCondition(
    $auto::ControlTypeProperty, [System.Windows.Automation.ControlType]::RadioButton)
$pages = @()
foreach ($r in $window.FindAll($scope::Descendants, $radio)) { $pages += $r.Current.Name }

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

$violations = @()
$mute = @()
$checked = 0

foreach ($page in $pages) {
    # Select the page, then let it build.
    foreach ($r in $window.FindAll($scope::Descendants, $radio)) {
        if ($r.Current.Name -eq $page) {
            try { $r.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() } catch { }
            break
        }
    }

    # Wait for the page to stop changing, rather than sleeping a fixed 900 ms and
    # hoping. That hope was wrong: a page still building when the walk began had
    # its controls filed under the *previous* page's heading, and some never
    # appeared at all — another session found eleven of its twenty-two missing
    # until the settle was lengthened, and saw the Text replacements controls
    # reported under "Coding agents". A misfiled heading is a nuisance; a control
    # that never appears is a silent pass, which is the one thing this script must
    # never produce.
    #
    # So poll until the descendant count holds steady across two reads, up to six
    # seconds. Pages that load data — agents, running apps, displays — take longer
    # than a constant can predict, and a constant large enough for the slowest
    # would make every run crawl.
    $settled = -1
    for ($wait = 0; $wait -lt 30; $wait++) {
        Start-Sleep -Milliseconds 200
        $now = $window.FindAll($scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition).Count
        if ($now -eq $settled -and $wait -ge 2) { break }
        $settled = $now
    }

    foreach ($el in $window.FindAll($scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
        $ct = $el.Current.ControlType
        # Second question, and a different one: text nobody can focus, whose whole
        # name is a single glyph. The keyboard cannot reach it, so the pass above
        # never asks about it — but if that glyph is the only thing carrying a
        # fact, a screen reader user simply never learns the fact. The island's
        # charging icon was exactly this: the collapsed pill has no detail line,
        # so whether the machine was on mains was information only the icon held,
        # and it read as nothing.
        if ($ct -eq [System.Windows.Automation.ControlType]::Text -and
            -not $el.Current.IsKeyboardFocusable)
        {
            $t = $el.Current.Name
            if ($t -and $t.Trim().Length -le 2 -and $t.Trim() -notmatch '[\p{L}\p{N}]') {
                # Never quote text that came out of a list row. That is the
                # person's own data — this machine's replacements list holds bank
                # account numbers and home addresses — and a check has no business
                # putting any of it on stdout, still less into a CI log. The length
                # filter above makes a real leak unlikely rather than impossible,
                # and "unlikely" is the wrong standard for somebody else's data.
                # So a row reports as a location and a count; only chrome is quoted.
                $inRow = $false
                $up = $el
                for ($hop = 0; $hop -lt 8 -and $up; $hop++) {
                    $up = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($up)
                    if ($up -and $up.Current.ControlType -in @(
                            [System.Windows.Automation.ControlType]::List,
                            [System.Windows.Automation.ControlType]::DataItem,
                            [System.Windows.Automation.ControlType]::ListItem)) {
                        $inRow = $true; break
                    }
                }
                $mute += [pscustomobject]@{
                    Page   = $page
                    Text   = if ($inRow) { $null } else { $t.Trim() }
                    InData = $inRow
                }
            }
            continue
        }

        if ($interesting -notcontains $ct) { continue }
        if (-not $el.Current.IsKeyboardFocusable) { continue }
        $checked++
        if (Test-Speakable $el.Current.Name) { continue }
        $violations += [pscustomobject]@{
            Page = $page
            Kind = $ct.ProgrammaticName -replace '^ControlType\.', ''
            Id   = $el.Current.AutomationId
            Name = $el.Current.Name
        }
    }
}

if (-not $Quiet) {
    "Pages walked      : {0}" -f $pages.Count
    "Controls checked  : {0}" -f $checked
    ""
}

if ($violations.Count -eq 0) {
    "All {0} focusable controls across {1} pages have a name a screen reader can say." -f $checked, $pages.Count
# Reported, never failed on. A bare glyph beside a label that already says the
# thing is decoration and correct; a bare glyph carrying a fact on its own is a
# defect. This script cannot tell which, and guessing would either cry wolf or
# wave the real ones through, so it lists them and leaves the judgement to a
# person who can see the screen.
if ($mute.Count -gt 0) {
    ""
    "{0} glyph(s) with no words, which a screen reader reads as nothing:" -f $mute.Count
    $mute | Group-Object Page | ForEach-Object {
        "  {0}: {1}" -f $_.Name, (($_.Group | ForEach-Object { if ($_.InData) { "<a row of your own data>" } else { $_.Text } } | Select-Object -Unique) -join " ")
    }
    "Each is a defect only if it carries a fact no nearby text repeats. Where it"
    "does, give it AutomationProperties.Name saying the fact, not the shape."
}
    ""
    "The pages walked are the ones the sidebar lists, and the sidebar lists only"
    "modules that are switched on. Turn more on and the count rises; the number is"
    "not a stable denominator and two runs are comparable only at equal settings."
    ""
    "This covers the app window only. The quick panel, clipboard history, window"
    "switcher, mixer, shelf, scratchpad, palette, ports window, first-run screen,"
    "the island and the toasts are not walked here - about forty more controls,"
    "and the ones most often reached by hot key. This is not the same as saying"
    "that Islet is accessible."
    exit 0
}

"{0} control(s) a screen reader cannot announce:" -f $violations.Count
""
$violations | Group-Object Page | ForEach-Object {
    "  {0}" -f $_.Name
    $_.Group | ForEach-Object {
        "      {0,-10} {1}" -f $_.Kind, $(if ($_.Id) { "id=$($_.Id)" } else { '(no AutomationId)' })
    }
}
""
"Give each one AutomationProperties.Name, or a label linked with"
"AutomationProperties.LabeledBy. A slider should also carry its unit, since"
"Narrator reads the value and not what the value means."
# Reported, never failed on. A bare glyph beside a label that already says the
# thing is decoration and correct; a bare glyph carrying a fact on its own is a
# defect. This script cannot tell which, and guessing would either cry wolf or
# wave the real ones through, so it lists them and leaves the judgement to a
# person who can see the screen.
if ($mute.Count -gt 0) {
    ""
    "{0} glyph(s) with no words, which a screen reader reads as nothing:" -f $mute.Count
    $mute | Group-Object Page | ForEach-Object {
        "  {0}: {1}" -f $_.Name, (($_.Group | ForEach-Object { if ($_.InData) { "<a row of your own data>" } else { $_.Text } } | Select-Object -Unique) -join " ")
    }
    "Each is a defect only if it carries a fact no nearby text repeats. Where it"
    "does, give it AutomationProperties.Name saying the fact, not the shape."
}
exit 1
