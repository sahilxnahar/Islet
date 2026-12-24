<!--
  Islet — a Dynamic Island and utility suite for Windows.
  Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

  CONTRIBUTING.md explains all of this at length, including how to build without
  the SDK on PATH. This is the short version, to be filled in rather than read.
-->

## What this changes

<!-- One paragraph. What is different for someone using Islet after this lands. -->

## Why

<!--
  The reasoning, not the diff. If it fixes an issue, "Fixes #123" is enough.
  If something here looks wrong but is deliberate, this is the place to say so —
  most of the odd-looking code in this repository has a comment explaining itself,
  and a reviewer will ask about anything that does not.
-->

## How it was checked

<!-- Delete what does not apply; add what you did instead. -->

- [ ] `dotnet build Islet.slnx -c Release` is clean — no warnings, which this repo
      treats as errors
- [ ] `pwsh -File src/Islet.Modules.TextReplace/run-checks.ps1` passes
- [ ] `pwsh -File src/Islet.Modules.Snap/run-checks.ps1` passes — **only if this
      touches window placement.** It moves real windows and CI cannot run it
- [ ] Ran the app and used the thing that changed
- [ ] Checked the memory figure if this adds a window, a timer or a background
      thread (Task Manager, private bytes, idling at about 55 MB)

## The house rules

<!--
  These three are refused rather than reviewed, so it is worth confirming them
  rather than discovering one in review. CONTRIBUTING.md explains each.
-->

- [ ] Runs per-user. Nothing needs administrator, nothing is written outside the
      user's own profile, nothing goes in HKLM or Program Files
- [ ] Adds no telemetry, analytics, crash reporting or phoning home of any kind.
      Islet uses the network in three places, the opt-in update check, the speed test
      somebody presses Run on and the speech engine somebody presses Download for, and
      that is a promise in the README, not a default
- [ ] Adds no NuGet package without saying in "Why" what it does that the
      framework cannot
