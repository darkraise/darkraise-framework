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
    [InlineData("HTTP://cdn.example/x", "http://cdn.example/x")]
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
    [InlineData("https://api.test/other", true)]
    [InlineData("https://api.test:8443/other", false)]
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

    // An API whose links say https, though its BaseUrl does not, is one server.
    [Theory]
    [InlineData("http://api.test/v1", "https://api.test/next", true)]
    [InlineData("http://api.test/v1", "https://api.test:8443/next", false)]
    [InlineData("http://api.test:8080/v1", "https://api.test/next", false)]
    [InlineData("http://api.test:8080/v1", "https://api.test:8080/next", false)]
    [InlineData("http://api.test/v1", "https://www.api.test/next", false)]
    [InlineData("https://api.test/v1", "http://api.test/next", false)]
    [InlineData("https://api.test/v1", "https://api.test/next", true)]
    public async Task A_link_to_https_gets_the_clients_credentials_on_the_default_ports(string baseUrl, string link, bool gets)
    {
        var sent = new SentRequests();
        using var client = ScriptedHandler.Client(
            new ScriptedHandler(sent.Answer(HttpStatusCode.OK)),
            o =>
            {
                o.BaseUrl = new Uri(baseUrl);
                o.Authenticator = new ApiKeyAuthenticator("X-Key", "k");
            }
        );

        await client.Get(link).ExecuteAsync();

        Assert.Equal(gets, Assert.Single(sent.All).Headers.ContainsKey("X-Key"));
    }

    [Theory]
    [InlineData("users?q=1", "http://api.test/v1/users?q=1&key=S3CRET")]
    [InlineData("http://api.test/next", "http://api.test/next?key=S3CRET")]
    [InlineData("http://other.test/next?q=1", "http://other.test/next?q=1")]
    [InlineData("http://api.test:8080/next", "http://api.test:8080/next")]
    public async Task An_api_key_in_the_query_is_added_at_the_origin_of_the_base_url_alone(string resource, string url)
    {
        var sent = new SentRequests();
        using var client = ScriptedHandler.Client(
            new ScriptedHandler(sent.Answer(HttpStatusCode.OK)),
            o =>
            {
                o.BaseUrl = new Uri("http://api.test/v1");
                o.Authenticator = new ApiKeyAuthenticator("key", "S3CRET", ApiKeyLocation.QueryString);
            }
        );

        await client.Get(resource).ExecuteAsync();

        Assert.Equal(url, Assert.Single(sent.All).Url);
    }

    [Fact]
    public async Task At_real_servers_the_clients_credentials_stay_at_its_base_url_and_a_requests_own_do_not()
    {
        await using var home = new HttpSite(call => call.AnswerAsync(200));
        await using var other = new HttpSite(call => call.AnswerAsync(200));
        var authenticator = new BearerTokenAuthenticator("client");
        using var client = new RestClient(
            new RestClientOptions { BaseUrl = new Uri($"{home.Url}v1"), Authenticator = authenticator }
        );
        using var homeless = new RestClient(new RestClientOptions { Authenticator = authenticator });

        await client.Get("users").ExecuteAsync();
        await client.Get($"{home.Url}next").ExecuteAsync();
        await client.Get($"{other.Url}link").ExecuteAsync();
        await client.Get($"{other.Url}own").WithBearerToken("request").ExecuteAsync();
        await homeless.Get($"{other.Url}homeless").ExecuteAsync();

        Assert.Equal(["/v1/users Bearer client", "/next Bearer client"], Seen(home));
        Assert.Equal(["/link ", "/own Bearer request", "/homeless Bearer client"], Seen(other));

        static string[] Seen(HttpSite site) =>
            [.. site.Requests.Select(request => $"{request.Target} {request.Headers["Authorization"]}")];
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
