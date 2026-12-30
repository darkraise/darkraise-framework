using System.Net;
using Darkraise.Logging;
using Darkraise.Net.Http;
using Darkraise.Net.Http.Auth;
using Darkraise.Net.Http.Middleware;

namespace Darkraise.Tests.Net.Http.Middleware;

public sealed class LoggingMiddlewareTests
{
    [Fact]
    public async Task A_request_and_its_response_are_a_line_each()
    {
        var lines = await LinesAsync("https://h.test/x?page=2");

        Assert.Equal(["HTTP GET https://h.test/x?page=2", "HTTP 200 OK <- GET https://h.test/x?page=2"], lines);
    }

    [Theory]
    [InlineData("api_key")]
    [InlineData("apikey")]
    [InlineData("access_token")]
    [InlineData("auth")]
    [InlineData("key")]
    [InlineData("password")]
    [InlineData("secret")]
    [InlineData("sig")]
    [InlineData("signature")]
    [InlineData("token")]
    [InlineData("pwd")]
    [InlineData("KEY")]
    [InlineData("api-key")]
    [InlineData("client_secret")]
    [InlineData("client%5Fsecret")]
    [InlineData("refresh_token")]
    [InlineData("idToken")]
    [InlineData("X-Amz-Signature")]
    [InlineData("X-Amz-Credential")]
    [InlineData("tok%65n")]
    public async Task The_value_of_a_credential_is_masked(string name)
    {
        var lines = await LinesAsync($"https://h.test/x?first=1&{name}=S3CRET&page=2");

        Assert.Equal(2, lines.Count);
        Assert.All(
            lines,
            line =>
            {
                Assert.DoesNotContain("S3CRET", line, StringComparison.Ordinal);
                Assert.StartsWith("https://h.test/x?first=1&", Url(line), StringComparison.Ordinal);
                Assert.EndsWith("=[REDACTED]&page=2", line, StringComparison.Ordinal);
            }
        );
    }

    [Theory]
    [InlineData("monkey")]
    [InlineData("design")]
    [InlineData("page")]
    [InlineData("author")]
    [InlineData("keyword")]
    public async Task The_value_of_another_parameter_stays(string name)
    {
        var url = $"https://h.test/x?{name}=value";

        Assert.Equal([url, url], (await LinesAsync(url)).Select(Url));
    }

    [Theory]
    [InlineData("https://bot-api.example/bot123:AA/getMe", "https://bot-api.example/bot[REDACTED]/getMe")]
    [InlineData("https://h.test/file/bot123:AA/a.png", "https://h.test/file/bot[REDACTED]/a.png")]
    [InlineData("https://h.test/bot123:AA", "https://h.test/bot[REDACTED]")]
    [InlineData("https://h.test/bot1/bot2", "https://h.test/bot[REDACTED]/bot[REDACTED]")]
    [InlineData("https://h.test/bot123:AA?next=/bot9", "https://h.test/bot[REDACTED]?next=/bot9")]
    [InlineData("https://h.test/bot/robot1", "https://h.test/bot/robot1")]
    [InlineData("https://user:S3CRET@h.test/x", "https://[REDACTED]@h.test/x")]
    [InlineData("https://S3CRET@h.test:81", "https://[REDACTED]@h.test:81/")]
    [InlineData("https://h.test/a@b", "https://h.test/a@b")]
    [InlineData("https://h.test/x?token=S3CRET#part", "https://h.test/x?token=[REDACTED]#part")]
    [InlineData("https://h.test/x?token=a=b", "https://h.test/x?token=[REDACTED]")]
    [InlineData("https://h.test/x?token=&page", "https://h.test/x?token=[REDACTED]&page")]
    [InlineData("https://h.test/x?", "https://h.test/x?")]
    [InlineData("https://h.test/x#", "https://h.test/x#")]
    [InlineData("https://h.test/cb#access_token=S3CRET&state=1", "https://h.test/cb#access_token=[REDACTED]&state=1")]
    [InlineData("https://h.test/x?page=2#/list?token=S3CRET", "https://h.test/x?page=2#/list?token=[REDACTED]")]
    [InlineData("https://h.test/x?next=https://user@h.test/", "https://h.test/x?next=https://user@h.test/")]
    public async Task Only_the_part_that_is_a_credential_is_masked(string url, string logged)
    {
        Assert.Equal([logged, logged], (await LinesAsync(url)).Select(Url));
    }

