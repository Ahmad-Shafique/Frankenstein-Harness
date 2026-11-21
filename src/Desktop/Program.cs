using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Harness.Core;
using Harness.Infrastructure;
using Forms = System.Windows.Forms;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args is ["--smoke", var testPipe, var runId])
        {
            try
            {
                var reply = FixtureClient.SendAsync(testPipe, new Command(Guid.NewGuid(), "/status"),
                    CancellationToken.None).GetAwaiter().GetResult();
                Environment.ExitCode = reply.Run?.Id == Guid.Parse(runId) ? 0 : 3;
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                Environment.ExitCode = 3;
            }
            return;
        }

        var pipe = args.Length == 1 ? args[0] : FixtureProtocol.PipeName;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var window = new Window { Title = "Harness", Width = 760, Height = 530, MinWidth = 420, MinHeight = 320 };
        var status = new TextBlock { Margin = new Thickness(0, 0, 0, 12), TextWrapping = TextWrapping.Wrap };
        var projectLabel = new TextBlock { Text = "No project selected", TextWrapping = TextWrapping.Wrap };
        var revision = new TextBox { Text = "HEAD", Width = 110, ToolTip = "Git base revision" };
        var chooseProject = new Button { Content = "Select project", Margin = new Thickness(8, 0, 0, 0) };
        var launchCsv = new Button { Content = "Run offline CSV", Margin = new Thickness(8, 0, 0, 0) };
        var projectModels = new Button { Content = "Project models", Margin = new Thickness(8, 0, 0, 0) };
        var applicationModels = new Button { Content = "Application models", Margin = new Thickness(8, 0, 0, 0) };
        var workerLimit = new TextBox { Width = 42, Text = "2", ToolTip = "Worker limit from 1 through 20" };
        var applyWorkers = new Button { Content = "Set workers", Margin = new Thickness(8, 0, 0, 0) };
        var automaticWorkers = new Button { Content = "Auto workers", Margin = new Thickness(8, 0, 0, 0) };
        var planning = new Button { Content = "Planning", Margin = new Thickness(8, 0, 0, 0) };
        var workers = new TextBlock { Margin = new Thickness(8, 3, 0, 0), Text = "Workers" };
        var settings = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        var projectRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
        projectRow.Children.Add(new TextBlock { Text = "Base revision", Margin = new Thickness(0, 3, 8, 0) });
        projectRow.Children.Add(revision);
        projectRow.Children.Add(chooseProject);
        projectRow.Children.Add(projectModels);
        projectRow.Children.Add(applicationModels);
        projectRow.Children.Add(launchCsv);
        var workerRow = new WrapPanel();
        workerRow.Children.Add(workerLimit);
        workerRow.Children.Add(applyWorkers);
        workerRow.Children.Add(automaticWorkers);
        workerRow.Children.Add(planning);
        workerRow.Children.Add(workers);
        settings.Children.Add(projectLabel);
        settings.Children.Add(projectRow);
        settings.Children.Add(workerRow);
        var usageLabel = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var usageRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        var usageDetails = new Button { Content = "Usage details", Margin = new Thickness(0, 0, 8, 0) };
        usageRow.Children.Add(usageDetails);
        usageRow.Children.Add(usageLabel);
        settings.Children.Add(usageRow);
        var notice = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var timeline = new ListBox();
        var command = new TextBox { MinHeight = 30, Margin = new Thickness(0, 10, 8, 0), ToolTip = "Enter /help for commands" };
        var send = new Button { Content = "Send", MinWidth = 70, Margin = new Thickness(0, 10, 0, 0) };
        var composer = new DockPanel();
        DockPanel.SetDock(send, Dock.Right);
        composer.Children.Add(send);
        composer.Children.Add(command);
        var layout = new DockPanel { Margin = new Thickness(18) };
        DockPanel.SetDock(status, Dock.Top);
        DockPanel.SetDock(composer, Dock.Bottom);
        DockPanel.SetDock(settings, Dock.Top);
        var noticePanel = new ScrollViewer { Content = notice, MaxHeight = 100, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        DockPanel.SetDock(noticePanel, Dock.Bottom);
        layout.Children.Add(settings);
        layout.Children.Add(status);
        layout.Children.Add(noticePanel);
        layout.Children.Add(composer);
        layout.Children.Add(timeline);
        window.Content = layout;

        using var tray = new Forms.NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Application,
            Text = "Harness",
            Visible = true,
            ContextMenuStrip = new Forms.ContextMenuStrip()
        };
        var exiting = false;
        var busy = false;
        var latestEvent = 0;
        Guid? currentRun = null;
        Command? pending = null;
        Command? projectRequest = null;

        void Open()
        {
            window.Show();
            window.WindowState = WindowState.Normal;
            window.Activate();
        }

        async Task ExchangeAsync(Command request, bool interactive)
        {
            if (busy) return;
            busy = true;
            send.IsEnabled = chooseProject.IsEnabled = launchCsv.IsEnabled = applyWorkers.IsEnabled = automaticWorkers.IsEnabled = false;
            try
            {
                var reply = await FixtureClient.SendAsync(pipe, request, CancellationToken.None);
                if (reply.Project is { } project)
                    projectLabel.Text = $"{project.Root} · {project.BaseCommit[..Math.Min(12, project.BaseCommit.Length)]}" +
                        (project.HasLocalEdits ? " · Local edits at selection" : "");
                if (request.Text == "/status" && reply.Usage is { } currentUsage)
                    usageLabel.Text = UsageText.Compact(currentUsage);
                if (reply.Workers is { } workerStatus)
                    workers.Text = $"Workers {workerStatus.Active}/{workerStatus.Limit}" +
                        (workerStatus.Draining ? " · draining" : "") +
                        (workerStatus.Staffing?.Manual == true ? " · Manual" : " · Auto") +
                        (workerStatus.Staffing?.Recommendation is { } estimate ? $" · recommended {estimate.Workers}" : "");
                if (reply.Run is { } run && (currentRun != run.Id || run.Events.Length >= latestEvent))
                {
                    var completed = currentRun == run.Id && latestEvent > 0 && tray.Text == "Harness working" && run.Steps == 20;
                    currentRun = run.Id;
                    latestEvent = run.Events.Length;
                    status.Text = $"{run.Goal}\nRun {run.Id} · checkpoint {run.Steps}/20" +
                        (run.Project is { } selected ? $"\nFixture project: {selected.Root} at {selected.BaseCommit}" : "");
                    timeline.Items.Clear();
                    foreach (var item in run.Events)
                        timeline.Items.Add($"{item.Number}. {item.Kind}  {item.Text}");
                    if (timeline.Items.Count > 0) timeline.ScrollIntoView(timeline.Items[^1]);
                    tray.Text = run.Lifecycle switch
                    {
                        RunLifecycle.Paused => "Harness paused",
                        RunLifecycle.Cancelled => "Harness cancelled",
                        RunLifecycle.Rejected => "Harness needs attention",
                        _ => run.Steps == 20 ? "Harness finished" : "Harness working"
                    };
                    if (completed && !window.IsVisible && run.Lifecycle == RunLifecycle.Completed)
                        tray.ShowBalloonTip(4000, "Harness", "Fixture run completed.", Forms.ToolTipIcon.Info);
                }
                else if (reply.Run is null)
                {
                    status.Text = reply.Message;
                    tray.Text = "Harness ready";
                }

                if (interactive)
                {
                    pending = null;
                    if (command.Text == request.Text) command.Clear();
                    notice.Text = reply.Message;
                    if (request.SelectProject != null) projectRequest = null;
                }
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                status.Text = "Coordinator connection unavailable. The next connection attempt will retry.";
                tray.Text = "Harness needs attention";
            }
            finally
            {
                busy = false;
                send.IsEnabled = chooseProject.IsEnabled = launchCsv.IsEnabled = applyWorkers.IsEnabled = automaticWorkers.IsEnabled = true;
            }
        }

        async Task SubmitAsync()
        {
            if (busy || string.IsNullOrWhiteSpace(command.Text)) return;
            if (pending?.Text != command.Text) pending = new Command(Guid.NewGuid(), command.Text);
            await ExchangeAsync(pending, true);
        }

        chooseProject.Click += async (_, _) =>
        {
            using var picker = new Forms.FolderBrowserDialog { Description = "Select a Git project folder" };
            if (picker.ShowDialog() != Forms.DialogResult.OK) return;
            var selection = new ProjectSelection(picker.SelectedPath, revision.Text.Trim());
            if (projectRequest?.SelectProject != selection)
                projectRequest = new Command(Guid.NewGuid(), "", selection);
            await ExchangeAsync(projectRequest, true);
        };
        launchCsv.Click += async (_, _) => await ExchangeAsync(new Command(Guid.NewGuid(), "/run-csv"), true);
        async Task OpenModelSettingsAsync(Button button, bool application)
        {
            button.IsEnabled = false;
            try
            {
                var request = new Command(Guid.NewGuid(), application ? "/app-profile" : "/models");
                var reply = await FixtureClient.SendAsync(pipe, request, CancellationToken.None);
                if (reply.Models is { } models && (application || reply.Project != null))
                    new ProjectModelsWindow(window, pipe, reply.Project, models, reply.Profile).ShowDialog();
                else
                    notice.Text = "Select a project before choosing project models.";
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                notice.Text = "Coordinator connection unavailable. Open project models again to retry.";
            }
            finally { button.IsEnabled = true; }
        }
        projectModels.Click += async (_, _) => await OpenModelSettingsAsync(projectModels, application: false);
        applicationModels.Click += async (_, _) => await OpenModelSettingsAsync(applicationModels, application: true);
        usageDetails.Click += (_, _) => new UsageWindow(window, pipe).ShowDialog();
        planning.Click += (_, _) => new PlanningWindow(window, pipe).ShowDialog();
        automaticWorkers.Click += async (_, _) => await ExchangeAsync(new Command(Guid.NewGuid(), "/workers auto"), true);
        applyWorkers.Click += async (_, _) =>
        {
            if (!int.TryParse(workerLimit.Text, out var limit) || limit is < 1 or > 20)
            {
                notice.Text = "Enter a worker limit from 1 through 20.";
                return;
            }
            await ExchangeAsync(new Command(Guid.NewGuid(), $"/workers {limit}"), true);
        };
        send.Click += async (_, _) => await SubmitAsync();
        command.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            await SubmitAsync();
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += async (_, _) => await ExchangeAsync(new Command(Guid.NewGuid(), "/status"), false);
        tray.ContextMenuStrip.Items.Add("Open Harness", null, (_, _) => Open());
        tray.ContextMenuStrip.Items.Add("Exit dashboard", null, (_, _) =>
        {
            exiting = true;
            timer.Stop();
            app.Shutdown();
        });
        tray.DoubleClick += (_, _) => Open();
        window.Closing += (_, e) =>
        {
            if (exiting) return;
            e.Cancel = true;
            window.Hide();
        };
        timer.Start();
        app.Run(window);
    }
}
