// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Islet.Core;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SystemColors = System.Windows.SystemColors;

namespace Islet.App;

/// <summary>
/// Holds one of the two palettes in Application.Resources and swaps it when the
/// setting changes or Windows does.
///
/// The swap is a dictionary exchange, not a repaint: Theme.Dark.xaml and
/// Theme.Light.xaml define exactly the same keys, so replacing one with the other
/// changes what every <c>DynamicResource</c> in the app resolves to. The shapes —
/// styles, templates, the structure in Theme.xaml — never move, which is why
/// nothing has to be rebuilt and no window has to be closed and reopened.
///
/// It must be a <c>DynamicResource</c> to follow: <c>StaticResource</c> resolves
/// once at load and keeps the brush it found, so a window built under the dark
/// palette would stay dark for ever. Only colour references were converted —
/// every reference to a style or a template is still static, because those objects
/// are not what changes and a dynamic lookup costs more at every single use.
/// </summary>
public static partial class Theme
{
    private const string DarkPalette = "/Islet;component/Theme.Dark.xaml";
    private const string LightPalette = "/Islet;component/Theme.Light.xaml";
    private const string HighContrastPalette = "/Islet;component/Theme.HighContrast.xaml";

    private const string PersonalizeKey =
        @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private static ThemeOptions _options = new();
    private static ResourceDictionary? _slot;
    private static bool _listening;

    /// <summary>The colours the loaded high contrast palette was made from; empty otherwise.</summary>
    private static string _systemColours = string.Empty;

    /// <summary>The one copy there is. The sidebar keeps its arrangement in the same file.</summary>
    internal static ThemeOptions Options => _options;

    /// <summary>Raised on the UI thread after the palette has been exchanged.</summary>
    public static event EventHandler? Changed;

    /// <summary>True when the dark palette is the one currently loaded.</summary>
    public static bool IsDark { get; private set; } = true;

    /// <summary>
    /// True while Windows is in a high contrast theme, in which case the palette
    /// in use is the system one and neither <see cref="IsDark"/> nor the chosen
    /// mode is what is on screen.
    /// </summary>
    public static bool IsHighContrast { get; private set; }

    /// <summary>
    /// What the user asked for. Setting it writes the file and repaints at once,
    /// which is the whole point of a three-state control: you see the answer while
    /// you are still looking at the question.
    /// </summary>
    public static ThemeMode Mode
    {
        get => _options.Mode;
        set
        {
            if (_options.Mode == value) return;
            _options.Mode = value;
            _options.Save();
            Apply();
        }
    }

    /// <summary>
    /// Called by <see cref="ThemeResources"/> as Application.Resources is built,
    /// which is the earliest moment there is anywhere to put a palette.
    /// </summary>
    internal static void Attach(ResourceDictionary slot)
    {
        _slot = slot;
        _options = ThemeOptions.Load();
        Apply();

        if (_listening) return;
        _listening = true;

        // Windows broadcasts WM_SETTINGCHANGE with "ImmersiveColorSet" when the
        // theme changes; UserPreferenceChanged/General is the managed form of it.
        // There is no unsubscribe: this is process-lifetime, and SystemEvents is
        // torn down with the process.
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        WatchTheRegistry();
    }

    /// <summary>
    /// A second way of hearing about it, because the broadcast is not guaranteed.
    ///
    /// Only the Settings app sends WM_SETTINGCHANGE; a program that flips the
    /// theme by writing AppsUseLightTheme and leaving it at that sends nothing,
    /// and Explorer still follows because it watches the key itself. Islet's own
    /// quick panel is exactly such a program — so without this, the one switch in
    /// the app that changes the Windows theme was the one switch the app did not
    /// notice. This watches the same key Explorer does.
    /// </summary>
    private static void WatchTheRegistry()
    {
        var thread = new Thread(() =>
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
                if (key is null) return;

                while (true)
                {
                    // Blocks until something writes to the key; costs nothing in
                    // between, which a poll would not.
                    if (RegNotifyChangeKeyValue(key.Handle, false,
                            RegNotifyChangeLastSet, IntPtr.Zero, false) != 0)
                    {
                        return;
                    }

                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(Apply);
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException
                                          or UnauthorizedAccessException
                                          or IOException
                                          or ObjectDisposedException)
            {
                Log.Write($"appearance: registry watch stopped ({ex.GetType().Name})");
            }
        })
        {
            IsBackground = true,
            Name = "Islet theme watch",
        };

