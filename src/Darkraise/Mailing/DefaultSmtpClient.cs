using System.Globalization;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;

namespace Darkraise.Mailing;

public sealed class DefaultSmtpClient(SmtpOptions options) : IEmailClient
{
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private bool _disposed;

    public async Task<SendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        // Fix #11: check disposed AFTER acquiring the semaphore so a concurrent Dispose()
        // cannot sneak in between the check and the wait.
        await _sendLock.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return await SendCoreAsync(message, cancellationToken);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private async Task<SendResult> SendCoreAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        TcpClient? tcp = null;
        Stream? stream = null;
        StreamReader? reader = null;
        StreamWriter? writer = null;

        try
        {
            var host = options.Host ?? throw new InvalidOperationException("SMTP host is not configured.");
            var port = options.Port;
            var socketType = ResolveSocketType();

            tcp = new TcpClient();

            // Fix #7: apply read/write timeouts (stored as TimeSpan; convert to ms).
            int rwTimeoutMs = (int)options.ReadWriteTimeout.TotalMilliseconds;
            tcp.ReceiveTimeout = rwTimeoutMs;
            tcp.SendTimeout = rwTimeoutMs;

            await ConnectWithTimeoutAsync(tcp, host, port, cancellationToken);

            stream = tcp.GetStream();

            if (socketType == SmtpSocketType.ImplicitTls)
            {
                stream = await WrapWithTlsAsync(stream, host, cancellationToken);
            }

            reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
            writer = new StreamWriter(stream, Encoding.UTF8, leaveOpen: true) { AutoFlush = true };

            var greeting = await ReadResponseAsync(reader, cancellationToken);
            if (!IsSuccessResponse(greeting.Code))
                return Failure($"Greeting failed: {greeting.Text}");

            var ehloHost = Environment.MachineName.All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '.')
                ? Environment.MachineName
                : "localhost";
            var ehloResp = await SendCommandAsync(writer, reader, $"EHLO {ehloHost}", cancellationToken);
            if (!IsSuccessResponse(ehloResp.Code))
            {
                ehloResp = await SendCommandAsync(writer, reader, $"HELO {ehloHost}", cancellationToken);
                if (!IsSuccessResponse(ehloResp.Code))
                    return Failure($"EHLO/HELO failed: {ehloResp.Text}");
            }

            if (socketType == SmtpSocketType.StartTls)
            {
                var startTlsResp = await SendCommandAsync(writer, reader, "STARTTLS", cancellationToken);
                if (!IsSuccessResponse(startTlsResp.Code))
                    return Failure($"STARTTLS failed: {startTlsResp.Text}");

                // Fix #9: upgrade to TLS before disposing the old reader/writer.
                // If the upgrade throws we can still use the old pair to send QUIT gracefully.
                Stream tlsStream;
                try
                {
                    tlsStream = await WrapWithTlsAsync(stream, host, cancellationToken);
                }
                catch (Exception ex)
                {
                    // TLS upgrade failed — try to send a clean QUIT on the plain stream.
                    try
                    {
                        await SendCommandAsync(writer, reader, "QUIT", cancellationToken);
                    }
                    catch
                    { /* best-effort */
                    }
                    return Failure($"STARTTLS upgrade failed: {ex.Message}");
                }

                // TLS succeeded — safe to swap reader/writer now.
                reader.Dispose();
                writer.Dispose();

                stream = tlsStream;
                reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
                writer = new StreamWriter(stream, Encoding.UTF8, leaveOpen: true) { AutoFlush = true };

                ehloResp = await SendCommandAsync(writer, reader, $"EHLO {ehloHost}", cancellationToken);
                if (!IsSuccessResponse(ehloResp.Code))
                    return Failure($"Post-STARTTLS EHLO failed: {ehloResp.Text}");
            }

            if (!string.IsNullOrEmpty(options.Username) && !string.IsNullOrEmpty(options.Password))
            {
                // Fix #8: note — credentials are transmitted here. When socketType is
                // PlainText the stream is unencrypted and credentials will be sent in the
                // clear. This is a security risk; prefer StartTls or ImplicitTls in production.
                var authResult = await AuthenticateAsync(writer, reader, ehloResp.Text, cancellationToken);
                if (!authResult.Success)
                    return authResult;
            }

