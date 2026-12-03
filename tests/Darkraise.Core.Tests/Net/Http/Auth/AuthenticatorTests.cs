using Darkraise.Net.Http.Auth;

namespace Darkraise.Tests.Net.Http.Auth;

public class AuthenticatorTests
{
    [Fact]
    public async Task BearerToken_SetsAuthorizationHeader()
    {
        var auth = new BearerTokenAuthenticator("test-token");
        var request = new HttpRequestMessage(HttpMethod.Get, "https://example.com");

        await auth.AuthenticateAsync(request);

        Assert.NotNull(request.Headers.Authorization);
        Assert.Equal("Bearer", request.Headers.Authorization.Scheme);
        Assert.Equal("test-token", request.Headers.Authorization.Parameter);
    }

    [Fact]
    public async Task BasicAuth_SetsBase64Header()
    {
        var auth = new BasicAuthenticator("user", "pass");
        var request = new HttpRequestMessage(HttpMethod.Get, "https://example.com");

        await auth.AuthenticateAsync(request);

        Assert.NotNull(request.Headers.Authorization);
        Assert.Equal("Basic", request.Headers.Authorization.Scheme);
        var decoded = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(request.Headers.Authorization.Parameter!));
        Assert.Equal("user:pass", decoded);
    }

    [Fact]
    public async Task ApiKeyHeader_SetsCustomHeader()
    {
        var auth = new ApiKeyAuthenticator("X-Api-Key", "my-key", ApiKeyLocation.Header);
        var request = new HttpRequestMessage(HttpMethod.Get, "https://example.com");

        await auth.AuthenticateAsync(request);

        Assert.True(request.Headers.Contains("X-Api-Key"));
        Assert.Equal("my-key", request.Headers.GetValues("X-Api-Key").First());
    }

    [Fact]
    public async Task ApiKeyQueryString_SetsOptions()
    {
        var auth = new ApiKeyAuthenticator("api_key", "my-key", ApiKeyLocation.QueryString);
        var request = new HttpRequestMessage(HttpMethod.Get, "https://example.com");

        await auth.AuthenticateAsync(request);

        Assert.True(request.Options.TryGetValue(new HttpRequestOptionsKey<string>("ApiKeyParam"), out var param));
        Assert.Equal("api_key", param);
        Assert.True(request.Options.TryGetValue(new HttpRequestOptionsKey<string>("ApiKeyValue"), out var value));
        Assert.Equal("my-key", value);
    }
}
