using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using Harness.Core;
using Harness.Infrastructure;

internal sealed class UsageWindow : Window
{
    private sealed record ScopeOption(string Label, string Key);
    private sealed record Grouping(string Label, string Key);
    private sealed record UsageRow(string Created, string Run, string Project, string Role, string Task,
        string Purpose, string Model, string Outcome, string Tokens, string Latency, string Request,
        UsageAttemptDetail Attempt)
    {
        public static UsageRow From(UsageAttemptDetail attempt)
        {
            var model = $"{attempt.Route.ConnectionId}/{attempt.ResolvedModel ?? attempt.Route.ModelId}";
            var tokens = attempt.Tokens == null ? "unavailable" :
                $"in {attempt.Tokens.Input?.ToString(CultureInfo.InvariantCulture) ?? "unavailable"} / " +
                $"out {attempt.Tokens.Output?.ToString(CultureInfo.InvariantCulture) ?? "unavailable"}";
            var latency = $"elapsed {Duration(attempt.Elapsed)} / first token {Duration(attempt.TimeToFirstToken)}";
            return new(attempt.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.CurrentCulture),
                attempt.RunId.ToString("D"), attempt.ProjectRoot ?? "(no project)", attempt.Role,
                attempt.TaskId ?? "(no task)", attempt.Purpose ?? "unavailable", model, attempt.Outcome.ToString(),
                tokens, latency, attempt.RequestId ?? "unavailable", attempt);
        }

