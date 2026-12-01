using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace DriveTrack.Integration.Tests.Support;

// SmtpClient sends credentials only when AUTH is advertised. No STARTTLS: there is no certificate.
internal sealed class LoopbackSmtpServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stopping = new();
    private readonly Task _accepting;
    private readonly Lock _gate = new();
    private readonly List<RecordedMessage> _messages = [];
    private readonly List<RecordedCredential> _credentials = [];
    private readonly bool _advertiseAuth;

    private LoopbackSmtpServer(TcpListener listener, bool advertiseAuth)
    {
        _listener = listener;
        _advertiseAuth = advertiseAuth;
        _accepting = Task.Run(AcceptAsync);
    }

    internal sealed record RecordedCredential(string Mechanism, string User, string Password);

    internal sealed record RecordedMessage(string From, IReadOnlyList<string> Recipients, string Data)
    {
        public string Headers => Split().Headers;

        // Transfer encoding undone: MailMessage base64-encodes non-ASCII bodies.
        public string Text
        {
            get
            {
                var (headers, body) = Split();

                return headers.Contains("base64", StringComparison.OrdinalIgnoreCase)
                    ? Encoding.UTF8.GetString(Convert.FromBase64String(
                        body.Replace("\r", string.Empty, StringComparison.Ordinal)
                            .Replace("\n", string.Empty, StringComparison.Ordinal)))
                    : body;
            }
        }

        private (string Headers, string Body) Split()
        {
            var separator = Data.IndexOf("\r\n\r\n", StringComparison.Ordinal);

            if (separator < 0)
            {
                separator = Data.IndexOf("\n\n", StringComparison.Ordinal);

                return separator < 0
                    ? (Data, string.Empty)
                    : (Data[..separator], Data[(separator + 2)..]);
            }

            return (Data[..separator], Data[(separator + 4)..]);
        }
    }

    public static LoopbackSmtpServer Start(bool advertiseAuth = false)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        return new LoopbackSmtpServer(listener, advertiseAuth);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public IReadOnlyList<RecordedMessage> Messages
    {
        get
        {
            lock (_gate)
            {
                return [.. _messages];
            }
        }
    }

    public IReadOnlyList<RecordedCredential> Credentials
    {
        get
        {
            lock (_gate)
            {
                return [.. _credentials];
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
            // Stopping the listener ends the accept loop with an exception; that is the mechanism.
        }

        _stopping.Dispose();
    }

    private async Task AcceptAsync()
    {
        while (!_stopping.IsCancellationRequested)
        {
            using var connection = await _listener.AcceptTcpClientAsync(_stopping.Token);

            await ConverseAsync(connection);
        }
    }

    private async Task ConverseAsync(TcpClient connection)
    {
        using var stream = connection.GetStream();
        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true)
        {
            AutoFlush = true,
            NewLine = "\r\n",
        };

        await writer.WriteLineAsync("220 loopback.drivetrack.test ESMTP");

        var from = string.Empty;
        var recipients = new List<string>();

        while (await reader.ReadLineAsync(_stopping.Token) is { } line)
        {
            if (line.StartsWith("EHLO", StringComparison.OrdinalIgnoreCase))
            {
                if (_advertiseAuth)
                {
                    await writer.WriteLineAsync("250-loopback.drivetrack.test");
                    await writer.WriteLineAsync("250 AUTH PLAIN LOGIN");
                }
                else
                {
                    await writer.WriteLineAsync("250 loopback.drivetrack.test");
                }
            }
            else if (_advertiseAuth && line.StartsWith("AUTH ", StringComparison.OrdinalIgnoreCase))
            {
                var credential = await AuthenticateAsync(line, reader, writer);

                if (credential is null)
                {
                    await writer.WriteLineAsync("504 5.5.4 Unrecognized authentication type");
                    continue;
                }

                lock (_gate)
                {
                    _credentials.Add(credential);
                }

                await writer.WriteLineAsync("235 2.7.0 Authentication successful");
            }
            else if (line.StartsWith("HELO", StringComparison.OrdinalIgnoreCase))
            {
                await writer.WriteLineAsync("250 loopback.drivetrack.test");
            }
            else if (line.StartsWith("MAIL FROM:", StringComparison.OrdinalIgnoreCase))
            {
                from = Address(line);

                await writer.WriteLineAsync("250 OK");
            }
            else if (line.StartsWith("RCPT TO:", StringComparison.OrdinalIgnoreCase))
            {
                recipients.Add(Address(line));

                await writer.WriteLineAsync("250 OK");
            }
            else if (line.Equals("DATA", StringComparison.OrdinalIgnoreCase))
            {
                await writer.WriteLineAsync("354 End with <CRLF>.<CRLF>");

                var data = await DataAsync(reader);

                lock (_gate)
                {
                    _messages.Add(new RecordedMessage(from, [.. recipients], data));
                }

                recipients.Clear();

                await writer.WriteLineAsync("250 OK");
            }
            else if (line.Equals("QUIT", StringComparison.OrdinalIgnoreCase))
            {
                await writer.WriteLineAsync("221 Bye");

                return;
            }
            else
            {
                await writer.WriteLineAsync("250 OK");
            }
        }
    }

    private async Task<RecordedCredential?> AuthenticateAsync(
        string line,
        StreamReader reader,
        StreamWriter writer)
    {
        var parts = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        var mechanism = parts[1].ToUpperInvariant();
        var initial = parts.Length > 2 ? parts[2] : null;

        switch (mechanism)
        {
            case "PLAIN":
            {
                var response = initial ?? await ChallengeAsync(string.Empty, reader, writer);
                var fields = Decode(response).Split('\0');

                return new RecordedCredential(mechanism, fields[^2], fields[^1]);
            }

            case "LOGIN":
            {
                var user = initial ?? await ChallengeAsync("Username:", reader, writer);
                var password = await ChallengeAsync("Password:", reader, writer);

                return new RecordedCredential(mechanism, Decode(user), Decode(password));
            }

            default:
                return null;
        }
    }

    private async Task<string> ChallengeAsync(string prompt, StreamReader reader, StreamWriter writer)
    {
        await writer.WriteLineAsync(
            "334 " + Convert.ToBase64String(Encoding.UTF8.GetBytes(prompt)));

        return await reader.ReadLineAsync(_stopping.Token) ?? string.Empty;
    }

    private static string Decode(string base64) =>
        Encoding.UTF8.GetString(Convert.FromBase64String(base64.Trim()));

    private async Task<string> DataAsync(StreamReader reader)
    {
        var body = new StringBuilder();

        while (await reader.ReadLineAsync(_stopping.Token) is { } line)
        {
            if (line == ".")
            {
                break;
            }

            body.AppendLine(line.StartsWith('.') ? line[1..] : line);
        }

        return body.ToString();
    }

    private static string Address(string line)
    {
        var open = line.IndexOf('<', StringComparison.Ordinal);
        var close = line.IndexOf('>', StringComparison.Ordinal);

        return open >= 0 && close > open
            ? line[(open + 1)..close]
            : line[(line.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim();
    }

    public string PortSetting => Port.ToString(CultureInfo.InvariantCulture);
}
