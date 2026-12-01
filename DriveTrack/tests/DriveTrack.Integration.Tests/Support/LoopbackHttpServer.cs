using System.Net;
using System.Net.Sockets;
using System.Text;

namespace DriveTrack.Integration.Tests.Support;

// TcpListener rather than HttpListener, which needs a URL reservation on Windows.
internal sealed class LoopbackHttpServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stopping = new();
    private readonly Task _accepting;
    private readonly Lock _gate = new();
    private readonly List<RecordedRequest> _requests = [];
    private readonly Func<RecordedRequest, CannedResponse> _respond;

    private LoopbackHttpServer(TcpListener listener, Func<RecordedRequest, CannedResponse> respond)
    {
        _listener = listener;
        _respond = respond;
        _accepting = Task.Run(AcceptAsync);
    }

    internal sealed record RecordedRequest(
        string Method,
        string Target,
        IReadOnlyDictionary<string, string> Headers,
        byte[] Body)
    {
        public string? UserAgent => Header("User-Agent");

        public string BodyText => Encoding.UTF8.GetString(Body);

        public string? Header(string name) => Headers.TryGetValue(name, out var value) ? value : null;
    }

    internal sealed record CannedResponse(
        int Status,
        string Body,
        string ContentType = "application/json; charset=utf-8");

    public static LoopbackHttpServer Start(Func<RecordedRequest, CannedResponse> respond)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        return new LoopbackHttpServer(listener, respond);
    }

    public string BaseAddress =>
        "http://127.0.0.1:"
        + ((IPEndPoint)_listener.LocalEndpoint).Port.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + "/";

    public IReadOnlyList<RecordedRequest> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync();
        _listener.Stop();

        try
        {
            await _accepting;
        }
        catch (Exception)
        {
            // Torn down; whatever the loop was waiting on no longer matters.
        }

        _stopping.Dispose();
    }

    private async Task AcceptAsync()
    {
        while (!_stopping.IsCancellationRequested)
        {
            TcpClient client;

            try
            {
                client = await _listener.AcceptTcpClientAsync(_stopping.Token);
            }
            catch (Exception)
            {
                return;
            }

            // Each connection on its own task; nothing awaits it.
            _ = ServeAsync(client);
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        try
        {
            using (client)
            {
                await using var stream = client.GetStream();

                var request = await ReadRequestAsync(stream);

                if (request is null)
                {
                    return;
                }

                lock (_gate)
                {
                    _requests.Add(request);
                }

                var answer = _respond(request);
                var body = Encoding.UTF8.GetBytes(answer.Body);

                var header =
                    "HTTP/1.1 " + answer.Status.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " S\r\n"
                    + "Content-Type: " + answer.ContentType + "\r\n"
                    + "Content-Length: "
                    + body.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\r\n"
                    + "Connection: close\r\n\r\n";

                await stream.WriteAsync(Encoding.ASCII.GetBytes(header));
                await stream.WriteAsync(body);
                await stream.FlushAsync();
            }
        }
        catch (Exception)
        {
            // A client that hung up mid-exchange is the adapter's business.
        }
    }

    // Read as bytes: decoding a PNG body as ASCII would corrupt it. Only the head is decoded.
    private static async Task<RecordedRequest?> ReadRequestAsync(NetworkStream stream)
    {
        var received = new MemoryStream();
        var buffer = new byte[8192];
        var separator = -1;

        while (separator < 0)
        {
            var read = await stream.ReadAsync(buffer);

            if (read == 0)
            {
                return null;
            }

            received.Write(buffer, 0, read);
            separator = IndexOfHeadEnd(received.GetBuffer(), (int)received.Length);
        }

        var head = Encoding.ASCII.GetString(received.GetBuffer(), 0, separator);
        var lines = head.Split("\r\n");
        var start = lines[0].Split(' ');

        var method = start.Length > 0 ? start[0] : string.Empty;
        var target = start.Length > 1 ? start[1] : string.Empty;

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);

            if (colon > 0)
            {
                headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
            }
        }

        // Answer Expect: 100-continue, or HttpClient waits out its timeout before sending the body.
        if (headers.TryGetValue("Expect", out var expect)
            && expect.Contains("100-continue", StringComparison.OrdinalIgnoreCase))
        {
            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n"));
            await stream.FlushAsync();
        }

        var bodyStart = separator + 4;
        var length = headers.TryGetValue("Content-Length", out var declared)
            && int.TryParse(declared, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : 0;

        var body = new MemoryStream();

        body.Write(received.GetBuffer(), bodyStart, (int)received.Length - bodyStart);

        while (body.Length < length)
        {
            var read = await stream.ReadAsync(buffer);

            if (read == 0)
            {
                break;
            }

            body.Write(buffer, 0, read);
        }

        return new RecordedRequest(method, target, headers, body.ToArray());
    }

    private static int IndexOfHeadEnd(byte[] bytes, int length)
    {
        for (var index = 0; index + 3 < length; index++)
        {
            if (bytes[index] == (byte)'\r'
                && bytes[index + 1] == (byte)'\n'
                && bytes[index + 2] == (byte)'\r'
                && bytes[index + 3] == (byte)'\n')
            {
                return index;
            }
        }

        return -1;
    }
}
