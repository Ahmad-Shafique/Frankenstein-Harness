using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Harness.Core;

internal sealed class WorkspaceTimeline : Grid
{
    private readonly ListBox conversation = NewList("Conversation");
    private readonly ListBox activity = NewList("Run activity");
    private readonly ListBox plan = NewList("Accepted plan");
    private Guid? runId;
    private int eventCount;
    private string[] planRows = [];

    public WorkspaceTimeline()
    {
        Children.Add(conversation);
        Children.Add(activity);
        Children.Add(plan);
        Show("Conversation");
    }

    public void Show(string view)
    {
        conversation.Visibility = view == "Conversation" ? Visibility.Visible : Visibility.Collapsed;
        activity.Visibility = view == "Activity" ? Visibility.Visible : Visibility.Collapsed;
        plan.Visibility = view == "Plan" ? Visibility.Visible : Visibility.Collapsed;
    }

    public void Update(FixtureRun run, PlannedTask[]? tasks, bool updatePlan)
    {
        if (runId != run.Id)
        {
            runId = run.Id;
            eventCount = 0;
            conversation.Items.Clear();
            activity.Items.Clear();
            plan.Items.Clear();
            planRows = [];
        }

        if (run.Events.Length > eventCount)
        {
            var followActivity = AtEnd(activity);
            var followConversation = AtEnd(conversation);
            foreach (var item in run.Events.Skip(eventCount))
            {
                activity.Items.Add(Text($"{item.Number}. {item.Kind} · {item.Text}"));
                if (item.Kind is "Goal" or "Direction recorded")
                    conversation.Items.Add(Text($"You\n{item.Text}"));
                else if (item.Kind == "Plan accepted")
                    conversation.Items.Add(Text($"Planner\nAccepted {item.Text}."));
                else if (item.Kind is "Planning policy" or "Delivery target" or "Automatic worker limit" or "Task effort estimate")
                    conversation.Items.Add(Text($"{item.Kind}\n{item.Text}"));
            }
            eventCount = run.Events.Length;
            if (followActivity && activity.Items.Count > 0) activity.ScrollIntoView(activity.Items[^1]);
            if (followConversation && conversation.Items.Count > 0) conversation.ScrollIntoView(conversation.Items[^1]);
        }

        if (!updatePlan) return;
        var rows = (tasks ?? []).Select(task =>
        {
            var integrated = run.Events.Any(item =>
                (item.Kind == "Task integration published" && item.Target == task.Id) ||
                (item.Kind == "Coding" && item.Text.StartsWith($"integrated {task.Id} ", StringComparison.Ordinal)));
            var started = run.Events.Any(item => item.Kind == "Coding" &&
                item.Text.StartsWith($"started {task.Id} ", StringComparison.Ordinal));
            var status = integrated ? "Integrated" : started ? "Started" : "Waiting";
            var dependency = task.Prerequisites.Count == 0 ? "" : $" · after {string.Join(", ", task.Prerequisites)}";
            var revisedRemaining = started || run.Events.Any(item => item.Kind == "Task effort estimate" && item.Target == task.Id);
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
        var list = new ListBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(list, name);
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        return list;
    }

    private static TextBlock Text(string text) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 6, 2, 6)
    };

    private static bool AtEnd(DependencyObject control)
    {
        if (control is ScrollViewer scroll) return scroll.ScrollableHeight - scroll.VerticalOffset < 1;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(control); index++)
            if (!AtEnd(VisualTreeHelper.GetChild(control, index))) return false;
        return true;
    }
}
