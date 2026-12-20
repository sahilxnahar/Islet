# Alerts

Tells you when the machine has been in trouble for a while, and says nothing the
rest of the time.

Islet already reads every one of these numbers once a second to draw them on a bar.
What was missing is anyone watching them: the processor can sit pegged for an hour,
the disk can fill to its last gigabyte, and the suite that knows both facts says
nothing unless you happen to be looking at it.

## The rules, and the defaults

| Rule | Default | Why that number |
| --- | --- | --- |
| Processor load | 90% for 5 minutes | A build, a video export or a game sits at 100% for a minute at a time. That is the machine working. |
| Temperature | 93 °C for 3 minutes | The GPU in this laptop idles in the fifties and reaches the mid-eighties under load. A threshold anywhere near that fires through every evening of gaming and gets the module switched off. |
| Memory | 90% for 5 minutes | Windows will sit at 85% all day with cache it would hand back the moment anything asked. |
| Free disk | under 10 GB for 10 minutes | Gigabytes, not per cent: 5% of a 2 TB disk is a hundred gigabytes and nothing to report, while 5% of a 128 GB tablet is six and far too late. |
| Battery | under 20%, on battery, for 2 minutes | Earlier than the 10% at which Windows puts up its own warning. Never while plugged in. |
| Accessory battery | under 20% for 2 minutes | A wireless mouse, keyboard, headset or controller, per device. Paired phones are excluded by default. See below. |

Temperature is the hotter of the GPU and the processor's thermal zone. Drives are
deliberately **not** included: a drive is in trouble at around 70 °C, nowhere near
the threshold that keeps a GPU quiet through a game, so one shared number would
mean a drive rule that silently never fires.

## Sustain, and re-arming

A rule fires only when its reading stays past the threshold for the whole of its
duration. Any sample on the good side resets the streak, so a one-second spike while
something launches can never reach the end of one.

Once a rule fires it is **latched** and says nothing more, however long the condition
lasts — a notification every five seconds until the disk is emptied would be worse
than silence. It re-arms only when the reading comes back past the threshold *by a
margin* and stays there for a minute.

The margin is the part that matters. Without it, a reading sitting on the threshold
— 89.8, 90.1, 89.7, 90.2 — would re-arm and re-fire on its own noise, which is the
classic way this kind of feature becomes unusable. The margins are 10 points for the
processor, 5 °C for temperature, 5 points for memory, 5 GB for disk and 10 points for
battery.

The settle period on top of the margin puts a floor under how often one rule can ever
interrupt you: the shortest possible gap between two alerts from the same rule is the
settle period plus its full sustain period — six minutes for the processor, eleven for
the disk. That falls out of the rule rather than being bolted on as a separate
cooldown.

A missing reading breaks the streak but does not count towards recovery: a sensor that
stopped answering is not evidence that anything got better, and a latched rule stays
latched until a real reading says otherwise. A gap between samples longer than a
minute — sleep, hibernation, the clock being set — restarts every streak, because
nothing was observed in between.

## Accessory batteries

The charge left in wireless mice, keyboards, headsets and controllers. The sensor
is `Islet.Core\AccessoryBattery.cs`; this module adds the rule.

### Where the number comes from

The undocumented device property `{104EA319-6EE2-4701-BD47-8DDBF425BBE5}` property 2,
read through SetupAPI. It is the number Windows Settings itself prints beside a
Bluetooth device, it needs no elevation and no capability declaration, and a sweep of
every present device node costs about six milliseconds.

Two things about it are worth knowing before trusting it.

**It is a cached value, not a live reading.** A neighbouring property under the same
key holds the time the level was last updated. On the development machine that
timestamp was nine hours old while the device sat connected throughout. Windows
refreshes the level when the device volunteers it, which for most accessories is
minutes to hours apart. So the module sweeps once a minute rather than every tick,
and the two-minute sustain is not filtering a spike the way the processor rule does —
there are no spikes — it is guarding against a single bad read while a device
reconnects.

