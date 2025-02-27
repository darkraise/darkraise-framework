using System.Net;
using MailKit.Net.Smtp;
using MimeKit;
using MimeKit.Text;

namespace Darkraise.Mailing;

public class MailKitSmtpClient(SmtpOptions options) : IEmailSender
{
    private readonly SmtpClient _client = new();

    public void Dispose()
    {
        _client.Disconnect(true);
        _client.Dispose();
        GC.SuppressFinalize(this);
    }

    public async Task<SendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (_client == null)
        {
            throw new InvalidOperationException("SmtpClient is not set.");
        }
        var mailMessage = new MimeMessage();
        mailMessage.From.Add(message.From.ToMailboxAddress());
        //mailMessage.From.Add(Sender.ToMailboxAddress());
        mailMessage.To.AddRange(message.To.Select(x => x.ToMailboxAddress()));
        mailMessage.Subject = message.Subject;
        mailMessage.Body = new TextPart(message.IsBodyHtml ? TextFormat.Html : TextFormat.Plain) { Text = message.Body };
        if (!_client.IsConnected)
        {
            await _client.ConnectAsync(options.Host, options.Port, options.SecureSocketOptions, cancellationToken);
        }

        if (!string.IsNullOrWhiteSpace(options.Username) && !_client.IsAuthenticated)
        {
            await _client.AuthenticateAsync(options.Username, options.Password, cancellationToken);
        }

        var result = await _client.SendAsync(mailMessage, cancellationToken);
        if (_client.IsConnected)
        {
            await _client.DisconnectAsync(true, cancellationToken);
        }

        return new SendResult { RawResponse = result };
    }
}
