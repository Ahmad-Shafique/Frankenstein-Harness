using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Harness.Core;
using Harness.Infrastructure;

internal sealed class UsageWindow : Window
{
    private sealed record Grouping(string Label, string Key);

    public UsageWindow(Window owner, string pipe)
    {
        Owner = owner;
        Title = "Run usage";
        Width = 650;
        Height = 460;
        MinWidth = 380;
        MinHeight = 260;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        Grouping[] options = [new("Model", "model"), new("Role", "role"), new("Provider connection", "connection"), new("Task", "task")];
        var grouping = new ComboBox { ItemsSource = options, DisplayMemberPath = nameof(Grouping.Label), SelectedIndex = 0 };
        AutomationProperties.SetName(grouping, "Group usage by");
        var refresh = new Button { Content = "Refresh", Margin = new Thickness(8, 0, 0, 0) };
        var toolbar = new WrapPanel();
        toolbar.Children.Add(new Label { Content = "Group by", Target = grouping });
        toolbar.Children.Add(grouping);
        toolbar.Children.Add(refresh);

        var status = new TextBlock { Margin = new Thickness(0, 8, 0, 8), TextWrapping = TextWrapping.Wrap };
        var details = new TextBox
        {
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        AutomationProperties.SetName(details, "Run usage totals and groups");
        var layout = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(status, Dock.Top);
        layout.Children.Add(toolbar);
        layout.Children.Add(status);
        layout.Children.Add(details);
        Content = layout;

        var lifetime = new CancellationTokenSource();
        async Task ReloadAsync()
        {
            var group = (Grouping)grouping.SelectedItem;
            grouping.IsEnabled = refresh.IsEnabled = false;
            details.Clear();
            status.Text = "Loading run usage";
            try
            {
                var request = new Command(Guid.NewGuid(), $"/usage --by {group.Key}");
                var reply = await FixtureClient.SendAsync(pipe, request, lifetime.Token);
                if (lifetime.IsCancellationRequested) return;
                status.Text = reply.Run == null ? "No run selected" : $"Run {reply.Run.Id}";
                if (reply.Run != null)
                    details.Text = reply.Message;
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                if (!lifetime.IsCancellationRequested)
                    status.Text = "Coordinator connection unavailable. Select Refresh to retry.";
            }
            finally
            {
                if (!lifetime.IsCancellationRequested)
                    grouping.IsEnabled = refresh.IsEnabled = true;
            }
        }

        Loaded += async (_, _) => await ReloadAsync();
        grouping.SelectionChanged += async (_, _) => await ReloadAsync();
        refresh.Click += async (_, _) => await ReloadAsync();
        Closed += (_, _) =>
        {
            lifetime.Cancel();
            lifetime.Dispose();
        };
    }
}