**One accessory is many device nodes.** The one Bluetooth device paired to the
development machine spread itself over twenty-three nodes: a GATT node, nine
identically named service children, a hands-free node, two transport nodes. All
twenty-three carried the same container id, one carried the battery level, and a
different one carried the category. Reported node by node that is twenty-three
accessories, twenty-two of them junk. So nodes are grouped by container id, and the
container id is also the key the rule keeps its per-device state under, because it
survives the device being switched off.

### What it does not cover

Only devices that report this property. A classic Bluetooth mouse often does not, and
a mouse on a vendor dongle usually does not. Those need either the HID power usage
page through `HidP_GetUsageValue` or the GATT battery service through
`Windows.Devices.Bluetooth` — both a great deal more code, and both still unable to
help a device that simply does not measure its own cell. That is the honest argument
for adding them later; it is not an argument for pretending the property covers them.

A device that reports nothing is still **listed** on the settings page, with "does
not report a level" against it, so the answer to "is Islet seeing my mouse" is on the
page. It is never warned about, and its level is never a zero. Those are different
things and the code keeps them different: `Accessory.Percent` is nullable, a property
value above 100 (255 is the usual driver filler) becomes null rather than being
clamped to 100, and the engine treats a null exactly as it treats every other missing
reading — it breaks the streak and never counts as recovery.

### Switched off, out of range

Three requirements that pull against each other, and one mechanism that satisfies all
three:

- A device that disappears has no reading, so it cannot fire while it is away.
- A missing reading never counts as recovery, so a device warned about at 15% and
  switched off **stays latched** — switching it on again says nothing. Without that,
  a headset that is toggled on and off announces itself every time.
- A device unseen for 24 hours is forgotten, latch and all, so one that comes back
  the next day still flat can say so. A latch is not a life sentence.

Continuity is measured per device, not against the sample stream, because the stream
runs perfectly well while one device is absent from it. Without that, a device seen
at 15%, gone for an hour, and seen again at 15% would have an hour-long "sustained"
breach built out of two readings.

### Phones

A phone reports its level over Bluetooth exactly as a headset does, so it arrives
through the same sensor. It is excluded from alerts by default, and there is a switch
on the page. The reason is editorial rather than technical: a phone already has an
operating system of its own shouting about its battery, and a second warning on the
laptop is noise. A mouse dying mid-sentence has nobody else to speak for it.

### Privacy

A device name is the user's own and an id is derived from the hardware address.
Neither is written to a settings file, and neither reaches the log: `AlertEvent`
carries a separate `LogMessage` for this one rule, and `AlertNotifier.LogLineFor`
prefers it, so the notification says "Sam's headphones is down to 14%" and the line
on disk says "headset battery at 14% (device name withheld)". There is a check on
that, because it is the kind of thing only ever noticed afterwards.

### For the menu bar

`src\Islet.Modules.MenuBar\Peripherals.cs` already reads this property for its own
readout, and its README says that if a second module ever wants it, it belongs in
Core and should be moved rather than copied. This is that second module, and Core now
has it. **Nothing in the MenuBar module was edited** — that module belongs to another
session. When its owner wants to make the swap, the battery half of `Peripherals.cs`
(`LowestBattery`, `BatteriesUnder`, `ReadByteProperty`, `ReadStringProperty`,
`BatteryKey`, `NameKey`, and the four SetupAPI imports) can be deleted and replaced
with:

```csharp
using Islet.Core;

// Lowest-charged accessory, for the bar. Core sweeps every present device node
// rather than guessing enumerator names, groups nodes by container so one device
// is one entry, and returns the list emptiest first.
var accessories = AccessoryBattery.Read();
var lowest = accessories.FirstOrDefault(a => a.Percent is not null);

int? percent = lowest.Percent;
string? name = lowest.Percent is null ? null : lowest.Name;
```

The Bluetooth *count* half of that file (`CountConnected`) answers a different
question and is not duplicated in Core; leave it where it is.

Two differences the owner should know about. Core sweeps **all** enumerators, not
`BTHENUM`/`BTHLE`/`BTHLEDEVICE`, which costs about five more milliseconds and picks up
anything on a dongle that reports the property. And Core groups by container, so a
device whose nodes disagree reports the lowest of them once instead of several times.

