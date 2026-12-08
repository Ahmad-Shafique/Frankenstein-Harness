using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Harness.Core;
using Harness.Desktop;

/// <summary>
/// Renders Conversation, Run Activity, and Accepted Plan lists with per-run incremental replay
/// so switching between active and archived sessions never collides sequence numbers or loses
/// scroll/focus state.
/// </summary>
internal sealed class WorkspaceTimeline : Grid
{
    private readonly ListBox conversation = NewList("Conversation");
    private readonly ListBox activity = NewList("Run activity");
    private readonly ListBox plan = NewList("Accepted plan");
    private readonly SessionReplayTracker replayTracker = new();
    private readonly Dictionary<Guid, List<RunEvent>> cachedEvents = [];
    private Guid? displayedRunId;
    private int renderedEventCount;
    private string[] planRows = [];

    public Control ConversationControl => conversation;
    public Control ActivityControl => activity;
    public Control PlanControl => plan;
    public string ActiveView { get; private set; } = "Conversation";

    public WorkspaceTimeline()
    {
        Children.Add(conversation);
        Children.Add(activity);
        Children.Add(plan);
        Show("Conversation");
    }

    public int CursorFor(Guid runId) => replayTracker.CursorFor(runId);

    public void ApplyTheme(ThemePalette next)
    {
        Resources[M4NativeTheme.TextBrushKey] = next.Text;
        conversation.Foreground = next.Text;
        activity.Foreground = next.Text;
        plan.Foreground = next.Text;
    }

    public void Show(string view)
    {
        ActiveView = view;
        conversation.Visibility = view == "Conversation" ? Visibility.Visible : Visibility.Collapsed;
        activity.Visibility = view == "Activity" ? Visibility.Visible : Visibility.Collapsed;
        plan.Visibility = view == "Plan" ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ShowEmpty(string message)
    {
        displayedRunId = null;
        renderedEventCount = 0;
        planRows = [];
        conversation.Items.Clear();
        activity.Items.Clear();
        plan.Items.Clear();
        conversation.Items.Add(Text(message));
        activity.Items.Add(Text("No activity recorded yet."));
        plan.Items.Add(Text("Waiting for an accepted plan."));
    }

    public void UpdateSession(Guid runId, RunEvent[] fullEvents, PlannedTask[]? tasks, bool updatePlan)
    {
        var switched = displayedRunId != runId;
        var replay = new SessionEventReplay(runId, fullEvents, fullEvents.Length, Archived: false);
        var fresh = replayTracker.Apply(replay);

        if (!cachedEvents.TryGetValue(runId, out var history))
        {
            history = [];
            cachedEvents[runId] = history;
        }
        foreach (var item in fresh)
            history.Add(item);

        if (switched)
        {
            displayedRunId = runId;
            renderedEventCount = 0;
            conversation.Items.Clear();
            activity.Items.Clear();
            plan.Items.Clear();
            planRows = [];
        }

        if (history.Count > renderedEventCount)
        {
            var followActivity = AtEnd(activity);
            var followConversation = AtEnd(conversation);
            foreach (var item in history.Skip(renderedEventCount))
            {
                var targetTag = string.IsNullOrEmpty(item.Target) ? "" : $" [{item.Target}]";
                activity.Items.Add(Text($"{item.Number}. {item.Kind}{targetTag} · {item.Text}"));
                AppendConversationItem(item);
            }
            renderedEventCount = history.Count;
            if (followActivity && activity.Items.Count > 0) activity.ScrollIntoView(activity.Items[^1]);
            if (followConversation && conversation.Items.Count > 0) conversation.ScrollIntoView(conversation.Items[^1]);
        }

        if (updatePlan || switched)
            UpdatePlan(history, tasks);
    }

    public void Update(FixtureRun run, PlannedTask[]? tasks, bool updatePlan) =>
        UpdateSession(run.Id, run.Events, tasks, updatePlan);

    private void AppendConversationItem(RunEvent item)
    {
        if (item.Kind == "Goal")
            conversation.Items.Add(Text($"Goal\n{item.Text}", boldHeader: true));
        else if (item.Kind == "Direction recorded")
        {
            var recipient = string.IsNullOrEmpty(item.Target) ? "planner" : item.Target;
            conversation.Items.Add(Text($"You -> {recipient}\n{item.Text}"));
        }
        else if (item.Kind == "Plan accepted")
            conversation.Items.Add(Text($"Planner\nAccepted {item.Text}."));
        else if (item.Kind is "Model switch queued" or "Model switch applied")
        {
            var target = string.IsNullOrEmpty(item.Target) ? "role" : item.Target;
            conversation.Items.Add(Text($"{item.Kind} ({target})\n{item.Text}"));
        }
        else if (item.Kind is "Planning policy" or "Delivery target" or "Automatic worker limit" or "Task effort estimate" or "Coding")
            conversation.Items.Add(Text($"{item.Kind}\n{item.Text}"));
    }

    private void UpdatePlan(IReadOnlyList<RunEvent> events, PlannedTask[]? tasks)
    {
        var rows = (tasks ?? []).Select(task =>
        {
            var integrated = events.Any(item =>
                (item.Kind == "Task integration published" && item.Target == task.Id) ||
                (item.Kind == "Coding" && item.Text.StartsWith($"integrated {task.Id} ", StringComparison.Ordinal)));
            var started = events.Any(item => item.Kind == "Coding" &&
                item.Text.StartsWith($"started {task.Id} ", StringComparison.Ordinal));
            var status = integrated ? "Integrated" : started ? "Started" : "Waiting";
            var dependency = task.Prerequisites.Count == 0 ? "" : $" · after {string.Join(", ", task.Prerequisites)}";
            var revisedRemaining = started || events.Any(item => item.Kind == "Task effort estimate" && item.Target == task.Id);
            var estimate = task.EstimatedMinutes is { } minutes
                ? revisedRemaining ? $" · {minutes} min remaining" : $" · {minutes} min estimated"
                : "";
            return $"{task.Id} · {status}{dependency}{estimate}\n{task.Outcome}\nCheck: {task.Acceptance}";
        }).ToArray();
        if (rows.Length == 0) rows = ["Waiting for an accepted plan."];
        if (rows.SequenceEqual(planRows)) return;
        planRows = rows;
        plan.Items.Clear();
        foreach (var row in rows)
        {
            var lane = new DockPanel();
            if (tasks is { Length: > 0 })
            {
                var icon = Avatar("worker-robot.png", 34);
                icon.Margin = new Thickness(0, 0, 9, 0);
                lane.Children.Add(icon);
            }
            lane.Children.Add(Text(row));
            plan.Items.Add(lane);
        }
    }

    public static Image Avatar(string file, int size) => new()
    {
        Width = size, Height = size, Stretch = Stretch.UniformToFill,
        Source = new BitmapImage(new Uri($"pack://application:,,,/Assets/{file}"))
    };

    private static ListBox NewList(string name)
    {
        var list = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        AutomationProperties.SetName(list, name);
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        return list;
    }

    private static TextBlock Text(string text, bool boldHeader = false)
    {
        var block = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(4, 6, 4, 6),
            FontWeight = boldHeader ? FontWeights.SemiBold : FontWeights.Normal
        };
        block.SetResourceReference(TextBlock.ForegroundProperty, M4NativeTheme.TextBrushKey);
        return block;
    }

    private static bool AtEnd(DependencyObject control)
    {
        if (control is ScrollViewer scroll) return scroll.ScrollableHeight - scroll.VerticalOffset < 1;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(control); index++)
            if (!AtEnd(VisualTreeHelper.GetChild(control, index))) return false;
        return true;
    }
}
