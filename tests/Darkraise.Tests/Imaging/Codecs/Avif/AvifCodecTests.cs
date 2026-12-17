using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Avif.Container;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tests.Codecs.Heif;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

public sealed class AvifCodecTests
{
    [Fact]
    public void Registered_for_decode_and_encode()
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();

        var codec = Assert.IsType<AvifCodec>(registry.Find("avif", CodecCapabilities.Encode));
        Assert.Same(codec, registry.Find("avif", CodecCapabilities.Decode));
        Assert.Equal(
            CodecCapabilities.Decode
                | CodecCapabilities.MultiFrameDecode
                | CodecCapabilities.Encode
                | CodecCapabilities.MultiFrameEncode,
            codec.Capabilities
        );
        Assert.Equal(
            [PixelFormat.Gray8, PixelFormat.Gray16, PixelFormat.Rgb8, PixelFormat.Rgba8, PixelFormat.Rgb16, PixelFormat.Rgba16],
            codec.EncodeFormats
        );
        Assert.Equal(32, codec.SniffLength);

        using PixelBuffer image = PixelBuffer.Allocate(24, 16, PixelFormat.Rgb8);
        image.GetPlane(0).Span.Fill(0x80);
        using var file = new MemoryStream();
        registry.Encode("avif", [new EncodeFrame(image)], file, new AvifEncoderOptions { Speed = 9 });
        using IByteSource source = ByteSource.FromMemory(file.ToArray());
        Assert.Equal("avif", registry.Detect(source)?.Id);
        ImageInfo info = registry.Identify(source);
        Assert.Equal((24, 16, 1), (info.Width, info.Height, info.FrameCount));
        using var sink = new BufferSink();
        registry.Decode(source, new DecodeRequest(), sink);
        using PixelBuffer decoded = sink.TakeBuffer();
        Assert.Equal((24, 16, PixelFormat.Rgb8), (decoded.Width, decoded.Height, decoded.Format));
        Assert.True(codec.Sniff(file.ToArray().AsSpan(0, 32)));

