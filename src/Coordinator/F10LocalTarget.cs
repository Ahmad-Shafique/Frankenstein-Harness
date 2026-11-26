using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

internal static class F10LocalTarget
{
    private const string StartPage = """
        <!doctype html><html lang="en"><head><meta charset="utf-8"><title>F10 local check</title></head>
        <body><main><h1>Local browser check</h1><p>This page is a disposable F10 fixture.</p>
        <a role="button" aria-label="Open details" href="/details">Open details</a>
        <p data-sensitive="true">fixture-secret-should-be-redacted</p></main></body></html>
        """;

    private const string DetailsPage = """
        <!doctype html><html lang="en"><head><meta charset="utf-8"><title>F10 details</title></head>
        <body><main><h1>Local details</h1>
        <button id="continue" aria-label="Continue local check" onclick="window.actionCount=(window.actionCount||0)+1;document.querySelector('#count').textContent=window.actionCount">Continue</button>
        <p>Input count: <output id="count">0</output></p>
        <form action="/upload" method="post" enctype="multipart/form-data">
          <label for="fixture-upload">Upload local fixture</label><input id="fixture-upload" name="file" type="file" aria-label="Upload local fixture">
          <button type="submit" aria-label="Upload local fixture">Upload</button></form>
        <a href="/download" aria-label="Download local fixture">Download local fixture</a>
        <form action="/send" method="post"><label for="fixture-message">Local message</label>
          <input id="fixture-message" name="message" value="fixture-only message">
          <button type="submit" aria-label="Send local fixture">Send</button></form>
        <p data-sensitive="true">fixture-sensitive-token</p></main></body></html>
        """;

    private static readonly object gate = new();
    private static int sends;
    private static int uploads;

    public static async Task<int> RunAsync(string evidenceDirectory, int port)
    {
        if (port is < 1024 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        Directory.CreateDirectory(evidenceDirectory);
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start(16);
        Console.WriteLine($"F10 local target listening on http://127.0.0.1:{port}/");
        while (true)
        {
            var client = await listener.AcceptTcpClientAsync();
            _ = Task.Run(() => HandleAsync(client, evidenceDirectory));
        }
    }

    private static async Task HandleAsync(TcpClient client, string evidenceDirectory)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var (method, path, contentLength) = await ReadRequestAsync(stream);
                var body = new byte[contentLength];
                var offset = 0;
                while (offset < body.Length)
                {
                    var read = await stream.ReadAsync(body.AsMemory(offset));
                    if (read == 0) throw new EndOfStreamException("The local fixture request ended early.");
                    offset += read;
                }
                var response = path switch
                {
                    "/" or "/index.html" => new FixtureResponse(200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(StartPage)),
                    "/details" => new FixtureResponse(200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(DetailsPage)),
                    "/download" => new FixtureResponse(200, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("F10 local download fixture\n")),
                    "/send" when method == "POST" => RecordSend(body, evidenceDirectory),
                    "/upload" when method == "POST" => RecordUpload(body, evidenceDirectory),
                    "/health" => Health(),
                    _ => new FixtureResponse(404, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Not found"))
                };
                await WriteResponseAsync(stream, response);
            }
            catch (Exception error) when (error is IOException or ObjectDisposedException or SocketException or
                ArgumentException or InvalidDataException)
            {
                try { await WriteResponseAsync(client.GetStream(), new FixtureResponse(500, "text/plain", [])); }
                catch (Exception nested) when (nested is IOException or ObjectDisposedException or SocketException) { }
            }
        }
    }

    private static FixtureResponse RecordSend(byte[] body, string directory)
    {
        lock (gate) sends++;
        File.AppendAllText(Path.Combine(directory, "local-sends.log"),
            $"POST {DateTimeOffset.UtcNow:O} bytes={body.Length}\n");
        return new(200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes("<!doctype html><title>F10 sent</title><p>Sent to local fixture.</p>"));
    }

    private static FixtureResponse RecordUpload(byte[] body, string directory)
    {
        lock (gate) uploads++;
        File.AppendAllText(Path.Combine(directory, "local-uploads.log"),
            $"POST {DateTimeOffset.UtcNow:O} bytes={body.Length}\n");
        return new(200, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Upload received by local fixture."));
    }

    private static FixtureResponse Health()
    {
        int sendCount, uploadCount;
        lock (gate) { sendCount = sends; uploadCount = uploads; }
        return new(200, "application/json", Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { sendCount, uploadCount })));
    }

    private static async Task<(string Method, string Path, int ContentLength)> ReadRequestAsync(NetworkStream stream)
    {
        using var header = new MemoryStream();
        var one = new byte[1];
        var matched = 0;
        while (header.Length < 64 * 1024)
        {
            var read = await stream.ReadAsync(one.AsMemory());
            if (read == 0) throw new EndOfStreamException("The local fixture request closed before its headers arrived.");
            header.WriteByte(one[0]);
            matched = (matched, one[0]) switch
            {
                (0, 13) => 1,
                (1, 10) => 2,
                (2, 13) => 3,
                (3, 10) => 4,
                (_, 13) => 1,
                _ => 0
            };
            if (matched == 4) break;
        }
        if (matched != 4) throw new InvalidDataException("The local fixture request headers are too large.");
        var lines = Encoding.ASCII.GetString(header.ToArray()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var requestLine = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (requestLine.Length < 2) throw new InvalidDataException("The local fixture request line is invalid.");
        var contentLength = 0;
        foreach (var line in lines.Skip(1))
        {
            var separator = line.IndexOf(':');
            if (separator > 0 && line[..separator].Equals("Content-Length", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(line[(separator + 1)..].Trim(), out var parsed)) contentLength = parsed;
        }
        if (contentLength is < 0 or > 8 * 1024 * 1024) throw new InvalidDataException("The local fixture request body is too large.");
        var target = requestLine[1].Split('?', 2)[0];
        return (requestLine[0], target, contentLength);
    }

    private static async Task WriteResponseAsync(NetworkStream stream, FixtureResponse response)
    {
        var reason = response.StatusCode == 200 ? "OK" : response.StatusCode == 404 ? "Not Found" : "Error";
        var header = Encoding.ASCII.GetBytes($"HTTP/1.1 {response.StatusCode} {reason}\r\nContent-Type: {response.ContentType}\r\nContent-Length: {response.Bytes.Length}\r\nConnection: close\r\nCache-Control: no-store\r\n\r\n");
        await stream.WriteAsync(header);
        await stream.WriteAsync(response.Bytes);
        await stream.FlushAsync();
    }

    private sealed record FixtureResponse(int StatusCode, string ContentType, byte[] Bytes);
}
