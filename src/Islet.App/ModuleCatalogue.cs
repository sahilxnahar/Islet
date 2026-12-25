// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.App;

/// <summary>A heading modules are listed under, in the sidebar and on the Features page.</summary>
/// <param name="Name">Also what the sidebar remembers it by, so changing one closes it once.</param>
/// <param name="Id">What is written down when somebody opens it, so it stays the same when the name changes.</param>
/// <param name="Glyph">What stands for it when the sidebar shows icons only.</param>
internal sealed record ModuleGroup(string Id, string Glyph)
{
    /// <summary>Asked for each time and not kept: these are made before Islet knows its language.</summary>
    internal string Name => Id switch
    {
        "favourites" => Tr("Favourites"),
        "screen" => Tr("On screen"),
        "windows" => Tr("Windows and input"),
        "sound" => Tr("Sound and picture"),
        "focus" => Tr("Focus and time"),
        "files" => Tr("Files and text"),
        "pc" => Tr("This PC"),
        _ => Tr("More"),
    };
}

/// <summary>
/// What the app window says about a module that the module does not say itself: which
/// heading it goes under, its icon, and what else people call it.
///
/// Nothing here has to know a module for it to be shown. One that nobody has placed goes
/// under More, with a plain icon, and is found by its own name and description.
/// </summary>
internal static class ModuleCatalogue
{
    private static readonly ModuleGroup OnScreen = new("screen", "\uE7F4");
    private static readonly ModuleGroup Windows = new("windows", "\uE8A9");
    private static readonly ModuleGroup Sound = new("sound", "\uE8D6");
    private static readonly ModuleGroup Focus = new("focus", "\uE823");
    private static readonly ModuleGroup Files = new("files", "\uE8B7");
    private static readonly ModuleGroup ThisPc = new("pc", "\uE977");
    private static readonly ModuleGroup Other = new("more", "\uE712");

    /// <summary>What somebody pinned. It holds no module of its own, so it is not one of the groups below.</summary>
    internal static ModuleGroup Favourites { get; } = new("favourites", "\uE734");

    /// <summary>
    /// In the order they are shown. The ones with a page to work in used to sit apart
    /// under a heading of their own, Tools, which split the timers from the focus timer and
    /// told nobody anything: a person looks for what a thing is about.
    /// </summary>
    internal static IReadOnlyList<ModuleGroup> Groups { get; } = [OnScreen, Windows, Sound, Focus, Files, ThisPc, Other];

    internal static ModuleGroup GroupOf(string moduleId) => moduleId switch
    {
        "dynamic-island" or "menu-bar" or "quick-panel" or "palette" or "radial" or "tray-tidy" or "watch" => OnScreen,
        "snap" or "layouts" or "desk" or "input" => Windows,
        "mixer" or "audio" or "display" or "camera" or "capture" or "presenter" or "wallpaper" => Sound,
        "pomodoro" or "timers" or "eye-breaks" or "planner" or "focus-guard" or "alerts" or "automations" or "usage" or "game-mode" => Focus,
        "clipboard" or "shelf" or "text-replace" or "text-tools" or "dictation" or "convert" or "files" or "folder-rules" or "preview" => Files,
        "power" or "bluetooth" or "startup" or "machine" or "network" or "upkeep" or "storage" or "agents" => ThisPc,
        _ => Other,
    };

    internal static bool IsPlaced(string moduleId) => GroupOf(moduleId) != Other;

    /// <summary>
    /// What a module is, in one sentence. Its description may be three, of which the first
    /// says what it does and the rest say how.
    /// </summary>
    internal static string Sentence(IModule module)
    {
        var text = module.Description;
        for (var i = 0; i < text.Length - 1; i++)
        {
            if (text[i] is '.' or '!' or '?' && char.IsWhiteSpace(text[i + 1])) return text[..(i + 1)];
        }

        return text;
    }

    internal static string GlyphOf(IModule module) =>
        module is IWorkspaceModule tool ? tool.Glyph : OwnGlyph(module.Id);

