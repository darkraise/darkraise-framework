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

    [Fact]
    public async Task ReadServerSentEventsAsync_NamesAnotherContentTypeAndNothingOfTheBody()
    {
        using var body = new CountingStream("{\"token\":\"s3cret\"}\n\n");
        await using var response = Response(200, "application/problem+json; note=private", body);
        var events = response.ReadServerSentEventsAsync(1024, TestTimeout.Token);

        var failure = await Assert.ThrowsAsync<HttpRequestException>(() => ReadAllAsync(events));

        Assert.Equal(HttpRequestError.InvalidResponse, failure.HttpRequestError);
        Assert.Equal(HttpStatusCode.OK, failure.StatusCode);
        Assert.Contains("'application/problem+json'", failure.Message);
        Assert.DoesNotContain("s3cret", failure.ToString());
        Assert.DoesNotContain("token", failure.ToString());
    }

    // .NET reads none of these types, so its ContentType is null as if the server had named none.
    [Theory]
    [InlineData("text/html;", "'text/html'")]
    [InlineData("html", "'html'")]
    [InlineData("json; charset=utf-8", "'json'")]
    [InlineData("text/event-stream;", null)]
    public async Task ReadServerSentEventsAsync_LooksAtATypeThatDotnetCannotRead(string contentType, string? named)
    {
        using var body = new CountingStream("{\"error\":\"overloaded\"}");
        var message = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) };
        message.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);
        await using var response = new RestStreamResponse(message, body);
        Assert.Null(response.ContentType);
        var events = response.ReadServerSentEventsAsync(TestTimeout.Token);

        if (named is null)
        {
            Assert.Empty(await ReadAllAsync(events));
            return;
        }
        var failure = await Assert.ThrowsAsync<HttpRequestException>(() => ReadAllAsync(events));
        Assert.Contains(named, failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(200, "text/event-stream")]
    [InlineData(200, null)]
    [InlineData(204, null)]
    [InlineData(204, "text/html")]
    public async Task ReadServerSentEventsAsync_EndsInSilenceWithoutAnEvent(int status, string? contentType)
    {
        using var body = new CountingStream("");
        await using var response = Response(status, contentType, body);

        Assert.Empty(await ReadAllAsync(response.ReadServerSentEventsAsync(TestTimeout.Token)));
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
