using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs;

public sealed class SliceSourceTests
{
    private static readonly byte[] Bytes = [.. Enumerable.Range(0, 100).Select(i => (byte)i)];

    [Fact]
    public void Clips_reads_to_its_range()
    {
        using var inner = new RecordingByteSource(ByteSource.FromMemory(Bytes));
        using var slice = new SliceSource(inner, 10, 20);
        byte[] five = new byte[5];
        byte[] ten = new byte[10];
        byte[] one = new byte[1];

        Assert.Equal(20, slice.Length);
        Assert.Equal(5, slice.ReadAt(0, five));
        Assert.Equal(Bytes[10..15], five);
        Assert.Equal(5, slice.ReadAt(15, ten));
        Assert.Equal(Bytes[25..30], ten[..5]);
        Assert.Equal(0, slice.ReadAt(20, one));
        Assert.Equal(0, slice.ReadAt(long.MaxValue, one));
        Assert.NotEmpty(inner.Reads);
        Assert.All(inner.Reads, read => Assert.True(read.Offset >= 10 && read.Offset + read.Count <= 30, $"{read}"));
        Assert.Equal(10, new SliceSource(inner, 90, 50).Length);
        Assert.Equal(0, new SliceSource(inner, 150, 10).Length);
    }

    [Fact]
    public void A_negative_offset_is_refused()
    {
        using var slice = new SliceSource(ByteSource.FromMemory(Bytes), 10, 20);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            slice.ReadAt(-1, new byte[1]);
        });
    }

    [Fact]
    public void Disposing_the_view_leaves_the_source_open()
    {
        using IByteSource inner = ByteSource.FromMemory(Bytes);
        new SliceSource(inner, 10, 20).Dispose();
        byte[] one = new byte[1];

        Assert.Equal(1, inner.ReadAt(42, one));
        Assert.Equal(42, one[0]);
    }
}
