using System.Text;
using Darkraise.Tests.Net;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Networking;

// The heads that old servers send, which browsers read and .NET does not.
[Trait("Category", "Webview")]
public sealed class AnswerHeadTests
{
    private const string Address = "http://wiki.example/";

    [Theory]
    [InlineData("HTTP/1.1 200 OK\r\nBad Name: x\r\nX-A: 1\r\nContent-Length: 4\r\n\r\ntext")]
    [InlineData("HTTP/1.1 200 OK\r\na@b: x\r\nX-A(b): x\r\nX-A: 1\r\nContent-Length: 4\r\n\r\ntext")]
    [InlineData("HTTP/1.1 200 OK\r\n: x\r\ngarbage\r\nX-A: 1\r\nContent-Length: 4\r\n\r\ntext")]
    [InlineData("HTTP/1.1 200 OK\r\nX-A: 1\r\nContent-Length: 4\r\ngarbage\r\n that goes on\r\n\r\ntext")]
    [InlineData("HTTP/1.1 200 OK\r\n goes on\r\nX-A: 1\r\nContent-Length: 4\r\n\r\ntext")]
    [InlineData("HTTP/1.1 200 OK\nBad Name: x\nX-A: 1\nContent-Length: 4\n\ntext")]
    [InlineData("\r\n\r\nHTTP/1.1 200 OK\r\nX-A: 1\r\nContent-Length: 4\r\n\r\ntext")]
    [InlineData("HTTP/1.1 100 Continue\r\nBad Name: x\r\n\r\nHTTP/1.1 200 OK\r\nno\r\nX-A: 1\r\nContent-Length: 4\r\n\r\ntext")]
    [InlineData("HTTP/1.1 200 OK\r\nX-A : 1\r\nno\r\nTransfer-Encoding: chunked\r\n\r\n4\r\ntext\r\n0\r\n\r\n")]
    public async Task Lines_that_are_no_headers_are_left_out(string sent)
    {
        await using var sites = new PageSites();
        // The second answer comes byte by byte, on the same connection.
        LoopbackServer server = sites.Serve(
            "wiki.example",
            async connection =>
            {
                await connection.ReadRequestHeadAsync();
                await connection.SendAsync(sent);
                await connection.ReadRequestHeadAsync();
                foreach (char one in sent)
                {
                    await connection.SendAsync(one.ToString());
                    await Task.Yield();
                }
            }
        );

        for (int i = 0; i < 2; i++)
        {
            using NetworkResponse answer = await sites.GetAsync(Address);
            Assert.Equal((200, "1"), (answer.Status, answer.Header("X-A")));
            Assert.Equal("text", Encoding.UTF8.GetString((await answer.ReadAsync(100)).Bytes.Span));
        }
        Assert.Equal(1, server.Connections);
    }

    [Fact]
    public async Task A_body_that_looks_like_a_head_is_given_as_it_is()
    {
        const string body = "\r\n\r\nHTTP/1.1 200 OK\r\nBad Name: x\r\ngarbage\r\n\r\n";
        await using var sites = new PageSites();
        sites.Serve(
            "wiki.example",
            async connection =>
            {
                while (await connection.ReadRequestHeadAsync() is { } head)
                {
                    // The answer begins while the request's body is still on its way.
                    await connection.SendAsync($"HTTP/1.1 200 OK\r\nContent-Length: {body.Length * 2}\r\n\r\n{body}");
                    await connection.ReadBodyAsync(head);
                    await connection.SendAsync(body);
                }
            }
        );

        for (int i = 0; i < 2; i++)
        {
            using NetworkResponse answer = await sites.Network.SendAsync(
                new NetworkRequest
                {
                    Address = Address,
                    Destination = NetworkDestination.Document,
                    Method = "POST",
                    Body = new byte[1 << 20],
                }
            );
            Assert.Equal(body + body, Encoding.UTF8.GetString((await answer.ReadAsync(1000)).Bytes.Span));
        }
    }

    [Fact]
    public async Task A_head_without_an_end_is_too_large_or_no_answer()
    {
        await using var sites = new PageSites();
        sites.Options.MaxHeaderKiB = 4;
        sites.Serve("wiki.example", _ => Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\n" + Repeated("X-A: 1\r\n")));
        sites.Serve("other.example", _ => Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\n" + Repeated("garbage\r\n")));

        using NetworkResponse headers = await sites.GetAsync(Address);
        using NetworkResponse garbage = await sites.GetAsync("http://other.example/");

        Assert.Equal((NetworkFailure.TooLarge, NetworkFailure.BadAnswer), (headers.Failure, garbage.Failure));

        static string Repeated(string line) => string.Concat(Enumerable.Repeat(line, 2_000));
    }

    [Fact]
    public async Task A_location_in_an_old_encoding_keeps_its_bytes()
    {
        await using var sites = new PageSites();
        sites.Serve(
            "wiki.example",
            async connection =>
            {
                Assert.StartsWith("GET /a ", await connection.ReadRequestHeadAsync());
                await connection.SendAsync("HTTP/1.1 302 Found\r\nLocation: /caf\u00e9?\u00fc\r\nContent-Length: 0\r\n\r\n");
                sites.Asked.Enqueue(new PageAsk("wiki.example", (await connection.ReadRequestHeadAsync())!, ""));
                await connection.SendAsync(PageSites.Reply(200));
            }
        );

        using NetworkResponse answer = await sites.GetAsync("http://wiki.example/a");

        Assert.Equal("GET /caf%E9?%FC", sites.Asked.Single().Line);
    }
}
