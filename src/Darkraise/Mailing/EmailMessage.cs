using System.Net.Mail;

namespace Darkraise.Mailing;

public class EmailMessage(string subject, string body)
{
    public required MailAddress From { get; set; }

    public List<MailAddress> To { get; } = [];

    public List<MailAddress> Cc { get; } = [];

    public List<MailAddress> Bcc { get; } = [];

    public string Subject { get; set; } = subject;

    public string Body { get; set; } = body;

    public bool IsBodyHtml { get; set; }
}
