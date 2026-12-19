// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Islet.Modules.Input.Probe;

/// <summary>
/// Finds out what separates a mouse wheel from a trackpad on the machine it is run
/// on, by recording both halves of every scroll and putting them side by side.
///
/// The question it exists to answer: a WH_MOUSE_LL hook sees WM_MOUSEWHEEL with no
/// device on it, and raw input sees the device but arrives through a message queue.
/// Whether the two can be correlated at all depends on which one Windows delivers
/// first, and that is a fact about the machine, not something to assume.
///
/// Nothing is swallowed, injected or changed. Run it, scroll, press Enter.
/// </summary>
internal static class Program
{
    private sealed record HookEvent(long Ticks, int Message, int Delta, uint Flags, uint Time, IntPtr Extra);

    private sealed record RawEvent(long Ticks, IntPtr Device, ushort ButtonFlags, short Delta,
        ushort MouseFlags, int LastX, int LastY, uint Extra);

    private static readonly List<HookEvent> Hooks = [];
    private static readonly List<RawEvent> Raws = [];
    private static readonly Lock Gate = new();

    private static NativeMethods.HookProc? _hookProc;
    private static IntPtr _hook;

    [STAThread]
    private static int Main(string[] args)
    {
        var mode = args.Length > 0 ? args[0].ToLowerInvariant() : "watch";

        return mode switch
        {
            "devices" => Devices(),
            "blockinput" => BlockInputCheck(),
            "sendinput" => SendInputCheck(),
            "watch" => Watch(args.Length > 1 && int.TryParse(args[1], System.Globalization.CultureInfo.InvariantCulture, out var s) ? s : 0),
            _ => Usage(),
        };
    }

    private static int Usage()
    {
        Console.WriteLine("usage: Islet.Modules.Input.Probe [devices|watch|blockinput]");
        Console.WriteLine();
        Console.WriteLine("  devices     list every raw-input device and what this module makes of it");
        Console.WriteLine("  watch       record hook and raw-input scroll events side by side (default)");
        Console.WriteLine("  blockinput  find out whether BlockInput works without elevation here");
        return 2;
    }

    // ---- devices --------------------------------------------------------

    private static int Devices()
    {
        var all = PointingDevices.Enumerate();
        Console.WriteLine($"{all.Count} raw-input device(s)");
        Console.WriteLine();

        foreach (var device in all)
        {
            var type = device.Type switch
            {
                NativeMethods.RimTypeMouse => "mouse",
                NativeMethods.RimTypeKeyboard => "keyboard",
                NativeMethods.RimTypeHid => "hid",
                _ => $"?({device.Type})",
            };

            var usage = device.Type == NativeMethods.RimTypeHid
                ? $" usage {device.UsagePage:X2}:{device.Usage:X2}"
                : string.Empty;

            Console.WriteLine($"  {type,-8} 0x{device.Handle.ToInt64():X}{usage}");
            Console.WriteLine($"           {device.Name}");
            Console.WriteLine($"           key = {PointingDevices.DeviceKey(device.Name)}");
        }

        Console.WriteLine();
        Console.WriteLine("Classified:");
        foreach (var pointer in PointingDevices.Classify(all))
        {
            Console.WriteLine($"  0x{pointer.Handle.ToInt64():X}  {pointer.Kind,-9}  {pointer.Detail}");
        }

        return 0;
    }

    // ---- BlockInput -----------------------------------------------------

    private static int BlockInputCheck()
    {
        Console.WriteLine("Calling BlockInput(true) and immediately BlockInput(false).");
        Console.WriteLine("Nothing is held: if it works the block lasts microseconds.");
        Console.WriteLine();

        var blocked = NativeMethods.BlockInput(true);
        var error = Marshal.GetLastWin32Error();
        NativeMethods.BlockInput(false);

        Console.WriteLine(blocked
            ? "BlockInput(true) returned TRUE — it works from this process without elevation."
            : $"BlockInput(true) returned FALSE, Win32 error {error} " +
              $"({(error == 5 ? "ERROR_ACCESS_DENIED" : "see winerror.h")}).");

        return blocked ? 0 : 1;
    }

