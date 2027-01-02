using Darkraise.Net.Http;
using Darkraise.Tests.Net.JsonRpc;

namespace Darkraise.Tests.Net.Http;

/// <summary>On which connection a request goes after one that was answered.</summary>
public sealed class RestClientConnectionReuseTests
{
    private const string Body = "HTTP/1.0 200 OK";

    [Theory]
    [InlineData("HTTP/1.0 200 OK\r\nContent-Length: 15\r\n\r\n", 2)]
    [InlineData("HTTP/1.0 200 OK\r\nContent-Length: 15\r\nX-Connection: keep-alive\r\nConnection: x\r\n\r\n", 2)]
    [InlineData("HTTP/1.0 200 OK\nContent-Length: 15\n\n", 2)]
    [InlineData("HTTP/1.0 200 OK\r\ncontent-length: 15\r\nconnection: Keep-Alive\r\n\r\n", 1)]
    [InlineData("HTTP/1.0 200 OK\r\nContent-Length: 15\r\nProxy-Connection: keep-alive\r\n\r\n", 1)]
    [InlineData("HTTP/1.1 200 OK\r\nContent-Length: 15\r\n\r\n", 1)]
    public async Task A_connection_that_the_server_does_not_keep_is_not_used_again(string head, int connections)
    {
        foreach (var (inPieces, tls) in new[] { (false, false), (true, false), (false, true) })
        {
            await using var server = new LoopbackServer(
                async connection =>
                {
                    while (await connection.ReadRequestHeadAsync() is { } request)
                    {
                        await connection.ReadBodyAsync(request);
                        foreach (var piece in inPieces ? (head + Body).Select(letter => $"{letter}") : [head + Body])
                            await connection.SendAsync(piece);
                    }
                },
                tls
            );
            var options = new RestClientOptions { BaseUrl = new Uri(server.Url) };
            using var client = tls ? server.CreateTrustingClient(options) : new RestClient(options);

            for (var i = 0; i < 2; i++)
            {
                var response = await client.Post("").WithStringBody("question").ExecuteAsync(TestTimeout.Token);

                Assert.Null(response.ErrorMessage);
                Assert.Equal(Body, response.Content);
            }

            Assert.Equal((connections, 2), (server.Connections, server.RequestHeads));
        }
    }

    [Theory]
    [InlineData("HTTP/1.", 0)]
    [InlineData("HTTP/1.0 200 OK\r\nContent-Length: 15\r\n", 0)]
    [InlineData("HTTP/1.0 200 OK\r\nA: ", 70_000)]
    public async Task An_answer_without_an_end_of_its_headers_is_an_error(string start, int more)
    {
        await using var server = new LoopbackServer(async connection =>
        {
            await connection.ReadRequestHeadAsync();
            await connection.SendAsync(start + new string('a', more));
            connection.Close();
        });
        using var client = new RestClient(new RestClientOptions { BaseUrl = new Uri(server.Url) });

        var response = await client.Get("").ExecuteAsync(TestTimeout.Token);

        Assert.IsType<HttpRequestException>(response.ErrorException);
    }
}
