using Darkraise.Telegram.Models;

namespace Darkraise.Telegram.Polling;

public interface IUpdateHandler
{
    Task HandleUpdateAsync(ITelegramBotClient client, Update update, CancellationToken cancellationToken);
    Task HandleErrorAsync(ITelegramBotClient client, Exception exception, CancellationToken cancellationToken);
}
