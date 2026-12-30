using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Networking;

[Trait("Category", "Webview")]
public sealed class NetworkContractTests
{
    [Theory]
    [InlineData("https://Example.com/a?b#c", "https://example.com", 443)]
    [InlineData("https://example.com:443/", "https://example.com", 443)]
    [InlineData("http://user:secret@example.com:8080/", "http://example.com:8080", 8080)]
    [InlineData("http://[::1]/", "http://[::1]", 80)]
    public void An_origin_is_the_scheme_host_and_port(string address, string text, int port)
    {
        var origin = WebOrigin.Of(address);

        Assert.Equal((text, port, false), (origin.ToString(), origin.Port, origin.IsOpaque));
        Assert.Equal(origin, WebOrigin.Of(text));
        Assert.Equal(origin.GetHashCode(), WebOrigin.Of(text).GetHashCode());
    }

    [Theory]
    [InlineData("https://example.com", "http://example.com")]
    [InlineData("https://example.com", "https://www.example.com")]
    [InlineData("https://example.com", "https://example.com:8443")]
    public void Another_scheme_host_or_port_is_another_origin(string one, string other) =>
        Assert.NotEqual(WebOrigin.Of(one), WebOrigin.Of(other));

    [Theory]
    [InlineData("file:///C:/page.html")]
    [InlineData("data:text/html,x")]
    [InlineData("ftp://example.com/")]
    [InlineData("no address")]
    [InlineData("")]
    public void Anything_else_has_an_opaque_origin_that_equals_only_itself(string address)
    {
        var origin = WebOrigin.Of(address);

        Assert.True(origin.IsOpaque);
        Assert.Equal("null", origin.ToString());
        Assert.True(origin.Equals(origin));
        Assert.False(origin.Equals(WebOrigin.Of(address)));
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(9, 10)]
    [InlineData(10, 10)]
    [InlineData(200_000, 200_000)]
    [InlineData(200_000, 1_000_000)]
    public async Task A_body_is_read_whole_up_to_the_limit(int size, int limit)
    {
        foreach (long? length in new long?[] { null, size })
        {
            using var response = Answer(new Trickle(Bytes(size)), length);
            long told = 0;

            NetworkContent content = await response.ReadAsync(limit, count => told = count);

            Assert.True(content.IsRead);
            Assert.True(content.Bytes.Span.SequenceEqual(Bytes(size)));
            Assert.Equal(size, told);
        }
    }

    [Fact]
    public async Task A_larger_body_fails_whatever_length_the_server_gave()
    {
        foreach (long? length in new long?[] { null, 5, 11, long.MaxValue })
        {
            using var response = Answer(new Trickle(Bytes(11)), length);

            NetworkContent content = await response.ReadAsync(10);

            Assert.Equal((NetworkFailure.TooLarge, 0), (content.Failure, content.Bytes.Length));
        }
    }

    [Fact]
    public async Task A_body_that_breaks_off_gives_its_failure()
    {
        using var response = Answer(new Trickle(Bytes(100), breaksAt: 50), 100);

        NetworkContent content = await response.ReadAsync(1000);

        Assert.Equal((NetworkFailure.ConnectionLost, "It broke off."), (content.Failure, content.Reason));
    }

    [Fact]
    public async Task A_failed_answer_reads_as_its_failure()
    {
        using var response = NetworkResponse.Failed("https://example.com/", NetworkFailure.HostNotFound, "Not found.");

        NetworkContent content = await response.ReadAsync(10);

        Assert.Equal((0, NetworkFailure.HostNotFound, "Not found."), (response.Status, content.Failure, content.Reason));
        Assert.Throws<ArgumentException>(() => NetworkResponse.Failed("", NetworkFailure.None, ""));
    }

    [Fact]
    public void A_header_is_found_whatever_its_case_and_the_first_one_counts()
    {
        using var response = new NetworkResponse("https://example.com/", 200, Stream.Null)
        {
            Headers = [new("Link", "one"), new("link", "two")],
        };

        Assert.Equal("one", response.Header("LINK"));
        Assert.Null(response.Header("ETag"));
    }

    private static NetworkResponse Answer(Stream body, long? length) =>
        new("https://example.com/", 200, body) { Length = length };

    private static byte[] Bytes(int count) => [.. Enumerable.Range(0, count).Select(i => (byte)(i * 7))];

    // Gives a body in pieces of odd sizes, as a connection does.
    private sealed class Trickle(byte[] bytes, int breaksAt = int.MaxValue) : MemoryStream(bytes, writable: false)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            if (Position >= breaksAt)
                throw new NetworkBodyException(NetworkFailure.ConnectionLost, "It broke off.");
            return Read(buffer.Span[..Math.Min(buffer.Length, 4099)]);
        }
    }
}