        Assert.True(codec.Sniff(Ftyp("avif", "mif1", "miaf")));
        Assert.True(codec.Sniff(Ftyp("mif1", "miaf", "avif")));
        Assert.True(codec.Sniff(Ftyp("avis", "avif", "msf1")));
        Assert.True(codec.Sniff(Ftyp("msf1", "iso8", "avis")));
        Assert.False(codec.Sniff(Ftyp("heic", "mif1", "heic")));
        Assert.False(codec.Sniff(Ftyp("mif1", "heic", "miaf")));
        Assert.False(codec.Sniff(Ftyp("avif").AsSpan(0, 11)));
        Assert.False(codec.Sniff("\0\0\0\x14ftzpavif\0\0\0\0avif"u8));
    }

    // Decision 4: the encoder writes the frame's orientation as irot and imir (libavif's exif.c table), which the
    // decoder reports as the orientation it read, never applying it.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void Orientation_round_trips_through_irot_and_imir(int orientation)
    {
        using PixelBuffer image = PixelBuffer.Allocate(24, 16, PixelFormat.Rgba8);
        image.GetPlane(0).Span.Fill(0xC0);
        image.Orientation = orientation;
        var codec = new AvifCodec();
        using var file = new MemoryStream();
        codec.Encode([new EncodeFrame(image)], file, new AvifEncoderOptions { Speed = 9 }, CancellationToken.None);
        byte[] bytes = file.ToArray();

        Assert.Equal(orientation is 1, IndexOf(bytes, "irot"u8) < 0 && IndexOf(bytes, "imir"u8) < 0);
        using IByteSource source = ByteSource.FromMemory(bytes);
        ImageInfo info = codec.Identify(source, DecodeLimits.Default, CancellationToken.None);
        Assert.Equal(orientation, info.Orientation);
        Assert.Equal((24, 16), (info.Width, info.Height));
        using var sink = new BufferSink();
        ImageInfo decodedInfo = codec.Decode(source, new DecodeRequest(), sink, CancellationToken.None);
        Assert.Equal(orientation, decodedInfo.Orientation);
        using PixelBuffer decoded = sink.TakeBuffer();
        Assert.Equal((24, 16), (decoded.Width, decoded.Height));
    }

    // Decision 4 writes irot and imir into a sequence's sample entry too; the track path reads them back from there.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(6)]
    [InlineData(7)]
    public void Sequence_orientation_round_trips_through_the_sample_entry(int orientation)
    {
        using PixelBuffer image = PixelBuffer.Allocate(24, 16, PixelFormat.Rgba8);
        image.GetPlane(0).Span.Fill(0xC0);
        image.Orientation = orientation;
        var codec = new AvifCodec();
        using var file = new MemoryStream();
        codec.Encode(
            [new EncodeFrame(image, TimeSpan.FromMilliseconds(100)), new EncodeFrame(image, TimeSpan.FromMilliseconds(100))],
            file,
            new AvifEncoderOptions { Speed = 9 },
            CancellationToken.None
        );
        using IByteSource source = ByteSource.FromMemory(file.ToArray());

        ImageInfo info = codec.Identify(source, DecodeLimits.Default, CancellationToken.None);
        Assert.Equal(2, info.FrameCount);
        Assert.Equal(orientation, info.Orientation);
        using var sink = new BufferSink();
        ImageInfo decodedInfo = codec.Decode(source, new DecodeRequest(), sink, CancellationToken.None);
        Assert.Equal(orientation, decodedInfo.Orientation);
        using PixelBuffer decoded = sink.TakeBuffer();
        Assert.Equal((24, 16), (decoded.Width, decoded.Height));
    }

    // A clap in the sample entry crops a sequence as one on an item crops a still: every frame is the uncropped frame's
    // clean aperture, here 18x10 moved one pixel right and one up from the centre of 24x16, so at (4, 2).
    [Fact]
    public void A_sample_entry_clap_crops_every_frame()
    {
        using PixelBuffer image = PixelBuffer.Allocate(24, 16, PixelFormat.Rgb8);
        for (int y = 0; y < 16; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            for (int x = 0; x < 24; x++)
                row.Slice(3 * x, 3).CopyTo([(byte)(x * 10), (byte)(y * 15), (byte)(255 - (x * y))]);
        }

        var codec = new AvifCodec();
        using var encoded = new MemoryStream();
        codec.Encode(
            [new EncodeFrame(image, TimeSpan.FromMilliseconds(100)), new EncodeFrame(image, TimeSpan.FromMilliseconds(100))],
            encoded,
            new AvifEncoderOptions { Speed = 9 },
            CancellationToken.None
        );
        byte[] plain = encoded.ToArray();
        byte[] cropped = IsoEdit.InsertInSampleEntry(plain, HeifTestFile.Clap(18, 1, 10, 1, 1, 1, -1, 1).Box);

        using IByteSource croppedSource = ByteSource.FromMemory(cropped);
        ImageInfo info = codec.Identify(croppedSource, DecodeLimits.Default, CancellationToken.None);
        Assert.Equal((18, 10, 2), (info.Width, info.Height, info.FrameCount));
        var whole = new FrameBuffers();
        codec.DecodeFrames(ByteSource.FromMemory(plain), new DecodeRequest(), whole, CancellationToken.None);
        var clean = new FrameBuffers();
        codec.DecodeFrames(croppedSource, new DecodeRequest(), clean, CancellationToken.None);
        Assert.Equal(2, clean.Sinks.Count);
        for (int frame = 0; frame < 2; frame++)
        {
            using PixelBuffer full = whole.Sinks[frame].TakeBuffer();
            using PixelBuffer part = clean.Sinks[frame].TakeBuffer();
            Assert.Equal((18, 10, full.Format), (part.Width, part.Height, part.Format));
            int pixel = full.Format.BytesPerPixel(0);
            for (int y = 0; y < 10; y++)
            {
                Assert.True(
                    part.GetRow(0, y).SequenceEqual(full.GetRow(0, y + 2).Slice(4 * pixel, 18 * pixel)),
                    $"frame {frame} row {y} is not the uncropped frame's row {y + 2} from column 4"
                );
            }
        }
    }

    private sealed class FrameBuffers : IFrameSink
    {
        public List<BufferSink> Sinks { get; } = [];

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            var sink = new BufferSink();
            Sinks.Add(sink);
            return sink;
        }
    }

    private static int IndexOf(byte[] data, ReadOnlySpan<byte> type) => data.AsSpan().IndexOf(type);

    [Fact]
    public void Brands_past_the_box_are_not_read()
    {
        byte[] header = Ftyp("mif1", "miaf");
        byte[] followed = [.. header, .. "\0\0\0\x08avif"u8];

        Assert.False(new AvifCodec().Sniff(followed));
    }

    [Fact]
    public void Option_validation()
    {
        Assert.ThrowsAny<ArgumentException>(() => new AvifEncoderOptions { Speed = 7 });
        Assert.ThrowsAny<ArgumentException>(() => new AvifEncoderOptions { Speed = 0 });
        Assert.ThrowsAny<ArgumentException>(() => new AvifEncoderOptions { Quality = 101 });
        Assert.ThrowsAny<ArgumentException>(() => new AvifEncoderOptions { Quality = -1 });
        Assert.ThrowsAny<ArgumentException>(() => new AvifEncoderOptions { BitDepth = 9 });
        Assert.ThrowsAny<ArgumentException>(() => new AvifEncoderOptions { BitDepth = 16 });
        Assert.ThrowsAny<ArgumentException>(() => new AvifEncoderOptions { AlphaQuality = -1 });
        Assert.ThrowsAny<ArgumentException>(() => new AvifEncoderOptions { AlphaQuality = 101 });
        Assert.ThrowsAny<ArgumentException>(() => new AvifEncoderOptions { LoopCount = -1 });
        Assert.ThrowsAny<ArgumentException>(() => new AvifEncoderOptions { Subsampling = (ChromaSubsampling)3 });
        Assert.ThrowsAny<ArgumentException>(() => new AvifEncoderOptions { Matrix = (AvifMatrix)4 });

        var options = new AvifEncoderOptions
        {
            Speed = 9,
            Quality = 0,
            AlphaQuality = 100,
            BitDepth = 12,
            LoopCount = 3,
        };
        Assert.Equal(
            (9, 0, 100, 12, 3),
            (options.Speed, options.Quality, options.AlphaQuality, options.BitDepth, options.LoopCount)
        );
        Assert.Null(new AvifEncoderOptions { BitDepth = null }.BitDepth);

        var defaults = new AvifEncoderOptions();
        Assert.Equal(60, defaults.Quality);
        Assert.Null(defaults.AlphaQuality);
        Assert.False(defaults.Lossless);
        Assert.Equal(6, defaults.Speed);
        Assert.Null(defaults.BitDepth);
        Assert.Equal(ChromaSubsampling.Y420, defaults.Subsampling);
        Assert.Equal(AvifMatrix.Bt601, defaults.Matrix);
        Assert.True(defaults.FullRange);
        Assert.Equal(0, defaults.LoopCount);
    }

    [Fact]
    public void Encode_refuses_formats_outside_the_list()
    {
        using PixelBuffer bgra = PixelBuffer.Allocate(4, 4, PixelFormat.Bgra8);
        using var output = new MemoryStream();

        Assert.Throws<ArgumentException>(() =>
            new AvifCodec().Encode([new EncodeFrame(bgra)], output, new AvifEncoderOptions(), CancellationToken.None)
        );
        Assert.Throws<ArgumentException>(() =>
            new AvifCodec().Encode([], output, new AvifEncoderOptions(), CancellationToken.None)
        );
        Assert.Equal(0, output.Length);
    }

    private static byte[] Ftyp(string major, params string[] compatible)
    {
        byte[] box = new byte[16 + (compatible.Length * 4)];
        box[3] = (byte)box.Length;
        "ftyp"u8.CopyTo(box.AsSpan(4));
        System.Text.Encoding.ASCII.GetBytes(major).CopyTo(box, 8);
        for (int i = 0; i < compatible.Length; i++)
            System.Text.Encoding.ASCII.GetBytes(compatible[i]).CopyTo(box, 16 + (i * 4));
        return box;
    }
}
