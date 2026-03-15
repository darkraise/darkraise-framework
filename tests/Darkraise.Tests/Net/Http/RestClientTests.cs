using Darkraise.Net.Http;

namespace Darkraise.Tests.Net.Http;

public class RestClientTests
{
    [Fact]
    public void Constructor_DefaultOptions_CreatesClient()
    {
        using var client = new RestClient();

        Assert.NotNull(client.Options);
        Assert.NotNull(client.Middleware);
    }

    [Fact]
    public void Constructor_WithOptions_UsesProvidedOptions()
    {
        var options = new RestClientOptions
        {
            BaseUrl = new Uri("https://api.example.com"),
            Timeout = TimeSpan.FromMinutes(2)
        };

        using var client = new RestClient(options);

        Assert.Equal(options.BaseUrl, client.Options.BaseUrl);
        Assert.Equal(TimeSpan.FromMinutes(2), client.Options.Timeout);
    }

    [Fact]
    public void Constructor_WithConfigure_UsesConfiguredOptions()
    {
        using var client = new RestClient(options =>
        {
            options.BaseUrl = new Uri("https://api.test.com");
        });

        Assert.Equal("https://api.test.com/", client.Options.BaseUrl!.ToString());
    }

    [Fact]
    public void Dispose_CanBeCalledMultipleTimes()
    {
        var client = new RestClient();
        client.Dispose();
        client.Dispose(); // Should not throw
    }

    [Fact]
    public async Task ExecuteAsync_InvalidUrl_ReturnsErrorResponse()
    {
        using var client = new RestClient(new RestClientOptions
        {
            BaseUrl = new Uri("http://localhost:1/"),
            Timeout = TimeSpan.FromSeconds(2)
        });

        var response = await client.Get("nonexistent").ExecuteAsync();

        Assert.False(response.IsSuccessful);
        Assert.NotNull(response.ErrorException);
    }
}
