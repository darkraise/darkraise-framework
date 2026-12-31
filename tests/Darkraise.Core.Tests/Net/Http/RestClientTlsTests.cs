using System.Net;
using Darkraise.Net.Http;
using Darkraise.Net.Http.Retry;

namespace Darkraise.Tests.Net.Http;

public sealed class RestClientTlsTests
{
    [Fact]
    public async Task A_step_from_http_to_https_is_followed()
    {
        await using var secure = Serve(LoopbackServer.Response(200, "over TLS"));
        await using var plain = new HttpSite(call => call.AnswerAsync(302, "", $"Location: {secure.Url}landing"));
        using var client = secure.CreateTrustingClient(new RestClientOptions());

        var response = await client.Get(plain.Url).ExecuteAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("over TLS", response.Content);
        Assert.Equal($"{secure.Url}landing", response.ResponseUri?.AbsoluteUri);
        Assert.Equal(1, secure.RequestHeads);
    }

    [Fact]
    public async Task A_step_from_https_to_http_is_not_followed()
    {
        await using var plain = new HttpSite(call => call.AnswerAsync(200, "in the clear"));
        await using var secure = Serve(LoopbackServer.Response(302, "", $"Location: {plain.Url}"));
        using var client = secure.CreateTrustingClient(new RestClientOptions());

        var response = await client.Get(secure.Url).ExecuteAsync();

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal(secure.Url, response.ResponseUri?.AbsoluteUri);
        Assert.Empty(plain.Requests);
    }

    // The failure is none of those that prove that nothing was sent, so a client that retries leaves the POST alone.
    [Fact]
    public async Task A_certificate_that_is_not_trusted_ends_the_call_and_sends_nothing()
    {
        await using var secure = Serve(LoopbackServer.Response(200, "never"));
        using var client = new RestClient(
            new RestClientOptions
            {
                Retry = new RetryOptions { MaxRetries = 2, BaseDelay = TimeSpan.Zero },
            }
        );

        var response = await client.Post(secure.Url).WithStringBody("order").ExecuteAsync();

        Assert.Equal((HttpStatusCode)0, response.StatusCode);
        Assert.False(response.IsSuccessful);
        var error = Assert.IsType<HttpRequestException>(response.ErrorException);
        Assert.Equal(HttpRequestError.SecureConnectionError, error.HttpRequestError);
        Assert.Equal(1, secure.Connections);
        Assert.Equal(0, secure.RequestHeads);
    }

    private static LoopbackServer Serve(string answer) =>
        new(
            async connection =>
            {
                await connection.ReadRequestHeadAsync();
                await connection.SendAsync(answer);
            },
            tls: true
        );
}
