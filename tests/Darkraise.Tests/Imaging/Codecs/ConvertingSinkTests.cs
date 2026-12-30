using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs;

public sealed class ConvertingSinkTests
{
    private const int Width = 3;
    private const int Height = 2;

    [Fact]
    public void EqualFormats_PassTheSameSpanThrough()
    {
        var recorder = new RecordingSink();
        var sink = new ConvertingSink(recorder, PixelFormat.Bgra8);
        ImageHeader header = Header(PixelFormat.Bgra8);
        byte[] rows = new byte[24 * Height];
        recorder.Watched = rows;

        sink.Begin(header);
        sink.WriteRows(0, 0, Height, rows, 24);

        Assert.Same(header, recorder.Header);
        WriteCall call = Assert.Single(recorder.Calls);
        Assert.True(call.SameMemory);
        Assert.Equal(24, call.Stride);
    }

    [Fact]
    public void DifferentFormats_ConvertRows()
    {
        var recorder = new RecordingSink();
        var sink = new ConvertingSink(recorder, f => f.SampleType == SampleType.UInt16 ? PixelFormat.Bgra16 : PixelFormat.Bgra8);
        ImageHeader header = Header(PixelFormat.Gray16) with { Orientation = 6, IccProfile = [1, 2, 3] };
        ushort[] samples = [0, 257, 32768, 65535, 1, 4096];
        byte[] rows = MemoryMarshal.AsBytes(samples.AsSpan()).ToArray();

        sink.Begin(header);
        sink.WriteRows(0, 0, Height, rows, Width * 2);

        Assert.Equal(header with { Format = PixelFormat.Bgra16 }, recorder.Header);
        int targetStride = PixelFormat.Bgra16.MinStride(0, Width);
        byte[] expected = new byte[targetStride * Height];
        PixelConverter.ConvertRows(
            PixelFormat.Gray16,
            rows,
            Width * 2,
            PixelFormat.Bgra16,
            expected,
            targetStride,
            Width,
            Height
        );
        WriteCall call = Assert.Single(recorder.Calls);
        Assert.Equal(targetStride, call.Stride);
        Assert.Equal(Height, call.RowCount);
        Assert.Equal(expected, call.Rows);
    }

    [Fact]
    public void UnsupportedPair_ThrowsCodecUnavailableFromBegin()
    {
        var recorder = new RecordingSink();
        var sink = new ConvertingSink(recorder, PixelFormat.Bgra8);

        CodecUnavailableException error = Assert.Throws<CodecUnavailableException>(() =>
            sink.Begin(Header(PixelFormat.YCbCr420Planar8))
        );

        Assert.Contains("YCbCr420Planar8", error.Message, StringComparison.Ordinal);
        Assert.Contains("Bgra8", error.Message, StringComparison.Ordinal);
        Assert.Null(recorder.Header);
        Assert.Empty(recorder.Calls);
    }

    [Fact]
    public void ChooseFormat_PicksTheTargetOnlyWhenTheCodecOffersIt()
    {
        var sink = new ConvertingSink(new RecordingSink(), PixelFormat.Bgra8);

        Assert.Equal(PixelFormat.Bgra8, sink.ChooseFormat(PixelFormat.Rgba8, [PixelFormat.Rgba8, PixelFormat.Bgra8]));
        Assert.Equal(PixelFormat.Rgba8, sink.ChooseFormat(PixelFormat.Rgba8, [PixelFormat.Rgba8]));
    }

    [Fact]
    public void ChooseFormat_KeepsANativeFormatThatConvertsToTheTarget()
    {
        var sink = new ConvertingSink(new RecordingSink(), PixelFormat.Bgra8);

        Assert.Equal(PixelFormat.Rgba8, sink.ChooseFormat(PixelFormat.Rgba8, [PixelFormat.Rgba8, PixelFormat.Rgb16]));
    }

    [Fact]
    public void ChooseFormat_TakesTheFirstOfferThatConvertsWhenTheNativeFormatDoesNot()
    {
        var lab8 = new PixelFormat(ColorModel.Lab, SampleType.UInt8);
        var lab16 = new PixelFormat(ColorModel.Lab, SampleType.UInt16);
        var bgraPremultiplied = new PixelFormat(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Premultiplied, ChannelOrder.Bgr);
        Assert.False(PixelConverter.CanConvert(lab8, bgraPremultiplied));

        var premultiplied = new ConvertingSink(new RecordingSink(), bgraPremultiplied);
        Assert.Equal(PixelFormat.Rgb8, premultiplied.ChooseFormat(lab8, [lab8, PixelFormat.Rgb8, PixelFormat.Rgb16]));

        // Each offer is held to the target chosen for it.
        var byDepth = new ConvertingSink(
            new RecordingSink(),
            source => source.SampleType == SampleType.UInt16 ? PixelFormat.Rgba16 : PixelFormat.Bgra8
        );
        Assert.Equal(PixelFormat.Rgb16, byDepth.ChooseFormat(lab16, [lab16, PixelFormat.Rgb16, PixelFormat.Rgb8]));
    }

    [Fact]
    public void ChooseFormat_FallsBackToTheNativeFormatWhenNoOfferConverts()
    {
        var sink = new ConvertingSink(new RecordingSink(), PixelFormat.Bgra8);

        Assert.Equal(PixelFormat.YCbCr420Planar8, sink.ChooseFormat(PixelFormat.YCbCr420Planar8, [PixelFormat.YCbCr420Planar8]));
    }

    private static ImageHeader Header(PixelFormat format) =>
        new(new SizeI(Width, Height), format, 1, null, new RectI(0, 0, Width, Height));

    private sealed record WriteCall(int Plane, int Y, int RowCount, byte[] Rows, int Stride, bool SameMemory);

    private sealed class RecordingSink : IPixelSink
    {
        public byte[]? Watched { get; set; }
        public ImageHeader? Header { get; private set; }
        public List<WriteCall> Calls { get; } = [];

        public void Begin(ImageHeader header) => Header = header;

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            bool same =
                Watched is not null
                && Unsafe.AreSame(ref MemoryMarshal.GetReference(rows), ref MemoryMarshal.GetArrayDataReference(Watched));
            Calls.Add(new WriteCall(plane, y, rowCount, rows.ToArray(), stride, same));
        }
    }
}
