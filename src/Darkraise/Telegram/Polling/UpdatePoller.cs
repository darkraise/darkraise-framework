using Darkraise.Telegram.Models;

namespace Darkraise.Telegram.Polling;

/// <summary>
/// Reads updates with long polling and passes each one to an <see cref="IUpdateHandler"/>. An update whose handler
/// throws is passed to <see cref="IUpdateHandler.HandleErrorAsync"/> once; the poller then moves past it and does
/// not deliver it again. This covers every exception, a cancellation included, unless the poller's own token is
/// cancelled. The offset reaches Telegram only with the next <c>getUpdates</c> call, so updates of the last batch
/// handled before the poller stops can be delivered again when a new poller starts.
/// </summary>
public sealed class UpdatePoller(ITelegramBotClient client, IUpdateHandler handler, PollingOptions? options = null)
{
    private readonly PollingOptions _options = options ?? new PollingOptions();
    private int _offset;

    /// <summary>
    /// Polls until <paramref name="cancellationToken"/> is cancelled, then returns without throwing. A failed
    /// <c>getUpdates</c> call is passed to <see cref="IUpdateHandler.HandleErrorAsync"/> and repeated after
    /// <see cref="PollingOptions.ErrorRetryDelay"/>. A failed update is reported once and skipped, as the class
    /// summary says. When the token is cancelled and the handler of the update in hand then throws, or
    /// <see cref="IUpdateHandler.HandleErrorAsync"/> throws for it, that update is not skipped. After a cancellation
    /// no further update of the batch is passed to the handler. The next call on this poller asks for those
    /// updates again.
    /// </summary>
    public async Task StartPollingAsync(CancellationToken cancellationToken = default)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            Update[] updates;
            try
            {
                updates = await client.GetUpdatesAsync(
                    offset: _offset,
                    limit: _options.Limit,
                    timeout: _options.Timeout,
                    allowedUpdates: _options.AllowedUpdates,
                    cancellationToken: cancellationToken
                );
            }
            catch (Exception ex)
            {
                if (cancellationToken.IsCancellationRequested)
                    return;

                await TryReportAsync(ex, cancellationToken);

                try
                {
                    await Task.Delay(_options.ErrorRetryDelay, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                continue;
            }

            foreach (var update in updates)
            {
                if (cancellationToken.IsCancellationRequested)
                    return;

                try
                {
                    await handler.HandleUpdateAsync(client, update, cancellationToken);
                }
                catch (Exception ex)
                {
                    // A failed update is reported once and skipped: see the class summary.
                    if (cancellationToken.IsCancellationRequested)
                        return;

                    if (!await TryReportAsync(ex, cancellationToken) && cancellationToken.IsCancellationRequested)
                        return;
                }

                _offset = update.UpdateId + 1;
            }
        }
    }

    private async Task<bool> TryReportAsync(Exception exception, CancellationToken cancellationToken)
    {
        try
        {
            await handler.HandleErrorAsync(client, exception, cancellationToken);
            return true;
        }
        catch (Exception handlerEx)
        {
            // Prevent error handler from crashing the loop
            System.Diagnostics.Debug.WriteLine($"Error handler failed: {handlerEx}");
            return false;
        }
    }
}
