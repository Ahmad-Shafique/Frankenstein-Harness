using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Harness.Core;
using Harness.Infrastructure;

namespace Harness.Desktop;

/// <summary>Read-only browser for active and archived coordinator sessions.</summary>
internal sealed class M4SessionHistoryWindow : Window
{
    private sealed record SessionRow(SessionSummary Summary)
    {
        public override string ToString()
        {
            var badge = Summary.Archived ? "Archived" : Summary.Lifecycle.ToString();
            var project = string.IsNullOrWhiteSpace(Summary.ProjectRoot)
                ? "No project"
                : System.IO.Path.GetFileName(Summary.ProjectRoot.TrimEnd(
                    System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
            var goal = Summary.Goal.Length > 52 ? Summary.Goal[..49] + "..." : Summary.Goal;
            return $"[{badge}] {goal}\n{project} · {Summary.RouteDisplay} · cursor {Summary.Cursor}";
        }
    }

    private readonly string _pipeName;
    private readonly TextBox _filter = new() { MinWidth = 240, Margin = new Thickness(0, 0, 6, 0) };
    private readonly ListBox _sessions = new() { MinWidth = 300 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) };
    private readonly WorkspaceTimeline _timeline = new();
    private readonly TextBlock _sessionHeader = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
    private bool _loading;

    public M4SessionHistoryWindow(Window owner, string pipeName)
    {
        _pipeName = pipeName;
        Owner = owner;
        Title = "Session history";
        Width = 1120;
        Height = 720;
        MinWidth = 700;
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        AutomationProperties.SetName(_sessions, "Active and archived sessions");
        AutomationProperties.SetName(_filter, "Filter sessions by project, goal, or run ID");
        _timeline.Show("Conversation");

        var refresh = new Button { Content = "Refresh", Padding = new Thickness(8, 3, 8, 3) };
        refresh.Click += async (_, _) => await RefreshSessionsAsync();
        _filter.KeyDown += async (_, args) =>
        {
            if (args.Key != System.Windows.Input.Key.Enter) return;
            args.Handled = true;
            await RefreshSessionsAsync();
        };
        _sessions.SelectionChanged += async (_, _) =>
        {
            if (!_loading && _sessions.SelectedItem is SessionRow row)
                await OpenSessionAsync(row.Summary);
        };

        var search = new DockPanel { Margin = new Thickness(8) };
        DockPanel.SetDock(refresh, Dock.Right);
        search.Children.Add(refresh);
        search.Children.Add(_filter);

        var left = new DockPanel { Margin = new Thickness(8) };
        DockPanel.SetDock(_status, Dock.Top);
        DockPanel.SetDock(search, Dock.Top);
        left.Children.Add(_status);
        left.Children.Add(search);
        left.Children.Add(_sessions);

        var details = new DockPanel { Margin = new Thickness(8) };
        DockPanel.SetDock(_sessionHeader, Dock.Top);
        details.Children.Add(_sessionHeader);
        details.Children.Add(_timeline);

        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.85, GridUnitType.Star), MinWidth = 280 });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.5, GridUnitType.Star), MinWidth = 340 });
        Grid.SetColumn(left, 0);
        Grid.SetColumn(details, 1);
        layout.Children.Add(left);
        layout.Children.Add(details);
        Content = layout;

        Loaded += async (_, _) => await RefreshSessionsAsync();
    }

    private async Task RefreshSessionsAsync()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            var filter = _filter.Text.Trim();
            var commandText = filter.Length == 0 ? "/sessions" : "/sessions " + filter;
            var reply = await FixtureClient.SendAsync(_pipeName,
                new Command(Guid.NewGuid(), commandText), CancellationToken.None);
            var rows = reply.Sessions?.Sessions.Select(summary => new SessionRow(summary)).ToArray() ?? [];
            _sessions.ItemsSource = rows;
            _status.Text = reply.Message;
            if (rows.Length == 0)
            {
                _sessionHeader.Text = "No matching session is available.";
                _timeline.ShowEmpty("No session selected.");
            }
        }
        catch (Exception error) when (error is System.IO.IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            _status.Text = "Coordinator connection unavailable while listing sessions.";
        }
        finally
        {
            _loading = false;
        }
    }

    private async Task OpenSessionAsync(SessionSummary summary)
    {
        try
        {
            var reply = await FixtureClient.SendAsync(_pipeName,
                new Command(Guid.NewGuid(), $"/session {summary.RunId:D} {summary.Cursor}"), CancellationToken.None);
            if (reply.Session is not { } snapshot)
            {
                _sessionHeader.Text = reply.Message;
                return;
            }

            var mode = snapshot.Archived || snapshot.ReadOnly ? "Read-only history" : "Active session";
            _sessionHeader.Text = $"{mode} · {snapshot.Goal}\nRun {snapshot.RunId:D} · {snapshot.RouteDisplay} · cursor {snapshot.Cursor}" +
                (snapshot.Project == null ? "" : $"\n{snapshot.Project.Root}");
            _timeline.UpdateSession(snapshot.RunId, snapshot.Events, snapshot.Plan, updatePlan: true);
        }
        catch (Exception error) when (error is System.IO.IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            _sessionHeader.Text = "Coordinator connection unavailable while opening this session.";
        }
    }
}
