using System.Buffers;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Pixels;

public sealed class PixelBufferTests
{
    [Fact]
    public void Allocate_GivesOneRowSpanPerPlane()
    {
        using PixelBuffer planar = PixelBuffer.Allocate(5, 3, PixelFormat.YCbCr420Planar8);

        Assert.Equal(3, planar.Format.PlaneCount);
        Assert.Equal(5, planar.GetRow(0, 2).Length);
        Assert.Equal(3, planar.GetRow(1, 1).Length);
        Assert.Equal(3, planar.GetRow(2, 1).Length);
        for (int plane = 0; plane < 3; plane++)
        {
            Assert.True(planar.GetStride(plane) >= PixelFormat.YCbCr420Planar8.MinStride(plane, 5));
        }

        using PixelBuffer interleaved = PixelBuffer.Allocate(5, 3, PixelFormat.Rgba16);
        Assert.Equal(40, interleaved.GetRow(0, 2).Length);
        Assert.True(interleaved.GetStride(0) >= 40);
    }

    [Fact]
    public void Dispose_ThenUse_Throws()
    {
        PixelBuffer buffer = PixelBuffer.Allocate(4, 4, PixelFormat.Bgra8);
        buffer.Dispose();

        Assert.Throws<ObjectDisposedException>(() => buffer.GetRow(0, 0).Length);
        Assert.Throws<ObjectDisposedException>(() => buffer.GetPlane(0));
        Assert.Throws<ObjectDisposedException>(() => buffer.Width);
    }

    [Fact]
    public void Wrap_SharesAndNeverReleasesTheCallersMemory()
    {
        byte[] array = new byte[40];
        PixelBuffer buffer = PixelBuffer.Wrap(array, 4, 2, PixelFormat.Bgra8, 20);

        buffer.GetRow(0, 1)[0] = 0x5A;
        Assert.Equal(0x5A, array[20]);

        buffer.Dispose();
        Assert.Equal(0x5A, array[20]);
        array[21] = 0x33;
        Assert.Equal(0x33, array[21]);
    }

    [Fact]
    public void APlaneOverArrayMaxLength_IsRefusedBeforeAllocating()
    {
        var acquired = new List<int>();
        CodecBuffers.AcquiredForTests = acquired.Add;
        try
        {
            Assert.Throws<LimitExceededException>(() => PixelBuffer.Allocate(65_535, 65_535, PixelFormat.RgbaFloat));
        }
        finally
        {
            CodecBuffers.AcquiredForTests = null;
        }

        Assert.Empty(acquired);
    }

    [Fact]
    public void An_allocated_plane_is_cleared()
    {
        const int Width = 64;
        const int Height = 64;
        byte[] dirty = ArrayPool<byte>.Shared.Rent(Width * Height * 4);
        dirty.AsSpan().Fill(0xAB);
        ArrayPool<byte>.Shared.Return(dirty);

        using var buffer = PixelBuffer.Allocate(Width, Height, PixelFormat.Rgba8);

        Assert.True(buffer.GetPlane(0).Span.IndexOfAnyExcept((byte)0) < 0, "The plane holds a byte the pool left in it.");
    }
}
