// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Agents;

/// <summary>
/// One card per agent: which one, where it was started, how long it has been
/// running, what it is using, and whether anything is happening.
///
/// Polling, and only while the page is visible. The app's other live pages have
/// the same rule and the mixer has the scar that produced it — a tick that kept
/// enumerating audio sessions over COM for the rest of the session behind a window
/// nobody could see. Three seconds is slow enough to cost nothing at rest and fast
/// enough that "busy" means now.
///
/// Written in code rather than XAML because the page is a list of a length nobody
/// knows, rebuilt in place as agents come and go.
/// </summary>
internal sealed class AgentsView : UserControl
{
    private readonly AgentScan _scan = new();
    private readonly DispatcherTimer _tick;
    private readonly StackPanel _cards = new();
    private readonly TextBlock _summary = new();

    private readonly Dictionary<int, AgentCard> _byProcess = [];

    internal AgentsView()
    {
        var root = new StackPanel { Margin = new Thickness(0, 0, 0, 24) };

        root.Children.Add(new TextBlock { Text = "RUNNING NOW", Style = Find("Heading") });
        _summary.Style = Find("Hint");
        _summary.TextWrapping = TextWrapping.Wrap;
        _summary.Margin = new Thickness(0, 4, 0, 12);
        root.Children.Add(_summary);

        root.Children.Add(_cards);
        root.Children.Add(PrivacyNote());

        Content = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = root,
        };

        _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _tick.Tick += (_, _) => Refresh();

