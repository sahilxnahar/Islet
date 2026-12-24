# Islet — a Dynamic Island and utility suite for Windows.
# Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

# A sample plug-in for Islet's command palette, in the PowerShell that comes with Windows.
# It is started once for each question, answers it, and ends.

$ErrorActionPreference = 'Stop'

# Islet reads UTF-8. What it sends is plain ASCII, with anything else written as \u1234.
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false

$asked = [Console]::In.ReadLine() | ConvertFrom-Json

# Not in the plug-in's own folder: a file that appears there counts as a change, and
# Islet would switch the plug-in off.
$file = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Jotter.txt'

# For keeping them somewhere else, and for trying this out without touching the real ones.
if ($env:JOTTER_FILE) { $file = $env:JOTTER_FILE }

if ($asked.ask -eq 'run') {
    # Enter was pressed on the row that has this as its "run". Only now is anything written.
    Add-Content -LiteralPath $file -Value $asked.run -Encoding UTF8
    @{ message = 'Written down.' } | ConvertTo-Json -Compress
    exit
}

$results = @()

if ($asked.text) {
    $results += @{ title = "Write down: $($asked.text)"; detail = $file; run = $asked.text }
}

if (Test-Path -LiteralPath $file) {
    $notes = @(Get-Content -LiteralPath $file -Tail 200 -Encoding UTF8 | Where-Object { $_.Trim() })
    [array]::Reverse($notes)

    foreach ($note in $notes) {
        if ($results.Count -ge 9) { break }
        if ($asked.text -and $note.IndexOf($asked.text, [StringComparison]::CurrentCultureIgnoreCase) -lt 0) { continue }

        # In quotes, which makes it plain text again. Get-Content ties the name of the file to
        # each line, and ConvertTo-Json would write all of that out.
        $results += @{ title = "$note"; detail = 'Written down earlier'; copy = "$note" }
    }
}

@{ results = $results } | ConvertTo-Json -Compress -Depth 4