            // Fix #5: validate addresses before interpolating into SMTP commands.
            var fromAddr = message.From.Address;
            ValidateSmtpAddress(fromAddr);
            var mailFromResp = await SendCommandAsync(writer, reader, $"MAIL FROM:<{fromAddr}>", cancellationToken);
            if (!IsSuccessResponse(mailFromResp.Code))
                return Failure($"MAIL FROM failed: {mailFromResp.Text}");

            var allRecipients = new List<string>();
            foreach (var to in message.To)
                allRecipients.Add(to.Address);
            foreach (var cc in message.Cc)
                allRecipients.Add(cc.Address);
            foreach (var bcc in message.Bcc)
                allRecipients.Add(bcc.Address);

            foreach (var rcpt in allRecipients)
            {
                ValidateSmtpAddress(rcpt);
                var rcptResp = await SendCommandAsync(writer, reader, $"RCPT TO:<{rcpt}>", cancellationToken);
                if (!IsSuccessResponse(rcptResp.Code))
                    return Failure($"RCPT TO <{rcpt}> failed: {rcptResp.Text}");
            }

            var dataResp = await SendCommandAsync(writer, reader, "DATA", cancellationToken);
            if (dataResp.Code != 354)
                return Failure($"DATA failed: {dataResp.Text}");

            var mimeBody = BuildMimeMessage(message);
            await writer.WriteAsync(mimeBody.AsMemory(), cancellationToken);
            await writer.FlushAsync(cancellationToken);

            var dotResp = await ReadResponseAsync(reader, cancellationToken);
            if (!IsSuccessResponse(dotResp.Code))
                return Failure($"Message delivery failed: {dotResp.Text}");

            await SendCommandAsync(writer, reader, "QUIT", cancellationToken);

