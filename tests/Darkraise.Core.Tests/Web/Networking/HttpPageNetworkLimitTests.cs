using System.Net;
using Darkraise.Tests.Net;
using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Networking;

// Time limits, cancellation and disposal.
[Trait("Category", "Webview")]
public sealed class HttpPageNetworkLimitTests
{
    private const string Address = "http://wiki.example/";

    private readonly ManualClock _clock = new();
    private readonly TaskCompletionSource _asked = new();

    [Fact]
    public async Task A_server_that_takes_no_connection_fails_after_the_connect_limit()
    {
        await using var sites = new PageSites { Time = _clock };
        IPAddress silent = IPAddress.Parse("198.51.100.1");
        sites.Names["wiki.example"] = [silent];
        sites.Silent.Add(silent);

        Task<NetworkResponse> asked = sites.GetAsync(Address);
        while (sites.Dialed.IsEmpty)
            await Task.Delay(1);
        _clock.Advance(TimeSpan.FromSeconds(14));
        Assert.False(asked.IsCompleted);
        _clock.Advance(TimeSpan.FromSeconds(1));
        using NetworkResponse answer = await asked;

        Assert.Equal((NetworkFailure.TimedOut, "wiki.example took too long to answer."), (answer.Failure, answer.Reason));
    }

    [Fact]
    public async Task A_server_that_does_not_answer_fails_after_the_answer_limit()
    {
        await using var sites = Hanging("");

        Task<NetworkResponse> asked = sites.GetAsync(Address);
        await _asked.Task;
        _clock.Advance(TimeSpan.FromSeconds(29));
        Assert.False(asked.IsCompleted);
        _clock.Advance(TimeSpan.FromSeconds(1));
        using NetworkResponse answer = await asked;

        Assert.Equal(NetworkFailure.TimedOut, answer.Failure);
    }

