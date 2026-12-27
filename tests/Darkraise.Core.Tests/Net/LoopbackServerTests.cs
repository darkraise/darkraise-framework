using System.Collections.Concurrent;
using System.Net;
using Darkraise.Net.Http;

namespace Darkraise.Tests.Net;

public sealed class LoopbackServerTests
{
    [Fact]
    public async Task A_proxy_sends_the_request_on_and_the_answer_back()
    {
        await using var site = new HttpSite(call => call.AnswerAsync(200, $"{call.Request.Target} {call.Request.Text}"));
        var heads = new ConcurrentQueue<string>();
        await using var proxy = new LoopbackServer(async connection =>
        {
            var head = await connection.ReadRequestHeadAsync();
            heads.Enqueue(head!);
            await connection.ForwardAsync(head!);
        });
        using var client = new RestClient(new RestClientOptions { Proxy = new WebProxy(proxy.Url) });

        var response = await client
            .Post($"{site.Url}page?q=1")
            .AddHeader("Proxy-Authorization", "Basic S3CRET")
            .WithStringBody("body")
            .ExecuteAsync();

        Assert.Equal("/page?q=1 body", response.Content);
        var head = Assert.Single(heads);
        Assert.StartsWith($"POST {site.Url}page?q=1 HTTP/1.1\r\n", head, StringComparison.Ordinal);
        Assert.Contains("Proxy-Authorization: Basic S3CRET\r\n", head, StringComparison.Ordinal);
        Assert.Null(Assert.Single(site.Requests).Headers["Proxy-Authorization"]);
    }
}
