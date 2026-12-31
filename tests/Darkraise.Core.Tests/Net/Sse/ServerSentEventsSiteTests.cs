using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using Darkraise.Net.Http;
using Darkraise.Net.Sse;
using Darkraise.Tests.Net.JsonRpc;

namespace Darkraise.Tests.Net.Sse;

/// <summary>Event streams of a real server, as a client reads them.</summary>
public sealed class ServerSentEventsSiteTests
{
    [Fact]
    public async Task Pieces_that_cut_a_line_and_a_character_are_whole_events()
    {
        var clock = new ManualClock();
        var stream = Encoding.UTF8.GetBytes("event: grüße\r\nid: 1\r\ndata: 世界 🌍\r\ndata: zwei\r\n\r\ndata: last\n\n");
        await using var site = new HttpSite(async call =>
        {
            Open(call, "text/event-stream; charset=utf-8");
            var reads = clock.Created;
            await SendAsync(call, ": the pieces follow\n\n");
            // One byte at a time, each only when the client has taken the one before and reads again.
            foreach (var single in stream)
            {
                reads = await NextReadAsync(clock, reads);
                await SendAsync(call, [single]);
            }
            call.Response.Close();
        });
        using var client = new RestClient(new RestClientOptions(), clock);
        await using var response = await client.OpenResponseAsync(client.Get(site.Url).Build(), TestTimeout.Token);

        var events = await ReadAllAsync(response.ReadServerSentEventsAsync(TestTimeout.Token));

        Assert.Equal(
            new[] { new ServerSentEvent("grüße", "世界 🌍\nzwei", "1"), new ServerSentEvent("message", "last", "1") },
            events.ToArray()
        );
    }

    [Fact]
    public async Task A_refusal_throws_at_the_call_and_its_text_can_be_read()
    {
        await using var site = new HttpSite(call => call.AnswerAsync(401, "no such key", "Content-Type: text/event-stream"));
        using var client = new RestClient(new RestClientOptions());
        await using var response = await client.OpenResponseAsync(client.Get(site.Url).Build(), TestTimeout.Token);

        var refusal = Assert.Throws<HttpRequestException>(() => response.ReadServerSentEventsAsync(TestTimeout.Token));

        Assert.Equal(HttpStatusCode.Unauthorized, refusal.StatusCode);
        using var text = new StreamReader(response.Content);
        Assert.Equal("no such key", await text.ReadToEndAsync(TestTimeout.Token));
    }

