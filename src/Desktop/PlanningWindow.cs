using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Harness.Core;
using Harness.Desktop;
using Harness.Infrastructure;
using Microsoft.Win32;

internal sealed class PlanningWindow : Window
{
    public PlanningWindow(Window owner, string pipe)
    {
        Owner = owner;
        Title = "Run planning";
        Width = 530;
        Height = 560;
        MinWidth = 340;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(16) };
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var notice = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(summary);
        var settings = new StackPanel { IsEnabled = false };
        panel.Children.Add(settings);

        TextBox Input(string name, double width)
        {
            var field = new TextBox { Width = width, HorizontalAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetName(field, name);
            return field;
        }

        WrapPanel Row(params UIElement[] elements)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };
            foreach (var element in elements) row.Children.Add(element);
            settings.Children.Add(row);
            return row;
        }

        Button Action(string label)
        {
            return new Button { Content = label, Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(5, 2, 5, 2) };
        }

        var deadline = Input("Delivery target", 110);
        deadline.ToolTip = "YYYY-MM-DD, 15d, or 1mo";
        var setDeadline = Action("Set target");
        var clearDeadline = Action("Clear target");
        Row(new Label { Content = "Delivery target", Target = deadline }, deadline, setDeadline, clearDeadline);

        var limit = Input("Manual worker limit", 42);
        var pin = Action("Pin limit");
        var automatic = Action("Use Auto");
        Row(new Label { Content = "Worker limit", Target = limit }, limit, pin, automatic);

        var policyLabel = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) };
        settings.Children.Add(policyLabel);
        var chooseSkill = Action("Preview a Markdown skill");
        var unload = Action("Unload skill");
        Row(chooseSkill, unload);
        var instructions = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 60, MaxHeight = 130,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        AutomationProperties.SetName(instructions, "Direct planning instructions");
        settings.Children.Add(new Label { Content = "Direct planning instructions", Target = instructions });
        settings.Children.Add(instructions);
        var saveInstructions = Action("Save instructions");
        var resetInstructions = Action("Reset instructions");
        Row(saveInstructions, resetInstructions);
        var refresh = Action("Refresh");
        panel.Children.Add(notice);
        panel.Children.Add(refresh);

        var lifetime = new CancellationTokenSource();
        Guid? selectedRun = null;
        Command? pending = null;
        bool editable = false;
        bool busy = false;
        string savedInstructions = "";

        async Task ReloadAsync(Command? update = null)
        {
            if (busy) return;
            busy = true;
            settings.IsEnabled = refresh.IsEnabled = false;
            try
            {
                if (update != null)
                {
                    var reply = await FixtureClient.SendAsync(pipe, update, lifetime.Token);
                    if (lifetime.IsCancellationRequested) return;
                    pending = null;
                    notice.Text = reply.Message;
                }
                var status = await FixtureClient.SendAsync(pipe, new Command(Guid.NewGuid(), "/status"), lifetime.Token);
                if (lifetime.IsCancellationRequested) return;
                selectedRun ??= status.Run?.Id;
                editable = status.Run is { Steps: < 20 } run && run.Id == selectedRun;
                if (status.Run == null || status.Run.Id != selectedRun)
                {
                    summary.Text = "No selected run. Open Planning again after starting a run.";
                    return;
                }

                var workers = status.Workers!;
                var staffing = workers.Staffing;
                var target = staffing?.Deadline?.ToLocalTime();
                var forecast = staffing?.Recommendation;
                var remaining = target - DateTimeOffset.Now;
                summary.Text = $"{status.Run.Goal}\n{(editable ? "" : "Run ended · ")}" +
                    $"{(staffing?.Manual == true ? "Manual" : "Auto")} · {workers.Active}/{workers.Limit} workers" +
                    (workers.Draining ? " · draining" : "") +
                    (target == null ? "\nNo delivery target" :
                        $"\nTarget {target:yyyy-MM-dd HH:mm zzz} · {Math.Max(0, remaining!.Value.TotalHours):0.#} hours left") +
                    (forecast == null ? "\nAwaiting a staffing forecast" :
                        $"\nRecommended {forecast.Workers} · estimated duration {forecast.Duration?.ToString("g") ?? "unavailable"}\n{forecast.Reason}");
                limit.Text = workers.Limit.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var policy = status.Run.Policy;
                policyLabel.Text = policy?.Skill is { } skill
                    ? $"Planning skill · {skill.Name}\nSHA-256 {skill.Sha256}"
                    : "Planning method · Built-in decomposition";
                var currentInstructions = policy?.Instructions ?? "";
                if (instructions.Text == savedInstructions || update?.Text == "/planning reset" ||
                    update?.Text.StartsWith("/planning instructions ", StringComparison.Ordinal) == true)
                    instructions.Text = currentInstructions;
                savedInstructions = currentInstructions;
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                if (!lifetime.IsCancellationRequested)
                    notice.Text = "Coordinator connection unavailable. Try again.";
            }
            finally
            {
                busy = false;
                if (!lifetime.IsCancellationRequested)
                {
                    settings.IsEnabled = editable;
                    refresh.IsEnabled = true;
                }
            }
        }

        Task SubmitAsync(string text, PlanningSkillSelection? skill = null)
        {
            if (!editable || busy) return Task.CompletedTask;
            if (pending == null || pending.Text != text || pending.LoadPlanningSkill != skill)
                pending = new Command(Guid.NewGuid(), text, LoadPlanningSkill: skill, ExpectedRunId: selectedRun);
            return ReloadAsync(pending);
        }

        Loaded += async (_, _) => await ReloadAsync();
        refresh.Click += async (_, _) => await ReloadAsync();
        setDeadline.Click += async (_, _) => await SubmitAsync("/deadline " + deadline.Text.Trim());
        clearDeadline.Click += async (_, _) => await SubmitAsync("/deadline none");
        pin.Click += async (_, _) => await SubmitAsync("/workers " + limit.Text.Trim());
        automatic.Click += async (_, _) => await SubmitAsync("/workers auto");
        unload.Click += async (_, _) => await SubmitAsync("/planning unload");
        resetInstructions.Click += async (_, _) => await SubmitAsync("/planning reset");
        saveInstructions.Click += async (_, _) => await SubmitAsync(string.IsNullOrWhiteSpace(instructions.Text)
            ? "/planning reset" : "/planning instructions " + instructions.Text.Trim());
        chooseSkill.Click += async (_, _) =>
        {
            var picker = new OpenFileDialog { Filter = "Markdown files (*.md;*.markdown)|*.md;*.markdown", CheckFileExists = true };
            if (picker.ShowDialog(this) != true || selectedRun is not { } runId) return;
            try
            {
                var markdown = await File.ReadAllTextAsync(picker.FileName, lifetime.Token);
                if (lifetime.IsCancellationRequested) return;
                var skill = new PlanningSkillSelection(runId, Path.GetFileName(picker.FileName), markdown);
                if (PreviewSkill(skill)) await SubmitAsync("", skill);
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                if (!lifetime.IsCancellationRequested) notice.Text = "The selected Markdown file could not be read.";
            }
        };
        Closed += (_, _) =>
        {
            lifetime.Cancel();
            lifetime.Dispose();
        };
    }

    private bool PreviewSkill(PlanningSkillSelection skill)
    {
        var preview = new Window { Owner = this, Title = $"Preview {skill.Name}", Width = 510, Height = 430,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        M4NativeTheme.Apply(preview);
        var content = new DockPanel { Margin = new Thickness(16) };
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(skill.Markdown)));
        var label = new TextBlock { Text = $"SHA-256 {digest}", TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(label, Dock.Top);
        content.Children.Add(label);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var activate = new Button { Content = "Activate skill", IsEnabled = !string.IsNullOrWhiteSpace(skill.Markdown) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
        activate.Click += (_, _) => preview.DialogResult = true;
        actions.Children.Add(activate);
        actions.Children.Add(cancel);
        DockPanel.SetDock(actions, Dock.Bottom);
        content.Children.Add(actions);
        content.Children.Add(new TextBox { Text = skill.Markdown, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        preview.Content = content;
        return preview.ShowDialog() == true;
    }
}
