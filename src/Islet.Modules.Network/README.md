# Connection

What this machine is attached to, and how fast the line behind it is.

The page answers two questions. The first — Wi-Fi or cable, which network, how strong,
which band and channel, what security, which addresses, which router, which DNS servers —
is answered without sending anything at all. The second — how fast is this, really — cannot
be, and so the whole of the rest of this file is about what that costs and what is done to
keep the cost down.

## This is the second thing in Islet that can contact anything

The first is `Updater.cs`, which asks GitHub whether there is a newer release. That one set
the rule and this one keeps it:

- **Nothing happens unless somebody presses something.** No timer, no check at start-up, no
  setting that can start it. `Start()` does nothing at all: an idle Islet with this module
  on costs exactly what an idle Islet with it off costs.
- **The page names what it will contact, and how much it will spend, before the first
  press.** Every time, not once in a tour that is dismissed and never seen again.
- **There is no switch to turn it on.** That is the point of `NetworkSettings.cs` having no
  settings in it. The only switch this module could plausibly offer is one that lets the
  test run by itself, and a stored flag that sends traffic while nobody is watching is
  exactly what Islet promises not to have.
- **There is no "Run the speed test" command** in the palette either, for the same reason:
  a command runs the moment it is chosen, before the sentence above the button has been
  read. Both of this module's commands open the page.

Reading the connection — everything above the speed test — sends nothing. It is
`wlanapi.dll` asking the radio what it is already associated with and
`NetworkInterface.GetAllNetworkInterfaces` reading the adapter and routing tables Windows
already keeps. `WlanGetNetworkBssList` returns the cached beacon list and does not start a
scan.

## What the speed test sends

An HTTPS `GET` of `speed.cloudflare.com/__down?bytes=N` and an HTTPS `POST` of N zero bytes
to `/__up`.

- **User agent:** the bare word `Islet`, with no version. Identical for every copy, the same
  header the update check sends. A version string is a fact about this machine's
  installation and nothing here needs one. (`Updater.NewClient` is `internal` to
  `Islet.Core`, so `SpeedTest.NewClient` builds the same header by hand. If the parent ever
  hoists that helper into a shared place, this should use it.)
- **No account, no key, no token, no cookie, no identifier**, no query string beyond the byte
  count, and nothing about this computer.
- **HTTPS only.** `SpeedTest.IsAllowed` is a rule, not a convention: the run refuses to start
  against anything that is not `https`, with one exception for a loopback address, which is
  how the checks point it at a pretend server on this machine. Plain HTTP anywhere else
  throws before a byte moves, and there is a check that proves it.
- **The body is zeroes**, not random bytes. There is nothing from this machine in it, and a
  compressing proxy in the middle shows up as an absurd figure rather than quietly
  flattering the result.
- **About 26 MB a run**, fixed rather than adaptive, so the number the page promises
  beforehand is the number the run actually costs. The result records the bytes it really
  used, counted rather than estimated.
- **Cancellable at once.** The token reaches the stream reads, so Stop is felt mid-transfer,
  not at the end of a leg. There is a check that it stops in under two seconds.
- **On a metered connection the page says so**, in those words, above the button.
  `MeteredConnection.IsMetered()` in `Islet.Core` is what answers.

## Why Cloudflare, and what was ruled out

The feature was held to three tests: the service must not publish the user's IP address,
must not need a key, and must not forbid use from an app. Three candidates failed and one
passed.

- **M-Lab / NDT — ruled out.** It collects and *publishes* the client's public IP address,
  including in the public BigQuery dataset (`measurement-lab.ndt.ndt7_union`). That is not a
  side effect; it is the project's purpose, and it is stated plainly on
  <https://www.measurementlab.net/privacy/> and <https://www.measurementlab.net/tests/ndt/>.
  A speed test that puts a line of "this IP was here at this time, at this speed" into a
  public dataset is not something to ship inside a utility, whatever the licence says.