        thread.Start();
    }

    private const uint RegNotifyChangeLastSet = 0x00000004;

    [LibraryImport("advapi32.dll")]
    private static partial int RegNotifyChangeKeyValue(
        SafeRegistryHandle key,
        [MarshalAs(UnmanagedType.Bool)] bool watchSubtree,
        uint notifyFilter,
        IntPtr eventHandle,
        [MarshalAs(UnmanagedType.Bool)] bool asynchronous);

    /// <summary>
    /// SystemEvents raises this on its own thread, not the one the resources live
    /// on, so the exchange is pushed back to the dispatcher before it touches
    /// anything. Done inline it throws, or worse, does not.
    /// </summary>
    private static void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        // General alone is not enough. Turning high contrast on raises Accessibility,
        // and the palette behind it arrives as Color or VisualStyle, so listening for
        // General only meant the one preference change we must never miss was the one
        // we did not hear.
        if (e.Category is not (UserPreferenceCategory.General
                               or UserPreferenceCategory.Accessibility
                               or UserPreferenceCategory.Color
                               or UserPreferenceCategory.VisualStyle))
        {
            return;
        }

        // Someone who has chosen Dark outright does not want the app following the
        // Windows light switch — but high contrast is not that switch, and it
        // overrides their choice either way, so it cannot be gated on the mode.
        // While it is on, every change matters: going from one contrast theme to
        // another changes all the colours and leaves it on.
        if (_options.Mode != ThemeMode.System && !IsHighContrast && !SystemParameters.HighContrast) return;

        // Behind the messages already queued, because one of them is what tells WPF
        // that the system colours it remembers are out of date.
        var app = System.Windows.Application.Current;
        app?.Dispatcher.BeginInvoke(DispatcherPriority.Background, Apply);
    }

    /// <summary>
    /// Works out which palette is wanted and, if it is not the one already loaded,
    /// swaps it in. The early return matters more than it looks: Windows sends
    /// General for a dozen unrelated preferences, and reloading a dictionary on
    /// each one would reset every brush in the app several times a minute.
    /// </summary>
    private static void Apply()
    {
        if (_slot is null) return;

        var dark = _options.Mode switch
        {
            ThemeMode.Dark => true,
            ThemeMode.Light => false,
            _ => SystemIsDark(),
        };

        // High contrast is not a third choice alongside dark and light: it is the
        // person telling Windows that our palette is unreadable to them, so it
        // overrides the setting rather than sitting beside it. The Settings page
        // still shows what they picked, and it takes effect again the moment they
        // leave high contrast.
        var contrast = SystemParameters.HighContrast;

        // Our own palettes never change, so the same answer means nothing to do. The
        // high contrast one is copied from Windows when it is loaded, so there the
        // colours have to be the same as well, or the app keeps the previous theme's.
        var colours = contrast ? SystemColours() : string.Empty;

        if (_slot.MergedDictionaries.Count == 1 && IsDark == dark
            && IsHighContrast == contrast && colours == _systemColours)
        {
            return;
        }

        var palette = new ResourceDictionary
        {
            Source = new Uri(
                contrast ? HighContrastPalette : dark ? DarkPalette : LightPalette,
                UriKind.Relative),
        };

        _slot.MergedDictionaries.Clear();
        _slot.MergedDictionaries.Add(palette);
        IsDark = dark;
        IsHighContrast = contrast;
        _systemColours = colours;

        DarkTitleBar.Dark = dark;
        RepaintFrames();

        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Every system colour Theme.HighContrast.xaml takes, as one comparable value.</summary>
    private static string SystemColours() => string.Join(' ',
        SystemColors.WindowColor, SystemColors.WindowTextColor, SystemColors.ControlColor,
        SystemColors.ControlTextColor, SystemColors.ControlDarkColor, SystemColors.HighlightColor, SystemColors.HighlightTextColor,
        SystemColors.HotTrackColor, SystemColors.GrayTextColor, SystemColors.ActiveBorderColor);

    /// <summary>
    /// Tells DWM about the frames of windows that are already open.
    ///
    /// The client area follows the palette on its own; the title bar does not,
    /// because Windows draws it and only reads the attribute when it is set. Every
    /// open window is told, not only the three that set it when they are created:
    /// a window that has never set it is following the Windows theme, which is
    /// wrong as soon as the appearance setting is "always dark" or "always light".
    /// Setting it to the palette just loaded is right in all three cases.
    /// </summary>
    private static void RepaintFrames()
    {
        var app = System.Windows.Application.Current;
        if (app is null) return;

        foreach (Window window in app.Windows)
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle != IntPtr.Zero) DarkTitleBar.Apply(handle);
        }
    }

    /// <summary>
    /// QuickActions already reads AppsUseLightTheme to offer the switch in the
    /// quick panel; this asks the same question of the same key rather than
    /// keeping a second opinion about what Windows is set to.
    /// </summary>
    private static bool SystemIsDark()
    {
        try
        {
            return QuickActions.IsDarkMode();
        }
        catch (Exception ex) when (ex is System.Security.SecurityException
                                      or UnauthorizedAccessException
                                      or IOException)
        {
            Log.Write($"appearance: could not read the Windows theme ({ex.GetType().Name}), assuming dark");
            return true;
        }
    }
}

/// <summary>
/// The slot the palette sits in. App.xaml merges one of these ahead of Theme.xaml,
/// and it stays in Application.Resources for the life of the process while its own
/// contents are exchanged underneath — so the merged-dictionary list never changes
/// shape and nothing else in the app has to know a swap happened.
/// </summary>
[SuppressMessage("Design", "CA1010:Generic interface should also be implemented",
    Justification = "ResourceDictionary is the type WPF requires here, and it is the one " +
                    "bringing ICollection along. Adding a generic collection interface to a " +
                    "dictionary WPF itself enumerates would be noise over a type that exists " +
                    "only to be named once in App.xaml.")]
public sealed class ThemeResources : ResourceDictionary
{
    public ThemeResources() => Theme.Attach(this);
}
