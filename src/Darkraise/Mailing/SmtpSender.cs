namespace Darkraise.Mailing;

public class SmtpSender(IEmailSender emailClient) : IEmailSender
{
    public Task<SendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        return emailClient.SendAsync(message, cancellationToken);
    }

    public void Dispose()
    {
        emailClient.Dispose();
        GC.SuppressFinalize(this);
    }
}
