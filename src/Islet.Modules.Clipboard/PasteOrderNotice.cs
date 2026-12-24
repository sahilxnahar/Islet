// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Clipboard;

/// <summary>
/// The small control in the corner while things are collected and pasted in order. It never
/// takes the keyboard, so its buttons paste into the window that somebody is in. It has
/// numbers and no contents: it is on the screen while people share theirs.
/// </summary>
internal sealed class PasteOrderNotice : CornerNotice
{
    private readonly PasteOrder _order;
    private readonly StackPanel _panel;
    private readonly Func<string> _nextKey;
    private readonly TextBlock _title = Look.Text(string.Empty, size: TypeScale.Subtitle);
    private readonly TextBlock _hint = Look.Text(string.Empty, "Muted", Look.Secondary);

    // Not a colour alone: it says in words that something was left out.
    private readonly TextBlock _message = Look.Text(string.Empty, "Warn", Look.Secondary);
    private readonly Button _next;
    private readonly Button _all;
    private readonly Button _back;
    private readonly Button _cancel;

    /// <param name="order">What is shown.</param>
    /// <param name="nextKey">The shortcut for the next one, or nothing.</param>
    /// <param name="paste">Pastes the next one, or with true all of them.</param>
    internal PasteOrderNotice(PasteOrder order, Func<string> nextKey, Action<bool> paste)
        : this(order, nextKey, paste, new StackPanel())
    {
    }

    private PasteOrderNotice(PasteOrder order, Func<string> nextKey, Action<bool> paste, StackPanel panel)
        : base("Islet: paste in order", panel, 412)
    {
        (_order, _nextKey, _panel) = (order, nextKey, panel);

        _next = Look.Button("Paste next", "Paste the next one", () => paste(false), primary: true);
        _all = Look.Button("Paste all", "Paste all that are left, one per line", () => paste(true));
        _all.ToolTip = "All that are left, one per line";
        _back = Look.Button("Back one", "Go back one, so that the next paste is the last one again", order.Back);
        _cancel = Look.Button("Cancel", "Cancel, and forget what was collected", order.Cancel);
        foreach (var button in new[] { _next, _all, _back, _cancel }) button.Margin = new Thickness(0, Space.Sm, Space.Sm, 0);

        _hint.Margin = _message.Margin = new Thickness(0, Space.Sm, 0, 0);
        _panel.Children.Add(_title);
        _panel.Children.Add(_hint);
        _panel.Children.Add(_message);
        _panel.Children.Add(new WrapPanel { Margin = new Thickness(0, Space.Sm, -Space.Sm, 0), Children = { _next, _all, _back, _cancel } });
        Refresh();
    }

    internal void Refresh()
    {
        var key = _nextKey();
        Look.Say(_title, _order switch
        {
            { Collecting: true, Count: 0 } => "Collecting copies",
            { Collecting: true, Count: var n } => $"Collecting copies: {n} so far",
            { Ended: true, Count: 1 } => "Pasted",
            { Ended: true, Count: var n } => $"All {n} pasted",
            { Left: 1 } => "One left to paste",
            { Left: var n } => $"{n} left to paste",
        });

        _hint.Text = _order switch
        {
            { Collecting: true, Count: 0 } => "Copy things as you always do, in the order you want to paste them.",
            { Ended: true } => "This closes by itself.",
            { At: 0 } => key.Length > 0 ? $"Go to where they belong and press {key} for each one." : "Go to where they belong and press Paste next for each one.",
            { At: var at, Count: var n } => $"Number {at + 1} of {n} is next.",
        };

        Look.Say(_message, _order.Message);
        _next.IsEnabled = _all.IsEnabled = _order.Left > 0;
        _back.IsEnabled = _order.At > 0;
        _cancel.Content = _order.Ended ? "Close" : "Cancel";
        AutomationProperties.SetName(_cancel, _order.Ended ? "Close, and forget what was collected" : "Cancel, and forget what was collected");
    }
}
