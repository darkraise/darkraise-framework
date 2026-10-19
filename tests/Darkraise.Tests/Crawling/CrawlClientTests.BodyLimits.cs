using System.Text;
using Darkraise.Crawling;
using Darkraise.Crawling.Models;

namespace Darkraise.Tests.Crawling;

public sealed partial class CrawlClientTests
{
    [Theory]
    [InlineData(int.MaxValue, 11, 1)]
    [InlineData(int.MaxValue, 11, 81_920)]
    [InlineData(10, 10, 1)]
    [InlineData(10, 10, 81_920)]
    [InlineData(10, 11, 1)]
    [InlineData(10, 11, 81_920)]
    [InlineData(1, 1, 1)]
    [InlineData(1, 1, 81_920)]
    [InlineData(1, 2, 1)]
    [InlineData(1, 2, 81_920)]
    public async Task FetchAsync_HandlesAcceptedBodyLimitsWithoutSentinelOverflow(int limit, int length, int chunkSize)
    {
        var expected = new string('x', length);
        using var body = new LimitedReadStream(Encoding.UTF8.GetBytes(expected), chunkSize);
        var transport = new RecordingTransport()
            .Add("https://isach.info/robots.txt", 200, "text/plain", "User-agent: *\nAllow: /\n")
            .AddStream("https://isach.info/search/story_result.php?search=test", 200, "text/html", body);
        var client = new CrawlClient(transport, TimeProvider.System);

        var result = await client.FetchAsync(SearchRequest(), Policy(maxBodyBytes: limit));

        if (length > limit)
        {
            Assert.Equal(CrawlFailureCode.BodyLimitExceeded, result.FailureCode);
            Assert.Null(result.Body);
        }
        else
        {
            Assert.True(result.IsSuccess, result.Diagnostic);
            Assert.Equal(expected, result.Body);
        }
        Assert.False(body.CanRead);
    }

    private sealed class LimitedReadStream(byte[] bytes, int chunkSize) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, chunkSize)], cancellationToken);
    }
}
