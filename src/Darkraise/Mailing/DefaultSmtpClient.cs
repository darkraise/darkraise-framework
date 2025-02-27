using System.Net;
using System.Net.Mail;
using System.Text;

namespace Darkraise.Mailing;

public class DefaultSmtpClient : IEmailSender
{
    private readonly SmtpClient _client;

    public DefaultSmtpClient(SmtpOptions options)
    {
        _client = new SmtpClient(options.Host, options.Port)
        {
            Credentials = new NetworkCredential(options.Username, options.Password),
            EnableSsl = options.UseSsl,
        };
    }

    public virtual Task<SendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        try
        {
            var mailMessage = new MailMessage
            {
                From = message.From,
                Subject = message.Subject,
                Body = message.Body,
                IsBodyHtml = message.IsBodyHtml,
                BodyEncoding = Encoding.UTF8,
            };
            mailMessage.ReplyToList.Add(message.From);
            foreach (var to in message.To)
            {
                mailMessage.To.Add(to);
            }
            _client.Send(mailMessage);
            return Task.FromResult(new SendResult { RawResponse = "Success" });
        }
        catch (Exception ex)
        {
            return Task.FromResult(new SendResult { RawResponse = ex.Message });
        }
    }

    public void Dispose()
    {
        _client.Dispose();
        GC.SuppressFinalize(this);
    }
}
