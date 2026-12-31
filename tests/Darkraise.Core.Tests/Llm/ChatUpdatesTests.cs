using System.Runtime.CompilerServices;
using Darkraise.Llm;

namespace Darkraise.Tests.Llm;

public sealed class ChatUpdatesTests
{
    private static readonly ChatRequest Request = new() { Messages = [ChatMessage.User("Tell a story.")] };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ReadResponse_GivesTheResponseThatEndsTheStream()
    {
        var response = new ChatResponse { Message = ChatMessage.Assistant("Once upon a time") };
        using var client = new ScriptedChatClient().Answer(response).Answer(response);

        var updates = await client.StreamAsync(Request, Token).ToListAsync(Token);
        var whole = await client.CompleteAsync(Request, Token);

        Assert.Equal(response.Text, string.Concat(updates.Select(update => update.Text)));
        Assert.Same(response, updates[^1].Response);
        Assert.All(updates.SkipLast(1), update => Assert.Null(update.Response));
        Assert.Same(response, whole);
    }

    [Fact]
    public async Task ReadResponse_GivesAFailureAsWell()
    {
        using var client = new ScriptedChatClient().Fail(LlmErrorKind.Overloaded, "Overloaded");

        var response = await client.CompleteAsync(Request, Token);

        Assert.False(response.IsSuccessful);
        Assert.Equal(LlmErrorKind.Overloaded, response.Error.Kind);
    }

    [Fact]
    public async Task ReadResponse_ReadsTheStreamToItsEnd()
    {
        var ended = false;

        await ChatUpdates.ReadResponseAsync(StreamAsync(), Token);

        Assert.True(ended);

        async IAsyncEnumerable<ChatUpdate> StreamAsync()
        {
            yield return new ChatUpdate { Response = new ChatResponse { Message = ChatMessage.Assistant("Hello") } };
            await Task.CompletedTask;
            ended = true;
        }
    }

    [Fact]
    public async Task ReadResponse_HandsTheCancellationToTheStream()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var reading = ChatUpdates.ReadResponseAsync(WaitAsync(), source.Token);
        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);

        static async IAsyncEnumerable<ChatUpdate> WaitAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken = default
        )
        {
            yield return new ChatUpdate { Text = "Once" };
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }

    [Fact]
    public async Task ReadResponse_ThrowsWhenAClientBreaksTheRule()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ChatUpdates.ReadResponseAsync(new[] { new ChatUpdate { Text = "Once" } }.ToAsyncEnumerable(), Token)
        );
    }
}
