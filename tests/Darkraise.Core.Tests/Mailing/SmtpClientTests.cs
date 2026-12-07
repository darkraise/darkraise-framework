using System.Net.Mail;
using Darkraise.Mailing;

namespace Darkraise.Tests.Mailing;

public class SmtpClientTests
{
    private static DefaultSmtpClient CreateClient(SmtpOptions? options = null) =>
        new(options ?? new SmtpOptions { Host = "smtp.example.com", Port = 587 });

    #region Socket Type Resolution

    [Fact]
    public void ResolveSocketType_Auto_Port465_ReturnsImplicitTls()
    {
        using var client = new DefaultSmtpClient(
            new SmtpOptions
            {
                Host = "smtp.example.com",
                Port = 465,
                SocketType = SmtpSocketType.Auto,
            }
        );

        Assert.Equal(SmtpSocketType.ImplicitTls, client.ResolveSocketType());
    }

    [Fact]
    public void ResolveSocketType_Auto_Port587_ReturnsStartTls()
    {
        using var client = new DefaultSmtpClient(
            new SmtpOptions
            {
                Host = "smtp.example.com",
                Port = 587,
                SocketType = SmtpSocketType.Auto,
            }
        );

        Assert.Equal(SmtpSocketType.StartTls, client.ResolveSocketType());
    }

    [Fact]
    public void ResolveSocketType_Auto_Port25_ReturnsStartTls()
    {
        using var client = new DefaultSmtpClient(
            new SmtpOptions
            {
                Host = "smtp.example.com",
                Port = 25,
                SocketType = SmtpSocketType.Auto,
            }
        );

        Assert.Equal(SmtpSocketType.StartTls, client.ResolveSocketType());
    }

    [Fact]
    public void ResolveSocketType_ExplicitOverridesAuto()
    {
        using var client = new DefaultSmtpClient(
            new SmtpOptions
            {
                Host = "smtp.example.com",
                Port = 465,
                SocketType = SmtpSocketType.PlainText,
            }
        );

        Assert.Equal(SmtpSocketType.PlainText, client.ResolveSocketType());
    }

    #endregion

    #region Backward Compatibility

    [Fact]
    public void ResolveSocketType_UseSslTrue_AutoSocketType_ReturnsImplicitTls()
    {
        using var client = new DefaultSmtpClient(
            new SmtpOptions
            {
                Host = "smtp.example.com",
                Port = 587,
                UseSsl = true,
                SocketType = SmtpSocketType.Auto,
            }
        );

        Assert.Equal(SmtpSocketType.ImplicitTls, client.ResolveSocketType());
    }

    [Fact]
    public void ResolveSocketType_UseSslFalse_AutoSocketType_ReturnsStartTls()
    {
        using var client = new DefaultSmtpClient(
            new SmtpOptions
            {
                Host = "smtp.example.com",
                Port = 587,
                UseSsl = false,
                SocketType = SmtpSocketType.Auto,
            }
        );

        Assert.Equal(SmtpSocketType.StartTls, client.ResolveSocketType());
    }

    [Fact]
    public void ResolveSocketType_ExplicitSocketType_IgnoresUseSsl()
    {
        using var client = new DefaultSmtpClient(
            new SmtpOptions
            {
                Host = "smtp.example.com",
                Port = 587,
                UseSsl = true,
                SocketType = SmtpSocketType.StartTls,
            }
        );

        Assert.Equal(SmtpSocketType.StartTls, client.ResolveSocketType());
    }

    #endregion

    #region Response Parsing

    [Fact]
    public async Task ReadResponse_SingleLine_ParsesCorrectly()
    {
        using var stream = new MemoryStream("250 OK\r\n"u8.ToArray());
        var reader = new SmtpReplyReader(stream);

        var response = await DefaultSmtpClient.ReadResponseAsync(reader, TimeSpan.Zero, CancellationToken.None);

        Assert.Equal(250, response.Code);
        Assert.Equal("250 OK", response.Text);
    }

    [Fact]
    public async Task ReadResponse_MultiLine_ParsesCorrectly()
    {
        var raw = "250-SIZE 35882577\r\n250-AUTH LOGIN PLAIN\r\n250 OK\r\n";
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(raw));
        var reader = new SmtpReplyReader(stream);

        var response = await DefaultSmtpClient.ReadResponseAsync(reader, TimeSpan.Zero, CancellationToken.None);

