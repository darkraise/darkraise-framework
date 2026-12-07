using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Mail;
using System.Net.NetworkInformation;
using System.Text;
using Darkraise.Mailing;
using Darkraise.Net.Http;
using Darkraise.Net.Http.Middleware;
using Darkraise.Net.Http.Retry;
using Darkraise.Net.ProxyProviders;
using Darkraise.Net.Watching;
using Darkraise.RateLimitation;
using Darkraise.Telegram;
using Darkraise.Telegram.Keyboards;
using Darkraise.Telegram.Models;
using Darkraise.Telegram.Polling;
using Darkraise.Tests.Mailing;
using Darkraise.Tests.Net;
using Darkraise.Tests.Net.Http;

namespace Darkraise.Tests.Acceptance;

public sealed class NetMailingApiDefectsAcceptanceTests
{
    private const HttpStatusCode NoResponse = 0;

    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(10);

    #region Retries (D20)

    private static RetryOptions Policy() =>
        new()
        {
            MaxRetries = 3,
            BaseDelay = TimeSpan.FromMilliseconds(1),
            MaxDelay = TimeSpan.FromMilliseconds(5),
        };

    private static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Step(string name) =>
        name switch
        {
            "Stall" => ScriptedHandler.Stall(),
            _ when int.TryParse(name, out var code) => ScriptedHandler.Respond((HttpStatusCode)code),
            _ => ScriptedHandler.Fail(Enum.Parse<HttpRequestError>(name)),
        };

    private static ScriptedHandler Script(string steps) => new(steps.Split(',').Select(Step).ToArray());

    private static RestRequest Request(string method, bool stalls = false) =>
        new(new HttpMethod(method), "r") { Timeout = stalls ? TimeSpan.FromMilliseconds(300) : null };

