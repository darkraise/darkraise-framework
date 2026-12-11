using System.IO.Compression;
using System.Net;
using System.Text;
using Darkraise.Net.Http;
using Darkraise.Net.ProxyProviders;

namespace Darkraise.Tests.Net.Http;

public sealed class RestClientHandlerTests
{
    [Fact]
    public void The_handler_has_the_configured_connection_lifetime()
    {
        using var byDefault = RestClient.CreateHandler(new RestClientOptions());
        Assert.Equal(TimeSpan.FromMinutes(2), Assert.IsType<SocketsHttpHandler>(byDefault).PooledConnectionLifetime);

        using var brief = RestClient.CreateHandler(new RestClientOptions { PooledConnectionLifetime = TimeSpan.FromSeconds(30) });
        Assert.Equal(TimeSpan.FromSeconds(30), Assert.IsType<SocketsHttpHandler>(brief).PooledConnectionLifetime);

        using var unbounded = RestClient.CreateHandler(
            new RestClientOptions { PooledConnectionLifetime = Timeout.InfiniteTimeSpan }
        );
        Assert.Equal(Timeout.InfiniteTimeSpan, Assert.IsType<SocketsHttpHandler>(unbounded).PooledConnectionLifetime);
    }

    [Fact]
    public void The_other_options_reach_the_handler()
    {
        var proxy = new WebProxy("http://127.0.0.1:1/");
        using var configured = RestClient.CreateHandler(
            new RestClientOptions
            {
                Proxy = proxy,
                FollowRedirects = false,
                AutoDecompress = false,
            }
        );
        var sockets = Assert.IsType<SocketsHttpHandler>(configured);
        Assert.Same(proxy, sockets.Proxy);
        Assert.False(sockets.AllowAutoRedirect);
        Assert.Equal(DecompressionMethods.None, sockets.AutomaticDecompression);

        using var byDefault = RestClient.CreateHandler(new RestClientOptions { MaxRedirects = 3 });
        sockets = Assert.IsType<SocketsHttpHandler>(byDefault);
        Assert.True(sockets.AllowAutoRedirect);
        Assert.Equal(3, sockets.MaxAutomaticRedirections);
        Assert.Equal(DecompressionMethods.All, sockets.AutomaticDecompression);
    }

    [Fact]
    public void The_proxy_providers_client_has_a_lifetime_and_no_proxy()
    {
        var sockets = Assert.IsType<SocketsHttpHandler>(HttpProxyProviderBase.SharedHandler);

        Assert.Equal(TimeSpan.FromMinutes(2), sockets.PooledConnectionLifetime);
        Assert.False(sockets.UseProxy);
    }

    [Fact]
    public async Task A_default_client_still_talks_http()
    {
        using var compressed = new MemoryStream();
        using (var gzip = new GZipStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            gzip.Write(Encoding.ASCII.GetBytes("hello"));
        var gzipAnswer = LoopbackServer.Response(200, compressed.ToArray(), "Content-Encoding: gzip");
        var posted = -1;
        await using var server = new LoopbackServer(async connection =>
        {
            var head = await connection.ReadRequestHeadAsync();
            var requestLine = head!.Split("\r\n")[0];
            switch (requestLine)
            {
                case "POST / HTTP/1.1":
                    Volatile.Write(ref posted, (await connection.ReadBodyAsync(head)).Length);
                    await connection.SendAsync(LoopbackServer.Response(200));
                    break;
                case "GET /redirect HTTP/1.1":
                    await connection.SendAsync(LoopbackServer.Response(302, "", "Location: /final"));
                    break;
                case "GET /final HTTP/1.1":
                    await connection.SendAsync(LoopbackServer.Response(200, "landed"));
                    break;
                case "GET /gzip HTTP/1.1":
                    await connection.SendAsync(gzipAnswer);
                    break;
                default:
                    await connection.SendAsync(LoopbackServer.Response(200, "hello"));
                    break;
            }
        });
        using var client = new RestClient();

        var plain = await client.Get(server.Url).ExecuteAsync();
        Assert.Equal("hello", plain.Content);

        var post = await client.Post(server.Url).WithStringBody("ping").ExecuteAsync();
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        Assert.Equal(4, Volatile.Read(ref posted));

        var redirected = await client.Get(server.Url + "redirect").ExecuteAsync();
        Assert.Equal("landed", redirected.Content);

        var decompressed = await client.Get(server.Url + "gzip").ExecuteAsync();
        Assert.Equal("hello", decompressed.Content);
    }
}
