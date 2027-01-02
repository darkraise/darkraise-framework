using System.IO.Compression;
using System.Text;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Networking;

[Trait("Category", "Webview")]
public sealed class HttpPageNetworkTests
{
    private const int Most = 1 << 20;

    [Fact]
    public async Task An_answer_has_its_status_headers_type_and_body()
    {
        await using var sites = new PageSites();
        sites.Serve(
            "wiki.example",
            _ => PageSites.Reply(404, "gone", "Content-Type: Text/HTML; Charset=\"UTF-8\"", "X-A: 1", "X-A: 2", "Set-Cookie: a=b")
        );

        using NetworkResponse answer = await sites.GetAsync("http://user:secret@wiki.example/a?b#c");
        NetworkContent content = await answer.ReadAsync(Most);

        Assert.Equal(NetworkFailure.None, answer.Failure);
        Assert.Equal(("http://wiki.example/a?b#c", 404, "Text"), (answer.Address, answer.Status, answer.StatusText));
        Assert.Equal(("text/html", "UTF-8", 4L), (answer.MediaType, answer.Charset, answer.Length));
        Assert.Equal(["1", "2"], answer.Headers.Where(header => header.Name == "X-A").Select(header => header.Value));
        Assert.Null(answer.Header("Set-Cookie"));
        Assert.False(answer.IsLocalNetwork);
        Assert.Equal("gone", Encoding.UTF8.GetString(content.Bytes.Span));
        Assert.Null(sites.Asked.Single().Header("Authorization"));
    }

    [Fact]
    public async Task A_network_as_an_app_makes_it_reaches_a_real_server()
    {
        await using var site = new Net.HttpSite(call => call.AnswerAsync(200, "text", "Content-Type: text/plain"));
        using var network = new HttpPageNetwork(new PageNetworkOptions { UseProxy = false });

        using NetworkResponse answer = await network.SendAsync(
            new NetworkRequest { Address = $"{site.Url}a", Destination = NetworkDestination.Document }
        );

        Assert.Equal((200, "text/plain", true), (answer.Status, answer.MediaType, answer.IsLocalNetwork));
        Assert.Equal("text", Encoding.UTF8.GetString((await answer.ReadAsync(Most)).Bytes.Span));
    }

    [Theory]
    [InlineData("gzip")]
    [InlineData("deflate")]
    [InlineData("br")]
    public async Task A_compressed_body_is_read_as_what_it_holds(string encoding)
    {
        string text = string.Concat(Enumerable.Repeat("Many words. ", 5_000));
        await using var sites = new PageSites();
        sites.Serve(
            "wiki.example",
            _ => PageSites.Reply(200, Compressed(encoding, text), $"Content-Encoding: {encoding}", "Content-Type: text/plain")
        );

        using NetworkResponse answer = await sites.GetAsync("http://wiki.example/");
        NetworkContent content = await answer.ReadAsync(Most);

        Assert.Null(answer.Length);
        Assert.Equal(text, Encoding.UTF8.GetString(content.Bytes.Span));
        Assert.Equal("gzip, deflate, br", sites.Asked.Single().Header("Accept-Encoding"));
    }

    [Theory]
    [InlineData("x-gzip", "gzip")]
    [InlineData("GZIP", "gzip")]
    [InlineData("identity, gzip", "gzip")]
    [InlineData("gzip, gzip", "gzip gzip")]
    [InlineData("gzip, br", "gzip br")]
    [InlineData("br\r\nContent-Encoding: deflate", "br deflate")]
    [InlineData("deflate", "bare")]
    [InlineData("utf-8", "")]
    [InlineData("identity", "")]
    public async Task Every_layer_of_compression_is_undone(string encoding, string packed)
    {
        byte[] body = "Many words."u8.ToArray();
        string[] layers = packed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (string layer in layers)
            body = Compressed(layer, body);
        await using var sites = new PageSites();
        sites.Serve("wiki.example", _ => PageSites.Reply(200, body, $"Content-Encoding: {encoding}", "X-A: 1"));

        using NetworkResponse answer = await sites.GetAsync("http://wiki.example/");
        NetworkContent content = await answer.ReadAsync(Most);

        Assert.Equal("Many words.", Encoding.UTF8.GetString(content.Bytes.Span));
        Assert.Equal(layers.Length > 0, answer.Header("Content-Encoding") is null);
        Assert.Equal((layers.Length > 0 ? null : 11L, "1"), (answer.Length, answer.Header("X-A")));
    }

