using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Avif.Container;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

public sealed class AvifCodecTests
{
    [Fact]
    public void Registered_encode_only()
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();

        var codec = Assert.IsType<AvifCodec>(registry.Find("avif", CodecCapabilities.Encode));
        Assert.Equal(CodecCapabilities.Encode | CodecCapabilities.MultiFrameEncode, codec.Capabilities);
        Assert.Null(registry.Find("avif", CodecCapabilities.Decode));
        Assert.Equal(
            [PixelFormat.Gray8, PixelFormat.Gray16, PixelFormat.Rgb8, PixelFormat.Rgba8, PixelFormat.Rgb16, PixelFormat.Rgba16],
            codec.EncodeFormats
        );
        Assert.Equal(32, codec.SniffLength);

        // A still in the layout avifenc writes: the brands and boxes of libavif 1.4.2.
        using var file = new MemoryStream();
        AvifStillWriter.Write(
            file,
            new AvifItem([0x12, 0x00], [0x81, 0x00, 0x0C, 0x00], new SizeI(8, 8), 8, 3),
            null,
            null,
            null,
            null,
            new AvifColourBox(1, 13, 6, true)
        );
        using IByteSource source = ByteSource.FromMemory(file.ToArray());
        Assert.Null(registry.Detect(source));
        using var sink = new BufferSink();
        Assert.Throws<CodecUnavailableException>(() => registry.Decode(source, new DecodeRequest(), sink));
        Assert.Throws<NotSupportedException>(() => codec.Identify(source, DecodeLimits.Default, CancellationToken.None));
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
