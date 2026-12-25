// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Input;

/// <summary>
/// The module's page: which pointing devices Islet can see, what it will invert,
/// how scrolling should feel, what the side buttons do, what the two filters have
/// thrown away, and the cleaning-mode timer.
///
/// Written in code rather than XAML for the same reason the display module's page
/// is: the device list is a length nobody knows until a mouse is plugged in, and
/// the side-button menus are a list of whatever Islet can do right now.
///
/// <para>The device list is on the page deliberately. Telling a wheel from a
/// trackpad is the one thing in this module that can be wrong, so the page shows
/// what Islet decided about every device rather than asking anybody to take it on
/// trust.</para>
///
/// <para><b>And the two counters are on the page for a harder reason.</b> The
/// click filter and the key debounce are the only features here that can make a
/// working machine feel broken: set the threshold high enough and clicks start
/// disappearing, with no message, no error and nothing to connect the symptom to
/// the cause. Somebody who typed 200 instead of 20 needs to be able to look at
/// this page and see a number climbing. That is what those lines are for, and it
/// is why they refresh while you watch rather than when the page is opened.</para>
/// </summary>
internal sealed class InputSettingsView : UserControl
{
    private readonly InputModule _module;
    private readonly InputOptions _options;
    private readonly StackPanel _devices;
    private readonly TextBlock _status;
    private readonly TextBlock _clickCount;
    private readonly TextBlock _keyCount;
    private readonly TextBlock _superCount;
    private readonly TextBlock _glide;
    private readonly TextBlock _pointerState;
    private readonly DispatcherTimer _refresh;

    internal InputSettingsView(InputModule module)
    {
        _module = module ?? throw new ArgumentNullException(nameof(module));
        _options = module.Options;

        _devices = new StackPanel();
        _status = Hint("");
        _clickCount = Hint("");
        _keyCount = Hint("");
        _superCount = Hint("");
        _glide = Hint("");
        _pointerState = Hint("");

        var root = new StackPanel { Margin = new Thickness(0, 0, 0, 24) };
        root.Children.Add(ScrollCard());
        root.Children.Add(FeelCard());
        root.Children.Add(PointerCard());
        root.Children.Add(ButtonCard());
        root.Children.Add(LeaveAloneCard());
        root.Children.Add(KeyboardCard());
        root.Children.Add(DeviceCard());
        root.Children.Add(CleaningCard());

        Content = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = root,
        };

        BuildDevices();
        UpdateStatus();