    [Theory]
    [InlineData("gzip, unknown")]
    [InlineData("unknown, gzip")]
    [InlineData("gzip, br, gzip")]
    public async Task Compression_that_cannot_be_undone_is_a_bad_answer(string encoding)
    {
        await using var sites = new PageSites();
        sites.Serve("wiki.example", _ => PageSites.Reply(200, Compressed("gzip", "text"), $"Content-Encoding: {encoding}"));

        using NetworkResponse answer = await sites.GetAsync("http://wiki.example/");

        Assert.Equal(NetworkFailure.BadAnswer, answer.Failure);
    }

    [Theory]
    [InlineData("gzip")]
    [InlineData("deflate")]
    [InlineData("br")]
    // The outer layer holds little, and the inner one much.
    [InlineData("br, gzip")]
    public async Task A_small_body_that_unpacks_to_a_huge_one_ends_early(string encoding)
    {
        byte[] body = new byte[Most];
        foreach (string layer in encoding.Split(", "))
            body = Compressed(layer, body);
        await using var sites = new PageSites();
        sites.Options.FreeUnpackedBytes = 100_000;
        sites.Serve("wiki.example", _ => PageSites.Reply(200, body, $"Content-Encoding: {encoding}"));

        using NetworkResponse answer = await sites.GetAsync("http://wiki.example/");
        NetworkContent content = await answer.ReadAsync(2 * Most);

        Assert.Equal(NetworkFailure.TooLarge, content.Failure);
        Assert.Equal("The answer of wiki.example is far larger than what was sent.", content.Reason);
        Assert.InRange(content.Bytes.Length, 0, Most / 2);
    }

    [Fact]
    public async Task A_large_body_that_was_compressed_as_usual_is_read_whole()
    {
        string text = string.Concat(Enumerable.Range(0, 50_000).Select(i => $"Line {i * 7919 % 100_003} of many.\n"));
        await using var sites = new PageSites();
        sites.Options.FreeUnpackedBytes = 1;
        sites.Serve("wiki.example", _ => PageSites.Reply(200, Compressed("gzip", text), "Content-Encoding: gzip"));

        using NetworkResponse answer = await sites.GetAsync("http://wiki.example/");

        Assert.Equal(text, Encoding.UTF8.GetString((await answer.ReadAsync(2 * Most)).Bytes.Span));
    }

    [Theory]
    [InlineData("gzip", "\u0001no compressed text")]
    [InlineData("deflate", "\u0001no compressed text")]
    // The head of zlib data that asks for a dictionary.
    [InlineData("deflate", "\u0078\u003f\u0001\u0002\u0003\u0004\u0005\u0006\u0007")]
    [InlineData("br", "\u0001no compressed text")]
    public async Task Broken_compression_is_a_bad_answer(string encoding, string text)
    {
        byte[] body = Encoding.ASCII.GetBytes(text);
        await using var sites = new PageSites();
        sites.Serve("wiki.example", _ => PageSites.Reply(200, body, $"Content-Encoding: {encoding}"));

        using NetworkResponse answer = await sites.GetAsync("http://wiki.example/");
        NetworkContent content = await answer.ReadAsync(Most);

        Assert.Equal(NetworkFailure.BadAnswer, content.Failure);
        Assert.Equal("The answer of wiki.example is compressed in a way that cannot be read.", content.Reason);
        Assert.Equal(content.Reason, (await Assert.ThrowsAsync<NetworkBodyException>(() => Read(answer))).Message);
    }

    [Theory]
    [InlineData("no HTTP at all\r\n\r\n", NetworkFailure.BadAnswer)]
    [InlineData("HTTP/1.1 abc\r\n\r\n", NetworkFailure.BadAnswer)]
    [InlineData("HTTP/1.1 101 Switching\r\nUpgrade: x\r\nConnection: upgrade\r\n\r\n", NetworkFailure.BadAnswer)]
    [InlineData("HTTP/1.1 200 OK\r\nContent-", NetworkFailure.ConnectionLost)]
    [InlineData("", NetworkFailure.ConnectionLost)]
    public async Task An_answer_that_is_none_says_so_in_a_sentence(string sent, NetworkFailure failure)
    {
        await using var sites = new PageSites();
        sites.Serve("wiki.example", connection => SendAndCloseAsync(connection, sent));

        using NetworkResponse answer = await sites.GetAsync("http://wiki.example/");

        Assert.Equal((failure, 0), (answer.Failure, answer.Status));
        Assert.Contains("wiki.example", answer.Reason);
        Assert.DoesNotContain("Exception", answer.Reason);
        Assert.Equal(failure, (await answer.ReadAsync(Most)).Failure);
    }

