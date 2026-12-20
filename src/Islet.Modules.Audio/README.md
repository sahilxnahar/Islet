# Audio — sound devices

Four things Windows either will not do or hides.

1. **Mute every microphone with one shortcut.** Not just the default one.
2. **A badge on screen while muted**, so nobody talks into a dead microphone.
3. **An output priority list.** Rank your outputs; Islet moves to the best one
   that is actually plugged in.
4. **Duck on unplug.** Pulling the headphones out at three in the morning does
   not wake the house.

Off by default (`EnabledByDefault => false`): it takes a hotkey and it changes
which device the machine plays through.

---

## Registering it

Nothing outside `src\Islet.Modules.Audio\` and `src\Islet.Core\Audio\` was
touched. Three edits are needed, all in files other sessions were holding.

**1. `Islet.slnx`** — next to the other modules:

```xml
<Project Path="src/Islet.Modules.Audio/Islet.Modules.Audio.csproj" />
```

**2. `src\Islet.App\Islet.App.csproj`** — a project reference, in the same
`ItemGroup` as the other modules:

```xml
<ProjectReference Include="..\Islet.Modules.Audio\Islet.Modules.Audio.csproj" />
```

**3. `src\Islet.App\App.xaml.cs`** — the using, with the others in alphabetical
order (it goes after `Islet.Modules.Alerts`, before `Islet.Modules.Clipboard`):

```csharp
using Islet.Modules.Audio;
```

and the registration, next to the other `_host.Register` lines:

```csharp
// Mute every microphone at once — the mute key and Win+Alt+K only touch the
// default one, so on a call with the laptop open and a headset plugged in the
// laptop's array stays live. Plus an output priority list, and keeping an
// unplug from being loud. Off by default: it takes a hotkey and it changes
// which device the machine plays through.
_host.Register(new AudioModule());
```

### The shortcut

**No change to `RegisterShortcuts()` is needed.** The module registers
`audio.muteMics` itself in `Start()`, the way `RadialModule` and `ShelfModule`
do, and gives it back in `Stop()`. It ships **bound to nothing**, so it cannot
collide with anything on a first run; the Shortcuts page, under *Tools*, is
where it gets a key.

The trade-off, and it is yours to make: because the module registers its own
action, the action is only listed on the Shortcuts page **while the module is
running**. The `Bind<T>` helper in `App.xaml.cs` lists an action even for a
stopped module, which is nicer for a module that is off by default. If you
prefer that, add

```csharp
Bind<AudioModule>("audio.muteMics", "Tools", "Mute every microphone", m => m.ToggleMute());
```

to `RegisterShortcuts()` **and** delete the `ShortcutRegistry.Shared.Add(...)`
block from `AudioModule.Start()` along with the `Remove` in `Stop()`. Doing both
is not harmful but is untidy: stopping the module would take the action off the
page that `App` had put there.

---

## What is where

| File | What it is |
| --- | --- |
| `AudioModule.cs` | The module. Wires the watcher, the policy, the duck and the badge together. |
| `OutputPolicy.cs` | **Pure.** Which output should be playing, given a list and what is present. |
| `DuckPlan.cs` | **Pure.** What to lower, what to restore, what to remember. |
| `MicMuter.cs` | Mutes every microphone and reads each one back. |
| `MutedBadge.cs` | The click-through always-on-top badge. |
| `AudioOptions.cs` | `%APPDATA%\Islet\audio-settings.json`, through `AtomicFile`. |
| `AudioSettingsView.cs` | The settings page, built in code like the Input and Display pages. |
| `tests\Checks.cs` | 81 headless checks. `run-checks.ps1`. |
| `probe\Program.cs` | The hardware half. Really mutes, really switches, puts both back. |

Two files were **added** to `src\Islet.Core\Audio\`, next to the Core Audio
interop that was already there:

| File | What it is |
| --- | --- |
| `AudioEndpoints.cs` | Whole devices: list, default, mute, volume. Plus the extra COM interfaces. |
| `AudioDeviceWatcher.cs` | `IMMNotificationClient` — devices arriving and leaving. |

Nothing in `CoreAudio.cs` or `AudioMixer.cs` was modified.

---

## Reusing the Mixer's interop, and what had to be added

`src\Islet.Core\Audio\CoreAudio.cs` already had the pieces the mixer needs, and
they are reused as they stand: `MMDeviceEnumerator`, `IMMDevice`,
`IAudioEndpointVolume`, `DataFlow`, `Role`, `SOk`. `AudioEndpoints.cs` sits in
the same namespace and the same folder, so it uses them directly — no second
declaration of any interface that was already there, and no edit to the file the
mixer depends on.

Four things had to be added, because endpoint work needs them and session work
does not:

- **`IMMDeviceCollection`.** `CoreAudio.IMMDeviceEnumerator.EnumAudioEndpoints`
  returns the collection as a raw `IntPtr`, because the mixer never calls it —
  it only ever asks for the default device.
- **`IPropertyStore`** and a minimal `PROPVARIANT`, to read
  `PKEY_Device_FriendlyName`. Without it the priority list is a column of GUIDs.
- **`IMMNotificationClient`**, and with it a fuller view of
  `IMMDeviceEnumerator`. The existing declaration stops after two methods; the
  notification callbacks are slots five and six, so reaching them means
  declaring the slots in between. Same coclass, same IID — a second view of one
  object, not a second object.
- **`IPolicyConfig`**, which is how the default device gets changed. See below.

---

## The three things worth knowing

### 1. Changing the default device is undocumented

There is no supported API. Windows exposes choosing a default to the user and to
nobody else. The Sound control panel does it through `IPolicyConfig`, an
undocumented interface on an undocumented coclass
(`{870AF99C-171D-4F9E-AF0D-E63DF40C2BC9}`) that has been present and unchanged
from Vista through Windows 11. Every tool that switches audio devices — NirCmd,
SoundSwitch, AudioSwitcher — uses it, because there is nothing else.

It is wrapped in exactly one place, `AudioEndpoints.SetDefault`, so that the one
unsupported call in the suite is checked for failure and degrades to "could not
switch" rather than to a crash. `IPolicyConfigVista` is tried if the modern
shape is not offered.

Dispatch is by vtable slot, which means a declaration that is off by one calls a
*different method* and may still return `S_OK`. The probe's `switch` command
therefore hands it a made-up device id first: a wrong slot would accept it.

### 2. The duck is armed, not fired

The obvious design is reactive — hear the unplug, turn the volume down. **It
cannot be made to work.** When a jack is pulled, Windows' audio engine reroutes
the stream to the new default endpoint itself, from inside the engine, and only
tells user-mode code afterwards. By the time `IMMNotificationClient` runs on our
thread the engine has already been feeding the speakers for however long that
took. Nothing in user mode is ahead of it. A reactive duck is a bet that the
notification beats the first buffer, and on a quiet night you lose that bet at
full volume.

So the duck does not race. While something else holds the default, **every other
output is already sitting at the duck level** — lowered at leisure, seconds or
hours earlier, while nothing was coming out of it. When the jack is pulled there
is nothing left to do.

Giving the volume back: a device that becomes the default while the old one is
**still present** was chosen, so its remembered level is restored. One that
becomes the default because the old one **vanished** stays quiet — that is the
entire feature — and Islet forgets the remembered level, because the slider is
yours now. Switching the module off restores everything.

### 3. The policy only ever acts on arrival or departure

One rule holds the whole feature up: if no device has come or gone, do nothing.
Without it the policy is a loop — you switch to the speakers, it sees the
headphones ranked higher, it switches back, and the Sound flyout becomes
unusable.

Inside that rule: an empty list does nothing; a device you picked by hand holds
for as long as it is plugged in; otherwise the highest-ranked present device
wins; and if none of the listed devices is present, Windows' own choice is left
exactly as it is — a list that mentions nothing plugged in is a list with no
opinion, not an instruction to pick arbitrarily.

"While it is plugged in" rather than a timer, deliberately. A thirty-second
grace period makes the same unplug behave differently depending on how long ago
you touched the flyout, and nobody can predict it.

---

## Checking it

```powershell
.\run-checks.ps1
```

81 headless checks. Nothing is muted, no volume is changed, no device is
touched, no window is opened; the only writes are into a throwaway folder under
`%TEMP%`. Safe to run while Islet is live and while somebody is on a call.

The hardware half needs the probe, which really does change things and puts them
back:

```powershell
probe\bin\Release\net10.0-windows10.0.19041.0\Islet.Modules.Audio.Probe.exe list
probe\bin\Release\net10.0-windows10.0.19041.0\Islet.Modules.Audio.Probe.exe mute
probe\bin\Release\net10.0-windows10.0.19041.0\Islet.Modules.Audio.Probe.exe duck
probe\bin\Release\net10.0-windows10.0.19041.0\Islet.Modules.Audio.Probe.exe watch 30
probe\bin\Release\net10.0-windows10.0.19041.0\Islet.Modules.Audio.Probe.exe switch 1
```

### What was proved on this machine, and what was not

This laptop has **one active output** (Realtek speaker) and **one microphone
array**. It also has a headphone-jack endpoint sitting in `UNPLUGGED`, so the
hardware for a second output exists but nothing is in it.

Proved against the real devices:

- Enumeration, friendly names from the property store, and default-device
  detection for both directions.
- **Muting the real microphone and reading the state back** — asked, read back
  `muted`, unmuted, read back `not muted`, and `AllMuted()` agreed with both.
  Restored.
- **Setting and reading an endpoint's volume** — 67% → 10% → 67%, each step read
  back. This is the call the duck is built on.
- `IPolicyConfig.SetDefaultEndpoint` resolving, returning `S_OK` for all three
  roles on a real id, and **refusing a made-up one** — which is the evidence
  that the vtable slot is right.
- `IMMNotificationClient` registering successfully, then sitting live for 150
  seconds and reporting **no** events — no spurious callbacks on an idle
  machine — and unregistering cleanly.

The machine was left exactly as it was found: speaker at 67%, microphone at 97%
and unmuted, and no `audio-settings.json` written.

**Not proved on this machine**, because it needs a second device appearing and
disappearing:

- An actual switch *between* two outputs. The switch call was exercised, but
  against the only device there is, so it did not move anything.
- A real arrival or departure event, and therefore the real latency from jack to
  callback.
- The duck end to end against a real unplug.

All three are covered by the headless checks as pure decisions, which is why
they were written that way. **The decision is checked, and the COM call
underneath each step of it is checked, but the two have not been seen joined up
on real hardware.** That is the honest state of it, and no amount of passing
checks changes it.

To close the gap, plug headphones into the jack and:

```powershell
probe\bin\Release\net10.0-windows10.0.19041.0\Islet.Modules.Audio.Probe.exe watch 30
```

Pull them out while it runs. Each line reports how long the change took to
reach us — that number is the one the duck's design argument rests on, and it
is the only thing in this module that is reasoned about rather than measured.
Then `list` should show two outputs, and `switch 1` will move between them for
real.
