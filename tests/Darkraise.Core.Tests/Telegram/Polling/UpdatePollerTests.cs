using Darkraise.Telegram;
using Darkraise.Telegram.Keyboards;
using Darkraise.Telegram.Models;
using Darkraise.Telegram.Polling;

namespace Darkraise.Tests.Telegram.Polling;

public sealed class UpdatePollerTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(3);

    [Fact]
    public async Task A_failed_update_is_reported_once_and_skipped()
    {
        var failure = new InvalidOperationException("update 2");
        var client = new FakeClient(Batch());
        var handler = new RecordingHandler
        {
            OnUpdate = (update, _) => update.UpdateId == 2 ? throw failure : Task.CompletedTask,
        };

        await PollUntilCallAsync(client, handler, 2);

        Assert.Same(failure, Assert.Single(handler.Errors));
        Assert.Equal([1, 2, 3], handler.Handled);
        Assert.Equal(4, client.Offsets[1]);
    }

    [Theory]
    [InlineData("the-handler-throws-a-cancellation")]
    [InlineData("the-error-handler-throws-a-cancellation")]
    public async Task A_cancellation_thrown_by_a_handler_is_a_failure_like_any_other(string row)
    {
        Exception failure =
            row == "the-handler-throws-a-cancellation" ? new OperationCanceledException() : new InvalidOperationException();
        var client = new FakeClient(Batch());
        var handler = new RecordingHandler
        {
            OnUpdate = (update, _) => update.UpdateId == 2 ? throw failure : Task.CompletedTask,
        };
        if (row == "the-error-handler-throws-a-cancellation")
            handler.OnError = (_, _) => throw new OperationCanceledException();

        await PollUntilCallAsync(client, handler, 2);

        Assert.Same(failure, Assert.Single(handler.Errors));
        Assert.Equal([1, 2, 3], handler.Handled);
        Assert.Equal(4, client.Offsets[1]);
        Assert.Equal(client.Offsets.Count, client.Offsets.Distinct().Count());
    }

    [Fact]
    public async Task Polling_goes_on_after_a_failed_getUpdates_call()
    {
        var failure = new InvalidOperationException("getUpdates");
        var client = new FakeClient(_ => throw failure, Batch());
        var handler = new RecordingHandler();

        await PollUntilCallAsync(client, handler, 3);

        Assert.Same(failure, Assert.Single(handler.Errors));
        Assert.Equal([1, 2, 3], handler.Handled);
        Assert.Equal(0, client.Offsets[1]);
        Assert.Equal(4, client.Offsets[2]);
    }

    [Fact]
    public async Task A_cancelled_poller_hands_the_rest_of_the_batch_to_no_handler()
    {
        var client = new FakeClient(Batch());
        using var stop = new CancellationTokenSource();
        var handler = new RecordingHandler
        {
            OnUpdate = (update, _) => update.UpdateId == 1 ? stop.CancelAsync() : Task.CompletedTask,
        };
        var poller = new UpdatePoller(client, handler, Options());

        await poller.StartPollingAsync(stop.Token).WaitAsync(Guard);

        Assert.Equal([1], handler.Handled);
        Assert.Empty(handler.Errors);

        using var secondStop = new CancellationTokenSource();
        var again = poller.StartPollingAsync(secondStop.Token);
        await client.Call(2).WaitAsync(Guard);
        await secondStop.CancelAsync();
        await again.WaitAsync(Guard);

        Assert.Equal(2, client.Offsets[1]);
    }

    [Theory]
    [InlineData("while-getting-updates")]
    [InlineData("while-handling-an-update")]
    [InlineData("during-the-retry-delay")]
    public async Task StartPollingAsync_returns_when_its_token_is_cancelled(string row)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = row switch
        {
            "while-getting-updates" => new FakeClient(),
            "while-handling-an-update" => new FakeClient(Batch()),
            _ => new FakeClient(_ => throw new InvalidOperationException()),
        };
        var handler = new RecordingHandler
        {
            OnUpdate = async (update, token) =>
            {
                if (update.UpdateId != 2)
                    return;

                reached.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
            },
            OnError = (_, _) =>
            {
                reached.TrySetResult();
                return Task.CompletedTask;
            },
        };
        var options = new PollingOptions
        {
            ErrorRetryDelay = row == "during-the-retry-delay" ? TimeSpan.FromSeconds(30) : TimeSpan.FromMilliseconds(1),
        };
        var poller = new UpdatePoller(client, handler, options);
        using var stop = new CancellationTokenSource();

        var polling = poller.StartPollingAsync(stop.Token);
        await (row == "while-getting-updates" ? client.Call(1) : reached.Task).WaitAsync(Guard);
        await stop.CancelAsync();

        await polling.WaitAsync(Guard);
    }

    [Theory]
    [InlineData("the-handler-waits-on-its-token")]
    [InlineData("the-handler-cancels-the-poller-and-throws")]
    public async Task A_cancelled_poller_reports_nothing_and_skips_nothing(string row)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FakeClient(Batch());
        using var stop = new CancellationTokenSource();
        var handler = new RecordingHandler
        {
            OnUpdate = async (update, token) =>
            {
                if (update.UpdateId != 2)
                    return;

                if (row == "the-handler-cancels-the-poller-and-throws")
                {
                    await stop.CancelAsync();
                    throw new InvalidOperationException();
                }

                reached.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
            },
        };
        var poller = new UpdatePoller(client, handler, Options());

        var polling = poller.StartPollingAsync(stop.Token);
        if (row == "the-handler-waits-on-its-token")
        {
            await reached.Task.WaitAsync(Guard);
            await stop.CancelAsync();
        }

        await polling.WaitAsync(Guard);
        Assert.Empty(handler.Errors);

        using var secondStop = new CancellationTokenSource();
        var again = poller.StartPollingAsync(secondStop.Token);
        await client.Call(2).WaitAsync(Guard);
        await secondStop.CancelAsync();
        await again.WaitAsync(Guard);

        Assert.Equal(2, client.Offsets[1]);
        Assert.Empty(handler.Errors);
    }

    private static async Task PollUntilCallAsync(FakeClient client, RecordingHandler handler, int call)
    {
        var poller = new UpdatePoller(client, handler, Options());
        using var stop = new CancellationTokenSource();

        var polling = poller.StartPollingAsync(stop.Token);
        await client.Call(call).WaitAsync(Guard);
        await stop.CancelAsync();
        await polling.WaitAsync(Guard);
    }

    private static PollingOptions Options() => new() { ErrorRetryDelay = TimeSpan.FromMilliseconds(1) };

    private static Func<CancellationToken, Task<Update[]>> Batch() =>
        _ => Task.FromResult<Update[]>([new Update { UpdateId = 1 }, new Update { UpdateId = 2 }, new Update { UpdateId = 3 }]);

    private sealed class RecordingHandler : IUpdateHandler
    {
        private readonly List<int> _handled = [];
        private readonly List<Exception> _errors = [];

        public Func<Update, CancellationToken, Task>? OnUpdate { get; set; }

        public Func<Exception, CancellationToken, Task>? OnError { get; set; }

        public IReadOnlyList<int> Handled
        {
            get
            {
                lock (_handled)
                    return [.. _handled];
            }
        }

        public IReadOnlyList<Exception> Errors
        {
            get
            {
                lock (_errors)
                    return [.. _errors];
            }
        }

        public Task HandleUpdateAsync(ITelegramBotClient client, Update update, CancellationToken cancellationToken)
        {
            lock (_handled)
                _handled.Add(update.UpdateId);

            return OnUpdate?.Invoke(update, cancellationToken) ?? Task.CompletedTask;
        }

        public Task HandleErrorAsync(ITelegramBotClient client, Exception exception, CancellationToken cancellationToken)
        {
            lock (_errors)
                _errors.Add(exception);

            return OnError?.Invoke(exception, cancellationToken) ?? Task.CompletedTask;
        }
    }

    private sealed class FakeClient(params Func<CancellationToken, Task<Update[]>>[] steps) : ITelegramBotClient
    {
        private readonly object _gate = new();
        private readonly Queue<Func<CancellationToken, Task<Update[]>>> _steps = new(steps);
        private readonly List<int?> _offsets = [];
        private readonly Dictionary<int, TaskCompletionSource> _calls = [];

        public IReadOnlyList<int?> Offsets
        {
            get
            {
                lock (_gate)
                    return [.. _offsets];
            }
        }

        public Task Call(int number)
        {
            lock (_gate)
                return Signal(number).Task;
        }

        public async Task<Update[]> GetUpdatesAsync(
            int? offset = null,
            int? limit = null,
            int? timeout = null,
            string[]? allowedUpdates = null,
            CancellationToken cancellationToken = default
        )
        {
            Func<CancellationToken, Task<Update[]>>? step;
            lock (_gate)
            {
                _offsets.Add(offset);
                Signal(_offsets.Count).TrySetResult();
                _steps.TryDequeue(out step);
            }

            if (step is not null)
                return await step(cancellationToken);

            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        }

        public Task<User> GetMeAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<Message> SendMessageAsync(
            long chatId,
            string text,
            ParseMode parseMode = ParseMode.None,
            bool? disableNotification = null,
            int? replyToMessageId = null,
            IReplyMarkup? replyMarkup = null,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<Message> EditMessageTextAsync(
            long chatId,
            int messageId,
            string text,
            ParseMode parseMode = ParseMode.None,
            IReplyMarkup? replyMarkup = null,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<bool> DeleteMessageAsync(long chatId, int messageId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Message> SendPhotoAsync(
            long chatId,
            InputFile photo,
            string? caption = null,
            ParseMode parseMode = ParseMode.None,
            bool? disableNotification = null,
            int? replyToMessageId = null,
            IReplyMarkup? replyMarkup = null,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<Message> SendDocumentAsync(
            long chatId,
            InputFile document,
            string? caption = null,
            ParseMode parseMode = ParseMode.None,
            bool? disableNotification = null,
            int? replyToMessageId = null,
            IReplyMarkup? replyMarkup = null,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<Message> SendAudioAsync(
            long chatId,
            InputFile audio,
            string? caption = null,
            ParseMode parseMode = ParseMode.None,
            int? duration = null,
            string? performer = null,
            string? title = null,
            bool? disableNotification = null,
            int? replyToMessageId = null,
            IReplyMarkup? replyMarkup = null,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<Message> SendVideoAsync(
            long chatId,
            InputFile video,
            string? caption = null,
            ParseMode parseMode = ParseMode.None,
            int? duration = null,
            int? width = null,
            int? height = null,
            bool? disableNotification = null,
            int? replyToMessageId = null,
            IReplyMarkup? replyMarkup = null,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<Message> SendVoiceAsync(
            long chatId,
            InputFile voice,
            string? caption = null,
            ParseMode parseMode = ParseMode.None,
            int? duration = null,
            bool? disableNotification = null,
            int? replyToMessageId = null,
            IReplyMarkup? replyMarkup = null,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<Chat> GetChatAsync(long chatId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ChatMember> GetChatMemberAsync(long chatId, long userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> GetChatMemberCountAsync(long chatId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> AnswerCallbackQueryAsync(
            string callbackQueryId,
            string? text = null,
            bool? showAlert = null,
            string? url = null,
            int? cacheTime = null,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<TelegramFile> GetFileAsync(string fileId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Stream> DownloadFileAsync(string filePath, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public void Dispose() { }

        private TaskCompletionSource Signal(int number)
        {
            if (!_calls.TryGetValue(number, out var signal))
                _calls[number] = signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            return signal;
        }
    }
}
