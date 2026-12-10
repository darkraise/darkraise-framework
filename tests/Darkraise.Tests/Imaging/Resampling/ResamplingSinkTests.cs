using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Resampling;

public sealed class ResamplingSinkTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void The_sink_equals_Resize_under_every_chunking()
    {
        using PixelBuffer source = ResamplerTests.Noise(37, 29, PixelFormat.Rgba8, seed: 21);
        source.IccProfile = [1, 2, 3, 4];
        source.Orientation = 6;

        foreach (SizeI size in new[] { new SizeI(10, 8), new SizeI(60, 45), new SizeI(60, 8), new SizeI(10, 45) })
        {
            foreach (ResampleFilter filter in ResamplerTests.AllFilters)
            {
                var options = new ResampleOptions { Filter = filter };
                using PixelBuffer expected = Resampler.Resize(source, size, options, Ct);
                Assert.Equal(source.IccProfile, expected.IccProfile);
                Assert.Equal(6, expected.Orientation);
                byte[] bytes = ResamplerTests.Bytes(expected);

                foreach (int band in new[] { 1, 7, 29 })
                {
                    var inner = new RecordingSink();
                    using var sink = new ResamplingSink(inner, size, options, Ct);
                    Stream(sink, source, band);

                    Assert.Equal(bytes, inner.Bytes());
                    ImageHeader header = Assert.Single(inner.Headers);
                    Assert.Equal(size, header.Size);
                    Assert.Equal(new RectI(0, 0, size.Width, size.Height), header.Extent);
                    Assert.Equal(PixelFormat.Rgba8, header.Format);
                    Assert.Equal(source.IccProfile, header.IccProfile);
                    Assert.Equal(6, header.Orientation);
                    Assert.False(sink.HoldsBuffers);
                }
            }
        }
    }

    [Fact]
    public void The_rents_are_bounded()
    {
        AssertRentsUnder(new SizeI(16000, 16000), new SizeI(400, 400), 8 * 1024 * 1024);
        AssertRentsUnder(new SizeI(4000, 16000), new SizeI(4000, 4), 4 * 1024 * 1024);
    }

    [Fact]
    public void The_sink_refuses_in_Begin_and_stops_on_cancellation()
    {
        var inner = new RecordingSink();
        using (var sink = new ResamplingSink(inner, new SizeI(4, 4)))
        {
            var planar = new ImageHeader(new SizeI(8, 8), PixelFormat.YCbCr420Planar8, 1, null, new RectI(0, 0, 8, 8));
            var refused = Assert.Throws<CodecUnavailableException>(() => sink.Begin(planar));
            Assert.Contains(PixelFormat.YCbCr420Planar8.ToString(), refused.Message, StringComparison.Ordinal);
        }

        using (var sink = new ResamplingSink(inner, new SizeI(4, 4), new ResampleOptions { LinearLight = true }))
        {
            Assert.Throws<CodecUnavailableException>(() => sink.Begin(Header(8, 8, PixelFormat.Cmyk8)));
            Assert.Throws<CodecUnavailableException>(() =>
                sink.Begin(Header(8, 8, new PixelFormat(ColorModel.Lab, SampleType.UInt16)))
            );
        }

        using (
            var sink = new ResamplingSink(inner, new SizeI(4, 4), new ResampleOptions { SourceRegion = new RectI(6, 6, 4, 4) })
        )
        {
            Assert.Throws<CodecUnavailableException>(() => sink.Begin(Header(8, 8, PixelFormat.Rgba8)));
            Assert.False(sink.HoldsBuffers);
        }

        Assert.Empty(inner.Headers);
        Assert.Equal(0, inner.Calls);

        Assert.Throws<ArgumentOutOfRangeException>(() => new ResamplingSink(inner, new SizeI(0, 5)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ResamplingSink(inner, new SizeI(5, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ResamplingSink(inner, new SizeI(4, 4), new ResampleOptions { SourceRegion = new RectI(0, 0, 0, 4) })
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ResamplingSink(inner, new SizeI(4, 4), new ResampleOptions { Filter = (ResampleFilter)17 })
        );
        Assert.Throws<ArgumentNullException>(() => new ResamplingSink(null!, new SizeI(4, 4)));

        using PixelBuffer source = ResamplerTests.Noise(37, 29, PixelFormat.Rgba8, seed: 2);
        foreach (SizeI size in new[] { new SizeI(10, 8), new SizeI(60, 45), new SizeI(37, 29) })
        {
            foreach (ResampleFilter filter in new[] { ResampleFilter.Lanczos3, ResampleFilter.Nearest })
            {
                using var cancellation = new CancellationTokenSource();
                var cancelling = new RecordingSink { OnFirstRows = cancellation.Cancel };
                using var sink = new ResamplingSink(
                    cancelling,
                    size,
                    new ResampleOptions { Filter = filter },
                    cancellation.Token
                );

                Assert.Throws<OperationCanceledException>(() => Stream(sink, source, band: 1));
                Assert.Equal(1, cancelling.Calls);
            }
        }
    }

    [Fact]
    public void Rows_outside_the_region_are_skipped_and_a_sink_begins_again()
    {
        using PixelBuffer source = ResamplerTests.Noise(12, 10, PixelFormat.Rgba8, seed: 4);
        var region = new RectI(3, 2, 7, 6);
        var options = new ResampleOptions { Filter = ResampleFilter.Mitchell, SourceRegion = region };
        using PixelBuffer expected = Resampler.Resize(source, new SizeI(5, 4), options, Ct);

        var inner = new RecordingSink();
        using var sink = new ResamplingSink(inner, new SizeI(5, 4), options, Ct);
        Stream(sink, source, band: 3);
        Assert.Equal(ResamplerTests.Bytes(expected), inner.Bytes());

        // A second image through the same sink, and an image abandoned half way.
        Stream(sink, source, band: 10);
        Assert.Equal(2, inner.Headers.Count);
        Assert.Equal(ResamplerTests.Bytes(expected), inner.Bytes());

        sink.Begin(Header(12, 10, PixelFormat.Rgba8));
        sink.WriteRows(0, 0, 4, source.GetPlane(0).Span, source.GetStride(0));
        Assert.True(sink.HoldsBuffers);
        Assert.Throws<ArgumentException>(() => sink.WriteRows(0, 7, 1, source.GetRow(0, 7), source.GetStride(0)));
        sink.Dispose();
        Assert.False(sink.HoldsBuffers);
        Assert.Throws<InvalidOperationException>(() => sink.WriteRows(0, 4, 1, source.GetRow(0, 4), source.GetStride(0)));
    }

    private static void AssertRentsUnder(SizeI from, SizeI to, int limit)
    {
        const int Band = 64;
        int stride = from.Width * 4;
        byte[] rows = new byte[stride * Band];
        new Random(13).NextBytes(rows);
        var inner = new RecordingSink { Keep = false };
        var acquired = new List<int>();
        CodecBuffers.AcquiredForTests = acquired.Add;
        try
        {
            using var sink = new ResamplingSink(inner, to, new ResampleOptions { Filter = ResampleFilter.Lanczos3 }, Ct);
            sink.Begin(Header(from.Width, from.Height, PixelFormat.Rgba8));
            int rented = acquired.Count;
            Assert.True(sink.HoldsBuffers);
            Assert.True(acquired.Sum(bytes => (long)bytes) < limit, $"{from} to {to}: {acquired.Sum()} bytes rented");

            for (int y = 0; y < from.Height; y += Band)
            {
                sink.WriteRows(0, y, Math.Min(Band, from.Height - y), rows, stride);
            }

            Assert.Equal(rented, acquired.Count);
            Assert.False(sink.HoldsBuffers);
            Assert.Equal(to.Height, inner.Rows);
        }
        finally
        {
            CodecBuffers.AcquiredForTests = null;
        }
    }

    private static ImageHeader Header(int width, int height, PixelFormat format) =>
        new(new SizeI(width, height), format, 1, null, new RectI(0, 0, width, height));

    private static void Stream(ResamplingSink sink, PixelBuffer source, int band)
    {
        sink.Begin(
            new ImageHeader(
                new SizeI(source.Width, source.Height),
                source.Format,
                source.Orientation,
                source.IccProfile,
                new RectI(0, 0, source.Width, source.Height)
            )
        );
        int stride = source.GetStride(0);
        ReadOnlySpan<byte> plane = source.GetPlane(0).Span;
        for (int y = 0; y < source.Height; y += band)
        {
            int count = Math.Min(band, source.Height - y);
            sink.WriteRows(0, y, count, plane[(y * stride)..], stride);
        }
    }

    // Gathers the last image's rows and counts the calls it gets.
    private sealed class RecordingSink : IPixelSink
    {
        private byte[] _bytes = [];
        private int _rowBytes;

        public List<ImageHeader> Headers { get; } = [];

        public int Calls { get; private set; }

        public int Rows { get; private set; }

        public bool Keep { get; init; } = true;

        public Action? OnFirstRows { get; init; }

        public byte[] Bytes() => _bytes;

        public void Begin(ImageHeader header)
        {
            Headers.Add(header);
            Rows = 0;
            _rowBytes = header.Format.MinStride(0, header.Extent.Width);
            _bytes = Keep ? new byte[_rowBytes * header.Extent.Height] : [];
        }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            Calls++;
            Assert.Equal(0, plane);
            Assert.Equal(Rows, y);
            Rows += rowCount;
            if (Keep)
            {
                for (int r = 0; r < rowCount; r++)
                    rows.Slice(r * stride, _rowBytes).CopyTo(_bytes.AsSpan((y + r) * _rowBytes));
            }

            if (Calls == 1)
                OnFirstRows?.Invoke();
        }
    }
}
