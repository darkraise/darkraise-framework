using Darkraise.Telegram.Models;

namespace Darkraise.Telegram.Polling;

public interface IUpdateHandler
{
    /// <summary>
    /// Handles one update. When it throws, the poller passes the exception to <see cref="HandleErrorAsync"/> once,
    /// moves past the update and does not deliver it again. This covers every exception, a cancellation included,
    /// unless the poller's own token is cancelled: the poller then stops without reporting or skipping the update.
    /// Updates of the last batch handled before a poller stops can be delivered again when a new poller starts,
    /// because the offset reaches Telegram only with the next <c>getUpdates</c> call.
    /// </summary>
    Task HandleUpdateAsync(ITelegramBotClient client, Update update, CancellationToken cancellationToken);

    /// <summary>
    /// Receives an exception thrown by <see cref="HandleUpdateAsync"/> (once per failed update, which the poller
    /// then skips) or by a <c>getUpdates</c> call (which the poller repeats after its retry delay). An exception
    /// thrown here is swallowed; when the poller's own token is cancelled by then, the poller stops and the failed
    /// update is not skipped.
    /// </summary>
    Task HandleErrorAsync(ITelegramBotClient client, Exception exception, CancellationToken cancellationToken);
}