- **Ookla / Speedtest.net — ruled out.** Its EULA grants a personal, non-commercial licence
  to use the software through a command line interface on a single personal computer, and
  bars making the software "or any features or functionality" available to third parties.
  Shipping it inside Islet is exactly that. The authoritative terms page
  (<https://www.speedtest.net/about/terms>) could not be retrieved when this was checked, so
  this reading comes from secondary copies and is recorded here as such.
- **Netflix fast.com — ruled out.** It needs a token fetched from the page before any
  measurement can be made. That is a key by another name, taken from a private API.
- **Cloudflare `speed.cloudflare.com` — chosen.** As read on 24 December 2026:
  - *Website Terms of Use*, effective 1 August 2025: <https://www.cloudflare.com/website-terms/>
  - *Privacy Policy*, effective 4 November 2025: <https://www.cloudflare.com/privacypolicy/>
  - *`cloudflare/speedtest`*, MIT licensed, whose default endpoints are exactly the two used
    here: <https://github.com/cloudflare/speedtest>

  The terms' §8 "Artificial Intelligence Restriction" bars automated bots only for
  developing or training machine-learning models, which this is not. §7 "Prohibited Uses"
  bars use that could "overburden, disrupt or impair" Cloudflare's servers and says a user
  may not exceed or circumvent limitations "including on any API calls". §6 says that except
  as expressly authorised the Materials may not be used. **No clause addresses non-browser
  or desktop clients at all** — this use is not forbidden, not expressly permitted, and not
  contemplated. That is an honest "not forbidden", not a blessing, and it is why the test is
  kept small, manual-only and cancellable: §7's "overburden" is the clause that would bite,
  and a 26 MB transfer somebody pressed a button for is a long way from it.

  The privacy policy never mentions the speed test. Its §2 says log files "may include but
  is not limited to Internet Protocol (IP) addresses" — collection, not publication — and §4
  shares only non-personally-identifiable aggregated data. No public dataset of speed-test
  results with IP addresses was found. The `cloudflare/speedtest` README does state that
  "measurement results are collected by Cloudflare on completion for the purpose of
  calculating aggregated insights", which is why the page says the result is kept here and
  does not claim Cloudflare learns nothing.

  No account, key or token is needed. The library's `authorizationToken` is experimental,
  defaults to `null`, and the engine never requests one itself.

## The network name Windows may refuse

Since Windows 11 the SSID and the BSSID count as location data. An app without location
access gets an empty SSID and a zeroed BSSID back from the same call that fills in
everything else — no error, nothing distinguishable from a hidden network.

**Islet never asks for location and never switches it on.** `Wireless.LocationIsAllowed()`
reads the consent value under
`HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location`
read-only, and the page uses it only to explain a blank. A utility that talks you into
switching location on to read a network name has made that trade on your behalf.

**This machine cannot exercise the refused path.** Location is set to Allow on it, and
nothing here will change that to find out. So `Wireless.NameWithheld` is a pure function of
`(name, connected, locationAllowed)` and the refused case is checked by handing it the
answer a refused machine would give. The sentence it produces was read, but never produced
by a real refusal.

## Which band, and whether we actually know

A channel number cannot tell 2.4 GHz from 6 GHz, because 6 GHz numbers its channels from 1
as well. So the band is taken from `WLAN_BSS_ENTRY.ulChCenterFrequency`, which is exact, and
falls back to the channel only when that could not be had — and then the page says it was
worked out from the channel rather than printing it as a fact.

Getting at that frequency meant walking the beacon list by offset, because `WLAN_BSS_ENTRY`
carries a 126-short rate set in the middle of it. **The stride was measured, not assumed.**
On this machine the list reported 16 entries whose first `ulIeOffset` was 5760, which is
16 × 360: the information elements sit in one blob *after* the array, so the entries are a
fixed 360 bytes apart even though `dwTotalSize` is far larger than 360 each. An earlier
guard that required `dwTotalSize == 8 + count × 360` was wrong for that reason and silently
threw the frequency away; the guard now requires the list to be big enough and the first
entry's `ulIeOffset` to point past the end of an entry. If a future Windows grows the
struct, both checks are likely to fail and the page falls back to the channel. If a wrong
layout slipped past both, the number would not land in any Wi-Fi band and
`Wifi.BandFromFrequency` would refuse it. There is no path on which a made-up band is
printed as a fact.

The same walk is where the measured RSSI comes from. Without it the page can only derive a
dBm from the quality, which throws information away; with it, the page says `-52 dBm` where
the estimate would have said `about -57 dBm`, and the wording tells the two apart.

## What the copy button leaves out

**The network's name and every address are left out unless the user ticks them**, and both
ticks start off each time the page opens.

The usual thing done with copied connection details is to paste them to somebody who is
helping — a forum, a support chat, a colleague. The name of the network and the addresses on
it say where this computer is and what else is on it; the radio, the band, the security and
the link rate, which are the part that is actually diagnostic, say nothing of the sort. So
the copied text keeps the second and marks where the first was with `(left out)`, which is
better than silently producing a shorter block. The access point's address is treated as an
address, not as a name: a BSSID locates a building.

`Wording.Copy` is pure and the redaction has twelve checks on it, including that ticking one
does not let the other out.

## Files

| File | What it is |
| --- | --- |
| `Wifi.cs` | The WLAN API's numbers turned into words. Every method a function of its arguments. |
| `Wireless.cs` | `wlanapi.dll`: the association, the channel, the beacon list, the location consent value. |
| `Connection.cs` | The adapter tables: which adapter, link speed, addresses, gateway, DNS. |
| `SpeedTest.cs` | The one thing that sends anything. |
| `Results.cs` | The last ten runs, in `network.json`. |
| `Wording.cs` | Every sentence the page says, as functions of their arguments. |
| `NetworkView.cs` | The page. |
| `NetworkSettings.cs` | A settings page with no settings, which says what the module contacts. |
| `NetworkModule.cs`, `NetworkCommands.cs` | The module and its two commands. |
| `tests/` | 119 checks. `.\run-checks.ps1`. |
| `harness/` | The page in a window of its own: `--dump`, `--shot`, `--light`, `--speed`. |

`network.json` holds a time and the figures, and **nothing about the network a run happened
on**. A list of "where this laptop was and how fast it was there" is a history of somebody's
movements, and a speed test does not need one to be useful. Ten runs, and a button that
empties the file.

## What the parent session has to add

Nothing outside this folder has been touched. These are the exact lines.

**`Islet.slnx`** — beside the other module projects:

```xml
<Project Path="src/Islet.Modules.Network/Islet.Modules.Network.csproj" />
```

**`src/Islet.App/Islet.App.csproj`** — with the other `ProjectReference` entries:

```xml
<ProjectReference Include="..\Islet.Modules.Network\Islet.Modules.Network.csproj" />
```

**`src/Islet.App/App.xaml.cs`** — a `using` beside the others, and a registration beside
`_host.Register(new MachineModule());`:

```csharp
using Islet.Modules.Network;
```

```csharp
_host.Register(new NetworkModule());
```

**`src/Islet.App/MainWindow.xaml.cs`** — three one-line additions:

```csharp
// GroupOf: beside the other ThisPc ids
"bluetooth" or "startup" or "machine" or "power" or "network" => ThisPc,
```

```csharp
// KeywordsFor
"network" => "wifi wi-fi internet connection speed test ip address dns router signal band channel ssid",
```

```csharp
// GlyphFor
"network" => "\uE701",
```

**`src/Islet.Core/DataFiles.cs`** — in `InBackup`, because the figures are a preference-like
record of this user's own line and carry nothing about the computer:

```csharp
Keep("network.json", "Past speed test results"),
```

**The three sentences that say Islet only ever contacts GitHub.** All three are now false
and each needs the same correction. Suggested replacements:

*`README.md`, in "What it does not do" (about line 142):*

> No account. No sign-up. No telemetry of any kind. Islet contacts exactly two hosts, both
> only when you ask it to: GitHub, to see whether a newer release exists and to fetch it if
> you say so, with the automatic half off until you switch it on; and
> `speed.cloudflare.com`, only while you are watching a speed test you pressed Run on. Both
> send the bare word "Islet" as their user agent and nothing else — no account, no
> identifier, nothing about your computer.

*`src/Islet.App/WelcomeWindow.xaml`, the "What it does not do" card (line 136):*

> No account, no sign-up, no telemetry, no analytics, no ads. It does not read your files,
> your keystrokes or your browsing. Two things can go over the network and both wait for
> you: an optional check against the GitHub releases page for a newer version, off until you
> switch it on, and the speed test on the Connection page, which runs only while you are
> watching it.

*`CONTRIBUTING.md`, rule 3 (line 234):* the heading and the first paragraph:

> ### 3. Offline. Two network calls, and both wait for you.
>
> Islet makes **exactly two** network calls in the entire codebase. `Updater.cs` asks GitHub
> whether a newer release exists; it is off until the user switches it on, and when it is off
> the method returns immediately without touching a socket. `SpeedTest.cs` contacts
> `speed.cloudflare.com` while the user is watching a speed test they pressed Run on; there
> is no timer, no start-up path and no setting that can start it, and the page names the host
> and the size before the first press.

The paragraph beginning "A feature that genuinely needs the network" should keep its last
sentence — "Open an issue before you write it" — and may gain the speed test as its worked
example of the answer being yes.

**Nothing in this module hides another module's switches.** The capability service in
`Islet.Core/Capabilities` is where that belongs, and `MachineQuestions.Network` already
answers whether there is a link.

## What was proved on this machine, and what was only reasoned

Verified against the real radio on an HP Victus 15 with an Intel Wi-Fi 6E AX211, and against
`netsh wlan show interfaces` run beside it:

- Wi-Fi chosen over the virtual adapters; the adapter name, the link speed, DHCP, the IPv4
  and IPv6 addresses, the gateways and the DNS server all read correctly.
- Channel 36, 5 GHz, 802.11ac, WPA2 with a password, CCMP, 866.7 Mbps, 87% signal — every
  one of them matching `netsh`.
- The centre frequency read out of the beacon list as 5 180 000 kHz, which is channel 36,
  so the band on this machine comes from the frequency and not from the channel.
- The measured RSSI of −52 dBm, matching `netsh` exactly, where the estimate from quality
  would have said −57.
- Five real runs against `speed.cloudflare.com`, which measured the line consistently at
  roughly 78–86 Mbps down and 5–7 Mbps up with a 25–27 ms delay. One run in the middle of
  the five came back at 5.6 Mbps with two seconds of jitter and the next one was normal
  again, which is what a busy line looks like and is the reason the delay figure is the
  *lowest* round trip rather than the average.
- The page drawn in both the dark and the light palette, top and bottom.

Reasoned but never observed on real hardware, and checked only against values written by
hand:

- Every band but 5 GHz, every radio but 802.11ac, every security but WPA2-personal.
- The ambiguous channel: 1–14 could be 2.4 GHz or 6 GHz, and no radio here is on one.
- A refused network name. Location is allowed on this machine and nothing here will change
  it.
- A desktop on a cable, a machine with both links up, a machine with no link at all.
- The beacon list's layout guard firing. It did not fire here once the stride was right,
  which is the correct outcome and not a test of the guard.

One bug was found by writing the checks rather than by running the code: `Wifi.Security`
had the WPA3 family off by one, so a WPA3 network would have been reported as "WPA2, no
encryption" — a frightening thing to read, and wrong. The numbers 6 through 11 are now
pinned individually.
