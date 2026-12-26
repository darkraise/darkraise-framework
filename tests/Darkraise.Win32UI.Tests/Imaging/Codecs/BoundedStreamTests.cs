using Darkraise.Win32UI.Imaging;

namespace Darkraise.Imaging.Tests.Codecs;

public sealed unsafe class BoundedStreamTests
{
    private const int MediumFull = unchecked((int)0x80030070);

    private static int Write(BoundedStream stream, byte[] bytes, out uint written)
    {
        uint count = 99;
        int result;
        fixed (byte* p = bytes)
            result = stream.Write((nint)p, (uint)bytes.Length, (nint)(&count));
        written = count;
        return result;
    }

    [Fact]
    public void What_is_written_up_to_the_limit_is_kept_and_more_is_refused()
    {
        var stream = new BoundedStream(5);

        Assert.Equal(0, Write(stream, [1, 2, 3], out uint first));
        Assert.Equal(3u, first);
        Assert.Equal(MediumFull, Write(stream, [4, 5, 6], out uint second));
        Assert.Equal(0u, second);
        Assert.True(stream.Overflowed);
        Assert.Equal([1, 2, 3], stream.Written.ToArray());
    }

    [Fact]
    public void A_writer_may_go_back_and_fill_in_a_size()
    {
        var stream = new BoundedStream(100);
        Write(stream, [0, 0, 7, 8], out _);
        ulong position = 0;

        Assert.Equal(0, stream.Seek(0, 0, (nint)(&position)));
        Assert.Equal(0ul, position);
        Write(stream, [9], out _);
        Assert.Equal(0, stream.Seek(0, 2, (nint)(&position)));

        Assert.Equal(4ul, position);
        Assert.Equal([9, 0, 7, 8], stream.Written.ToArray());
        Assert.False(stream.Overflowed);
    }

    [Fact]
    public void A_write_beyond_the_end_leaves_zeros_between()
    {
        var stream = new BoundedStream(100);
        Write(stream, [1, 2, 3], out _);
        Assert.Equal(0, stream.SetSize(1));
        Assert.Equal(0, stream.Seek(4, 0, 0));

        Write(stream, [5], out _);

        Assert.Equal([1, 0, 0, 0, 5], stream.Written.ToArray());
    }

    [Fact]
    public void Positions_and_sizes_no_stream_can_have_are_refused()
    {
        var stream = new BoundedStream(100);

        Assert.True(stream.Seek(-1, 0, 0) < 0);
        Assert.True(stream.Seek(0, 3, 0) < 0);
        Assert.Equal(0, stream.Seek(long.MaxValue, 0, 0));
        Assert.True(stream.Seek(1, 1, 0) < 0);
        Assert.Equal(MediumFull, Write(stream, [1], out _));
        Assert.Equal(MediumFull, stream.SetSize(101));
    }

    [Fact]
    public void It_reads_back_and_tells_its_size()
    {
        var stream = new BoundedStream(100);
        Write(stream, [1, 2, 3], out _);
        stream.Seek(1, 0, 0);
        var bytes = new byte[4];
        uint read = 0;
        StreamStat stat = default;

        fixed (byte* p = bytes)
            Assert.Equal(0, stream.Read((nint)p, 4, (nint)(&read)));
        Assert.Equal(0, stream.Stat((nint)(&stat), 0));

        Assert.Equal(2u, read);
        Assert.Equal([2, 3, 0, 0], bytes);
        Assert.Equal((2u, 3ul), (stat.Type, stat.Size));
        Assert.Equal(80, sizeof(StreamStat));
    }
}
