using System.Net;
using Darkraise.Net.Http;
using Darkraise.Net.Http.Auth;
using Darkraise.Net.Http.Middleware;
using Darkraise.Net.Http.Retry;

namespace Darkraise.Tests.Net.Http;

public sealed class RestClientHeaderTests
{
    [Theory]
    [InlineData(0x0D)]
    [InlineData(0x0A)]
    [InlineData(0x00)]
    public async Task A_value_that_leaves_its_line_is_refused_before_the_send(int character)
    {
        var handler = new ScriptedHandler();
        using var client = ScriptedHandler.Client(
            handler,
            o => o.Retry = new RetryOptions { MaxRetries = 2, BaseDelay = TimeSpan.Zero }
        );

        var error = await Assert.ThrowsAsync<ArgumentException>(() =>
            client.Get("x").AddHeader("X-Custom", $"S3CRET{(char)character}X-Injected: 1").ExecuteAsync()
        );

        Assert.Contains("X-Custom", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("S3CRET", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("X-Injected", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData(0x0D)]
    [InlineData(0x0A)]
    [InlineData(0x00)]
    public async Task A_name_that_leaves_its_line_is_refused_before_the_send(int character)
    {
        var handler = new ScriptedHandler();
        using var client = ScriptedHandler.Client(handler);

        var error = await Assert.ThrowsAsync<ArgumentException>(() =>
            client.Get("x").AddHeader($"X-Custom{(char)character}X-Injected", "S3CRET").ExecuteAsync()
        );

        Assert.Contains("X-Custom?X-Injected", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("S3CRET", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task What_the_authenticator_wrote_is_checked_too()
    {
        var handler = new ScriptedHandler();
        using var client = ScriptedHandler.Client(
            handler,
            o => o.Authenticator = new ApiKeyAuthenticator("X-Api-Key", "S3CRET\r\nX-Injected: 1")
        );

        var error = await Assert.ThrowsAsync<ArgumentException>(() => client.Get("x").ExecuteAsync());

        Assert.Contains("X-Api-Key", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("S3CRET", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task A_bearer_token_with_a_line_break_is_refused_like_any_other_key()
    {
        var handler = new ScriptedHandler();
        using var client = ScriptedHandler.Client(handler);

        var error = await Assert.ThrowsAsync<ArgumentException>(() => client.Get("x").WithBearerToken("S3CRET\n").ExecuteAsync());

        Assert.Contains("Authorization", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("S3CRET", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, handler.Calls);
    }

    // .NET's own reader takes none of these types, and yet a server finds the boundary.
    [Theory]
    [InlineData("multipart/form-data; boundary=----=_Part_1")]
    [InlineData("multipart/form-data; boundary=AaB03x;")]
    [InlineData("multipart/related; boundary=a/b")]
    [InlineData("Multipart/Mixed;type=x;BOUNDARY = \"a b\" ;")]
    public async Task A_type_of_parts_that_dotnet_cannot_read_keeps_its_boundary(string own)
    {
        var sent = new SentRequests();
        using var client = ScriptedHandler.Client(new ScriptedHandler(sent.Answer(HttpStatusCode.OK)));
        var request = new RestRequest(HttpMethod.Post, "x") { BodyBytes = "body"u8.ToArray(), BodyContentType = own };
        request.Headers["Content-Type"] = "multipart/form-data";

        Assert.True((await client.ExecuteAsync(request)).IsSuccessful);

        Assert.Equal(own, Assert.Single(sent.All).Headers["Content-Type"]);
    }

    [Fact]
    public async Task What_a_middleware_wrote_is_checked_too()
    {
        var handler = new ScriptedHandler();
        using var client = ScriptedHandler.Client(handler);
        client.Middleware.AddRequest(new HeaderMiddleware("X-Late", "a\nX-Injected: 1"));

        var error = await Assert.ThrowsAsync<ArgumentException>(() => client.Get("x").ExecuteAsync());

        Assert.Contains("X-Late", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task The_type_of_a_body_is_checked_too()
    {
        var handler = new ScriptedHandler();
        using var client = ScriptedHandler.Client(handler);

        var error = await Assert.ThrowsAsync<ArgumentException>(() =>
            client.Post("x").WithStringBody("body", "text/plain\r\nX-Injected: 1").ExecuteAsync()
        );

        Assert.Contains("Content-Type", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task A_streamed_call_is_checked_too()
    {
        var handler = new ScriptedHandler();
        using var client = ScriptedHandler.Client(handler);
        var request = client.Get("x").AddHeader("X-Custom", "a\r\nb").Build();

        await Assert.ThrowsAsync<ArgumentException>(() => client.OpenResponseAsync(request));
        await Assert.ThrowsAsync<ArgumentException>(() => client.DownloadStreamAsync(request));

        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData("X-Default", "S3CRET\r\nX-Injected: 1")]
    [InlineData("X-Default\r\nX-Injected", "S3CRET")]
    public void A_default_header_that_leaves_its_line_is_refused_by_the_constructor(string name, string value)
    {
        var handler = new DisposeProbe();
        var options = new RestClientOptions();
        options.DefaultHeaders[name] = value;

        var error = Assert.Throws<ArgumentException>(() =>
        {
            using var client = new RestClient(options, TimeProvider.System, handler);
        });

        Assert.Contains("X-Default", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("S3CRET", error.Message, StringComparison.Ordinal);
        Assert.True(handler.IsDisposed);
    }

    [Theory]
    [InlineData("Content-Type", "application/vnd.test+json")]
    [InlineData("content-type", "application/vnd.test+json")]
    [InlineData("Content-Language", "de")]
    [InlineData("Content-Encoding", "gzip")]
    [InlineData("Content-Disposition", "attachment")]
    public async Task A_header_of_the_body_goes_to_the_body_and_replaces_its_own(string name, string value)
    {
        var sent = new SentRequests();
        using var client = ScriptedHandler.Client(new ScriptedHandler(sent.Answer(HttpStatusCode.OK)));

        await client.Post("x").WithStringBody("body", "text/plain").AddHeader(name, value).ExecuteAsync();

        var request = Assert.Single(sent.All);
        Assert.Equal(value, request.Headers[name]);
        Assert.Equal("body", request.Body);
    }

    [Fact]
    public async Task A_header_of_the_body_is_left_out_without_a_body()
    {
        var sent = new SentRequests();
        using var client = ScriptedHandler.Client(new ScriptedHandler(sent.Answer(HttpStatusCode.OK)));

        var response = await client.Get("x").AddHeader("Content-Type", "text/plain").ExecuteAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var request = Assert.Single(sent.All);
        Assert.False(request.Headers.ContainsKey("Content-Type"));
        Assert.Null(request.Body);
    }

    [Fact]
    public async Task The_body_gives_its_own_length()
    {
        await using var server = new LoopbackServer(async connection =>
        {
            var head = await connection.ReadRequestHeadAsync();
            var body = await connection.ReadBodyAsync(head!);
            await connection.SendAsync(LoopbackServer.Response(200, $"{body.Length}"));
            connection.Close();
        });
        using var client = new RestClient();

        var response = await client.Post(server.Url).WithStringBody("body").AddHeader("Content-Length", "2").ExecuteAsync();

        Assert.Equal("4", response.Content);
    }

    [Theory]
    [InlineData("bad name", true)]
    [InlineData("bad name", false)]
    [InlineData("bad:name", true)]
    [InlineData("", true)]
    [InlineData("", false)]
    public async Task A_name_that_is_no_header_name_is_dropped(string name, bool hasBody)
    {
        var sent = new SentRequests();
        using var client = ScriptedHandler.Client(new ScriptedHandler(sent.Answer(HttpStatusCode.OK)));
        var request = new RestRequest(HttpMethod.Post, "x")
        {
            Headers = new Dictionary<string, string> { [name] = "dropped", ["X-Good"] = "kept" },
            BodyBytes = hasBody ? "body"u8.ToArray() : null,
        };

        var response = await client.ExecuteAsync(request);

        Assert.True(response.IsSuccessful);
        var arrived = Assert.Single(sent.All);
        Assert.Equal("kept", arrived.Headers["X-Good"]);
        Assert.DoesNotContain("dropped", arrived.Headers.Values);
        Assert.Equal(hasBody ? "body" : null, arrived.Body);
    }

    [Theory]
    [InlineData("multipart/mixed", "multipart/mixed; boundary=given")]
    [InlineData("multipart/mixed; boundary=\"\"", "multipart/mixed; boundary=given")]
    [InlineData("text/plain; boundary=own", "multipart/mixed; boundary=given")]
    public async Task A_given_type_replaces_one_that_has_no_boundary_of_parts(string own, string given)
    {
        var sent = new SentRequests();
        using var client = ScriptedHandler.Client(new ScriptedHandler(sent.Answer(HttpStatusCode.OK)));

        await client.Post("x").WithStringBody("body", own).AddHeader("Content-Type", given).ExecuteAsync();

        Assert.Equal(given, Assert.Single(sent.All).Headers["Content-Type"]);
    }

    [Fact]
    public async Task A_header_of_a_body_among_the_default_headers_is_ignored()
    {
        var sent = new SentRequests();
        using var client = ScriptedHandler.Client(
            new ScriptedHandler(sent.Answer(HttpStatusCode.OK), sent.Answer(HttpStatusCode.OK)),
            o => o.DefaultHeaders["Content-Type"] = "application/xml"
        );

        await client.Get("x").ExecuteAsync();
        await client.Post("x").WithStringBody("body", "text/plain").ExecuteAsync();

        Assert.False(sent.All[0].Headers.ContainsKey("Content-Type"));
        Assert.Equal("text/plain", sent.All[1].Headers["Content-Type"]);
    }

    [Fact]
    public async Task A_body_without_a_type_is_sent_without_one()
    {
        var sent = new SentRequests();
        using var client = ScriptedHandler.Client(new ScriptedHandler(sent.Answer(HttpStatusCode.OK)));

        await client.ExecuteAsync(new RestRequest(HttpMethod.Post, "x") { BodyBytes = "body"u8.ToArray() });

        var request = Assert.Single(sent.All);
        Assert.Equal("body", request.Body);
        Assert.False(request.Headers.ContainsKey("Content-Type"));
    }

    [Theory]
    [InlineData("User-Agent")]
    [InlineData("user-agent")]
    public async Task A_default_user_agent_replaces_that_of_the_options(string name)
    {
        var sent = new SentRequests();
        using var client = ScriptedHandler.Client(
            new ScriptedHandler(sent.Answer(HttpStatusCode.OK)),
            o =>
            {
                o.UserAgent = "Options/1.0";
                o.DefaultHeaders[name] = "Default/2.0";
            }
        );

        await client.Get("x").ExecuteAsync();

        Assert.Equal("Default/2.0", Assert.Single(sent.All).Headers["User-Agent"]);
    }

    [Fact]
    public async Task The_user_agent_of_the_options_is_sent_otherwise()
    {
        var sent = new SentRequests();
        using var client = ScriptedHandler.Client(
            new ScriptedHandler(sent.Answer(HttpStatusCode.OK)),
            o => o.UserAgent = "Options/1.0"
        );

        await client.Get("x").ExecuteAsync();

        Assert.Equal("Options/1.0", Assert.Single(sent.All).Headers["User-Agent"]);
    }

    [Fact]
    public async Task A_header_is_sent_once_whatever_case_it_was_set_in()
    {
        var sent = new SentRequests();
        using var client = ScriptedHandler.Client(new ScriptedHandler(sent.Answer(HttpStatusCode.OK)));

        await client.Get("x").AddHeader("accept", "text/csv").AcceptJson().ExecuteAsync();

        Assert.Equal("application/json", Assert.Single(sent.All).Headers["Accept"]);
    }

    [Fact]
    public void The_headers_of_a_request_compare_their_names_without_case()
    {
        using var client = new RestClient();
        var built = client.Get("x").AddHeader("X-One", "1").Build();
        var made = new RestRequest(HttpMethod.Get, "x");
        made.Headers["X-One"] = "1";

        Assert.Equal("1", built.Headers["x-one"]);
        Assert.Equal("1", made.Headers["x-one"]);
    }

    private sealed class HeaderMiddleware(string name, string value) : IRequestMiddleware
    {
        public ValueTask ProcessAsync(HttpRequestMessage request)
        {
            request.Headers.TryAddWithoutValidation(name, value);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class DisposeProbe : HttpMessageHandler
    {
        public bool IsDisposed { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Nothing may be sent.");

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }
}
