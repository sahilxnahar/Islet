// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.FolderRules;

/// <summary>
/// What was tidied just now, in the bottom corner, with a way back. One window, and what it says
/// last is what its button undoes. It goes by itself; the page keeps everything.
/// </summary>
internal sealed class FolderNotice : CornerNotice
{
    private static readonly TimeSpan Stays = TimeSpan.FromSeconds(12), StaysForQuestion = TimeSpan.FromSeconds(30);

    private readonly TextBlock _text;
    private readonly Button _undo;
    private readonly Button? _open;
    private readonly DispatcherTimer _leave;
    private Run? _run;

    internal FolderNotice(Action<Run> undo, Action? open)
        : this(undo, open, Look.Text(""), new WrapPanel { Margin = new Thickness(0, Space.Md, 0, 0) })
    {
    }

    private FolderNotice(Action<Run> undo, Action? open, TextBlock text, WrapPanel buttons)
        : base(Tr("Islet: folder rules"), new StackPanel { Children = { text, buttons } }, 360)
    {
        _text = text;
        _undo = Look.Button(Tr("Undo"), Tr("Put these files back"), () =>
        {
            if (_run is not { } run) return;
            _run = null;
            undo(run);
        });
        buttons.Children.Add(_undo);
        if (open is not null)
        {
            _open = Look.Button(Tr("Look at them"), Tr("Open the page with the folder rules"), () =>
            {
                Close();
                open();
            }, primary: true);
            buttons.Children.Add(_open);
        }

        buttons.Children.Add(Look.Button(Tr("Close"), Tr("Close this notice"), Close));
        _leave = new DispatcherTimer(DispatcherPriority.Background);
        _leave.Tick += (_, _) =>
        {
            if (!IsMouseOver) Close();
        };
        Closed += (_, _) => _leave.Stop();
    }

    /// <param name="run">What the button undoes, or null for a question or an answer.</param>
    internal void Say(string text, Run? run)
    {
        _run = run;
        _undo.Visibility = run is null ? Visibility.Collapsed : Visibility.Visible;
        if (_open is not null) _open.Visibility = run is null ? Visibility.Visible : Visibility.Collapsed;
        _text.Text = text;
        Dispatcher.BeginInvoke(() => Look.Announce(_text, AutomationLiveSetting.Polite));

        // As long again for the new one.
        _leave.Stop();
        _leave.Interval = run is null ? StaysForQuestion : Stays;
        _leave.Start();
    }
}