        private static string Duration(TimeSpan? value) => value is { } duration
            ? $"{duration.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture)} ms" : "unavailable";
    }

    public UsageWindow(Window owner, string pipe)
    {
        Owner = owner;
        Title = "Usage history";
        var workArea = SystemParameters.WorkArea;
        Width = Math.Max(420, Math.Min(1100, workArea.Width - 32));
        Height = Math.Max(320, Math.Min(720, workArea.Height - 32));
        MinWidth = Math.Min(700, Width);
        MinHeight = Math.Min(420, Height);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        ScopeOption[] scopes =
        [
            new("Current run", "current"),
            new("All runs and projects", "all"),
            new("Project", "project"),
            new("Run", "run")
        ];
        Grouping[] groupOptions =
        [
            new("Model", "model"),
            new("Role", "role"),
            new("Provider connection", "connection"),
            new("Task", "task"),
            new("Run", "run"),
            new("Project", "project")
        ];

        var scope = new ComboBox { ItemsSource = scopes, DisplayMemberPath = nameof(ScopeOption.Label), SelectedIndex = 0, MinWidth = 150 };
        var project = new ComboBox { MinWidth = 260, IsEnabled = false };
        var run = new ComboBox { MinWidth = 245, IsEnabled = false };
        var grouping = new ComboBox { ItemsSource = groupOptions, DisplayMemberPath = nameof(Grouping.Label), SelectedIndex = 0, MinWidth = 150 };
        var since = new DatePicker { Width = 145, ToolTip = "First local calendar date to include" };
        var until = new DatePicker { Width = 145, ToolTip = "Last local calendar date to include" };
        var timeZone = new TextBox { Text = TimeZoneInfo.Local.Id, MinWidth = 190, ToolTip = "Time zone ID used for the selected dates" };
        var refresh = new Button { Content = "Refresh", Margin = new Thickness(8, 0, 0, 0), MinWidth = 76 };
        AutomationProperties.SetName(scope, "Usage history scope");
        AutomationProperties.SetName(project, "Usage project");
        AutomationProperties.SetName(run, "Usage run");
        AutomationProperties.SetName(grouping, "Group usage by");
        AutomationProperties.SetName(since, "Usage start date");
        AutomationProperties.SetName(until, "Usage end date");
        AutomationProperties.SetName(timeZone, "Usage date time zone");

        var scopeRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        scopeRow.Children.Add(LabelFor("Scope", scope));
        scopeRow.Children.Add(scope);
        scopeRow.Children.Add(LabelFor("Project", project));
        scopeRow.Children.Add(project);
        scopeRow.Children.Add(LabelFor("Run", run));
        scopeRow.Children.Add(run);
        scopeRow.Children.Add(refresh);

        var dateRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        dateRow.Children.Add(LabelFor("Group by", grouping));
        dateRow.Children.Add(grouping);
        dateRow.Children.Add(LabelFor("Since", since));
        dateRow.Children.Add(since);
        dateRow.Children.Add(LabelFor("Until", until));
        dateRow.Children.Add(until);
        dateRow.Children.Add(LabelFor("Time zone", timeZone));
        dateRow.Children.Add(timeZone);

        var status = new TextBlock { Margin = new Thickness(0, 4, 0, 5), TextWrapping = TextWrapping.Wrap };
        var totals = new TextBlock { Margin = new Thickness(0, 0, 0, 4), TextWrapping = TextWrapping.Wrap };
        var groupSummary = new TextBox
        {
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = 95,
            Margin = new Thickness(0, 0, 0, 6)
        };
        AutomationProperties.SetName(groupSummary, "Usage totals by group");
        var attempts = new DataGrid
        {
            AutoGenerateColumns = false,
            IsReadOnly = true,
            CanUserAddRows = false,
            CanUserDeleteRows = false,
            CanUserSortColumns = true,
            SelectionMode = DataGridSelectionMode.Single,
            SelectionUnit = DataGridSelectionUnit.FullRow,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            MinHeight = 120
        };
        AutomationProperties.SetName(attempts, "Usage request attempts");
        AddColumn(attempts, "Created", nameof(UsageRow.Created), 155);
        AddColumn(attempts, "Run", nameof(UsageRow.Run), 245);
        AddColumn(attempts, "Project", nameof(UsageRow.Project), 220);
        AddColumn(attempts, "Role", nameof(UsageRow.Role), 75);
        AddColumn(attempts, "Task", nameof(UsageRow.Task), 100);
        AddColumn(attempts, "Purpose", nameof(UsageRow.Purpose), 170);
        AddColumn(attempts, "Model", nameof(UsageRow.Model), 160);
        AddColumn(attempts, "Outcome", nameof(UsageRow.Outcome), 90);
        AddColumn(attempts, "Tokens", nameof(UsageRow.Tokens), 150);
        AddColumn(attempts, "Latency", nameof(UsageRow.Latency), 190);
        AddColumn(attempts, "Request", nameof(UsageRow.Request), 245);
        var selectedAttempt = new TextBox
        {
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Height = 74,
            Margin = new Thickness(0, 6, 0, 0)
        };
        AutomationProperties.SetName(selectedAttempt, "Selected usage attempt detail");

        var content = new DockPanel { Margin = new Thickness(16) };
        var header = new StackPanel();
        header.Children.Add(scopeRow);
        header.Children.Add(dateRow);
        header.Children.Add(status);
        header.Children.Add(totals);
        header.Children.Add(groupSummary);
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(selectedAttempt, Dock.Bottom);
        content.Children.Add(selectedAttempt);
        content.Children.Add(header);
        content.Children.Add(attempts);
        Content = content;

        var lifetime = new CancellationTokenSource();
        var loading = false;
        var updatingChoices = false;

        async Task ReloadAsync()
        {
            if (loading || lifetime.IsCancellationRequested) return;
            loading = true;
            scope.IsEnabled = project.IsEnabled = run.IsEnabled = grouping.IsEnabled =
                since.IsEnabled = until.IsEnabled = timeZone.IsEnabled = refresh.IsEnabled = false;
            status.Text = "Loading usage history";
            groupSummary.Clear();
            totals.Text = "";
            selectedAttempt.Clear();
            try
            {
                var inventory = await FixtureClient.SendAsync(pipe,
                    new Command(Guid.NewGuid(), "/usage --all"), lifetime.Token);
                if (lifetime.IsCancellationRequested) return;
                if (inventory.Breakdown == null)
                {
                    status.Text = inventory.Message;
                    attempts.ItemsSource = null;
                    return;
                }

                var allDetails = inventory.Breakdown.Attempts ?? [];
                var existingProject = project.SelectedItem as string;
                var existingRun = run.SelectedItem as string;
                var currentRun = inventory.Run?.Id.ToString("D");
                var currentProject = inventory.Run?.Project?.Root ??
                    allDetails.FirstOrDefault(item => item.RunId.ToString("D") == currentRun)?.ProjectRoot;
                updatingChoices = true;
                var projects = allDetails.Select(item => item.ProjectRoot).Append(currentProject).OfType<string>()
                    .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
                project.ItemsSource = projects;
                project.SelectedItem = projects.Contains(existingProject, StringComparer.OrdinalIgnoreCase)
                    ? existingProject : projects.Contains(currentProject, StringComparer.OrdinalIgnoreCase)
                        ? currentProject : projects.FirstOrDefault();
                var runs = allDetails.Select(item => item.RunId.ToString("D")).Append(currentRun).OfType<string>()
                    .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
                run.ItemsSource = runs;
                run.SelectedItem = runs.Contains(existingRun, StringComparer.Ordinal)
                    ? existingRun : runs.Contains(currentRun, StringComparer.Ordinal) ? currentRun : runs.FirstOrDefault();
                updatingChoices = false;

                var option = (ScopeOption)scope.SelectedItem;
                project.IsEnabled = option.Key == "project";
                run.IsEnabled = option.Key == "run";
                if (!TryBuildQuery(option.Key, project.SelectedItem as string, run.SelectedItem as string,
                        (Grouping)grouping.SelectedItem, since.SelectedDate, until.SelectedDate, timeZone.Text,
                        out var query, out var filterError))
                {
                    status.Text = filterError;
                    attempts.ItemsSource = null;
                    return;
                }

                var reply = await FixtureClient.SendAsync(pipe, new Command(Guid.NewGuid(), query), lifetime.Token);
                if (lifetime.IsCancellationRequested) return;
                if (reply.Breakdown == null)
                {
                    status.Text = reply.Message;
                    attempts.ItemsSource = null;
                    return;
                }

                var scopeText = option.Key switch
                {
                    "all" => "All runs and projects",
                    "project" => $"Project {project.SelectedItem}",
                    "run" => $"Run {run.SelectedItem}",
                    _ => reply.Run == null ? "Current run unavailable" : $"Run {reply.Run.Id:D}"
                };
                var detailRows = (reply.Breakdown.Attempts ?? []).Select(UsageRow.From).ToArray();
                var dateDisplay = since.SelectedDate.HasValue || until.SelectedDate.HasValue
                    ? $" · date filters use {timeZone.Text}" : " · timestamps shown in local time";
                status.Text = $"{scopeText} · {detailRows.Length} request attempts{dateDisplay}";
                totals.Text = reply.Usage == null ? "Usage totals unavailable." : UsageText.Detailed(reply.Usage);
                groupSummary.Text = reply.Breakdown.Groups.Length == 0 ? "No grouped rows." :
                    string.Join(Environment.NewLine, reply.Breakdown.Groups.Select(group =>
                        $"{group.Key} · {UsageText.Detailed(group.Usage)}"));
                attempts.ItemsSource = detailRows;
                if (detailRows.Length == 0)
                    selectedAttempt.Text = "No request attempts match these filters.";
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                if (!lifetime.IsCancellationRequested)
                    status.Text = "Coordinator connection unavailable. Select Refresh to retry.";
            }
            finally
            {
                loading = false;
                if (!lifetime.IsCancellationRequested)
                {
                    var option = (ScopeOption)scope.SelectedItem;
                    scope.IsEnabled = grouping.IsEnabled = since.IsEnabled = until.IsEnabled = timeZone.IsEnabled = refresh.IsEnabled = true;
                    project.IsEnabled = option.Key == "project";
                    run.IsEnabled = option.Key == "run";
                }
            }
        }

        scope.SelectionChanged += async (_, _) => { if (!updatingChoices) await ReloadAsync(); };
        project.SelectionChanged += async (_, _) => { if (!updatingChoices) await ReloadAsync(); };
        run.SelectionChanged += async (_, _) => { if (!updatingChoices) await ReloadAsync(); };
        grouping.SelectionChanged += async (_, _) => await ReloadAsync();
        since.SelectedDateChanged += async (_, _) => await ReloadAsync();
        until.SelectedDateChanged += async (_, _) => await ReloadAsync();
        timeZone.LostFocus += async (_, _) => await ReloadAsync();
        refresh.Click += async (_, _) => await ReloadAsync();
        attempts.SelectionChanged += (_, _) =>
        {
            selectedAttempt.Text = attempts.SelectedItem is UsageRow row
                ? UsageText.Attempt(row.Attempt) : "Select a request attempt to inspect its identifiers and accounting detail.";
        };
        Loaded += async (_, _) => await ReloadAsync();
        Closed += (_, _) =>
        {
            lifetime.Cancel();
            lifetime.Dispose();
        };
    }

    private static TextBlock LabelFor(string text, Control target)
    {
        var label = new TextBlock { Text = text, Margin = new Thickness(8, 6, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetLabeledBy(target, label);
        return label;
    }

    private static void AddColumn(DataGrid grid, string header, string path, double width) =>
        grid.Columns.Add(new DataGridTextColumn
        {
            Header = header,
            Binding = new Binding(path),
            Width = new DataGridLength(width)
        });

    private static bool TryBuildQuery(string scope, string? project, string? run, Grouping grouping,
        DateTime? since, DateTime? until, string timeZone, out string query, out string error)
    {
        var parts = new System.Collections.Generic.List<string> { "/usage" };
        switch (scope)
        {
            case "all":
                parts.Add("--all");
                break;
            case "project" when !string.IsNullOrWhiteSpace(project):
                parts.Add("--project");
                parts.Add(Quote(project));
                break;
            case "project":
                query = "";
                error = "Select a project to show its usage history.";
                return false;
            case "run" when Guid.TryParse(run, out var runId):
                parts.Add("--run");
                parts.Add(runId.ToString("D"));
                break;
            case "run":
                query = "";
                error = "Select a run to show its usage history.";
                return false;
        }

        parts.Add("--by");
        parts.Add(grouping.Key);
        if (since.HasValue || until.HasValue)
        {
            if (string.IsNullOrWhiteSpace(timeZone) || timeZone.Contains('"'))
            {
                query = "";
                error = "Enter a time zone ID when filtering by date.";
                return false;
            }
            parts.Add("--timezone");
            parts.Add(Quote(timeZone.Trim()));
            if (since is { } start)
            {
                parts.Add("--since");
                parts.Add(Quote(start.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00:00:00"));
            }
            if (until is { } end)
            {
                parts.Add("--until");
                parts.Add(Quote(end.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T23:59:59.9999999"));
            }
        }
        query = string.Join(' ', parts);
        error = "";
        return true;

        static string Quote(string value) => $"\"{value}\"";
    }
}
