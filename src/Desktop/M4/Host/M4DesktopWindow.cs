using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Harness.Core;
using Harness.Desktop.M4Host;
using Harness.Infrastructure;
using Forms = System.Windows.Forms;

namespace Harness.Desktop;

/// <summary>
/// The desktop shell. It hosts the bundled C1/M4 review workspace, keeps the
/// coordinator alive when hidden to the tray, and exposes the retained native
/// planning, usage, model-profile and assistance dialogs.
/// </summary>
internal sealed class M4DesktopWindow : Window
{
    private const string LegacyUserDataFolderName = "FrankensteinHarness.M4Desktop.WebView2.C1-01";

    private readonly string _pipeName;
    private readonly bool _demoMode;
    private readonly bool _windowSmoke;
    private readonly M4Bridge _bridge;
    private readonly WebView2 _webView = new();
    private readonly TextBlock _status = new()
    {
        Text = "WebView2 starting…",
        FontSize = 12,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
        Margin = new Thickness(10, 4, 6, 4)
    };
    private readonly Forms.NotifyIcon _tray;
    private readonly HashSet<Window> _ownedWindows = [];
    private string? _demoUserDataFolder;
    private M4Appearance _appearance = M4Appearance.Default;
    private bool _initialized;
    private bool _exitRequested;

    public M4DesktopWindow(string pipeName, bool demoMode, bool windowSmoke = false)
    {
        _pipeName = pipeName;
        _demoMode = demoMode;
        _windowSmoke = windowSmoke;
        Title = "Frankenstein Harness";
        Width = 1440;
        Height = 860;
        MinWidth = 420;
        MinHeight = 320;
        FontSize = 14;

        _bridge = new M4Bridge(pipeName, status => _status.Text = status, ApplyAppearance);
        if (_windowSmoke) _bridge.HandshakeCompleted += OnSmokeHandshakeCompleted;
        AutomationProperties.SetName(_status, "Bridge status");

        var toolRow = new WrapPanel { Margin = new Thickness(8, 4, 8, 2), VerticalAlignment = VerticalAlignment.Center };
        Button Tool(string label, string automationName, RoutedEventHandler action)
        {
            var button = new Button
            {
                Content = label,
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(2),
                MinHeight = 32,
                ToolTip = automationName,
            };
            AutomationProperties.SetName(button, automationName);
            button.Click += action;
            toolRow.Children.Add(button);
            return button;
        }

        Tool("Planning", "Open run planning", (_, _) => ShowNativeWindow(new PlanningWindow(this, _pipeName), modal: true));
        Tool("Usage", "Open usage history", (_, _) => ShowNativeWindow(new UsageWindow(this, _pipeName), modal: true));
        Tool("Sessions", "Browse active and archived sessions", (_, _) =>
            ShowNativeWindow(new M4SessionHistoryWindow(this, _pipeName), modal: false));
        Tool("Changes", "Inspect Git changes for the selected project", (_, _) => OpenChangesWindow());
        Tool("Readiness", "Run readiness checks or preview a handoff", (_, _) => OpenReadinessWindow());
        Tool("Project models", "Open project model profiles", async (_, _) => await OpenModelSettingsAsync(application: false));
        Tool("Application models", "Open application model profiles", async (_, _) => await OpenModelSettingsAsync(application: true));
        Tool("Switch model", "Switch the active run model", async (_, _) => await OpenSwitchModelAsync());
        Tool("Browser assistance", "Open browser assistance", async (_, _) => await OpenAssistanceAsync());

        var restartButton = Tool("Bridge restart", "Reload the M4 page and restart its bridge", (_, _) =>
        {
            if (!_initialized) return;
            _status.Text = "Bridge restarting…";
            _bridge.Restart();
        });
        restartButton.MinWidth = 90;
        Tool("Hide", "Hide the workspace to the notification area", (_, _) => HideToTray());

        var chrome = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(toolRow, Dock.Top);
        chrome.Children.Add(toolRow);
        chrome.Children.Add(_status);
        var chromeSurface = new Border
        {
            Child = chrome,
            BorderThickness = new Thickness(0, 0, 0, 1),
        };

        var root = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(chromeSurface, Dock.Top);
        root.Children.Add(chromeSurface);
        root.Children.Add(_webView);
        Content = root;

        _tray = CreateTrayIcon();
        Closing += OnClosing;
        Closed += OnClosed;
        SourceInitialized += (_, _) => UpdateTitleBar();
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        Loaded += async (_, _) => await InitializeAsync();
        M4NativeTheme.Apply(this, _appearance);
    }