## What it costs

One `DispatcherTimer` at background priority, every five seconds.

* Processor, memory and battery are three Win32 calls between them, costing
  microseconds.
* Free space comes from `DiskAndNetwork.Disk()`, which caches for thirty seconds, so
  five ticks in six are a field read.
* Temperature is the one expensive reading: `Temperatures.Gpu` re-runs nvidia-smi
  whenever its sample is more than three seconds old, and that is a process launch.
  So it is sampled once every **thirty** seconds, and not at all when the temperature
  rule is switched off. When the menu bar is running, its own refresh keeps the cache
  warm and most of those cost nothing.
* A rule set with everything switched off stops the timer altogether.

There is no shared poll to join. Islet's once-a-second ticks belong to the menu bar
window and the island window, both of which are optional modules that only tick while
their window exists, so a watcher built on them would stop watching the moment either
was switched off.

**Nothing writes a reading to the log.** The log is for events. At a sample every five
seconds, logging readings would be seventeen thousand lines a day and would push every
real event out of the 512 KB file within hours. One line is written per alert, and
only per alert.

## Off by default

`EnabledByDefault` is false. By the letter of `IModule` this module could default to
on — it only watches and notifies, and changes nothing about how the machine behaves.
It does not, for two reasons:

* A notification is an interruption, and taking one on a first run is a thing the user
  has not agreed to. The rest of Islet asks before it puts anything in front of anyone.
* A threshold is personal. What counts as hot on this laptop is not what counts as hot
  on a desktop with three fans, so the first alert on an unconfigured machine is as
  likely to be wrong as right.

Switching it on is a thirty-second visit to its page, and the page is where the
numbers are.

## Notifications

Alerts go out as a balloon tip through Islet's existing tray icon. On Windows 10 and
11 the shell routes a balloon through the modern notification system anyway: it
arrives as a real toast, lands in the notification centre, and honours Do Not Disturb
and focus assist. Doing it "properly" with `ToastNotificationManager` would mean
either the CommunityToolkit notifications package or a registered AppUserModelID and a
COM activator, for a result the user cannot tell apart from this one — a dependency
and a setup step bought with nothing.

The module does not own a tray icon: Islet is a one-icon suite. It raises alerts
through `AlertNotifier`, and `TrayIcon` attaches itself to that at startup. With
nothing attached — in the checks, or before the app has started — an alert goes to the
log rather than vanishing.

**If Do Not Disturb is on, Windows will not show the banner.** That is correct
behaviour for a background watcher and is not a bug in this module: the alert is still
raised, still logged, and still in the module's own history on its settings page.

## Settings and history

Settings live in `%APPDATA%\Islet\alerts-settings.json`, this module's own file rather
than a corner of `Islet.Core`'s shared one — six rules with a threshold and a
duration each is a shape nobody else in the suite needs to carry.

History is in memory, newest first, capped at fifty entries, and starts empty each
time Islet starts. What the machine did last week is not worth a file, and writing one
would mean this module left something behind on a disk it is meant to be watching.

## Checks

```
.\run-checks.ps1
```

152 checks, none of which touch a sensor or wait a real five minutes: the engine is
pure logic over a clock it is handed, so a twelve-hour full disk runs in
milliseconds. The ones worth reading are in `tests\Checks.cs` under "A spike is not
an alert" and "An ordinary day fires nothing" — two hours of gaming in the
mid-eighties, a three-minute build, and an afternoon on battery, every one of which
must be silent at the shipped defaults. The accessory ones are under "Accessories": a
device switched off and on again ten times at the same level must add nothing to the
first warning, and a missing level must not read as zero even at a threshold of 1%.

Every one of these was checked by breaking the thing it tests and watching it go
red — sixteen deliberate mutations of the engine and the sensor, each of which
produced a failure naming the guarantee it broke. Two did not, first time round: a
cap check that compared against the very constant the mutation changed, and the
notifier's choice of log line, which nothing exercised at all. Both are now covered.