    [Fact]
    public async Task A_script_may_wait_longer_for_news()
    {
        var news = new TaskCompletionSource();
        await using var sites = new PageSites { Time = _clock };
        sites.Serve(
            "wiki.example",
            async connection =>
            {
                await connection.ReadRequestHeadAsync();
                _asked.SetResult();
                await news.Task;
                await connection.SendAsync(PageSites.Reply(200));
            }
        );

        Task<NetworkResponse> asked = sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = Address,
                Destination = NetworkDestination.Fetch,
                Initiator = PageSites.Page(Address),
            }
        );
        await _asked.Task;
        _clock.Advance(TimeSpan.FromSeconds(299));
        news.SetResult();
        using NetworkResponse answer = await asked;

        Assert.Equal((NetworkFailure.None, 200), (answer.Failure, answer.Status));
    }

    [Fact]
    public async Task A_name_that_is_not_found_in_time_says_so()
    {
        // On the clock of the transport, which has a limit of its own.
        await using var sites = new PageSites();
        sites.Options.ConnectTimeout = TimeSpan.FromMilliseconds(100);
        sites.Unanswered.Add("wiki.example");

        using NetworkResponse answer = await sites.GetAsync(Address);

        Assert.Equal((NetworkFailure.TimedOut, "wiki.example took too long to answer."), (answer.Failure, answer.Reason));
    }

    [Fact]
    public void A_limit_of_the_transport_is_a_time_limit()
    {
        var late = new HttpRequestException(HttpRequestError.ConnectionError, "Late.", new TimeoutException());

        Assert.Equal(NetworkFailure.TimedOut, PageFault.Of(late, "wiki.example").Failure);
    }

    [Fact]
    public async Task A_secure_connection_that_is_never_made_fails_after_the_connect_limit()
    {
        await using var sites = new PageSites();
        sites.Options.ConnectTimeout = TimeSpan.FromMilliseconds(100);
        sites.Serve("wiki.example", connection => connection.ReadRequestHeadAsync());

        using NetworkResponse answer = await sites.GetAsync("https://wiki.example/");

        Assert.Equal(NetworkFailure.TimedOut, answer.Failure);
    }

    [Theory]
    [InlineData(NetworkDestination.Image, NetworkFailure.TimedOut)]
    [InlineData(NetworkDestination.Document, NetworkFailure.None)]
    public async Task A_part_of_a_page_that_trickles_ends(NetworkDestination destination, NetworkFailure failure)
    {
        await using var sites = Hanging("HTTP/1.1 200 OK\r\nContent-Length: 9\r\n\r\nabc");
        using NetworkResponse answer = await sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = Address,
                Destination = destination,
                Initiator = PageSites.Page(Address),
            }
        );
        Assert.Equal(1, await answer.Body.ReadAsync(new byte[1]));
        _clock.Advance(TimeSpan.FromMinutes(15));

        NetworkFailure ended = NetworkFailure.None;
        try
        {
            Assert.Equal(1, await answer.Body.ReadAsync(new byte[1]));
        }
        catch (NetworkBodyException e)
        {
            ended = e.Failure;
        }

        Assert.Equal(failure, ended);
    }

    [Theory]
    [InlineData(NetworkDestination.Document, "text/html", NetworkFailure.TimedOut)]
    [InlineData(NetworkDestination.Document, "application/zip", NetworkFailure.None)]
    [InlineData(NetworkDestination.Document, null, NetworkFailure.None)]
    [InlineData(NetworkDestination.Frame, "application/zip", NetworkFailure.None)]
    public async Task A_page_that_trickles_ends_and_a_file_to_save_does_not(
        NetworkDestination destination,
        string? type,
        NetworkFailure failure
    )
    {
        // What tells that an answer without a type is a file to save.
        string start = new('\0', 1445);
        var isLate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var sites = new PageSites { Time = _clock };
        sites.Serve(
            "wiki.example",
            async connection =>
            {
                await connection.ReadRequestHeadAsync();
                string named = type is null ? "" : $"Content-Type: {type}\r\n";
                await connection.SendAsync($"HTTP/1.1 200 OK\r\n{named}Content-Length: 1446\r\n\r\n{start}");
                await isLate.Task;
                await connection.SendAsync("z");
                await connection.ReadRequestHeadAsync();
            }
        );
        NetworkResponse answer = await sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = Address,
                Destination = destination,
                Initiator = PageSites.Page(Address),
            }
        );

        WebDocument document = await WebDocumentReader.ReceiveAsync(answer, 10_000, Late, null, default);
        NetworkFailure ended = document.Result.NetworkFailure;
        if (document.Result.Download is { } file)
            using (file)
            {
                await file.Body.ReadExactlyAsync(new byte[1445]);
                Late(1445);
                ended = (await file.ReadAsync(10_000)).Failure;
            }

        Assert.Equal(failure, ended);

        void Late(long received)
        {
            if (received < 1445 || isLate.Task.IsCompleted)
                return;
            _clock.Advance(TimeSpan.FromMinutes(15));
            isLate.SetResult();
        }
    }

    [Fact]
    public async Task A_body_that_stops_arriving_fails_after_the_idle_limit()
    {
        await using var sites = Hanging("HTTP/1.1 200 OK\r\nContent-Length: 9\r\n\r\nabc");
        using NetworkResponse answer = await sites.GetAsync(Address);
        Assert.Equal(3, await answer.Body.ReadAtLeastAsync(new byte[3], 3));
        // Whoever reads slowly has not waited for the server.
        _clock.Advance(TimeSpan.FromHours(1));

        Task<NetworkContent> read = answer.ReadAsync(100);
        await _clock.AdvanceWhenArmedAsync(TimeSpan.FromSeconds(29));
        Assert.False(read.IsCompleted);
        _clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(
            (NetworkFailure.TimedOut, "wiki.example took too long to answer."),
            ((await read).Failure, (await read).Reason)
        );
    }

    [Fact]
    public async Task A_request_is_cancelled_before_its_answer()
    {
        await using var sites = Hanging("");
        using var cancel = new CancellationTokenSource();

        Task<NetworkResponse> asked = sites.GetAsync(Address, token: cancel.Token);
        await _asked.Task;
        await cancel.CancelAsync();

        Assert.Equal(cancel.Token, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asked)).CancellationToken);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_body_is_cancelled_by_its_reader_and_by_the_token_of_the_request(bool isReader)
    {
        await using var sites = Hanging("HTTP/1.1 200 OK\r\nContent-Length: 9\r\n\r\nabc");
        using var cancel = new CancellationTokenSource();
        using NetworkResponse answer = await sites.GetAsync(Address, token: isReader ? default : cancel.Token);

        Task<NetworkContent> read = answer.ReadAsync(100, cancellationToken: isReader ? cancel.Token : default);
        await WaitUntilArmedAsync();
        await cancel.CancelAsync();

        Assert.Equal(cancel.Token, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read)).CancellationToken);
    }

    [Fact]
    public async Task Disposing_an_answer_ends_the_read_of_its_body()
    {
        await using var sites = Hanging("HTTP/1.1 200 OK\r\nContent-Length: 9\r\n\r\nabc");
        NetworkResponse answer = await sites.GetAsync(Address);

        Task<NetworkContent> read = answer.ReadAsync(100);
        await WaitUntilArmedAsync();
        answer.Dispose();
        answer.Dispose();

        Assert.Equal(NetworkFailure.ConnectionLost, (await read).Failure);
        Assert.Equal(NetworkFailure.ConnectionLost, (await answer.ReadAsync(100)).Failure);
    }

    [Fact]
    public async Task Disposing_the_network_cancels_its_requests()
    {
        await using var sites = Hanging("");

        Task<NetworkResponse> asked = sites.GetAsync(Address);
        await _asked.Task;
        sites.Network.Dispose();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asked);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sites.GetAsync(Address));
    }

    [Fact]
    public async Task A_server_gets_no_more_connections_than_the_limit()
    {
        var release = new TaskCompletionSource();
        await using var sites = new PageSites();
        sites.Options.MaxConnectionsPerServer = 2;
        LoopbackServer server = sites.Serve(
            "wiki.example",
            async connection =>
            {
                while (await connection.ReadRequestHeadAsync() is not null)
                {
                    await release.Task;
                    await connection.SendAsync(PageSites.Reply(200));
                }
            }
        );

        Task<NetworkResponse>[] asked = [.. Enumerable.Range(0, 5).Select(_ => sites.GetAsync(Address))];
        while (server.RequestHeads < 2)
            await Task.Delay(1);
        release.SetResult();
        foreach (Task<NetworkResponse> one in asked)
        {
            using NetworkResponse answer = await one;
            Assert.True((await answer.ReadAsync(100)).IsRead);
        }

        Assert.Equal(2, server.Connections);
    }

    [Fact]
    public void A_setting_that_is_not_usable_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new HttpPageNetwork(new() { IdleTimeout = TimeSpan.Zero }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HttpPageNetwork(new() { MaxConnectionsPerServer = 0 }));
        Assert.Throws<ArgumentException>(() => new HttpPageNetwork(new() { UserAgent = "a\r\nX: y" }));
        Assert.Throws<ArgumentException>(() => new HttpPageNetwork(new() { Languages = ["en;q=1"] }));
    }

    private async Task WaitUntilArmedAsync()
    {
        while (_clock.Armed == 0)
            await Task.Delay(1);
    }

    // A server that sends this much and then nothing, with the connection open.
    private PageSites Hanging(string sent)
    {
        var sites = new PageSites { Time = _clock };
        sites.Serve(
            "wiki.example",
            async connection =>
            {
                await connection.ReadRequestHeadAsync();
                await connection.SendAsync(sent);
                _asked.TrySetResult();
                await connection.ReadRequestHeadAsync();
            }
        );
        return sites;
    }
}
