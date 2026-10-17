using System.IO.Compression;
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class InflateBufferTests
{
    private static byte[] Pattern(int length)
    {
        var bytes = new byte[length];
        for (var i = 0; i < bytes.Length; i++)
            bytes[i] = (byte)(i * 31 + (i >> 12));
        return bytes;
    }

    private static MemoryStream Deflated(byte[] content)
    {
        var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Fastest, leaveOpen: true))
            zlib.Write(content);
        output.Position = 0;
        return output;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(InflateBuffer.InitialLimit - 1)]
    [InlineData(InflateBuffer.InitialLimit)]
    [InlineData(InflateBuffer.InitialLimit + 1)]
    [InlineData(InflateBuffer.InitialLimit * 5 / 2)]
    public void Reads_exactly_the_declared_size_across_buffer_growth(int size)
    {
        var content = Pattern(size);
        using var zlib = new ZLibStream(Deflated(content), CompressionMode.Decompress);

        var result = InflateBuffer.TryReadExactly(zlib, size);

        Assert.NotNull(result);
        Assert.Equal(size, result.Length);
        Assert.True(content.AsSpan().SequenceEqual(result));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(InflateBuffer.InitialLimit + 10)]
    public void A_stream_shorter_than_the_declared_size_returns_null(int available)
    {
        using var zlib = new ZLibStream(Deflated(Pattern(available)), CompressionMode.Decompress);

        Assert.Null(InflateBuffer.TryReadExactly(zlib, available + 1));
    }
}
