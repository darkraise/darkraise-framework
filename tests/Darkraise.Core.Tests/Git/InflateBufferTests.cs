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

    private static byte[] Deflate(byte[] content)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Fastest))
            zlib.Write(content);
        return output.ToArray();
    }

    private static ZLibStream Inflating(byte[] compressed) => new(new MemoryStream(compressed), CompressionMode.Decompress);

    private static byte[] Read(byte[] compressed, int size)
    {
        using var zlib = Inflating(compressed);
        return InflateBuffer.Read(zlib, size, () => Inflating(compressed), "Test data");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(InflateBuffer.SinglePassLimit - 1)]
    [InlineData(InflateBuffer.SinglePassLimit)]
    [InlineData(InflateBuffer.SinglePassLimit + 1)]
    [InlineData(InflateBuffer.SinglePassLimit * 5 / 2)]
    public void Reads_exactly_the_declared_size(int size)
    {
        var content = Pattern(size);

        var result = Read(Deflate(content), size);

        Assert.Equal(size, result.Length);
        Assert.True(content.AsSpan().SequenceEqual(result));
    }

    [Fact]
    public void A_large_object_allocates_little_beyond_its_own_size()
    {
        const int size = InflateBuffer.SinglePassLimit * 5 / 2;
        var compressed = Deflate(Pattern(size));
        var before = GC.GetAllocatedBytesForCurrentThread();

        Read(compressed, size);

        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < size + 4 * 1024 * 1024);
    }

    [Theory]
    [InlineData(10, 9, "shorter")]
    [InlineData(10, 11, "longer")]
    [InlineData(InflateBuffer.SinglePassLimit + 10, InflateBuffer.SinglePassLimit + 9, "shorter")]
    [InlineData(InflateBuffer.SinglePassLimit + 10, InflateBuffer.SinglePassLimit + 11, "longer")]
    public void Data_of_another_length_than_declared_is_invalid_data(int declared, int available, string expected)
    {
        var failure = Assert.Throws<InvalidDataException>(() => Read(Deflate(Pattern(available)), declared));

        Assert.Equal($"Test data is {expected} than its header says.", failure.Message);
    }
}
