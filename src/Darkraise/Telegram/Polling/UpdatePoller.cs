using Darkraise.Telegram.Models;

namespace Darkraise.Telegram.Polling;

public sealed class UpdatePoller(ITelegramBotClient client, IUpdateHandler handler, PollingOptions? options = null)
{
    private readonly PollingOptions _options = options ?? new PollingOptions();
    private int _offset;

    public async Task StartPollingAsync(CancellationToken cancellationToken = default)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var updates = await client.GetUpdatesAsync(
                    offset: _offset,
                    limit: _options.Limit,
                    timeout: _options.Timeout,
                    allowedUpdates: _options.AllowedUpdates,
                    cancellationToken: cancellationToken
                );

                foreach (var update in updates)
                {
                    try
                    {
                        await handler.HandleUpdateAsync(client, update, cancellationToken);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // The offset below must advance regardless of this outcome,
                        // otherwise a throwing error handler poisons the poll loop.
                        try
                        {
                            await handler.HandleErrorAsync(client, ex, cancellationToken);
                        }
                        catch (Exception handlerEx) when (handlerEx is not OperationCanceledException)
                        {
                            System.Diagnostics.Debug.WriteLine($"Error handler failed: {handlerEx}");
                        }
                    }

                    _offset = update.UpdateId + 1;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                try
                {
                    await handler.HandleErrorAsync(client, ex, cancellationToken);
                }
                catch (Exception handlerEx)
                {
                    // Prevent error handler from crashing the loop
                    System.Diagnostics.Debug.WriteLine($"Error handler failed: {handlerEx}");
                }

                await Task.Delay(_options.ErrorRetryDelay, cancellationToken);
            }
        }
    }
}
