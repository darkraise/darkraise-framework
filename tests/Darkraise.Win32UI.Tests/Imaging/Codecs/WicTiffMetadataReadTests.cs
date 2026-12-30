using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Metadata;
using Darkraise.Win32UI.Imaging.Codecs;
using Xunit;
using static Darkraise.Imaging.Tests.Codecs.HandBuiltTiff;

namespace Darkraise.Imaging.Tests.Codecs;

// The metadata WicTiffCodec reports comes from the portable reader, so these run without WIC.
public sealed class WicTiffMetadataReadTests
{
    private static readonly byte[] Pixels = [10, 20, 30, 40];

    private static readonly byte[] Caption = [0x1C, 0x02, 0x78, 0x00, 0x05, .. "hello"u8];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Exif_holds_the_photograph_tags_and_no_image_tags(bool little)
    {
        byte[] file = Build(
            little,
            Image(
                Pixels,
                Ascii(ExifTags.Make, "Darkraise"),
                Short(ExifTags.Orientation, 6),
                Ascii(ExifTags.Artist, "Someone"),
                Pointer(ExifTags.ExifIfd, Rational(ExifTags.ExposureTime, 1, 250), Short(ExifTags.PhotographicSensitivity, 400)),
                Pointer(ExifTags.GpsIfd, new Field(ExifTags.GpsVersionId, 1, 4, [2, 3, 0, 0]))
            )
        );

        ImageMetadata blocks = ReadBlocks(file);

        Assert.NotNull(blocks.Exif);
        MetadataSet parsed = MetadataReader.Parse(new ImageMetadata(Exif: blocks.Exif));
        Assert.Empty(parsed.Warnings);
        ExifData exif = parsed.Exif!;
        Assert.Equal(little ? ExifByteOrder.LittleEndian : ExifByteOrder.BigEndian, exif.ByteOrder);
        Assert.Equal(
            [
                ExifTags.Make,
                ExifTags.Orientation,
                ExifTags.XResolution,
                ExifTags.YResolution,
                ExifTags.ResolutionUnit,
                ExifTags.Artist,
                ExifTags.ExifIfd,
                ExifTags.GpsIfd,
            ],
            exif.Ifd0.Entries.Select(e => e.Tag)
        );
        Assert.True(exif.Ifd0.Find(ExifTags.Artist)!.TryGetAscii(out string artist));
        Assert.Equal("Someone", artist);
        Assert.True(exif.Ifd0.Find(ExifTags.Orientation)!.TryGetUInt16s(out ushort[] orientation));
        Assert.Equal([6], orientation);
        Assert.True(exif.ExifIfd!.Find(ExifTags.ExposureTime)!.TryGetRationals(out var exposure));
        Assert.Equal([(1u, 250u)], exposure);
        Assert.Equal([2, 3, 0, 0], exif.Gps!.Find(ExifTags.GpsVersionId)!.Value.ToArray());
        Assert.Null(blocks.Xmp);
        Assert.Null(blocks.Iptc);
        Assert.Null(blocks.IccProfile);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Resolution_alone_is_no_exif(bool little)
    {
        Assert.Null(ReadBlocks(Build(little, Image(Pixels))).Exif);
        Assert.NotNull(ReadBlocks(Build(little, Image(Pixels, Short(ExifTags.Orientation, 1)))).Exif);
        Assert.NotNull(
            ReadBlocks(
                Build(little, Image(Pixels, Pointer(ExifTags.GpsIfd, new Field(ExifTags.GpsVersionId, 1, 4, [2, 3, 0, 0]))))
            ).Exif
        );
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Xmp_and_iptc_come_back_byte_exact(bool little)
    {
        byte[] packet = Encoding.UTF8.GetBytes(
            "<?xpacket begin=\"\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?><x:xmpmeta xmlns:x=\"adobe:ns:meta/\">"
                + "<rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"/></x:xmpmeta><?xpacket end=\"w\"?>"
        );

        ImageMetadata blocks = ReadBlocks(Build(little, Image(Pixels, Xmp(packet), Iptc(Caption))));

        Assert.Equal(packet, blocks.Xmp);
        Assert.Equal(Caption, blocks.Iptc);
        Assert.Null(blocks.Exif);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Iptc_padding_is_cut_at_every_length(int extra)
    {
        byte[] iim = [0x1C, 0x02, 0x78, 0x00, (byte)(7 + extra), .. "caption"u8, .. new byte[extra]];

        Assert.Equal(iim, ReadBlocks(Build(true, Image(Pixels, Iptc(iim)))).Iptc);
    }

    [Fact]
    public void Iptc_with_an_extended_length_is_cut_at_its_end()
    {
        byte[] iim = [.. Caption, 0x1C, 0x02, 0x19, 0x80, 0x02, 0x00, 0x03, .. "key"u8];

        Assert.Equal(iim, ReadBlocks(Build(true, Image(Pixels, Iptc(iim)))).Iptc);
    }

    public static TheoryData<byte[]> UncleanIptc() =>
        new(
            // Four zero bytes are more than padding.
            [.. Caption, .. new byte[6]],
            // Bytes after the last data set that are not zeros.
            [.. Caption, 0x00, 0x7F],
            // A data set that runs past the block.
            [0x1C, 0x02, 0x78, 0x00, 0x40, 0x61, 0x00, 0x00],
            // An extended length of no bytes.
            [0x1C, 0x02, 0x78, 0x80, 0x00, 0x00, 0x00, 0x00]
        );

    [Theory]
    [MemberData(nameof(UncleanIptc))]
    public void Iptc_that_does_not_end_cleanly_is_returned_as_stored(byte[] stored)
    {
        Assert.Equal(0, stored.Length % 4);

        Assert.Equal(stored, ReadBlocks(Build(true, Image(Pixels, Iptc(stored)))).Iptc);
    }

    [Fact]
    public void Blocks_over_the_callers_metadata_limit_are_left_out()
    {
        byte[] large = Encoding.UTF8.GetBytes("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">" + new string(' ', 4096) + "</x:xmpmeta>");
        byte[] file = Build(true, Image(Pixels, Ascii(ExifTags.Artist, "Someone"), Xmp(large), Iptc(Caption)));
        Assert.Equal(large, ReadBlocks(file).Xmp);

        ImageMetadata blocks = ReadBlocks(file, DecodeLimits.Default with { MaxMetadataBytes = 1024 });

        Assert.NotNull(blocks.Exif);
        Assert.Null(blocks.Xmp);
        Assert.Equal(Caption, blocks.Iptc);
    }

    public static TheoryData<byte[]> BrokenFiles() =>
        new(
            [],
            [.. "not a TIFF file at all"u8],
            [.. "II*\0"u8, 0xFF, 0xFF, 0xFF, 0x7F],
            [.. "MM\0*"u8, 0x00, 0x00, 0x00, 0x08, 0x00, 0x05]
        );

    [Theory]
    [MemberData(nameof(BrokenFiles))]
    public void A_broken_file_gives_no_blocks(byte[] file)
    {
        ImageMetadata blocks = ReadBlocks(file);

        Assert.Equal(new ImageMetadata(), blocks);
    }

    private static ImageMetadata ReadBlocks(byte[] file, DecodeLimits? limits = null) =>
        WicTiffCodec.ReadTiffBlocks(file, limits ?? DecodeLimits.Default, TestContext.Current.CancellationToken);
}