    [Fact]
    public async Task A_relative_url_is_masked_too()
    {
        var logger = new RecordingLogger();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/bot123:AA/x?token=S3CRET", UriKind.Relative));

        await new MiddlewarePipeline().AddRequest(new LoggingMiddleware(logger)).ProcessRequestAsync(request);

        Assert.Equal(["HTTP GET /bot[REDACTED]/x?token=[REDACTED]"], logger.Lines);
    }

    [Theory]
    [InlineData("appid", "appid")]
    [InlineData("my id", "my%20id")]
    [InlineData("a+b", "a%2Bb")]
    public async Task The_parameter_an_api_key_authenticator_adds_is_masked(string name, string escaped)
    {
        var sent = new SentRequests();
        var logger = new RecordingLogger();
        var logging = new LoggingMiddleware(logger);
        using var client = ScriptedHandler.Client(
            new ScriptedHandler(sent.Answer(HttpStatusCode.OK)),
            o => o.Authenticator = new ApiKeyAuthenticator(name, "S3CRET", ApiKeyLocation.QueryString)
        );
        client.Middleware.AddRequest(logging).AddResponse(logging);

        await client.Get("x").AddQueryParameter("q", "1").ExecuteAsync();

        Assert.Equal($"http://stub.test/x?q=1&{escaped}=S3CRET", Assert.Single(sent.All).Url);
        Assert.Equal(
            ["HTTP GET http://stub.test/x?q=1", $"HTTP 200 OK <- GET http://stub.test/x?q=1&{escaped}=[REDACTED]"],
            logger.Lines
        );
    }

    // OAuth's implicit flow answers with a redirect whose fragment holds the token.
    [Fact]
    public async Task What_a_redirect_leads_to_is_masked_too()
    {
        var logger = new RecordingLogger();
        await using var server = new LoopbackServer(async connection =>
        {
            var head = await connection.ReadRequestHeadAsync();
            await connection.SendAsync(
                head!.StartsWith("GET /start?", StringComparison.Ordinal)
                    ? LoopbackServer.Response(302, "", "Location: /landing?code_token=S3CRET#access_token=S3CRET")
                    : LoopbackServer.Response(200, "ok")
            );
            connection.Close();
        });
        using var client = new RestClient(
            new RestClientOptions { Authenticator = new ApiKeyAuthenticator("appid", "S3CRET", ApiKeyLocation.QueryString) }
        );
        client.Middleware.AddResponse(new LoggingMiddleware(logger));

        var response = await client.Get($"{server.Url}start").ExecuteAsync();

        Assert.Equal("ok", response.Content);
        Assert.Equal([$"HTTP 200 OK <- GET {server.Url}landing?code_token=[REDACTED]#access_token=[REDACTED]"], logger.Lines);
    }

    [Fact]
    public async Task Nothing_is_logged_when_the_level_is_off()
    {
        Assert.Empty(await LinesAsync("https://h.test/x", LogLevel.Information));
    }

    private static string Url(string line) => line[(line.LastIndexOf(' ') + 1)..];

    private static async Task<IReadOnlyList<string>> LinesAsync(string url, LogLevel minimum = LogLevel.Debug)
    {
        var logger = new RecordingLogger(minimum);
        var logging = new LoggingMiddleware(logger);
        var pipeline = new MiddlewarePipeline().AddRequest(logging).AddResponse(logging);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using var response = new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request };

        await pipeline.ProcessRequestAsync(request);
        await pipeline.ProcessResponseAsync(response);
        return logger.Lines;
    }

    private sealed class RecordingLogger(LogLevel minimum = LogLevel.Debug) : ISimpleLogger
    {
        private readonly List<string> _lines = [];

        public IReadOnlyList<string> Lines => _lines;

        public string CategoryName => "test";

        public bool IsEnabled(LogLevel level) => level >= minimum;

        public void Log(LogLevel level, string message, Exception? exception = null) => _lines.Add(message);

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => _lines.Add(message);

        public void Log(LogEvent logEvent) => _lines.Add(logEvent.RenderedMessage);
    }
}
