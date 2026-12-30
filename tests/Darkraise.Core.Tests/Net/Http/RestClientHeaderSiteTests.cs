using System.Net;
using Darkraise.Net.Http;
using Darkraise.Net.Http.Auth;
using Darkraise.Net.Http.Middleware;

namespace Darkraise.Tests.Net.Http;

// Headers as a real server sees them.
public sealed class RestClientHeaderSiteTests
{
    [Theory]
    [InlineData("request")]
    [InlineData("request-name")]
    [InlineData("defaults")]
    [InlineData("authenticator")]
    [InlineData("middleware")]
    [InlineData("body")]
    public async Task A_header_with_a_line_break_reaches_no_server(string source)
    {
        const string broken = "a\r\nX-Injected: 1";
        await using var site = new HttpSite(call => call.AnswerAsync(200));
        async Task SendAsync()
        {
            var options = new RestClientOptions();
            if (source == "defaults")
                options.DefaultHeaders["X-Custom"] = broken;
            if (source == "authenticator")
                options.Authenticator = new ApiKeyAuthenticator("X-Custom", broken);
            using var client = new RestClient(options);
            if (source == "middleware")
                client.Middleware.AddRequest(new HeaderMiddleware("X-Custom", broken));

            var request = client.Post(site.Url).WithStringBody("body", source == "body" ? $"text/{broken}" : "text/plain");
            if (source == "request")
                request.AddHeader("X-Custom", broken);
            if (source == "request-name")
                request.AddHeader($"X-Custom: {broken}", "1");
            await request.ExecuteAsync();
        }

        await Assert.ThrowsAsync<ArgumentException>(SendAsync);

        // What was sent before this one would stand before it.
        using var plain = new RestClient();
        Assert.True((await plain.Get(site.Url + "after").ExecuteAsync()).IsSuccessful);
        Assert.Equal("/after", Assert.Single(site.Requests).Target);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("multipart/form-data")]
    [InlineData("multipart/form-data; boundary=----WebKitFormBoundaryAbC123")]
    [InlineData("application/octet-stream")]
    public async Task An_upload_of_several_parts_can_be_taken_apart_whatever_type_is_given(string? given)
    {
        await using var site = new HttpSite(call => call.AnswerAsync(200));
        using var client = new RestClient();
        var request = client
            .Post(site.Url)
            .WithMultipartBody(form =>
            {
                form.Add(new StringContent("Ada"), "name");
                form.Add(new ByteArrayContent("one,two"u8.ToArray()), "file", "list.csv");
            });
        if (given is not null)
            request.AddHeader("content-type", given);

        Assert.True((await request.ExecuteAsync()).IsSuccessful);

        var arrived = Assert.Single(site.Requests);
        const string start = "multipart/form-data; boundary=";
        var type = arrived.Headers["Content-Type"]!;
        Assert.StartsWith(start, type, StringComparison.Ordinal);
        var parts = arrived.Text.Split($"--{type[start.Length..].Trim('"')}");
        Assert.Equal(4, parts.Length);
        Assert.Equal("", parts[0]);
        Assert.Contains("name=name", parts[1], StringComparison.Ordinal);
        Assert.EndsWith("\r\n\r\nAda\r\n", parts[1], StringComparison.Ordinal);
        Assert.Contains("filename=list.csv", parts[2], StringComparison.Ordinal);
        Assert.EndsWith("\r\n\r\none,two\r\n", parts[2], StringComparison.Ordinal);
        Assert.Equal("--\r\n", parts[3]);
    }

    private sealed class HeaderMiddleware(string name, string value) : IRequestMiddleware
    {
        public ValueTask ProcessAsync(HttpRequestMessage request)
        {
            request.Headers.TryAddWithoutValidation(name, value);
            return ValueTask.CompletedTask;
        }
    }
}