    [Theory]
    [InlineData("Content-Length: 100\r\n\r\nshort", NetworkFailure.ConnectionLost)]
    [InlineData("Transfer-Encoding: chunked\r\n\r\n5\r\nshort\r\n", NetworkFailure.ConnectionLost)]
    [InlineData("Transfer-Encoding: chunked\r\n\r\nzz\r\nshort\r\n", NetworkFailure.BadAnswer)]
    public async Task A_body_that_ends_too_early_is_not_taken_for_a_whole_one(string sent, NetworkFailure failure)
    {
        await using var sites = new PageSites();
        sites.Serve("wiki.example", connection => SendAndCloseAsync(connection, $"HTTP/1.1 200 OK\r\n{sent}"));

        using NetworkResponse answer = await sites.GetAsync("http://wiki.example/");
        NetworkContent content = await answer.ReadAsync(Most);

        Assert.Equal((200, failure), (answer.Status, content.Failure));
        // What came is there, for a page to show.
        Assert.Equal(failure == NetworkFailure.ConnectionLost ? "short" : "", Encoding.UTF8.GetString(content.Bytes.Span));
    }

    [Fact]
    public async Task A_compressed_body_that_ends_too_early_is_not_taken_for_a_whole_one()
    {
        byte[] whole = PageSites.Reply(200, Compressed("gzip", new string('a', 100)), "Content-Encoding: gzip");
        await using var sites = new PageSites();
        sites.Serve("wiki.example", connection => SendAndCloseAsync(connection, Encoding.Latin1.GetString(whole[..^12])));

        using NetworkResponse answer = await sites.GetAsync("http://wiki.example/");

        Assert.Equal(NetworkFailure.ConnectionLost, (await answer.ReadAsync(Most)).Failure);
    }

    [Fact]
    public async Task Headers_larger_than_the_limit_are_too_large()
    {
        await using var sites = new PageSites();
        sites.Options.MaxHeaderKiB = 4;
        sites.Serve("wiki.example", _ => PageSites.Reply(200, "", $"X-Long: {new string('a', 5_000)}"));

        using NetworkResponse answer = await sites.GetAsync("http://wiki.example/");

        Assert.Equal(NetworkFailure.TooLarge, answer.Failure);
    }

    [Fact]
    public async Task An_answer_is_there_before_its_body()
    {
        var read = new TaskCompletionSource();
        await using var sites = new PageSites();
        sites.Serve(
            "wiki.example",
            async connection =>
            {
                await connection.ReadRequestHeadAsync();
                await connection.SendAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\na");
                await read.Task;
                await connection.SendAsync("b");
            }
        );

        using NetworkResponse answer = await sites.GetAsync("http://wiki.example/");
        byte[] first = new byte[2];

        Assert.Equal(1, await answer.Body.ReadAsync(first));
        read.SetResult();
        Assert.Equal(1, await answer.Body.ReadAsync(first.AsMemory(1)));
        Assert.Equal(0, await answer.Body.ReadAsync(new byte[1]));
        Assert.Equal("ab"u8.ToArray(), first);
    }