            return new SendResult { Success = true, RawResponse = dotResp.Text };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Failure(ex.Message);
        }
        finally
        {
            reader?.Dispose();
            writer?.Dispose();
            if (stream is SslStream ssl)
                ssl.Dispose();
            else
                stream?.Dispose();
            tcp?.Dispose();
        }
    }

    private async Task ConnectWithTimeoutAsync(TcpClient tcp, string host, int port, CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(options.ConnectTimeout);
        await tcp.ConnectAsync(host, port, cts.Token);
    }

    /// <summary>
    /// Validates that an email address does not contain characters that could be used for
    /// SMTP command injection (Fix #5).
    /// </summary>
    private static void ValidateSmtpAddress(string address)
    {
        if (address.AsSpan().IndexOfAny('>', '\r', '\n') >= 0)
            throw new ArgumentException($"Email address contains invalid characters: {address}", nameof(address));
    }

    private async Task<SslStream> WrapWithTlsAsync(Stream innerStream, string host, CancellationToken cancellationToken)
    {
        // Fix #6: when ValidateCertificates is false the remote certificate is accepted
        // unconditionally. This disables TLS trust verification and makes the connection
        // susceptible to man-in-the-middle attacks. Only use this in trusted/test environments.
        var sslStream = new SslStream(
            innerStream,
            leaveInnerStreamOpen: true,
            (_, _, _, errors) => !options.ValidateCertificates || errors == SslPolicyErrors.None
        );

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(options.ConnectTimeout);
        await sslStream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, cts.Token);

        return sslStream;
    }

    private async Task<SendResult> AuthenticateAsync(
        StreamWriter writer,
        StreamReader reader,
        string ehloResponse,
        CancellationToken cancellationToken
    )
    {
        var username = options.Username!;
        var password = options.Password!;

        if (
            ehloResponse.Contains("AUTH", StringComparison.OrdinalIgnoreCase)
            && ehloResponse.Contains("PLAIN", StringComparison.OrdinalIgnoreCase)
        )
        {
            var credentials = $"\0{username}\0{password}";
            var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(credentials));
            var resp = await SendCommandAsync(writer, reader, $"AUTH PLAIN {encoded}", cancellationToken);
            if (resp.Code == 235)
                return new SendResult { Success = true, RawResponse = resp.Text };
        }

        var loginResp = await SendCommandAsync(writer, reader, "AUTH LOGIN", cancellationToken);
        if (loginResp.Code != 334)
            return Failure($"AUTH LOGIN failed: {loginResp.Text}");

        var userResp = await SendCommandAsync(
            writer,
            reader,
            Convert.ToBase64String(Encoding.UTF8.GetBytes(username)),
            cancellationToken
        );
        if (userResp.Code != 334)
            return Failure($"AUTH LOGIN username failed: {userResp.Text}");

        var passResp = await SendCommandAsync(
            writer,
            reader,
            Convert.ToBase64String(Encoding.UTF8.GetBytes(password)),
            cancellationToken
        );
        if (passResp.Code != 235)
            return Failure($"AUTH LOGIN password failed: {passResp.Text}");

        return new SendResult { Success = true, RawResponse = passResp.Text };
    }

    private static async Task<SmtpResponse> SendCommandAsync(
        StreamWriter writer,
        StreamReader reader,
        string command,
        CancellationToken cancellationToken
    )
    {
        await writer.WriteLineAsync(command.AsMemory(), cancellationToken);
        await writer.FlushAsync(cancellationToken);
        return await ReadResponseAsync(reader, cancellationToken);
    }

    internal static async Task<SmtpResponse> ReadResponseAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var sb = new StringBuilder();
        int code = 0;
        var iterations = 0;

        while (true)
        {
            if (++iterations > 1000)
                throw new InvalidOperationException("SMTP response exceeded maximum line count.");

            cancellationToken.ThrowIfCancellationRequested();
            var line =
                await reader.ReadLineAsync(cancellationToken)
                ?? throw new InvalidOperationException("Connection closed unexpectedly.");

            if (line.Length < 3)
                throw new InvalidOperationException($"Invalid SMTP response: {line}");

            if (int.TryParse(line.AsSpan(0, 3), NumberStyles.None, CultureInfo.InvariantCulture, out var parsedCode))
                code = parsedCode;

            sb.Append(line).Append("\r\n");

            if (line.Length == 3 || line[3] == ' ')
                break;
        }

        return new SmtpResponse(code, sb.ToString().TrimEnd());
    }

    internal static SmtpResponse ParseResponse(string rawResponse)
    {
        var lines = rawResponse.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        int code = 0;

        foreach (var line in lines)
        {
            if (
                line.Length >= 3
                && int.TryParse(line.AsSpan(0, 3), NumberStyles.None, CultureInfo.InvariantCulture, out var parsedCode)
            )
                code = parsedCode;
        }

        return new SmtpResponse(code, rawResponse.TrimEnd());
    }

    internal string BuildMimeMessage(EmailMessage message)
    {
        var sb = new StringBuilder();
        var boundary = $"----=_Part_{Guid.NewGuid():N}";

        sb.Append("From: ").Append(FormatMailAddress(message.From.DisplayName, message.From.Address)).Append("\r\n");

        if (message.To.Count > 0)
            sb.Append("To: ")
                .Append(string.Join(", ", message.To.Select(a => FormatMailAddress(a.DisplayName, a.Address))))
                .Append("\r\n");

        if (message.Cc.Count > 0)
            sb.Append("Cc: ")
                .Append(string.Join(", ", message.Cc.Select(a => FormatMailAddress(a.DisplayName, a.Address))))
                .Append("\r\n");

        sb.Append("Subject: ").Append(EncodeHeaderValue(message.Subject)).Append("\r\n");
        sb.Append($"Date: {DateTime.UtcNow:R}").Append("\r\n");
        sb.Append($"Message-ID: <{Guid.NewGuid():N}@{options.Host}>").Append("\r\n");
        sb.Append("MIME-Version: 1.0").Append("\r\n");

        if (message.IsBodyHtml)
        {
            sb.Append($"Content-Type: multipart/alternative; boundary=\"{boundary}\"").Append("\r\n");
            sb.Append("\r\n");

            sb.Append($"--{boundary}").Append("\r\n");
            sb.Append("Content-Type: text/plain; charset=utf-8").Append("\r\n");
            sb.Append("Content-Transfer-Encoding: base64").Append("\r\n");
            sb.Append("\r\n");
            sb.Append(ToBase64Wrapped(StripHtml(message.Body))).Append("\r\n");

            sb.Append($"--{boundary}").Append("\r\n");
            sb.Append("Content-Type: text/html; charset=utf-8").Append("\r\n");
            sb.Append("Content-Transfer-Encoding: base64").Append("\r\n");
            sb.Append("\r\n");
            sb.Append(ToBase64Wrapped(message.Body)).Append("\r\n");

            sb.Append($"--{boundary}--").Append("\r\n");
        }
        else
        {
            sb.Append("Content-Type: text/plain; charset=utf-8").Append("\r\n");
            sb.Append("Content-Transfer-Encoding: base64").Append("\r\n");
            sb.Append("\r\n");
            sb.Append(ToBase64Wrapped(message.Body)).Append("\r\n");
        }

        var body = DotStuff(sb.ToString());

        if (!body.EndsWith("\r\n", StringComparison.Ordinal))
            body += "\r\n";

        body += ".\r\n";

        return body;
    }

    internal SmtpSocketType ResolveSocketType()
    {
        if (options.SocketType != SmtpSocketType.Auto)
            return options.SocketType;

        if (options.UseSsl)
            return SmtpSocketType.ImplicitTls;

        return options.Port == 465 ? SmtpSocketType.ImplicitTls : SmtpSocketType.StartTls;
    }

    internal static string DotStuff(string text)
    {
        var sb = new StringBuilder(text.Length);
        bool atLineStart = true;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];

            if (atLineStart && c == '.')
                sb.Append('.');

            sb.Append(c);

            atLineStart = c == '\n';
        }

        return sb.ToString();
    }

    private static string FormatMailAddress(string? displayName, string address)
    {
        if (string.IsNullOrWhiteSpace(displayName))
            return $"<{address}>";

        return $"{EncodeHeaderValue(displayName)} <{address}>";
    }

    internal static string EncodeHeaderValue(string value)
    {
        if (string.IsNullOrEmpty(value))
            return value;

        if (value.IndexOfAny(['\r', '\n']) >= 0)
            throw new ArgumentException("Header values must not contain CR or LF characters.", nameof(value));

        bool needsEncoding = false;
        foreach (char c in value)
        {
            if (c > 127)
            {
                needsEncoding = true;
                break;
            }
        }

        if (!needsEncoding)
            return value;

        var bytes = Encoding.UTF8.GetBytes(value);
        return $"=?UTF-8?B?{Convert.ToBase64String(bytes)}?=";
    }

    private static string ToBase64Wrapped(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var base64 = Convert.ToBase64String(bytes);

        if (base64.Length <= 76)
            return base64;

        var sb = new StringBuilder(base64.Length + base64.Length / 76 * 2);
        for (int i = 0; i < base64.Length; i += 76)
        {
            int len = Math.Min(76, base64.Length - i);
            sb.AppendLine(base64.Substring(i, len));
        }

        return sb.ToString().TrimEnd();
    }

    private static string StripHtml(string html)
    {
        var sb = new StringBuilder(html.Length);
        bool inTag = false;

        foreach (char c in html)
        {
            switch (c)
            {
                case '<':
                    inTag = true;
                    break;
                case '>':
                    inTag = false;
                    break;
                default:
                    if (!inTag)
                        sb.Append(c);
                    break;
            }
        }

        return sb.ToString();
    }

    private static bool IsSuccessResponse(int code) => code is >= 200 and < 400;

    private static SendResult Failure(string message) => new() { Success = false, RawResponse = message };

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _sendLock.Dispose();
        // Fix #10: GC.SuppressFinalize removed — this class has no finalizer.
        // Subclasses that add unmanaged resources should override Dispose and add their own finalizer.
    }

    internal readonly record struct SmtpResponse(int Code, string Text);
}