    [Theory]
    [InlineData("text/plain", "data: one\n\ndata: two\n\n", 2)]
    [InlineData("application/json; charset=utf-8", "data: one\n\n", 1)]
    [InlineData("application/json; charset=utf-8", "{\"error\":\"overloaded\"}", 0)]
    [InlineData("text/html", "<html>\n\n<p>Sign in</p>\n\n</html>", 0)]
    [InlineData("text/plain", "", 0)]
    public async Task Events_of_another_content_type_are_read_and_an_end_without_one_throws(
        string contentType,
        string body,
        int expected
    )
    {
        await using var site = new HttpSite(call => call.AnswerAsync(200, body, $"Content-Type: {contentType}"));
        using var client = new RestClient(new RestClientOptions());
        await using var response = await client.OpenResponseAsync(client.Get(site.Url).Build(), TestTimeout.Token);
        var events = response.ReadServerSentEventsAsync(TestTimeout.Token);

        if (expected > 0)
        {
            Assert.Equal(new[] { "one", "two" }[..expected], (await ReadAllAsync(events)).Select(item => item.Data).ToArray());
            return;
        }
        var failure = await Assert.ThrowsAsync<HttpRequestException>(() => ReadAllAsync(events));
        Assert.Equal(HttpRequestError.InvalidResponse, failure.HttpRequestError);
        Assert.Contains($"'{contentType.Split(';')[0]}'", failure.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_stream_that_breaks_off_inside_an_event_throws_and_gives_no_half_event(bool reset)
    {
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = new LoopbackServer(async connection =>
        {
            await connection.ReadRequestHeadAsync();
            await connection.SendAsync(
                "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nTransfer-Encoding: chunked\r\n\r\n"
                    + Chunk("data: one\n\n")
            );
            await first.Task.WaitAsync(TestTimeout.Token);
            await connection.SendAsync(Chunk("data: half\n"));
            if (reset)
                connection.Reset();
            else
                connection.Close();
        });
        using var client = new RestClient(new RestClientOptions());
        await using var response = await client.OpenResponseAsync(client.Get(server.Url).Build(), TestTimeout.Token);
        await using var events = response.ReadServerSentEventsAsync(TestTimeout.Token).GetAsyncEnumerator();
        Assert.True(await events.MoveNextAsync());
        Assert.Equal("one", events.Current.Data);

        first.SetResult();

        await Assert.ThrowsAnyAsync<IOException>(() => events.MoveNextAsync().AsTask());

        static string Chunk(string text) => string.Create(CultureInfo.InvariantCulture, $"{text.Length:x}\r\n{text}\r\n");
    }

    [Fact]
    public async Task A_stream_that_is_quiet_for_longer_than_the_timeout_of_the_client_is_cut()
    {
        var clock = new ManualClock();
        await using var site = new HttpSite(async call =>
        {
            Open(call, "text/event-stream");
            await SendAsync(call, "data: one\n\n");
            await Task.Delay(Timeout.Infinite, call.Stopped);
        });
        using var client = new RestClient(new RestClientOptions(), clock);
        // Without a token of the test, whose end would look like the timeout.
        await using var response = await client.OpenResponseAsync(client.Get(site.Url).Build()).Limited();
        await using var events = response.ReadServerSentEventsAsync().GetAsyncEnumerator();
        Assert.True(await events.MoveNextAsync().AsTask().Limited());

        var next = events.MoveNextAsync().AsTask();
        clock.Advance(TimeSpan.FromSeconds(29));
        Assert.False(next.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next.Limited());
    }

    [Fact]
    public async Task A_quiet_stream_ends_with_the_callers_token()
    {
        await using var site = new HttpSite(async call =>
        {
            Open(call, "text/event-stream");
            await SendAsync(call, "data: one\n\n");
            await Task.Delay(Timeout.Infinite, call.Stopped);
        });
        using var client = new RestClient(new RestClientOptions());
        using var caller = new CancellationTokenSource();
        var request = client.Get(site.Url).WithTimeout(Timeout.InfiniteTimeSpan).Build();
        await using var response = await client.OpenResponseAsync(request).Limited();
        await using var events = response.ReadServerSentEventsAsync(caller.Token).GetAsyncEnumerator();
        Assert.True(await events.MoveNextAsync().AsTask().Limited());
        var next = events.MoveNextAsync().AsTask();

        await caller.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next.Limited());
    }

    [Fact]
    public async Task A_stream_asked_for_without_a_limit_may_be_quiet_for_a_day()
    {
        var clock = new ManualClock();
        var dayIsOver = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var site = new HttpSite(async call =>
        {
            Open(call, "text/event-stream");
            await SendAsync(call, "data: one\n\n");
            await dayIsOver.Task.WaitAsync(call.Stopped);
            await SendAsync(call, "data: two\n\n");
            call.Response.Close();
        });
        using var client = new RestClient(new RestClientOptions(), clock);
        var request = client.Get(site.Url).WithTimeout(Timeout.InfiniteTimeSpan).Build();
        await using var response = await client.OpenResponseAsync(request, TestTimeout.Token);
        await using var events = response.ReadServerSentEventsAsync(TestTimeout.Token).GetAsyncEnumerator();
        Assert.True(await events.MoveNextAsync());

        var next = events.MoveNextAsync().AsTask();
        clock.Advance(TimeSpan.FromDays(1));
        dayIsOver.SetResult();

        Assert.True(await next.Limited());
        Assert.Equal("two", events.Current.Data);
        Assert.False(await events.MoveNextAsync());
    }

    [Fact]
    public async Task A_caller_that_comes_back_with_the_last_id_misses_no_event_and_stops_at_a_204()
    {
        await using var site = new HttpSite(async call =>
        {
            var last = call.Request.Headers["Last-Event-ID"];
            if (last == "3")
            {
                await call.AnswerAsync(204);
                return;
            }
            Open(call, "text/event-stream");
            // The first answer ends after an event, the second inside one.
            await SendAsync(
                call,
                last is null ? "retry: 1\n\nid: 1\ndata: a\n\nid: 2\ndata: b\n\n" : "id: 3\ndata: c\n\nid: 4\ndata: half\n"
            );
            call.Response.Close();
        });
        using var client = new RestClient(new RestClientOptions());
        var shown = new List<ServerSentEvent>();

        await FollowAsync(client, site.Url, shown.Add, TestTimeout.Token).Limited();

        Assert.Equal(new[] { "a", "b", "c" }, shown.Select(item => item.Data).ToArray());
        Assert.Equal(1, shown[0].Retry);
        Assert.Equal(new[] { null, "2", "3" }, site.Requests.Select(request => request.Headers["Last-Event-ID"]).ToArray());
    }

    // .NET sends no such header, and the exception looks like that of a server that cannot be reached.
    [Fact]
    public async Task A_last_id_that_no_header_can_hold_starts_the_stream_anew()
    {
        var calls = 0;
        await using var site = new HttpSite(async call =>
        {
            if (Interlocked.Increment(ref calls) > 1)
            {
                await call.AnswerAsync(204);
                return;
            }
            Open(call, "text/event-stream");
            await SendAsync(call, "retry: 1\nid: évé-1\ndata: a\n\n");
            call.Response.Close();
        });
        using var client = new RestClient(new RestClientOptions());
        var shown = new List<ServerSentEvent>();

        await FollowAsync(client, site.Url, shown.Add, TestTimeout.Token).Limited();

        Assert.Equal("évé-1", Assert.Single(shown).Id);
        Assert.Equal(new string?[] { null, null }, site.Requests.Select(request => request.Headers["Last-Event-ID"]).ToArray());
    }

    // The sample in the documentation of ReadServerSentEventsAsync: a change here is one there.
    private static async Task FollowAsync(
        RestClient client,
        string url,
        Action<ServerSentEvent> show,
        CancellationToken cancellationToken
    )
    {
        string? lastId = null;
        var pause = TimeSpan.FromSeconds(3);
        while (true)
        {
            try
            {
                var request = client.Get(url).WithTimeout(Timeout.InfiniteTimeSpan);
                if (!string.IsNullOrEmpty(lastId) && Ascii.IsValid(lastId)) // .NET sends no header with another character.
                    request.AddHeader("Last-Event-ID", lastId);
                await using var response = await client.OpenResponseAsync(request.Build(), cancellationToken);
                if (response.StatusCode == HttpStatusCode.NoContent)
                    return;
                await foreach (var item in response.ReadServerSentEventsAsync(cancellationToken))
                {
                    lastId = item.Id ?? lastId;
                    if (item.Retry is { } milliseconds)
                        pause = TimeSpan.FromMilliseconds(milliseconds);
                    show(item);
                }
            }
            catch (IOException) { } // The stream broke off.
            catch (HttpRequestException failure) when (failure.StatusCode is null) { } // The server cannot be reached.
            await Task.Delay(pause, cancellationToken);
        }
    }

    private static void Open(HttpSiteCall call, string contentType)
    {
        call.Response.ContentType = contentType;
        call.Response.SendChunked = true;
    }

    private static Task SendAsync(HttpSiteCall call, string text) => SendAsync(call, Encoding.UTF8.GetBytes(text));

    private static async Task SendAsync(HttpSiteCall call, byte[] piece)
    {
        await call.Response.OutputStream.WriteAsync(piece, call.Stopped);
        await call.Response.OutputStream.FlushAsync(call.Stopped);
    }

    private static async Task<List<ServerSentEvent>> ReadAllAsync(IAsyncEnumerable<ServerSentEvent> events)
    {
        var all = new List<ServerSentEvent>();
        await foreach (var item in events)
            all.Add(item);
        return all;
    }

    /// <summary>
    /// Waits for a timer after the first <paramref name="known"/> and returns how many there are then: each read of a body starts
    /// one of its own.
    /// </summary>
    private static async Task<int> NextReadAsync(ManualClock clock, int known)
    {
        var waited = Stopwatch.StartNew();
        while (clock.Created <= known)
        {
            if (waited.Elapsed > TimeSpan.FromSeconds(30))
                throw new TimeoutException("The client does not read on.");
            await Task.Yield();
        }
        return clock.Created;
    }
}