    // ---- SendInput ------------------------------------------------------

    /// <summary>
    /// Can this process inject a mouse wheel event at all, and how long does the
    /// call take?
    ///
    /// Not an idle question. A low-level mouse hook belonging to a thread that has
    /// stopped pumping sits in the system's hook chain and every injected event
    /// has to wait on it. One process wedged that way — this harness did it to
    /// itself once — and SendInput stops working for everybody until the machine
    /// is restarted. If this mode reports anything but a fast TRUE, nothing that
    /// injects input will behave.
    ///
    /// A pair of equal and opposite notches, so whatever is under the pointer ends
    /// exactly where it started.
    /// </summary>
    private static int SendInputCheck()
    {
        Console.WriteLine("Injecting one wheel notch down and one up, which cancel out.");
        Console.WriteLine();

        var ok = true;
        foreach (var delta in new[] { -120, 120 })
        {
            var started = Stopwatch.GetTimestamp();

            var inputs = new NativeMethods.Input[1];
            inputs[0].type = NativeMethods.InputMouse;
            inputs[0].u.mi = new NativeMethods.MouseInput
            {
                mouseData = unchecked((uint)delta),
                dwFlags = NativeMethods.MouseeventfWheel,
            };

            var sent = NativeMethods.SendInput(1, inputs, Marshal.SizeOf<NativeMethods.Input>());
            var error = Marshal.GetLastWin32Error();
            var took = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;

            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"  delta {delta,5}: sent {sent}, Win32 error {error}, took {took:F1} ms"));

