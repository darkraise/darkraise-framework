using Darkraise.Imaging.Serving;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Serving;

[Collection(ServingMemoryGroup.Name)]
public sealed class CappedBufferStreamTests
{
    [Fact]
    public void Write_past_cap_throws()
    {
        var requests = new List<long>();
        Action<long>? previous = AllocationHook.Requested;
        AllocationHook.Requested = requests.Add;
        try
        {
            using var stream = new CappedBufferStream(100_000, "2");
            stream.Write(new byte[60_000]);
            stream.Write(new byte[40_000]);
            Assert.Equal(100_000, stream.Length);

            var past = Assert.Throws<ImageLimitExceededException>(() => stream.WriteByte(1));
            Assert.Contains("Output 2", past.Message, StringComparison.Ordinal);
            Assert.Contains("100000", past.Message, StringComparison.Ordinal);
            Assert.Equal(100_000, stream.Length);
            Assert.Equal([CappedBufferStream.ChunkBytes, CappedBufferStream.ChunkBytes], requests);
        }
        finally
        {
            AllocationHook.Requested = previous;
        }
    }

    [Fact]
    public void Charge_counts_against_the_cap()
    {
        using var stream = new CappedBufferStream(100_000, "0");
        stream.Write(new byte[60_000]);

        Assert.Throws<ImageLimitExceededException>(() => stream.Charge(50_000));
        stream.Charge(40_000);
        Assert.Throws<ImageLimitExceededException>(() => stream.WriteByte(1));

        stream.Release(10_000);
        stream.Write(new byte[10_000]);
        Assert.Equal(70_000, stream.Length);
        Assert.Equal(30_000, stream.Retained);
    }

    [Fact]
    public void Releasing_more_than_was_charged_is_refused()
    {
        using var stream = new CappedBufferStream(100_000, "0");
        stream.Charge(1_000);

        Assert.Throws<InvalidOperationException>(() => stream.Release(1_001));
        Assert.Equal(1_000, stream.Retained);
    }

    [Fact]
    public void Seek_and_patch()
    {
        using var stream = new CappedBufferStream(1_000, "0");
        stream.Write([0, 1, 2, 3, 4, 5, 6, 7, 8, 9]);
        stream.Seek(4, SeekOrigin.Begin);
        stream.Write([40, 50]);
        using var copy = new MemoryStream();

        stream.CopyTo(copy, CancellationToken.None);

        Assert.Equal([0, 1, 2, 3, 40, 50, 6, 7, 8, 9], copy.ToArray());
        stream.Position = 3;
        byte[] read = new byte[4];
        Assert.Equal(4, stream.Read(read));
        Assert.Equal([3, 40, 50, 6], read);
    }

    [Fact]
    public void Bytes_span_chunks()
    {
        using var stream = new CappedBufferStream(1_000_000, "0");
        byte[] data = new byte[200_000];
        new Random(3).NextBytes(data);
        stream.Write(data.AsSpan(0, 70_000));
        stream.Write(data.AsSpan(70_000));
        using var copy = new MemoryStream();

        stream.CopyTo(copy, CancellationToken.None);

        Assert.Equal(data, copy.ToArray());
    }
}
