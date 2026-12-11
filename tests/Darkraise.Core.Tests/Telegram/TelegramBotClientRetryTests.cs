using System.Collections.Concurrent;
using Darkraise.Net.Http.Retry;
using Darkraise.Telegram;
using Darkraise.Tests.Net;

namespace Darkraise.Tests.Telegram;

public sealed class TelegramBotClientRetryTests
{
    [Theory]
    [InlineData("getUpdates", 503, 2)]
    [InlineData("getMe", 503, 2)]
    [InlineData("getFile", 503, 2)]
    [InlineData("sendMessage", 503, 1)]
    [InlineData("sendMessage", 429, 2)]
    public async Task Read_only_calls_are_replayed_and_sends_are_not(string method, int firstStatus, int expectedRequests)
    {
        var requestLines = new ConcurrentQueue<string>();
        var result = method switch
        {
            "getUpdates" => "[]",
            "getMe" => """{"id":1,"is_bot":true,"first_name":"b"}""",
            "getFile" => """{"file_id":"f","file_unique_id":"u"}""",
            _ => """{"message_id":1,"date":0,"chat":{"id":1,"type":"private"}}""",
        };
        await using var server = new LoopbackServer(async connection =>
        {
            var head = await connection.ReadRequestHeadAsync();
            if (head is null)
                return;

            await connection.ReadBodyAsync(head);
            requestLines.Enqueue(head.Split("\r\n")[0]);
            var response =
                requestLines.Count == 1
                    ? LoopbackServer.Response(
                        firstStatus,
                        $$"""{"ok":false,"error_code":{{firstStatus}},"description":"x"}""",
                        "Content-Type: application/json"
                    )
                    : LoopbackServer.Response(200, $$"""{"ok":true,"result":{{result}}}""", "Content-Type: application/json");
            await connection.SendAsync(response);
            connection.Close();
        });
        using var client = new TelegramBotClient(
            new TelegramBotOptions
            {
                BaseApiUrl = server.Url,
                BotToken = "t",
                Retry = new RetryOptions { MaxRetries = 1, BaseDelay = TimeSpan.FromMilliseconds(1) },
            }
        );

        Func<Task> call = method switch
        {
            "getUpdates" => () => client.GetUpdatesAsync(),
            "getMe" => () => client.GetMeAsync(),
            "getFile" => () => client.GetFileAsync("f"),
            _ => () => client.SendMessageAsync(1, "hi"),
        };

        if (method == "sendMessage" && firstStatus == 503)
        {
            var thrown = await Assert.ThrowsAsync<TelegramException>(call);
            Assert.Equal(503, thrown.ErrorCode);
        }
        else
        {
            await call();
        }

        Assert.Equal(Enumerable.Repeat($"POST /bott/{method} HTTP/1.1", expectedRequests), requestLines);
    }
}
