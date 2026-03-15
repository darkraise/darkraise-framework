namespace Darkraise.Mailing;

public class SmtpOptions
{
    public string? Host { get; set; }
    public int Port { get; set; }
    public bool UseSsl { get; set; }
    public SmtpSocketType SocketType { get; set; } = SmtpSocketType.Auto;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(30);
    public TimeSpan ReadWriteTimeout { get; set; } = TimeSpan.FromSeconds(60);
    public bool ValidateCertificates { get; set; } = true;
}
