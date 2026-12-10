using System;
using Microsoft.Web.WebView2.Core;
using CoreM4Bridge = Harness.M4Bridge.M4BridgeCore;
using CoreM4Appearance = Harness.M4Bridge.M4Appearance;
using DesktopM4Appearance = Harness.Desktop.M4Host.M4Appearance;

namespace Harness.Desktop.M4Host
{

// Kept local for the existing WPF theme adapters; the protocol model lives in M4Bridge.
internal sealed record M4Appearance(
    string Appearance,
    string EffectiveTheme,
    string Canvas,
    string Surface,
    string Text,
    string SecondaryText,
    string Border,
    string Accent)
{
    public static M4Appearance Default { get; } = new(
        "system", "light", "#FAF8F4", "#FFFFFF", "#22211F", "#6E6B65", "#E5E1D8", "#C15F3C");
}
}

namespace Harness.Desktop
{

/// <summary>Thin WebView2 adapter over the platform-neutral M4 protocol engine.</summary>
internal sealed class M4Bridge : IDisposable
{
    public const string VirtualHostName = "m4host.local";
    public const string OriginPrefix = "https://" + VirtualHostName + "/";

    private readonly CoreM4Bridge _core;
    private Action<DesktopM4Appearance>? _applyAppearance;
    private WebView2Transport? _transport;

    public M4Bridge(string pipeName, Action<string> reportStatus, Action<DesktopM4Appearance>? applyAppearance = null)
    {
        _applyAppearance = applyAppearance;
        _core = new CoreM4Bridge(pipeName, [OriginPrefix], reportStatus, ApplyAppearance);
    }

    public Guid SessionId => _core.SessionId;
    public int RestartCount => _core.RestartCount;
    public int BindingCount => _core.BindingCount;
    public string LastEchoMode => _core.LastEchoMode;
    public Guid? LastCoordinatorRunId => _core.LastCoordinatorRunId;

    public event EventHandler? HandshakeCompleted
    {
        add => _core.HandshakeCompleted += value;
        remove => _core.HandshakeCompleted -= value;
    }

    public void Attach(CoreWebView2 webview)
    {
        _core.Detach();
        _transport?.Dispose();
        _transport = new WebView2Transport(webview);
        _core.Attach(_transport);
    }

    public void Restart() => _core.Restart();

    public void Dispose()
    {
        _core.Dispose();
        _transport?.Dispose();
        _transport = null;
        _applyAppearance = null;
    }

    private void ApplyAppearance(CoreM4Appearance appearance) => _applyAppearance?.Invoke(new DesktopM4Appearance(
        appearance.Appearance, appearance.EffectiveTheme, appearance.Canvas, appearance.Surface,
        appearance.Text, appearance.SecondaryText, appearance.Border, appearance.Accent));

    private sealed class WebView2Transport : Harness.M4Bridge.IM4WebViewTransport, IDisposable
    {
        private readonly CoreWebView2 _webview;

        public WebView2Transport(CoreWebView2 webview)
        {
            _webview = webview;
            _webview.WebMessageReceived += OnWebMessageReceived;
        }

        public event Action<string, string>? MessageReceived;

        public void PostMessageAsJson(string json) => _webview.PostWebMessageAsJson(json);
        public void Reload() => _webview.Reload();

        public void Dispose() => _webview.WebMessageReceived -= OnWebMessageReceived;

        private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs args) =>
            MessageReceived?.Invoke(args.Source, args.WebMessageAsJson);
    }
}
}
