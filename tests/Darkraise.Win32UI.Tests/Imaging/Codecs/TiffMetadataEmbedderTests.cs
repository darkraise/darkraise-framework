using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Metadata;
using Darkraise.IO;
using Darkraise.Win32UI.Imaging.Codecs;
using Xunit;
using static Darkraise.Imaging.Tests.Codecs.HandBuiltTiff;

namespace Darkraise.Imaging.Tests.Codecs;

// The embedder works on the encoded file's bytes, so these run without WIC, on files standing in for WIC's.
public sealed class TiffMetadataEmbedderTests
{
    private const ushort Rating = 18246;
    private const ushort ImageSourceData = 37724;
    private const ushort Utf8 = 129;

    private static readonly byte[] Pixels = [10, 20, 30, 40];

    private static readonly byte[] Packet = Encoding.UTF8.GetBytes(
        "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"/></x:xmpmeta>"
    );

    private static readonly byte[] Caption = [0x1C, 0x02, 0x78, 0x00, 0x05, .. "hello"u8];

    // The file's byte order, then the block's.
    public static TheoryData<bool, bool> Orders() =>
        new()
        {
            { true, true },
            { true, false },
            { false, true },
            { false, false },
        };

    [Theory]
    [MemberData(nameof(Orders))]
    public void Descriptive_exif_and_gps_entries_arrive_with_their_values(bool little, bool blockLittle)
    {
        byte[] file = Build(little, Image(Pixels, Short(ExifTags.Orientation, 1)));
        byte[] exif = Build(
            blockLittle,
            [
                Ascii(ExifTags.Make, "Darkraise"),
                Rational(ExifTags.XResolution, 300, 1),
                Short(Rating, 4),
                Short(ExifTags.Orientation, 6),
                Pointer(
                    ExifTags.ExifIfd,
                    Rational(ExifTags.ExposureTime, 1, 250),
                    Short(ExifTags.PhotographicSensitivity, 400),
                    Short(ExifTags.SubjectArea, 1, 2, 3, 4),
                    Long(ExifTags.PixelXDimension, 6000),
                    Undefined(ExifTags.ExifVersion, [.. "0232"u8]),
                    Pointer(ExifTags.InteropIfd, Ascii(ExifTags.InteroperabilityIndex, "R98"))
                ),
                Pointer(
                    ExifTags.GpsIfd,
                    Ascii(ExifTags.GpsLatitudeRef, "N"),
                    new Field(
                        ExifTags.GpsLatitude,
                        5,
                        3,
                        [0, 0, 0, 10, 0, 0, 0, 1, 0, 0, 0, 46, 0, 0, 0, 1, 0, 0, 1, 0, 0, 0, 0, 7]
                    )
                ),
            ]
        );

        byte[] output = TiffMetadataEmbedder.Embed(file, new ImageMetadata(Exif: exif));

        ExifData written = AssertImageUnchanged(file, output);
        Assert.True(written.Ifd0.Find(ExifTags.Make)!.TryGetAscii(out string make));
        Assert.Equal("Darkraise", make);
        Assert.True(written.Ifd0.Find(ExifTags.XResolution)!.TryGetRationals(out var resolution));
        Assert.Equal([(300u, 1u)], resolution);
        Assert.Equal([4], Shorts(written.Ifd0, Rating));
        Assert.Equal([1], Shorts(written.Ifd0, ExifTags.Orientation));
        ExifDirectory exifIfd = written.ExifIfd!;
        Assert.True(exifIfd.Find(ExifTags.ExposureTime)!.TryGetRationals(out var exposure));
        Assert.Equal([(1u, 250u)], exposure);
        Assert.Equal([400], Shorts(exifIfd, ExifTags.PhotographicSensitivity));
        Assert.Equal([1, 2, 3, 4], Shorts(exifIfd, ExifTags.SubjectArea));
        Assert.True(exifIfd.Find(ExifTags.PixelXDimension)!.TryGetUInt32s(out uint[] width));
        Assert.Equal([6000], width);
        Assert.Equal("0232"u8.ToArray(), exifIfd.Find(ExifTags.ExifVersion)!.Value.ToArray());
        Assert.True(written.Interop!.Find(ExifTags.InteroperabilityIndex)!.TryGetAscii(out string interop));
        Assert.Equal("R98", interop);
        Assert.True(written.Gps!.Find(ExifTags.GpsLatitude)!.TryGetRationals(out var latitude));
        Assert.Equal([(10u, 1u), (46u, 1u), (256u, 7u)], latitude);
    }

