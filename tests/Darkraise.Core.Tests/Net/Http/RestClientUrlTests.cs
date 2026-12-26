using System.Net;
using Darkraise.Net.Http;
using Darkraise.Net.Http.Auth;

namespace Darkraise.Tests.Net.Http;

public sealed class RestClientUrlTests
{
    [Theory]
    [InlineData("users", "https://api.test/v1/users")]
    [InlineData("/users", "https://api.test/v1/users")]
    [InlineData("", "https://api.test/v1/")]
    [InlineData("documents:commit", "https://api.test/v1/documents:commit")]
    [InlineData("/documents:commit", "https://api.test/v1/documents:commit")]
    [InlineData("my file", "https://api.test/v1/my%20file")]
    [InlineData("mailto:a@b.test", "https://api.test/v1/mailto:a@b.test")]
    [InlineData("ftp://cdn.example/x", "https://api.test/v1/ftp://cdn.example/x")]
    [InlineData("httpx://cdn.example/x", "https://api.test/v1/httpx://cdn.example/x")]
    [InlineData("//cdn.example/x", "https://api.test/v1/cdn.example/x")]
    [InlineData("\\\\cdn.example/x", "https://api.test/v1///cdn.example/x")]
    [InlineData("@cdn.example/x", "https://api.test/v1/@cdn.example/x")]
    [InlineData(" https://cdn.example/x", "https://api.test/v1/%20https://cdn.example/x")]
    [InlineData("http://cdn.example/x", "http://cdn.example/x")]
    [InlineData("HTTPS://cdn.example/x", "https://cdn.example/x")]
    [InlineData("https://cdn.example/my file", "https://cdn.example/my%20file")]
    [InlineData("https://cdn.example/a|b", "https://cdn.example/a%7Cb")]
    public async Task Only_a_resource_with_an_http_scheme_is_a_url_of_its_own(string resource, string url)
    {
        var sent = new SentRequests();
        using var client = ScriptedHandler.Client(
            new ScriptedHandler(sent.Answer(HttpStatusCode.OK)),
            o => o.BaseUrl = new Uri("https://api.test/v1/")
        );

        await client.Get(resource).ExecuteAsync();

        Assert.Equal(url, Assert.Single(sent.All).Url);
    }

    [Fact]
    public async Task A_query_goes_before_the_fragment_of_an_absolute_resource()
    {
        var sent = new SentRequests();
        using var client = ScriptedHandler.Client(new ScriptedHandler(sent.Answer(HttpStatusCode.OK)));

        await client.Get("https://cdn.example/my file#top").AddQueryParameter("q", "a b").ExecuteAsync();

        Assert.Equal("https://cdn.example/my%20file?q=a%20b#top", Assert.Single(sent.All).Url);
    }

    [Theory]
    [InlineData("https://")]
    [InlineData("https://bad host/x")]
    [InlineData("http://cdn.example:99999/x")]
    public async Task An_absolute_resource_that_is_no_url_is_refused(string resource)
    {
        var handler = new ScriptedHandler();
        using var client = ScriptedHandler.Client(handler);

        await Assert.ThrowsAsync<UriFormatException>(() => client.Get(resource).ExecuteAsync());

        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData("users", true)]
    [InlineData("http://api.test/other", true)]
    [InlineData("http://API.test:80/other", true)]
    [InlineData("https://api.test/other", false)]
    [InlineData("http://api.test:8080/other", false)]
    [InlineData("http://other.test/", false)]
    [InlineData("http://api.test.other.test/", false)]
    [InlineData("http://api.test@other.test/", false)]
    public async Task The_clients_credentials_go_to_the_origin_of_its_base_url_alone(string resource, bool isAuthenticated)
    {
        var sent = new SentRequests();
        using var client = ScriptedHandler.Client(
            new ScriptedHandler(sent.Answer(HttpStatusCode.OK)),
            o =>
            {
                o.BaseUrl = new Uri("http://api.test/v1");
                o.Authenticator = new BearerTokenAuthenticator("t");
            }
        );

        await client.Get(resource).ExecuteAsync();

        Assert.Equal(isAuthenticated, Assert.Single(sent.All).Headers.ContainsKey("Authorization"));
    }

    [Fact]
    public async Task Without_a_base_url_the_clients_credentials_go_everywhere()
    {
        var sent = new SentRequests();
        using var client = ScriptedHandler.Client(
            new ScriptedHandler(sent.Answer(HttpStatusCode.OK), sent.Answer(HttpStatusCode.OK)),
            o =>
            {
                o.BaseUrl = null;
                o.Authenticator = new BearerTokenAuthenticator("t");
            }
        );

        await client.Get("http://one.test/").ExecuteAsync();
        await client.Get("https://two.test/").ExecuteAsync();

        Assert.Equal(2, sent.All.Count);
        Assert.All(sent.All, request => Assert.Equal("Bearer t", request.Headers["Authorization"]));
    }

    [Fact]
    public async Task A_requests_own_credentials_go_wherever_it_goes()
    {
        var sent = new SentRequests();
        using var client = ScriptedHandler.Client(
            new ScriptedHandler(sent.Answer(HttpStatusCode.OK)),
            o => o.Authenticator = new BearerTokenAuthenticator("client")
        );

        await client.Get("https://other.test/").WithBearerToken("request").ExecuteAsync();

        Assert.Equal("Bearer request", Assert.Single(sent.All).Headers["Authorization"]);
    }
}
