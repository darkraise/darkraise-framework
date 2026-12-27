using System.Net;
using System.Net.Sockets;
using Darkraise.Net.Http;

namespace Darkraise.Tests.Net;

public sealed class HttpSiteTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task The_site_keeps_what_it_was_asked_and_the_connection()
    {
        await using var site = new HttpSite(call =>
            call.AnswerAsync(201, "gr\u00fcn", "Content-Type: text/plain; charset=utf-8", "X-Site: yes")
        );
        using var client = new RestClient(options => options.BaseUrl = new Uri(site.Url));

        var first = await client.Post("things?a=1%202").AddHeader("X-Request", "one").WithStringBody("r\u00f6d").ExecuteAsync();
        var second = await client.Get("things").ExecuteAsync();
        var head = await client.ExecuteAsync(new RestRequest(HttpMethod.Head, "things"));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal("gr\u00fcn", first.Content);
        Assert.Equal("yes", Assert.Single(first.Headers["X-Site"]));
        Assert.Equal("gr\u00fcn", second.Content);
        Assert.Equal(HttpStatusCode.Created, head.StatusCode);
        Assert.True(string.IsNullOrEmpty(head.Content));

        var requests = site.Requests;
        string[] asked = [.. requests.Select(r => $"{r.Method} {r.Target}")];
        Assert.Equal(["POST /things?a=1%202", "GET /things", "HEAD /things"], asked);
        Assert.Equal("one", requests[0].Headers["x-request"]);
        Assert.Equal("r\u00f6d", requests[0].Text);
        Assert.Single(requests.Select(r => r.ClientPort).Distinct());
    }

    // On Linux "/landing" is by itself a path of the file system and an absolute URL, so what leads there is worth a look.
    [Fact]
    public async Task A_relative_location_leads_to_the_same_site()
    {
        await using var site = new HttpSite(call =>
            call.Request.Target == "/start"
                ? call.AnswerAsync(302, "", "Location: /landing?from=start")
                : call.AnswerAsync(200, "here")
        );
        using var client = new RestClient();

        var response = await client.Get($"{site.Url}start").ExecuteAsync();

        Assert.Equal("here", response.Content);
        Assert.Equal($"{site.Url}landing?from=start", response.ResponseUri?.AbsoluteUri);
        string[] targets = [.. site.Requests.Select(r => r.Target)];
        Assert.Equal(["/start", "/landing?from=start"], targets);
    }

    [Fact]
    public async Task An_answer_can_come_in_pieces()
    {
        var more = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var site = new HttpSite(async call =>
        {
            call.Response.SendChunked = true;
            await call.Response.OutputStream.WriteAsync("first"u8.ToArray(), call.Stopped);
            await call.Response.OutputStream.FlushAsync(call.Stopped);
            await more.Task.WaitAsync(call.Stopped);
            await call.Response.OutputStream.WriteAsync("second"u8.ToArray(), call.Stopped);
            call.Response.Close();
        });
        using var client = new RestClient();

        using var response = await client.OpenResponseAsync(new RestRequest(HttpMethod.Get, site.Url)).WaitAsync(Guard);
        var piece = new byte[5];
        await response.Content.ReadExactlyAsync(piece).AsTask().WaitAsync(Guard);
        more.SetResult();
        using var rest = new StreamReader(response.Content);

        Assert.Equal("first"u8.ToArray(), piece);
        Assert.Equal("second", await rest.ReadToEndAsync().WaitAsync(Guard));
    }

    [Fact]
    public async Task A_callback_that_throws_breaks_its_call_off()
    {
        await using var site = new HttpSite(_ => throw new InvalidOperationException("scripted"));
        using var client = new RestClient();

        var response = await client.Get(site.Url).ExecuteAsync().WaitAsync(Guard);

        Assert.IsType<HttpRequestException>(response.ErrorException);
        Assert.False(response.IsSuccessful);
    }

    [Fact]
    public async Task A_site_that_is_disposed_ends_its_calls_and_frees_its_port()
    {
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var site = new HttpSite(call =>
        {
            asked.SetResult();
            return Task.Delay(Timeout.InfiniteTimeSpan, call.Stopped);
        });
        using var client = new RestClient();
        var pending = client.Get(site.Url).ExecuteAsync();
        await asked.Task.WaitAsync(Guard);

        await site.DisposeAsync().AsTask().WaitAsync(Guard);

        Assert.IsType<HttpRequestException>((await pending.WaitAsync(Guard)).ErrorException);
        var free = new TcpListener(IPAddress.Loopback, site.Port);
        free.Start();
        free.Stop();
    }
}
