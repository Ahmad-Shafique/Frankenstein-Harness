using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using Harness.M4Bridge;

namespace Harness.LinuxHost;

/// <summary>Serves the unmodified desktop UI and bridges its local messages to Coordinator.</summary>
public sealed class LoopbackWebHost
{
    private const int MaxHeaderBytes = 16 * 1024;
    private const int MaxWebSocketMessageBytes = 1024 * 1024;
    private const string WebSocketGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
    private readonly string _pipeName;
    private readonly string _uiDirectory;
    private readonly bool _demo;
    private readonly bool _smokeHandshake;
    private readonly string _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<int, TcpClient> _clients = new();
    private readonly ConcurrentDictionary<int, Task> _connections = new();
    private int _nextConnectionId;
    private string _origin = "";
    private int _port;

    public LoopbackWebHost(string pipeName, string uiDirectory, bool demo = false, bool smokeHandshake = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        ArgumentException.ThrowIfNullOrWhiteSpace(uiDirectory);
        _pipeName = pipeName;
        _uiDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(uiDirectory));
        _demo = demo;
        _smokeHandshake = smokeHandshake;
        if (!Directory.Exists(_uiDirectory))
            throw new DirectoryNotFoundException($"UI directory does not exist: {_uiDirectory}");
        RejectSymlinkPath(_uiDirectory);
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
        _listener.Start(32);
        _port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _origin = $"http://127.0.0.1:{_port}";
        var pageUrl = _origin + "/" + (_demo ? "?demo=1" : "");
        Console.WriteLine($"READY url={pageUrl} token={_token}");
        Console.Out.Flush();

        try
        {
            await AcceptLoopAsync(linked.Token);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (linked.IsCancellationRequested) { }
        finally
        {
            _stop.Cancel();
            _listener.Stop();
            foreach (var client in _clients.Values)
            {
                try { client.Dispose(); }
                catch (ObjectDisposedException) { }
            }
            var active = _connections.Values.ToArray();
            if (active.Length > 0)
            {
                try { await Task.WhenAll(active).WaitAsync(TimeSpan.FromSeconds(3)); }
                catch (Exception error) when (error is OperationCanceledException or TimeoutException or IOException or SocketException or WebSocketException or ObjectDisposedException) { }
            }
            _stop.Dispose();
        }
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            var client = await _listener.AcceptTcpClientAsync(cancellationToken);
            client.NoDelay = true;
            var id = Interlocked.Increment(ref _nextConnectionId);
            _clients[id] = client;
            var task = HandleClientAsync(client, cancellationToken);
            _connections[id] = task;
            _ = task.ContinueWith(completed =>
            {
                _connections.TryRemove(id, out _);
                _clients.TryRemove(id, out _);
                client.Dispose();
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken cancellationToken)
    {
        try
        {
            var stream = client.GetStream();
            var request = await ReadRequestAsync(stream, cancellationToken);
            if (request is null) return;
            if (!HeaderEquals(request.Headers, "Host", $"127.0.0.1:{_port}"))
            {
                await WriteResponseAsync(stream, 400, "Bad Request", "text/plain; charset=utf-8", "Invalid Host header.", cancellationToken);
                return;
            }

            var target = ParseTarget(request.Target);
            if (target.Path == "/__m4_ws")
            {
                await UpgradeWebSocketAsync(stream, request, target.Query, cancellationToken);
                return;
            }
            if (target.Path == "/__m4_shim.js")
            {
                await WriteResponseAsync(stream, 200, "OK", "text/javascript; charset=utf-8",
                    CreateShimScript(), cancellationToken);
                return;
            }
            if (request.Method is not ("GET" or "HEAD"))
            {
                await WriteResponseAsync(stream, 405, "Method Not Allowed", "text/plain; charset=utf-8",
                    "Only GET and HEAD are supported.", cancellationToken);
                return;
            }

            var filePath = ResolveUiFile(target.Path);
            if (filePath is null || !File.Exists(filePath))
            {
                if (target.Path == "/favicon.ico")
                {
                    await WriteResponseAsync(stream, 204, "No Content", "image/x-icon", Array.Empty<byte>(), cancellationToken);
                    return;
                }
                await WriteResponseAsync(stream, 404, "Not Found", "text/plain; charset=utf-8", "Not found.", cancellationToken);
                return;
            }
            var body = await File.ReadAllBytesAsync(filePath, cancellationToken);
            if (Path.GetFileName(filePath).Equals("index.html", StringComparison.Ordinal))
                body = InjectShim(body);
            await WriteResponseAsync(stream, 200, "OK", MimeType(filePath), body, cancellationToken,
                sendBody: request.Method == "GET");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or SocketException or WebSocketException or ObjectDisposedException) { }
        catch (Exception error)
        {
            Console.Error.WriteLine($"HTTP client failed: {error.GetType().Name}: {error.Message}");
        }
    }

    private async Task UpgradeWebSocketAsync(NetworkStream stream, HttpRequest request,
        IReadOnlyDictionary<string, string> query, CancellationToken cancellationToken)
    {
        if (request.Method != "GET" || !HeaderContains(request.Headers, "Connection", "Upgrade") ||
            !HeaderEquals(request.Headers, "Upgrade", "websocket") ||
            !HeaderEquals(request.Headers, "Sec-WebSocket-Version", "13") ||
            !query.TryGetValue("token", out var suppliedToken) || !TokenMatches(suppliedToken))
        {
            await WriteResponseAsync(stream, 401, "Unauthorized", "text/plain; charset=utf-8",
                "Invalid WebSocket credentials.", cancellationToken);
            return;
        }
        if (!request.Headers.TryGetValue("Origin", out var origin) || !string.Equals(origin, _origin, StringComparison.Ordinal))
        {
            await WriteResponseAsync(stream, 403, "Forbidden", "text/plain; charset=utf-8",
                "WebSocket origin is not allowed.", cancellationToken);
            return;
        }
        if (!request.Headers.TryGetValue("Sec-WebSocket-Key", out var key) || !IsValidWebSocketKey(key))
        {
            await WriteResponseAsync(stream, 400, "Bad Request", "text/plain; charset=utf-8",
                "Invalid WebSocket key.", cancellationToken);
            return;
        }

        var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + WebSocketGuid)));
        var response = Encoding.ASCII.GetBytes(
            "HTTP/1.1 101 Switching Protocols\r\n" +
            "Upgrade: websocket\r\n" +
            "Connection: Upgrade\r\n" +
            $"Sec-WebSocket-Accept: {accept}\r\n\r\n");
        await stream.WriteAsync(response, cancellationToken);
        await stream.FlushAsync(cancellationToken);

