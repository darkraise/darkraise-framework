using System.Net;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Networking;

// What the pages of one browser share: places for requests and lookups, and connections. One page must not take them all.
[Trait("Category", "Webview")]
public sealed class SharedPlacesTests
{
    private static readonly NetworkInitiator Evil = PageSites.Page("http://evil.example/");

    // A bound for a test that hangs, on a loaded machine too.
    private static readonly TimeSpan Hang = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task Sites_get_free_places_in_turn_and_the_user_comes_first()
    {
        var places = new SharedPlaces(count: 3, perSite: 2, reserved: 1);
        IDisposable a1 = await places.EnterAsync("a", default);
        IDisposable a2 = await places.EnterAsync("a", default);
        Task<IDisposable> a3 = places.EnterAsync("a", default);
        Task<IDisposable> a4 = places.EnterAsync("a", default);
        Task<IDisposable> b1 = places.EnterAsync("b", default);
        IDisposable user = await places.EnterAsync(null, default);
        Task<IDisposable> next = places.EnterAsync(null, default);
        Assert.True(new[] { a3, a4, b1, next }.All(task => !task.IsCompleted));

        a1.Dispose();
        a1.Dispose();
        IDisposable userNext = await next;
        Assert.False(a3.IsCompleted);
        userNext.Dispose();
        user.Dispose();
        IDisposable a = await a3;
        Assert.False(a4.IsCompleted || b1.IsCompleted);
        a2.Dispose();
        IDisposable b = await b1;
        Assert.False(a4.IsCompleted);
        a.Dispose();
        (await a4).Dispose();
        b.Dispose();
        Assert.True(places.EnterAsync("c", default).IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Whoever_gives_up_waiting_takes_no_place()
    {
        var places = new SharedPlaces(count: 1, perSite: 1, reserved: 0);
        using var cancel = new CancellationTokenSource();
        IDisposable first = await places.EnterAsync("a", default);
        Task<IDisposable> given = places.EnterAsync("b", cancel.Token);
        Task<IDisposable> last = places.EnterAsync("b", default);

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => given);
        first.Dispose();

        (await last).Dispose();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => places.EnterAsync("b", cancel.Token));
        Assert.True(places.EnterAsync("a", default).IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Names_that_are_never_found_do_not_stop_other_sites()
    {
        await using var sites = new PageSites { Time = new ManualClock() };
        sites.Serve("good.example", _ => PageSites.Reply(200));
        Task[] stuck = [.. Enumerable.Range(0, 40).Select(i => AskSilent($"n{i}.example"))];

        using NetworkResponse ofUser = await sites.GetAsync("http://good.example/").WaitAsync(Hang);
        using NetworkResponse ofOther = await sites.GetAsync("http://good.example/b", PageSites.Page("http://other.example/"));

        Assert.Equal((200, 200), (ofUser.Status, ofOther.Status));
        Assert.True(stuck.All(task => !task.IsCompleted));

        Task AskSilent(string name)
        {
            sites.Unanswered.Add(name);
            return sites.GetAsync($"http://{name}/", Evil);
        }
    }

    [Fact]
    public async Task One_page_does_not_have_every_request_open()
    {
        await using var sites = new PageSites { Time = new ManualClock() };
        IPAddress silent = IPAddress.Parse("198.51.100.1");
        sites.Silent.Add(silent);
        sites.Serve("good.example", _ => PageSites.Reply(200));
        for (int i = 0; i < 400; i++)
            sites.Names[$"n{i}.example"] = [silent];
        using var leave = new CancellationTokenSource();

        Task[] asked = [.. Enumerable.Range(0, 400).Select(i => sites.GetAsync($"http://n{i}.example/", Evil, leave.Token))];
        while (sites.Dialed.Count < 128)
            await Task.Delay(1);
        using NetworkResponse ofUser = await sites.GetAsync("http://good.example/").WaitAsync(Hang);
        using NetworkResponse ofOther = await sites.GetAsync("http://good.example/b", PageSites.Page("http://other.example/"));
        Assert.Equal(
            (200, 200, 128),
            (ofUser.Status, ofOther.Status, sites.Dialed.Count(server => server.Address.Equals(silent)))
        );

        // The places of requests that have ended are free again.
        await leave.CancelAsync();
        await Task.WhenAll(asked).ContinueWith(_ => { }, TaskScheduler.Default);
        for (int i = 0; i < 300; i++)
            (await sites.GetAsync($"http://good.example/{i}", Evil)).Dispose();
    }

    [Fact]
    public async Task A_page_with_too_many_connections_loses_its_own_quietest_one()
    {
        var clock = new ManualClock();
        var connections = new PageConnections(clock, most: 4);
        PageConnection bank = await OpenAsync("bank");
        PageConnection one = await OpenAsync("evil");
        PageConnection two = await OpenAsync("evil");
        PageConnection three = await OpenAsync("evil");
        await one.WriteAsync(new byte[1]);

        PageConnection four = await OpenAsync("evil");
        Assert.Equal((true, true, false, true, true), (IsOpen(bank), IsOpen(one), IsOpen(two), IsOpen(three), IsOpen(four)));

        // One that is closed is not counted, and one that is still being made can go too.
        await one.DisposeAsync();
        clock.Advance(TimeSpan.FromSeconds(1));
        PageConnection dialing = connections.Add("evil");
        Task dial = dialing.OpenAsync("evil.example", WaitAsync, default);
        await OpenAsync("other");
        Assert.False(IsOpen(three));
        await OpenAsync("evil");
        Assert.False(IsOpen(four));
        await OpenAsync("evil");
        Assert.Equal(NetworkFailure.ConnectionFailed, (await Assert.ThrowsAsync<PageNetworkException>(() => dial)).Failure);
        Assert.True(IsOpen(bank));

        async Task<PageConnection> OpenAsync(string site)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            PageConnection connection = connections.Add(site);
            await connection.OpenAsync(site, _ => Task.FromResult<Stream>(new MemoryStream()), default);
            return connection;
        }

        static async Task<Stream> WaitAsync(CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return Stream.Null;
        }
    }

    private static bool IsOpen(PageConnection connection)
    {
        try
        {
            connection.Flush();
            return connection.Read(new byte[1], 0, 1) >= 0;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }
}
