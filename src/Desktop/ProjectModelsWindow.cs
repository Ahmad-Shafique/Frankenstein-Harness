using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Harness.Core;
using Harness.Infrastructure;

internal sealed class ProjectModelsWindow : Window
{
    private sealed record Choice(ModelRoute? Route, bool Available = true, string DefaultLabel = "Default")
    {
        public string Label => Route == null ? DefaultLabel :
            $"{Route.ConnectionId}/{Route.ModelId}{(Available ? "" : " (unavailable)")}";
    }

    public ProjectModelsWindow(Window owner, string pipe, ProjectContext? project, ModelRoute[] models, ProjectModelProfile? profile)
    {
        Owner = owner;
        Title = project == null ? "Application models" : "Project models";
        Width = 490;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(16) };
        if (project != null)
            panel.Children.Add(new TextBlock { Text = project.Root, TextWrapping = TextWrapping.Wrap });
        Content = panel;

        var choices = models.Distinct().Select(route => new Choice(route)).ToArray();
        var defaultChoice = new Choice(null, DefaultLabel: project == null ? "Default" : "Use application default");
        Choice Describe(ModelRoute? route) => route == null ? defaultChoice :
            choices.FirstOrDefault(choice => choice.Route == route) ?? new(route, false);

        ComboBox RolePicker(string role, Choice[] options, Choice? selected)
        {
            var picker = new ComboBox { ItemsSource = options, DisplayMemberPath = nameof(Choice.Label), SelectedItem = selected };
            AutomationProperties.SetName(picker, role);
            panel.Children.Add(new Label { Content = role, Target = picker });
            panel.Children.Add(picker);
            return picker;
        }

        ComboBox SingleRoute(string role, ModelRoute? route)
        {
            var selected = Describe(route);
            Choice[] options = [defaultChoice, .. choices];
            if (!selected.Available) options = [.. options, selected];
            return RolePicker(role, options, selected);
        }

        var planner = SingleRoute("Planner", profile?.Planner);
        var reviewer = SingleRoute("Reviewer", profile?.Reviewer);
        var worker = RolePicker("Worker model", choices, choices.FirstOrDefault());
        var workers = new ObservableCollection<Choice>((profile?.Workers ?? []).Select(Describe));
        var pool = new ListBox { ItemsSource = workers, DisplayMemberPath = nameof(Choice.Label), Height = 90 };
        AutomationProperties.SetName(pool, "Worker pool in dispatch order");

        var workerActions = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
        var add = new Button { Content = "Add worker" };
        var remove = new Button { Content = "Remove selected worker", Margin = new Thickness(8, 0, 0, 0) };
        workerActions.Children.Add(add);
        workerActions.Children.Add(remove);
        panel.Children.Add(workerActions);
        panel.Children.Add(pool);
        if (project != null)
            panel.Children.Add(new TextBlock { Text = "An empty worker pool uses the application default." });
        void UpdateWorkerActions()
        {
            add.IsEnabled = workers.Count < 20 && worker.SelectedItem != null;
            remove.IsEnabled = pool.SelectedIndex >= 0;
        }
        workers.CollectionChanged += (_, _) => UpdateWorkerActions();
        pool.SelectionChanged += (_, _) => UpdateWorkerActions();
        UpdateWorkerActions();
        add.Click += (_, _) =>
        {
            if (workers.Count < 20 && worker.SelectedItem is Choice selected)
            {
                workers.Add(selected);
                pool.SelectedIndex = workers.Count - 1;
            }
        };
        remove.Click += (_, _) =>
        {
            if (pool.SelectedIndex >= 0) workers.RemoveAt(pool.SelectedIndex);
        };

        var notice = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
        var save = new Button { Content = project == null ? "Save application models" : "Save project models",
            HorizontalAlignment = HorizontalAlignment.Right };
        panel.Children.Add(notice);
        panel.Children.Add(save);
        Command? pending = null;
        save.Click += async (_, _) =>
        {
            if (planner.SelectedItem is not Choice { Available: true } plannerChoice ||
                reviewer.SelectedItem is not Choice { Available: true } reviewerChoice ||
                workers.Any(choice => !choice.Available))
            {
                notice.Text = "Replace or remove unavailable models before saving.";
                return;
            }

            var update = new ProjectModelProfile(plannerChoice.Route, workers.Select(choice => choice.Route!).ToArray(),
                reviewerChoice.Route);
            var previous = pending?.SaveProfile?.Profile;
            if (previous == null || previous.Planner != update.Planner || previous.Reviewer != update.Reviewer ||
                !previous.Workers!.SequenceEqual(update.Workers!))
                pending = new Command(Guid.NewGuid(), "", SaveProfile: new(project, update));

            panel.IsEnabled = false;
            try
            {
                var reply = await FixtureClient.SendAsync(pipe, pending!, CancellationToken.None);
                if (reply.Profile != null)
                    Close();
                else
                    notice.Text = reply.Message;
            }
            catch (Exception error) when (error is System.IO.IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                notice.Text = "Coordinator connection unavailable. Save again to retry.";
            }
            finally { panel.IsEnabled = true; }
        };
    }
}