        Assert.Equal(250, response.Code);
        Assert.Contains("SIZE 35882577", response.Text);
        Assert.Contains("AUTH LOGIN PLAIN", response.Text);
        Assert.Contains("250 OK", response.Text);
    }

    [Fact]
    public async Task ReadResponse_ErrorCode_ParsesCorrectly()
    {
        using var stream = new MemoryStream("550 User not found\r\n"u8.ToArray());
        var reader = new SmtpReplyReader(stream);

        var response = await DefaultSmtpClient.ReadResponseAsync(reader, TimeSpan.Zero, CancellationToken.None);

        Assert.Equal(550, response.Code);
        Assert.Contains("User not found", response.Text);
    }

    [Fact]
    public async Task ReadResponse_4xxCode_ParsesCorrectly()
    {
        using var stream = new MemoryStream("421 Service not available\r\n"u8.ToArray());
        var reader = new SmtpReplyReader(stream);

        var response = await DefaultSmtpClient.ReadResponseAsync(reader, TimeSpan.Zero, CancellationToken.None);

        Assert.Equal(421, response.Code);
    }

    [Fact]
    public void CommandWriter_WritesNoByteOrderMark()
    {
        using var stream = new MemoryStream();

        using (var writer = DefaultSmtpClient.CreateCommandWriter(stream))
            writer.WriteLine("EHLO x");

        Assert.Equal("EHLO x\r\n"u8.ToArray(), stream.ToArray());
    }

    [Fact]
    public void ParseResponse_SingleLine()
    {
        var response = DefaultSmtpClient.ParseResponse("250 OK");
        Assert.Equal(250, response.Code);
    }

    [Fact]
    public void ParseResponse_MultiLine()
    {
        var response = DefaultSmtpClient.ParseResponse("250-SIZE\r\n250 OK");
        Assert.Equal(250, response.Code);
    }

    #endregion

    #region MIME Formatting

    [Fact]
    public void BuildMimeMessage_PlainText_ContainsCorrectHeaders()
    {
        using var client = CreateClient();
        var msg = new EmailMessage("Test Subject", "Hello World") { From = new MailAddress("sender@example.com") };
        msg.To.Add(new MailAddress("recipient@example.com"));

        var mime = client.BuildMimeMessage(msg);

        Assert.Contains("From: <sender@example.com>", mime);
        Assert.Contains("To: <recipient@example.com>", mime);
        Assert.Contains("Subject: Test Subject", mime);
        Assert.Contains("MIME-Version: 1.0", mime);
        Assert.Contains("Content-Type: text/plain; charset=utf-8", mime);
        Assert.Contains("Content-Transfer-Encoding: base64", mime);
        Assert.EndsWith(".\r\n", mime);
    }

    [Fact]
    public void BuildMimeMessage_Html_ContainsMultipartAlternative()
    {
        using var client = CreateClient();
        var msg = new EmailMessage("Test", "<p>Hello</p>") { From = new MailAddress("sender@example.com"), IsBodyHtml = true };
        msg.To.Add(new MailAddress("recipient@example.com"));

        var mime = client.BuildMimeMessage(msg);

        Assert.Contains("Content-Type: multipart/alternative;", mime);
        Assert.Contains("Content-Type: text/plain; charset=utf-8", mime);
        Assert.Contains("Content-Type: text/html; charset=utf-8", mime);
    }

    [Fact]
    public void BuildMimeMessage_MultipleRecipients_AllListed()
    {
        using var client = CreateClient();
        var msg = new EmailMessage("Test", "Body") { From = new MailAddress("sender@example.com") };
        msg.To.Add(new MailAddress("to1@example.com"));
        msg.To.Add(new MailAddress("to2@example.com"));
        msg.Cc.Add(new MailAddress("cc1@example.com"));

        var mime = client.BuildMimeMessage(msg);

        Assert.Contains("To: <to1@example.com>, <to2@example.com>", mime);
        Assert.Contains("Cc: <cc1@example.com>", mime);
    }

    [Fact]
    public void BuildMimeMessage_BccNotInHeaders()
    {
        using var client = CreateClient();
        var msg = new EmailMessage("Test", "Body") { From = new MailAddress("sender@example.com") };
        msg.To.Add(new MailAddress("to@example.com"));
        msg.Bcc.Add(new MailAddress("secret@example.com"));

        var mime = client.BuildMimeMessage(msg);

        Assert.DoesNotContain("secret@example.com", mime);
        Assert.DoesNotContain("Bcc:", mime);
    }

    [Fact]
    public void BuildMimeMessage_RefusesAHostWithInvalidCharacters()
    {
        var msg = new EmailMessage("Test", "Body") { From = new MailAddress("sender@example.com") };
        msg.To.Add(new MailAddress("recipient@example.com"));

        foreach (var host in new[] { "smtp.example.com\r\nX-Injected: 1", "smtp example.com", "smtp.example.com>" })
        {
            using var client = CreateClient(new SmtpOptions { Host = host, Port = 587 });

            var thrown = Assert.Throws<ArgumentException>(() => client.BuildMimeMessage(msg));

            Assert.Equal("SMTP host contains invalid characters", thrown.Message);
        }

        foreach (var host in new[] { "smtp.example.com", "127.0.0.1", "[::1]" })
        {
            using var client = CreateClient(new SmtpOptions { Host = host, Port = 587 });

            var messageId = client
                .BuildMimeMessage(msg)
                .Split("\r\n")
                .Single(line => line.StartsWith("Message-ID:", StringComparison.Ordinal));

            Assert.EndsWith($"@{host}>", messageId);
        }
    }

    [Fact]
    public void BuildMimeMessage_DisplayName_FormatsCorrectly()
    {
        using var client = CreateClient();
        var msg = new EmailMessage("Test", "Body") { From = new MailAddress("sender@example.com", "John Doe") };
        msg.To.Add(new MailAddress("recipient@example.com", "Jane Doe"));

        var mime = client.BuildMimeMessage(msg);

        Assert.Contains("From: John Doe <sender@example.com>", mime);
        Assert.Contains("To: Jane Doe <recipient@example.com>", mime);
    }

    #endregion

    #region RFC 2047 Header Encoding

    [Fact]
    public void EncodeHeaderValue_AsciiOnly_ReturnsUnchanged()
    {
        var result = DefaultSmtpClient.EncodeHeaderValue("Hello World");
        Assert.Equal("Hello World", result);
    }

    [Fact]
    public void EncodeHeaderValue_NonAscii_ReturnsBase64Encoded()
    {
        var result = DefaultSmtpClient.EncodeHeaderValue("Xin chào");

        Assert.StartsWith("=?UTF-8?B?", result);
        Assert.EndsWith("?=", result);

        var base64Part = result["=?UTF-8?B?".Length..^"?=".Length];
        var decoded = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(base64Part));
        Assert.Equal("Xin chào", decoded);
    }

    [Fact]
    public void EncodeHeaderValue_EmptyString_ReturnsEmpty()
    {
        Assert.Equal("", DefaultSmtpClient.EncodeHeaderValue(""));
    }

    [Fact]
    public void BuildMimeMessage_NonAsciiSubject_IsEncoded()
    {
        using var client = CreateClient();
        var msg = new EmailMessage("Thông báo", "Body") { From = new MailAddress("sender@example.com") };
        msg.To.Add(new MailAddress("to@example.com"));

        var mime = client.BuildMimeMessage(msg);

        Assert.Contains("Subject: =?UTF-8?B?", mime);
    }

    #endregion

    #region Dot Stuffing

    [Fact]
    public void DotStuff_LineStartingWithDot_IsEscaped()
    {
        var input = "Hello\r\n.hidden\r\nWorld";
        var result = DefaultSmtpClient.DotStuff(input);

        Assert.Contains("..hidden", result);
    }

    [Fact]
    public void DotStuff_FirstLineStartingWithDot_IsEscaped()
    {
        var input = ".start\r\nnormal";
        var result = DefaultSmtpClient.DotStuff(input);

        Assert.StartsWith("..start", result);
    }

    [Fact]
    public void DotStuff_NoDots_Unchanged()
    {
        var input = "Hello\r\nWorld";
        var result = DefaultSmtpClient.DotStuff(input);

        Assert.Equal(input, result);
    }

    [Fact]
    public void DotStuff_DotInMiddleOfLine_NotEscaped()
    {
        var input = "Hello.World\r\nTest";
        var result = DefaultSmtpClient.DotStuff(input);

        Assert.Equal(input, result);
    }

    [Fact]
    public void DotStuff_MultipleDotLines_AllEscaped()
    {
        var input = ".first\n.second\n.third";
        var result = DefaultSmtpClient.DotStuff(input);

        Assert.Contains("..first", result);
        Assert.Contains("..second", result);
        Assert.Contains("..third", result);
    }

    #endregion

    #region SmtpOptions Defaults

    [Fact]
    public void SmtpOptions_DefaultValues()
    {
        var opts = new SmtpOptions();

        Assert.Equal(SmtpSocketType.Auto, opts.SocketType);
        Assert.Equal(TimeSpan.FromSeconds(30), opts.ConnectTimeout);
        Assert.Equal(TimeSpan.FromSeconds(60), opts.ReadWriteTimeout);
        Assert.True(opts.ValidateCertificates);
    }

    #endregion

    #region Dispose

    [Fact]
    public async Task SendAsync_AfterDispose_Throws()
    {
        var client = CreateClient();
        client.Dispose();

        var msg = new EmailMessage("Test", "Body") { From = new MailAddress("sender@example.com") };
        msg.To.Add(new MailAddress("to@example.com"));

        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.SendAsync(msg, CancellationToken.None));
    }

    [Fact]
    public void Dispose_MultipleTimes_DoesNotThrow()
    {
        var client = CreateClient();
        client.Dispose();
        client.Dispose();
    }

    #endregion
}
