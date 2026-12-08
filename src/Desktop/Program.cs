using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Harness.Core;
using Harness.Desktop;
using Harness.Infrastructure;
using Forms = System.Windows.Forms;

internal static class Program
{
    private sealed record SessionItem(SessionSummary Summary)
    {
        public string Label
        {
            get
            {
                var badge = Summary.Archived ? "[Archived]" : "[Active]";
                var project = string.IsNullOrWhiteSpace(Summary.ProjectRoot)
                    ? "No project"
                    : Path.GetFileName(Summary.ProjectRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                var shortGoal = Summary.Goal.Length > 52 ? Summary.Goal[..49] + "..." : Summary.Goal;
                return $"{badge} {shortGoal}\n{project} · {Summary.RouteDisplay} · cursor {Summary.Cursor}";
            }
        }
    }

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

        if (args is ["--start-coordinator", var stateDirectory])
        {
            Environment.ExitCode = StartCoordinatorForSignIn(stateDirectory);
            return;
        }

        var pipe = args.Length >= 1 ? args[0] : FixtureProtocol.PipeName;

        // A0 spike entry: launch the T3 host bridge window directly, e.g.
        //   CustomHarness --m4-host
        //   CustomHarness --m4-host <pipeName>
        if (args.Length >= 1 && args[0] == "--m4-host")
        {
            var spikePipe = args.Length >= 2 ? args[1] : FixtureProtocol.PipeName;
            var spikeApp = new Application { ShutdownMode = ShutdownMode.OnLastWindowClose };
            spikeApp.Run(new M4HostWindow(spikePipe));
            return;
        }

        // C1 desktop workspace entries, e.g.
        //   CustomHarness --m4-desktop            (clean view)
        //   CustomHarness --m4-desktop-demo       (K0 scenario strip for captures)
        //   CustomHarness --m4-desktop [demo] <pipeName>
        if (args.Length >= 1 && (args[0] == "--m4-desktop" || args[0] == "--m4-desktop-demo"))
        {
            var demoSwitch = args[0] == "--m4-desktop-demo";
            var rest = args.Skip(1).ToList();
            var desktopPipe = rest.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) ?? FixtureProtocol.PipeName;
            var demoArg = demoSwitch || rest.Contains("--demo", StringComparer.Ordinal);
            var desktopApp = new Application { ShutdownMode = ShutdownMode.OnLastWindowClose };
            desktopApp.Run(new M4DesktopWindow(desktopPipe, demoArg));
            return;
        }

        var palette = new ThemePalette();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var window = new Window
        {
            Title = "Frankenstein Harness",
            Width = 1080,
            Height = 680,
            MinWidth = 420,
            MinHeight = 320,
            FontSize = 14
        };

        // --- Shared state ---
        Guid? activeCoordinatorRunId = null;
        Guid? selectedRunId = null;
        bool selectedArchived = false;
        bool selectedReadOnly = false;
        PlannedTask[]? latestPlan = null;
        Dictionary<string, ModelBinding>? latestBindings = null;
        ModelRoute[] latestRoutes = [];
        SessionSummary[] latestSessions = [];
        bool navManuallyToggled = false;
        bool navVisible = true;
        bool detailVisible = true;
        string activeSurface = "Conversation";
        string activeDetailTab = "Changes";
        bool suppressSessionSelection = false;
        var exiting = false;
        var busy = false;
        var latestActiveEvent = 0;
        Command? pending = null;
        Command? projectRequest = null;

        // --- Header (pinned planner + active session goal + route/status + quick toggles) ---
        var goalTitle = new TextBlock
        {
            Text = "Ready for a goal",
            FontSize = 17,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxHeight = 48
        };
        AutomationProperties.SetName(goalTitle, "Active session goal");

        var sessionMeta = new TextBlock
        {
            Text = "Connecting to coordinator · Route: unknown",
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        AutomationProperties.SetName(sessionMeta, "Session status and model route");

        var navToggle = new Button { Content = "Nav", Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(4, 0, 0, 0), ToolTip = "Toggle workspace navigation (Ctrl+B)" };
        AutomationProperties.SetName(navToggle, "Toggle workspace navigation");

        var detailToggle = new Button { Content = "Details", Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(4, 0, 0, 0), ToolTip = "Toggle contextual details panel (Ctrl+D)" };
        AutomationProperties.SetName(detailToggle, "Toggle details panel");

        var switchModelButton = new Button { Content = "Switch model", Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(4, 0, 0, 0) };
        AutomationProperties.SetName(switchModelButton, "Switch model");

        var headerActions = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        headerActions.Children.Add(navToggle);
        headerActions.Children.Add(detailToggle);
        headerActions.Children.Add(switchModelButton);

        var headerInfo = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        headerInfo.Children.Add(goalTitle);
        headerInfo.Children.Add(sessionMeta);

        var portrait = WorkspaceTimeline.Avatar("planner-portrait.png", 40);
        portrait.Margin = new Thickness(0, 0, 10, 0);
        portrait.VerticalAlignment = VerticalAlignment.Center;

        var headerDock = new DockPanel { Margin = new Thickness(12, 8, 12, 8), LastChildFill = true };
        DockPanel.SetDock(portrait, Dock.Left);
        DockPanel.SetDock(headerActions, Dock.Right);
        headerDock.Children.Add(portrait);
        headerDock.Children.Add(headerActions);
        headerDock.Children.Add(headerInfo);
        AutomationProperties.SetName(headerDock, "Pinned planner header");

        var headerSurface = new Border { Child = headerDock, BorderThickness = new Thickness(0, 0, 0, 1) };

        // --- Left Workspace / Session Navigation Rail ---
        var workspaceProjectLabel = new TextBlock
        {
            Text = "Empty workspace · No project selected",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6)
        };
        AutomationProperties.SetName(workspaceProjectLabel, "Selected workspace project");

