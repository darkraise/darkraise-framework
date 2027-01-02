using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

public sealed class WebPMetadataTests
{
    private const byte IccFlag = 0x20;
    private const byte ExifFlag = 0x08;
    private const byte XmpFlag = 0x04;
    private const byte AllFlags = IccFlag | ExifFlag | XmpFlag;

    private static ImageInfo Identify(byte[] file, DecodeLimits? limits = null)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return new WebPCodec().Identify(source, limits ?? DecodeLimits.Default, CancellationToken.None);
    }

    private static byte[] Bytes(string text) => Encoding.ASCII.GetBytes(text);

    private static byte[] Filled(int length, byte value) => Enumerable.Repeat(value, length).ToArray();

    // A TIFF header and an IFD0 holding one entry, tag 0x0112 (SHORT, count 1) set to orientation.
    private static byte[] TiffExif(int orientation, bool little)
    {
        var exif = new byte[26];
        exif[0] = exif[1] = (byte)(little ? 0x49 : 0x4D);
        Span<byte> s = exif;
        if (little)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(s[2..], 42);
            BinaryPrimitives.WriteUInt32LittleEndian(s[4..], 8);
            BinaryPrimitives.WriteUInt16LittleEndian(s[8..], 1);
            BinaryPrimitives.WriteUInt16LittleEndian(s[10..], 0x0112);
            BinaryPrimitives.WriteUInt16LittleEndian(s[12..], 3);
            BinaryPrimitives.WriteUInt32LittleEndian(s[14..], 1);
            BinaryPrimitives.WriteUInt16LittleEndian(s[18..], (ushort)orientation);
        }
        else
        {
            BinaryPrimitives.WriteUInt16BigEndian(s[2..], 42);
            BinaryPrimitives.WriteUInt32BigEndian(s[4..], 8);
            BinaryPrimitives.WriteUInt16BigEndian(s[8..], 1);
            BinaryPrimitives.WriteUInt16BigEndian(s[10..], 0x0112);
            BinaryPrimitives.WriteUInt16BigEndian(s[12..], 3);
            BinaryPrimitives.WriteUInt32BigEndian(s[14..], 1);
            BinaryPrimitives.WriteUInt16BigEndian(s[18..], (ushort)orientation);
        }

        return exif;
    }

    private static List<long> RecordAllocations(Action action)
    {
        var requests = new List<long>();
        AllocationHook.Requested = requests.Add;
        try
        {
            action();
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        return requests;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Chunks_reported_byte_exact(bool animation)
    {
        byte[] icc = Bytes("icc-profile-bytes!");
        byte[] exif = TiffExif(1, little: true);
        byte[] xmp = Bytes("<x:xmpmeta xmlns:x='adobe:ns:meta/'/>");
        var builder = new WebPStreamBuilder().Vp8X(4, 4, animation, extraFlags: AllFlags).Chunk("ICCP", icc);
        if (animation)
            builder.Anim(0).BeginAnmf(0, 0, 4, 4, 10).Vp8L(4, 4).EndAnmf();
        else
            builder.Vp8L(4, 4);
        builder.Chunk("EXIF", exif).Chunk("XMP ", xmp);

        ImageInfo info = Identify(builder.Build());

        Assert.Equal(icc, info.IccProfile);
        Assert.Equal(exif, info.Exif);
        Assert.Equal(xmp, info.Xmp);
        Assert.Empty(info.Warnings);

        // Row (j): an "Exif\0\0" prefix is not part of the reported block.
        byte[] prefixed = new WebPStreamBuilder()
            .Vp8X(4, 4, extraFlags: ExifFlag)
            .Vp8L(4, 4)
            .Chunk("EXIF", [.. "Exif\0\0"u8, .. exif])
            .Build();
        Assert.Equal(exif, Identify(prefixed).Exif);
    }

    // Ruling 17 (d): libwebp's demuxer stores ICCP, EXIF and XMP only under their VP8X flag (demux.c ParseVP8XChunks),
    // and a simple-format file has no VP8X to flag them.
    [Fact]
    public void Unflagged_and_simple_format_chunks_ignored()
    {
        byte[] unflagged = new WebPStreamBuilder()
            .Vp8X(4, 4)
            .Chunk("ICCP", Bytes("icc"))
            .Vp8L(4, 4)
            .Chunk("EXIF", TiffExif(6, little: true))
            .Chunk("XMP ", Bytes("<a/>"))
            .Build();
        byte[] simple = new WebPStreamBuilder()
            .Vp8L(4, 4)
            .Chunk("EXIF", TiffExif(6, little: true))
            .Chunk("XMP ", Bytes("<a/>"))
            .Build();

        foreach (byte[] file in new[] { unflagged, simple })
        {
            ImageInfo info = Identify(file);
            Assert.Null(info.IccProfile);
            Assert.Null(info.Exif);
            Assert.Null(info.Xmp);
            Assert.Equal(1, info.Orientation);
        }

        byte[] onlyXmp = new WebPStreamBuilder()
            .Vp8X(4, 4, extraFlags: XmpFlag)
            .Vp8L(4, 4)
            .Chunk("EXIF", TiffExif(6, little: true))
            .Chunk("XMP ", Bytes("<a/>"))
            .Build();
        ImageInfo xmpOnly = Identify(onlyXmp);
        Assert.Null(xmpOnly.Exif);
        Assert.Equal(Bytes("<a/>"), xmpOnly.Xmp);
    }

    public static TheoryData<int, bool> Orientations()
    {
        var data = new TheoryData<int, bool>();
        for (int orientation = 1; orientation <= 8; orientation++)
        {
            data.Add(orientation, true);
            data.Add(orientation, false);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Orientations))]
    public void Orientation_from_exif(int orientation, bool little)
    {
        byte[] file = new WebPStreamBuilder()
            .Vp8X(4, 4, extraFlags: ExifFlag)
            .Vp8L(4, 4)
            .Chunk("EXIF", TiffExif(orientation, little))
            .Build();

        Assert.Equal(orientation, Identify(file).Orientation);
        Assert.Equal(1, Identify(new WebPStreamBuilder().Vp8X(4, 4, extraFlags: ExifFlag).Vp8L(4, 4).Build()).Orientation);
    }

    // Row (i): the first of each kind is kept; a later duplicate is never read, so it neither allocates nor counts
    // against MaxMetadataBytes.
    [Fact]
    public void Duplicates_first_kept()
    {
        byte[] icc = Bytes("icc-first");
        byte[] exif = TiffExif(3, little: false);
        byte[] xmp = Bytes("<first/>");
        byte[] file = new WebPStreamBuilder()
            .Vp8X(4, 4, extraFlags: AllFlags)
            .Chunk("ICCP", icc)
            .Chunk("ICCP", Filled(4096, 1))
            .Vp8L(4, 4)
            .Chunk("EXIF", exif)
            .Chunk("EXIF", TiffExif(8, little: true).Concat(Filled(4096, 2)).ToArray())
            .Chunk("XMP ", xmp)
            .Chunk("XMP ", Filled(4096, 3))
            .Build();
        var limits = new DecodeLimits { MaxMetadataBytes = icc.Length + exif.Length + xmp.Length };

        ImageInfo info = null!;
        List<long> requests = RecordAllocations(() => info = Identify(file, limits));

        Assert.Equal(icc, info.IccProfile);
        Assert.Equal(exif, info.Exif);
        Assert.Equal(xmp, info.Xmp);
        Assert.Equal(3, info.Orientation);
        Assert.DoesNotContain(requests, r => r > 1024);
    }

    // §4: ICCP, EXIF and XMP are charged together by their declared sizes before any of their buffers exists.
    [Fact]
    public void Metadata_limit()
    {
        byte[] file = new WebPStreamBuilder()
            .Vp8X(4, 4, extraFlags: AllFlags)
            .Chunk("ICCP", Filled(400, 1))
            .Vp8L(4, 4)
            .Chunk("EXIF", Filled(400, 2))
            .Chunk("XMP ", Filled(400, 3))
            .Build();

        List<long> requests = RecordAllocations(() =>
            Assert.Throws<ImageLimitExceededException>(() => Identify(file, new DecodeLimits { MaxMetadataBytes = 1_199 }))
        );
        Assert.DoesNotContain(requests, r => r >= 400);

        ImageInfo info = Identify(file, new DecodeLimits { MaxMetadataBytes = 1_200 });
        Assert.Equal(400, info.Xmp!.Length);
    }

    // A35's metadata half: a chunk the input cuts is not kept; complete metadata before it is.
    [Fact]
    public void Cut_metadata_kept_out()
    {
        WebPStreamBuilder builder = new WebPStreamBuilder()
            .Vp8X(4, 4, extraFlags: AllFlags)
            .Chunk("ICCP", Bytes("icc-whole"))
            .Vp8L(4, 4)
            .Chunk("XMP ", Bytes("<whole/>"))
            .Chunk("EXIF", TiffExif(6, little: true));
        WebPStreamBuilder.BuiltChunk exif = builder.Find("EXIF");

        ImageInfo info = Identify(builder.Build(exif.Data + 10));

        Assert.Null(info.Exif);
        Assert.Equal(1, info.Orientation);
        Assert.Equal(Bytes("icc-whole"), info.IccProfile);
        Assert.Equal(Bytes("<whole/>"), info.Xmp);
        DecodeWarning warning = Assert.Single(info.Warnings);
        Assert.Equal("webp.truncated", warning.Code);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Empty_blocks_are_written_as_none(int frames)
    {
        using PixelBuffer image = PixelBuffer.Allocate(4, 4, PixelFormat.Rgba8);
        EncodeFrame[] pictures = [.. Enumerable.Repeat(new EncodeFrame(image, TimeSpan.FromMilliseconds(40)), frames)];
        using var bare = new MemoryStream();
        using var empty = new MemoryStream();

        new WebPCodec().Encode(pictures, bare, new WebPEncoderOptions(), CancellationToken.None);
        new WebPCodec().Encode(
            pictures,
            empty,
            new WebPEncoderOptions { Metadata = new ImageMetadata([], [], []) },
            CancellationToken.None
        );

        Assert.Equal(bare.ToArray(), empty.ToArray());
    }

    [Fact]
    public void Empty_chunks_are_read_as_none()
    {
        byte[] file = new WebPStreamBuilder()
            .Vp8X(4, 4, extraFlags: AllFlags)
            .Chunk("ICCP", [])
            .Vp8L(4, 4)
            .Chunk("EXIF", [.. "Exif\0\0"u8])
            .Chunk("XMP ", [])
            .Build();

        ImageInfo info = Identify(file);

        Assert.Null(info.IccProfile);
        Assert.Null(info.Exif);
        Assert.Null(info.Xmp);
        Assert.Equal(1, info.Orientation);
    }
}
