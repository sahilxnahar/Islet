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
        ShaperChecks();
        WheelPlanChecks();
        ClickFilterChecks();
        DebounceChecks();
        SuperKeyChecks();
        PointerRestoreChecks();
        ExclusionChecks();
        LeaveAloneChecks();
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
        using var inverter = new MouseFilter(classifier, watcher)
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
            MouseFilter.Signature != IntPtr.Zero);

        Check("nothing is running until it is started", !inverter.IsRunning);

        // The injector, as far as it can be checked without injecting anything.
        // Nothing here queues an event: a check that put a real wheel event into
        // the machine would scroll whatever somebody happened to be reading.
        var injector = new MouseInjector();
        Eq("a fresh injector has sent nothing", 0L, injector.SentCount);
        Eq("and failed nothing", 0L, injector.FailedCount);
        Eq("and dropped nothing", 0L, injector.DroppedCount);
        Eq("and nothing is owing", 0, injector.Outstanding);

        // Fine steps are the setting the live harness caught scrolling thirteen
        // times too far in an application that counts wheel events rather than
        // measuring them. It stays off unless somebody turns it on knowing that.
        Check("a fresh injector pays in whole notches, not fragments", !injector.FineSteps);
        Check("and the option agrees", !new InputOptions().SmoothFineSteps);

        injector.Dispose();
        Check("a disposed injector refuses to queue", !injector.Queue(120, false));
        Check("disposing it twice is safe", Safe(injector.Dispose));

        Check("the queue is bounded, so a backlog cannot grow without limit",
            MouseInjector.QueueLimit <= 1024);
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
            string.Equals(System.IO.Path.GetDirectoryName(InputOptions.FilePath), Islet.Core.Log.Directory, StringComparison.OrdinalIgnoreCase));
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

    // ---- how scrolling feels --------------------------------------------

    /// <summary>
    /// The scroll shaper, which is where linear and smooth scrolling actually
    /// happen. Pure arithmetic with no clock and no hardware, so all of it can be
    /// driven here — which matters, because the one thing a smooth scroller must
    /// never do is deliver a different distance from the one it was given, and
    /// that is invisible by eye.
    /// </summary>
    private static void ShaperChecks()
    {
        Section("Flattening the notch, and the glide");

        // Linear scrolling, at the boundary in both directions. The rule is that
        // it only ever reduces: anything at or under a notch is left exactly alone,
        // because a high-resolution wheel's 40 is a third of a notch rather than an
        // accelerated one, and rounding those up would treble the scroll.
        Eq("one notch is one notch", 120, ScrollShaper.Linear(120));
        Eq("one notch up is still one notch", 120, ScrollShaper.Linear(121));
        Eq("three notches in one event become one", 120, ScrollShaper.Linear(360));
        Eq("and the same downwards", -120, ScrollShaper.Linear(-360));
        Eq("exactly one notch down is untouched", -120, ScrollShaper.Linear(-120));
        Eq("one below the notch is untouched", 119, ScrollShaper.Linear(119));
        Eq("a high-resolution third of a notch is untouched", 40, ScrollShaper.Linear(40));
        Eq("and downwards too", -40, ScrollShaper.Linear(-40));
        Eq("nothing stays nothing", 0, ScrollShaper.Linear(0));

        // The drain. Three rules, and the last two are what stop it running away.
        Eq("nothing owed pays nothing", 0, ScrollShaper.DrainStep(0, 28));
        Check("a step never exceeds what is owed",
            Math.Abs(ScrollShaper.DrainStep(3, 28)) <= 3);
        Eq("a remainder of one is paid in full", 1, ScrollShaper.DrainStep(1, 10));
        Eq("and downwards", -1, ScrollShaper.DrainStep(-1, 10));
        Eq("at 100 per cent the whole thing goes at once", 120, ScrollShaper.DrainStep(120, 100));
        Check("a step always has the sign of what is owed",
            ScrollShaper.DrainStep(-120, 28) < 0 && ScrollShaper.DrainStep(120, 28) > 0);

        // The property the whole design rests on: the total delivered is exactly
        // the total received. A glide that loses two units a notch would drift a
        // page out of place over an afternoon and nobody would ever work out why.
        foreach (var percent in new[] { 10, 28, 50, 99, 100 })
        {
            foreach (var start in new[] { 120, 360, -120, -40, 7, 1 })
            {
                var left = start;
                var paid = 0;
                var ticks = 0;

                while (left != 0 && ticks < 10_000)
                {
                    var step = ScrollShaper.DrainStep(left, percent);
                    paid += step;
                    left -= step;
                    ticks++;
                }

                Eq($"{start} at {percent}% drains to exactly {start}", start, paid);
                Check($"{start} at {percent}% finishes at all", left == 0);
                Eq($"and the tick count agrees ({ticks})", ticks,
                    ScrollShaper.TicksToDrain(start, percent));
            }
        }

        Check("a notch at the shipped settings glides for under a third of a second",
            ScrollShaper.TicksToDrain(120, ScrollShaper.DefaultDrainPercent) *
            ScrollShaper.DefaultTickMs < 300);

        // Accumulating. A scroll the other way ends the glide rather than being
        // subtracted from it: somebody who flicks up and then down wants the page
        // to go down now, not to finish going up first.
        Eq("two scrolls the same way add", 240, ScrollShaper.Accumulate(120, 120));
        Eq("a scroll the other way replaces", -120, ScrollShaper.Accumulate(240, -120));
        Eq("and the same in reverse", 120, ScrollShaper.Accumulate(-240, 120));
        Eq("nothing added to nothing", 0, ScrollShaper.Accumulate(0, 0));
        Eq("a scroll onto an empty glide is the glide", 120, ScrollShaper.Accumulate(0, 120));
        Check("an absurd backlog saturates rather than wrapping round",
            ScrollShaper.Accumulate(int.MaxValue / 2, 120) > 0);

        // Whole notches, which is what smoothing actually ships as. The harness
        // measured a WPF ScrollViewer moving 624 pixels where one notch moves 48,
        // because it counts wheel events and never reads their delta: thirteen
        // fragments of a notch scrolled thirteen notches. Paying in whole notches
        // means every application sees the number of events it would have seen.
        Eq("nothing owing pays nothing", 0, ScrollShaper.NotchStep(0));
        Eq("one notch goes out whole", 120, ScrollShaper.NotchStep(120));
        Eq("and one notch is all a burst pays at a time", 120, ScrollShaper.NotchStep(360));
        Eq("the same downwards", -120, ScrollShaper.NotchStep(-360));
        Eq("a part-notch goes out as itself, not split further",
            40, ScrollShaper.NotchStep(40));
        Eq("and a part-notch downwards", -40, ScrollShaper.NotchStep(-40));

        // The step never exceeds what is owed, in either direction: a glide that
        // paid more than it was given would scroll past where the hand stopped.
        foreach (var start in new[] { 1, 40, 119, 120, 121, 240, 360, 1200, 12_000 })
        {
            foreach (var sign in new[] { 1, -1 })
            {
                var pending = start * sign;
                var paid = 0;
                var steps = 0;
                var wellBehaved = true;

                while (pending != 0 && steps < 1000)
                {
                    var step = ScrollShaper.NotchStep(pending);

                    wellBehaved &= Math.Sign(step) == Math.Sign(pending);
                    wellBehaved &= Math.Abs(step) <= Math.Abs(pending);
                    wellBehaved &= Math.Abs(step) <= ScrollShaper.WheelNotch;

                    paid += step;
                    pending -= step;
                    steps++;
                }

                Check($"every step of {start * sign} is a notch or less, the way it "
                      + "was asked, and never more than is owing", wellBehaved);
                Eq($"{start * sign} is delivered exactly", start * sign, paid);
                Check($"{start * sign} finishes at all", pending == 0);

                var expected = (start + ScrollShaper.WheelNotch - 1) / ScrollShaper.WheelNotch;
                Eq($"in as many events as whole notches ({steps})", expected, steps);
            }
        }

        // A backlog that would overflow on Math.Abs(int.MinValue) instead of
        // being measured. Someone leaning on a wheel does not get a crash.
        Eq("the largest possible backlog still pays a notch",
            -120, ScrollShaper.NotchStep(int.MinValue));
        Eq("and the largest upward one", 120, ScrollShaper.NotchStep(int.MaxValue));

        // The clamps, which are what a hand-edited settings file runs into.
        Eq("a tick of nought is raised", ScrollShaper.MinTickMs, ScrollShaper.ClampTick(0));
        Eq("a tick of a second is cut", ScrollShaper.MaxTickMs, ScrollShaper.ClampTick(1000));
        Eq("a drain of nought is raised", ScrollShaper.MinDrainPercent, ScrollShaper.ClampDrain(0));
        Eq("a drain over 100 is cut", ScrollShaper.MaxDrainPercent, ScrollShaper.ClampDrain(400));
    }

    /// <summary>
    /// The decision the mouse hook makes about one wheel event, asked directly.
    ///
    /// The check that matters is the first one and it is repeated for every
    /// combination: <b>a feature that is switched off changes nothing</b>. Not
    /// "changes it back", not "changes it by zero" — the hook returns the event to
    /// Windows without having touched it, which is the only behaviour that is
    /// indistinguishable from the module not being installed.
    /// </summary>
    private static void WheelPlanChecks()
    {
        Section("A switched-off feature passes events through untouched");

        var classifier = new WheelClassifier();
        using var watcher = new RawInputWatcher(classifier);
        using var filter = new MouseFilter(classifier, watcher)
        {
            InvertWheel = false,
            InvertTouchpad = false,
            InvertUnknown = false,
            InvertHorizontal = false,
            LinearScroll = false,
            SmoothScroll = false,
            SmoothTouchpad = false,
        };

        foreach (var kind in new[] { PointerKind.Wheel, PointerKind.Touchpad, PointerKind.Unknown })
        {
            foreach (var delta in new[] { 120, -120, 360, 40, -7 })
            {
                var plan = filter.PlanWheel(delta, horizontal: false, kind, excluded: false);
                Check($"everything off: {kind} {delta} is untouched", !plan.Swallow);
                Eq("and the plan is the empty one", WheelPlan.Untouched, plan);
            }
        }

        Check("sideways is untouched as well",
            !filter.PlanWheel(120, horizontal: true, PointerKind.Wheel, false).Swallow);

        // Inversion on its own.
        filter.InvertWheel = true;
        var inverted = filter.PlanWheel(120, false, PointerKind.Wheel, false);
        Check("the wheel is now swallowed", inverted.Swallow);
        Eq("and comes back the other way", -120, inverted.Delta);
        Check("as an inversion", inverted.Inverted);
        Check("and not as a glide", !inverted.Glide);

        Check("the trackpad is still untouched",
            !filter.PlanWheel(120, false, PointerKind.Touchpad, false).Swallow);
        Check("and so is an unidentified scroll",
            !filter.PlanWheel(120, false, PointerKind.Unknown, false).Swallow);

        // Sideways is only ever touched when it has been asked for.
        Check("sideways stays untouched until it is asked for",
            !filter.PlanWheel(120, true, PointerKind.Wheel, false).Swallow);
        filter.InvertHorizontal = true;
        Eq("and then it inverts", -120, filter.PlanWheel(120, true, PointerKind.Wheel, false).Delta);
        filter.InvertHorizontal = false;

        // ---- the wheel turned sideways by a held key ----------------------
        Section("Holding a key to scroll sideways");

        // Everything off to start with, or the inversion that is on by default
        // would swallow these scrolls and the sideways checks would prove nothing.
        using var side = new MouseFilter(classifier, watcher)
        {
            InvertWheel = false, InvertTouchpad = false, InvertUnknown = false,
            LinearScroll = false, SmoothScroll = false,
        };
        Check("off, a vertical scroll is untouched even with the key down",
            !side.PlanWheel(120, false, PointerKind.Wheel, false, sideways: true).Swallow);
        Check("and the hook is not wanted for it", !side.WantsHook);

        side.SidewaysScroll = true;
        Check("on, the hook is wanted", side.WantsHook);
        Check("but nothing happens while the key is up",
            !side.PlanWheel(120, false, PointerKind.Wheel, false, sideways: false).Swallow);

        var across = side.PlanWheel(120, false, PointerKind.Wheel, false, sideways: true);
        Check("with the key down it is swallowed", across.Swallow);
        Check("and goes out sideways", across.AsHorizontal);
        // Up is left and down is right, which is what Shift and the wheel already
        // do everywhere they are implemented. Getting this backwards is the whole
        // risk of the feature, so both directions are pinned.
        Eq("scrolling up goes left", -120, across.Delta);
        Eq("scrolling down goes right", 120,
            side.PlanWheel(-120, false, PointerKind.Wheel, false, sideways: true).Delta);

        // An event Windows already called horizontal must not be turned again.
        Check("a real sideways scroll is left alone",
            !side.PlanWheel(120, horizontal: true, PointerKind.Wheel, false, sideways: true).Swallow);

        // The axis has changed, so the original must never also go through, even
        // when the number that comes back happens to equal the one that went in.
        side.InvertHorizontal = true;
        var swapped = side.PlanWheel(120, false, PointerKind.Wheel, false, sideways: true);
        Eq("the sideways inversion setting swaps it", 120, swapped.Delta);
        Check("and it is still swallowed, unchanged number or not", swapped.Swallow);
        Check("and still sideways", swapped.AsHorizontal);
        side.InvertHorizontal = false;

        // The vertical inversion setting governs vertical scrolling, and this is
        // no longer one. If it leaked in, natural scrolling would silently reverse
        // the sideways direction as well.
        side.InvertWheel = true;
        Eq("reversing the wheel does not reverse sideways", -120,
            side.PlanWheel(120, false, PointerKind.Wheel, false, sideways: true).Delta);
        side.InvertWheel = false;

        // A trackpad's two-finger drag arrives as the same message. Turning that
        // sideways on a held key is as reasonable as doing it to a wheel.
        Check("a trackpad gesture turns too",
            side.PlanWheel(120, false, PointerKind.Touchpad, false, sideways: true).AsHorizontal);

        Check("a zero delta is still nothing",
            !side.PlanWheel(0, false, PointerKind.Wheel, false, sideways: true).Swallow);

        // Flattening on its own, with inversion off, so the two cannot hide each
        // other's work.
        filter.InvertWheel = false;
        filter.LinearScroll = true;

        var flat = filter.PlanWheel(360, false, PointerKind.Wheel, false);
        Check("an accelerated notch is swallowed", flat.Swallow);
        Eq("and cut back to one notch", 120, flat.Delta);
        Check("and recorded as flattened", flat.Flattened);
        Check("but not as an inversion", !flat.Inverted);

        Check("a single notch needs no flattening and is untouched",
            !filter.PlanWheel(120, false, PointerKind.Wheel, false).Swallow);
        Check("a trackpad is never flattened",
            !filter.PlanWheel(360, false, PointerKind.Touchpad, false).Swallow);

        // Smoothing.
        filter.LinearScroll = false;
        filter.SmoothScroll = true;

        var glided = filter.PlanWheel(120, false, PointerKind.Wheel, false);
        Check("a wheel notch becomes a glide", glided.Swallow && glided.Glide);
        Eq("of the same size", 120, glided.Delta);

        Check("the trackpad is not smoothed until it is asked for",
            !filter.PlanWheel(120, false, PointerKind.Touchpad, false).Swallow);
        filter.SmoothTouchpad = true;
        Check("and then it is",
            filter.PlanWheel(120, false, PointerKind.Touchpad, false).Glide);

        Check("a program that smooths its own scrolling is left alone",
            !filter.PlanWheel(120, false, PointerKind.Wheel, excluded: true).Swallow);

        // Everything at once: inverted, flattened and glided, in that order.
        filter.InvertWheel = true;
        filter.LinearScroll = true;
        var all = filter.PlanWheel(360, false, PointerKind.Wheel, false);
        Check("all three together swallow", all.Swallow);
        Eq("the direction is reversed and then flattened", -120, all.Delta);
        Check("and it goes out as a glide", all.Glide);

        Eq("a delta of nothing is always untouched", WheelPlan.Untouched,
            filter.PlanWheel(0, false, PointerKind.Wheel, false));

        // The side-button decoder, which reads which button out of the same field
        // a wheel keeps its delta in.
        var data = new NativeMethods.MsllHookStruct { mouseData = (uint)NativeMethods.Xbutton2 << 16 };
        Check("X2 is decoded from the high word",
            MouseFilter.Decode(NativeMethods.WmXbuttondown, ref data, out var button, out var down)
            && button == MouseButton.X2 && down);

        data.mouseData = (uint)NativeMethods.Xbutton1 << 16;
        Check("and X1",
            MouseFilter.Decode(NativeMethods.WmXbuttonup, ref data, out button, out down)
            && button == MouseButton.X1 && !down);

        Check("a move is not a button",
            !MouseFilter.Decode(NativeMethods.WmMousemove, ref data, out _, out _));
    }

    // ---- the two filters that can make a machine feel broken -------------

    /// <summary>
    /// The extra-click filter, at the boundary.
    ///
    /// The exact comparison is the whole feature: strictly inside the window is a
    /// bounce, exactly at it is a click. A filter that is one millisecond too
    /// eager eats a real double-click; one that is a millisecond too slow lets the
    /// fault through. Both failures look like a broken mouse.
    /// </summary>
    private static void ClickFilterChecks()
    {
        Section("Ignoring the extra click of a worn switch");

        var filter = new ClickFilter { ThresholdMs = 25 };

        Check("the first press goes through", filter.Allow(MouseButton.Left, true, 1000));
        Check("and its release", filter.Allow(MouseButton.Left, false, 1050));

        // One millisecond inside the window: a bounce.
        Check("a press 24 ms later is a bounce", !filter.Allow(MouseButton.Left, true, 1074));
        Check("and its release goes with it", !filter.Allow(MouseButton.Left, false, 1076));
        Eq("one click ignored", 1L, filter.SuppressedCount);

        // Exactly at the window: a click. This is the boundary, and it is the
        // difference between a filter and a fault.
        Check("a press exactly 25 ms after the release is a click",
            filter.Allow(MouseButton.Left, true, 1075));
        Check("and its release", filter.Allow(MouseButton.Left, false, 1150));
        Eq("still one ignored", 1L, filter.SuppressedCount);

        Check("a press a whole second later is obviously a click",
            filter.Allow(MouseButton.Left, true, 2150));
        Check("released", filter.Allow(MouseButton.Left, false, 2200));

        // Buttons do not interfere with one another.
        var apart = new ClickFilter { ThresholdMs = 25 };
        Check("left down", apart.Allow(MouseButton.Left, true, 0));
        Check("left up", apart.Allow(MouseButton.Left, false, 10));
        Check("right down one millisecond later is still a click",
            apart.Allow(MouseButton.Right, true, 11));
        Eq("nothing ignored", 0L, apart.SuppressedCount);

        // A release with no press must never reach Windows, or an application is
        // left holding a button nobody pressed.
        var stuck = new ClickFilter { ThresholdMs = 25 };
        stuck.Allow(MouseButton.Middle, true, 0);
        stuck.Allow(MouseButton.Middle, false, 5);
        Check("the bounce press is dropped", !stuck.Allow(MouseButton.Middle, true, 7));
        Check("so its release is dropped too", !stuck.Allow(MouseButton.Middle, false, 9));
        Check("and the next real press is not", stuck.Allow(MouseButton.Middle, true, 200));

        // A bounce does not restart the window, because a bounce is not a release.
        var train = new ClickFilter { ThresholdMs = 25 };
        train.Allow(MouseButton.Left, true, 0);
        train.Allow(MouseButton.Left, false, 100);
        Check("bounce one", !train.Allow(MouseButton.Left, true, 105));
        Check("its release", !train.Allow(MouseButton.Left, false, 107));
        Check("bounce two, still measured from the real release",
            !train.Allow(MouseButton.Left, true, 120));
        Check("and its release", !train.Allow(MouseButton.Left, false, 122));
        Check("and a press past the window from that same real release is a click",
            train.Allow(MouseButton.Left, true, 126));

        // The clamp, which is what stands between a mistyped number and a mouse
        // that appears to have stopped working.
        var clamped = new ClickFilter { ThresholdMs = 100_000 };
        Eq("an absurd threshold is cut to the maximum", ClickFilter.MaxThresholdMs, clamped.ThresholdMs);
        clamped.ThresholdMs = -5;
        Eq("and a negative one raised to the minimum", ClickFilter.MinThresholdMs, clamped.ThresholdMs);

        Check("the maximum is below a deliberate double-click", ClickFilter.MaxThresholdMs < 500);

        clamped.Reset();
        Eq("reset clears the count", 0L, clamped.SuppressedCount);
    }

    /// <summary>
    /// The keyboard debounce. Same boundary rule as the click filter, plus the two
    /// things a keyboard has that a mouse does not: auto-repeat, which must
    /// survive, and a key that is judged only against itself, so that typing
    /// quickly is never mistaken for a fault.
    /// </summary>
    private static void DebounceChecks()
    {
        Section("Ignoring the repeated press of a failing key");

        const int a = 0x41;
        const int b = 0x42;

        var debounce = new KeyDebounce { ThresholdMs = 20 };

        Check("the first press goes through", debounce.Allow(a, true, 1000));
        Check("and its release", debounce.Allow(a, false, 1080));

        Check("a press 19 ms later is a bounce", !debounce.Allow(a, true, 1099));
        Check("and its release goes with it", !debounce.Allow(a, false, 1101));
        Eq("one keystroke ignored", 1L, debounce.SuppressedCount);
        Eq("and it says which key", a, debounce.LastSuppressedKey);

        Check("a press exactly 20 ms after the release is real",
            debounce.Allow(a, true, 1100));
        Check("released", debounce.Allow(a, false, 1200));
        Eq("still one ignored", 1L, debounce.SuppressedCount);

        // Auto-repeat: presses with no release between them. Dropping these would
        // break holding Backspace, which is the commonest reason anybody holds a
        // key down at all.
        var held = new KeyDebounce { ThresholdMs = 50 };
        Check("the key goes down", held.Allow(NativeMethods.VkBack, true, 0));
        Check("repeat at 500 ms", held.Allow(NativeMethods.VkBack, true, 500));
        Check("repeat at 531 ms", held.Allow(NativeMethods.VkBack, true, 531));
        Check("repeat at 562 ms, well inside the window", held.Allow(NativeMethods.VkBack, true, 562));
        Check("repeat one millisecond apart is still a repeat",
            held.Allow(NativeMethods.VkBack, true, 563));
        Eq("nothing ignored", 0L, held.SuppressedCount);
        Check("and the release goes through", held.Allow(NativeMethods.VkBack, false, 900));

        // Rolled keys: "th" typed fast is two keys, not one bouncing.
        var rolled = new KeyDebounce { ThresholdMs = 50 };
        Check("A down", rolled.Allow(a, true, 0));
        Check("A up", rolled.Allow(a, false, 10));
        Check("B down one millisecond later", rolled.Allow(b, true, 11));
        Check("B up", rolled.Allow(b, false, 20));
        Eq("nothing ignored", 0L, rolled.SuppressedCount);

        // A virtual key outside the table is not something this can reason about,
        // and anything it cannot reason about it lets through.
        Check("an impossible virtual key is passed", rolled.Allow(9999, true, 0));
        Check("and a negative one", rolled.Allow(-1, true, 0));

        var clamped = new KeyDebounce { ThresholdMs = 100_000 };
        Eq("an absurd threshold is cut", KeyDebounce.MaxThresholdMs, clamped.ThresholdMs);
        clamped.ThresholdMs = 0;
        Eq("and nought is raised", KeyDebounce.MinThresholdMs, clamped.ThresholdMs);
        Check("the maximum is below a fast typist's gap", KeyDebounce.MaxThresholdMs <= 100);

        clamped.Reset();
        Eq("reset clears the count", 0L, clamped.SuppressedCount);
    }

    // ---- the super key ---------------------------------------------------

    /// <summary>
    /// Every path through the Windows-key state machine, to the millisecond.
    ///
    /// The one that matters is the combination: Win+E has to come out as Win+E,
    /// in that order, every time. The rest of this is proving that the three ways
    /// a held press can end all give the shell exactly what it would have had.
    /// </summary>
    private static void SuperKeyChecks()
    {
        Section("The Windows key on its own, without breaking Win+anything");

        const int e = 0x45;
        var watcher = new SuperKeyWatcher { TapMs = 400 };

        // 1. The lone tap. Nothing but this class ever sees the press.
        Eq("the press is held back", SuperKeyOutcome.Swallow,
            watcher.KeyDown(NativeMethods.VkLwin, 1000));
        Check("and it says it is holding one", watcher.IsHolding);
        Eq("a quick release fires Islet's action", SuperKeyOutcome.Fire,
            watcher.KeyUp(NativeMethods.VkLwin, 1200));
        Eq("one tap counted", 1L, watcher.FiredCount);
        Check("and nothing is held any more", !watcher.IsHolding);

        // 2. The combination. This is the path Win+E takes, and the order it
        //    comes back out in is the whole feature.
        Eq("Windows down is held back again", SuperKeyOutcome.Swallow,
            watcher.KeyDown(NativeMethods.VkLwin, 2000));
        Eq("E arriving sends both, in order", SuperKeyOutcome.ReplayWithSuper,
            watcher.KeyDown(e, 2050));
        Eq("the key to replay is the one that was held", (ushort)NativeMethods.VkLwin,
            watcher.HeldKey);
        Eq("E's release passes untouched", SuperKeyOutcome.Pass, watcher.KeyUp(e, 2100));
        Eq("and so does the Windows key's", SuperKeyOutcome.Pass,
            watcher.KeyUp(NativeMethods.VkLwin, 2150));
        Eq("no further taps fired", 1L, watcher.FiredCount);

        // 3. The escape hatch: held too long to be a tap, so Windows gets it.
        Eq("held", SuperKeyOutcome.Swallow, watcher.KeyDown(NativeMethods.VkLwin, 3000));
        Eq("a release past the tap window hands it over", SuperKeyOutcome.HandOverTap,
            watcher.KeyUp(NativeMethods.VkLwin, 3401));
        Eq("still one tap", 1L, watcher.FiredCount);

        // The boundary itself.
        var edge = new SuperKeyWatcher { TapMs = 400 };
        edge.KeyDown(NativeMethods.VkLwin, 0);
        Eq("exactly at the window it is still a tap", SuperKeyOutcome.Fire,
            edge.KeyUp(NativeMethods.VkLwin, 400));

        var over = new SuperKeyWatcher { TapMs = 400 };
        over.KeyDown(NativeMethods.VkLwin, 0);
        Eq("one millisecond past it is not", SuperKeyOutcome.HandOverTap,
            over.KeyUp(NativeMethods.VkLwin, 401));

        // The right-hand Windows key behaves identically and replays as itself.
        var right = new SuperKeyWatcher();
        right.KeyDown(NativeMethods.VkRwin, 0);
        Eq("the right key is the one replayed", (ushort)NativeMethods.VkRwin, right.HeldKey);
        Eq("and it taps", SuperKeyOutcome.Fire, right.KeyUp(NativeMethods.VkRwin, 100));

        // A key released during the hold was pressed before it — somebody holding
        // Shift — and must not be mistaken for half of a combination.
        var shifted = new SuperKeyWatcher();
        shifted.KeyDown(NativeMethods.VkLwin, 0);
        Eq("a stray release passes", SuperKeyOutcome.Pass, shifted.KeyUp(NativeMethods.VkShift, 10));
        Check("and the hold stands", shifted.IsHolding);
        Eq("so the tap still fires", SuperKeyOutcome.Fire, shifted.KeyUp(NativeMethods.VkLwin, 50));

        // A click during the hold: Win and a click is a real combination, so the
        // press goes back rather than being held through it.
        var clicked = new SuperKeyWatcher();
        clicked.KeyDown(NativeMethods.VkLwin, 0);
        Eq("a click hands the press back", SuperKeyOutcome.HandOverAndPass, clicked.MouseDown());
        Check("nothing is held any more", !clicked.IsHolding);
        Eq("and the release passes", SuperKeyOutcome.Pass, clicked.KeyUp(NativeMethods.VkLwin, 100));
        Eq("no tap fired", 0L, clicked.FiredCount);

        // A click with nothing held is nothing to do with this at all.
        Eq("a click on its own is ignored", SuperKeyOutcome.Pass, new SuperKeyWatcher().MouseDown());

        // Ordinary typing, with no Windows key anywhere near it, must pass through
        // this class without it having an opinion.
        var typing = new SuperKeyWatcher();
        Eq("a letter passes", SuperKeyOutcome.Pass, typing.KeyDown(e, 0));
        Eq("and its release", SuperKeyOutcome.Pass, typing.KeyUp(e, 50));
        Eq("nothing fired", 0L, typing.FiredCount);
        Eq("nothing handed over", 0L, typing.HandedOverCount);

        // Coming out: the hold is forgotten rather than handed back, because there
        // is no longer a hook to hand it back through.
        var stopping = new SuperKeyWatcher();
        stopping.KeyDown(NativeMethods.VkLwin, 0);
        stopping.Reset();
        Check("a reset forgets the hold", !stopping.IsHolding);
        Eq("and a release afterwards does nothing", SuperKeyOutcome.Pass,
            stopping.KeyUp(NativeMethods.VkLwin, 100));

        var clampedTap = new SuperKeyWatcher { TapMs = 10_000 };
        Eq("an absurd tap window is cut", SuperKeyWatcher.MaxTapMs, clampedTap.TapMs);
        clampedTap.TapMs = 0;
        Eq("and nought is raised", SuperKeyWatcher.MinTapMs, clampedTap.TapMs);

        Check("both Windows keys are recognised",
            SuperKeyWatcher.IsSuperKey(NativeMethods.VkLwin) &&
            SuperKeyWatcher.IsSuperKey(NativeMethods.VkRwin));
        Check("and nothing else is", !SuperKeyWatcher.IsSuperKey(NativeMethods.VkControl));

        // What a side button or a tap would send. Nothing is queued: an action with
        // no shortcut has no chord, which is the case the page has to report.
        using var keys = new KeyInjector();
        Check("an unbound target sends nothing", !ShortcutTargets.Run(keys, ShortcutTargets.None));
        Check("and neither does one nobody has given a shortcut",
            !ShortcutTargets.Run(keys, "no.such.action"));
        Eq("so nothing went out", 0L, keys.SentCount);
        Eq("an unknown id has no key", default, ShortcutTargets.KeyFor("no.such.action"));
        Eq("nothing is described plainly", "Nothing", ShortcutTargets.Describe(null));

        Check("the Windows keys are extended, which Windows insists on",
            KeyInjector.IsExtended(NativeMethods.VkLwin) &&
            KeyInjector.IsExtended(NativeMethods.VkRwin));
        Check("and an ordinary letter is not", !KeyInjector.IsExtended(0x41));
    }

    // ---- what the module changes on the machine --------------------------

    /// <summary>
    /// That stopping the module puts back every system setting it changed.
    ///
    /// <para>This one really does change the machine, for a few milliseconds, and
    /// it is the only check here that does. There is no honest alternative: the
    /// claim being made is that <c>Stop</c> restores acceleration and focus
    /// tracking, and a restore that has never been made to run is a claim rather
    /// than a fact. The whole thing is inside a try/finally that restores again,
    /// so even a failure part way through leaves the machine as it was found.
    /// </para>
    /// </summary>
    private static void PointerRestoreChecks()
    {
        Section("Stopping puts back every system setting that was changed");

        var before = PointerSystemSettings.ReadLive();
        if (!before.Captured)
        {
            Check("SPI_GETMOUSE is readable on this machine", false);
            return;
        }

        var settings = new PointerSystemSettings();

        try
        {
            var snapshot = settings.Capture();
            Check("the machine was read before anything was written", snapshot.Captured);
            Eq("and it agrees with a live read", before, snapshot);
            Check("nothing has been changed yet", !settings.HasChanges);

            Check("acceleration can be switched off", settings.SetAcceleration(false));
            var accelerationOff = PointerSystemSettings.ReadLive();
            Eq("and the machine says so", 0, accelerationOff.Acceleration);
            Check("the module knows it owes something back", settings.HasChanges);

            Check("focus tracking can be switched on",
                settings.SetFocusFollowsMouse(true, 250, raise: false));

            var tracking = PointerSystemSettings.ReadLive();
            Check("and the machine says so", tracking.WindowTracking != 0);
            Eq("with the delay that was asked for", 250, tracking.TrackTimeoutMs);
            Eq("and without raising", 0, tracking.TrackZOrder);

            Check("raising can be asked for separately",
                settings.SetFocusFollowsMouse(true, 250, raise: true));
            Check("and lands", PointerSystemSettings.ReadLive().TrackZOrder != 0);

            // The point of the whole section.
            settings.Restore();

            var after = PointerSystemSettings.ReadLive();
            Eq("acceleration is back", before.Acceleration, after.Acceleration);
            Eq("and both thresholds", before.Threshold1, after.Threshold1);
            Eq("and the second", before.Threshold2, after.Threshold2);
            Eq("focus tracking is back", before.WindowTracking, after.WindowTracking);
            Eq("its delay is back", before.TrackTimeoutMs, after.TrackTimeoutMs);
            Eq("and its raising", before.TrackZOrder, after.TrackZOrder);
            Eq("everything, in one comparison", before, after);
            Check("and nothing is owed any more", !settings.HasChanges);

            Check("restoring twice is harmless", Safe(settings.Restore));

            // A snapshot left in the settings file by a run that crashed.
            var orphan = new PointerSystemSettings();
            orphan.AdoptSnapshot(before);
            Check("an orphaned snapshot is taken up", orphan.HasChanges);
            Check("and restoring it is safe", Safe(orphan.Restore));
            Eq("leaving the machine where it started", before, PointerSystemSettings.ReadLive());

            var late = new PointerSystemSettings();
            late.Capture();
            late.AdoptSnapshot(new PointerSnapshot(true, 9, 9, 9, 1, 1, 9));
            Eq("a snapshot of this run is not overwritten by an older one",
                before.Acceleration, late.Original.Acceleration);

            Eq("a delay below nought is raised", PointerSystemSettings.MinTrackingDelayMs,
                PointerSystemSettings.ClampDelay(-1));
            Eq("and an absurd one cut", PointerSystemSettings.MaxTrackingDelayMs,
                PointerSystemSettings.ClampDelay(60_000));
        }
        finally
        {
            // Unconditional, and the reason this check is safe to run at all.
            settings.Restore();

            var restorer = new PointerSystemSettings();
            restorer.AdoptSnapshot(before);
            restorer.Restore();
        }

        Eq("and the machine is as it was found", before, PointerSystemSettings.ReadLive());
    }

    /// <summary>The list of programs whose scrolling is left alone.</summary>
    private static void ExclusionChecks()
    {
        Section("Leaving alone the programs that smooth their own scrolling");

        var parsed = ScrollExclusions.Parse("chrome\r\nmsedge.exe\n  firefox  \n\n;excel");
        Check("a plain name", parsed.Contains("chrome"));
        Check("a name with .exe on it", parsed.Contains("msedge"));
        Check("a name with spaces round it", parsed.Contains("firefox"));
        Check("a name after a stray separator", parsed.Contains("excel"));
        Eq("and nothing else", 4, parsed.Count);
        Check("case does not matter", parsed.Contains("CHROME"));

        Eq("an empty list is empty", 0, ScrollExclusions.Parse("").Count);
        Eq("and so is a null one", 0, ScrollExclusions.Parse(null).Count);

        var list = new ScrollExclusions();
        Check("browsers are excluded out of the box", list.Count >= 6);
        Check("Chrome among them", list.Text.Contains("chrome", StringComparison.Ordinal));

        list.Text = "";
        Eq("and the list can be emptied", 0, list.Count);
        Check("an empty list excludes nothing", !list.IsExcluded(default));

        list.Text = "chrome";
        list.ClearCache();
        Eq("and set again", 1, list.Count);

        // This process, looked up through the real Win32 path. Not asserted to be
        // any particular name — the checks run under whatever the runner is called —
        // only that the lookup works at all and agrees with itself.
        var self = new ScrollExclusions();
        var cursor = new NativeMethods.Point { X = 0, Y = 0 };
        var first = self.ProgramAt(cursor);
        var second = self.ProgramAt(cursor);
        Eq("the same point gives the same program twice", first, second);
    }

    /// <summary>Programs in which none of the mouse features happen.</summary>
    private static void LeaveAloneChecks()
    {
        Section("Programs to leave alone");

        var under = "game";
        using var watcher = new RawInputWatcher(new WheelClassifier());
        using var filter = new MouseFilter(new WheelClassifier(), watcher)
        {
            InvertWheel = true,
            InvertUnknown = true,
            FilterExtraClicks = true,
        };
        filter.Clicks.ThresholdMs = ClickFilter.MaxThresholdMs;
        filter.LeaveAlone.Pretend = _ => under;

        var notch = new NativeMethods.MsllHookStruct { mouseData = 120 << 16 };
        var click = new NativeMethods.MsllHookStruct();

        bool Down() => filter.Button(NativeMethods.WmLbuttondown, ref click);
        bool Up() => filter.Button(NativeMethods.WmLbuttonup, ref click);

        Eq("nobody is left alone out of the box", 0, filter.LeaveAlone.Count);
        Eq("and nobody is in the settings either", "", new InputOptions().LeaveAlone);

        filter.LeaveAlone.Text = "Game.exe";
        Check("a wheel over a listed program goes straight through",
            !filter.Wheel(NativeMethods.WmMousewheel, ref notch));
        Eq("and is counted", 1L, filter.LeftAloneCount);

        // Two presses a moment apart, which is exactly what the click filter eats.
        Check("a press there is let through", !Down());
        Check("and its release", !Up());
        Check("a second one straight after is let through as well", !Down());
        Check("and its release", !Up());
        Eq("so nothing was filtered", 0L, filter.Clicks.SuppressedCount);

        under = "notes";
        Check("the same bounce anywhere else is still dropped", Down());
        Check("with its release", Up());
        Eq("and counted once", 1L, filter.Clicks.SuppressedCount);

        // A drag that crosses from one to the other, both ways.
        Thread.Sleep(ClickFilter.MaxThresholdMs + 60);
        under = "game";
        Check("a drag that begins in the game", !Down());
        under = "notes";
        Check("ends outside it with its release let through", !Up());

        Thread.Sleep(ClickFilter.MaxThresholdMs + 60);
        Check("a drag that begins outside", !Down());
        under = "game";
        Check("ends in the game with its release let through", !Up());
        under = "notes";
        Check("and the filter still knows the button is up", Down());
        Check("with that release dropped too", Up());

        // Held keys belong to the super key and not to the mouse, so it hears of
        // every press, in a game or not.
        var told = 0;
        filter.OnButtonDown = () => told++;
        under = "game";
        _ = Down();
        _ = Up();
        Eq("the super key hears of a press in a program left alone", 1, told);

        // The page's menu.
        var open = OpenPrograms.Listed(
        [
            ("photoshop", "Holiday.psd"), ("Photoshop", "Second"), ("hidden", ""),
            ("arena", new string('x', 90)),
        ]);
        Eq("one line for a program, however many windows it has", 2, open.Count);
        Eq("in order", "arena", open[0].Name);
        Check("with a long title cut", open[0].Label.Length < 70 && open[0].Label.EndsWith('\u2026'));

        Eq("the first program added", "arena", OpenPrograms.AddTo("", "arena"));
        Eq("the next goes under it", 2, ScrollExclusions.Parse(OpenPrograms.AddTo("arena", "paint")).Count);
        Eq("one that is there already is not added twice", "Arena.exe", OpenPrograms.AddTo("Arena.exe", "arena"));

        // This was missing: with nothing else switched on, holding a key to scroll
        // sideways never installed the hook that would have noticed.
        Check("sideways scrolling on its own is reason enough to watch the mouse",
            new InputOptions { InvertWheel = false, SidewaysScroll = true }.WantsMouseHook);
        Check("and with nothing on there is no reason",
            !new InputOptions { InvertWheel = false }.WantsMouseHook);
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
