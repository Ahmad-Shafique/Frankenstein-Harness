using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Harness.Desktop.M4Host;

namespace Harness.Desktop;

/// <summary>
/// A0 spike window: hosts <c>integrations/t3/host/spike/index.html</c> (a hand
/// adaptation of the pinned T3 thread row and composer markup) in WebView2 and
/// wires it to the <see cref="M4Bridge"/> round trip. The chrome exposes a
/// visible "Bridge restart" button that reloads the view and re-binds the
/// bridge, proving recovery.
/// </summary>
internal sealed class M4HostWindow : Window
{
    private const string UserDataFolderName = "CustomHarness.M4Host.WebView2.A0-01";

    private readonly M4Bridge _bridge;
    private readonly WebView2 _webView = new();
    private readonly TextBlock _status = new()
    {
        Text = "WebView2 starting…",
        FontSize = 12,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
        Margin = new Thickness(10, 0, 6, 0)
    };
    private bool _initialized;

    public M4HostWindow(string pipeName)
    {
        Title = "Frankenstein Harness · T3 host spike (A0)";
        Width = 1240;
        Height = 820;
        MinWidth = 760;
        MinHeight = 480;
        FontSize = 14;

        _bridge = new M4Bridge(pipeName, status => _status.Text = status);
        AutomationProperties.SetName(_status, "Bridge status");

        var restartButton = new Button
        {
            Content = "Bridge restart",
            Padding = new Thickness(10, 3, 10, 3),
            ToolTip = "Tear down the bridge, reload the web view and re-bind"
        };
        AutomationProperties.SetName(restartButton, "Restart bridge and reload web view");
        restartButton.Click += (_, _) =>
        {
            if (!_initialized) return;
            _status.Text = "Bridge restarting…";
            _bridge.Restart();
        };

        var closeButton = new Button
        {
            Content = "Close",
            Padding = new Thickness(10, 3, 10, 3),
            Margin = new Thickness(6, 0, 0, 0),
            IsCancel = true
        };
        AutomationProperties.SetName(closeButton, "Close T3 host spike window");

        var chrome = new DockPanel { Margin = new Thickness(12, 8, 12, 8), LastChildFill = true };
        DockPanel.SetDock(closeButton, Dock.Right);
        DockPanel.SetDock(restartButton, Dock.Right);
        chrome.Children.Add(closeButton);
        chrome.Children.Add(restartButton);
        chrome.Children.Add(_status);
        var chromeSurface = new Border
        {
            Child = chrome,
            BorderBrush = new SolidColorBrush(Color.FromRgb(208, 214, 202)),
            BorderThickness = new Thickness(0, 0, 0, 1)
        };

        var root = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(chromeSurface, Dock.Top);
        root.Children.Add(chromeSurface);
        root.Children.Add(_webView);
        Content = root;

        Loaded += async (_, _) => await InitializeAsync();
        Closed += (_, _) => _bridge.Dispose();
    }

    private static string ResolveSpikeDirectory()
    {
        var overridePath = Environment.GetEnvironmentVariable("M4_SPIKE_PATH");
        if (!string.IsNullOrWhiteSpace(overridePath) &&
            File.Exists(Path.Combine(overridePath, "index.html")))
        {
            return overridePath;
        }

        // Walk up from bin\<tfm>\ to the repository root and look for the spike.
        var candidate = new DirectoryInfo(AppContext.BaseDirectory);
        for (var depth = 0; depth < 8 && candidate is not null; depth++, candidate = candidate.Parent)
        {
            var spike = Path.Combine(candidate.FullName, "integrations", "t3", "host", "spike");
            if (File.Exists(Path.Combine(spike, "index.html"))) return spike;
        }

        throw new FileNotFoundException(
            "Spike content not found. Set M4_SPIKE_PATH to integrations/t3/host/spike.");
    }

    private async System.Threading.Tasks.Task InitializeAsync()
    {
        if (_initialized) return;
        try
        {
            var spikeDirectory = ResolveSpikeDirectory();
            var userDataFolder = Path.Combine(Path.GetTempPath(), UserDataFolderName);
            Directory.CreateDirectory(userDataFolder);

            var environment = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: userDataFolder);
            await _webView.EnsureCoreWebView2Async(environment);

            var core = _webView.CoreWebView2;
            // Local access control: content is served from a loopback-only virtual
            // host mapped to the spike folder; any other navigation is cancelled.
            core.SetVirtualHostNameToFolderMapping(
                M4Bridge.VirtualHostName, spikeDirectory, CoreWebView2HostResourceAccessKind.Allow);
            core.NavigationStarting += (_, args) =>
            {
                var uri = args.Uri;
                var allowed = uri.StartsWith(M4Bridge.OriginPrefix, StringComparison.Ordinal)
                    || uri == "about:blank";
                if (!allowed) args.Cancel = true;
            };
            core.NewWindowRequested += (_, args) =>
            {
                args.Handled = true;
            };

            _bridge.Attach(core);
            _initialized = true;
            core.Navigate(M4Bridge.OriginPrefix + "index.html");
        }
        catch (Exception error)
        {
            _status.Text = "WebView2 host failed: " + error.GetType().Name + " · " + error.Message;
        }
    }
}
