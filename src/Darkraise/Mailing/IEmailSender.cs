namespace Darkraise.Mailing;

public interface IEmailSender : IDisposable
{
    Task<SendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken);
}