    private Forms.NotifyIcon CreateTrayIcon()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open Harness", null, (_, _) => OpenWindow());
        menu.Items.Add("Stop browser assistance", null, async (_, _) => await StopAssistanceAsync());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit Harness", null, (_, _) => ExitApplication());
        var tray = new Forms.NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Application,
            Text = "Frankenstein Harness",
            Visible = true,
            ContextMenuStrip = menu,
        };
        tray.DoubleClick += (_, _) => OpenWindow();
        return tray;
    }

    private void OnClosing(object? sender, CancelEventArgs args)
    {
        if (_exitRequested) return;
        args.Cancel = true;
        HideToTray();
    }

    private void OnClosed(object? sender, EventArgs args)
    {
        SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        _bridge.Dispose();
        _webView.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        if (_demoUserDataFolder is { } demoProfile && Directory.Exists(demoProfile))
        {
            try { Directory.Delete(demoProfile, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private async void OnSmokeHandshakeCompleted(object? sender, EventArgs args)
    {
        await Task.Delay(200);
        _exitRequested = true;
        _tray.Visible = false;
        Application.Current.Shutdown();
    }

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SystemParameters.HighContrast))
            Dispatcher.BeginInvoke(() => ApplyAppearance(_appearance));
    }

    private void HideToTray()
    {
        ShowInTaskbar = false;
        Hide();
    }

    private void OpenWindow()
    {
        Dispatcher.BeginInvoke(() =>
        {
            ShowInTaskbar = true;
            Show();
            WindowState = WindowState.Normal;
            Activate();
        });
    }

    private void ExitApplication()
    {
        _exitRequested = true;
        _tray.Visible = false;
        Application.Current.Shutdown();
    }

    private void ShowNativeWindow(Window window, bool modal)
    {
        M4NativeTheme.Apply(window, _appearance);
        _ownedWindows.Add(window);
        window.Closed += (_, _) => _ownedWindows.Remove(window);
        if (modal) window.ShowDialog();
        else window.Show();
    }

    private async Task OpenModelSettingsAsync(bool application)
    {
        try
        {
            var reply = await FixtureClient.SendAsync(_pipeName,
                new Command(Guid.NewGuid(), application ? "/app-profile" : "/models"), CancellationToken.None);
            if (reply.Models is not { } models || (!application && reply.Project == null))
            {
                _status.Text = application ? reply.Message : "Select a project before choosing project models.";
                return;
            }
            ShowNativeWindow(new ProjectModelsWindow(this, _pipeName, reply.Project, models,
                reply.Profile, reply.ProfileHistory), modal: true);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            _status.Text = "Coordinator connection unavailable. Reopen model profiles to retry.";
        }
    }

    private async Task OpenSwitchModelAsync()
    {
        try
        {
            var status = await FixtureClient.SendAsync(_pipeName,
                new Command(Guid.NewGuid(), "/status"), CancellationToken.None);
            if (status.Run is not { } run)
            {
                _status.Text = "Start or select a run before switching its model.";
                return;
            }
            var routes = await FixtureClient.SendAsync(_pipeName,
                new Command(Guid.NewGuid(), "/models"), CancellationToken.None);
            ShowNativeWindow(new SwitchModelWindow(this, _pipeName, run.Id,
                run.Steps == 20 || run.Lifecycle is RunLifecycle.Completed or RunLifecycle.Cancelled or RunLifecycle.Rejected,
                routes.Models ?? [], status.Plan, status.Bindings), modal: true);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            _status.Text = "Coordinator connection unavailable. Reopen Switch model to retry.";
        }
    }

    private async Task OpenAssistanceAsync()
    {
        var runId = _bridge.LastCoordinatorRunId;
        if (runId == null)
        {
            try
            {
                var status = await FixtureClient.SendAsync(_pipeName,
                    new Command(Guid.NewGuid(), "/status"), CancellationToken.None);
                runId = status.Run?.Id;
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                _status.Text = "Coordinator connection unavailable. Reopen browser assistance to retry.";
                return;
            }
        }
        ShowNativeWindow(new AssistanceWindow(this, _pipeName, () => runId), modal: false);
    }

    private void OpenChangesWindow()
    {
        var panel = new ChangesPanel(new ThemePalette());
        var window = CreatePanelWindow("Git changes", panel);
        panel.RefreshRequested += () => _ = RefreshChangesAsync(panel);
        window.Loaded += async (_, _) => await RefreshChangesAsync(panel);
        ShowNativeWindow(window, modal: false);
    }

    private void OpenReadinessWindow()
    {
        var panel = new ReadinessPanel(new ThemePalette());
        var window = CreatePanelWindow("Readiness and handoff", panel);
        panel.DoctorRequested += () => _ = RunDoctorAsync(panel);
        panel.HandoffPreviewRequested += () => _ = PreviewHandoffAsync(panel);
        window.Loaded += async (_, _) => await PreviewHandoffAsync(panel);
        ShowNativeWindow(window, modal: false);
    }

    private Window CreatePanelWindow(string title, FrameworkElement panel) => new()
    {
        Owner = this,
        Title = title,
        Width = 900,
        Height = 680,
        MinWidth = 480,
        MinHeight = 360,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        Content = panel,
    };

    private async Task RefreshChangesAsync(ChangesPanel panel)
    {
        try
        {
            var reply = await FixtureClient.SendAsync(_pipeName,
                new Command(Guid.NewGuid(), "/changes"), CancellationToken.None);
            panel.Update(reply.Changes, reply.Message);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            panel.ShowEmpty("Coordinator connection unavailable while querying Git changes.");
        }
    }

    private async Task RunDoctorAsync(ReadinessPanel panel)
    {
        try
        {
            var reply = await FixtureClient.SendAsync(_pipeName,
                new Command(Guid.NewGuid(), "/doctor"), CancellationToken.None);
            panel.UpdateReadiness(reply.Readiness, reply.Message);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            panel.UpdateReadiness(null, "Coordinator connection unavailable.");
        }
    }

    private async Task PreviewHandoffAsync(ReadinessPanel panel)
    {
        try
        {
            var reply = await FixtureClient.SendAsync(_pipeName,
                new Command(Guid.NewGuid(), "/handoff preview"), CancellationToken.None);
            panel.UpdateHandoff(reply.Handoff, reply.Message);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            panel.UpdateHandoff(null, "Coordinator connection unavailable.");
        }
    }

    private async Task StopAssistanceAsync()
    {
        var runId = _bridge.LastCoordinatorRunId;
        if (runId == null)
        {
            _status.Text = "No coordinator run is active for browser assistance.";
            return;
        }
        try
        {
            var reply = await FixtureClient.SendAsync(_pipeName,
                new Command(Guid.NewGuid(), "/assist stop", ExpectedRunId: runId), CancellationToken.None);
            _status.Text = reply.Message;
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            _status.Text = "Coordinator connection unavailable; browser assistance was not stopped.";
        }
    }

    private void ApplyAppearance(M4Appearance appearance)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => ApplyAppearance(appearance));
            return;
        }
        _appearance = appearance;
        M4NativeTheme.Apply(this, appearance);
        foreach (var window in _ownedWindows.ToArray())
            if (window.IsLoaded) M4NativeTheme.Apply(window, appearance);
        UpdateTitleBar();
    }

    private void UpdateTitleBar()
    {
        if (SystemParameters.HighContrast) return;
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        var useDarkTitleBar = _appearance.EffectiveTheme == "dark" ? 1 : 0;
        try
        {
            _ = DwmSetWindowAttribute(handle, 20, ref useDarkTitleBar, sizeof(int));
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    private string ResolveUiDirectory()
    {
        var ui = Path.Combine(AppContext.BaseDirectory, "integrations", "t3", "desktop-ui");
        if (File.Exists(Path.Combine(ui, "index.html"))) return ui;
        throw new FileNotFoundException(
            $"Bundled desktop UI was not found at '{ui}'. Rebuild or reinstall the portable package.");
    }

    private string PrepareUserDataFolder()
    {
        if (_demoMode)
        {
            _demoUserDataFolder = Path.Combine(Path.GetTempPath(), "FrankensteinHarness", "WebView2",
                "demo-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_demoUserDataFolder);
            return _demoUserDataFolder;
        }
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
            throw new InvalidOperationException("Windows LocalAppData is unavailable; WebView2 cannot persist desktop state.");
        var destination = Path.Combine(localAppData, "FrankensteinHarness", "WebView2", "desktop");
        MigrateLegacyProfileIfSafe(destination);
        Directory.CreateDirectory(destination);
        return destination;
    }

    private static void MigrateLegacyProfileIfSafe(string destination)
    {
        var source = Path.Combine(Path.GetTempPath(), LegacyUserDataFolderName);
        if (!Directory.Exists(source)) return;
        var mutex = new Mutex(false, @"Local\FrankensteinHarness.M4Desktop.ProfileMigration");
        var ownsMutex = false;
        try
        {
            try { ownsMutex = mutex.WaitOne(TimeSpan.FromSeconds(5)); }
            catch (AbandonedMutexException) { ownsMutex = true; }
            if (!ownsMutex || !CanReadLegacyProfileWithoutActiveClient(source)) return;
            if (Directory.Exists(destination) && Directory.EnumerateFileSystemEntries(destination).Any()) return;

            var parent = Path.GetDirectoryName(destination)!;
            Directory.CreateDirectory(parent);
            var staging = destination + ".migration-" + Guid.NewGuid().ToString("N");
            try
            {
                CopyProfileTree(source, staging);
                if (Directory.Exists(destination)) Directory.Delete(destination);
                Directory.Move(staging, destination);
            }
            catch
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
                throw;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        finally
        {
            if (ownsMutex) mutex.ReleaseMutex();
            mutex.Dispose();
        }
    }

    private static bool CanReadLegacyProfileWithoutActiveClient(string legacyProfile)
    {
        try
        {
            var currentId = Environment.ProcessId;
            using var current = Process.GetCurrentProcess();
            var clients = Process.GetProcessesByName(current.ProcessName);
            try
            {
                if (clients.Any(process => process.Id != currentId)) return false;
            }
            finally
            {
                foreach (var process in clients) process.Dispose();
            }
            return Directory.Exists(legacyProfile);
        }
        catch (InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    private static void CopyProfileTree(string source, string destination)
    {
        var sourceInfo = new DirectoryInfo(source);
        if ((sourceInfo.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Legacy WebView2 profile contains a reparse point; migration was skipped.");
        Directory.CreateDirectory(destination);
        foreach (var entry in Directory.EnumerateFileSystemEntries(source))
        {
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Legacy WebView2 profile contains a reparse point; migration was skipped.");
            var target = Path.Combine(destination, Path.GetFileName(entry));
            if ((attributes & FileAttributes.Directory) != 0)
                CopyProfileTree(entry, target);
            else
                File.Copy(entry, target, overwrite: false);
        }
    }

    private async Task InitializeAsync()
    {
        if (_initialized) return;
        try
        {
            var uiDirectory = ResolveUiDirectory();
            var userDataFolder = PrepareUserDataFolder();
            var environment = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: userDataFolder);
            await _webView.EnsureCoreWebView2Async(environment);

            var core = _webView.CoreWebView2;
            core.SetVirtualHostNameToFolderMapping(
                M4Bridge.VirtualHostName, uiDirectory, CoreWebView2HostResourceAccessKind.Allow);
            core.NavigationStarting += (_, args) =>
            {
                var allowed = args.Uri.StartsWith(M4Bridge.OriginPrefix, StringComparison.Ordinal)
                    || args.Uri == "about:blank";
                if (!allowed) args.Cancel = true;
            };
            core.NewWindowRequested += (_, args) => args.Handled = true;

            _bridge.Attach(core);
            _initialized = true;
            core.Navigate(M4Bridge.OriginPrefix + "index.html" + (_demoMode ? "?demo=1" : ""));
        }
        catch (Exception error)
        {
            _status.Text = "WebView2 host failed: " + error.GetType().Name + " · " + error.Message;
        }
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int valueSize);
}