            if (sent != 1 || took > 100) ok = false;
        }

        Console.WriteLine();
        Console.WriteLine(ok
            ? "Injection works and is fast."
            : "Injection is blocked or slow. Something is holding the input chain — "
              + "look for a process with a low-level hook and a thread that has stopped pumping.");

        return ok ? 0 : 1;
    }

    // ---- watch ----------------------------------------------------------

    private static int Watch(int seconds)
    {
        var all = PointingDevices.Enumerate();
        var pointers = PointingDevices.Classify(all);

        Console.WriteLine("Pointing devices raw input reports:");
        foreach (var pointer in pointers)
        {
            Console.WriteLine($"  0x{pointer.Handle.ToInt64():X}  {pointer.Kind,-9}  {pointer.Name}");
        }

        if (pointers.Count == 0) Console.WriteLine("  (none)");
        Console.WriteLine();

        // The raw-input window gets a thread of its own precisely so that it can
        // pump while the hook callback is running on this one. If they shared a
        // thread, no WM_INPUT could possibly be seen before the hook returned and
        // the question this probe asks would be settled by the design rather than
        // by the machine.
        var ready = new ManualResetEventSlim();
        Dispatcher? rawDispatcher = null;
        IntPtr rawWindow = IntPtr.Zero;

        var rawThread = new Thread(() =>
        {
            var parameters = new HwndSourceParameters("Islet input probe")
            {
                ParentWindow = new IntPtr(-3),   // HWND_MESSAGE
                Width = 0,
                Height = 0,
                WindowStyle = 0,
            };

            var source = new HwndSource(parameters);
            source.AddHook(RawWindowProc);
            rawWindow = source.Handle;
            rawDispatcher = Dispatcher.CurrentDispatcher;

            var registration = new[]
            {
                new NativeMethods.RawInputDevice
                {
                    UsagePage = NativeMethods.UsagePageGeneric,
                    Usage = NativeMethods.UsageMouse,
                    Flags = NativeMethods.RidevInputSink,
                    Target = rawWindow,
                },
            };

            var ok = NativeMethods.RegisterRawInputDevices(
                registration, (uint)registration.Length,
                (uint)Marshal.SizeOf<NativeMethods.RawInputDevice>());

            Console.WriteLine(ok
                ? $"Raw input registered on a message-only window (0x{rawWindow.ToInt64():X})."
                : $"RegisterRawInputDevices failed, Win32 error {Marshal.GetLastWin32Error()}.");

            ready.Set();
            Dispatcher.Run();
        })
        {
            IsBackground = true,
            Name = "Islet raw input probe",
        };

        rawThread.SetApartmentState(ApartmentState.STA);
        rawThread.Start();
        ready.Wait(TimeSpan.FromSeconds(5));

        _hookProc = HookCallback;
        _hook = NativeMethods.SetWindowsHookEx(NativeMethods.WhMouseLl, _hookProc,
            NativeMethods.GetModuleHandle(IntPtr.Zero), 0);

        if (_hook == IntPtr.Zero)
        {
            Console.WriteLine($"SetWindowsHookEx failed, Win32 error {Marshal.GetLastWin32Error()}.");
            return 1;
        }

        Console.WriteLine("Low-level mouse hook installed. Nothing is swallowed.");
        Console.WriteLine();
        Console.WriteLine(seconds > 0 ? $"Scroll with whatever you have. Stopping in {seconds} s." : "Scroll with whatever you have, then press Enter.");
        Console.WriteLine();

        // The hook needs a message pump on this thread, and Console.ReadLine does
        // not pump. Read on a worker and pump here until it comes back.
        var finished = new ManualResetEventSlim();
        var reader = new Thread(() => { if (seconds > 0) Thread.Sleep(TimeSpan.FromSeconds(seconds)); else Console.ReadLine(); finished.Set(); })
        {
            IsBackground = true,
            Name = "Islet probe console",
        };
        reader.Start();

        var frame = new DispatcherFrame();
        var poll = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(50),
        };
        poll.Tick += (_, _) => { if (finished.IsSet) frame.Continue = false; };
        poll.Start();
        Dispatcher.PushFrame(frame);
        poll.Stop();

        NativeMethods.UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        rawDispatcher?.InvokeShutdown();

        Report(pointers);
        return 0;
    }

    private static IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code == NativeMethods.HcAction)
        {
            var message = wParam.ToInt32();
            if (message is NativeMethods.WmMousewheel or NativeMethods.WmMousehwheel)
            {
                var data = Marshal.PtrToStructure<NativeMethods.MsllHookStruct>(lParam);
                var delta = (short)((data.mouseData >> 16) & 0xFFFF);

                lock (Gate)
                {
                    Hooks.Add(new HookEvent(Stopwatch.GetTimestamp(), message, delta,
                        data.flags, data.time, data.dwExtraInfo));
                }
            }
        }

        return NativeMethods.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    private static IntPtr RawWindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != NativeMethods.WmInput) return IntPtr.Zero;

        var ticks = Stopwatch.GetTimestamp();

        var size = (uint)Marshal.SizeOf<NativeMethods.RawInputMouse>();
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            var written = NativeMethods.GetRawInputData(lParam, NativeMethods.RidInput, buffer, ref size,
                (uint)Marshal.SizeOf<NativeMethods.RawInputHeader>());

            if (written != unchecked((uint)-1) && written > 0)
            {
                var raw = Marshal.PtrToStructure<NativeMethods.RawInputMouse>(buffer);
                if (raw.Header.Type == NativeMethods.RimTypeMouse)
                {
                    var isWheel = (raw.Mouse.ButtonFlags &
                        (NativeMethods.RiMouseWheel | NativeMethods.RiMouseHwheel)) != 0;

                    if (isWheel)
                    {
                        lock (Gate)
                        {
                            Raws.Add(new RawEvent(ticks, raw.Header.Device, raw.Mouse.ButtonFlags,
                                (short)raw.Mouse.ButtonData, raw.Mouse.Flags,
                                raw.Mouse.LastX, raw.Mouse.LastY, raw.Mouse.ExtraInformation));
                        }
                    }
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return IntPtr.Zero;
    }

    private static void Report(IReadOnlyList<PointingDevice> pointers)
    {
        List<HookEvent> hooks;
        List<RawEvent> raws;
        lock (Gate)
        {
            hooks = [.. Hooks];
            raws = [.. Raws];
        }

        Console.WriteLine();
        Console.WriteLine($"{hooks.Count} hook wheel event(s), {raws.Count} raw-input wheel event(s).");
        Console.WriteLine();

        if (hooks.Count == 0 && raws.Count == 0)
        {
            Console.WriteLine("Nothing recorded.");
            return;
        }

        var origin = Math.Min(
            hooks.Count > 0 ? hooks[0].Ticks : long.MaxValue,
            raws.Count > 0 ? raws[0].Ticks : long.MaxValue);

        double Ms(long ticks) => (ticks - origin) * 1000.0 / Stopwatch.Frequency;

        var kinds = pointers.ToDictionary(p => p.Handle, p => p.Kind);

        Console.WriteLine("  time ms  source      detail");
        Console.WriteLine("  -------  ----------  ------");

        var merged = hooks
            .Select(h => (h.Ticks, Line: $"hook        msg 0x{h.Message:X3} delta {h.Delta,6} " +
                                         $"flags 0x{h.Flags:X2}{(((h.Flags & NativeMethods.LlmhfInjected) != 0) ? " INJECTED" : "")} " +
                                         $"time {h.Time} extra 0x{h.Extra.ToInt64():X}"))
            .Concat(raws.Select(r => (r.Ticks, Line: $"raw input   device 0x{r.Device.ToInt64():X} " +
                                                     $"({(kinds.TryGetValue(r.Device, out var k) ? k.ToString() : "unlisted")}) " +
                                                     $"delta {r.Delta,6} buttonFlags 0x{r.ButtonFlags:X4} " +
                                                     $"mouseFlags 0x{r.MouseFlags:X4} last {r.LastX},{r.LastY} " +
                                                     $"extra 0x{r.Extra:X}")))
            .OrderBy(e => e.Ticks)
            .ToList();

        foreach (var (ticks, line) in merged)
        {
            Console.WriteLine($"  {Ms(ticks),7:F2}  {line}");
        }

        Console.WriteLine();
        Pairing(hooks, raws, Ms);
    }

    /// <summary>
    /// Matches each hook event to the nearest raw-input event and prints the gap.
    /// The sign of that gap is the whole question: positive means raw input is
    /// late and cannot be consulted inside the hook callback for the same event.
    /// </summary>
    private static void Pairing(List<HookEvent> hooks, List<RawEvent> raws, Func<long, double> ms)
    {
        if (hooks.Count == 0 || raws.Count == 0)
        {
            Console.WriteLine("Not enough of both kinds to pair up.");
            return;
        }

        Console.WriteLine("Nearest raw-input event to each hook event (raw minus hook, milliseconds):");

        var gaps = new List<double>();
        foreach (var hook in hooks)
        {
            var nearest = raws.OrderBy(r => Math.Abs(r.Ticks - hook.Ticks)).First();
            var gap = ms(nearest.Ticks) - ms(hook.Ticks);
            gaps.Add(gap);

            var agree = nearest.Delta == hook.Delta ? "same delta" : $"raw {nearest.Delta} vs hook {hook.Delta}";
            Console.WriteLine($"  {gap,+8:F2}  {agree}");
        }

        var ahead = gaps.Count(g => g < 0);
        Console.WriteLine();
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"Raw input arrived first for {ahead} of {gaps.Count}; " +
            $"median gap {Median(gaps):F2} ms, worst {gaps.Max():F2} ms."));
    }

    private static double Median(List<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }
}
