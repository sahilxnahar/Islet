// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Islet.Modules.Snap;

/// <summary>One tab, as the strip draws it.</summary>
/// <param name="Hwnd">The window it stands for.</param>
/// <param name="Title">Its title, trimmed by the template when there is no room.</param>
/// <param name="IsActive">True for the one window of the group that is on screen.</param>
internal sealed record TabItem(IntPtr Hwnd, string Title, bool IsActive)
{
    /// <summary>
    /// The tab in words, for a screen reader.
    ///
    /// <para>Which tab is the active one is carried on screen by nothing but a
    /// change of background colour, so it has to be said here or it is not said
    /// at all. The alternative — no name — gets the record's ToString, which
    /// reads the window handle out as a bare number.</para>
    /// </summary>
    /// <remarks>
    /// Public on purpose: a WPF binding cannot reach an internal property, and
    /// fails silently when it tries. The type staying internal is fine.
    /// </remarks>
    public string Spoken => IsActive ? $"{Title}, the window in front" : Title;
}

/// <summary>
/// The strip of tabs above a group of windows.
///
/// It is a window of ours sitting over the top of the group's rectangle, and it
/// is carefully built not to behave like a window: <c>WS_EX_NOACTIVATE</c> so
/// that clicking a tab never takes the keyboard, <c>WS_EX_TOOLWINDOW</c> so it is
/// not in the task bar or in Alt+Tab or in Islet's own switcher, and topmost so
/// it stays above the window it is labelling.
///
/// It is never parented to anything and nothing is ever parented to it. See
/// <see cref="TabGroup"/>.
/// </summary>
public partial class TabStripWindow : Window
{
    private readonly TabGroup _group;

    /// <summary>
    /// Follows the group's windows: their titles change as documents are opened
    /// and saved, and a strip showing what a window was called a minute ago is
    /// worse than no strip.
    /// </summary>
    private readonly DispatcherTimer _refresh;

    internal TabStripWindow(TabGroup group)
    {
        _group = group ?? throw new ArgumentNullException(nameof(group));

        InitializeComponent();

        _refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _refresh.Tick += (_, _) => Rebuild();

        _group.Changed += OnGroupChanged;

        // Counted so that a check which clicks a real tab and sees nothing happen
        // can say which half of the path broke: whether the click reached this
        // window at all, or reached it and landed between the tabs.
        PreviewMouseLeftButtonUp += (_, _) => MouseUpsSeen++;

        Closed += (_, _) =>
        {
            _refresh.Stop();
            _group.Changed -= OnGroupChanged;
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Overlay.MakeNeverActivated(this);
    }

    /// <summary>The tabs on screen now. For the harness.</summary>
    internal IReadOnlyList<TabItem> Items => (IReadOnlyList<TabItem>)(Tabs.ItemsSource ?? Array.Empty<TabItem>());

    /// <summary>How many mouse-ups this window has seen at all. For the harness.</summary>
    internal int MouseUpsSeen { get; private set; }

    /// <summary>The window of the last tab that was clicked. For the harness.</summary>
    internal IntPtr LastTabClicked { get; private set; }

    /// <summary>Shows the strip over the group and starts following it.</summary>
    internal void Follow()
    {
        Rebuild();

        if (!IsVisible) Show();

        Overlay.PlaceAt(this, _group.StripArea);
        _refresh.Start();
    }

    internal void Unfollow()
    {
        _refresh.Stop();
        if (IsVisible) Hide();
    }

    private void OnGroupChanged(object? sender, EventArgs e)
    {
        Rebuild();
        if (IsVisible) Overlay.PlaceAt(this, _group.StripArea);
    }

    private void Rebuild()
    {
        var items = new List<TabItem>();

        foreach (var hwnd in _group.Members)
        {
            var title = WindowList.TitleOf(hwnd);
            items.Add(new TabItem(hwnd, title.Length > 0 ? title : "Untitled", hwnd == _group.Active));
        }

        Tabs.ItemsSource = items;

        if (items.Count == 0) Unfollow();
    }

    // ---- clicks ----

    private void OnTabClicked(object sender, MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        if (sender is not FrameworkElement { DataContext: TabItem tab }) return;

        LastTabClicked = tab.Hwnd;

        // Raised, not activated. The strip itself never has the keyboard, so there
        // is nothing to hand on, and stealing it from whatever does would be a
        // surprise nobody asked for by clicking a tab.
        _group.Activate(tab.Hwnd, giveFocus: false);
        e.Handled = true;
    }

    private void OnTabRemoveClicked(object sender, MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        if (sender is not FrameworkElement { DataContext: TabItem tab }) return;

        _group.Remove(tab.Hwnd);
        e.Handled = true;
    }
}