        // The page is kept alive and hidden rather than thrown away, so without
        // this the scan would keep running for the rest of the session behind a
        // page nobody is looking at.
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) { Refresh(); _tick.Start(); }
            else _tick.Stop();
        };

        Unloaded += (_, _) => _tick.Stop();
    }

    private static Border PrivacyNote()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "WHAT THIS READS", Style = Find("Heading") });
        panel.Children.Add(Hint(
            "The list of running processes, and for the handful that might be an agent, the " +
            "folder it was started in. Nothing else — no transcript, no log file, and no part " +
            "of the command line beyond working out which program it is."));
        panel.Children.Add(Hint(
            "Command lines routinely carry an API key or a token as a flag, so none of one is " +
            "ever kept. The most one is ever used for is deciding which program this is, and " +
            "all that survives that is the name above."));
        panel.Children.Add(Hint(
            "\"Busy\" is a proxy. It means the process has used processor time over the last " +
            "few seconds, which is what working usually looks like — but an agent waiting on a " +
            "slow reply from a server is working and will read as idle."));

        return new Border { Style = Find("Card"), Child = panel };
    }

    private void Refresh()
    {
        IReadOnlyList<AgentProcess> agents;
        try
        {
            agents = _scan.Scan();
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException)
        {
            Core.Log.Write("agents: scan failed — " + ex.Message);
            _summary.Text = "The process list could not be read.";
            return;
        }

        _summary.Text = Describe(agents);

        // Cards are updated in place rather than rebuilt, so that a page open while
        // four agents work does not throw away and remake four visual trees every
        // three seconds.
        var live = new HashSet<int>();

        for (var i = 0; i < agents.Count; i++)
        {
            var agent = agents[i];
            live.Add(agent.ProcessId);

            if (!_byProcess.TryGetValue(agent.ProcessId, out var card))
            {
                card = new AgentCard(agent);
                _byProcess[agent.ProcessId] = card;
                _cards.Children.Add(card.Root);
            }

            card.Update(agent);

            // Keep the visual order matching the scan's, which is oldest first.
            var at = _cards.Children.IndexOf(card.Root);
            if (at != i && at >= 0 && i < _cards.Children.Count)
            {
                _cards.Children.Remove(card.Root);
                _cards.Children.Insert(i, card.Root);
            }
        }

        var gone = new List<int>();
        foreach (var pid in _byProcess.Keys)
        {
            if (!live.Contains(pid)) gone.Add(pid);
        }

        foreach (var pid in gone)
        {
            _cards.Children.Remove(_byProcess[pid].Root);
            _byProcess.Remove(pid);
        }
    }

    private static string Describe(IReadOnlyList<AgentProcess> agents)
    {
        if (agents.Count == 0)
        {
            return "No coding agents are running. Claude Code, Codex, Copilot CLI, Aider, " +
                   "Gemini CLI, Cursor Agent and OpenCode are the ones Islet knows by name.";
        }

        var busy = 0;
        foreach (var agent in agents)
        {
            if (agent.Busy) busy++;
        }

        var count = agents.Count.ToString(CultureInfo.CurrentCulture);
        var what = agents.Count == 1 ? "agent" : "agents";

        return busy == 0
            ? $"{count} {what} running, none of them doing anything right now."
            : $"{count} {what} running, {busy.ToString(CultureInfo.CurrentCulture)} of them busy.";
    }

    /// <summary>
    /// One agent's card, kept so that a refresh writes new text into the same
    /// controls instead of building new ones.
    /// </summary>
    private sealed class AgentCard
    {
        private readonly TextBlock _title = new();
        private Button? _front;
        private readonly TextBlock _folder = new();
        private readonly TextBlock _numbers = new();
        private readonly Border _state = new();
        private readonly TextBlock _stateText = new();
        private readonly Ellipse _dot = new()
        {
            Width = 7,
            Height = 7,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        private int _processId;

        internal Border Root { get; }

        internal AgentCard(AgentProcess agent)
        {
            _processId = agent.ProcessId;

            var header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _title.FontSize = TypeScale.Body;
            _title.FontWeight = FontWeights.SemiBold;
            _title.VerticalAlignment = VerticalAlignment.Center;
            _title.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(_title, 0);
            header.Children.Add(_title);

            var badge = new StackPanel { Orientation = Orientation.Horizontal };
            badge.Children.Add(_dot);
            _stateText.FontSize = TypeScale.Caption;
            _stateText.VerticalAlignment = VerticalAlignment.Center;
            badge.Children.Add(_stateText);

            _state.Child = badge;
            _state.CornerRadius = new CornerRadius(9);
            _state.Padding = new Thickness(8, 4, 12, 4);
            _state.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_state, 1);
            header.Children.Add(_state);

            _folder.Style = Find("Hint");
            _folder.Margin = new Thickness(0, 8, 0, 0);
            _folder.TextTrimming = TextTrimming.CharacterEllipsis;

            _numbers.Style = Find("Hint");
            _numbers.Margin = new Thickness(0, 4, 0, 0);

            var body = new StackPanel();
            body.Children.Add(header);
            body.Children.Add(_folder);
            body.Children.Add(_numbers);

            var front = new Button
            {
                Content = "Bring its window to the front",
                Style = Find("GhostButton"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 12, 0, 0),
            };
            front.Click += (_, _) => BringForward(front);
            _front = front;
            body.Children.Add(front);

            Root = new Border { Style = Find("Card"), Child = body, Cursor = Cursors.Arrow };
            Update(agent);
        }

        internal void Update(AgentProcess agent)
        {
            _processId = agent.ProcessId;

            _title.Text = agent.Name + "  ·  pid " +
                          agent.ProcessId.ToString(CultureInfo.CurrentCulture);

            // Printed, the button sits inside its own card and "its window" is clear.
            // Heard, eight cards give eight buttons all saying the same sentence, so
            // the spoken name carries the agent. The process id goes in because
            // several of these are usually called the same thing.
            if (_front is not null)
            {
                AutomationProperties.SetName(
                    _front,
                    "Bring " + agent.Name + ", process " +
                    agent.ProcessId.ToString(CultureInfo.CurrentCulture) +
                    ", to the front");
            }

            _folder.Text = agent.WorkingDirectory is { Length: > 0 } folder
                ? folder
                : "Its folder could not be read.";

            _numbers.Text = string.Join("   ·   ",
                "running " + AgentActivity.Elapsed(agent.Age),
                "cpu " + AgentActivity.Cpu(agent.CpuPercent),
                AgentActivity.Memory(agent.MemoryBytes));

            // "Looks busy", not "busy". The reading is processor time over a few
            // seconds and the page should not pretend to know more than that.
            _stateText.Text = agent.Busy ? "looks busy" : "idle";
            _state.SetResourceReference(Border.BackgroundProperty, agent.Busy ? "AccentSoft" : "Sunken");
            _stateText.SetResourceReference(TextBlock.ForegroundProperty, agent.Busy ? "Ink" : "Faint");
            _dot.SetResourceReference(Shape.FillProperty,
                agent.Busy ? "Good" : "Dimmer");
        }

        private void BringForward(Button button)
        {
            if (AgentScan.BringToFront(_processId)) return;

            // A console process in a tab of Windows Terminal has no window of its
            // own, and there is no supported way from here to the tab that holds
            // it. Saying so on the button beats a button that silently does
            // nothing.
            button.Content = "It has no window of its own — look in your terminal's tabs";
            button.IsEnabled = false;
        }
    }

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        Style = Find("Hint"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 8, 0, 0),
    };

    private static System.Windows.Style? Find(string key) =>
        Application.Current?.TryFindResource(key) as System.Windows.Style;
}
