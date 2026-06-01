using Darkraise.Net.Http;

namespace Darkraise.Tests.Net.Http;

public class RestClientOptionsTests
{
    [Fact]
    public void DefaultOptions_HasExpectedDefaults()
    {
        var options = new RestClientOptions();

        Assert.Null(options.BaseUrl);
        Assert.Equal(TimeSpan.FromSeconds(30), options.Timeout);
        Assert.Empty(options.DefaultHeaders);
        Assert.Equal(Darkraise.Net.NetConstants.DefaultUserAgent, options.UserAgent);
        Assert.Null(options.Authenticator);
        Assert.Null(options.Retry);
        Assert.Null(options.JsonSerializerOptions);
        Assert.Null(options.Proxy);
        Assert.True(options.FollowRedirects);
        Assert.Equal(10, options.MaxRedirects);
        Assert.True(options.AutoDecompress);
    }

    [Fact]
    public void Options_CanBeConfigured()
    {
        var options = new RestClientOptions
        {
            BaseUrl = new Uri("https://api.example.com"),
            Timeout = TimeSpan.FromMinutes(2),
            UserAgent = "TestAgent/1.0",
        };

        Assert.Equal("https://api.example.com", options.BaseUrl!.ToString().TrimEnd('/'));
        Assert.Equal(TimeSpan.FromMinutes(2), options.Timeout);
        Assert.Equal("TestAgent/1.0", options.UserAgent);
    }
}