    [Fact]
    public async Task HEAD_tells_the_headers_of_a_body_that_does_not_come()
    {
        await using var sites = new PageSites();
        sites.Serve("wiki.example", _ => PageSites.Reply(200, "text")[..^4]);

        using NetworkResponse answer = await sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = "http://wiki.example/",
                Destination = NetworkDestination.Fetch,
                Method = "HEAD",
            }
        );

        Assert.Equal(("4", 0L), (answer.Header("Content-Length"), answer.Length));
        Assert.True((await answer.ReadAsync(1)).IsRead);
    }

    [Theory]
    [InlineData("http://wiki.example/a%2Fb/%7e/x?q=%41[1]|", "GET /a%2Fb/%7e/x?q=%41[1]|")]
    [InlineData("http://wiki.example/\u00fc?\u00fc", "GET /%C3%BC?%C3%BC")]
    [InlineData("http://wiki.example?q#f", "GET /?q")]
    public async Task An_address_is_asked_for_as_it_is_written(string address, string line)
    {
        await using var sites = new PageSites();
        sites.Serve("wiki.example", _ => PageSites.Reply(200));

        using NetworkResponse answer = await sites.GetAsync(address);

        Assert.Equal(line, sites.Asked.Single().Line);
    }

    [Theory]
    [InlineData("ftp://wiki.example/")]
    [InlineData("file:///etc/passwd")]
    [InlineData("data:text/html,x")]
    [InlineData("http://")]
    [InlineData("wiki.example")]
    [InlineData("http://wiki.example:25/")]
    [InlineData("https://wiki.example:6667/")]
    public async Task Other_schemes_and_the_ports_of_other_protocols_are_refused(string address)
    {
        await using var sites = new PageSites();
        sites.Serve("wiki.example", _ => PageSites.Reply(200));

        using NetworkResponse answer = await sites.GetAsync(address);

        Assert.Equal(NetworkFailure.RefusedAddress, answer.Failure);
        Assert.Empty(sites.Dialed);
    }

    [Theory]
    [InlineData("TRACE")]
    [InlineData("connect")]
    [InlineData("GET / HTTP/1.1\r\nX: y")]
    public async Task A_method_a_page_may_not_use_is_refused(string method)
    {
        await using var sites = new PageSites();
        var request = new NetworkRequest
        {
            Address = "http://wiki.example/",
            Destination = NetworkDestination.Fetch,
            Method = method,
        };

        using NetworkResponse answer = await sites.Network.SendAsync(request);

        Assert.Equal(NetworkFailure.RefusedAddress, answer.Failure);
    }

    [Fact]
    public async Task HTTP_2_is_used_where_the_server_offers_it()
    {
        await using var sites = new PageSites();
        sites.Serve("wiki.example", ServeHttp2Async, tls: true, protocol: System.Net.Security.SslApplicationProtocol.Http2);

        using NetworkResponse answer = await sites.GetAsync("https://wiki.example/");
        NetworkContent content = await answer.ReadAsync(Most);

        Assert.Equal((200, "", "two"), (answer.Status, answer.StatusText, Encoding.UTF8.GetString(content.Bytes.Span)));
    }

    // One answer to one request: the settings, a header block with the indexed ":status: 200", and a body.
    private static async Task ServeHttp2Async(Net.LoopbackConnection connection)
    {
        await connection.Stream.ReadExactlyAsync(new byte["PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n".Length]);
        await connection.SendAsync([0, 0, 0, 4, 0, 0, 0, 0, 0]);
        byte[] head = new byte[9];
        while (true)
        {
            await connection.Stream.ReadExactlyAsync(head);
            await connection.Stream.ReadExactlyAsync(new byte[head[0] << 16 | head[1] << 8 | head[2]]);
            if (head[3] == 4 && head[4] == 0)
                await connection.SendAsync([0, 0, 0, 4, 1, 0, 0, 0, 0]);
            if (head[3] == 1)
                await connection.SendAsync([0, 0, 1, 1, 4, .. head[5..], 0x88, 0, 0, 3, 0, 1, .. head[5..], .. "two"u8]);
        }
    }

    private static async Task SendAndCloseAsync(Net.LoopbackConnection connection, string sent)
    {
        await connection.ReadRequestHeadAsync();
        await connection.SendAsync(sent);
        connection.Close();
    }

    private static async Task Read(NetworkResponse answer) => _ = await answer.Body.ReadAsync(new byte[1]);

    private static byte[] Compressed(string encoding, string text) => Compressed(encoding, Encoding.UTF8.GetBytes(text));

    private static byte[] Compressed(string encoding, byte[] bytes)
    {
        using var packed = new MemoryStream();
        using (
            Stream packer = encoding switch
            {
                "gzip" => new GZipStream(packed, CompressionLevel.Fastest),
                "deflate" => new ZLibStream(packed, CompressionLevel.Fastest),
                "bare" => new DeflateStream(packed, CompressionLevel.Fastest),
                _ => new BrotliStream(packed, CompressionLevel.Fastest),
            }
        )
            packer.Write(bytes);
        return packed.ToArray();
    }
}
