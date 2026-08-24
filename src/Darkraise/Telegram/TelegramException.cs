namespace Darkraise.Telegram;

public sealed class TelegramException : Exception
{
    public TelegramException(int errorCode, string description)
        : base($"Telegram API error {errorCode}: {description}")
    {
        ErrorCode = errorCode;
        Description = description;
    }

    public TelegramException(int errorCode, string description, Exception innerException)
        : base($"Telegram API error {errorCode}: {description}", innerException)
    {
        ErrorCode = errorCode;
        Description = description;
    }

    public int ErrorCode { get; }
    public string Description { get; }
}