        var sessionFilter = new TextBox { MinHeight = 26, Margin = new Thickness(0, 0, 0, 6), ToolTip = "Filter sessions by project, goal, or run ID" };
        AutomationProperties.SetName(sessionFilter, "Filter sessions");

        var sessionList = new ListBox
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            BorderThickness = new Thickness(1),
            MinHeight = 80
        };
        var sessionTextFactory = new FrameworkElementFactory(typeof(TextBlock));
        sessionTextFactory.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(SessionItem.Label)));
        sessionTextFactory.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        sessionTextFactory.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 3, 2, 3));
        sessionList.ItemTemplate = new DataTemplate { VisualTree = sessionTextFactory };
        AutomationProperties.SetName(sessionList, "Workspace sessions");
        ScrollViewer.SetHorizontalScrollBarVisibility(sessionList, ScrollBarVisibility.Disabled);

        var surfaceButtons = new Dictionary<string, Button>(StringComparer.Ordinal);
        var surfaceNav = new WrapPanel { Margin = new Thickness(0, 8, 0, 6) };
        foreach (var label in new[] { "Conversation", "Activity", "Plan", "Changes", "Readiness" })
        {
            var btn = new Button
            {
                Content = label,
                Margin = new Thickness(0, 0, 4, 4),
                Padding = new Thickness(8, 3, 8, 3)
            };
            AutomationProperties.SetName(btn, $"Open {label} view");
            surfaceButtons[label] = btn;
            surfaceNav.Children.Add(btn);
        }

        var planning = new Button { Content = "Planning", Margin = new Thickness(0, 0, 4, 4), Padding = new Thickness(7, 3, 7, 3) };
        var usageDetails = new Button { Content = "Usage", Margin = new Thickness(0, 0, 4, 4), Padding = new Thickness(7, 3, 7, 3) };
        var projectModels = new Button { Content = "Project models", Margin = new Thickness(0, 0, 4, 4), Padding = new Thickness(7, 3, 7, 3) };
        var applicationModels = new Button { Content = "App models", Margin = new Thickness(0, 0, 4, 4), Padding = new Thickness(7, 3, 7, 3) };
        var assistance = new Button { Content = "Assistance", Margin = new Thickness(0, 0, 4, 4), Padding = new Thickness(7, 3, 7, 3) };
        var t3Host = new Button { Content = "T3 host", Margin = new Thickness(0, 0, 4, 4), Padding = new Thickness(7, 3, 7, 3) };
        var t3Desktop = new Button { Content = "T3 desktop", Margin = new Thickness(0, 0, 4, 4), Padding = new Thickness(7, 3, 7, 3) };
        AutomationProperties.SetName(planning, "Open planning controls");
        AutomationProperties.SetName(usageDetails, "Open usage details");
        AutomationProperties.SetName(projectModels, "Open project model settings");
        AutomationProperties.SetName(applicationModels, "Open application model settings");
        AutomationProperties.SetName(assistance, "Open browser and desktop assistance");
        AutomationProperties.SetName(t3Host, "Open T3 host spike window");
        AutomationProperties.SetName(t3Desktop, "Open T3 desktop workspace window");

        var toolNav = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        toolNav.Children.Add(planning);
        toolNav.Children.Add(usageDetails);
        toolNav.Children.Add(projectModels);
        toolNav.Children.Add(applicationModels);
        toolNav.Children.Add(assistance);
        toolNav.Children.Add(t3Host);
        toolNav.Children.Add(t3Desktop);

        var navTop = new StackPanel();
        var workspaceHeading = new TextBlock { Text = "Workspace & Sessions", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
        navTop.Children.Add(workspaceHeading);
        navTop.Children.Add(workspaceProjectLabel);
        navTop.Children.Add(new TextBlock { Text = "Filter sessions (Ctrl+1)", FontSize = 11 });
        navTop.Children.Add(sessionFilter);

        var navBottom = new StackPanel();
        navBottom.Children.Add(surfaceNav);
        navBottom.Children.Add(toolNav);

        var navDock = new DockPanel { Margin = new Thickness(8) };
        DockPanel.SetDock(navTop, Dock.Top);
        DockPanel.SetDock(navBottom, Dock.Bottom);
        navDock.Children.Add(navTop);
        navDock.Children.Add(navBottom);
        navDock.Children.Add(sessionList);

        var navRail = new Border
        {
            Child = navDock,
            Width = 248,
            BorderThickness = new Thickness(0, 0, 1, 0)
        };

        // --- Center Conversation + Composer ---
        var archivedBanner = new Border
        {
            Visibility = Visibility.Collapsed,
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(0, 0, 0, 6),
            BorderThickness = new Thickness(1)
        };
        var archivedBannerText = new TextBlock
        {
            Text = "Archived session · Read-only history. Select the active session to send direction or switch models.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold
        };
        archivedBanner.Child = archivedBannerText;

        var projectLabel = new TextBlock { Text = "No project selected", TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        var revision = new TextBox { Text = "HEAD", Width = 96, ToolTip = "Git base revision" };
        AutomationProperties.SetName(revision, "Git base revision");
        var chooseProject = new Button { Content = "Select project", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(7, 2, 7, 2) };
        var launchCsv = new Button { Content = "Run offline CSV", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(7, 2, 7, 2) };
        var workerLimit = new TextBox { Width = 40, Text = "2", ToolTip = "Worker limit from 1 through 20" };
        AutomationProperties.SetName(workerLimit, "Worker limit");
        var applyWorkers = new Button { Content = "Set workers", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(7, 2, 7, 2) };
        var automaticWorkers = new Button { Content = "Auto workers", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(7, 2, 7, 2) };
        var workers = new TextBlock { Margin = new Thickness(8, 3, 0, 0), Text = "Workers", FontSize = 12 };
        var usageLabel = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) };

        var projectRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
        projectRow.Children.Add(new TextBlock { Text = "Base:", Margin = new Thickness(0, 3, 4, 0), FontSize = 12 });
        projectRow.Children.Add(revision);
        projectRow.Children.Add(chooseProject);
        projectRow.Children.Add(launchCsv);

        var workerRow = new WrapPanel();
        workerRow.Children.Add(workerLimit);
        workerRow.Children.Add(applyWorkers);
        workerRow.Children.Add(automaticWorkers);
        workerRow.Children.Add(workers);

        var settingsStack = new StackPanel { Margin = new Thickness(4) };
        settingsStack.Children.Add(projectLabel);
        settingsStack.Children.Add(projectRow);
        settingsStack.Children.Add(workerRow);
        settingsStack.Children.Add(usageLabel);

        var projectSettings = new Expander
        {
            Header = "Project & worker settings",
            IsExpanded = false,
            Margin = new Thickness(0, 0, 0, 4),
            Content = new ScrollViewer { Content = settingsStack, MaxHeight = 110, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        };
        AutomationProperties.SetName(projectSettings, "Project and worker settings");

        var timeline = new WorkspaceTimeline();
        var changesPanel = new ChangesPanel(palette);
        var readinessPanel = new ReadinessPanel(palette);

        // Separate host containers so Changes/Readiness can live in right detail pane on wide screens
        // or inside the center stack on narrow screens (<= 840px).
        var centerContentHost = new Grid();
        centerContentHost.Children.Add(timeline);

        var notice = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        AutomationProperties.SetName(notice, "Status notice");
        var noticePanel = new ScrollViewer
        {
            Content = notice,
            MaxHeight = 46,
            Margin = new Thickness(0, 4, 0, 4),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };

        // Composer with visible recipient indicator
        var recipientPicker = new ComboBox
        {
            MinWidth = 110,
            ItemsSource = new[] { "planner" },
            SelectedIndex = 0,
            Margin = new Thickness(6, 0, 8, 0)
        };
        AutomationProperties.SetName(recipientPicker, "Composer recipient");

        var recipientBadge = new TextBlock
        {
            Text = "Sending to: planner",
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(recipientBadge, "Active composer recipient");

        var recipientRow = new WrapPanel { Margin = new Thickness(0, 2, 0, 4) };
        recipientRow.Children.Add(new TextBlock { Text = "Recipient:", FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
        recipientRow.Children.Add(recipientPicker);
        recipientRow.Children.Add(recipientBadge);

        var command = new TextBox
        {
            MinHeight = 32,
            Margin = new Thickness(0, 0, 8, 0),
            Padding = new Thickness(6, 4, 6, 4),
            ToolTip = "Enter direction for the selected recipient or /help for commands (Ctrl+2)"
        };
        AutomationProperties.SetName(command, "Direction and command input");

        var send = new Button { Content = "Send", MinWidth = 72, Padding = new Thickness(10, 4, 10, 4) };
        AutomationProperties.SetName(send, "Send direction");

        var inputDock = new DockPanel();
        DockPanel.SetDock(send, Dock.Right);
        inputDock.Children.Add(send);
        inputDock.Children.Add(command);

        var composerStack = new StackPanel();
        composerStack.Children.Add(recipientRow);
        composerStack.Children.Add(inputDock);

        var centerDock = new DockPanel { Margin = new Thickness(10, 6, 10, 8) };
        DockPanel.SetDock(archivedBanner, Dock.Top);
        DockPanel.SetDock(projectSettings, Dock.Top);
        DockPanel.SetDock(composerStack, Dock.Bottom);
        DockPanel.SetDock(noticePanel, Dock.Bottom);
        centerDock.Children.Add(archivedBanner);
        centerDock.Children.Add(projectSettings);
        centerDock.Children.Add(composerStack);
        centerDock.Children.Add(noticePanel);
        centerDock.Children.Add(centerContentHost);

        // --- Right Contextual Detail Pane (Changes | Activity | Plan | Readiness) ---
        var detailTabBar = new WrapPanel { Margin = new Thickness(6, 6, 6, 4) };
        var detailTabButtons = new Dictionary<string, Button>(StringComparer.Ordinal);
        foreach (var tab in new[] { "Changes", "Activity", "Plan", "Readiness" })
        {
            var tabButton = new Button { Content = tab, Margin = new Thickness(0, 0, 4, 2), Padding = new Thickness(8, 3, 8, 3) };
            AutomationProperties.SetName(tabButton, $"Detail tab {tab}");
            detailTabButtons[tab] = tabButton;
            detailTabBar.Children.Add(tabButton);
        }

        var detailContentHost = new Grid();
        var detailDock = new DockPanel();
        DockPanel.SetDock(detailTabBar, Dock.Top);
        detailDock.Children.Add(detailTabBar);
        detailDock.Children.Add(detailContentHost);

        var detailPane = new Border
        {
            Child = detailDock,
            Width = 340,
            BorderThickness = new Thickness(1, 0, 0, 0)
        };

        // --- Root Workspace ---
        var bodyDock = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(navRail, Dock.Left);
        DockPanel.SetDock(detailPane, Dock.Right);
        bodyDock.Children.Add(navRail);
        bodyDock.Children.Add(detailPane);
        bodyDock.Children.Add(centerDock);

        var workspaceRoot = new DockPanel();
        DockPanel.SetDock(headerSurface, Dock.Top);
        workspaceRoot.Children.Add(headerSurface);
        workspaceRoot.Children.Add(bodyDock);
        window.Content = workspaceRoot;

        // --- Helper functions for theming, layout, and panels ---
        void ApplyTheme()
        {
            palette.Refresh();
            window.Background = palette.Canvas;
            window.Foreground = palette.Text;
            headerSurface.Background = palette.Surface;
            headerSurface.BorderBrush = palette.Border;
            goalTitle.Foreground = palette.Text;
            sessionMeta.Foreground = palette.Muted;
            navRail.Background = palette.Rail;
            navRail.BorderBrush = palette.Border;
            workspaceHeading.Foreground = palette.Text;
            workspaceProjectLabel.Foreground = palette.Muted;
            sessionList.Background = palette.Surface;
            sessionList.Foreground = palette.Text;
            sessionList.BorderBrush = palette.Border;
            detailPane.Background = palette.Surface;
            detailPane.BorderBrush = palette.Border;
            archivedBanner.Background = palette.WarningSurface;
            archivedBanner.BorderBrush = palette.Border;
            archivedBannerText.Foreground = palette.WarningText;
            recipientBadge.Foreground = palette.Accent;
            notice.Foreground = palette.Muted;
            timeline.ApplyTheme(palette);
            changesPanel.ApplyTheme(palette);
            readinessPanel.ApplyTheme(palette);
            HighlightActiveButtons();
        }

        void HighlightActiveButtons()
        {
            foreach (var (name, button) in surfaceButtons)
            {
                var isCurrent = activeSurface == name;
                button.FontWeight = isCurrent ? FontWeights.Bold : FontWeights.Normal;
                button.Background = isCurrent ? palette.AccentSurface : palette.Surface;
                button.BorderBrush = isCurrent ? palette.Accent : palette.Border;
            }
            foreach (var (name, button) in detailTabButtons)
            {
                var isCurrent = activeDetailTab == name;
                button.FontWeight = isCurrent ? FontWeights.Bold : FontWeights.Normal;
                button.Background = isCurrent ? palette.AccentSurface : palette.Surface;
                button.BorderBrush = isCurrent ? palette.Accent : palette.Border;
            }
        }

        void Detach(UIElement element)
        {
            if (VisualTreeHelper.GetParent(element) is Panel parent)
                parent.Children.Remove(element);
        }

        bool IsWideEnoughForSideDetail() => window.ActualWidth >= 840;

        bool lastWasNarrow = false;
        void ArrangePanels()
        {
            var sideDetail = IsWideEnoughForSideDetail() && detailVisible;
            var narrow = window.ActualWidth < 660;
            if (narrow != lastWasNarrow)
            {
                lastWasNarrow = narrow;
                navManuallyToggled = false;
            }
            if (!navManuallyToggled)
                navVisible = !narrow;

            navRail.Visibility = navVisible ? Visibility.Visible : Visibility.Collapsed;
            navRail.Width = narrow ? Math.Min(210, Math.Max(150, window.ActualWidth * 0.45)) : 248;
            detailPane.Visibility = sideDetail ? Visibility.Visible : Visibility.Collapsed;
            detailPane.Width = window.ActualWidth >= 1280 ? 420 : 330;

            // Keep goal title compact at 420x320 so composer is always reachable
            goalTitle.FontSize = window.ActualHeight < 400 ? 14 : 17;
            goalTitle.MaxHeight = window.ActualHeight < 400 ? 34 : 48;
            portrait.Width = portrait.Height = window.ActualHeight < 400 ? 28 : 40;

            Detach(timeline);
            Detach(changesPanel);
            Detach(readinessPanel);
            centerContentHost.Children.Clear();
            detailContentHost.Children.Clear();

            if (sideDetail)
            {
                // Side-by-side DeepSeek layout: Conversation/Plan/Activity in center; active detail in right pane.
                if (activeSurface is "Changes" or "Readiness")
                {
                    centerContentHost.Children.Add(timeline);
                    timeline.Show("Conversation");
                    activeDetailTab = activeSurface;
                }
                else
                {
                    centerContentHost.Children.Add(timeline);
                    timeline.Show(activeSurface);
                }

                if (activeDetailTab == "Changes")
                    detailContentHost.Children.Add(changesPanel);
                else if (activeDetailTab == "Readiness")
                    detailContentHost.Children.Add(readinessPanel);
                else
                {
                    // Activity or Plan in side pane -> show summary mirror or move timeline view when user picked it
                    var mirror = new TextBlock
                    {
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(10),
                        Foreground = palette.Muted,
                        Text = activeDetailTab == "Activity"
                            ? "Live Activity is shown in the main timeline. Switch center view to Activity or open Changes / Readiness here."
                            : "Accepted Plan is shown in the main timeline. Switch center view to Plan or open Changes / Readiness here."
                    };
                    detailContentHost.Children.Add(mirror);
                }
            }
            else
            {
                // Narrow / single-column layout: center pane hosts whichever surface is selected.
                if (activeSurface == "Changes")
                    centerContentHost.Children.Add(changesPanel);
                else if (activeSurface == "Readiness")
                    centerContentHost.Children.Add(readinessPanel);
                else
                {
                    centerContentHost.Children.Add(timeline);
                    timeline.Show(activeSurface);
                }
            }

            HighlightActiveButtons();
        }

        void UpdateRecipientChoices(PlannedTask[]? plan)
        {
            var previous = recipientPicker.SelectedItem as string ?? "planner";
            var items = new List<string> { "planner" };
            if (plan != null)
            {
                foreach (var task in plan)
                {
                    var key = $"task:{task.Id}";
                    if (!items.Contains(key, StringComparer.Ordinal))
                        items.Add(key);
                }
            }
            recipientPicker.ItemsSource = items;
            recipientPicker.SelectedItem = items.Contains(previous, StringComparer.Ordinal) ? previous : "planner";
            UpdateComposerAvailability();
        }

        void UpdateComposerAvailability()
        {
            var recipient = recipientPicker.SelectedItem as string ?? "planner";
            var readOnlyMode = selectedArchived || selectedReadOnly;
            archivedBanner.Visibility = selectedArchived ? Visibility.Visible : Visibility.Collapsed;
            command.IsEnabled = !busy && !selectedArchived;
            send.IsEnabled = !busy && !selectedArchived;
            recipientPicker.IsEnabled = !busy && !selectedArchived;
            switchModelButton.IsEnabled = !busy && selectedRunId != null && !readOnlyMode;
            recipientBadge.Text = selectedArchived
                ? "Archived session · read-only"
                : $"Sending to: {recipient}";
        }

        recipientPicker.SelectionChanged += (_, _) => UpdateComposerAvailability();

        void ApplySessionHeader(Guid runId, string goal, RunLifecycle lifecycle, bool archived, string routeDisplay, int cursor, ProjectContext? project)
        {
            goalTitle.Text = string.IsNullOrWhiteSpace(goal) ? "Untitled goal" : goal;
            goalTitle.ToolTip = goal;
            var shortId = runId.ToString("D")[..8];
            var modeTag = archived ? "Archived · Read-only" : lifecycle.ToString();
            var routeText = string.IsNullOrWhiteSpace(routeDisplay) ? SessionRouteDisplay.Unknown : routeDisplay;
            sessionMeta.Text = $"{modeTag} · Route: {routeText} · Run {shortId} · cursor {cursor}";
            sessionMeta.ToolTip = $"Run {runId:D}\nRoute: {routeText}\nProject: {project?.Root ?? "none"}\nCursor: {cursor}";
        }

        void UpdateSessionsList(SessionSummary[] sessions)
        {
            latestSessions = sessions;
            suppressSessionSelection = true;
            try
            {
                var items = sessions.Select(item => new SessionItem(item)).ToArray();
                sessionList.ItemsSource = items;
                var targetId = selectedRunId ?? activeCoordinatorRunId;
                var matchIndex = targetId == null
                    ? -1
                    : Array.FindIndex(items, item => item.Summary.RunId == targetId.Value);
                if (matchIndex >= 0)
                    sessionList.SelectedIndex = matchIndex;
            }
            finally
            {
                suppressSessionSelection = false;
            }
        }

        // --- Tray icon ---
        using var tray = new Forms.NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Application,
            Text = "Frankenstein Harness",
            Visible = true,
            ContextMenuStrip = new Forms.ContextMenuStrip()
        };

        void OpenWindow()
        {
            window.Show();
            window.WindowState = WindowState.Normal;
            window.Activate();
        }

        // --- Coordinator RPC helpers ---
        async Task RefreshSessionsAsync()
        {
            try
            {
                var filter = sessionFilter.Text.Trim();
                var text = filter.Length == 0 ? "/sessions" : $"/sessions {filter}";
                var reply = await FixtureClient.SendAsync(pipe, new Command(Guid.NewGuid(), text), CancellationToken.None);
                if (reply.Sessions is { } report)
                    UpdateSessionsList(report.Sessions);
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                // Will retry on next poll or user refresh.
            }
        }

        async Task OpenSelectedSessionAsync(Guid runId)
        {
            try
            {
                var cursor = timeline.CursorFor(runId);
                var reply = await FixtureClient.SendAsync(pipe, new Command(Guid.NewGuid(), $"/session {runId:D} {cursor}"), CancellationToken.None);
                if (reply.Session is not { } snapshot)
                {
                    notice.Text = reply.Message;
                    return;
                }
                selectedRunId = snapshot.RunId;
                selectedArchived = snapshot.Archived;
                selectedReadOnly = snapshot.ReadOnly;
                latestPlan = snapshot.Plan;
                latestBindings = snapshot.Bindings;
                if (snapshot.AvailableRoutes.Length > 0)
                    latestRoutes = snapshot.AvailableRoutes;

                timeline.UpdateSession(snapshot.RunId, snapshot.Events, snapshot.Plan, updatePlan: true);
                ApplySessionHeader(snapshot.RunId, snapshot.Goal, snapshot.Lifecycle, snapshot.Archived,
                    snapshot.RouteDisplay, timeline.CursorFor(snapshot.RunId), snapshot.Project);
                UpdateRecipientChoices(snapshot.Plan);
                UpdateComposerAvailability();
                notice.Text = reply.Message;
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                notice.Text = "Coordinator connection unavailable while opening session.";
            }
        }

        async Task RefreshChangesAsync()
        {
            try
            {
                var reply = await FixtureClient.SendAsync(pipe, new Command(Guid.NewGuid(), "/changes"), CancellationToken.None);
                changesPanel.Update(reply.Changes, reply.Message);
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                changesPanel.ShowEmpty("Coordinator connection unavailable while querying Git changes.");
            }
        }

        async Task RunDoctorAsync()
        {
            try
            {
                var reply = await FixtureClient.SendAsync(pipe, new Command(Guid.NewGuid(), "/doctor"), CancellationToken.None);
                readinessPanel.UpdateReadiness(reply.Readiness, reply.Message);
                notice.Text = reply.Message;
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                readinessPanel.UpdateReadiness(null, "Coordinator connection unavailable.");
            }
        }

        async Task PreviewHandoffAsync()
        {
            try
            {
                var reply = await FixtureClient.SendAsync(pipe, new Command(Guid.NewGuid(), "/handoff preview"), CancellationToken.None);
                readinessPanel.UpdateHandoff(reply.Handoff, reply.Message);
                notice.Text = reply.Message;
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                readinessPanel.UpdateHandoff(null, "Coordinator connection unavailable.");
            }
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
                {
                    var shortSha = project.BaseCommit[..Math.Min(12, project.BaseCommit.Length)];
                    var text = $"{project.Root} · {shortSha}" + (project.HasLocalEdits ? " · Local edits" : "");
                    projectLabel.Text = text;
                    workspaceProjectLabel.Text = $"{Path.GetFileName(project.Root.TrimEnd('\\', '/'))} · {shortSha}" +
                        (project.HasLocalEdits ? " · dirty" : "");
                    workspaceProjectLabel.ToolTip = project.Root;
                }
                else if (request.Text == "/status")
                {
                    workspaceProjectLabel.Text = "Empty workspace · No project selected";
                }

                if (request.Text == "/status" && reply.Usage is { } currentUsage)
                    usageLabel.Text = UsageText.Compact(currentUsage);
                if (reply.Workers is { } workerStatus)
                {
                    workers.Text = $"Workers {workerStatus.Active}/{workerStatus.Limit}" +
                        (workerStatus.Draining ? " · draining" : "") +
                        (workerStatus.Staffing?.Manual == true ? " · Manual" : " · Auto") +
                        (workerStatus.Staffing?.Recommendation is { } estimate ? $" · rec {estimate.Workers}" : "");
                }
                if (reply.Bindings is { } bindings)
                    latestBindings = bindings;
                if (reply.Models is { Length: > 0 } routes)
                    latestRoutes = routes;
                if (reply.Changes is { } changesReport)
                    changesPanel.Update(changesReport, reply.Message);
                if (reply.Readiness is { } readinessReport)
                    readinessPanel.UpdateReadiness(readinessReport, reply.Message);
                if (reply.Handoff is { } handoffReport)
                    readinessPanel.UpdateHandoff(handoffReport, reply.Message);

                if (reply.Run is { } run)
                {
                    var completed = activeCoordinatorRunId == run.Id && latestActiveEvent > 0 &&
                        tray.Text == "Harness working" && run.Steps == 20;
                    var isNewActiveRun = activeCoordinatorRunId != run.Id;
                    activeCoordinatorRunId = run.Id;
                    latestActiveEvent = run.Events.Length;

                    // Only follow the active run automatically if the user hasn't explicitly pinned an archived session.
                    if (!selectedArchived || selectedRunId == null || selectedRunId == run.Id || interactive && request.Text.StartsWith("/goal ", StringComparison.Ordinal))
                    {
                        selectedRunId = run.Id;
                        selectedArchived = false;
                        selectedReadOnly = run.Steps == 20 || run.Lifecycle is RunLifecycle.Completed or RunLifecycle.Cancelled or RunLifecycle.Rejected;
                        if (reply.Plan != null)
                        {
                            latestPlan = reply.Plan;
                            UpdateRecipientChoices(reply.Plan);
                        }
                        timeline.Update(run, reply.Plan ?? latestPlan, request.Text is "/status" or "/estimate" ||
                            request.Text.StartsWith("/estimate ", StringComparison.Ordinal) || isNewActiveRun);

                        var (_, resolvedDisplay) = SessionRouteDisplay.Resolve(run, reply.Bindings ?? latestBindings, null);
                        var routeDisplay = resolvedDisplay == SessionRouteDisplay.Unknown
                            ? (run.ProjectCsv || run.TextEdit == null && run.RunProviders == null
                                ? "Fixture mode · unknown"
                                : SessionRouteDisplay.Unknown)
                            : resolvedDisplay;
                        ApplySessionHeader(run.Id, run.Goal, run.Lifecycle, archived: false,
                            routeDisplay, timeline.CursorFor(run.Id), run.Project);
                    }

                    tray.Text = run.Lifecycle switch
                    {
                        RunLifecycle.Paused => "Harness paused",
                        RunLifecycle.Cancelled => "Harness cancelled",
                        RunLifecycle.Rejected => "Harness needs attention",
                        _ => run.Steps == 20 ? "Harness finished" : "Harness working"
                    };
                    if (completed && !window.IsVisible && run.Lifecycle == RunLifecycle.Completed)
                        tray.ShowBalloonTip(4000, "Frankenstein Harness", "Run completed.", Forms.ToolTipIcon.Info);
                }
                else if (reply.Run is null && !selectedArchived)
                {
                    selectedRunId = null;
                    selectedReadOnly = false;
                    goalTitle.Text = "Ready for a goal";
                    sessionMeta.Text = "Ready · No active session · Enter /goal <text> below";
                    timeline.ShowEmpty("No active session. Enter /goal <text> or select a project to begin.");
                    tray.Text = "Harness ready";
                }

                if (interactive)
                {
                    pending = null;
                    if (command.Text == request.Text || !request.Text.StartsWith("/steer ", StringComparison.Ordinal))
                        command.Clear();
                    else
                        command.Clear();
                    notice.Text = reply.Message;
                    if (request.SelectProject != null) projectRequest = null;
                    await RefreshSessionsAsync();
                }
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                sessionMeta.Text = "Coordinator unavailable · retrying automatically";
                tray.Text = "Harness needs attention";
            }
            finally
            {
                busy = false;
                chooseProject.IsEnabled = launchCsv.IsEnabled = applyWorkers.IsEnabled = automaticWorkers.IsEnabled = true;
                UpdateComposerAvailability();
            }
        }

        async Task SubmitAsync()
        {
            if (busy || selectedArchived || string.IsNullOrWhiteSpace(command.Text)) return;
            var raw = command.Text.Trim();
            var recipient = recipientPicker.SelectedItem as string ?? "planner";
            var wireText = raw.StartsWith('/') || recipient == "planner"
                ? raw
                : $"/steer {recipient} {raw}";
            Guid? expectedRun = wireText.StartsWith("/goal ", StringComparison.Ordinal) || wireText.StartsWith("/run-", StringComparison.Ordinal) || wireText.StartsWith("/plan-project ", StringComparison.Ordinal)
                ? null
                : selectedRunId;
            if (pending?.Text != wireText || pending.ExpectedRunId != expectedRun)
                pending = new Command(Guid.NewGuid(), wireText, ExpectedRunId: expectedRun);
            await ExchangeAsync(pending, true);
        }

        void SelectSurface(string surface)
        {
            activeSurface = surface;
            if (surface is "Changes" or "Readiness")
                activeDetailTab = surface;
            ArrangePanels();
            if (surface == "Changes") _ = RefreshChangesAsync();
            else if (surface == "Readiness") _ = PreviewHandoffAsync();
        }

        // --- Event wiring ---
        foreach (var (name, button) in surfaceButtons)
            button.Click += (_, _) => SelectSurface(name);

        foreach (var (name, button) in detailTabButtons)
        {
            button.Click += (_, _) =>
            {
                activeDetailTab = name;
                if (name is "Activity" or "Plan")
                    activeSurface = name;
                ArrangePanels();
                if (name == "Changes") _ = RefreshChangesAsync();
                else if (name == "Readiness") _ = PreviewHandoffAsync();
            };
        }

        navToggle.Click += (_, _) =>
        {
            navManuallyToggled = true;
            navVisible = !navVisible;
            ArrangePanels();
        };

        detailToggle.Click += (_, _) =>
        {
            detailVisible = !detailVisible;
            ArrangePanels();
        };

        changesPanel.RefreshRequested += () => _ = RefreshChangesAsync();
        readinessPanel.DoctorRequested += () => _ = RunDoctorAsync();
        readinessPanel.HandoffPreviewRequested += () => _ = PreviewHandoffAsync();

        sessionFilter.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            await RefreshSessionsAsync();
        };

        sessionList.SelectionChanged += async (_, _) =>
        {
            if (suppressSessionSelection) return;
            if (sessionList.SelectedItem is SessionItem selected)
                await OpenSelectedSessionAsync(selected.Summary.RunId);
        };

        switchModelButton.Click += async (_, _) =>
        {
            if (selectedRunId is not { } runId)
            {
                notice.Text = "Select an active coding session before switching models.";
                return;
            }
            switchModelButton.IsEnabled = false;
            try
            {
                var statusReply = await FixtureClient.SendAsync(pipe, new Command(Guid.NewGuid(), "/status"), CancellationToken.None);
                var modelsReply = await FixtureClient.SendAsync(pipe, new Command(Guid.NewGuid(), "/models"), CancellationToken.None);
                var dialog = new SwitchModelWindow(window, pipe, runId, selectedArchived || selectedReadOnly,
                    modelsReply.Models ?? latestRoutes, statusReply.Plan ?? latestPlan, statusReply.Bindings ?? latestBindings);
                if (dialog.ShowDialog() == true && dialog.ResultMessage != null)
                {
                    notice.Text = dialog.ResultMessage;
                    await ExchangeAsync(new Command(Guid.NewGuid(), "/status"), false);
                    await RefreshSessionsAsync();
                }
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                notice.Text = "Coordinator connection unavailable. Open Switch model again to retry.";
            }
            finally { UpdateComposerAvailability(); }
        };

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
                    new ProjectModelsWindow(window, pipe, reply.Project, models, reply.Profile, reply.ProfileHistory).ShowDialog();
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
        assistance.Click += (_, _) => new AssistanceWindow(window, pipe, () => selectedRunId ?? activeCoordinatorRunId).Show();
        t3Host.Click += (_, _) => new M4HostWindow(pipe).Show();
        t3Desktop.Click += (_, _) => new M4DesktopWindow(pipe, demoMode: false).Show();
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

        // Keyboard focus shortcuts: Ctrl+1 sessions, Ctrl+2 composer, Ctrl+3 detail view, Ctrl+B nav, Ctrl+D details
        window.PreviewKeyDown += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            if (e.Key == Key.D1)
            {
                navManuallyToggled = true;
                navVisible = true;
                ArrangePanels();
                sessionList.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.D2)
            {
                command.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.D3)
            {
                detailVisible = true;
                if (!IsWideEnoughForSideDetail() && activeSurface == "Conversation")
                    activeSurface = activeDetailTab;
                ArrangePanels();
                if (activeDetailTab == "Changes" || activeSurface == "Changes")
                    changesPanel.PrimaryFocusTarget.Focus();
                else if (activeDetailTab == "Readiness" || activeSurface == "Readiness")
                    readinessPanel.PrimaryFocusTarget.Focus();
                else if (activeSurface == "Activity")
                    timeline.ActivityControl.Focus();
                else
                    timeline.PlanControl.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.B)
            {
                navManuallyToggled = true;
                navVisible = !navVisible;
                ArrangePanels();
                e.Handled = true;
            }
            else if (e.Key == Key.D)
            {
                detailVisible = !detailVisible;
                ArrangePanels();
                e.Handled = true;
            }
        };

        // High contrast + responsive resize listeners
        SystemParameters.StaticPropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SystemParameters.HighContrast))
                window.Dispatcher.BeginInvoke(new Action(ApplyTheme));
        };
        window.Loaded += async (_, _) =>
        {
            ApplyTheme();
            ArrangePanels();
            await ExchangeAsync(new Command(Guid.NewGuid(), "/status"), false);
            await RefreshSessionsAsync();
        };
        window.SizeChanged += (_, _) => ArrangePanels();

        var pollTick = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += async (_, _) =>
        {
            await ExchangeAsync(new Command(Guid.NewGuid(), "/status"), false);
            if (++pollTick % 2 == 0)
                await RefreshSessionsAsync();
        };

        SessionSwitchEventHandler sessionSwitch = (_, eventArgs) =>
        {
            if (eventArgs.Reason != SessionSwitchReason.SessionLock || (selectedRunId ?? activeCoordinatorRunId) is not { } runId) return;
            _ = window.Dispatcher.BeginInvoke(new Action(async () =>
                await ExchangeAsync(new Command(Guid.NewGuid(), "/assist lock", ExpectedRunId: runId), false)));
        };
        SystemEvents.SessionSwitch += sessionSwitch;
        app.Exit += (_, _) => SystemEvents.SessionSwitch -= sessionSwitch;

        tray.ContextMenuStrip.Items.Add("Open Harness", null, (_, _) => OpenWindow());
        tray.ContextMenuStrip.Items.Add("Stop browser assistance", null, async (_, _) =>
        {
            if ((selectedRunId ?? activeCoordinatorRunId) is { } runId)
                await ExchangeAsync(new Command(Guid.NewGuid(), "/assist stop", ExpectedRunId: runId), true);
        });
        tray.ContextMenuStrip.Items.Add("Exit dashboard", null, (_, _) =>
        {
            exiting = true;
            timer.Stop();
            app.Shutdown();
        });
        tray.DoubleClick += (_, _) => OpenWindow();
        window.Closing += (_, e) =>
        {
            if (exiting) return;
            e.Cancel = true;
            window.Hide();
        };

        timer.Start();
        app.Run(window);
    }

    private static int StartCoordinatorForSignIn(string requestedStateDirectory)
    {
        var stateDirectory = requestedStateDirectory;
        Process? coordinatorProcess = null;
        Exception? lastFailure = null;
        try
        {
            stateDirectory = Path.GetFullPath(requestedStateDirectory);
            Directory.CreateDirectory(stateDirectory);

            var normalizedState = stateDirectory
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .ToUpperInvariant();
            var stateHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedState)));
            var pipeName = $"CustomHarness.Fixture.{stateHash}";
            var coordinator = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "coordinator", "Coordinator.exe"));
            if (!File.Exists(coordinator))
                return WriteCoordinatorStartupFailure(stateDirectory, null);

            var lockPath = Path.Combine(stateDirectory, "coordinator.lock");
            var coordinatorAlreadyRunning = false;
            if (File.Exists(lockPath))
            {
                try
                {
                    using (new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                }
                catch (IOException)
                {
                    coordinatorAlreadyRunning = true;
                }
            }

            if (!coordinatorAlreadyRunning)
            {
                var start = new ProcessStartInfo(coordinator)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    WorkingDirectory = Path.GetDirectoryName(coordinator)!
                };
                start.ArgumentList.Add("serve");
                start.ArgumentList.Add(stateDirectory);
                start.ArgumentList.Add(pipeName);
                coordinatorProcess = Process.Start(start);
                if (coordinatorProcess is null)
                    return WriteCoordinatorStartupFailure(stateDirectory, null);
            }

            var deadline = DateTimeOffset.UtcNow.AddSeconds(15);
            while (DateTimeOffset.UtcNow < deadline)
            {
                try
                {
                    using var attempt = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    _ = FixtureClient.SendAsync(pipeName,
                        new Command(Guid.NewGuid(), "/status"), attempt.Token).GetAwaiter().GetResult();
                    return 0;
                }
                catch (Exception error) when (error is IOException or OperationCanceledException or
                                               UnauthorizedAccessException or InvalidDataException or TimeoutException)
                {
                    lastFailure = error;
                    Thread.Sleep(100);
                }
            }

            if (coordinatorProcess is { HasExited: false })
            {
                coordinatorProcess.Kill(entireProcessTree: true);
                coordinatorProcess.WaitForExit(5000);
            }
            return WriteCoordinatorStartupFailure(stateDirectory, lastFailure);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
                                      InvalidOperationException or System.ComponentModel.Win32Exception or
                                      CryptographicException)
        {
            return WriteCoordinatorStartupFailure(stateDirectory, error);
        }
        finally
        {
            coordinatorProcess?.Dispose();
        }
    }

    private static int WriteCoordinatorStartupFailure(string stateDirectory, Exception? error)
    {
        try
        {
            Directory.CreateDirectory(stateDirectory);
            var failureType = error?.GetType().Name ?? "MissingPackageFile";
            File.AppendAllText(Path.Combine(stateDirectory, "startup-error.log"),
                $"{DateTimeOffset.UtcNow:O} Packaged coordinator startup failed ({failureType}).{Environment.NewLine}",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch (Exception writeError) when (writeError is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }
        return 1;
    }
}