        // The counters change as you scroll and as the filters work, and a page
        // that shows them frozen is worse than one that does not show them at all.
        // Stopped on unload, so a page nobody is looking at costs nothing.
        _refresh = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };

        _refresh.Tick += (_, _) => UpdateStatus();
        Loaded += (_, _) => _refresh.Start();
        Unloaded += (_, _) => _refresh.Stop();
    }

    // ---- scroll direction -----------------------------------------------

    private Border ScrollCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "SCROLL DIRECTION", Style = Find("Heading") });

        panel.Children.Add(Hint(
            "Windows can only reverse the wheel per device, from the registry, as an " +
            "administrator, and only after the device has been re-enumerated. Islet does it " +
            "by watching which device each scroll came from, so the wheel and the trackpad " +
            "can differ."));

        panel.Children.Add(Switch("Reverse the wheel on a mouse", _options.InvertWheel,
            value => { _options.InvertWheel = value; Apply(); }));

        panel.Children.Add(Switch("Reverse the trackpad as well", _options.InvertTouchpad,
            value => { _options.InvertTouchpad = value; Apply(); }));

        panel.Children.Add(Switch("Reverse sideways scrolling too", _options.InvertHorizontal,
            value => { _options.InvertHorizontal = value; Apply(); }));


        panel.Children.Add(Switch("Hold a key to scroll sideways", _options.SidewaysScroll,
            value => { _options.SidewaysScroll = value; Apply(); }));

        panel.Children.Add(Modifiers(_options.SidewaysScrollModifier,
            value => { _options.SidewaysScrollModifier = value; Apply(); },
            "Sideways key", "Key held down to turn the wheel sideways"));

        panel.Children.Add(Hint(
            "Browsers, editors and most lists already scroll sideways when you hold Shift " +
            "and turn the wheel. This does it everywhere, including in the programs that " +
            "never implemented it. Down scrolls right, as it does in those programs; tick " +
            "\"Reverse sideways scrolling too\" above to swap that. Ctrl is a poor choice " +
            "here, because Ctrl and the wheel is how most programs zoom."));
        panel.Children.Add(Switch("Reverse scrolling Islet cannot identify", _options.InvertUnknown,
            value => { _options.InvertUnknown = value; Apply(); }));

        panel.Children.Add(Hint(
            "The last one covers Remote Desktop and virtual machines, where no device " +
            "is reported at all. Off, so anything Islet is unsure about is left exactly " +
            "as Windows sent it."));

        panel.Children.Add(_status);

        return new Border { Style = Find("Card"), Child = panel };
    }

    // ---- how scrolling feels --------------------------------------------

    private Border FeelCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "HOW SCROLLING FEELS", Style = Find("Heading") });

        panel.Children.Add(Switch("One notch, one distance", _options.LinearScroll,
            value => { _options.LinearScroll = value; Apply(); }));

        panel.Children.Add(Hint(
            "Mice report a bigger jump per notch when the wheel is spun quickly, so the same " +
            "physical click moves the page a different amount depending on how fast you were " +
            "going. This flattens it. A trackpad is left alone: its small steps are its own " +
            "resolution, not acceleration."));

        panel.Children.Add(Switch("Smooth scrolling", _options.SmoothScroll,
            value => { _options.SmoothScroll = value; Apply(); }));

        panel.Children.Add(Switch("Smooth the trackpad too", _options.SmoothTouchpad,
            value => { _options.SmoothTouchpad = value; Apply(); }));

        panel.Children.Add(Slider("Notch gap", "Gap between notches of a glide, milliseconds",
            _options.SmoothNotchGapMs,
            ScrollShaper.MinTickMs, ScrollShaper.MaxTickMs, 2, Milliseconds,
            value => { _options.SmoothNotchGapMs = (int)value; Apply(); }));

        panel.Children.Add(Hint(
            "Out of the box a glide is made of whole notches: one notch on its own goes out " +
            "unchanged, and a fast flick that the mouse reported as one big jump is spread " +
            "into the notches it was made of. Applications that measure the wheel scroll " +
            "exactly as far as before. Applications that only count wheel events — a great " +
            "many do — finally get the notches they were dropping, so a fast flick goes " +
            "further than it used to rather than the same distance as a slow one."));

        panel.Children.Add(Switch("Glide in fine steps", _options.SmoothFineSteps,
            value => { _options.SmoothFineSteps = value; Apply(); }));

        panel.Children.Add(Slider("Step every", "Time between fine glide steps, milliseconds",
            _options.SmoothTickMs,
            ScrollShaper.MinTickMs, ScrollShaper.MaxTickMs, 2, Milliseconds,
            value => { _options.SmoothTickMs = (int)value; Apply(); }));

        panel.Children.Add(Slider("Catch-up", "Distance paid off by each glide step, percent",
            _options.SmoothDrainPercent,
            ScrollShaper.MinDrainPercent, ScrollShaper.MaxDrainPercent, 5, Percent,
            value => { _options.SmoothDrainPercent = (int)value; Apply(); }));

        panel.Children.Add(Hint(
            "Fine steps break each notch into fractions, which is the real thing — and it " +
            "only works in applications that measure the wheel rather than counting it. " +
            "Many count: in one measured here, a single notch sent as thirteen fragments " +
            "scrolled thirteen notches. Turn it on, try the programs you use, and leave it " +
            "off if anything runs away. Each step pays off that share of however far there " +
            "is left to go, so a lower number glides for longer."));

        panel.Children.Add(_glide);

        // Linked rather than named, so the box goes on being announced correctly if
        // this sentence is ever reworded.
        var exclusionsLabel = Hint("Programs that keep their own smoothing, one per line:");
        var exclusions = Lines(_options.SmoothExclusions, 5,
            value => { _options.SmoothExclusions = value; Apply(); });
        AutomationProperties.SetLabeledBy(exclusions, exclusionsLabel);

        panel.Children.Add(exclusionsLabel);
        panel.Children.Add(exclusions);

        panel.Children.Add(Hint(
            "Browsers and Office smooth their own scrolling, and smoothing an already " +
            "smoothed scroll does not read as smoother — it reads as a stutter. Islet looks " +
            "at the program under the pointer, not the one in front, because that is the one " +
            "the scroll is going to."));

        return new Border { Style = Find("Card"), Child = panel };
    }

    // ---- pointer ---------------------------------------------------------

    private Border PointerCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "POINTER", Style = Find("Heading") });

        panel.Children.Add(Switch("Turn mouse acceleration off", _options.DisablePointerAcceleration,
            value => { _options.DisablePointerAcceleration = value; Apply(); }));

        panel.Children.Add(Hint(
            "Sets the same system flag the \"Enhance pointer precision\" box in Settings does, " +
            "rather than trying to undo the curve one movement at a time — which cannot be done " +
            "accurately, because the scaling happens before anything Islet can see. Put back " +
            "when the module stops."));

        panel.Children.Add(Switch("Focus follows the pointer", _options.FocusFollowsMouse,
            value => { _options.FocusFollowsMouse = value; Apply(); }));

        panel.Children.Add(Slider("Rest for", "Pointer must rest this long before focus follows, milliseconds",
            _options.FocusFollowsMouseDelayMs,
            PointerSystemSettings.MinTrackingDelayMs, PointerSystemSettings.MaxTrackingDelayMs,
            50, Milliseconds,
            value => { _options.FocusFollowsMouseDelayMs = (int)value; Apply(); }));

        panel.Children.Add(Switch("Bring that window to the front as well",
            _options.FocusFollowsMouseRaise,
            value => { _options.FocusFollowsMouseRaise = value; Apply(); }));

        panel.Children.Add(Hint(
            "Windows has supported this for twenty years and has never put it in its own " +
            "settings. The delay is the part that matters: at nought, every window the pointer " +
            "crosses on its way somewhere else steals focus. Raising is off because a window " +
            "that rises under a resting pointer hides the one you were reading."));

        panel.Children.Add(_pointerState);

        return new Border { Style = Find("Card"), Child = panel };
    }

    // ---- buttons ---------------------------------------------------------

    private Border ButtonCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "BUTTONS", Style = Find("Heading") });

        var targets = ShortcutTargets.All();

        panel.Children.Add(Choice("Back button", "What the mouse's back button does", targets, _options.X1Target,
            value => { _options.X1Target = value; Apply(); }));

        panel.Children.Add(Choice("Forward button", "What the mouse's forward button does", targets, _options.X2Target,
            value => { _options.X2Target = value; Apply(); }));

        panel.Children.Add(Hint(
            "The side buttons send whatever shortcut that action answers to, so changing the " +
            "shortcut on the Shortcuts page moves the button with it. An action with no " +
            "shortcut yet has nothing to send, and the button goes on being a side button."));

        panel.Children.Add(Switch("Middle click without a middle button",
            _options.MiddleClickFromModifier,
            value => { _options.MiddleClickFromModifier = value; Apply(); }));

        panel.Children.Add(Modifiers(_options.MiddleClickModifier,
            value => { _options.MiddleClickModifier = value; Apply(); }));

        panel.Children.Add(Hint(
            "Hold that key and click, and the click goes out as a middle click. For a trackpad, " +
            "which has no third button at all, and for a mouse whose middle button has died."));

        panel.Children.Add(Switch("Ignore an extra click from a worn switch",
            _options.FilterExtraClicks,
            value => { _options.FilterExtraClicks = value; Apply(); }));

        panel.Children.Add(Slider("Ignore within", "Ignore a second mouse click within, milliseconds",
            _options.ClickFilterMs,
            ClickFilter.MinThresholdMs, ClickFilter.MaxThresholdMs, 5, Milliseconds,
            value => { _options.ClickFilterMs = (int)value; Apply(); }));

        panel.Children.Add(Hint(
            "A press less than that after the last release of the same button is the switch " +
            "bouncing, not a finger: nobody can click twice in ten milliseconds. Bounce differs " +
            "per mouse, which is why this is a setting rather than a number in the code."));

        panel.Children.Add(_clickCount);

        return new Border { Style = Find("Card"), Child = panel };
    }

    // ---- programs to leave alone -----------------------------------------

    private Border LeaveAloneCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "PROGRAMS TO LEAVE ALONE", Style = Find("Heading") });

        var label = Hint("In these programs the mouse works as if Islet were not here, one per line:");
        var box = Lines(_options.LeaveAlone, 3, value => { _options.LeaveAlone = value; Apply(); });
        AutomationProperties.SetLabeledBy(box, label);

        panel.Children.Add(label);
        panel.Children.Add(box);

        var add = new Button
        {
            Content = "Add a program that is open",
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 10, 0, 0),
        };

        add.Click += (_, _) => OfferOpenPrograms(add, box);
        panel.Children.Add(add);

        panel.Children.Add(Hint(
            "For a game or a drawing program that reads the mouse its own way. It covers " +
            "scrolling, the side buttons, the middle click and the extra-click filter, and goes " +
            "by the program under the pointer. Pointer acceleration and focus follows the " +
            "pointer are settings for the whole of Windows, so they cannot be different in one " +
            "program."));

        return new Border { Style = Find("Card"), Child = panel };
    }

    /// <summary>
    /// A menu of what is open, because the name this list wants is the name of a file
    /// and hardly anybody knows that Photoshop's is "Photoshop" and Word's "WINWORD".
    /// Built when it is asked for and forgotten when it closes.
    /// </summary>
    private void OfferOpenPrograms(Button from, TextBox box)
    {
        // Under its button. Where the pointer is would be anywhere for somebody at the keyboard.
        var menu = new ContextMenu { PlacementTarget = from, Placement = PlacementMode.Bottom };

        // The app's own look, which follows the dark theme. Not there in the checks, where Windows' will do.
        if (TryFindResource("MenuPanel") is Style panel) menu.Style = panel;
        var look = TryFindResource("MenuRow") as Style;
        var already = ScrollExclusions.Parse(box.Text);

        foreach (var program in OpenPrograms.Now())
        {
            if (already.Contains(program.Name)) continue;

            var item = new MenuItem { Header = new TextBlock { Text = program.Label } };
            if (look is not null) item.Style = look;
            AutomationProperties.SetName(item, program.Label);
            item.Click += (_, _) =>
            {
                box.Text = OpenPrograms.AddTo(box.Text, program.Name);
                _options.LeaveAlone = box.Text;
                Apply();
            };

            menu.Items.Add(item);
        }

        if (menu.Items.Count == 0)
        {
            var none = new MenuItem { Header = "Nothing else is open", IsEnabled = false };
            if (look is not null) none.Style = look;
            menu.Items.Add(none);
        }

        menu.IsOpen = true;
    }

    // ---- keyboard --------------------------------------------------------

    private Border KeyboardCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "KEYBOARD", Style = Find("Heading") });

        panel.Children.Add(Switch("Ignore a repeated press from a failing key",
            _options.DebounceKeys,
            value => { _options.DebounceKeys = value; Apply(); }));

        panel.Children.Add(Slider("Ignore within", "Ignore a repeated key press within, milliseconds",
            _options.KeyDebounceMs,
            KeyDebounce.MinThresholdMs, KeyDebounce.MaxThresholdMs, 5, Milliseconds,
            value => { _options.KeyDebounceMs = (int)value; Apply(); }));

        panel.Children.Add(Hint(
            "The same fault as a worn mouse switch, on a key: \"the\" comes out \"thhe\". " +
            "Holding a key down still repeats normally, and every key is judged against itself, " +
            "so typing quickly is never mistaken for a fault."));

        panel.Children.Add(_keyCount);

        panel.Children.Add(Switch("The Windows key on its own opens", _options.SuperKeyOpens,
            value => { _options.SuperKeyOpens = value; Apply(); }));

        panel.Children.Add(Choice("Opens", "What the Windows key on its own opens",
            ShortcutTargets.All(), _options.SuperKeyTarget,
            value => { _options.SuperKeyTarget = value; Apply(); }));

        panel.Children.Add(Slider("A tap is under", "A tap of the Windows key is under, milliseconds",
            _options.SuperKeyTapMs,
            SuperKeyWatcher.MinTapMs, SuperKeyWatcher.MaxTapMs, 50, Milliseconds,
            value => { _options.SuperKeyTapMs = (int)value; Apply(); }));

        panel.Children.Add(Hint(
            "Every Windows key combination goes on working: the press is held back for a moment " +
            "and sent on the instant another key arrives, so Win+E, Win+L and the rest are " +
            "unchanged. Hold the key longer than a tap and it is handed straight back, and the " +
            "Start menu opens as it always did."));

        panel.Children.Add(_superCount);

        return new Border { Style = Find("Card"), Child = panel };
    }

    // ---- live numbers ----------------------------------------------------

    private void UpdateStatus()
    {
        var mouse = _module.Mouse;
        _status.Text = mouse is null ? "Switch the module on to see what it is doing." : mouse.Summary();

        if (mouse is null)
        {
            _clickCount.Text = "";
            _glide.Text = "";
        }
        else
        {
            var clicks = mouse.Clicks.SuppressedCount;
            _clickCount.Text = _options.FilterExtraClicks
                ? clicks == 0
                    ? "No clicks ignored yet."
                    : $"{clicks} click(s) ignored. If that number is climbing while you click " +
                      "normally, the threshold is too high."
                : "Off, so nothing is being ignored.";

            _glide.Text = mouse.SmoothedCount == 0
                ? ""
                : $"{mouse.SmoothedCount} scroll(s) smoothed, {mouse.FlattenedCount} flattened, " +
                  $"{mouse.Injector.Outstanding} still gliding.";
        }

        var keyboard = _module.Keyboard;
        if (keyboard is null)
        {
            _keyCount.Text = "";
            _superCount.Text = "";
        }
        else
        {
            var keys = keyboard.Debouncer.SuppressedCount;
            _keyCount.Text = _options.DebounceKeys
                ? keys == 0
                    ? "No keystrokes ignored yet."
                    : $"{keys} keystroke(s) ignored, last one {KeyName(keyboard.Debouncer.LastSuppressedKey)}. " +
                      "If that number climbs while you type normally, the threshold is too high."
                : "Off, so nothing is being ignored.";

            _superCount.Text = _options.SuperKeyOpens
                ? $"{keyboard.Super.FiredCount} tap(s) opened it, " +
                  $"{keyboard.Super.HandedOverCount} press(es) went to Windows unchanged" +
                  (keyboard.UnboundTapCount > 0
                      ? $", {keyboard.UnboundTapCount} found nothing to open"
                      : "") + "."
                : "";
        }

        var pointer = _module.Pointer;
        if (pointer is null || !pointer.HasChanges)
        {
            _pointerState.Text = _options.WantsPointerSettings
                ? "Switch the module on to apply these."
                : "Nothing changed on the machine.";
        }
        else
        {
            var live = PointerSystemSettings.ReadLive();
            _pointerState.Text =
                $"Acceleration is {(live.Acceleration == 0 ? "off" : "on")}, " +
                $"focus tracking is {(live.WindowTracking != 0 ? "on" : "off")} " +
                $"at {live.TrackTimeoutMs} ms. Islet found it at " +
                $"{(pointer.Original.Acceleration == 0 ? "off" : "on")} and " +
                $"{(pointer.Original.WindowTracking != 0 ? "on" : "off")}, and will put it back.";
        }
    }

    private static string KeyName(int virtualKey) => virtualKey switch
    {
        >= 0x41 and <= 0x5A => ((char)virtualKey).ToString(),
        >= 0x30 and <= 0x39 => ((char)virtualKey).ToString(),
        0x20 => "Space",
        0x08 => "Backspace",
        0x0D => "Enter",
        _ => "key " + virtualKey.ToString(CultureInfo.CurrentCulture),
    };

    // ---- devices --------------------------------------------------------

    private Border DeviceCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "POINTING DEVICES", Style = Find("Heading") });
        panel.Children.Add(_devices);

        var again = new Button
        {
            Content = "Look again",
            Style = Find("GhostButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 12, 0, 0),
        };

        again.Click += (_, _) =>
        {
            _module.Watcher?.RefreshDevices();
            BuildDevices();
        };

        panel.Children.Add(again);
        return new Border { Style = Find("Card"), Child = panel };
    }

    private void BuildDevices()
    {
        _devices.Children.Clear();

        var watcher = _module.Watcher;
        var devices = watcher?.Devices ?? [];

        if (watcher is null)
        {
            _devices.Children.Add(Hint("Switch the module on and Islet will list what it can see."));
            return;
        }

        if (!watcher.IsRunning)
        {
            _devices.Children.Add(Hint(
                $"Raw input is not available ({watcher.Failure ?? "reason not recorded"}), so devices " +
                "cannot be told apart. Scrolling is classified by the shape of the deltas instead, " +
                "which is a guess."));
        }

        if (devices.Count == 0)
        {
            _devices.Children.Add(Hint("No mouse or trackpad reported."));
            return;
        }

        foreach (var device in devices)
        {
            var row = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };

            row.Children.Add(new TextBlock
            {
                Text = device.Kind switch
                {
                    PointerKind.Touchpad => "Trackpad",
                    PointerKind.Wheel => "Mouse",
                    _ => "Unknown",
                },
            });

            row.Children.Add(Hint(device.Detail));
            row.Children.Add(Hint(Shorten(device.Name)));
            _devices.Children.Add(row);
        }
    }

    /// <summary>
    /// A device path is a hundred characters of which eight matter. Keep the part
    /// that names the hardware and drop the interface GUID.
    /// </summary>
    private static string Shorten(string path)
    {
        if (string.IsNullOrEmpty(path)) return "(no device path)";

        var brace = path.IndexOf('{', StringComparison.Ordinal);
        return brace > 1 ? path[..(brace - 1)] : path;
    }

    // ---- cleaning -------------------------------------------------------

    private Border CleaningCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "CLEANING MODE", Style = Find("Heading") });

        panel.Children.Add(Hint(
            "Switches the keyboard, mouse and trackpad off for a moment so you can wipe the " +
            "screen without typing into whatever is in front of you."));

        panel.Children.Add(Slider("Lock for", "Lock the keyboard and mouse for, seconds",
            _options.CleaningSeconds,
            Countdown.MinimumSeconds, Countdown.MaximumSeconds, 5, Seconds,
            value => { _options.CleaningSeconds = Countdown.Clamp((int)value); Apply(); }));

        var start = new Button
        {
            Content = "Start cleaning mode",
            Style = Find("PrimaryButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 12, 0, 0),
        };

        start.Click += (_, _) => _module.StartCleaning();
        panel.Children.Add(start);

        panel.Children.Add(Hint(
            $"{EscapeSequence.Instruction}. It also unlocks on its own when the timer runs out, " +
            "and a watchdog that does not depend on the rest of Islet unlocks it a second later " +
            "if anything has gone wrong."));

        return new Border { Style = Find("Card"), Child = panel };
    }

    // ---- small builders -------------------------------------------------

    private void Apply() => _module.ApplyOptions(_options);

    private static CheckBox Switch(string label, bool value, Action<bool> apply)
    {
        var box = new CheckBox
        {
            Content = label,
            IsChecked = value,
            Margin = new Thickness(0, 8, 0, 0),
        };

        box.Checked += (_, _) => apply(true);
        box.Unchecked += (_, _) => apply(false);
        return box;
    }

    /// <summary>
    /// A menu of shortcut actions, with "Nothing" first. An action with no
    /// shortcut is listed and says so rather than being hidden: somebody looking
    /// for it should find out why it cannot be chosen, not wonder where it went.
    /// </summary>
    private static Grid Choice(string label, string spoken, IReadOnlyList<ShortcutTarget> targets,
        string? selected, Action<string> apply)
    {
        var grid = Row(label);

        var box = new ComboBox { VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, spoken);
        box.Items.Add(new ComboBoxItem { Content = "Nothing", Tag = ShortcutTargets.None });

        foreach (var target in targets)
        {
            box.Items.Add(new ComboBoxItem
            {
                Content = target.IsRunnable
                    ? $"{target.Name}  ({target.Key})"
                    : $"{target.Name}  (no shortcut yet)",
                Tag = target.Id,
                IsEnabled = target.IsRunnable,
            });
        }

        box.SelectedIndex = 0;
        for (var i = 0; i < box.Items.Count; i++)
        {
            if (box.Items[i] is ComboBoxItem item &&
                string.Equals(item.Tag as string, selected, StringComparison.Ordinal))
            {
                box.SelectedIndex = i;
                break;
            }
        }

        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is ComboBoxItem item) apply(item.Tag as string ?? ShortcutTargets.None);
        };

        Grid.SetColumn(box, 1);
        Grid.SetColumnSpan(box, 2);
        grid.Children.Add(box);
        return grid;
    }

    /// <summary>The three modifiers a click can be added to without taking a meaning away.</summary>
    private static Grid Modifiers(int selected, Action<int> apply, string label = "Holding",
        string spoken = "Key held down to turn a click into a middle click")
    {
        var grid = Row(label);

        var box = new ComboBox { VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, spoken);
        (string Name, int Vk)[] keys =
        [
            ("Alt", NativeMethods.VkMenu),
            ("Ctrl", NativeMethods.VkControl),
            ("Shift", NativeMethods.VkShift),
        ];

        foreach (var (name, vk) in keys) box.Items.Add(new ComboBoxItem { Content = name, Tag = vk });

        box.SelectedIndex = Array.FindIndex(keys, k => k.Vk == selected);
        if (box.SelectedIndex < 0) box.SelectedIndex = 0;

        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is ComboBoxItem { Tag: int vk }) apply(vk);
        };

        Grid.SetColumn(box, 1);
        Grid.SetColumnSpan(box, 2);
        grid.Children.Add(box);
        return grid;
    }

    /// <summary>A multi-line box that saves when the focus leaves it, not per keystroke.</summary>
    private static TextBox Lines(string value, int rows, Action<string> apply)
    {
        var box = new TextBox
        {
            Text = value,
            AcceptsReturn = true,
            MinLines = rows,
            MaxLines = rows + 3,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 8, 0, 0),
        };

        box.LostFocus += (_, _) => apply(box.Text);
        return box;
    }

    private static Grid Row(string label)
    {
        var grid = new Grid { Margin = new Thickness(0, 12, 0, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });

        var name = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(name, 0);
        grid.Children.Add(name);
        return grid;
    }

    /// <summary>
    /// A labelled slider. <paramref name="label"/> is the short word in the left
    /// column; <paramref name="spoken"/> is what a screen reader says, which has to
    /// carry both the unit and enough of the card around it to tell two sliders
    /// apart — "Ignore within" appears under BUTTONS and again under KEYBOARD, and
    /// a reader that announced only the label could not distinguish them.
    /// </summary>
    private static Grid Slider(string label, string spoken, double value, double min, double max,
        double tick, Func<double, string> format, Action<double> apply)
    {
        var grid = Row(label);

        var slider = new Islet.A11y.SpokenValueSlider
        {
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(value, min, max),
            VerticalAlignment = VerticalAlignment.Center,
            IsSnapToTickEnabled = true,
            TickFrequency = tick,
            IsMoveToPointEnabled = true,
            SmallChange = tick,
            LargeChange = tick * 6,
        };

        AutomationProperties.SetName(slider, spoken);
        Grid.SetColumn(slider, 1);

        var readout = new TextBlock
        {
            Text = format(slider.Value),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Style = Find("Hint"),
        };

        Grid.SetColumn(readout, 2);

        slider.ValueChanged += (_, e) =>
        {
            readout.Text = format(e.NewValue);
            apply(e.NewValue);
        };

        grid.Children.Add(slider);
        grid.Children.Add(readout);
        return grid;
    }

    private static string Seconds(double value) =>
        ((int)value).ToString(CultureInfo.CurrentCulture) + " s";

    private static string Milliseconds(double value) =>
        ((int)value).ToString(CultureInfo.CurrentCulture) + " ms";

    private static string Percent(double value) =>
        ((int)value).ToString(CultureInfo.CurrentCulture) + " %";

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        Style = Find("Hint"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 4, 0, 0),
    };

    private static Style? Find(string key) => Application.Current?.TryFindResource(key) as Style;
}
