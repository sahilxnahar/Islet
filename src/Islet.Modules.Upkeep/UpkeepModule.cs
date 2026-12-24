// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Controls;
using Islet.Core;

namespace Islet.Modules.Upkeep;

/// <summary>
/// Disk cleanup that does not lie, and a face for winget.
///
/// Two jobs that have nothing in common except when you do them: once in a while,
/// when the disk is full or the apps are old. They share a page because they share
/// an occasion.
///
/// Off until switched on. It deletes files when asked to, and nothing that deletes
/// files should arrive switched on — but note that it is off for a weaker reason
/// than most: even running, this module does nothing at all until somebody presses
/// a button, twice.
/// </summary>
public sealed partial class UpkeepModule : IModule, IWorkspaceModule, IConfigurableModule
{
    private bool _running;

    public string Id => "upkeep";

    public string Name => "Upkeep";

    public string Description =>
        "Find what is safe to delete, see the real sizes, and keep your apps up to date.";

    /// <summary>
    /// Always available. The cleanup half works on any Windows this suite supports,
    /// and the updates half explains winget's absence on its own page rather than
    /// greying out a module that is half useful without it.
    /// </summary>
    public bool IsAvailable => true;

    public string? UnavailableReason => null;

    /// <summary>
    /// Off on a fresh install. It is a module that deletes things, and a first run
    /// should offer nothing of the sort unasked.
    /// </summary>
    public bool EnabledByDefault => false;

    public void Start()
    {
        if (_running) return;
        _running = true;

        // Nothing is built here. The pages cost their whole visual tree and the
        // cleanup page a runner, and most sessions never open either.
        Log.Write(WingetRunner.IsAvailable
            ? "upkeep: started, winget found"
            : "upkeep: started, no winget");
    }

    public void Stop() => _running = false;

    /// <summary>A broom.</summary>
    public string Glyph => "\uE74D";

    public object CreateWorkspaceView() =>
        _running
            ? new UpkeepWorkspaceView()
            : new TextBlock
            {
                Text = "Switch Upkeep on to use it.",
                Margin = new Thickness(2, 4, 0, 0),
            };

    public object CreateSettingsView() => new UpkeepSettingsView();
}

/// <summary>
/// The settings page, which has no settings.
///
/// That is deliberate and it is worth a page of its own to say so. Everything this
/// module does is decided at the moment it is done, on a page that has measured
/// what it is about to touch — there is no schedule, no "clean at startup", no
/// remembered selection and no automatic anything. A cleaner with a schedule is a
/// cleaner that deletes something while you are not looking at the list.
/// </summary>
internal sealed class UpkeepSettingsView : UserControl
{
    internal UpkeepSettingsView()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "NOTHING TO SET", Style = Find("Heading") });
        panel.Children.Add(Hint(
            "Upkeep has no options here, no schedule and nothing that runs by itself. It " +
            "acts only when you are looking at the list, after it has measured what it is " +
            "about to touch, and the cleanup and uninstall pages forget what you ticked as " +
            "soon as you leave."));
        panel.Children.Add(Hint(
            "The one thing it remembers is the retention rules on the chat downloads page, " +
            "which are set there rather than here. Remembering them is safe because they " +
            "still cannot run on their own: a rule means \"this is what I would like " +
            "removed when I press the button\", and there is no button anywhere that " +
            "presses itself."));

        var what = new StackPanel();
        what.Children.Add(new TextBlock { Text = "WHAT IT WILL NOT DO", Style = Find("Heading") });
        what.Children.Add(Hint(
            "No memory cleaner. Emptying a program's working set pushes its pages out to " +
            "disk and they fault straight back in — the graph falls and the machine gets " +
            "slower. It is the headline feature of most tools like this one."));
        what.Children.Add(Hint(
            "No registry cleaning, no \"system junk\", and no looking through your folders " +
            "for things that seem temporary. Only a written-down list of folders, each one " +
            "checked before it is touched."));
        what.Children.Add(Hint(
            "Nothing is deleted by age except on the chat downloads page, and there only " +
            "inside a named folder that one messaging app created and fills, under a rule " +
            "you switched on, after a list of every file it would take. Everything it " +
            "removes goes to the Recycle Bin; a file that will not go there is left alone " +
            "and named rather than deleted another way."));
        what.Children.Add(Hint(
            "No administrator rights, and nothing that quietly asks for them. Several of " +
            "the largest things on a Windows drive need them — the component store, the " +
            "Delivery Optimization cache, finished Windows Update downloads — and the disk " +
            "page measures those, says so, and prints Windows' own command for you to run " +
            "yourself. It does not run the command and it does not delete by hand instead."));
        what.Children.Add(Hint(
            "No deleting inside your own code folders. Build output is often the largest " +
            "thing on a developer's drive and the disk page measures it to the folder — but " +
            "Projects, source, repos, git, dev, Documents and Desktop are refused by the " +
            "allowlist, so there is no box on that row and no button that would make one."));

        var root = new StackPanel { Margin = new Thickness(0, 0, 0, 24) };
        root.Children.Add(new Border { Style = Find("Card"), Child = panel });
        root.Children.Add(new Border { Style = Find("Card"), Child = what });

        Content = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = root,
        };
    }

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        Style = Find("Hint"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 4, 0, 0),
    };

    private static System.Windows.Style? Find(string key) =>
        Application.Current?.TryFindResource(key) as System.Windows.Style;
}
