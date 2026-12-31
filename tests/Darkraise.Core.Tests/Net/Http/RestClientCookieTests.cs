using System.Collections.Concurrent;
using Darkraise.Net.Http;

namespace Darkraise.Tests.Net.Http;

public sealed class RestClientCookieTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_cookie_goes_with_the_next_call_only_when_the_client_keeps_cookies(bool useCookies)
    {
        var heads = new ConcurrentQueue<string>();
        await using var server = new LoopbackServer(async connection =>
        {
            heads.Enqueue(await connection.ReadRequestHeadAsync() ?? string.Empty);
            await connection.SendAsync(LoopbackServer.Response(200, "ok", "Set-Cookie: id=first"));
            connection.Close();
        });
        using var client = new RestClient(new RestClientOptions { UseCookies = useCookies });

        await client.Get(server.Url).ExecuteAsync();
        await client.Get(server.Url).ExecuteAsync();

        Assert.Equal([false, useCookies], heads.Select(head => head.Contains("Cookie: id=first", StringComparison.Ordinal)));
    }

    [Fact]
    public void Cookies_are_kept_by_default()
    {
        using var byDefault = RestClient.CreateHandler(new RestClientOptions());
        using var without = RestClient.CreateHandler(new RestClientOptions { UseCookies = false });

        Assert.True(new RestClientOptions().UseCookies);
        Assert.True(byDefault.UseCookies);
        Assert.False(without.UseCookies);
    }
}
