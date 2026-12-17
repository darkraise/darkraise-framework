using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.Heic;

// D9, D10: the codec's surface, its sniff against AVIF's, and its place in the default registry.
public sealed class HeicCodecTests
{
    public static TheoryData<string, string, bool, bool> Brands() =>
        new()
        {
            // major, compatible brands, HEIC claims, AVIF claims
            { "heic", "mif1heic", true, false },
            { "mif1", "mif1heic", true, false },
            { "heix", "mif1", true, false },
            { "heim", "", true, false },
            { "heis", "", true, false },
            { "mif1", "mif1", false, false },
            { "mif1", "hevc", false, false },
            { "hevc", "hevx", false, false },
            { "avif", "mif1heic", false, true },
            { "heic", "mif1avif", true, false },
            { "msf1", "heicavif", true, true },
        };

    [Theory]
    [MemberData(nameof(Brands))]
    public void Sniff_claims_heic_brands_and_leaves_avif_files_to_avif(string major, string compatible, bool heic, bool avif)
    {
        byte[] box = [.. Ftyp(major, compatible), .. new byte[32]];
        Assert.Equal(heic, new HeicCodec().Sniff(box.AsSpan(0, 32)));
        Assert.Equal(avif, new AvifCodec().Sniff(box.AsSpan(0, 32)));
    }

    [Fact]
    public void The_default_registry_resolves_heic_files()
    {
        byte[] file = HeicCorpus.File(HeicCorpus.Row("single-8bit"));
        var registry = CodecRegistry.CreateDefault();

        Assert.Equal("heic", registry.Detect(ByteSource.FromMemory(file))?.Id);
        Assert.Equal("heic", registry.Identify(ByteSource.FromMemory(file)).FormatId);
        using PixelBuffer buffer = registry.DecodeToBuffer(ByteSource.FromMemory(file));
        Assert.Equal(128, buffer.Width);
        Assert.Equal(96, buffer.Height);
    }

    [Fact]
    public void The_codec_decodes_one_frame_and_does_not_encode()
    {
        var codec = new HeicCodec();
        Assert.Equal(CodecCapabilities.Decode, codec.Capabilities);
        Assert.Empty(codec.EncodeFormats);
        Assert.Equal(MetadataSupport.IccProfile | MetadataSupport.Exif | MetadataSupport.Xmp, codec.MetadataSupport);
        Assert.Equal("heic", codec.Format.Id);
        Assert.Equal(["image/heic", "image/heif"], codec.Format.MimeTypes);
        Assert.Equal([".heic", ".heif", ".hif"], codec.Format.Extensions);
        byte[] file = HeicCorpus.File(HeicCorpus.Row("single-8bit"));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            codec.Decode(
                ByteSource.FromMemory(file),
                new DecodeRequest { Frame = 1 },
                new MemoryPixelSink(),
                CancellationToken.None
            )
        );
        Assert.Throws<NotSupportedException>(() =>
            codec.Encode([], new MemoryStream(), new EncoderOptions(), CancellationToken.None)
        );
    }

    [Fact]
    public void A_cancelled_token_stops_the_decode()
    {
        byte[] file = HeicCorpus.File(HeicCorpus.Row("grid-partial"));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            new HeicCodec().Decode(ByteSource.FromMemory(file), new DecodeRequest(), new MemoryPixelSink(), cancelled.Token)
        );
    }

    private static byte[] Ftyp(string major, string compatible)
    {
        int size = 16 + compatible.Length;
        byte[] box = new byte[size];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(box, (uint)size);
        "ftyp"u8.CopyTo(box.AsSpan(4));
        System.Text.Encoding.ASCII.GetBytes(major).CopyTo(box, 8);
        System.Text.Encoding.ASCII.GetBytes(compatible).CopyTo(box, 16);
        return box;
    }
}