        using var socket = WebSocket.CreateFromStream(stream, isServer: true, subProtocol: null,
            keepAliveInterval: TimeSpan.FromSeconds(30));
        await using var transport = new LoopbackWebSocketTransport(socket, origin);
        using var bridge = new M4BridgeCore(_pipeName, [_origin],
            status => Console.Error.WriteLine($"BRIDGE {status}"));
        bridge.HandshakeCompleted += (_, _) =>
        {
            if (!_smokeHandshake) return;
            Console.WriteLine($"SMOKE-HANDSHAKE PASS echoMode={bridge.LastEchoMode}");
            Console.Out.Flush();
            _stop.Cancel();
        };
        bridge.Attach(transport);
        await transport.RunAsync(cancellationToken);
    }

    private string CreateShimScript()
    {
        var endpoint = $"ws://127.0.0.1:{_port}/__m4_ws?token={_token}";
        var endpointJson = System.Text.Json.JsonSerializer.Serialize(endpoint);
        return $$"""
(() => {
  const outbound = [];
  const inbound = [];
  const listeners = new Set();
  const waiting = [];
  const socket = new WebSocket({{endpointJson}});
  const webview = {
    postMessage(message) {
      outbound.push(message);
      const frame = JSON.stringify(message);
      if (socket.readyState === WebSocket.OPEN) socket.send(frame);
      else if (socket.readyState === WebSocket.CONNECTING) waiting.push(frame);
    },
    addEventListener(type, callback) {
      if (type === "message" && typeof callback === "function") listeners.add(callback);
    },
    removeEventListener(type, callback) {
      if (type === "message") listeners.delete(callback);
    }
  };
  socket.addEventListener("open", () => {
    while (waiting.length) socket.send(waiting.shift());
  });
  socket.addEventListener("message", (event) => {
    let data;
    try { data = JSON.parse(event.data); } catch { data = event.data; }
    inbound.push(data);
    const message = new MessageEvent("message", { data });
    for (const callback of [...listeners]) callback.call(webview, message);
    webview.onmessage?.call(webview, message);
  });
  window.chrome = { ...(window.chrome || {}), webview };
  Object.defineProperty(window, "__m4Shim", { value: { outbound, inbound, socket }, configurable: false });
})();
""";
    }

    private byte[] InjectShim(byte[] htmlBytes)
    {
        var html = Encoding.UTF8.GetString(htmlBytes);
        const string mainScript = "<script type=\"module\" src=\"js/main.js\"></script>";
        if (!html.Contains(mainScript, StringComparison.Ordinal))
            throw new InvalidDataException("The unmodified UI entry point did not contain js/main.js.");
        var injected = html.Replace(mainScript,
            "<script src=\"/__m4_shim.js\"></script>\n  " + mainScript, StringComparison.Ordinal);
        return Encoding.UTF8.GetBytes(injected);
    }

    private string? ResolveUiFile(string urlPath)
    {
        string decoded;
        try { decoded = Uri.UnescapeDataString(urlPath); }
        catch (UriFormatException) { return null; }
        if (decoded.Contains('\\') || decoded.Contains('\0')) return null;
        var segments = decoded.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(segment => segment is "." or "..")) return null;
        var relative = segments.Length == 0 ? "index.html" : Path.Combine(segments);
        var candidate = Path.GetFullPath(Path.Combine(_uiDirectory, relative));
        if (!candidate.StartsWith(_uiDirectory + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
            !string.Equals(candidate, _uiDirectory, StringComparison.Ordinal)) return null;
        try { RejectSymlinkPath(candidate); }
        catch (InvalidDataException) { return null; }
        return candidate;
    }

    private static async Task<HttpRequest?> ReadRequestAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var bytes = new MemoryStream();
        var oneByte = new byte[1];
        while (bytes.Length < MaxHeaderBytes)
        {
            var count = await stream.ReadAsync(oneByte, cancellationToken);
            if (count == 0) return null;
            bytes.WriteByte(oneByte[0]);
            var length = bytes.Length;
            if (length < 4) continue;
            var buffer = bytes.GetBuffer();
            if (buffer[length - 4] != '\r' || buffer[length - 3] != '\n' ||
                buffer[length - 2] != '\r' || buffer[length - 1] != '\n') continue;
            var text = Encoding.ASCII.GetString(buffer, 0, (int)length - 4);
            var lines = text.Split("\r\n", StringSplitOptions.None);
            var first = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (first.Length != 3 || !first[2].StartsWith("HTTP/1.", StringComparison.Ordinal)) return null;
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines.Skip(1))
            {
                var separator = line.IndexOf(':');
                if (separator <= 0) return null;
                headers[line[..separator].Trim()] = line[(separator + 1)..].Trim();
            }
            return new HttpRequest(first[0], first[1], headers);
        }
        return null;
    }

    private static (string Path, IReadOnlyDictionary<string, string> Query) ParseTarget(string target)
    {
        if (target.Length == 0 || target[0] != '/') return ("", new Dictionary<string, string>());
        var queryStart = target.IndexOf('?');
        var path = queryStart < 0 ? target : target[..queryStart];
        var query = new Dictionary<string, string>(StringComparer.Ordinal);
        if (queryStart < 0) return (path, query);
        foreach (var pair in target[(queryStart + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=');
            var key = separator < 0 ? pair : pair[..separator];
            var value = separator < 0 ? "" : pair[(separator + 1)..];
            query[Uri.UnescapeDataString(key.Replace('+', ' '))] = Uri.UnescapeDataString(value.Replace('+', ' '));
        }
        return (path, query);
    }

    private static async Task WriteResponseAsync(Stream stream, int status, string reason,
        string contentType, string body, CancellationToken cancellationToken) =>
        await WriteResponseAsync(stream, status, reason, contentType, Encoding.UTF8.GetBytes(body),
            cancellationToken);

    private static async Task WriteResponseAsync(Stream stream, int status, string reason,
        string contentType, byte[] body, CancellationToken cancellationToken, bool sendBody = true)
    {
        var header = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status} {reason}\r\n" +
            $"Content-Type: {contentType}\r\n" +
            $"Content-Length: {body.Length}\r\n" +
            "Cache-Control: no-store\r\n" +
            "X-Content-Type-Options: nosniff\r\n" +
            "Connection: close\r\n\r\n");
        await stream.WriteAsync(header, cancellationToken);
        if (sendBody && body.Length > 0) await stream.WriteAsync(body, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    private static string MimeType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".html" => "text/html; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".js" or ".mjs" => "text/javascript; charset=utf-8",
        ".json" => "application/json; charset=utf-8",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        ".ico" => "image/x-icon",
        _ => "application/octet-stream"
    };

    private static bool HeaderEquals(IReadOnlyDictionary<string, string> headers, string name, string expected) =>
        headers.TryGetValue(name, out var value) && string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);

    private static bool HeaderContains(IReadOnlyDictionary<string, string> headers, string name, string expected) =>
        headers.TryGetValue(name, out var value) && value.Split(',').Any(part =>
            string.Equals(part.Trim(), expected, StringComparison.OrdinalIgnoreCase));

    private bool TokenMatches(string token)
    {
        var expected = Encoding.ASCII.GetBytes(_token);
        var observed = Encoding.ASCII.GetBytes(token);
        return expected.Length == observed.Length && CryptographicOperations.FixedTimeEquals(expected, observed);
    }

    private static bool IsValidWebSocketKey(string key)
    {
        try { return Convert.FromBase64String(key).Length == 16; }
        catch (FormatException) { return false; }
    }

    private static void RejectSymlinkPath(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full) ?? throw new InvalidDataException("Path has no root.");
        var current = root;
        foreach (var segment in full[root.Length..].Split(Path.DirectorySeparatorChar,
                     StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            var info = Directory.Exists(current) ? (FileSystemInfo)new DirectoryInfo(current) : new FileInfo(current);
            if (info.LinkTarget is not null)
                throw new InvalidDataException($"Symbolic links are not served: {current}");
            if (File.Exists(current) || Directory.Exists(current))
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException($"Reparse points are not served: {current}");
            }
        }
    }

    private sealed record HttpRequest(string Method, string Target, IReadOnlyDictionary<string, string> Headers);
}

