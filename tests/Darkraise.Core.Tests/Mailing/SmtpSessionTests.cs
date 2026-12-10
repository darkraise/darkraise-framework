using System.Net.Mail;
using System.Text;
using Darkraise.Mailing;
using Darkraise.Tests.Net;

namespace Darkraise.Tests.Mailing;

public sealed class SmtpSessionTests
{
    private const string DataAfterStartTls = "STARTTLS failed: the server sent data after its reply";

    private const string InvalidHost = "SMTP host contains invalid characters";

    private const string LineTooLong = "SMTP reply line exceeded 4096 bytes.";

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task A_plain_session_delivers_the_message()
    {
        var (result, transcript) = await SendAsync(connection => ScriptedSmtpServer.AcceptMessageAsync(connection));

        Assert.True(result.Success, result.RawResponse);
        Assert.StartsWith("EHLO ", transcript);
        var lines = transcript.Split("\r\n");
        var ehlo = Array.FindIndex(lines, line => line.StartsWith("EHLO ", StringComparison.Ordinal));
        Assert.True(ehlo >= 0, transcript);
        var mailFrom = After(lines, "MAIL FROM:<a@example.com>", ehlo);
        var recipient = After(lines, "RCPT TO:<b@example.com>", mailFrom);
        var data = After(lines, "DATA", recipient);
        var end = After(lines, ".", data);
        After(lines, "QUIT", end);

        var body = lines[(data + 1)..end].Last(line => line.Length > 0);
        Assert.Equal("hello", Encoding.UTF8.GetString(Convert.FromBase64String(body)));
    }

    [Fact]
    public async Task Data_after_the_STARTTLS_reply_ends_the_session()
    {
        var (result, transcript) = await SendWithStartTlsAsync("220 Ready\r\n250 injected");

        Assert.False(result.Success);
        Assert.Equal(DataAfterStartTls, result.RawResponse);
        Assert.EndsWith("STARTTLS\r\n", transcript);
    }

    [Fact]
    public async Task A_STARTTLS_reply_other_than_220_fails_the_send()
    {
        var (result, transcript) = await SendWithStartTlsAsync("250 OK");

        Assert.False(result.Success);
        Assert.StartsWith("STARTTLS failed:", result.RawResponse);
        Assert.EndsWith("STARTTLS\r\n", transcript);
    }

    [Theory]
    [InlineData("smtp.example.com\r\nX-Injected: 1")]
    [InlineData("smtp example.com")]
    [InlineData("smtp.example.com>")]
    public async Task A_host_with_invalid_characters_is_refused_before_connecting(string host)
    {
        using var client = new DefaultSmtpClient(
            new SmtpOptions
            {
                Host = host,
                Port = LoopbackServer.UnusedPort(),
                ReadWriteTimeout = TimeSpan.FromSeconds(30),
                SocketType = SmtpSocketType.PlainText,
            }
        );

        var result = await client.SendAsync(Message()).WaitAsync(Wait);

        Assert.False(result.Success);
        Assert.Equal(InvalidHost, result.RawResponse);
    }

    [Fact]
    public async Task An_endless_reply_line_fails_the_send()
    {
        var (result, _) = await SendAsync(connection => connection.SendAsync(new string('a', 8193)));

        Assert.False(result.Success);
        Assert.Equal(LineTooLong, result.RawResponse);
    }

    [Fact]
    public async Task A_send_the_server_accepted_succeeds_without_a_QUIT_reply()
    {
        var (result, _) = await SendAsync(connection =>
            ScriptedSmtpServer.AcceptMessageAsync(connection, closeAfter: line => line == ".")
        );

        Assert.True(result.Success, result.RawResponse);
    }

    private static Task<(SendResult Result, string Transcript)> SendWithStartTlsAsync(string startTlsReply) =>
        SendAsync(
            connection =>
                ScriptedSmtpServer.AcceptMessageAsync(
                    connection,
                    line =>
                        line.StartsWith("EHLO", StringComparison.Ordinal) ? "250-test\r\n250 STARTTLS"
                        : line == "STARTTLS" ? startTlsReply
                        : null
                ),
            options =>
            {
                options.SocketType = SmtpSocketType.StartTls;
                options.Username = "user";
                options.Password = "secret";
            }
        );

    private static async Task<(SendResult Result, string Transcript)> SendAsync(
        Func<LoopbackConnection, Task> script,
        Action<SmtpOptions>? configure = null
    )
    {
        var server = new ScriptedSmtpServer(script);
        var options = new SmtpOptions
        {
            Host = "127.0.0.1",
            Port = server.Port,
            ReadWriteTimeout = TimeSpan.FromSeconds(30),
            SocketType = SmtpSocketType.PlainText,
        };
        configure?.Invoke(options);
        var client = new DefaultSmtpClient(options);
        try
        {
            var result = await client.SendAsync(Message()).WaitAsync(Wait);
            return (result, await server.Transcript.WaitAsync(Wait));
        }
        finally
        {
            // The server goes first: closing its connection ends a send that is still waiting.
            await server.DisposeAsync();
            client.Dispose();
        }
    }

    private static EmailMessage Message()
    {
        var message = new EmailMessage("s", "hello") { From = new MailAddress("a@example.com") };
        message.To.Add(new MailAddress("b@example.com"));
        return message;
    }

    private static int After(string[] lines, string line, int previous)
    {
        var index = Array.IndexOf(lines, line, previous + 1);
        Assert.True(index > previous, $"No line '{line}' after line {previous}:\n{string.Join('\n', lines)}");
        return index;
    }
}
