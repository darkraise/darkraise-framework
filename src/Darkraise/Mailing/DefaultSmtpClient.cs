using System.Globalization;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;

namespace Darkraise.Mailing;

public sealed class DefaultSmtpClient(SmtpOptions options) : IEmailClient
{
    private const string InvalidHost = "SMTP host contains invalid characters";

    private static readonly UTF8Encoding Utf8NoPreamble = new(encoderShouldEmitUTF8Identifier: false);

    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private bool _disposed;

    public async Task<SendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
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
        StreamWriter? writer = null;

        try
        {
            var host = options.Host ?? throw new InvalidOperationException("SMTP host is not configured.");
            if (!IsValidHost(host))
                return Failure(InvalidHost);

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

            var reader = new SmtpReplyReader(stream);
            writer = CreateCommandWriter(stream);

            var greeting = await ReadResponseAsync(reader, options.ReadWriteTimeout, cancellationToken);
            if (!IsSuccessResponse(greeting.Code))
                return Failure($"Greeting failed: {greeting.Text}");

            var ehloHost = Environment.MachineName.All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '.')
                ? Environment.MachineName
                : "localhost";
            var ehloResp = await SendCommandAsync(
                writer,
                reader,
                $"EHLO {ehloHost}",
                options.ReadWriteTimeout,
                cancellationToken
            );
            if (!IsSuccessResponse(ehloResp.Code))
            {
                ehloResp = await SendCommandAsync(
                    writer,
                    reader,
                    $"HELO {ehloHost}",
                    options.ReadWriteTimeout,
                    cancellationToken
                );
                if (!IsSuccessResponse(ehloResp.Code))
                    return Failure($"EHLO/HELO failed: {ehloResp.Text}");
            }

