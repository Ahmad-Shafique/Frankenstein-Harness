using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Harness.Core;
using Harness.Infrastructure;

internal sealed class AssistanceWindow : Window
{
    private readonly string pipe;
    private readonly Func<Guid?> currentRun;
    private readonly TextBox url = new() { Text = "http://127.0.0.1:8765/", MinWidth = 320 };
    private readonly TextBox transferRoot = new() { MinWidth = 320 };
    private readonly TextBox sendOrigin = new() { MinWidth = 260 };
    private readonly TextBlock ownership = new() { TextWrapping = TextWrapping.Wrap, FontSize = 16, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock interaction = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 10) };
    private readonly TextBlock notice = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Button start = new() { Content = "Start local check" };
    private readonly Button takeOver = new() { Content = "Take control" };
    private readonly Button release = new() { Content = "Return control" };
    private readonly Button reconnect = new() { Content = "Reconnect" };
    private readonly Button observe = new() { Content = "Observe" };
    private readonly Button capture = new() { Content = "Save redacted evidence" };
    private readonly Button stop = new() { Content = "Stop assistance" };
    private AssistanceSession? active;
    private bool busy;

    public AssistanceWindow(Window owner, string pipe, Func<Guid?> currentRun)
    {
        Owner = owner;
        this.pipe = pipe;
        this.currentRun = currentRun;
        Title = "Browser assistance";
        Width = 600;
        Height = 440;
        MinWidth = 480;
        MinHeight = 360;
        Background = new SolidColorBrush(Color.FromRgb(251, 252, 248));
        var form = new Grid { Margin = new Thickness(18) };
        form.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        form.ColumnDefinitions.Add(new ColumnDefinition());
        form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        form.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        AddField(form, 0, "Local page", url);
        AddField(form, 1, "Transfer folder", transferRoot);
        AddField(form, 2, "Allowed send origin", sendOrigin);
        Grid.SetRow(ownership, 3); Grid.SetColumn(ownership, 0); Grid.SetColumnSpan(ownership, 2); form.Children.Add(ownership);
        Grid.SetRow(interaction, 4); Grid.SetColumn(interaction, 0); Grid.SetColumnSpan(interaction, 2); form.Children.Add(interaction);

        var controls = new WrapPanel { Margin = new Thickness(0, 8, 0, 8) };
        foreach (var button in new[] { start, takeOver, release, reconnect, observe, capture, stop })
        {
            button.Margin = new Thickness(0, 0, 6, 6);
            controls.Children.Add(button);
        }
        Grid.SetRow(controls, 5); Grid.SetColumn(controls, 0); Grid.SetColumnSpan(controls, 2); form.Children.Add(controls);
        var messagePanel = new ScrollViewer { Content = notice, MaxHeight = 90, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(messagePanel, 6); Grid.SetColumn(messagePanel, 0); Grid.SetColumnSpan(messagePanel, 2); form.Children.Add(messagePanel);
        Content = form;

        start.Click += async (_, _) => await SendAsync(StartCommand());
        takeOver.Click += async (_, _) => await SendAsync("/assist takeover");
        release.Click += async (_, _) => await SendAsync("/assist release");
        reconnect.Click += async (_, _) => await SendAsync("/assist reconnect");
        observe.Click += async (_, _) => await SendAsync("/assist observe");
        capture.Click += async (_, _) => await SendAsync("/assist capture");
        stop.Click += async (_, _) => await SendAsync("/assist stop");

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += async (_, _) => await RefreshAsync();
        Loaded += async (_, _) => { timer.Start(); await RefreshAsync(); };
        Closed += (_, _) => timer.Stop();
    }

    private static void AddField(Grid grid, int row, string label, Control field)
    {
        var text = new TextBlock { Text = label, Margin = new Thickness(0, 5, 12, 5), VerticalAlignment = VerticalAlignment.Center };
        field.Margin = new Thickness(0, 3, 0, 3);
        Grid.SetRow(text, row); Grid.SetColumn(text, 0); grid.Children.Add(text);
        Grid.SetRow(field, row); Grid.SetColumn(field, 1); grid.Children.Add(field);
    }

    private string StartCommand()
    {
        var command = "/assist start " + Quote(url.Text.Trim());
        if (!string.IsNullOrWhiteSpace(transferRoot.Text)) command += " --transfer-root " + Quote(transferRoot.Text.Trim());
        if (!string.IsNullOrWhiteSpace(sendOrigin.Text)) command += " --send-origin " + Quote(sendOrigin.Text.Trim());
        return command;
    }

    private async Task SendAsync(string text)
    {
        if (busy || currentRun() is not { } runId)
        {
            notice.Text = "Start or select an active run before browser assistance.";
            return;
        }
        busy = true;
        SetEnabled(false);
        try
        {
            var reply = await FixtureClient.SendAsync(pipe,
                new Command(Guid.NewGuid(), text, ExpectedRunId: runId), CancellationToken.None);
            notice.Text = reply.Message;
            if (reply.Assistance != null) Update(reply.Assistance, runId);
        }
        catch (Exception error) when (error is System.IO.IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            notice.Text = "Coordinator connection unavailable. Reconnect to review the same assistance interaction.";
        }
        finally
        {
            busy = false;
            SetEnabled(true);
        }
    }

    private async Task RefreshAsync()
    {
        if (busy || currentRun() is not { } runId) return;
        try
        {
            var reply = await FixtureClient.SendAsync(pipe,
                new Command(Guid.NewGuid(), "/assist status", ExpectedRunId: runId), CancellationToken.None);
            if (reply.Assistance != null) Update(reply.Assistance, runId);
            else if (active == null) ownership.Text = "No active browser assistance";
        }
        catch (Exception error) when (error is System.IO.IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            ownership.Text = "Coordinator unavailable";
            interaction.Text = "Reconnect to review the same paused interaction.";
        }
    }

    private void Update(AssistanceSession[] sessions, Guid runId)
    {
        active = sessions.LastOrDefault(session => session.RunId == runId && session.ClosedAt == null);
        if (active == null)
        {
            ownership.Text = "No active browser assistance";
            interaction.Text = "Start a local check with an explicit URL scope. Transfer and send scopes are optional.";
        }
        else
        {
            ownership.Text = active.Paused
                ? $"Paused · control belongs to {(active.Owner == "screen-lock" ? "screen lock" : "you")}" 
                : "Active · control belongs to the run";
            var targets = active.KnownReferences.Take(5).Select((reference, index) =>
                $"{reference} · {active.ReferenceLabels?.ElementAtOrDefault(index) ?? "accessible target"}");
            interaction.Text = $"Interaction {active.Id:D}\n{active.Title ?? "Local browser"} · generation {active.Generation} · UI inputs {active.UiActionCount ?? 0}\n{active.Url}" +
                (active.KnownReferences.Length == 0 ? "" : "\n" + string.Join("\n", targets));
            url.Text = active.Url ?? url.Text;
            transferRoot.Text = active.TransferRoot ?? "";
            sendOrigin.Text = active.AllowedSendOrigins?.FirstOrDefault() ?? "";
        }
        start.IsEnabled = active == null;
        takeOver.IsEnabled = active is { Paused: false };
        release.IsEnabled = active is { Paused: true, Owner: "user" or "screen-lock" };
        reconnect.IsEnabled = active?.TargetId != null;
        observe.IsEnabled = active != null;
        capture.IsEnabled = active != null;
        stop.IsEnabled = active != null;
    }

    private void SetEnabled(bool enabled)
    {
        if (!enabled) { start.IsEnabled = takeOver.IsEnabled = release.IsEnabled = reconnect.IsEnabled = observe.IsEnabled = capture.IsEnabled = stop.IsEnabled = false; return; }
        if (active == null) { start.IsEnabled = true; return; }
        Update([active], active.RunId);
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
