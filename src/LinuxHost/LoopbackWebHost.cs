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
    private const int ReadBufferBytes = 4096;
    private const int MaxPreAuthConnections = 32;
    private const int MaxAuthProbeConnections = 16;
    private const int MaxAuthenticatedConnections = 64;
    private const int MaxSessionHashes = 64;
    private const int MaxWebSocketMessageBytes = 1024 * 1024;
    private const string SessionCookieName = "__m4_session";
    private const string WebSocketGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
    private static readonly TimeSpan HeaderReadTimeout = TimeSpan.FromSeconds(5);
    // Bound on flushing queued frames before a smoke-handshake stop, so a client that never
    // reads cannot keep the host alive.
    internal static readonly TimeSpan SmokeDrainTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan AuthProbeReadTimeout = TimeSpan.FromMilliseconds(200);
    private readonly string _pipeName;
    private readonly string _uiDirectory;
    private readonly bool _demo;
    private readonly bool _smokeHandshake;
    private readonly string _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<int, TcpClient> _clients = new();
    private readonly ConcurrentDictionary<int, Task> _connections = new();
    private readonly List<byte[]> _sessionHashes = new();
    private readonly object _sessionLock = new();
    private int _preAuthConnections;
    private int _authProbeConnections;
    private int _authenticatedConnections;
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
        _listener.Start(128);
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
            var isAuthProbe = false;
            if (Interlocked.Increment(ref _preAuthConnections) > MaxPreAuthConnections)
            {
                Interlocked.Decrement(ref _preAuthConnections);
                if (Interlocked.Increment(ref _authProbeConnections) > MaxAuthProbeConnections)
                {
                    Interlocked.Decrement(ref _authProbeConnections);
                    _ = RejectExcessClientAsync(client, cancellationToken);
                    continue;
                }
                isAuthProbe = true;
            }
            var id = Interlocked.Increment(ref _nextConnectionId);
            _clients[id] = client;
            var task = HandleClientAsync(client, isAuthProbe, cancellationToken);
            _connections[id] = task;
            _ = task.ContinueWith(completed =>
            {
                _connections.TryRemove(id, out _);
                _clients.TryRemove(id, out _);
                client.Dispose();
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    private static async Task RejectExcessClientAsync(TcpClient client, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(500));
            var stream = client.GetStream();
            await WriteResponseAsync(stream, 429, "Too Many Requests", "text/plain; charset=utf-8",
                "Too many concurrent connections.", timeout.Token);
        }
        catch (Exception error) when (error is OperationCanceledException or IOException or SocketException or ObjectDisposedException) { }
        finally
        {
            try { client.Dispose(); }
            catch (ObjectDisposedException) { }
        }
    }

    private enum ConnectionSlot
    {
        None,
        PreAuth,
        AuthProbe,
        Authenticated
    }

    private void ReleaseSlot(ref ConnectionSlot slot)
    {
        switch (slot)
        {
            case ConnectionSlot.PreAuth:
                Interlocked.Decrement(ref _preAuthConnections);
                break;
            case ConnectionSlot.AuthProbe:
                Interlocked.Decrement(ref _authProbeConnections);
                break;
            case ConnectionSlot.Authenticated:
                Interlocked.Decrement(ref _authenticatedConnections);
                break;
        }
        slot = ConnectionSlot.None;
    }

    private async Task HandleClientAsync(TcpClient client, bool isAuthProbe, CancellationToken cancellationToken)
    {
        var slot = isAuthProbe ? ConnectionSlot.AuthProbe : ConnectionSlot.PreAuth;
        try
        {
            var stream = client.GetStream();
            var readTimeout = isAuthProbe ? AuthProbeReadTimeout : HeaderReadTimeout;
            var request = await ReadRequestAsync(stream, readTimeout, cancellationToken);
            if (request is null)
            {
                if (isAuthProbe)
                {
                    using var writeTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    writeTimeout.CancelAfter(TimeSpan.FromMilliseconds(500));
                    await WriteResponseAsync(stream, 429, "Too Many Requests", "text/plain; charset=utf-8",
                        "Too many concurrent connections.", writeTimeout.Token);
                }
                return;
            }

            if (IsPeerAuthenticated(request.Headers))
            {
                if (Interlocked.Increment(ref _authenticatedConnections) <= MaxAuthenticatedConnections)
                {
                    ReleaseSlot(ref slot);
                    slot = ConnectionSlot.Authenticated;
                }
                else
                {
                    Interlocked.Decrement(ref _authenticatedConnections);
                    if (isAuthProbe)
                    {
                        await WriteResponseAsync(stream, 429, "Too Many Requests", "text/plain; charset=utf-8",
                            "Too many authenticated connections.", cancellationToken);
                        return;
                    }
                }
            }
            else if (isAuthProbe)
            {
                await WriteResponseAsync(stream, 429, "Too Many Requests", "text/plain; charset=utf-8",
                    "Too many concurrent connections.", cancellationToken);
                return;
            }
            if (!HeaderEquals(request.Headers, "Host", $"127.0.0.1:{_port}"))
            {
                await WriteResponseAsync(stream, 400, "Bad Request", "text/plain; charset=utf-8", "Invalid Host header.", cancellationToken);
                return;
            }

            if (!TryParseTarget(request.Target, out var targetPath, out _))
            {
                await WriteResponseAsync(stream, 400, "Bad Request", "text/plain; charset=utf-8", "Malformed request target.", cancellationToken);
                return;
            }

            if (targetPath == "/__m4_auth")
            {
                if (request.Method != "POST")
                {
                    await WriteResponseAsync(stream, 405, "Method Not Allowed", "text/plain; charset=utf-8",
                        "Only POST is supported for /__m4_auth.", cancellationToken);
                    return;
                }
                await HandleAuthAsync(stream, request, cancellationToken);
                return;
            }
            if (request.Method is not ("GET" or "HEAD"))
            {
                await WriteResponseAsync(stream, 405, "Method Not Allowed", "text/plain; charset=utf-8",
                    "Only GET and HEAD are supported.", cancellationToken);
                return;
            }

            if (targetPath == "/__m4_ws")
            {
                await UpgradeWebSocketAsync(stream, request, cancellationToken);
                return;
            }
            if (targetPath == "/__m4_shim.js")
            {
                await HandleShimAsync(stream, request, cancellationToken);
                return;
            }

            var filePath = ResolveUiFile(targetPath);
            if (filePath is null || !File.Exists(filePath))
            {
                if (targetPath == "/favicon.ico")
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
        finally
        {
            ReleaseSlot(ref slot);
        }
    }

    private async Task HandleAuthAsync(NetworkStream stream, HttpRequest request, CancellationToken cancellationToken)
    {
        if (!IsBearerAuthenticated(request.Headers))
        {
            await WriteResponseAsync(stream, 401, "Unauthorized", "text/plain; charset=utf-8",
                "Invalid bearer credentials.", cancellationToken);
            return;
        }
        if (!request.Headers.TryGetValue("Origin", out var origin) || !string.Equals(origin, _origin, StringComparison.Ordinal))
        {
            await WriteResponseAsync(stream, 403, "Forbidden", "text/plain; charset=utf-8",
                "Auth origin is not allowed.", cancellationToken);
            return;
        }

        var sessionToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        StoreSessionHash(SHA256.HashData(Encoding.ASCII.GetBytes(sessionToken)));
        var cookieHeader = $"Set-Cookie: {SessionCookieName}={sessionToken}; HttpOnly; SameSite=Strict; Path=/\r\n";
        await WriteResponseAsync(stream, 200, "OK", "text/plain; charset=utf-8",
            Encoding.UTF8.GetBytes("ok"), cancellationToken, extraHeaders: cookieHeader);
    }

    private async Task HandleShimAsync(NetworkStream stream, HttpRequest request, CancellationToken cancellationToken)
    {
        if (!IsPeerAuthenticated(request.Headers))
        {
            await WriteResponseAsync(stream, 401, "Unauthorized", "text/plain; charset=utf-8",
                "Unauthorized.", cancellationToken);
            return;
        }
        if (!IsSameOriginShimRequest(request.Headers))
        {
            await WriteResponseAsync(stream, 403, "Forbidden", "text/plain; charset=utf-8",
                "Cross-origin shim access is forbidden.", cancellationToken);
            return;
        }

        await WriteResponseAsync(stream, 200, "OK", "text/javascript; charset=utf-8",
            Encoding.UTF8.GetBytes(CreateShimScript()), cancellationToken,
            sendBody: request.Method == "GET",
            extraHeaders: "Cross-Origin-Resource-Policy: same-origin\r\n");
    }

    private async Task UpgradeWebSocketAsync(NetworkStream stream, HttpRequest request, CancellationToken cancellationToken)
    {
        if (!IsPeerAuthenticated(request.Headers))
        {
            await WriteResponseAsync(stream, 401, "Unauthorized", "text/plain; charset=utf-8",
                "Invalid WebSocket credentials.", cancellationToken);
            return;
        }
        if (request.Method != "GET" || !HeaderContains(request.Headers, "Connection", "Upgrade") ||
            !HeaderEquals(request.Headers, "Upgrade", "websocket") ||
            !HeaderEquals(request.Headers, "Sec-WebSocket-Version", "13"))
        {
            await WriteResponseAsync(stream, 400, "Bad Request", "text/plain; charset=utf-8",
                "Invalid WebSocket upgrade request.", cancellationToken);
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
            // The hello-ack is queued but not yet written; stopping now can close the socket
            // before the client sees it. Drain first (bounded), then stop.
            _ = Task.Run(async () =>
            {
                if (!await transport.DrainAndCloseAsync(SmokeDrainTimeout))
                    Console.Error.WriteLine($"SMOKE-HANDSHAKE drain did not finish within {SmokeDrainTimeout.TotalSeconds:0}s; stopping anyway.");
                try { _stop.Cancel(); }
                catch (ObjectDisposedException) { }
            });
        };
        bridge.Attach(transport);
        await transport.RunAsync(cancellationToken);
    }

    private string CreateShimScript()
    {
        var endpoint = $"ws://127.0.0.1:{_port}/__m4_ws";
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

    private static async Task<HttpRequest?> ReadRequestAsync(Stream stream, TimeSpan readTimeout,
        CancellationToken cancellationToken)
    {
        using var headerTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        headerTimeout.CancelAfter(readTimeout);
        using var bytes = new MemoryStream();
        var readBuffer = new byte[ReadBufferBytes];
        try
        {
            while (bytes.Length < MaxHeaderBytes)
            {
                var remaining = MaxHeaderBytes - (int)bytes.Length;
                var count = await stream.ReadAsync(readBuffer.AsMemory(0, Math.Min(readBuffer.Length, remaining)),
                    headerTimeout.Token);
                if (count == 0) return null;
                bytes.Write(readBuffer, 0, count);
                var span = bytes.GetBuffer().AsSpan(0, (int)bytes.Length);
                var headerEnd = span.IndexOf("\r\n\r\n"u8);
                if (headerEnd < 0) continue;
                var text = Encoding.ASCII.GetString(span[..headerEnd]);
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
        catch (OperationCanceledException) when (headerTimeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    private static bool TryParseTarget(string target, out string path, out IReadOnlyDictionary<string, string> query)
    {
        var parsedQuery = new Dictionary<string, string>(StringComparer.Ordinal);
        query = parsedQuery;
        if (target.Length == 0 || target[0] != '/')
        {
            path = "";
            return false;
        }
        var queryStart = target.IndexOf('?');
        path = queryStart < 0 ? target : target[..queryStart];
        if (!TryUnescapeComponent(path, plusAsSpace: false, out _)) return false;
        if (queryStart < 0) return true;
        foreach (var pair in target[(queryStart + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=');
            var key = separator < 0 ? pair : pair[..separator];
            var value = separator < 0 ? "" : pair[(separator + 1)..];
            if (!TryUnescapeComponent(key, plusAsSpace: true, out var decodedKey) ||
                !TryUnescapeComponent(value, plusAsSpace: true, out var decodedValue))
                return false;
            parsedQuery[decodedKey] = decodedValue;
        }
        return true;
    }

    private static bool TryUnescapeComponent(string input, bool plusAsSpace, out string unescaped)
    {
        for (var i = 0; i < input.Length; i++)
        {
            if (input[i] != '%') continue;
            if (i + 2 >= input.Length || !Uri.IsHexDigit(input[i + 1]) || !Uri.IsHexDigit(input[i + 2]))
            {
                unescaped = "";
                return false;
            }
            i += 2;
        }
        try
        {
            unescaped = Uri.UnescapeDataString(plusAsSpace ? input.Replace('+', ' ') : input);
            return true;
        }
        catch (UriFormatException)
        {
            unescaped = "";
            return false;
        }
    }

    private static async Task WriteResponseAsync(Stream stream, int status, string reason,
        string contentType, string body, CancellationToken cancellationToken) =>
        await WriteResponseAsync(stream, status, reason, contentType, Encoding.UTF8.GetBytes(body),
            cancellationToken);

    private static async Task WriteResponseAsync(Stream stream, int status, string reason,
        string contentType, byte[] body, CancellationToken cancellationToken, bool sendBody = true,
        string? extraHeaders = null)
    {
        var header = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status} {reason}\r\n" +
            $"Content-Type: {contentType}\r\n" +
            $"Content-Length: {body.Length}\r\n" +
            "Cache-Control: no-store\r\n" +
            "X-Content-Type-Options: nosniff\r\n" +
            (extraHeaders ?? "") +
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

    private bool IsPeerAuthenticated(IReadOnlyDictionary<string, string> headers) =>
        IsBearerAuthenticated(headers) || IsCookieAuthenticated(headers);

    private bool IsBearerAuthenticated(IReadOnlyDictionary<string, string> headers) =>
        headers.TryGetValue("Authorization", out var auth) &&
        auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) &&
        TokenMatches(auth["Bearer ".Length..].Trim());

    private bool IsCookieAuthenticated(IReadOnlyDictionary<string, string> headers)
    {
        if (!TryGetCookie(headers, SessionCookieName, out var sessionToken) || sessionToken.Length == 0)
            return false;
        var presentedHash = SHA256.HashData(Encoding.ASCII.GetBytes(sessionToken));
        lock (_sessionLock)
        {
            var matched = false;
            foreach (var storedHash in _sessionHashes)
            {
                if (CryptographicOperations.FixedTimeEquals(storedHash, presentedHash))
                    matched = true;
            }
            return matched;
        }
    }

    private void StoreSessionHash(byte[] hash)
    {
        lock (_sessionLock)
        {
            if (_sessionHashes.Count >= MaxSessionHashes)
                _sessionHashes.RemoveAt(0);
            _sessionHashes.Add(hash);
        }
    }

    private bool IsSameOriginShimRequest(IReadOnlyDictionary<string, string> headers)
    {
        var hasOrigin = headers.TryGetValue("Origin", out var origin);
        if (hasOrigin && !string.Equals(origin, _origin, StringComparison.Ordinal))
            return false;
        var hasFetchSite = headers.TryGetValue("Sec-Fetch-Site", out var fetchSite);
        if (hasFetchSite && !string.Equals(fetchSite, "same-origin", StringComparison.OrdinalIgnoreCase))
            return false;
        return hasOrigin || hasFetchSite;
    }

    private static bool TryGetCookie(IReadOnlyDictionary<string, string> headers, string name, out string value)
    {
        value = "";
        if (!headers.TryGetValue("Cookie", out var cookieHeader)) return false;
        foreach (var part in cookieHeader.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = part.IndexOf('=');
            if (separator <= 0) continue;
            if (!string.Equals(part[..separator].Trim(), name, StringComparison.Ordinal)) continue;
            value = part[(separator + 1)..].Trim();
            return true;
        }
        return false;
    }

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

    private readonly TaskCompletionSource _writerStopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _unsent;

    public void PostMessageAsJson(string json)
    {
        Interlocked.Increment(ref _unsent);
        if (!_outbound.Writer.TryWrite(json)) Interlocked.Decrement(ref _unsent);
    }

    /// <summary>
    /// Waits until every queued frame has been handed to the socket, then starts a normal
    /// WebSocket close. Returns false if the bound elapsed or the writer stopped first.
    /// </summary>
    public async Task<bool> DrainAndCloseAsync(TimeSpan timeout)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (Volatile.Read(ref _unsent) > 0)
        {
            if (_writerStopped.Task.IsCompleted || clock.Elapsed >= timeout) return false;
            await Task.Delay(10);
        }
        var remaining = timeout - clock.Elapsed;
        if (remaining <= TimeSpan.Zero) return false;
        using var closeTimeout = new CancellationTokenSource(remaining);
        try
        {
            if (_socket.State == WebSocketState.Open)
                await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "smoke handshake complete", closeTimeout.Token);
            return true;
        }
        catch (Exception error) when (error is OperationCanceledException or WebSocketException or ObjectDisposedException or IOException)
        {
            return false;
        }
    }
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
        try
        {
            await foreach (var json in _outbound.Reader.ReadAllAsync(cancellationToken))
            {
                try
                {
                    var bytes = Encoding.UTF8.GetBytes(json);
                    await _socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
                }
                finally
                {
                    Interlocked.Decrement(ref _unsent);
                }
            }
        }
        finally
        {
            _writerStopped.TrySetResult();
        }
    }
}