    [Theory]
    [InlineData("GET", "503")]
    [InlineData("GET", "ResponseEnded")]
    [InlineData("GET", "Stall")]
    [InlineData("HEAD", "503")]
    [InlineData("HEAD", "ResponseEnded")]
    [InlineData("HEAD", "Stall")]
    [InlineData("PUT", "503")]
    [InlineData("PUT", "ResponseEnded")]
    [InlineData("PUT", "Stall")]
    [InlineData("DELETE", "503")]
    [InlineData("DELETE", "ResponseEnded")]
    [InlineData("DELETE", "Stall")]
    public async Task a1_idempotent_requests_are_sent_three_times(string method, string failure)
    {
        var handler = Script($"{failure},{failure},200");
        using var client = ScriptedHandler.Client(handler, o => o.Retry = Policy());

        var response = await client.ExecuteAsync(Request(method, failure == "Stall"));

        Assert.Equal(3, handler.Calls);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task a1_a_GET_through_OpenResponseAsync_is_sent_three_times()
    {
        var handler = Script("503,503,200");
        using var client = ScriptedHandler.Client(handler, o => o.Retry = Policy());

        await using var response = await client.OpenResponseAsync(Request("GET"));

        Assert.Equal(3, handler.Calls);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("POST", "503")]
    [InlineData("POST", "408")]
    [InlineData("POST", "ResponseEnded")]
    [InlineData("POST", "Unknown")]
    [InlineData("POST", "Stall")]
    [InlineData("PATCH", "503")]
    [InlineData("PATCH", "408")]
    [InlineData("PATCH", "ResponseEnded")]
    [InlineData("PATCH", "Unknown")]
    [InlineData("PATCH", "Stall")]
    public async Task a2_POST_and_PATCH_are_sent_once_after_a_possible_send(string method, string first)
    {
        var handler = Script($"{first},200");
        using var client = ScriptedHandler.Client(handler, o => o.Retry = Policy());

        var response = await client.ExecuteAsync(Request(method, first == "Stall"));

        Assert.Equal(1, handler.Calls);
        if (int.TryParse(first, out var status))
        {
            Assert.Equal((HttpStatusCode)status, response.StatusCode);
            return;
        }

        Assert.False(response.IsSuccessful);
        Assert.NotNull(response.ErrorException);
        if (first == "Stall")
            Assert.IsAssignableFrom<OperationCanceledException>(response.ErrorException);
        else
            Assert.Equal(
                Enum.Parse<HttpRequestError>(first),
                Assert.IsType<HttpRequestException>(response.ErrorException).HttpRequestError
            );
    }

    [Fact]
    public async Task a2_a_POST_through_OpenResponseAsync_is_sent_once_and_the_503_is_returned()
    {
        var handler = Script("503,200");
        using var client = ScriptedHandler.Client(handler, o => o.Retry = Policy());

        await using var response = await client.OpenResponseAsync(Request("POST"));

        Assert.Equal(1, handler.Calls);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Theory]
    [InlineData("429,429,200")]
    [InlineData("ConnectionError,ConnectionError,200")]
    [InlineData("NameResolutionError,NameResolutionError,200")]
    public async Task a3_POST_is_sent_three_times_when_the_outcome_proves_it_did_nothing(string script)
    {
        var handler = Script(script);
        using var client = ScriptedHandler.Client(handler, o => o.Retry = Policy());

        var response = await client.ExecuteAsync(Request("POST"));

        Assert.Equal(3, handler.Calls);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task a4_a_POST_marked_safe_to_retry_is_sent_three_times()
    {
        var handler = Script("503,503,200");
        using var client = ScriptedHandler.Client(handler, o => o.Retry = Policy());

        var response = await client.Post("r").WithSafeToRetry().ExecuteAsync();

        Assert.Equal(3, handler.Calls);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task a4_a_GET_marked_unsafe_is_sent_once_on_503_and_replayed_on_429()
    {
        var once = Script("503,200");
        using (var client = ScriptedHandler.Client(once, o => o.Retry = Policy()))
        {
            var response = await client.Get("r").WithSafeToRetry(false).ExecuteAsync();

            Assert.Equal(1, once.Calls);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        }

        var replayed = Script("429,200");
        using (var client = ScriptedHandler.Client(replayed, o => o.Retry = Policy()))
        {
            var response = await client.Get("r").WithSafeToRetry(false).ExecuteAsync();

            Assert.Equal(2, replayed.Calls);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Theory]
    [InlineData("GET", "502", 2)]
    [InlineData("GET", "503", 1)]
    [InlineData("POST", "502", 1)]
    [InlineData("POST", "429", 1)]
    public async Task a5_a_custom_predicate_decides_what_is_retryable(string method, string first, int expectedCalls)
    {
        var handler = Script($"{first},200");
        using var client = ScriptedHandler.Client(
            handler,
            o =>
            {
                o.Retry = Policy();
                o.Retry.ShouldRetry = r => r.StatusCode == HttpStatusCode.BadGateway;
            }
        );

        await client.ExecuteAsync(Request(method));

        Assert.Equal(expectedCalls, handler.Calls);
    }

    [Theory]
    [InlineData("getUpdates", 503, 2)]
    [InlineData("getMe", 503, 2)]
    [InlineData("getFile", 503, 2)]
    [InlineData("sendMessage", 503, 1)]
    [InlineData("sendMessage", 429, 2)]
    public async Task a6_telegram_replays_get_methods_and_sends_once(string method, int firstStatus, int expectedRequests)
    {
        var requestLines = new ConcurrentQueue<string>();
        var result = method switch
        {
            "getUpdates" => "[]",
            "getMe" => """{"id":1,"is_bot":true,"first_name":"b"}""",
            "getFile" => """{"file_id":"f","file_unique_id":"u"}""",
            _ => """{"message_id":1,"date":0,"chat":{"id":1,"type":"private"}}""",
        };
        await using var server = new LoopbackServer(async connection =>
        {
            var head = await connection.ReadRequestHeadAsync();
            if (head is null)
                return;

            await connection.ReadBodyAsync(head);
            requestLines.Enqueue(head.Split("\r\n")[0]);
            var first = requestLines.Count == 1;
            var json = first
                ? $$"""{"ok":false,"error_code":{{firstStatus}},"description":"x"}"""
                : $$"""{"ok":true,"result":{{result}}}""";
            await connection.SendAsync(
                LoopbackServer.Response(first ? firstStatus : 200, json, "Content-Type: application/json")
            );
            connection.Close();
        });
        using var bot = new TelegramBotClient(
            new TelegramBotOptions
            {
                BaseApiUrl = server.Url,
                BotToken = "t",
                Retry = Policy(),
            }
        );

        try
        {
            switch (method)
            {
                case "getUpdates":
                    await bot.GetUpdatesAsync();
                    break;
                case "getMe":
                    await bot.GetMeAsync();
                    break;
                case "getFile":
                    await bot.GetFileAsync("f");
                    break;
                default:
                    await bot.SendMessageAsync(1, "hi");
                    break;
            }
        }
        catch (Exception) when (expectedRequests == 1) { }

        Assert.Equal(expectedRequests, requestLines.Count);
        Assert.All(requestLines, line => Assert.EndsWith($"/{method} HTTP/1.1", line));
    }

    #endregion

    #region Transport failures and the cap (D21)

    private static byte[] Latin1(string text) => Encoding.Latin1.GetBytes(text);

    private static LoopbackServer Serve(Func<string, byte[]> respond) =>
        new(async connection =>
        {
            var head = await connection.ReadRequestHeadAsync();
            if (head is null)
                return;

            await connection.ReadBodyAsync(head);
            await connection.SendAsync(respond(head.Split("\r\n")[0]));
            connection.Close();
        });

    private static RestClient ClientFor(LoopbackServer server, Action<RestClientOptions>? configure = null)
    {
        var options = new RestClientOptions { BaseUrl = new Uri(server.Url) };
        configure?.Invoke(options);
        return new RestClient(options);
    }

    private static void AssertNoCompleteResponse(RestResponse response)
    {
        Assert.Equal(NoResponse, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.False(response.IsSuccessful);
        Assert.True(response.ErrorException is HttpRequestException or OperationCanceledException);
    }

    [Fact]
    public async Task a7_a_closed_port_gives_status_0()
    {
        var options = new RestClientOptions { BaseUrl = new Uri($"http://127.0.0.1:{LoopbackServer.UnusedPort()}/") };
        using var client = new RestClient(options);

        var response = await client.ExecuteAsync(new RestRequest(HttpMethod.Get, "r"));

        AssertNoCompleteResponse(response);
        Assert.IsType<HttpRequestException>(response.ErrorException);

        var typed = await client.ExecuteAsync<string>(new RestRequest(HttpMethod.Get, "r"));
        AssertNoCompleteResponse(typed);
        Assert.Null(typed.Data);
    }

    [Fact]
    public async Task a7_a_timeout_gives_status_0()
    {
        var handler = new ScriptedHandler(ScriptedHandler.Stall(), ScriptedHandler.Stall());
        using var client = ScriptedHandler.Client(handler, o => o.Timeout = TimeSpan.FromMilliseconds(150));

        var response = await client.ExecuteAsync(new RestRequest(HttpMethod.Get, "r"));
        AssertNoCompleteResponse(response);

        var typed = await client.ExecuteAsync<string>(new RestRequest(HttpMethod.Get, "r"));
        AssertNoCompleteResponse(typed);
        Assert.Null(typed.Data);
    }

    [Fact]
    public async Task a7_a_body_that_stalls_past_the_deadline_gives_status_0()
    {
        await using var server = new LoopbackServer(async connection =>
        {
            if (await connection.ReadRequestHeadAsync() is null)
                return;

            await connection.SendAsync("HTTP/1.1 200 OK\r\nContent-Length: 100\r\n\r\nabc");
            await connection.ReadLineAsync();
        });
        using var client = ClientFor(server, o => o.Timeout = TimeSpan.FromMilliseconds(500));

        var response = await client.ExecuteAsync(new RestRequest(HttpMethod.Get, "r"));
        AssertNoCompleteResponse(response);

        var typed = await client.ExecuteAsync<string>(new RestRequest(HttpMethod.Get, "r"));
        AssertNoCompleteResponse(typed);
        Assert.Null(typed.Data);
    }

    [Fact]
    public async Task a7_a_server_answer_of_500_keeps_its_status()
    {
        var handler = new ScriptedHandler(ScriptedHandler.Respond(HttpStatusCode.InternalServerError, new StringContent("oops")));
        using var client = ScriptedHandler.Client(handler);

        var response = await client.ExecuteAsync(new RestRequest(HttpMethod.Get, "r"));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Null(response.ErrorException);
        Assert.False(response.IsSuccessful);
    }

    [Fact]
    public async Task a8_a_cancelled_caller_token_still_throws()
    {
        var handler = new ScriptedHandler(ScriptedHandler.Stall(), ScriptedHandler.Stall());
        using var client = ScriptedHandler.Client(handler);

        using var already = new CancellationTokenSource();
        await already.CancelAsync();
        var first = await Record.ExceptionAsync(() => client.ExecuteAsync(new RestRequest(HttpMethod.Get, "r"), already.Token));
        Assert.IsAssignableFrom<OperationCanceledException>(first);

        using var later = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        var second = await Record.ExceptionAsync(() => client.ExecuteAsync(new RestRequest(HttpMethod.Get, "r"), later.Token));
        Assert.IsAssignableFrom<OperationCanceledException>(second);
    }

    private static HttpResponseMessage OverCap(HttpContent content)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        response.Headers.Add("X-Test", "1");
        return response;
    }

    [Theory]
    [InlineData("with-content-length")]
    [InlineData("without-content-length")]
    public async Task a9_a_body_over_the_cap_is_refused_and_keeps_status_and_headers(string row)
    {
        var handler = new ScriptedHandler(
            (_, _) =>
                Task.FromResult(
                    OverCap(
                        row == "with-content-length"
                            ? new ByteArrayContent(new byte[4096])
                            : new StreamContent(new ForwardOnlyStream(4096))
                    )
                )
        );
        using var client = ScriptedHandler.Client(
            handler,
            o =>
            {
                o.MaxResponseBytes = 1024;
                o.Retry = Policy();
            }
        );

        var response = await client.ExecuteAsync(new RestRequest(HttpMethod.Get, "r"));

        Assert.Equal(1, handler.Calls);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.ContainsKey("X-Test"));
        Assert.NotNull(response.ResponseUri);
        Assert.Null(response.Content);
        Assert.Null(response.RawBytes);
        Assert.False(response.IsSuccessful);
        var error = Assert.IsType<HttpRequestException>(response.ErrorException);
        Assert.Equal(HttpRequestError.ConfigurationLimitExceeded, error.HttpRequestError);
    }

    [Fact]
    public async Task a9_a_body_exactly_at_the_cap_is_returned_whole()
    {
        var handler = new ScriptedHandler((_, _) => Task.FromResult(OverCap(new ByteArrayContent(new byte[1024]))));
        using var client = ScriptedHandler.Client(handler, o => o.MaxResponseBytes = 1024);

        var response = await client.ExecuteAsync(new RestRequest(HttpMethod.Get, "r"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(response.ErrorException);
        Assert.Equal(1024, response.RawBytes?.Length);
    }

    [Fact]
    public async Task a9_a_HEAD_response_declaring_a_large_length_is_not_capped()
    {
        var handler = new ScriptedHandler(
            (_, _) =>
            {
                var content = new ByteArrayContent([]);
                content.Headers.ContentLength = 4096;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
            }
        );
        using var client = ScriptedHandler.Client(handler, o => o.MaxResponseBytes = 1024);

        var response = await client.ExecuteAsync(new RestRequest(HttpMethod.Head, "r"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.IsSuccessful);
        Assert.Null(response.ErrorException);
    }

    private static byte[] Gzip(byte[] data)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.SmallestSize))
            gzip.Write(data);
        return output.ToArray();
    }

    [Fact]
    public async Task a10_a_gzip_body_that_decompresses_over_the_cap_is_refused_but_streams_deliver_it()
    {
        var plain = new byte[1024 * 1024];
        Array.Fill(plain, (byte)'a');
        var compressed = Gzip(plain);
        Assert.True(compressed.Length < 4096);
        await using var server = Serve(_ => LoopbackServer.Response(200, compressed, "Content-Encoding: gzip"));
        using var client = ClientFor(server, o => o.MaxResponseBytes = 65_536);

        var response = await client.ExecuteAsync(new RestRequest(HttpMethod.Get, "r"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(response.Content);
        Assert.Null(response.RawBytes);
        Assert.False(response.IsSuccessful);
        Assert.Equal(
            HttpRequestError.ConfigurationLimitExceeded,
            Assert.IsType<HttpRequestException>(response.ErrorException).HttpRequestError
        );

        using var opened = new MemoryStream();
        await using (var open = await client.OpenResponseAsync(new RestRequest(HttpMethod.Get, "r")))
            await open.Content.CopyToAsync(opened);
        Assert.Equal(plain.Length, opened.Length);

        using var downloaded = new MemoryStream();
        await using (var stream = await client.DownloadStreamAsync(new RestRequest(HttpMethod.Get, "r")))
            await stream.CopyToAsync(downloaded);
        Assert.Equal(plain.Length, downloaded.Length);
    }

    [Fact]
    public async Task a10_a_503_over_the_cap_is_retried_and_the_200_within_it_is_returned()
    {
        var handler = new ScriptedHandler(
            ScriptedHandler.Respond(HttpStatusCode.ServiceUnavailable, new ByteArrayContent(new byte[100_000])),
            ScriptedHandler.Respond(HttpStatusCode.OK, new ByteArrayContent(new byte[10]))
        );
        using var client = ScriptedHandler.Client(
            handler,
            o =>
            {
                o.MaxResponseBytes = 65_536;
                o.Retry = Policy();
            }
        );

        var response = await client.ExecuteAsync(new RestRequest(HttpMethod.Get, "r"));

        Assert.Equal(2, handler.Calls);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(10, response.RawBytes?.Length);
    }

    [Fact]
    public void a11_MaxResponseBytes_defaults_to_64_MiB_and_is_validated()
    {
        Assert.Equal(67_108_864L, new RestClientOptions().MaxResponseBytes);

        foreach (var invalid in new[] { 0L, -1L, int.MaxValue + 1L })
            Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                using var client = new RestClient(new RestClientOptions { MaxResponseBytes = invalid });
            });

        using var largest = new RestClient(new RestClientOptions { MaxResponseBytes = int.MaxValue });
        using var smallest = new RestClient(new RestClientOptions { MaxResponseBytes = 1 });
    }

    #endregion

    #region Connection lifetime (D22)

    [Fact]
    public void a12_the_handler_carries_the_lifetime_and_the_other_options()
    {
        Assert.Equal(TimeSpan.FromMinutes(2), new RestClientOptions().PooledConnectionLifetime);
        Assert.Equal(TimeSpan.FromMinutes(2), RestClient.CreateHandler(new RestClientOptions()).PooledConnectionLifetime);
        Assert.Equal(
            TimeSpan.FromSeconds(7),
            RestClient
                .CreateHandler(new RestClientOptions { PooledConnectionLifetime = TimeSpan.FromSeconds(7) })
                .PooledConnectionLifetime
        );
        Assert.Equal(
            Timeout.InfiniteTimeSpan,
            RestClient
                .CreateHandler(new RestClientOptions { PooledConnectionLifetime = Timeout.InfiniteTimeSpan })
                .PooledConnectionLifetime
        );

        var proxy = new WebProxy("http://127.0.0.1:9");
        var withProxy = RestClient.CreateHandler(new RestClientOptions { Proxy = proxy });
        Assert.Same(proxy, withProxy.Proxy);
        Assert.True(withProxy.UseProxy);

        var noRedirect = RestClient.CreateHandler(new RestClientOptions { FollowRedirects = false });
        Assert.False(noRedirect.AllowAutoRedirect);

        var limited = RestClient.CreateHandler(new RestClientOptions { FollowRedirects = true, MaxRedirects = 3 });
        Assert.True(limited.AllowAutoRedirect);
        Assert.Equal(3, limited.MaxAutomaticRedirections);

        Assert.Equal(
            DecompressionMethods.All,
            RestClient.CreateHandler(new RestClientOptions { AutoDecompress = true }).AutomaticDecompression
        );
        Assert.Equal(
            DecompressionMethods.None,
            RestClient.CreateHandler(new RestClientOptions { AutoDecompress = false }).AutomaticDecompression
        );
    }

    [Fact]
    public void a12_the_proxy_providers_shared_handler_has_a_lifetime_and_no_proxy()
    {
        Assert.Equal(TimeSpan.FromMinutes(2), HttpProxyProviderBase.SharedHandler.PooledConnectionLifetime);
        Assert.False(HttpProxyProviderBase.SharedHandler.UseProxy);
    }

    [Fact]
    public async Task a13_a_default_client_still_gets_posts_redirects_and_gzip()
    {
        await using var server = Serve(line =>
            line switch
            {
                _ when line.StartsWith("GET /plain ", StringComparison.Ordinal) => Latin1(LoopbackServer.Response(200, "hello")),
                _ when line.StartsWith("POST /post ", StringComparison.Ordinal) => Latin1(LoopbackServer.Response(200, "posted")),
                _ when line.StartsWith("GET /redirect ", StringComparison.Ordinal) => Latin1(
                    LoopbackServer.Response(302, "", "Location: /plain")
                ),
                _ when line.StartsWith("GET /gzip ", StringComparison.Ordinal) => LoopbackServer.Response(
                    200,
                    Gzip(Encoding.UTF8.GetBytes("compressed text")),
                    "Content-Encoding: gzip"
                ),
                _ => Latin1(LoopbackServer.Response(404, "none")),
            }
        );
        using var client = ClientFor(server);

        var get = await client.ExecuteAsync(new RestRequest(HttpMethod.Get, "plain"));
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Equal("hello", get.Content);

        var post = await client.ExecuteAsync(
            new RestRequest(HttpMethod.Post, "post") { BodyBytes = "abc"u8.ToArray(), BodyContentType = "text/plain" }
        );
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        Assert.Equal("posted", post.Content);

        var redirected = await client.ExecuteAsync(new RestRequest(HttpMethod.Get, "redirect"));
        Assert.Equal(HttpStatusCode.OK, redirected.StatusCode);
        Assert.Equal("hello", redirected.Content);

        var gzip = await client.ExecuteAsync(new RestRequest(HttpMethod.Get, "gzip"));
        Assert.Equal(HttpStatusCode.OK, gzip.StatusCode);
        Assert.Equal("compressed text", gzip.Content);
    }

    #endregion

    #region PingWatcher (D23, row 12)

    private static readonly Func<string, CancellationToken, Task<PingProbe>> SuccessfulPing = (_, _) =>
        Task.FromResult(new PingProbe(IPStatus.Success, IPAddress.Loopback, 1));

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Guard;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("The condition did not become true.");

            await Task.Delay(10);
        }
    }

    private static async Task SettleAsync(Task task)
    {
        await Task.WhenAny(task, Task.Delay(Guard));
        Assert.True(task.IsCompleted);
    }

    [Fact]
    public async Task a14_Dispose_waits_for_the_loop()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watcher = new PingWatcher(
            new PingWatcherOptions { TimeoutMs = 5000, IntervalMs = 10 },
            async (_, token) =>
            {
                started.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }
                catch (OperationCanceledException)
                {
                    await Task.Delay(200, CancellationToken.None);
                    throw;
                }

                throw new InvalidOperationException("unreachable");
            }
        );
        await watcher.StartAsync("127.0.0.1");
        await started.Task.WaitAsync(Guard);
        var task = watcher.WatchTask!;