internal sealed class LoopbackWebSocketTransport : IM4WebViewTransport, IAsyncDisposable
{
    private readonly WebSocket _socket;
    private readonly string _origin;
    private readonly Channel<string> _outbound = Channel.CreateUnbounded<string>(new UnboundedChannelOptions
    {
        SingleReader = true,
        SingleWriter = false,
        AllowSynchronousContinuations = false
    });

    public LoopbackWebSocketTransport(WebSocket socket, string origin)
    {
        _socket = socket;
        _origin = origin;
    }

    public event Action<string, string>? MessageReceived;

    public void PostMessageAsJson(string json) => _outbound.Writer.TryWrite(json);
    public void Reload() { /* Browser navigation is controlled by the browser host. */ }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var reader = ReadLoopAsync(stop.Token);
        var writer = WriteLoopAsync(stop.Token);
        await Task.WhenAny(reader, writer);
        stop.Cancel();
        _outbound.Writer.TryComplete();
        try { await Task.WhenAll(reader, writer); }
        catch (Exception error) when (error is OperationCanceledException or WebSocketException or ObjectDisposedException) { }
    }

    public ValueTask DisposeAsync()
    {
        _outbound.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }

    private async Task ReadLoopAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[8192];
        using var message = new MemoryStream();
        while (!cancellationToken.IsCancellationRequested)
        {
            var result = await _socket.ReceiveAsync(buffer.AsMemory(), cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                if (_socket.State == WebSocketState.CloseReceived)
                    await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None);
                return;
            }
            if (result.MessageType != WebSocketMessageType.Text)
            {
                await _socket.CloseOutputAsync(WebSocketCloseStatus.InvalidMessageType, "Text JSON required.", CancellationToken.None);
                return;
            }
            message.Write(buffer, 0, result.Count);
            if (message.Length > 1024 * 1024)
            {
                await _socket.CloseOutputAsync(WebSocketCloseStatus.MessageTooBig, "Message too large.", CancellationToken.None);
                return;
            }
            if (!result.EndOfMessage) continue;
            var json = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
            message.SetLength(0);
            MessageReceived?.Invoke(_origin, json);
        }
    }

    private async Task WriteLoopAsync(CancellationToken cancellationToken)
    {
        await foreach (var json in _outbound.Reader.ReadAllAsync(cancellationToken))
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            await _socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
        }
    }
}
