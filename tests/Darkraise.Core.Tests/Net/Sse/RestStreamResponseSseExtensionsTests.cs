using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Darkraise.Net.Http;
using Darkraise.Net.Sse;
using Darkraise.Tests.Net.JsonRpc;

namespace Darkraise.Tests.Net.Sse;

public sealed class RestStreamResponseSseExtensionsTests
{
    [Theory]
    [InlineData(199)]
    [InlineData(300)]
    [InlineData(401)]
    [InlineData(503)]
    public async Task ReadServerSentEventsAsync_RefusesAStatusThatIsNoSuccessWhenItIsCalled(int status)
    {
        using var body = new CountingStream("data: x\n\n");
        await using var response = Response(status, "text/event-stream", body);

        // The call itself throws: nobody has begun to read the events.
        var refusal = Assert.Throws<HttpRequestException>(() => response.ReadServerSentEventsAsync(TestTimeout.Token));

        Assert.Equal((HttpStatusCode)status, refusal.StatusCode);
        Assert.Equal(0, body.Reads);
    }

    [Theory]
    [InlineData("application/json")]
    [InlineData("text/html; charset=utf-8")]
    [InlineData("text/event-stream-not")]
    public async Task ReadServerSentEventsAsync_RefusesAnotherContentTypeAndLeavesTheBody(string contentType)
    {
        using var body = new CountingStream("data: x\n\n");
        await using var response = Response(200, contentType, body);

        var refusal = Assert.Throws<HttpRequestException>(() => response.ReadServerSentEventsAsync(1024, TestTimeout.Token));

        Assert.Equal(HttpRequestError.InvalidResponse, refusal.HttpRequestError);
        Assert.Equal(0, body.Reads);
        // The response is still the caller's, and the reader below the check reads whatever is there.
        Assert.Equal("x", Assert.Single(await ReadAllAsync(SseReader.ReadAsync(response.Content, TestTimeout.Token))).Data);
    }

    [Theory]
    [InlineData(200, "text/event-stream")]
    [InlineData(299, "text/event-stream; charset=utf-8")]
    [InlineData(200, "Text/Event-Stream")]
    [InlineData(200, null)]
    public async Task ReadServerSentEventsAsync_ReadsAnEventStreamAndABodyWithoutAType(int status, string? contentType)
    {
        using var body = new CountingStream("data: x\n\n");
        await using var response = Response(status, contentType, body);

        Assert.Equal("x", Assert.Single(await ReadAllAsync(response.ReadServerSentEventsAsync(TestTimeout.Token))).Data);
    }

    [Fact]
    public async Task ReadServerSentEventsAsync_ChecksItsArgumentsBeforeTheResponse()
    {
        using var body = new CountingStream("");
        await using var response = Response(401, "text/event-stream", body);

        Assert.Throws<ArgumentNullException>(() => ((RestStreamResponse)null!).ReadServerSentEventsAsync());
        Assert.Throws<ArgumentOutOfRangeException>(() => response.ReadServerSentEventsAsync(0));
    }

    private static RestStreamResponse Response(int status, string? contentType, Stream body)
    {
        var message = new HttpResponseMessage((HttpStatusCode)status) { Content = new StreamContent(body) };
        if (contentType is not null)
            message.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        return new RestStreamResponse(message, body);
    }

    private static async Task<List<ServerSentEvent>> ReadAllAsync(IAsyncEnumerable<ServerSentEvent> events)
    {
        var all = new List<ServerSentEvent>();
        await foreach (var item in events)
            all.Add(item);
        return all;
    }

    private sealed class CountingStream(string text) : MemoryStream(Encoding.UTF8.GetBytes(text))
    {
        public int Reads { get; private set; }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Reads++;
            return base.ReadAsync(buffer, cancellationToken);
        }
    }
}