            if (socketType == SmtpSocketType.StartTls)
            {
                var startTlsResp = await SendCommandAsync(
                    writer,
                    reader,
                    "STARTTLS",
                    options.ReadWriteTimeout,
                    cancellationToken
                );
                if (startTlsResp.Code != 220)
                    return Failure($"STARTTLS failed: {startTlsResp.Text}");

                // Bytes that arrived with the reply were sent before TLS: reading them later would treat
                // injected plain text as part of the secured session.
                if (reader.HasBufferedData)
                    return Failure("STARTTLS failed: the server sent data after its reply");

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
                        await SendCommandAsync(writer, reader, "QUIT", options.ReadWriteTimeout, cancellationToken);
                    }
                    catch
                    { /* best-effort */
                    }
                    return Failure($"STARTTLS upgrade failed: {ex.Message}");
                }

                // TLS succeeded — safe to swap reader/writer now.
                writer.Dispose();

                stream = tlsStream;
                reader = new SmtpReplyReader(stream);
                writer = CreateCommandWriter(stream);

                ehloResp = await SendCommandAsync(
                    writer,
                    reader,
                    $"EHLO {ehloHost}",
                    options.ReadWriteTimeout,
                    cancellationToken
                );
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
            var mailFromResp = await SendCommandAsync(
                writer,
                reader,
                $"MAIL FROM:<{fromAddr}>",
                options.ReadWriteTimeout,
                cancellationToken
            );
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
                var rcptResp = await SendCommandAsync(
                    writer,
                    reader,
                    $"RCPT TO:<{rcpt}>",
                    options.ReadWriteTimeout,
                    cancellationToken
                );
                if (!IsSuccessResponse(rcptResp.Code))
                    return Failure($"RCPT TO <{rcpt}> failed: {rcptResp.Text}");
            }

            var dataResp = await SendCommandAsync(writer, reader, "DATA", options.ReadWriteTimeout, cancellationToken);
            if (dataResp.Code != 354)
                return Failure($"DATA failed: {dataResp.Text}");

            var mimeBody = BuildMimeMessage(message);
            var bodyWriter = writer;
            await WithTimeoutAsync<bool>(
                async token =>
                {
                    await bodyWriter.WriteAsync(mimeBody.AsMemory(), token);
                    await bodyWriter.FlushAsync(token);
                    return true;
                },
                options.ReadWriteTimeout,
                cancellationToken
            );

            var dotResp = await ReadResponseAsync(reader, options.ReadWriteTimeout, cancellationToken);
            if (!IsSuccessResponse(dotResp.Code))
                return Failure($"Message delivery failed: {dotResp.Text}");

            try
            {
                await SendCommandAsync(writer, reader, "QUIT", options.ReadWriteTimeout, cancellationToken);
            }
            catch (Exception)
            {
                // The server has accepted the message: a failed QUIT must not report it as unsent.
            }

            return new SendResult { Success = true, RawResponse = dotResp.Text };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Failure(ex.Message);
        }
        finally
        {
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

    private static bool IsValidHost(string host)
    {
        foreach (var c in host)
        {
            if (char.IsControl(c) || char.IsWhiteSpace(c) || c is '<' or '>')
                return false;
        }

        return true;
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
        SmtpReplyReader reader,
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
            var resp = await SendCommandAsync(
                writer,
                reader,
                $"AUTH PLAIN {encoded}",
                options.ReadWriteTimeout,
                cancellationToken
            );
            if (resp.Code == 235)
                return new SendResult { Success = true, RawResponse = resp.Text };
        }

        var loginResp = await SendCommandAsync(writer, reader, "AUTH LOGIN", options.ReadWriteTimeout, cancellationToken);
        if (loginResp.Code != 334)
            return Failure($"AUTH LOGIN failed: {loginResp.Text}");

        var userResp = await SendCommandAsync(
            writer,
            reader,
            Convert.ToBase64String(Encoding.UTF8.GetBytes(username)),
            options.ReadWriteTimeout,
            cancellationToken
        );
        if (userResp.Code != 334)
            return Failure($"AUTH LOGIN username failed: {userResp.Text}");

        var passResp = await SendCommandAsync(
            writer,
            reader,
            Convert.ToBase64String(Encoding.UTF8.GetBytes(password)),
            options.ReadWriteTimeout,
            cancellationToken
        );
        if (passResp.Code != 235)
            return Failure($"AUTH LOGIN password failed: {passResp.Text}");

        return new SendResult { Success = true, RawResponse = passResp.Text };
    }

    internal static StreamWriter CreateCommandWriter(Stream stream) =>
        new(stream, Utf8NoPreamble, leaveOpen: true) { AutoFlush = true, NewLine = "\r\n" };

    private static Task<SmtpResponse> SendCommandAsync(
        StreamWriter writer,
        SmtpReplyReader reader,
        string command,
        TimeSpan timeout,
        CancellationToken cancellationToken
    ) =>
        WithTimeoutAsync(
            async token =>
            {
                await writer.WriteLineAsync(command.AsMemory(), token);
                await writer.FlushAsync(token);
                return await ReadResponseCoreAsync(reader, token);
            },
            timeout,
            cancellationToken
        );

    internal static Task<SmtpResponse> ReadResponseAsync(
        SmtpReplyReader reader,
        TimeSpan timeout,
        CancellationToken cancellationToken = default
    ) => WithTimeoutAsync(token => ReadResponseCoreAsync(reader, token), timeout, cancellationToken);

    /// <summary>
    /// Applies a per-operation deadline. TcpClient's ReceiveTimeout/SendTimeout govern
    /// synchronous socket calls only, so async protocol I/O would otherwise wait forever on
    /// a server that stops responding mid-conversation.
    /// </summary>
    private static async Task<T> WithTimeoutAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        TimeSpan timeout,
        CancellationToken cancellationToken
    )
    {
        if (timeout <= TimeSpan.Zero)
            return await operation(cancellationToken);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);

        try
        {
            return await operation(timeoutCts.Token);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"SMTP operation timed out after {timeout.TotalSeconds:F0}s.");
        }
    }

    private static async Task<SmtpResponse> ReadResponseCoreAsync(SmtpReplyReader reader, CancellationToken cancellationToken)
    {
        var sb = new StringBuilder();
        int code = 0;
        var iterations = 0;

        while (true)
        {
            if (++iterations > 1000)
                throw new InvalidOperationException("SMTP response exceeded maximum line count.");

            cancellationToken.ThrowIfCancellationRequested();
            var line = await reader.ReadLineAsync(cancellationToken);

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
        if (options.Host is { } host && !IsValidHost(host))
            throw new ArgumentException(InvalidHost);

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
        sb.Append(CultureInfo.InvariantCulture, $"Date: {DateTime.UtcNow:R}").Append("\r\n");
        sb.Append(CultureInfo.InvariantCulture, $"Message-ID: <{Guid.NewGuid():N}@{options.Host}>").Append("\r\n");
        sb.Append("MIME-Version: 1.0").Append("\r\n");

        if (message.IsBodyHtml)
        {
            sb.Append(CultureInfo.InvariantCulture, $"Content-Type: multipart/alternative; boundary=\"{boundary}\"")
                .Append("\r\n");
            sb.Append("\r\n");

            sb.Append(CultureInfo.InvariantCulture, $"--{boundary}").Append("\r\n");
            sb.Append("Content-Type: text/plain; charset=utf-8").Append("\r\n");
            sb.Append("Content-Transfer-Encoding: base64").Append("\r\n");
            sb.Append("\r\n");
            sb.Append(ToBase64Wrapped(StripHtml(message.Body))).Append("\r\n");

            sb.Append(CultureInfo.InvariantCulture, $"--{boundary}").Append("\r\n");
            sb.Append("Content-Type: text/html; charset=utf-8").Append("\r\n");
            sb.Append("Content-Transfer-Encoding: base64").Append("\r\n");
            sb.Append("\r\n");
            sb.Append(ToBase64Wrapped(message.Body)).Append("\r\n");

            sb.Append(CultureInfo.InvariantCulture, $"--{boundary}--").Append("\r\n");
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

        // RFC 2047 caps an encoded word at 75 characters, so long values are split across
        // several words joined by folding whitespace. Splitting happens on rune boundaries:
        // a word whose base64 decodes to half a character is not valid UTF-8.
        const int MaxEncodedWordLength = 75;
        const int WordOverhead = 12; // "=?UTF-8?B?" plus "?="
        const int MaxBytesPerWord = (MaxEncodedWordLength - WordOverhead) / 4 * 3;

        var result = new StringBuilder();
        var chunk = new List<byte>(MaxBytesPerWord);
        Span<byte> runeBytes = stackalloc byte[4];

        foreach (var rune in value.EnumerateRunes())
        {
            var written = rune.EncodeToUtf8(runeBytes);

            if (chunk.Count + written > MaxBytesPerWord)
            {
                AppendEncodedWord(result, chunk);
                chunk.Clear();
            }

            for (var i = 0; i < written; i++)
                chunk.Add(runeBytes[i]);
        }

        if (chunk.Count > 0)
            AppendEncodedWord(result, chunk);

        return result.ToString();
    }

    private static void AppendEncodedWord(StringBuilder target, List<byte> bytes)
    {
        if (target.Length > 0)
            target.Append("\r\n "); // folding whitespace between encoded words

        target.Append("=?UTF-8?B?").Append(Convert.ToBase64String(bytes.ToArray())).Append("?=");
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
            // RFC 5321/RFC 2045 require CRLF regardless of platform.
            sb.Append(base64.AsSpan(i, len)).Append("\r\n");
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

        // Wait for an in-flight send to finish before disposing the semaphore: disposing it
        // underneath a sender makes that sender's Release throw ObjectDisposedException,
        // masking the result it was about to return.
        try
        {
            _sendLock.Wait(TimeSpan.FromSeconds(30));
        }
        catch (ObjectDisposedException)
        {
            // Raced with another Dispose; nothing left to wait for.
        }

        _sendLock.Dispose();
        // Fix #10: GC.SuppressFinalize removed — this class has no finalizer.
        // Subclasses that add unmanaged resources should override Dispose and add their own finalizer.
    }

    internal readonly record struct SmtpResponse(int Code, string Text);
}