    [Theory]
    [MemberData(nameof(Orders))]
    public void Entries_that_describe_the_source_file_stay_out(bool little, bool blockLittle)
    {
        byte[] file = Build(little, Image(Pixels, Short(ExifTags.Orientation, 1)));
        byte[] exif = Build(
            blockLittle,
            [
                Long(ExifTags.ImageWidth, 9999),
                Short(ExifTags.Compression, 5),
                Short(ExifTags.FillOrder, 2),
                Strip([1, 2, 3]),
                Short(ExifTags.Orientation, 6),
                Ascii(ExifTags.Artist, "Someone"),
                Xmp([.. "<stale/>"u8]),
                Undefined(ImageSourceData, [.. "Adobe Photoshop Document Data Block"u8]),
                new Field(ExifTags.DngVersion, 1, 4, [1, 4, 0, 0]),
                Pointer(ExifTags.SubIfds, Long(ExifTags.ImageWidth, 1)),
                Pointer(
                    ExifTags.ExifIfd,
                    Short(ExifTags.PhotographicSensitivity, 400),
                    Undefined(ExifTags.MakerNote, [.. "a maker note"u8]),
                    new Field(ExifTags.UserComment, 13, 1, [0, 0, 0, 8]),
                    new Field(ExifTags.LensModel, Utf8, 4, [0, 0, 0, 8]),
                    Undefined(ExifTags.RelatedSoundFile, new byte[MetadataLimits.Default.MaxLoadedValueBytes + 1])
                ),
            ],
            [Short(ExifTags.Compression, 6), Ascii(ExifTags.Software, "thumbnail")]
        );

        byte[] output = TiffMetadataEmbedder.Embed(file, new ImageMetadata(Exif: exif));

        ExifData written = AssertImageUnchanged(file, output);
        ushort[] expected = [.. Read(file).Exif!.Ifd0.Entries.Select(e => e.Tag), ExifTags.Artist, ExifTags.ExifIfd];
        Assert.Equal(expected.Order(), written.Ifd0.Entries.Select(e => e.Tag));
        Assert.Equal([1], Shorts(written.Ifd0, ExifTags.Orientation));
        Assert.Equal([ExifTags.PhotographicSensitivity], written.ExifIfd!.Entries.Select(e => e.Tag));
        Assert.Null(written.Ifd1);
        Assert.Empty(written.SubIfds);
        Assert.Null(written.MakerNote);
    }

