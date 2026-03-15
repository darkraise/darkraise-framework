using System.Net;
using System.Net.Mail;
using Darkraise.AutomationApp.Options;
using Darkraise.Mailing;

namespace Darkraise.AutomationApp.Notifications;

public class EmailScriptNotifier(IEmailClient emailClient, AutomationOptions options) : IScriptNotifier
{
    public async Task NotifyAsync(
        ScriptNotificationContext context,
        CancellationToken cancellationToken = default
    )
    {
        var emailAddress = options.NotificationEmailAddress;
        if (string.IsNullOrEmpty(emailAddress))
            return;

        var scriptName = WebUtility.HtmlEncode(context.ScriptName);
        var stopReason = WebUtility.HtmlEncode(context.StopReason.ToString());
        var details = WebUtility.HtmlEncode(context.Details ?? "No additional details provided.");

        var subject = $"Script [{context.ScriptName}] stopped at {context.Timestamp}";
        var body =
            $"<strong>Script:</strong> {scriptName}<br>"
            + $"<strong>Reason:</strong> {stopReason}<br>"
            + $"<strong>Time:</strong> {context.Timestamp:dd-MM-yyyy HH:mm:ss}<br>"
            + $"<strong>Details:</strong> {details}";

        var message = new EmailMessage(subject, body)
        {
            From = new MailAddress(emailAddress),
            IsBodyHtml = true
        };
        message.To.Add(new MailAddress(emailAddress));

        await emailClient.SendAsync(message, cancellationToken);
    }
}
