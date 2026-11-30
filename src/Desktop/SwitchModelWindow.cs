using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Harness.Core;
using Harness.Infrastructure;

internal sealed class SwitchModelWindow : Window
{
    public string? ResultMessage { get; private set; }

    public SwitchModelWindow(
        Window owner,
        string pipe,
        Guid runId,
        bool readOnly,
        ModelRoute[] routes,
        PlannedTask[]? plan,
        Dictionary<string, ModelBinding>? bindings)
    {
        Owner = owner;
        Title = "Switch model";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock
        {
            Text = $"Run {runId:D}",
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        });

        var targets = BuildTargets(plan, bindings);
        var targetPicker = new ComboBox { ItemsSource = targets, SelectedIndex = 0, Margin = new Thickness(0, 2, 0, 8) };
        AutomationProperties.SetName(targetPicker, "Model switch target");
        panel.Children.Add(new Label { Content = "Target (planner, reviewer, or task)", Target = targetPicker });
        panel.Children.Add(targetPicker);

        var currentBinding = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        panel.Children.Add(currentBinding);

        var routeLabels = routes.Distinct().Select(route => $"{route.ConnectionId}/{route.ModelId}").ToArray();
        var routePicker = new ComboBox
        {
            ItemsSource = routeLabels,
            SelectedIndex = routeLabels.Length > 0 ? 0 : -1,
            Margin = new Thickness(0, 2, 0, 8)
        };
        AutomationProperties.SetName(routePicker, "Replacement model route");
        panel.Children.Add(new Label { Content = "Connection / model", Target = routePicker });
        panel.Children.Add(routePicker);

        var notice = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 10),
            Text = readOnly
                ? "Archived or completed sessions are read-only."
                : routeLabels.Length == 0
                    ? "No model routes are available for this run."
                    : "The selected route applies once on the next eligible turn for this run."
        };
        panel.Children.Add(notice);

        void UpdateBindingSummary()
        {
            var selectedTarget = targetPicker.SelectedItem as string;
            if (selectedTarget != null && bindings != null && bindings.TryGetValue(selectedTarget, out var binding))
            {
                var effective = binding.Effective == null
                    ? SessionRouteDisplay.Unknown
                    : $"{binding.Effective.ConnectionId}/{binding.Effective.ModelId}";
                var pendingRoute = binding.Pending == null
                    ? "none"
                    : $"{binding.Pending.ConnectionId}/{binding.Pending.ModelId}";
                currentBinding.Text = $"Current binding: {effective} · pending: {pendingRoute}";
            }
            else
            {
                currentBinding.Text = $"Current binding: {SessionRouteDisplay.Unknown} · pending: none";
            }
        }
        targetPicker.SelectionChanged += (_, _) => UpdateBindingSummary();
        UpdateBindingSummary();

        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Close", MinWidth = 76, Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
        var apply = new Button
        {
            Content = "Switch model",
            MinWidth = 104,
            IsDefault = true,
            IsEnabled = !readOnly && routeLabels.Length > 0
        };
        AutomationProperties.SetName(apply, "Apply model switch");
        actions.Children.Add(cancel);
        actions.Children.Add(apply);
        panel.Children.Add(actions);
        Content = panel;

        Command? pending = null;
        apply.Click += async (_, _) =>
        {
            if (targetPicker.SelectedItem is not string target || routePicker.SelectedItem is not string route)
                return;
            var commandText = $"/model {target} {route}";
            if (pending?.Text != commandText || pending.ExpectedRunId != runId)
                pending = new Command(Guid.NewGuid(), commandText, ExpectedRunId: runId);

            panel.IsEnabled = false;
            try
            {
                var reply = await FixtureClient.SendAsync(pipe, pending, CancellationToken.None);
                ResultMessage = reply.Message;
                if (reply.Message.Contains("queued", StringComparison.OrdinalIgnoreCase))
                {
                    DialogResult = true;
                    Close();
                }
                else
                {
                    notice.Text = reply.Message;
                }
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                notice.Text = "Coordinator connection unavailable. Click Switch model again to retry.";
            }
            finally
            {
                panel.IsEnabled = true;
            }
        };
    }

    private static string[] BuildTargets(PlannedTask[]? plan, Dictionary<string, ModelBinding>? bindings)
    {
        var list = new List<string> { "planner", "reviewer" };
        if (plan is { Length: > 0 })
        {
            foreach (var task in plan)
            {
                var key = $"task:{task.Id}";
                if (!list.Contains(key, StringComparer.Ordinal)) list.Add(key);
            }
        }
        if (bindings != null)
        {
            foreach (var key in bindings.Keys.OrderBy(item => item, StringComparer.Ordinal))
            {
                if (!list.Contains(key, StringComparer.Ordinal)) list.Add(key);
            }
        }
        return list.ToArray();
    }
}
