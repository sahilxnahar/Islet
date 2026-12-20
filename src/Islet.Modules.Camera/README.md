# Camera preview

A live picture of the webcam in a small floating window, on `Ctrl+Alt+C`.

## Registration

Not yet wired into the app. Four lines:

1. `Islet.slnx` — add the project.
2. `src/Islet.App/Islet.App.csproj` — a `ProjectReference` to it.
3. `src/Islet.App/App.xaml.cs` — `using Islet.Modules.Camera;` and
   `_host.Register(new CameraModule());`
4. `src/Islet.App/MainWindow.xaml.cs` — a glyph for the sidebar, e.g.
   `'camera' => '\uE714'`.

Do **not** add a `Bind(...)` call in `RegisterShortcuts`: the module registers
`camera.toggle` itself in `Start()`, and a second registration would fight it.

## What it never does

No recording, no file path anywhere in the module, no frame kept beyond the one
being drawn, and `StreamingCaptureMode.Video` so the microphone is never opened.
The camera is opened when the window opens and released when it closes, so the
hardware indicator light is an honest signal.

## Checks

`probe/` is a WPF app that drives the real device: `dotnet run --project
src/Islet.Modules.Camera/probe`. Ten checks, and three notes.

It runs its body on a background thread and marshals every UI touch. That is not
ceremony — sleeping on the UI thread blocks the dispatcher, the frame callbacks
post to the dispatcher, and the probe would wait for a picture it had itself
prevented from being drawn. Its `Main` is explicitly `[STAThread]`, because
top-level statements generate one without it and WPF then throws "the calling
thread must be STA" from deep inside the framework, naming nothing here.

## What is NOT proven, and cannot be

**A second process can open this camera while Islet is previewing it.** Measured,
not assumed: Windows routes cameras through a frame server that shares them, so
`SharingMode.ExclusiveControl` excludes nobody on this hardware.

That rules out the only external test of "the camera is off". Contention cannot
observe whether the device is held, so release is backed here by the code path
and the indicator light alone. Two checks were written and deleted for this: one
asserted the second process would be refused, which is false, and one claimed
re-opening proved release, which passed with the device deliberately leaked.
A check that cannot fail is worse than no check. Those are `Note` lines now.

Also untested: a machine with no camera, a camera genuinely held by another
program, and the privacy-denied path — this machine has consent set to Allow.