    [Theory]
    [MemberData(nameof(Orders))]
    public void Undefined_values_in_the_blocks_order_are_carried_only_into_that_order(bool little, bool blockLittle)
    {
        byte[] pattern = blockLittle ? [2, 0, 2, 0, 0, 1, 1, 2] : [0, 2, 0, 2, 0, 1, 1, 2];
        byte[] unicode = [.. "UNICODE\0"u8, .. (blockLittle ? Encoding.Unicode : Encoding.BigEndianUnicode).GetBytes("note")];
        byte[] ascii = [.. "ASCII\0\0\0place"u8];
        byte[] exif = Build(
            blockLittle,
            [
                Pointer(ExifTags.ExifIfd, Undefined(ExifTags.UserComment, unicode), Undefined(ExifTags.CfaPattern, pattern)),
                Pointer(ExifTags.GpsIfd, Undefined(ExifTags.GpsProcessingMethod, ascii)),
            ]
        );

        ExifData written = Read(TiffMetadataEmbedder.Embed(Build(little, Image(Pixels)), new ImageMetadata(Exif: exif))).Exif!;

        Assert.Equal(ascii, written.Gps!.Find(ExifTags.GpsProcessingMethod)!.Value.ToArray());
        bool sameOrder = little == blockLittle;
        Assert.Equal(sameOrder ? unicode : null, written.ExifIfd?.Find(ExifTags.UserComment)?.Value.ToArray());
        Assert.Equal(sameOrder ? pattern : null, written.ExifIfd?.Find(ExifTags.CfaPattern)?.Value.ToArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Xmp_and_iptc_read_back_byte_exact(bool little)
    {
        byte[] file = Build(little, Image(Pixels));

        byte[] output = TiffMetadataEmbedder.Embed(file, new ImageMetadata(Xmp: Packet, Iptc: Caption));

        AssertImageUnchanged(file, output);
        ImageMetadata blocks = ReadBlocks(output);
        Assert.Equal(Packet, blocks.Xmp);
        Assert.Equal(Caption, blocks.Iptc);
        Assert.Null(blocks.Exif);
    }

    // The portable TiffCodec writes its files by the same rules in core, which cannot reference this copy.
    [Fact]
    public void The_carried_ifd0_tags_are_the_portable_codecs()
    {
        Assert.Equal(
            TiffMetadataEmbedder.CarriedIfd0Tags.Order(),
            Darkraise.Imaging.Codecs.Tiff.TiffMetadataWriter.CarriedIfd0Tags.Order()
        );
    }

    [Fact]
    public void Nothing_to_write_leaves_the_file_alone()
    {
        byte[] file = Build(true, Image(Pixels));
        byte[] orientationOnly = Build(true, [Short(ExifTags.Orientation, 6)]);

        Assert.Same(file, TiffMetadataEmbedder.Embed(file, new ImageMetadata()));
        Assert.Same(file, TiffMetadataEmbedder.Embed(file, new ImageMetadata(IccProfile: [1, 2, 3], Xmp: [], Iptc: [])));
        Assert.Same(file, TiffMetadataEmbedder.Embed(file, new ImageMetadata(Exif: orientationOnly)));
    }

    [Fact]
    public void An_exif_block_that_does_not_parse_contributes_nothing()
    {
        byte[] file = Build(true, Image(Pixels));
        byte[] garbage = [.. "not an EXIF block"u8];

        Assert.Same(file, TiffMetadataEmbedder.Embed(file, new ImageMetadata(Exif: garbage)));
        ImageMetadata blocks = ReadBlocks(TiffMetadataEmbedder.Embed(file, new ImageMetadata(Exif: garbage, Xmp: Packet)));
        Assert.Null(blocks.Exif);
        Assert.Equal(Packet, blocks.Xmp);
    }

    public static TheoryData<byte[]> RefusedFiles() =>
        new([.. "not a TIFF file at all"u8], [.. "II*\0"u8, 0xFF, 0xFF, 0xFF, 0x7F]);

    [Theory]
    [MemberData(nameof(RefusedFiles))]
    public void A_file_the_writer_refuses_comes_back_as_it_was(byte[] file)
    {
        Assert.Same(file, TiffMetadataEmbedder.Embed(file, new ImageMetadata(Xmp: Packet)));
    }

    // The image tags hold the values they had, and the strip is where it was.
    private static ExifData AssertImageUnchanged(byte[] file, byte[] output)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        using IByteSource rewritten = ByteSource.FromMemory(output);
        ExifData before = Read(file).Exif!;
        MetadataSet set = Read(output);
        Assert.Empty(set.Warnings);
        foreach (ExifEntry entry in before.Ifd0.Entries.Where(e => e.Tag is not (ExifTags.XResolution or ExifTags.YResolution)))
        {
            ExifEntry after = Assert.IsType<ExifEntry>(set.Exif!.Ifd0.Find(entry.Tag));
            Assert.Equal((entry.Type, entry.Count), (after.Type, after.Count));
            Assert.Equal(entry.ReadValue(source), after.ReadValue(rewritten));
        }
        byte[] offset = before.Ifd0.Find(ExifTags.StripOffsets)!.ReadValue(source);
        int strip = file[0] == 'I' ? BinaryPrimitives.ReadInt32LittleEndian(offset) : BinaryPrimitives.ReadInt32BigEndian(offset);
        Assert.Equal(Pixels, output.AsSpan(strip, Pixels.Length).ToArray());
        return set.Exif!;
    }

    private static ushort[] Shorts(ExifDirectory directory, ushort tag)
    {
        Assert.True(directory.Find(tag)!.TryGetUInt16s(out ushort[] values));
        return values;
    }

    private static MetadataSet Read(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return MetadataReader.Read(source, cancellationToken: TestContext.Current.CancellationToken);
    }

    private static ImageMetadata ReadBlocks(byte[] file, DecodeLimits? limits = null) =>
        WicTiffCodec.ReadTiffBlocks(file, limits ?? DecodeLimits.Default, TestContext.Current.CancellationToken);
}