        watcher.Dispose();

        Assert.True(task.IsCompleted);
        Assert.True(task.Status is TaskStatus.RanToCompletion or TaskStatus.Canceled);
        Assert.False(watcher.IsRunning);

        var clock = Stopwatch.StartNew();
        watcher.Dispose();
        Assert.True(clock.Elapsed < TimeSpan.FromMilliseconds(500));
    }

    [Fact]
    public async Task a15_a_stopped_watcher_starts_again_and_a_disposed_one_does_not()
    {
        var watcher = new PingWatcher(new PingWatcherOptions { IntervalMs = 5, TimeoutMs = 100 }, SuccessfulPing);
        try
        {
            await watcher.StartAsync("127.0.0.1");
            await WaitUntilAsync(() => watcher.CurrentResult.PacketsReceived > 0);
            await watcher.StopAsync();
            Assert.False(watcher.IsRunning);

            await watcher.StartAsync("127.0.0.1");
            await WaitUntilAsync(() => watcher.CurrentResult.PacketsReceived > 0);
            await watcher.StopAsync();
        }
        finally
        {
            watcher.Dispose();
        }

        var thrown = await Record.ExceptionAsync(async () => await watcher.StartAsync("127.0.0.1"));
        Assert.IsType<ObjectDisposedException>(thrown);
    }

    [Theory]
    [InlineData("one-ping", "start")]
    [InlineData("one-ping", "stop")]
    [InlineData("one-ping", "dispose")]
    [InlineData("caller-cancelled", "start")]
    [InlineData("caller-cancelled", "stop")]
    [InlineData("caller-cancelled", "dispose")]
    public async Task a16_the_token_source_of_a_finished_run_is_disposed(string run, string action)
    {
        using var callerToken = new CancellationTokenSource();
        var oneShot = run == "one-ping";
        using var watcher = new PingWatcher(
            new PingWatcherOptions
            {
                ContinuousMode = !oneShot,
                IntervalMs = 10,
                TimeoutMs = 100,
            },
            oneShot
                ? SuccessfulPing
                : async (_, token) =>
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                    throw new InvalidOperationException("unreachable");
                }
        );
        await watcher.StartAsync("127.0.0.1", callerToken.Token);
        if (!oneShot)
            await callerToken.CancelAsync();
        await SettleAsync(watcher.WatchTask!);
        var finished = watcher.RunTokenSource!;

        switch (action)
        {
            case "start":
                await watcher.StartAsync("127.0.0.1");
                break;
            case "stop":
                await watcher.StopAsync();
                break;
            default:
                watcher.Dispose();
                break;
        }

        var access = Record.Exception(() =>
        {
            _ = finished.Token;
        });
        Assert.IsType<ObjectDisposedException>(access);
    }

    [Fact]
    public async Task a36_Dispose_never_throws_after_a_failed_loop_or_a_ping_that_never_ends()
    {
        var failing = new PingWatcher(new PingWatcherOptions { IntervalMs = 5, TimeoutMs = 100 }, SuccessfulPing);
        await failing.StartAsync(new PingTarget());
        await SettleAsync(failing.WatchTask!);
        Assert.True(failing.WatchTask!.IsFaulted);
        Assert.Null(Record.Exception(failing.Dispose));

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var never = new TaskCompletionSource<PingProbe>();
        var hanging = new PingWatcher(
            new PingWatcherOptions { IntervalMs = 5, TimeoutMs = 50 },
            (_, _) =>
            {
                started.TrySetResult();
                return never.Task;
            }
        );
        await hanging.StartAsync("127.0.0.1");
        await started.Task.WaitAsync(Guard);

        var clock = Stopwatch.StartNew();
        var thrown = Record.Exception(hanging.Dispose);
        clock.Stop();

        Assert.Null(thrown);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3));
        never.TrySetCanceled();
    }

    #endregion

    #region The proxy-list fetch (D23, row 10)

    [Fact]
    public async Task a17_every_provider_throws_for_an_already_cancelled_token()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        HttpProxyProviderBase[] providers =
        [
            new FreeProxyListProvider(),
            new GimmeProxyProvider(),
            new OpenProxyProvider(),
            new ProxyListProvider(),
            new ProxyScrapeProvider(),
            new PubProxyProvider(),
            new SslProxiesProvider(),
        ];
        Assert.Equal(7, providers.Length);

        foreach (var provider in providers)
        {
            var thrown = await Record.ExceptionAsync(() => provider.GetProxiesAsync(cancelled.Token));
            Assert.True(thrown is OperationCanceledException, $"{provider.Name}: {thrown?.GetType().Name ?? "no exception"}");
        }
    }

    private sealed class TrackedContent(string text) : HttpContent
    {
        public bool Disposed { get; private set; }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(Encoding.UTF8.GetBytes(text)).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = Encoding.UTF8.GetByteCount(text);
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    private sealed class StubHandler(Func<CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(cancellationToken);
    }

    [Fact]
    public async Task a18_the_fetch_returns_null_or_the_body_and_disposes_the_response()
    {
        var server = new TrackedContent("oops");
        using (
            var client = new HttpClient(
                new StubHandler(_ =>
                    Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = server })
                )
            )
        )
        {
            Assert.Null(await HttpProxyProviderBase.FetchStringAsync(client, "http://stub.test/", CancellationToken.None));
            Assert.True(server.Disposed);
        }

        using (var client = new HttpClient(new StubHandler(_ => throw new HttpRequestException("scripted"))))
            Assert.Null(await HttpProxyProviderBase.FetchStringAsync(client, "http://stub.test/", CancellationToken.None));

        using (
            var client = new HttpClient(
                new StubHandler(async token =>
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                    throw new InvalidOperationException("unreachable");
                })
            )
            {
                Timeout = TimeSpan.FromMilliseconds(100),
            }
        )
            Assert.Null(await HttpProxyProviderBase.FetchStringAsync(client, "http://stub.test/", CancellationToken.None));

        var ok = new TrackedContent("1.2.3.4:80");
        using (
            var client = new HttpClient(
                new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = ok }))
            )
        )
        {
            Assert.Equal(
                "1.2.3.4:80",
                await HttpProxyProviderBase.FetchStringAsync(client, "http://stub.test/", CancellationToken.None)
            );
            Assert.True(ok.Disposed);
        }

        using var invalid = new HttpClient(new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))));
        var thrown = await Record.ExceptionAsync(() =>
            HttpProxyProviderBase.FetchStringAsync(invalid, "not a valid url", CancellationToken.None)
        );
        Assert.NotNull(thrown);
    }

    #endregion

    #region SMTP (D24, rows 11 and 13)

    private static EmailMessage Message()
    {
        var message = new EmailMessage("Subject", "Body") { From = new MailAddress("sender@example.com") };
        message.To.Add(new MailAddress("recipient@example.com"));
        return message;
    }

    private static DefaultSmtpClient SmtpClient(ScriptedSmtpServer server, SmtpSocketType type) =>
        new(
            new SmtpOptions
            {
                Host = "127.0.0.1",
                Port = server.Port,
                SocketType = type,
                ConnectTimeout = TimeSpan.FromSeconds(5),
                ReadWriteTimeout = TimeSpan.FromSeconds(5),
            }
        );

    private static async Task StartTlsScript(LoopbackConnection connection, string startTlsReply)
    {
        await connection.SendAsync("220 test ESMTP\r\n");
        while (await connection.ReadLineAsync() is { } line)
        {
            if (line.StartsWith("EHLO", StringComparison.Ordinal))
                await connection.SendAsync("250-test\r\n250 STARTTLS\r\n");
            else if (line == "STARTTLS")
            {
                await connection.SendAsync(startTlsReply);
                return;
            }
            else
                await connection.SendAsync("500 unexpected\r\n");
        }
    }

    [Fact]
    public async Task a19_data_sent_after_the_STARTTLS_reply_fails_the_send_and_ends_the_session()
    {
        await using var server = new ScriptedSmtpServer(connection =>
            StartTlsScript(connection, "220 Ready\r\n250 injected\r\n")
        );
        using var client = SmtpClient(server, SmtpSocketType.StartTls);

        var result = await client.SendAsync(Message());
        var transcript = await server.Transcript.WaitAsync(Guard);

        Assert.False(result.Success);
        Assert.Contains("after its reply", result.RawResponse);
        Assert.EndsWith("STARTTLS\r\n", transcript);
        Assert.DoesNotContain("AUTH", transcript);
        Assert.DoesNotContain("MAIL FROM", transcript);
    }

    [Fact]
    public async Task a37_a_STARTTLS_reply_other_than_220_fails_the_send()
    {
        await using var server = new ScriptedSmtpServer(connection => StartTlsScript(connection, "250 OK\r\n"));
        using var client = SmtpClient(server, SmtpSocketType.StartTls);

        var result = await client.SendAsync(Message());
        var transcript = await server.Transcript.WaitAsync(Guard);

        Assert.False(result.Success);
        Assert.EndsWith("STARTTLS\r\n", transcript);
    }

    [Fact]
    public async Task a20_a_plain_text_message_is_delivered_in_order()
    {
        await using var server = new ScriptedSmtpServer(connection => ScriptedSmtpServer.AcceptMessageAsync(connection));
        using var client = SmtpClient(server, SmtpSocketType.PlainText);

        var message = Message();
        message.Body = "first line\r\n.second line starts with a dot\r\nlast";
        var result = await client.SendAsync(message);
        var transcript = await server.Transcript.WaitAsync(Guard);

        Assert.True(result.Success);
        var ehlo = transcript.IndexOf("EHLO", StringComparison.Ordinal);
        var mail = transcript.IndexOf("MAIL FROM:", StringComparison.Ordinal);
        var rcpt = transcript.IndexOf("RCPT TO:", StringComparison.Ordinal);
        var data = transcript.IndexOf("\r\nDATA\r\n", StringComparison.Ordinal);
        var end = transcript.IndexOf("\r\n.\r\n", StringComparison.Ordinal);
        var quit = transcript.IndexOf("QUIT", StringComparison.Ordinal);
        Assert.True(0 <= ehlo && ehlo < mail && mail < rcpt && rcpt < data && data < end && end < quit);

        var dataSection = transcript[data..end];
        Assert.DoesNotContain("\r\n.\r\n", dataSection);
        Assert.Equal("a\r\n..b\r\n", DefaultSmtpClient.DotStuff("a\r\n.b\r\n"));
    }

    [Theory]
    [InlineData("smtp.example.com\r\nX-Injected: 1")]
    [InlineData("smtp example.com")]
    [InlineData("smtp.example.com>")]
    public async Task a21_a_host_with_control_characters_white_space_or_angle_brackets_is_refused(string host)
    {
        var client = new DefaultSmtpClient(
            new SmtpOptions
            {
                Host = host,
                Port = 25,
                SocketType = SmtpSocketType.PlainText,
                ConnectTimeout = TimeSpan.FromSeconds(5),
            }
        );

        var result = await client.SendAsync(Message());

        Assert.False(result.Success);
        Assert.Contains("SMTP host contains invalid characters", result.RawResponse);
        Assert.Throws<ArgumentException>(() => client.BuildMimeMessage(Message()));
    }

    [Theory]
    [InlineData("smtp.example.com")]
    [InlineData("127.0.0.1")]
    [InlineData("[::1]")]
    public void a21_ordinary_hosts_are_accepted_by_BuildMimeMessage(string host)
    {
        var client = new DefaultSmtpClient(new SmtpOptions { Host = host, Port = 25 });

        Assert.Contains($"@{host}>", client.BuildMimeMessage(Message()));
    }

    private static SmtpReplyReader Reader(Stream stream) => new(stream);

    private static async Task<DefaultSmtpClient.SmtpResponse> ReadResponseAsync(Stream stream) =>
        await DefaultSmtpClient.ReadResponseAsync(Reader(stream), TimeSpan.Zero, CancellationToken.None);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public async Task a22_the_reader_returns_replies_whole_however_they_are_split(int chunk)
    {
        var single = await ReadResponseAsync(new ChunkedStream("250 OK\r\n"u8.ToArray(), chunk));
        Assert.Equal(250, single.Code);
        Assert.Equal("250 OK", single.Text);

        var multi = await ReadResponseAsync(
            new ChunkedStream("250-SIZE 35882577\r\n250-AUTH LOGIN PLAIN\r\n250 OK\r\n"u8.ToArray(), chunk)
        );
        Assert.Equal(250, multi.Code);
        Assert.Contains("SIZE 35882577", multi.Text);
        Assert.Contains("AUTH LOGIN PLAIN", multi.Text);
        Assert.Contains("250 OK", multi.Text);

        var lineFeed = await ReadResponseAsync(new ChunkedStream("250-first\n250 second\n"u8.ToArray(), chunk));
        Assert.Equal(250, lineFeed.Code);
        Assert.Contains("first", lineFeed.Text);
        Assert.Contains("second", lineFeed.Text);

        var error = await ReadResponseAsync(new ChunkedStream("550 User not found\r\n"u8.ToArray(), chunk));
        Assert.Equal(550, error.Code);
        Assert.Contains("User not found", error.Text);

        var transient = await ReadResponseAsync(new ChunkedStream("421 Service not available\r\n"u8.ToArray(), chunk));
        Assert.Equal(421, transient.Code);
    }

    [Theory]
    [InlineData("")]
    [InlineData("250-first\r\n")]
    [InlineData("250 partial")]
    [InlineData("250-first\r\n250 partial")]
    public async Task a22_a_stream_that_ends_gives_no_reply(string raw)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ReadResponseAsync(new ChunkedStream(Encoding.UTF8.GetBytes(raw), 0))
        );
    }

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\n")]
    public async Task a23_the_reader_accepts_4096_bytes_and_refuses_4097(string lineEnd)
    {
        var accepted = await Reader(new ChunkedStream(Encoding.ASCII.GetBytes(new string('a', 4096) + lineEnd), 0))
            .ReadLineAsync(CancellationToken.None);
        Assert.Equal(4096, accepted.Length);

        var tooLong = Reader(new ChunkedStream(Encoding.ASCII.GetBytes(new string('a', 4097) + lineEnd), 0));
        await Assert.ThrowsAsync<InvalidOperationException>(() => tooLong.ReadLineAsync(CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task a23_a_stream_with_no_line_end_is_refused_after_at_most_8192_bytes()
    {
        var endless = new EndlessStream();

        await Assert.ThrowsAsync<InvalidOperationException>(() => Reader(endless).ReadLineAsync(CancellationToken.None).AsTask());

        Assert.True(endless.BytesRead <= 8192, $"read {endless.BytesRead} bytes");
    }

    [Fact]
    public async Task a23_a_server_sending_an_overlong_reply_line_fails_the_send()
    {
        await using var server = new ScriptedSmtpServer(connection =>
            connection.SendAsync("220 " + new string('a', 4093) + "\r\n")
        );
        using var client = SmtpClient(server, SmtpSocketType.PlainText);

        var result = await client.SendAsync(Message());

        Assert.False(result.Success);
    }

    [Fact]
    public async Task a38_a_server_that_closes_without_answering_QUIT_still_delivered_the_message()
    {
        await using var server = new ScriptedSmtpServer(connection =>
            ScriptedSmtpServer.AcceptMessageAsync(connection, closeAfter: line => line == ".")
        );
        using var client = SmtpClient(server, SmtpSocketType.PlainText);

        var result = await client.SendAsync(Message());

        Assert.True(result.Success);
    }

    #endregion

    #region RateLimiter (D25)

    private sealed class FakeTracking(int usage, int limit) : ITrackingClient
    {
        public int Usage { get; private set; } = usage;

        public int Calls { get; private set; }

        public Task<LimitTrackingObject> GetUsageAsync(string serviceId, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(
                new LimitTrackingObject
                {
                    ServiceId = serviceId,
                    Limit = limit,
                    CurrentUsage = Usage,
                }
            );
        }

        public Task<bool> UpdateUsageCountAsync(string serviceId, int usageCount, CancellationToken cancellationToken)
        {
            Calls++;
            Usage = usageCount;
            return Task.FromResult(true);
        }

        public Task<bool> CanUseAsync(string serviceId, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Usage < limit);
        }
    }

    [Fact]
    public async Task a24_a_negative_count_throws_and_touches_nothing()
    {
        var tracking = new FakeTracking(5, 100);
        var limiter = new RateLimiter(tracking);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => limiter.UseAsync("svc", -1, CancellationToken.None));

        Assert.Equal(0, tracking.Calls);
        Assert.Equal(5, tracking.Usage);
    }

    [Fact]
    public async Task a25_a_count_that_would_overflow_is_refused_and_the_usage_stays()
    {
        var tracking = new FakeTracking(10, int.MaxValue);
        var limiter = new RateLimiter(tracking);

        await Assert.ThrowsAsync<InvalidOperationException>(() => limiter.UseAsync("svc", int.MaxValue, CancellationToken.None));

        Assert.Equal(10, tracking.Usage);
    }

    [Fact]
    public async Task a26_zero_leaves_the_usage_and_the_limit_is_reachable_exactly()
    {
        var tracking = new FakeTracking(2, 5);
        var limiter = new RateLimiter(tracking);

        await limiter.UseAsync("svc", 0, CancellationToken.None);
        Assert.Equal(2, tracking.Usage);

        await limiter.UseAsync("svc", 3, CancellationToken.None);
        Assert.Equal(5, tracking.Usage);

        await Assert.ThrowsAsync<InvalidOperationException>(() => limiter.UseAsync("svc", 1, CancellationToken.None));
        Assert.Equal(5, tracking.Usage);
    }

    #endregion

    #region The Telegram poller (D26, row 9)

    private static Update[] Updates(params int[] ids) => ids.Select(id => new Update { UpdateId = id }).ToArray();

    private sealed class FakeBot(int[] ids, Func<int, CancellationToken, Task<Update[]>?>? script = null) : ITelegramBotClient
    {
        private readonly Lock _gate = new();
        private readonly List<int?> _offsets = [];

        public Action Stop { get; set; } = () => { };

        public IReadOnlyList<int?> Offsets
        {
            get
            {
                lock (_gate)
                    return [.. _offsets];
            }
        }

        public async Task<Update[]> GetUpdatesAsync(
            int? offset = null,
            int? limit = null,
            int? timeout = null,
            string[]? allowedUpdates = null,
            CancellationToken cancellationToken = default
        )
        {
            int call;
            lock (_gate)
            {
                _offsets.Add(offset);
                call = _offsets.Count;
            }

            if (script?.Invoke(call, cancellationToken) is { } scripted)
                return await scripted;

            var pending = ids.Where(id => id >= (offset ?? 0)).ToArray();
            if (pending.Length > 0 && call <= 6)
                return Updates(pending);

            Stop();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return [];
        }

        public Task<User> GetMeAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<Message> SendMessageAsync(
            long chatId,
            string text,
            ParseMode parseMode = ParseMode.None,
            bool? disableNotification = null,
            int? replyToMessageId = null,
            IReplyMarkup? replyMarkup = null,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<Message> EditMessageTextAsync(
            long chatId,
            int messageId,
            string text,
            ParseMode parseMode = ParseMode.None,
            IReplyMarkup? replyMarkup = null,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<bool> DeleteMessageAsync(long chatId, int messageId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Message> SendPhotoAsync(
            long chatId,
            InputFile photo,
            string? caption = null,
            ParseMode parseMode = ParseMode.None,
            bool? disableNotification = null,
            int? replyToMessageId = null,
            IReplyMarkup? replyMarkup = null,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<Message> SendDocumentAsync(
            long chatId,
            InputFile document,
            string? caption = null,
            ParseMode parseMode = ParseMode.None,
            bool? disableNotification = null,
            int? replyToMessageId = null,
            IReplyMarkup? replyMarkup = null,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<Message> SendAudioAsync(
            long chatId,
            InputFile audio,
            string? caption = null,
            ParseMode parseMode = ParseMode.None,
            int? duration = null,
            string? performer = null,
            string? title = null,
            bool? disableNotification = null,
            int? replyToMessageId = null,
            IReplyMarkup? replyMarkup = null,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<Message> SendVideoAsync(
            long chatId,
            InputFile video,
            string? caption = null,
            ParseMode parseMode = ParseMode.None,
            int? duration = null,
            int? width = null,
            int? height = null,
            bool? disableNotification = null,
            int? replyToMessageId = null,
            IReplyMarkup? replyMarkup = null,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<Message> SendVoiceAsync(
            long chatId,
            InputFile voice,
            string? caption = null,
            ParseMode parseMode = ParseMode.None,
            int? duration = null,
            bool? disableNotification = null,
            int? replyToMessageId = null,
            IReplyMarkup? replyMarkup = null,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<Chat> GetChatAsync(long chatId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ChatMember> GetChatMemberAsync(long chatId, long userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> GetChatMemberCountAsync(long chatId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> AnswerCallbackQueryAsync(
            string callbackQueryId,
            string? text = null,
            bool? showAlert = null,
            string? url = null,
            int? cacheTime = null,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<TelegramFile> GetFileAsync(string fileId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Stream> DownloadFileAsync(string filePath, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public void Dispose() { }
    }

    private sealed class RecordingHandler : IUpdateHandler
    {
        private readonly Lock _gate = new();
        private readonly List<int> _passed = [];
        private readonly List<Exception> _errors = [];

        public Func<Update, Task>? OnUpdate { get; set; }

        public Func<Exception, Task>? OnError { get; set; }

        public IReadOnlyList<int> Passed
        {
            get
            {
                lock (_gate)
                    return [.. _passed];
            }
        }

        public IReadOnlyList<Exception> Errors
        {
            get
            {
                lock (_gate)
                    return [.. _errors];
            }
        }

        public Task HandleUpdateAsync(ITelegramBotClient client, Update update, CancellationToken cancellationToken)
        {
            lock (_gate)
                _passed.Add(update.UpdateId);
            return OnUpdate?.Invoke(update) ?? Task.CompletedTask;
        }

        public Task HandleErrorAsync(ITelegramBotClient client, Exception exception, CancellationToken cancellationToken)
        {
            lock (_gate)
                _errors.Add(exception);
            return OnError?.Invoke(exception) ?? Task.CompletedTask;
        }
    }

    private static PollingOptions Fast() => new() { ErrorRetryDelay = TimeSpan.FromMilliseconds(1) };

    [Fact]
    public async Task a27_a_failed_update_is_reported_once_and_skipped()
    {
        using var cts = new CancellationTokenSource();
        var failure = new InvalidOperationException("update 2");
        var bot = new FakeBot([1, 2, 3]) { Stop = () => cts.Cancel() };
        var handler = new RecordingHandler { OnUpdate = update => update.UpdateId == 2 ? throw failure : Task.CompletedTask };

        await new UpdatePoller(bot, handler, Fast()).StartPollingAsync(cts.Token).WaitAsync(Guard);

        Assert.Same(failure, Assert.Single(handler.Errors));
        Assert.Equal([1, 2, 3], handler.Passed);
        Assert.Equal([0, 4], bot.Offsets);
    }

    [Theory]
    [InlineData("handler-throws-a-cancellation")]
    [InlineData("error-handler-throws-a-cancellation")]
    public async Task a29_a_cancellation_from_a_handler_is_a_failure_like_any_other(string row)
    {
        using var cts = new CancellationTokenSource();
        Exception failure =
            row == "handler-throws-a-cancellation" ? new OperationCanceledException() : new InvalidOperationException();
        var bot = new FakeBot([1, 2, 3]) { Stop = () => cts.Cancel() };
        var handler = new RecordingHandler { OnUpdate = update => update.UpdateId == 2 ? throw failure : Task.CompletedTask };
        if (row == "error-handler-throws-a-cancellation")
            handler.OnError = _ => throw new OperationCanceledException();

        await new UpdatePoller(bot, handler, Fast()).StartPollingAsync(cts.Token).WaitAsync(Guard);

        Assert.Same(failure, Assert.Single(handler.Errors));
        Assert.Equal([1, 2, 3], handler.Passed);
        Assert.Equal([0, 4], bot.Offsets);
    }

    [Fact]
    public async Task a30_cancelling_while_getting_updates_returns()
    {
        using var cts = new CancellationTokenSource();
        var bot = new FakeBot([]) { Stop = () => { } };
        var poller = new UpdatePoller(bot, new RecordingHandler(), Fast());

        var polling = poller.StartPollingAsync(cts.Token);
        await WaitUntilAsync(() => bot.Offsets.Count >= 1);
        await cts.CancelAsync();

        await polling.WaitAsync(Guard);
    }

    [Fact]
    public async Task a30_cancelling_inside_a_handler_returns_and_the_update_is_asked_for_again()
    {
        using var first = new CancellationTokenSource();
        var cts = first;
        var inHandler = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var block = true;
        var bot = new FakeBot([1, 2, 3]) { Stop = () => cts.Cancel() };
        var handler = new RecordingHandler
        {
            OnUpdate = async update =>
            {
                if (update.UpdateId == 3 && block)
                {
                    inHandler.TrySetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, cts.Token);
                }
            },
        };
        var poller = new UpdatePoller(bot, handler, Fast());

        var polling = poller.StartPollingAsync(first.Token);
        await inHandler.Task.WaitAsync(Guard);
        await first.CancelAsync();
        await polling.WaitAsync(Guard);
        Assert.Empty(handler.Errors);

        block = false;
        using var second = new CancellationTokenSource();
        cts = second;
        await poller.StartPollingAsync(second.Token).WaitAsync(Guard);

        Assert.True(bot.Offsets[1] <= 3, $"the second run asked for offset {bot.Offsets[1]}");
        Assert.Equal(2, handler.Passed.Count(id => id == 3));
    }

    [Fact]
    public async Task a30_cancelling_during_the_delay_after_a_failed_getUpdates_returns()
    {
        using var cts = new CancellationTokenSource();
        var bot = new FakeBot(
            [],
            (call, _) => call == 1 ? Task.FromException<Update[]>(new InvalidOperationException("down")) : null
        );
        var reported = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new RecordingHandler
        {
            OnError = _ =>
            {
                reported.TrySetResult();
                return Task.CompletedTask;
            },
        };
        var poller = new UpdatePoller(bot, handler, new PollingOptions { ErrorRetryDelay = TimeSpan.FromMinutes(5) });

        var polling = poller.StartPollingAsync(cts.Token);
        await reported.Task.WaitAsync(Guard);
        await cts.CancelAsync();

        await polling.WaitAsync(Guard);
    }

    [Fact]
    public async Task a30_a_handler_that_cancels_and_throws_is_not_reported_and_does_not_move_the_offset()
    {
        using var first = new CancellationTokenSource();
        var cts = first;
        var cancelAndThrow = true;
        var bot = new FakeBot([1, 2, 3]) { Stop = () => cts.Cancel() };
        var handler = new RecordingHandler
        {
            OnUpdate = update =>
            {
                if (update.UpdateId == 2 && cancelAndThrow)
                {
                    cts.Cancel();
                    throw new InvalidOperationException("after cancelling");
                }

                return Task.CompletedTask;
            },
        };
        var poller = new UpdatePoller(bot, handler, Fast());

        await poller.StartPollingAsync(first.Token).WaitAsync(Guard);

        Assert.Empty(handler.Errors);
        Assert.Equal([1, 2], handler.Passed);

        cancelAndThrow = false;
        using var second = new CancellationTokenSource();
        cts = second;
        await poller.StartPollingAsync(second.Token).WaitAsync(Guard);

        Assert.Equal(2, bot.Offsets[1]);
    }

    #endregion

    #region The retry rule against real connections (A35)

    [Theory]
    [InlineData("closes")]
    [InlineData("resets")]
    [InlineData("resets-during-a-16-MiB-body")]
    public async Task a35_a_POST_the_server_received_is_never_sent_again(string row)
    {
        await using var server = new LoopbackServer(async connection =>
        {
            var head = await connection.ReadRequestHeadAsync();
            if (head is null)
                return;

            if (row == "resets-during-a-16-MiB-body")
            {
                await connection.Stream.ReadAtLeastAsync(new byte[64 * 1024], 1, throwOnEndOfStream: false);
                connection.Reset();
                return;
            }

            await connection.ReadBodyAsync(head);
            if (row == "closes")
                connection.Close();
            else
                connection.Reset();
        });
        using var client = ClientFor(server, o => o.Retry = Policy());
        var attempts = new CountingMiddleware();
        client.Middleware.AddRequest(attempts);

        var response = await client.ExecuteAsync(
            new RestRequest(HttpMethod.Post, "r")
            {
                BodyBytes = new byte[row == "resets-during-a-16-MiB-body" ? 16 * 1024 * 1024 : 1024],
                BodyContentType = "application/octet-stream",
            }
        );

        Assert.Equal(NoResponse, response.StatusCode);
        var detail =
            $"attempts {attempts.Count}, connections {server.Connections}, request heads {server.RequestHeads}, error {response.ErrorException?.GetType().Name} "
            + $"{(response.ErrorException as HttpRequestException)?.HttpRequestError} {response.ErrorException?.InnerException?.Message}";
        Assert.True(server.Connections == 1 && server.RequestHeads == 1, detail);
    }

    #endregion

    private sealed class CountingMiddleware : IRequestMiddleware
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public ValueTask ProcessAsync(HttpRequestMessage request)
        {
            Interlocked.Increment(ref _count);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class ChunkedStream(byte[] data, int chunk) : Stream
    {
        private int _position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var size = Math.Min(Math.Min(count, data.Length - _position), chunk <= 0 ? int.MaxValue : chunk);
            Array.Copy(data, _position, buffer, offset, size);
            _position += size;
            return size;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class EndlessStream : Stream
    {
        public long BytesRead { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Array.Fill(buffer, (byte)'a', offset, count);
            BytesRead += count;
            return count;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class ForwardOnlyStream(int length) : Stream
    {
        private int _remaining = length;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var size = Math.Min(count, _remaining);
            Array.Clear(buffer, offset, size);
            _remaining -= size;
            return size;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
