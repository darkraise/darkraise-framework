using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs;

public sealed class BufferSinkTests
{
    [Fact]
    public void BufferSink_FillsTheExtent()
    {
        byte[] icc = [1, 2, 3];
        var header = new ImageHeader(new SizeI(10, 10), PixelFormat.Rgb8, 6, icc, new RectI(2, 3, 4, 5));
        int stride = 4 * 3;
        byte[] rows = new byte[stride * 5];
        new Random(8).NextBytes(rows);
        using var sink = new BufferSink();

        sink.Begin(header);
        int y = 0;
        foreach (int count in new[] { 1, 2, 0, 2 })
        {
            // A padded source stride proves only the row's pixels are copied.
            int paddedStride = stride + 5;
            byte[] padded = new byte[paddedStride * Math.Max(count, 1)];
            for (int r = 0; r < count; r++)
                rows.AsSpan((y + r) * stride, stride).CopyTo(padded.AsSpan(r * paddedStride));
            sink.WriteRows(0, y, count, padded, paddedStride);
            y += count;
        }
        using PixelBuffer buffer = sink.TakeBuffer();

        Assert.Equal(4, buffer.Width);
        Assert.Equal(5, buffer.Height);
        Assert.Equal(PixelFormat.Rgb8, buffer.Format);
        Assert.Equal(6, buffer.Orientation);
        Assert.Same(icc, buffer.IccProfile);
        for (int r = 0; r < 5; r++)
            Assert.Equal(rows.AsSpan(r * stride, stride).ToArray(), buffer.GetRow(0, r).ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADirectDecodeThatFailed_LeavesNoOldBytes(bool finished)
    {
        using var sink = new BufferSink();
        var header = new ImageHeader(new SizeI(4, 2), PixelFormat.Rgb8, 1, null, new RectI(0, 0, 4, 2));
        sink.BeginDirect(header).Span.Fill(7);
        if (finished)
            sink.EndDirect();

        using PixelBuffer buffer = sink.TakeBuffer();

        Assert.Equal(-1, buffer.GetPlane(0).Span.IndexOfAnyExcept(finished ? (byte)7 : (byte)0));
    }

    [Fact]
    public void APlaneOverArrayMaxLength_IsRefusedBeforeAllocating()
    {
        var acquired = new List<int>();
        CodecBuffers.AcquiredForTests = acquired.Add;
        try
        {
            using var sink = new BufferSink();
            var header = new ImageHeader(new SizeI(65535, 65535), PixelFormat.RgbaFloat, 1, null, new RectI(0, 0, 65535, 65535));

            Assert.Throws<LimitExceededException>(() => sink.Begin(header));
            Assert.Empty(acquired);
        }
        finally
        {
            CodecBuffers.AcquiredForTests = null;
        }
    }

    [Fact]
    public void TakeBuffer_HandsOverOnce()
    {
        var sink = new BufferSink();
        sink.Begin(new ImageHeader(new SizeI(2, 1), PixelFormat.Gray8, 1, null, new RectI(0, 0, 2, 1)));
        sink.WriteRows(0, 0, 1, [7, 9], 2);

        using PixelBuffer buffer = sink.TakeBuffer();
        Assert.Throws<InvalidOperationException>(sink.TakeBuffer);
        sink.Dispose();

        Assert.Equal([7, 9], buffer.GetRow(0, 0).ToArray());
    }
}
