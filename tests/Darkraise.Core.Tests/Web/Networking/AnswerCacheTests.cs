using System.Text;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Networking;

// The clock starts at Fri, 16 Oct 2026 00:00:00 GMT.
[Trait("Category", "Webview")]
public sealed class AnswerCacheTests
{
    private const string Address = "https://example.com/a";
    private const string Date = "Date: Fri, 16 Oct 2026 00:00:00 GMT";
    private const string Tag = "ETag: \"1\"";

    private readonly ManualClock _clock = new();
    private readonly AnswerCache _cache;

    public AnswerCacheTests() => _cache = new AnswerCache(_clock);

    [Theory]
    [InlineData("Cache-Control: max-age=60", 60)]
    [InlineData("Cache-Control: public, MAX-AGE=\"60\"", 60)]
    [InlineData("Cache-Control: max-age=60, max-age=90", 60)]
    [InlineData("Cache-Control: s-maxage=5, max-age=60", 60)]
    [InlineData("Cache-Control: private=\"max-age=5, x\", max-age=60", 60)]
    [InlineData("Cache-Control: max-age=60|Expires: Fri, 16 Oct 2026 00:00:05 GMT", 60)]
    [InlineData("Cache-Control: must-revalidate, max-age=60", 60)]
    [InlineData("Cache-Control: max-age=60|Age: 20", 40)]
    [InlineData("Cache-Control: max-age=60|Date: Thu, 15 Oct 2026 23:59:50 GMT", 50)]
    [InlineData("Cache-Control: max-age=60|Date: Thu, 15 Oct 2026 23:59:50 GMT|Age: 20", 40)]
    [InlineData("Cache-Control: max-age=60|Date: Fri, 16 Oct 2026 01:00:00 GMT", 60)]
    [InlineData("Expires: Fri, 16 Oct 2026 00:01:00 GMT|" + Date, 60)]
    [InlineData("Expires: Friday, 16-Oct-26 00:01:00 GMT", 60)]
    [InlineData("Last-Modified: Thu, 15 Oct 2026 23:50:00 GMT|" + Date, 60)]
    [InlineData("Last-Modified: Fri, 16 Oct 2020 00:00:00 GMT|" + Date, 604_800)]
    public async Task An_answer_is_used_while_it_is_fresh(string headers, int seconds)
    {
        await Load(headers + "|" + Tag);

        _clock.Advance(TimeSpan.FromSeconds(seconds) - TimeSpan.FromTicks(1));
        Assert.False(Find()!.Value.NeedsCheck);
        _clock.Advance(TimeSpan.FromTicks(1));
        Assert.True(Find()!.Value.NeedsCheck);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Cache-Control: no-cache, max-age=60")]
    [InlineData("Cache-Control: no-cache=\"Set-Cookie\", max-age=60")]
    [InlineData("Cache-Control: max-age=0")]
    [InlineData("Cache-Control: max-age=soon")]
    [InlineData("Pragma: no-cache|Expires: Fri, 16 Oct 2026 00:01:00 GMT")]
    [InlineData("Expires: 0")]
    [InlineData("Expires: -1|Last-Modified: Thu, 15 Oct 2026 00:00:00 GMT")]
    [InlineData("Last-Modified: Sat, 17 Oct 2026 00:00:00 GMT")]
    public async Task An_answer_that_is_never_fresh_is_asked_about(string headers)
    {
        await Load(headers + "|" + Tag);

        Assert.True(Find()!.Value.NeedsCheck);
    }

    [Theory]
    [InlineData("Cache-Control: no-store, max-age=60", 200)]
    [InlineData("Cache-Control: max-age=60|Vary: *", 200)]
    [InlineData("Cache-Control: max-age=60", 206)]
    [InlineData(Tag, 302)]
    [InlineData(Tag, 500)]
    public async Task An_answer_that_may_not_be_kept_is_not(string headers, int status)
    {
        await Load(headers, status);

        Assert.Null(Find(NetworkCacheMode.PreferKept));
    }

    [Theory]
    [InlineData(200)]
    [InlineData(301)]
    [InlineData(302)]
    [InlineData(404)]
    [InlineData(503)]
    public async Task An_answer_with_a_lifetime_is_kept_whatever_its_status(int status)
    {
        await Load("Cache-Control: max-age=60", status);

        Assert.Equal(status, Find()!.Value.Answer.Open(Address).Status);
    }

    [Fact]
    public async Task A_kept_answer_is_as_it_came()
    {
        NetworkResponse first = _cache.Keep(
            Request(),
            new NetworkResponse(Address, 200, new MemoryStream("héllo"u8.ToArray()))
            {
                StatusText = "Fine",
                Headers = Headers("Cache-Control: max-age=60|X-A: 1|X-A: 2"),
                MediaType = "text/html",
                Charset = "utf-8",
                Length = 6,
                IsLocalNetwork = true,
            },
            _cache.Begin(Address)
        );
        Assert.Equal("héllo", await Text(first));

        for (int i = 0; i < 2; i++)
        {
            CacheHit hit = Find()!.Value;
            using NetworkResponse kept = hit.Answer.Open(Address + "#part");
            Assert.True(hit.Answer.IsLocalNetwork && kept.IsLocalNetwork);
            Assert.Equal(
                (Address + "#part", 200, "Fine", "text/html", "utf-8", 6L),
                (kept.Address, kept.Status, kept.StatusText, kept.MediaType, kept.Charset, kept.Length!.Value)
            );
            Assert.Equal(["1", "2"], kept.Headers.Where(header => header.Name == "X-A").Select(header => header.Value));
            Assert.Equal("héllo", await Text(kept));
        }
    }

    [Theory]
    [InlineData(NetworkCacheMode.Default, false, true)]
    [InlineData(NetworkCacheMode.PreferKept, false, false)]
    [InlineData(NetworkCacheMode.Revalidate, true, true)]
    public async Task A_mode_says_how_an_answer_is_used(NetworkCacheMode mode, bool freshIsChecked, bool oldIsChecked)
    {
        await Load("Cache-Control: max-age=60, must-revalidate|" + Tag);
        Assert.Equal(freshIsChecked, Find(mode)!.Value.NeedsCheck);
        Assert.Null(Find(NetworkCacheMode.Reload));

        _clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(oldIsChecked, Find(mode)!.Value.NeedsCheck);
    }

    [Fact]
    public async Task An_answer_the_server_cannot_be_asked_about_is_loaded_again()
    {
        await Load("Cache-Control: max-age=60");
        Assert.Null(Find(NetworkCacheMode.Revalidate));

        _clock.Advance(TimeSpan.FromSeconds(60));
        Assert.Null(Find());
        Assert.False(Find(NetworkCacheMode.PreferKept)!.Value.NeedsCheck);
    }

    [Fact]
    public async Task An_immutable_answer_is_not_checked_by_a_reload_while_it_is_fresh()
    {
        const string plain = "http://example.com/a";
        await Load("Cache-Control: max-age=60, immutable|" + Tag);
        await Load("Cache-Control: max-age=60, immutable|" + Tag, address: plain);

        Assert.False(Find(NetworkCacheMode.Revalidate)!.Value.NeedsCheck);
        Assert.True(_cache.Find(Request(plain), NetworkCacheMode.Revalidate)!.Value.NeedsCheck);
        _clock.Advance(TimeSpan.FromSeconds(60));
        Assert.True(Find(NetworkCacheMode.Revalidate)!.Value.NeedsCheck);
    }

    [Theory]
    [InlineData("Cache-Control: no-cache", true)]
    [InlineData("Pragma: no-cache", true)]
    [InlineData("Cache-Control: max-age=0", true)]
    [InlineData("Cache-Control: max-age=10", false)]
    public async Task A_request_can_ask_for_a_check(string header, bool expected)
    {
        await Load("Cache-Control: max-age=60|" + Tag);

        Assert.Equal(expected, _cache.Find(Request(headers: header), NetworkCacheMode.Default)!.Value.NeedsCheck);
    }

    [Theory]
    [InlineData("Range: bytes=0-1")]
    [InlineData("If-None-Match: \"1\"")]
    [InlineData("If-Modified-Since: Fri, 16 Oct 2026 00:00:00 GMT")]
    [InlineData("Cache-Control: no-store")]
    public async Task A_request_with_conditions_of_its_own_goes_past_the_cache(string header)
    {
        await Text(Keep(Answer("Cache-Control: max-age=60"), Request(headers: header)));
        Assert.Null(Find());

        await Load("Cache-Control: max-age=60");
        Assert.Null(_cache.Find(Request(headers: header), NetworkCacheMode.PreferKept));
    }

    [Fact]
    public async Task Vary_tells_requests_apart()
    {
        const string rule = "Cache-Control: max-age=60|Vary: Accept-Language, cookie";
        await Text(Keep(Answer(rule, body: "en"), Request(headers: "Accept-Language: en|Cookie: a=1")));
        await Text(Keep(Answer(rule, body: "de"), Request(headers: "Accept-Language: de|Cookie: a=1")));

        Assert.Equal("en", await Body("Accept-Language: en|cookie: a=1|Accept: x"));
        Assert.Equal("de", await Body("Cookie: a=1|accept-language: de"));
        Assert.Null(await Body("Accept-Language: en"));
        Assert.Null(await Body("Accept-Language: en|Cookie: a=2"));

        async Task<string?> Body(string headers) =>
            _cache.Find(Request(headers: headers), NetworkCacheMode.Default) is { } hit
                ? await Text(hit.Answer.Open(Address))
                : null;
    }

    [Fact]
    public async Task What_one_sign_in_was_shown_is_not_for_another()
    {
        await Text(Keep(Answer("Cache-Control: max-age=60"), Request(headers: "Authorization: Bearer 1")));

        Assert.NotNull(_cache.Find(Request(headers: "authorization: Bearer 1"), NetworkCacheMode.Default));
        Assert.Null(Find());
        Assert.Null(_cache.Find(Request(headers: "Authorization: Bearer 2"), NetworkCacheMode.PreferKept));
    }

    [Fact]
    public async Task One_address_has_eight_variants_at_most()
    {
        for (int i = 0; i < 9; i++)
            await Text(Keep(Answer("Cache-Control: max-age=60|Vary: X"), Request(headers: $"X: {i}")));

        Assert.Null(_cache.Find(Request(headers: "X: 0"), NetworkCacheMode.Default));
        Assert.NotNull(_cache.Find(Request(headers: "X: 1"), NetworkCacheMode.Default));
        Assert.NotNull(_cache.Find(Request(headers: "X: 8"), NetworkCacheMode.Default));
    }

    [Fact]
    public async Task A_304_makes_an_answer_fresh_again_with_its_headers()
    {
        await Load(
            "Cache-Control: max-age=60|Date: Fri, 16 Oct 2026 00:00:00 GMT|Age: 5|X-A: old|X-B: kept|Last-Modified: x|" + Tag
        );
        _clock.Advance(TimeSpan.FromSeconds(100));
        CacheHit hit = Find()!.Value;
        Assert.Equal(
            [new NetworkHeader("If-None-Match", "\"1\""), new NetworkHeader("If-Modified-Since", "x")],
            hit.Answer.Conditions
        );

        KeptAnswer refreshed = _cache.Refresh(
            Request(),
            hit.Answer,
            Headers("x-a: new|Content-Length: 0|Content-Type: text/css|ETag: \"2\""),
            _cache.Begin(Address)
        );

        using NetworkResponse answer = refreshed.Open(Address);
        Assert.Equal(
            (200, "new", "kept", "\"2\""),
            (answer.Status, answer.Header("X-A"), answer.Header("X-B"), answer.Header("ETag"))
        );
        Assert.Null(answer.Header("Content-Length"));
        Assert.Null(answer.Header("Content-Type"));
        Assert.Equal("body", await Text(answer));
        _clock.Advance(TimeSpan.FromSeconds(59));
        Assert.False(Find()!.Value.NeedsCheck);
        Assert.Same(refreshed, Find()!.Value.Answer);
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(Find()!.Value.NeedsCheck);
    }

    [Fact]
    public async Task A_304_that_forbids_keeping_gives_the_answer_once()
    {
        await Load(Tag);

        KeptAnswer last = _cache.Refresh(
            Request(),
            Find()!.Value.Answer,
            Headers("Cache-Control: no-store"),
            _cache.Begin(Address)
        );

        Assert.Equal("body", await Text(last.Open(Address)));
        Assert.Null(Find(NetworkCacheMode.PreferKept));
    }

    [Fact]
    public async Task The_time_a_request_took_counts_as_age()
    {
        CacheMoment asked = _cache.Begin(Address);
        _clock.Advance(TimeSpan.FromSeconds(10));
        await Text(_cache.Keep(Request(), Answer("Cache-Control: max-age=60|" + Tag), asked));

        _clock.Advance(TimeSpan.FromSeconds(50));
        Assert.True(Find()!.Value.NeedsCheck);
    }

    [Fact]
    public async Task An_answer_from_before_a_change_is_not_kept()
    {
        NetworkResponse old = Keep(Answer("Cache-Control: max-age=60"));
        _cache.Invalidate("POST", Address, 200, []);
        Assert.Equal("body", await Text(old));
        Assert.Null(Find(NetworkCacheMode.PreferKept));

        await Load("Cache-Control: max-age=0|" + Tag);
        CacheMoment asked = _cache.Begin(Address);
        KeptAnswer kept = Find()!.Value.Answer;
        _cache.Invalidate("POST", Address, 200, []);
        _cache.Refresh(Request(), kept, Headers("Cache-Control: max-age=60"), asked);
        Assert.Null(Find(NetworkCacheMode.PreferKept));

        await Load("Cache-Control: max-age=60");
        Assert.NotNull(Find());
    }

    [Fact]
    public async Task Checks_do_not_make_the_headers_of_an_answer_grow_without_an_end()
    {
        var cache = new AnswerCache(_clock, maxHeaderBytes: 1_000);
        await Text(cache.Keep(Request(), Answer("Cache-Control: max-age=0|X-A: old|" + Tag), cache.Begin(Address)));

        for (int i = 0; i < 20; i++)
        {
            KeptAnswer kept = cache.Find(Request(), NetworkCacheMode.Default)!.Value.Answer;
            KeptAnswer refreshed = cache.Refresh(
                Request(),
                kept,
                Headers($"X-A: new|X-{i}: {new string('x', 300)}"),
                cache.Begin(Address)
            );
            using NetworkResponse answer = refreshed.Open(Address);
            Assert.True(answer.Headers.Sum(header => header.Name.Length + header.Value.Length) <= 1_000);
            Assert.Equal("new", answer.Header("X-A"));
        }
    }

    [Fact]
    public async Task An_answer_is_kept_once_its_body_was_read_whole()
    {
        NetworkResponse answer = Keep(Answer("Cache-Control: max-age=60"));
        Assert.Equal(4, await answer.Body.ReadAsync(new byte[10]));
        Assert.Equal(0, await answer.Body.ReadAsync(Memory<byte>.Empty));
        Assert.Null(Find());
        answer.Dispose();
        Assert.Null(Find());

        answer = Keep(Answer("Cache-Control: max-age=60"));
        Assert.Equal(4, answer.Body.Read(new byte[10], 0, 10));
        Assert.Equal(0, answer.Body.ReadByte() + 1);
        Assert.NotNull(Find());
    }

    [Fact]
    public async Task A_body_that_broke_off_or_has_another_length_is_not_kept()
    {
        NetworkResponse broken = Keep(
            new NetworkResponse(Address, 200, new Broken()) { Headers = Headers("Cache-Control: max-age=60") }
        );
        Assert.Equal(NetworkFailure.ConnectionLost, (await broken.ReadAsync(100)).Failure);
        Assert.Null(Find(NetworkCacheMode.PreferKept));

        NetworkResponse wrong = Keep(
            new NetworkResponse(Address, 200, new MemoryStream("body"u8.ToArray()))
            {
                Headers = Headers("Cache-Control: max-age=60"),
                Length = 5,
            }
        );
        Assert.True((await wrong.ReadAsync(100)).IsRead);
        Assert.Null(Find(NetworkCacheMode.PreferKept));
    }

    [Fact]
    public async Task The_result_owns_the_answer_and_a_failure_passes_through()
    {
        var owner = new Owner();
        var answer = new NetworkResponse(Address, 200, new MemoryStream(), owner)
        {
            Headers = Headers("Cache-Control: max-age=60"),
        };

        Keep(answer).Dispose();
        Assert.True(owner.IsDisposed);

        var failed = NetworkResponse.Failed(Address, NetworkFailure.TimedOut, "Late.");
        Assert.Same(failed, Keep(failed));
        await Load("Cache-Control: max-age=60");
        Keep(NetworkResponse.Failed(Address, NetworkFailure.TimedOut, "Late."));
        Assert.NotNull(Find());
    }

    [Fact]
    public async Task A_new_answer_takes_the_place_of_the_old_one_even_if_it_is_not_kept()
    {
        await Load("Cache-Control: max-age=60", body: "one");
        await Load("Cache-Control: max-age=60", body: "two");
        Assert.Equal("two", await Text(Find()!.Value.Answer.Open(Address)));

        await Load("", status: 503);
        Assert.NotNull(Find());
        await Load("Cache-Control: no-store");
        Assert.Null(Find(NetworkCacheMode.PreferKept));
    }

    [Fact]
    public async Task The_least_used_answers_go_first()
    {
        // Each takes a little more than the 1,000 bytes of its body and 1,024 for the objects.
        var cache = new AnswerCache(_clock, maxBytes: 7_500, maxAnswerBytes: 1_000);
        foreach (string name in new[] { "a", "b", "c" })
            await Put(name, 1_000);
        Assert.True(Has("a"));

        await Put("d", 1_000);
        await Put("large", 1_001);

        Assert.Equal((true, false, true, true, false), (Has("a"), Has("b"), Has("c"), Has("d"), Has("large")));

        bool Has(string name) => cache.Find(Request($"https://example.com/{name}"), NetworkCacheMode.Default) is not null;
        async Task Put(string name, int size) =>
            await Text(
                cache.Keep(
                    Request($"https://example.com/{name}"),
                    Answer("Cache-Control: max-age=60", body: new string('x', size)),
                    cache.Begin(Address)
                )
            );
    }

    [Fact]
    public async Task Headers_count_towards_the_size()
    {
        var cache = new AnswerCache(_clock, maxBytes: 10_000);

        await Text(cache.Keep(Request(), Answer("Cache-Control: max-age=60|X: " + new string('x', 5_000)), cache.Begin(Address)));

        Assert.Null(cache.Find(Request(), NetworkCacheMode.PreferKept));
    }

    [Theory]
    [InlineData("POST", Address, 200, "", true)]
    [InlineData("DELETE", Address + "#x", 204, "", true)]
    [InlineData("POST", "https://example.com/form", 303, "Location: /a#top", true)]
    [InlineData("POST", "https://example.com/form", 200, "Content-Location: a", true)]
    [InlineData("POST", "https://other.com/form", 303, "Location: " + Address, false)]
    [InlineData("POST", "https://example.com/form", 200, "", false)]
    [InlineData("POST", Address, 400, "", false)]
    [InlineData("GET", Address, 200, "", false)]
    [InlineData("HEAD", Address, 200, "", false)]
    public async Task A_change_forgets_what_it_may_have_changed(
        string method,
        string address,
        int status,
        string headers,
        bool isGone
    )
    {
        await Load("Cache-Control: max-age=60");
        await Text(Keep(Answer("Cache-Control: max-age=60"), Request(partition: "https://elsewhere.com")));

        _cache.Invalidate(method, address, status, Headers(headers));

        Assert.Equal(isGone, Find(NetworkCacheMode.PreferKept) is null);
        Assert.Equal(isGone, _cache.Find(Request(partition: "https://elsewhere.com"), NetworkCacheMode.PreferKept) is null);
    }

    [Fact]
    public async Task Sites_do_not_share_a_cache_and_fragments_do_not_count()
    {
        await Load("Cache-Control: max-age=60");

        Assert.NotNull(_cache.Find(Request(Address + "#x"), NetworkCacheMode.Default));
        Assert.Null(_cache.Find(Request(Address + "?x"), NetworkCacheMode.Default));
        Assert.Null(_cache.Find(Request(partition: "https://elsewhere.com"), NetworkCacheMode.Default));
    }

    [Theory]
    [InlineData(null, NetworkDestination.Document, "https://cdn.com")]
    [InlineData("https://www.page.com/", NetworkDestination.Document, "https://cdn.com")]
    [InlineData("https://www.page.com/", NetworkDestination.Image, "https://page.com in a frame of https://frame.com")]
    [InlineData("https://www.page.com/", NetworkDestination.Frame, "https://page.com in a frame of https://frame.com")]
    [InlineData("https://www.frame.com/", NetworkDestination.Image, "https://frame.com")]
    public void A_partition_is_the_site_in_the_window(string? page, NetworkDestination destination, string expected)
    {
        var request = new NetworkRequest
        {
            Address = "https://www.cdn.com/x",
            Destination = destination,
            Initiator = page is null ? null : new(WebOrigin.Of("https://frame.com/"), WebOrigin.Of(page), false),
        };

        Assert.Equal(expected, AnswerCache.PartitionOf(request, "https://www.cdn.com/x", usesCookies: true));
    }

    [Fact]
    public void Pages_without_an_origin_share_no_partition()
    {
        WebOrigin site = WebOrigin.Of("https://page.com/");
        WebOrigin one = WebOrigin.CreateOpaque();
        WebOrigin other = WebOrigin.CreateOpaque();
        string Of(WebOrigin page, WebOrigin top) =>
            AnswerCache.PartitionOf(
                new NetworkRequest
                {
                    Address = "https://www.cdn.com/x",
                    Destination = NetworkDestination.Image,
                    Initiator = new(page, top, false),
                },
                "https://www.cdn.com/x",
                usesCookies: true
            );

        Assert.Equal(Of(one, site), Of(one, site));
        Assert.Equal(Of(one, one), Of(one, one));
        Assert.Equal(
            5,
            new[] { Of(one, site), Of(other, site), Of(one, one), Of(other, other), Of(site, one) }.Distinct().Count()
        );
    }

    [Fact]
    public async Task Threads_share_a_cache()
    {
        var cache = new AnswerCache(_clock, maxBytes: 20_000);
        await Task.WhenAll(
            Enumerable
                .Range(0, 8)
                .Select(worker =>
                    Task.Run(async () =>
                    {
                        for (int i = 0; i < 100; i++)
                        {
                            CacheRequest request = Request($"https://example.com/{(i + worker) % 20}");
                            await Text(
                                cache.Keep(request, Answer("Cache-Control: max-age=60|" + Tag), cache.Begin(request.Address))
                            );
                            if (cache.Find(request, NetworkCacheMode.Revalidate) is { } hit)
                                cache.Refresh(request, hit.Answer, [], cache.Begin(request.Address));
                            cache.Invalidate("POST", $"https://example.com/{i % 20}", 200, []);
                        }
                    })
                )
        );

        await Text(cache.Keep(Request(), Answer("Cache-Control: max-age=60"), cache.Begin(Address)));
        Assert.NotNull(cache.Find(Request(), NetworkCacheMode.Default));
    }

    private static CacheRequest Request(
        string address = Address,
        string headers = "",
        string partition = "https://example.com"
    ) => new(partition, address, Headers(headers));

    private static NetworkResponse Answer(string headers, int status = 200, string body = "body", string address = Address) =>
        new(address, status, new MemoryStream(Encoding.UTF8.GetBytes(body))) { Headers = Headers(headers) };

    // Written with a bar between them.
    private static NetworkHeader[] Headers(string text) =>
        [
            .. text.Split('|', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Split(": ", 2))
                .Select(parts => new NetworkHeader(parts[0], parts[1])),
        ];

    private static async Task<string> Text(NetworkResponse answer)
    {
        using (answer)
            return Encoding.UTF8.GetString((await answer.ReadAsync(1 << 20)).Bytes.Span);
    }

    private NetworkResponse Keep(NetworkResponse answer, CacheRequest? request = null) =>
        _cache.Keep(request ?? Request(), answer, _cache.Begin(Address));

    private Task<string> Load(string headers, int status = 200, string body = "body", string address = Address) =>
        Text(Keep(Answer(headers, status, body, address), Request(address)));

    private CacheHit? Find(NetworkCacheMode mode = NetworkCacheMode.Default) => _cache.Find(Request(), mode);

    private sealed class Owner : IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose() => IsDisposed = true;
    }

    private sealed class Broken : MemoryStream
    {
        private bool _isBroken;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_isBroken)
                throw new NetworkBodyException(NetworkFailure.ConnectionLost, "The connection ended.");
            _isBroken = true;
            buffer.Span[0] = 1;
            return ValueTask.FromResult(1);
        }
    }
}
