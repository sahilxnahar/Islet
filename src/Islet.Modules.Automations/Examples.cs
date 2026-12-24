// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Automations;

/// <summary>
/// Rules somebody can add and look at. Always added switched off, each with an id of its own.
/// The checks hold the commands in them against the other modules' source.
/// </summary>
internal static class Examples
{
    internal static IReadOnlyList<Rule> All { get; } =
    [
        new Rule
        {
            Name = "Unplugged",
            When = new Trigger { On = Happening.Unplugged },
            Do =
            [
                Command("display", "Display brightness", "display.brightness.50", "Set the brightness to 50%"),
                Command("power", "Battery mode and dark theme", "power.battery-mode", "Turn battery mode on"),
            ],
        },
        new Rule
        {
            Name = "Battery getting low",
            When = new Trigger { On = Happening.BatteryBelow, Number = 20 },
            If = new Conditions { Power = PowerIs.OnBattery },
            Do = [new Step { Do = StepKind.Notice, Text = "The battery is below 20%. Time to plug in." }],
        },
        new Rule
        {
            Name = "Headset pulled out",
            When = new Trigger { On = Happening.SoundDeviceGoes },
            Do = [Command("audio", "Sound devices", "audio.mute-microphones", "Mute every microphone")],
        },
        new Rule
        {
            Name = "Walked away",
            When = new Trigger { On = Happening.Idle, Number = 10 },
            If = new Conditions { Power = PowerIs.OnBattery },
            Do = [Command("desk", "Hot corners and hide to tray", "desk.display-off", "Turn the display off")],
        },
        new Rule
        {
            Name = "First hour of work",
            When = new Trigger
            {
                On = Happening.TimeOfDay,
                At = new TimeOnly(9, 30),
                Days = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday],
            },
            Do = [Command("pomodoro", "Pomodoro", "pomodoro.toggle", "Start a focus block")],
        },
        new Rule
        {
            Name = "Late in the evening",
            When = new Trigger { On = Happening.TimeOfDay, At = new TimeOnly(22, 0) },
            Do =
            [
                Command("display", "Display brightness", "display.dim", "Dim every screen"),
                new Step { Do = StepKind.Notice, Text = "It is ten o’clock." },
            ],
        },
    ];

    private static Step Command(string module, string moduleName, string id, string title) =>
        new() { Do = StepKind.Command, Module = module, ModuleName = moduleName, Command = id, Title = title };
}