    /// <summary>What somebody types when they do not know what Islet calls it.</summary>
    internal static string KeywordsFor(string moduleId) => moduleId switch
    {
        "dynamic-island" => TrKeywords("music media now playing clock notch pill"),
        "menu-bar" => TrKeywords("top bar cpu gpu memory ram network battery readouts mac"),
        "mixer" => TrKeywords("sound audio speaker loud app volume"),
        "audio" => TrKeywords("microphone mic mute speaker headphones output input"),
        "display" => TrKeywords("screen monitor dim brighter backlight"),
        "text-replace" => TrKeywords("snippets expander autocorrect abbreviations typing"),
        "clipboard" => TrKeywords("copy paste history queue order several one after another"),
        "text-tools" => TrKeywords("selected selection popup bar uppercase lowercase capitals case count words read aloud speak voice tts search"),
        "convert" => TrKeywords("heic jpg png pdf image picture photo video format files resize compress shrink kb crop rotate watermark metadata exif gps location privacy join merge batch"),
        "quick-panel" => TrKeywords("toggles wifi settings"),
        "palette" => TrKeywords("launcher search commands run spotlight"),
        "radial" => TrKeywords("pie wheel ring"),
        "layouts" => TrKeywords("windows arrange arrangement position restore save workspace monitor dock open start launch apps together set"),
        "network" => TrKeywords("wifi wi-fi internet connection speed test ip address dns router signal band channel ssid"),
        "capture" => TrKeywords("screenshot snip snipping print screen ocr text qr color colour picker eyedropper hex rgb record recording video film gif"),
        "files" => TrKeywords("rename batch bulk duplicates copies same space locked in use open photos date number"),
        "folder-rules" => TrKeywords("downloads tidy clean sort organise organize automatic move rename recycle old installers hazel"),
        "preview" => TrKeywords("quick look quicklook peek space bar view file pdf picture video without opening"),
        "dictation" => TrKeywords("speech to text voice typing speak talk microphone transcribe whisper wispr hindi"),
        "automations" => TrKeywords("rules when if then trigger schedule automatic macro routine shortcut plugged battery idle wifi"),
        "timers" => TrKeywords("countdown stopwatch lap alarm clock reminder remind snooze"),
        "presenter" => TrKeywords("draw annotate pen marker arrow zoom magnify spotlight focus clicks pointer cursor keystrokes teach lesson demo presentation zoomit"),
        "eye-breaks" => TrKeywords("eyes rest look away pause reminder 20 minutes stretch"),
        "planner" => TrKeywords("todo to-do task list tasks sticky note notes post-it calendar month ics agenda due repeat reminder"),
        "focus-guard" => TrKeywords("distraction distracting apps block blocker social concentrate focus session deep work minimise"),
        "usage" => TrKeywords("screen time usage how long spent apps programs hours limit week"),
        "power" => TrKeywords("battery saver unplugged laptop brightness plan light dark night schedule"),
        "desk" => TrKeywords("corner minimise minimize hide windows tray show desktop mac always on top pin topmost front"),
        "startup" => TrKeywords("boot slow login autostart start programs launch speed"),
        "snap" => TrKeywords("windows layout tile tabs switcher alt resize maximise"),
        "tray-tidy" => TrKeywords("icons notification area hide"),
        "game-mode" => TrKeywords("gaming performance fps power"),
        "pomodoro" => TrKeywords("timer focus break concentrate"),
        "alerts" => TrKeywords("notifications warnings battery low hot"),
        "camera" => TrKeywords("webcam video mirror"),
        "wallpaper" => TrKeywords("background desktop picture"),
        "input" => TrKeywords("mouse keyboard scroll scrolling acceleration trackpad debounce super key"),
        "upkeep" => TrKeywords("clean cleaner cache junk storage space disk uninstall apps"),
        "storage" => TrKeywords("space full drive folder size big largest files treemap treesize windirstat wiztree ram memory task manager processes"),
        "shelf" => TrKeywords("drop files notes scratchpad"),
        "watch" => TrKeywords("follow window changes region"),
        "bluetooth" => TrKeywords("headphones sleep wireless"),
        "machine" => TrKeywords("fan fans hardware specs laptop pc temperature heat"),
        "agents" => TrKeywords("claude ai code"),
        _ => string.Empty,
    };

    private static string OwnGlyph(string moduleId) => moduleId switch
    {
        "dynamic-island" => "\uE7C4",
        "menu-bar" => "\uE7F4",
        "mixer" => "\uE767",
        "text-replace" => "\uE8D2",
        "clipboard" => "\uE8C8",
        "text-tools" => "\uE8AC",     // an A with a cursor
        "convert" => "\uE8B5",
        "preview" => "\uE8FF",
        "quick-panel" => "\uE945",
        "palette" => "\uE773",
        "snap" => "\uE744",
        "tray-tidy" => "\uE712",
        "layouts" => "\uE737",
        "network" => "\uE701",
        "desk" => "\uE75B",
        "dictation" => "\uEC71",      // a microphone that is on; sound devices has the plain one
        "capture" => "\uE7A8",        // a crop frame
        "power" => "\uEBC0",
        "game-mode" => "\uE7FC",
        "alerts" => "\uE7BA",
        "automations" => "\uE895",    // two arrows going round
        "audio" => "\uE720",          // microphone
        "camera" => "\uE714",         // a camera, not a film reel
        "wallpaper" => "\uE91B",      // a picture frame
        "display" => "\uE706",
        "input" => "\uE962",
        "upkeep" => "\uE74D",
        "shelf" => "\uE74C",
        "watch" => "\uE890",
        "radial" => "\uEA3A",         // a ring
        "pomodoro" => "\uE916",       // a stopwatch
        "eye-breaks" => "\uE7B3",     // an eye with rays; watch has the plain one
        "planner" => "\uE9D5",        // a list with ticks
        "focus-guard" => "\uEA18",    // a shield
        "presenter" => "\uE76D",      // a pen on a screen
        "bluetooth" => "\uE702",
        "agents" => "\uE756",
        _ => "\uEA86",                // a piece of a puzzle: nobody has chosen one yet
    };
}
