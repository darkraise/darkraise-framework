using Darkraise.Telegram.Models;

namespace Darkraise.Telegram.Commands;

public sealed class CommandContext(ITelegramBotClient client, Message message, string commandName, string arguments)
{
    public ITelegramBotClient Client { get; } = client;
    public Message Message { get; } = message;
    public string CommandName { get; } = commandName;
    public string Arguments { get; } = arguments;
    public Chat Chat => Message.Chat;
    public User? From => Message.From;
    public long ChatId => Message.Chat.Id;

    public Task<Message> ReplyAsync(
        string text,
        ParseMode parseMode = ParseMode.None,
        CancellationToken cancellationToken = default
    )
    {
        return Client.SendMessageAsync(ChatId, text, parseMode, cancellationToken: cancellationToken);
    }
}
