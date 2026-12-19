// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

namespace Islet.Modules.Input.Tests;

/// <summary>
/// Headless checks for the Input module.
///
/// Same shape as the other modules' suites: a console program, no framework, no
/// packages. Nothing here needs a mouse, a trackpad or a second monitor, and
/// nothing is written outside memory.
///
/// Two things it is really for.
///
/// <para>The wheel-versus-trackpad classifier. This machine has a trackpad and no
/// mouse, so the one case the feature exists for cannot be produced on it at all.
/// The classifier is therefore written as a pure object that is told what raw
/// input saw, and the checks feed it recorded shapes of both: a wheel's discrete
/// 120-unit notches at human speed, and a precision touchpad's dense stream of
/// part-notches. That is the only way this logic gets exercised here.</para>
///
/// <para>The lock's way out. <see cref="LockChecks"/> installs real hooks and
/// throws on purpose, because a try/finally that has never been made to run is a
/// claim rather than a fact. The hooks exist for the few microseconds between
/// installing them and the throw; if the finally did not work, this check is what
/// would say so.</para>
/// </summary>
internal static class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        NativeChecks();
        StructChecks();
        DeviceKeyChecks();
        DeviceClassifyChecks();
        ClassifierDeviceChecks();
        ClassifierShapeChecks();
        InvertDecisionChecks();
        CountdownChecks();
        EscapeChecks();
        OptionsChecks();
        LockChecks();

        Console.WriteLine();
        if (_failed == 0)
        {
            Console.WriteLine($"All {_passed} checks passed.");
            return 0;
        }

        Console.WriteLine($"{_passed} passed, {_failed} FAILED.");
        return 1;
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// Every P/Invoke, prelinked.
    ///
    /// The bug this exists for cost another session in this repository hours:
    /// <c>LibraryImport</c> generates with <c>ExactSpelling</c>, so unlike the old
    /// <c>DllImport</c> with <c>CharSet.Auto</c> it does not add the W to an API
    /// that only has A and W variants. The build is perfectly clean and the first
    /// call throws <c>EntryPointNotFoundException</c>. Prelinking reaches the
    /// generated local functions, so one second of reflection covers the whole
    /// class of mistake.
    /// </summary>
    private static void NativeChecks()
    {
        Section("Every P/Invoke resolves to a real export");

        var type = typeof(WheelClassifier).Assembly.GetType("Islet.Modules.Input.NativeMethods");
        Check("NativeMethods is there", type is not null);
        if (type is null) return;

        var methods = type
            .GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(m => (m.Attributes & MethodAttributes.PinvokeImpl) != 0)
            .ToList();

        Check($"found {methods.Count} imported function(s)", methods.Count >= 10);

        foreach (var method in methods)
        {
            try
            {
                Marshal.Prelink(method);
                _passed++;
                Console.WriteLine($"  ok    {method.Name}");
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine($"  FAIL  {method.Name}: {ex.GetType().Name} {ex.Message}");
            }
        }
    }

    /// <summary>
    /// The raw-input structures have unions and padding in them, and getting one
    /// field offset wrong does not fail — it silently reads the wrong number and
    /// attributes every scroll to a device that does not exist.
    /// </summary>
    private static void StructChecks()
    {
        Section("Interop structures are the size Win32 says they are");

        Eq("RAWINPUTDEVICE is 16 bytes", 16, Marshal.SizeOf<NativeMethods.RawInputDevice>());
        Eq("RAWINPUTDEVICELIST is 16 bytes", 16, Marshal.SizeOf<NativeMethods.RawInputDeviceListEntry>());
        Eq("RAWINPUTHEADER is 24 bytes", 24, Marshal.SizeOf<NativeMethods.RawInputHeader>());
        Eq("RAWMOUSE is 24 bytes", 24, Marshal.SizeOf<NativeMethods.RawMouse>());
        Eq("RAWINPUT (mouse) is 48 bytes", 48, Marshal.SizeOf<NativeMethods.RawInputMouse>());
        Eq("RID_DEVICE_INFO is 32 bytes", 32, Marshal.SizeOf<NativeMethods.RidDeviceInfo>());
        Eq("INPUT is 40 bytes", 40, Marshal.SizeOf<NativeMethods.Input>());
        Eq("MSLLHOOKSTRUCT is 32 bytes", 32, Marshal.SizeOf<NativeMethods.MsllHookStruct>());

        // The union: the mouse arm and the HID arm must sit on the same offsets, or
        // one of the two is misplaced and reads another field's bytes.
        var info = new NativeMethods.RidDeviceInfo { MouseSampleRate = 0x1234 };
        Eq("the HID version number overlays the mouse sample rate", 0x1234u, info.HidVersionNumber);
    }

    // ---- device identity ------------------------------------------------

    /// <summary>
    /// Two HID collections of one physical device have to reduce to the same key,
    /// and two different devices must not. The strings here are the real ones off
    /// this laptop, taken from the probe.
    /// </summary>
    private static void DeviceKeyChecks()
    {
        Section("Reducing a device path to its physical device");

        const string Mouse = @"\\?\HID#ELAN0788&Col01#5&91c5dcf&0&0000#{378de44c-56ef-11d1-bc8c-00a0c91405dd}";
        const string Digitizer = @"\\?\HID#ELAN0788&Col03#5&91c5dcf&0&0002#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        const string Other = @"\\?\HID#ConvertedDevice&Col01#5&39da137&0&0000#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}";

        Eq("the touchpad's mouse collection", "HID#ELAN0788#5&91C5DCF&0", PointingDevices.DeviceKey(Mouse));
        Eq("its digitizer collection reduces the same way",
            PointingDevices.DeviceKey(Mouse), PointingDevices.DeviceKey(Digitizer));

        Check("a different device does not collide",
            PointingDevices.DeviceKey(Other) != PointingDevices.DeviceKey(Mouse));

        Eq("a USB wheel mouse", "HID#VID_046D&PID_C52B&MI_01#7&1234ABCD&0",
            PointingDevices.DeviceKey(
                @"\\?\HID#VID_046D&PID_C52B&MI_01&Col01#7&1234abcd&0&0000#{378de44c-56ef-11d1-bc8c-00a0c91405dd}"));

        Eq("case does not matter",
            PointingDevices.DeviceKey(Mouse), PointingDevices.DeviceKey(Mouse.ToUpperInvariant()));

        Eq("nothing in, nothing out", "", PointingDevices.DeviceKey(null));
        Eq("empty in, nothing out", "", PointingDevices.DeviceKey("   "));
        Eq("a path with no fields survives", "NONSENSE", PointingDevices.DeviceKey("nonsense"));
    }

    /// <summary>
    /// The deciding itself, over device lists this machine cannot produce: a
    /// laptop, a desktop, both at once, and the awkward ones.
    /// </summary>
    private static void DeviceClassifyChecks()
    {
        Section("Deciding which devices are touchpads");

        var touchpadMouse = new PointingDevices.RawDevice(new IntPtr(0x20050), NativeMethods.RimTypeMouse,
            @"\\?\HID#ELAN0788&Col01#5&91c5dcf&0&0000#{378de44c-56ef-11d1-bc8c-00a0c91405dd}", 0, 0);

        var touchpadDigitizer = new PointingDevices.RawDevice(new IntPtr(0x10062), NativeMethods.RimTypeHid,
            @"\\?\HID#ELAN0788&Col03#5&91c5dcf&0&0002#{4d1e55b2-f16f-11cf-88cb-001111000030}",
            NativeMethods.UsagePageDigitizer, NativeMethods.UsageTouchPad);

        var wheelMouse = new PointingDevices.RawDevice(new IntPtr(0x30010), NativeMethods.RimTypeMouse,
            @"\\?\HID#VID_046D&PID_C52B&MI_01&Col01#7&1234abcd&0&0000#{378de44c-56ef-11d1-bc8c-00a0c91405dd}", 0, 0);

        var keyboard = new PointingDevices.RawDevice(new IntPtr(0x10041), NativeMethods.RimTypeKeyboard,
            @"\\?\ACPI#HPQ8001#4&557ef44&0#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}", 0, 0);

        // This laptop, exactly as the probe reported it.
        var laptop = PointingDevices.Classify([touchpadDigitizer, touchpadMouse, keyboard]);
        Eq("one pointing device on the laptop", 1, laptop.Count);
        Eq("and it is the trackpad", PointerKind.Touchpad, laptop[0].Kind);
        Eq("keyboards are not pointing devices", 0, laptop.Count(d => d.Handle == new IntPtr(0x10041)));

        // A desktop: a wheel mouse and no digitizer anywhere.
        var desktop = PointingDevices.Classify([wheelMouse, keyboard]);
        Eq("one pointing device on the desktop", 1, desktop.Count);
        Eq("and it is a wheel", PointerKind.Wheel, desktop[0].Kind);

        // The case the whole module exists for: a mouse plugged into the laptop.
        var both = PointingDevices.Classify([touchpadDigitizer, touchpadMouse, wheelMouse, keyboard]);
        Eq("two pointing devices", 2, both.Count);
        Eq("the trackpad is still the trackpad", PointerKind.Touchpad,
            both.Single(d => d.Handle == new IntPtr(0x20050)).Kind);
        Eq("and the mouse is a mouse", PointerKind.Wheel,
            both.Single(d => d.Handle == new IntPtr(0x30010)).Kind);

        // A digitizer that is a pen, not a touchpad, must not claim the mouse
        // collection on the same device.
        var pen = new PointingDevices.RawDevice(new IntPtr(0x40001), NativeMethods.RimTypeHid,
            @"\\?\HID#VID_056A&PID_0357&Col02#8&abcd1234&0&0001#{4d1e55b2-f16f-11cf-88cb-001111000030}",
            NativeMethods.UsagePageDigitizer, 0x02);

        var penMouse = new PointingDevices.RawDevice(new IntPtr(0x40002), NativeMethods.RimTypeMouse,
            @"\\?\HID#VID_056A&PID_0357&Col01#8&abcd1234&0&0000#{378de44c-56ef-11d1-bc8c-00a0c91405dd}", 0, 0);

        var tablet = PointingDevices.Classify([pen, penMouse]);
        Eq("a pen digitizer does not make a touchpad", PointerKind.Wheel, tablet.Single().Kind);

        // Remote Desktop: a mouse with no path at all.
        var pathless = PointingDevices.Classify(
            [new PointingDevices.RawDevice(new IntPtr(0x50001), NativeMethods.RimTypeMouse, "", 0, 0)]);

        Eq("a mouse with no path is a wheel, not a touchpad", PointerKind.Wheel, pathless.Single().Kind);
        Check("and it says why", pathless.Single().Detail.Contains("no device path", StringComparison.Ordinal));

        Eq("an empty device list is an empty answer", 0, PointingDevices.Classify([]).Count);
    }

    // ---- the classifier -------------------------------------------------

    /// <summary>
    /// Device evidence, in the two orders it can arrive in. Which one a machine
    /// actually does is measured by the probe and recorded in the README; the
    /// classifier has to be right either way, because it is not something the
    /// module gets to choose.
    /// </summary>
    private static void ClassifierDeviceChecks()
    {
        Section("Classifying from the device raw input reported");

        // Raw input first — the happy case, an exact pairing.
        var early = new WheelClassifier();
        early.Observe(PointerKind.Wheel, 120, 1000);
        var verdict = early.Classify(120, 1002);
        Eq("a wheel, matched exactly", PointerKind.Wheel, verdict.Kind);
        Eq("and it says the device matched", WheelVerdictReason.DeviceMatched, verdict.Reason);
        Check("which counts as device evidence", verdict.FromDevice);

        var pad = new WheelClassifier();
        pad.Observe(PointerKind.Touchpad, -40, 5000);
        Eq("a trackpad, matched exactly", PointerKind.Touchpad, pad.Classify(-40, 5003).Kind);

        // Raw input late. The hook decides first with nothing to go on, then the
        // observation lands and every event after it is attributed properly.
        var late = new WheelClassifier();
        var blind = late.Classify(120, 1000);
        Eq("the very first notch has no evidence at all", WheelVerdictReason.NoEvidence, blind.Reason);

        late.Observe(PointerKind.Wheel, 120, 1001);
        var second = late.Classify(120, 1050);
        Eq("the second notch pairs with the first raw event", PointerKind.Wheel, second.Kind);

        // One observation, spent once. Two notches must not both claim it.
        var once = new WheelClassifier();
        once.Observe(PointerKind.Wheel, 120, 2000);
        Eq("the first notch consumes it", WheelVerdictReason.DeviceMatched, once.Classify(120, 2001).Reason);
        Eq("the second falls back to the recent device", WheelVerdictReason.DeviceRecent,
            once.Classify(120, 2002).Reason);

        // A scroll does not change hands between notches, so a recent device
        // speaks for events raw input could not pair.
        var sticky = new WheelClassifier();
        sticky.Observe(PointerKind.Touchpad, -12, 3000);
        var later = sticky.Classify(-36, 3000 + WheelClassifier.StickyWindowMs - 1);
        Eq("inside the sticky window the device still speaks", PointerKind.Touchpad, later.Kind);
        Eq("and says so", WheelVerdictReason.DeviceRecent, later.Reason);

        var stale = new WheelClassifier();
        stale.Observe(PointerKind.Touchpad, -12, 3000);
        var tooLate = stale.Classify(120, 3000 + WheelClassifier.StickyWindowMs + 1);
        Check("past it, the device no longer speaks", tooLate.Reason != WheelVerdictReason.DeviceRecent);

        // The window around an exact match.
        var edge = new WheelClassifier();
        edge.Observe(PointerKind.Wheel, 120, 10_000);
        Eq("at the edge of the match window it still pairs", WheelVerdictReason.DeviceMatched,
            edge.Classify(120, 10_000 + WheelClassifier.MatchWindowMs).Reason);

        var past = new WheelClassifier();
        past.Observe(PointerKind.Wheel, 120, 10_000);
        Check("past it, it does not",
            past.Classify(120, 10_000 + WheelClassifier.MatchWindowMs + 1).Reason
                != WheelVerdictReason.DeviceMatched);

        // Switching devices mid-session: the newer observation wins.
        var swap = new WheelClassifier();
        swap.Observe(PointerKind.Touchpad, -20, 20_000);
        swap.Observe(PointerKind.Wheel, 120, 20_500);
        Eq("the device that scrolled most recently wins", PointerKind.Wheel,
            swap.Classify(240, 20_520).Kind);

        // Counters, which the settings page reports.
        var counted = new WheelClassifier();
        counted.Observe(PointerKind.Wheel, 120, 30_000);
        counted.Classify(120, 30_001);
        counted.Classify(120, 90_000);
        Eq("two events seen", 2L, counted.TotalCount);
        Eq("one of them from a device", 1L, counted.FromDeviceCount);

        counted.Reset();
        Eq("reset clears the count", 0L, counted.TotalCount);
        Eq("and the device count", 0L, counted.FromDeviceCount);
    }

    /// <summary>
    /// The fallback, used only when raw input said nothing at all. Fed recorded
    /// shapes of both devices, which is the only way to exercise it on a machine
    /// that has one of them.
    /// </summary>
    private static void ClassifierShapeChecks()
    {
        Section("Classifying from the shape of the deltas alone");

        // A wheel: whole notches, a human's hand, about ten a second.
        var wheel = new WheelClassifier();
        var wheelVerdict = default(WheelVerdict);
        for (var i = 0; i < 6; i++) wheelVerdict = wheel.Classify(-120, 1000 + (i * 90));

        Eq("six slow notches of 120 are a wheel", PointerKind.Wheel, wheelVerdict.Kind);
        Eq("and it admits it is guessing", WheelVerdictReason.DeltaShape, wheelVerdict.Reason);
        Check("which is not device evidence", !wheelVerdict.FromDevice);

        // A precision touchpad: a dense stream of part-notches.
        var pad = new WheelClassifier();
        int[] stream = [-8, -16, -36, -52, -44, -28, -12];
        var padVerdict = default(WheelVerdict);
        for (var i = 0; i < stream.Length; i++) padVerdict = pad.Classify(stream[i], 2000 + (i * 8));

        Eq("part-notches are a trackpad", PointerKind.Touchpad, padVerdict.Kind);

        // A touchpad whose driver happens to quantise to whole notches is caught
        // by the rate instead: nobody turns a wheel every eight milliseconds.
        var quantised = new WheelClassifier();
        var quantisedVerdict = default(WheelVerdict);
        for (var i = 0; i < 6; i++) quantisedVerdict = quantised.Classify(-120, 3000 + (i * 8));
        Eq("whole notches arriving faster than a detent are a trackpad",
            PointerKind.Touchpad, quantisedVerdict.Kind);

        // One fast flick of a wheel must not be mistaken for a trackpad: the run
        // has to be sustained, not merely contain a fast pair.
        var flick = new WheelClassifier();
        long[] flickTimes = [0, 8, 10, 200, 320, 460];
        var flickVerdict = default(WheelVerdict);
        for (var i = 0; i < flickTimes.Length; i++) flickVerdict = flick.Classify(120, 4000 + flickTimes[i]);
        Eq("a fast flick on a wheel is still a wheel", PointerKind.Wheel, flickVerdict.Kind);

        // Too little to go on.
        var thin = new WheelClassifier();
        Eq("one 120 notch says nothing yet", PointerKind.Unknown, thin.Classify(120, 5000).Kind);
        Eq("and the reason is that there is no evidence",
            WheelVerdictReason.NoEvidence, new WheelClassifier().Classify(120, 5000).Reason);

        // A part-notch is enough on its own, immediately: a wheel cannot make one.
        var single = new WheelClassifier();
        Eq("a single part-notch is a trackpad straight away",
            PointerKind.Touchpad, single.Classify(-17, 6000).Kind);

        // Shape evidence must never beat device evidence.
        var both = new WheelClassifier();
        both.Observe(PointerKind.Wheel, -17, 7000);
        Eq("a device beats the shape of the delta", PointerKind.Wheel, both.Classify(-17, 7001).Kind);
    }

    /// <summary>
    /// What gets inverted, which is settings rather than detection. The guard that
    /// stops an injected event being processed is checked live by the harness,
    /// because there is no way to synthesise input that looks physical.
    /// </summary>
    private static void InvertDecisionChecks()
    {
        Section("Deciding what to invert");

        var classifier = new WheelClassifier();
        using var watcher = new RawInputWatcher(classifier);
        using var inverter = new ScrollInverter(classifier, watcher)
        {
            InvertWheel = true,
            InvertTouchpad = false,
            InvertUnknown = false,
        };

        Check("a wheel is inverted", inverter.ShouldInvert(PointerKind.Wheel));
        Check("a trackpad is left alone", !inverter.ShouldInvert(PointerKind.Touchpad));
        Check("and so is anything unidentified", !inverter.ShouldInvert(PointerKind.Unknown));

        inverter.InvertTouchpad = true;
        Check("unless the trackpad is asked for too", inverter.ShouldInvert(PointerKind.Touchpad));

        inverter.InvertWheel = false;
        Check("the wheel can be left alone on its own", !inverter.ShouldInvert(PointerKind.Wheel));

        inverter.InvertUnknown = true;
        Check("unidentified scrolling can be opted into", inverter.ShouldInvert(PointerKind.Unknown));

        Check("the signature is not zero, which hardware events carry",
            ScrollInverter.Signature != IntPtr.Zero);

        Check("nothing is running until it is started", !inverter.IsRunning);

        // The injector, as far as it can be checked without injecting anything.
        // Nothing here queues an event: a check that put a real wheel event into
        // the machine would scroll whatever somebody happened to be reading.
        var injector = new WheelInjector();
        Eq("a fresh injector has sent nothing", 0L, injector.SentCount);
        Eq("and failed nothing", 0L, injector.FailedCount);
        Eq("and dropped nothing", 0L, injector.DroppedCount);

        injector.Dispose();
        Check("a disposed injector refuses to queue", !injector.Queue(120, false));
        Check("disposing it twice is safe", Safe(injector.Dispose));

        Check("the queue is bounded, so a backlog cannot grow without limit",
            WheelInjector.QueueLimit <= 1024);
    }

    private static bool Safe(Action action)
    {
        try { action(); return true; }
        catch (Exception) { return false; }
    }

    // ---- cleaning mode --------------------------------------------------

    private static void CountdownChecks()
    {
        Section("Counting down");

        var countdown = Countdown.FromSeconds(1000, 30);

        Eq("the deadline is the start plus the duration", 31_000L, countdown.DeadlineMs);
        Eq("30 at the start", 30, countdown.RemainingSeconds(1000));
        Eq("still 30 a millisecond in", 30, countdown.RemainingSeconds(1001));
        Eq("29 once a whole second has gone", 29, countdown.RemainingSeconds(2000));

        // The number that matters: 1 for the whole of the last second, and 0 only
        // once input is actually back. A floor would show 0 for a second while the
        // keyboard was still dead, which is the one lie it must not tell.
        Eq("1 through the whole of the last second", 1, countdown.RemainingSeconds(30_001));
        Eq("still 1 at the last millisecond", 1, countdown.RemainingSeconds(30_999));
        Eq("0 exactly when it is over", 0, countdown.RemainingSeconds(31_000));
        Eq("0 afterwards, never negative", 0, countdown.RemainingSeconds(99_999));

        Eq("no time left afterwards", 0L, countdown.RemainingMs(99_999));
        Check("not over a millisecond early", !countdown.IsOver(30_999));
        Check("over on the deadline", countdown.IsOver(31_000));

        Eq("nothing elapsed at the start", 0.0, countdown.Fraction(1000));
        Eq("half way", 0.5, countdown.Fraction(16_000));
        Eq("all of it at the end", 1.0, countdown.Fraction(31_000));
        Eq("and it never goes past 1", 1.0, countdown.Fraction(500_000));
        Eq("nor below 0 if the clock steps back", 0.0, countdown.Fraction(0));

        Eq("the panel shows a plain number", "30", countdown.Text(1000));
        Eq("and 0 at the end", "0", countdown.Text(31_000));

        // The clamp is what stops a mistyped number locking the machine for an hour.
        Eq("too short is raised to the minimum", Countdown.MinimumSeconds, Countdown.Clamp(0));
        Eq("negative too", Countdown.MinimumSeconds, Countdown.Clamp(-60));
        Eq("too long is cut to the maximum", Countdown.MaximumSeconds, Countdown.Clamp(100_000));
        Eq("a sensible number is left alone", 30, Countdown.Clamp(30));

        // A zero-length countdown must not divide by zero.
        var empty = new Countdown(0, 0);
        Eq("a zero countdown is already over", 1.0, empty.Fraction(0));
        Check("and says so", empty.IsOver(0));
    }

    private static void EscapeChecks()
    {
        Section("Getting out early");

        var escape = new EscapeSequence();
        Check("one press is not enough", !escape.KeyDown(NativeMethods.VkEscape, 0));
        Check("two is not enough", !escape.KeyDown(NativeMethods.VkEscape, 100));
        Check("three does it", escape.KeyDown(NativeMethods.VkEscape, 200));
        Eq("and the count starts again afterwards", 0, escape.Progress);

        // The thing it is actually defending against: a cloth holding keys down.
        // Every neighbour it catches puts the count back to nothing.
        var cloth = new EscapeSequence();
        Check("Esc", !cloth.KeyDown(NativeMethods.VkEscape, 0));
        Check("then a neighbour", !cloth.KeyDown(0x70, 5));              // F1
        Check("Esc again", !cloth.KeyDown(NativeMethods.VkEscape, 10));
        Check("another neighbour", !cloth.KeyDown(0x09, 15));            // Tab
        Check("and Esc a third time does not unlock", !cloth.KeyDown(NativeMethods.VkEscape, 20));
        Eq("one press is all that stands", 1, cloth.Progress);

        // A chord would be satisfied by a mash; this must not be.
        var mash = new EscapeSequence();
        Check("Ctrl down", !mash.KeyDown(NativeMethods.VkControl, 0));
        Check("Alt down", !mash.KeyDown(NativeMethods.VkMenu, 1));
        Check("Shift down", !mash.KeyDown(NativeMethods.VkShift, 2));
        Check("Esc, with all of them held", !mash.KeyDown(NativeMethods.VkEscape, 3));
        Eq("a modifier is as disqualifying as any other key", 1, mash.Progress);

        // Too slow, then quick enough: the stale run restarts from the press that
        // was too late rather than being thrown away, so this works.
        var slow = new EscapeSequence();
        slow.KeyDown(NativeMethods.VkEscape, 0);
        slow.KeyDown(NativeMethods.VkEscape, 100);
        Check("the third press arrives too late", !slow.KeyDown(NativeMethods.VkEscape,
            EscapeSequence.WindowMs + 1));
        Eq("and it counts as a fresh first press", 1, slow.Progress);
        Check("two more in time", !slow.KeyDown(NativeMethods.VkEscape, EscapeSequence.WindowMs + 100));
        Check("unlock", slow.KeyDown(NativeMethods.VkEscape, EscapeSequence.WindowMs + 200));

        Check("at exactly the window it still counts",
            ThreeEscapes(0, 10, EscapeSequence.WindowMs));
        Check("a millisecond past it does not",
            !ThreeEscapes(0, 10, EscapeSequence.WindowMs + 1));

        var reset = new EscapeSequence();
        reset.KeyDown(NativeMethods.VkEscape, 0);
        reset.KeyDown(NativeMethods.VkEscape, 10);
        reset.Reset();
        Check("a reset throws the run away", !reset.KeyDown(NativeMethods.VkEscape, 20));

        Check("the panel's wording comes from the code",
            EscapeSequence.Instruction.Contains(
                EscapeSequence.RequiredPresses.ToString(CultureInfo.InvariantCulture),
                StringComparison.Ordinal));
    }

    private static bool ThreeEscapes(long a, long b, long c)
    {
        var escape = new EscapeSequence();
        escape.KeyDown(NativeMethods.VkEscape, a);
        escape.KeyDown(NativeMethods.VkEscape, b);
        return escape.KeyDown(NativeMethods.VkEscape, c);
    }

    private static void OptionsChecks()
    {
        Section("Settings");

        var fresh = new InputOptions();
        Check("the wheel is inverted once the module is on", fresh.InvertWheel);
        Check("the trackpad is not", !fresh.InvertTouchpad);
        Check("nor is sideways scrolling", !fresh.InvertHorizontal);
        Check("nor anything unidentified", !fresh.InvertUnknown);
        Check("and injected input is never processed by default", !fresh.ProcessInjected);
        Eq("the default lock is half a minute", Countdown.DefaultSeconds, fresh.CleaningSeconds);

        Check("a hook is wanted out of the box", fresh.WantsScrollHook);

        var nothing = new InputOptions { InvertWheel = false };
        Check("but not when nothing is to be inverted", !nothing.WantsScrollHook);

        var padOnly = new InputOptions { InvertWheel = false, InvertTouchpad = true };
        Check("the trackpad alone is enough to want one", padOnly.WantsScrollHook);

        var unknownOnly = new InputOptions { InvertWheel = false, InvertUnknown = true };
        Check("and so is unidentified scrolling", unknownOnly.WantsScrollHook);

        Check("the settings file is under Islet's own folder",
            InputOptions.FilePath.Contains(@"Islet\input-settings.json", StringComparison.OrdinalIgnoreCase));
    }

    // ---- the lock -------------------------------------------------------

    /// <summary>
    /// The one check that installs real hooks.
    ///
    /// A try/finally that has never been made to run is a claim. So this throws on
    /// purpose from inside the locked state, twice — once before the dispatcher
    /// frame is pushed and once from inside a timer tick, which is the harder path
    /// because the exception has to travel out through the dispatcher — and
    /// asserts that input came back both times.
    ///
    /// The hooks are alive for microseconds either way. If the finally did not
    /// work, this is the check that would find out rather than the user.
    /// </summary>
    private static void LockChecks()
    {
        Section("Input comes back even when something throws");

        // Thrown before the frame is pushed.
        using (var early = new InputLock())
        {
            early.AfterInstallForTests = () => throw new InvalidOperationException("deliberate");

            var threw = false;
            try { early.RunMilliseconds(5000); }
            catch (InvalidOperationException) { threw = true; }

            Check("the exception came out rather than being swallowed", threw);
            Check("and input was given back on the way", !early.IsLocked);
        }

        // Thrown from inside the countdown tick, after the frame is pushed. This
        // is the path that matters: the exception has to come out through
        // Dispatcher.PushFrame for the finally to run at all.
        using (var late = new InputLock())
        {
            late.Tick += (_, _) => throw new InvalidOperationException("deliberate, from a tick");

            var threw = false;
            try { late.RunMilliseconds(5000); }
            catch (InvalidOperationException) { threw = true; }

            Check("a throw from a dispatcher tick also comes out", threw);
            Check("and input is back after it", !late.IsLocked);
        }

        // The ordinary way out: the timer runs out. 600 ms rather than the five
        // seconds the module's shortest lock would be — this is somebody's real
        // keyboard, and the proof is the same either way.
        using (var expiring = new InputLock())
        {
            var started = Environment.TickCount64;
            var outcome = expiring.RunMilliseconds(600);
            var took = Environment.TickCount64 - started;

            Eq("a lock that is left alone expires", LockOutcome.Expired, outcome);
            Check("input is back", !expiring.IsLocked);
            Check($"and it took about the right time ({took} ms)", took >= 550 && took <= 2000);
        }

        // The deadline check inside the hooks, which is way out number one: a lock
        // whose timers have all stopped must still let the next event through.
        using (var deadline = new InputLock())
        {
            var outcome = deadline.RunMilliseconds(1);
            Eq("a lock that is already over ends at once", LockOutcome.Expired, outcome);
            Check("and nothing is held", !deadline.IsLocked);
        }

        // Cancelling from outside, which is what the module does when it stops and
        // what the escape sequence does from inside the hook.
        using (var cancelled = new InputLock())
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            _ = dispatcher.BeginInvoke(DispatcherPriority.Background, () => cancelled.Cancel());

            var outcome = cancelled.RunMilliseconds(30_000);
            Eq("a cancelled lock reports it", LockOutcome.Escaped, outcome);
            Check("and input is back", !cancelled.IsLocked);
        }

        // Disposing one that never ran must not throw, and a disposed one must not
        // quietly lock anything.
        var disposed = new InputLock();
        disposed.Dispose();
        Check("disposing an unused lock is safe", !disposed.IsLocked);

        var threwDisposed = false;
        try { disposed.RunMilliseconds(5000); }
        catch (ObjectDisposedException) { threwDisposed = true; }
        Check("and a disposed lock refuses to run", threwDisposed);
    }

    // ---- helpers --------------------------------------------------------

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine(title);
        Console.WriteLine(new string('-', title.Length));
    }

    private static void Check(string what, bool ok)
    {
        if (ok) { _passed++; Console.WriteLine($"  ok    {what}"); }
        else { _failed++; Console.WriteLine($"  FAIL  {what}"); }
    }

    private static void Eq<T>(string what, T expected, T actual)
    {
        if (EqualityComparer<T>.Default.Equals(expected, actual))
        {
            _passed++;
            Console.WriteLine($"  ok    {what}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"  FAIL  {what}: expected {expected}, got {actual}");
        }
    }
}
