using System.Net.Mail;

namespace Darkraise.Mailing;

public class EmailMessage(string subject, string body)
{
    public MailAddress From { get; set; } = new("admin@quangtc.dev", "Darkraise");

    public List<MailAddress> To { get; } = [];

    public string Subject { get; set; } = subject;

    public string Body { get; set; } = body;

    public bool IsBodyHtml { get; set; }
}
