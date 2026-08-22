namespace Darkraise.Mailing;

public interface IEmailClient : IDisposable
{
    Task<SendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}
