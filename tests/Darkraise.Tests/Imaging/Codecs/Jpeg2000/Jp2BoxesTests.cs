using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

// The JP2 boxes against the corpus, whose headers jpeg2000_generate.py and opj_compress wrote, and against files put
// together box by box.
public sealed class Jp2BoxesTests
{
    private static readonly byte[] SignatureBox = Convert.FromHexString("0000000C6A5020200D0A870A");
    private static readonly byte[] FileTypeBox = Convert.FromHexString("00000014667479706A703220000000006A703220");
    private static readonly byte[] GrayColour = Convert.FromHexString("0000000F636F6C7201000000000011");
    private static readonly byte[] SrgbColour = Convert.FromHexString("0000000F636F6C7201000000000010");
    private static readonly byte[] ExifId = "JpgTiffExif->JP2"u8.ToArray();
    private static readonly byte[] XmpId = Convert.FromHexString("BE7ACFCB97A942E89C71999491E3AFAC");

    // Where each file's codestream starts and how long its box says it is.
    public static TheoryData<string, long, long, string> Files =>
        new()
        {
            { "jp2-gray", 85, 2253, "Gray" },
            { "jp2-rgb", 85, 7076, "Srgb" },
            { "jp2-rgba-lossy", 85, 1363, "Srgb" },
            { "jp2-gray-alpha", 107, 4723, "Gray" },
            { "jp2-gray-alpha-16", 107, 10537, "Gray" },
            { "jp2-rgba", 119, 9213, "Srgb" },
            { "jp2-rgba-premultiplied", 119, 9462, "Srgb" },
            { "jp2-rgba-alpha-first", 119, 9002, "Srgb" },
            { "jp2-bgr-order", 113, 6757, "Srgb" },
            { "jp2-rgb-extra-unlabelled", 85, 9305, "Srgb" },
            { "jp2-sycc-420", 85, 3899, "Sycc" },
            { "jp2-sycc-444-12", 85, 11261, "Sycc" },
            { "jp2-esycc", 85, 6844, "Eycc" },
            { "jp2-cmyk", 85, 9018, "Cmyk" },
            { "jp2-cmyk-16", 85, 20850, "Cmyk" },
            { "jp2-lab", 85, 6607, "Lab" },
            { "jp2-lab-12-ranges", 113, 11219, "Lab" },
            { "jp2-icc-rgb", 213, 7332, "Icc" },
            { "jp2-icc-gray", 213, 2349, "Icc" },
            { "jp2-icc-cmyk", 213, 8910, "Icc" },
            { "jp2-trailing-bytes", 85, 2443, "Gray" },
            { "jp2-truncated-50", 85, 7490, "Srgb" },
        };

    // The cases whose headers hold more than WriteBefore writes.
    public static TheoryData<string, long, long, string> FilesOfOtherLayouts =>
        new()
        {
            { "jp2-palette-8", 887, 2136, "Srgb" },
            { "jp2-palette-4", 152, 1023, "Srgb" },
            { "jp2-palette-rgba", 958, 2351, "Srgb" },
            { "jp2-palette-12", 1655, 2274, "Srgb" },
            { "jp2-codestream-to-end", 122, 2381, "Gray" },
            { "jp2-codestream-extended", 93, 2316, "Gray" },
        };

    [Theory]
    [MemberData(nameof(Files))]
    [MemberData(nameof(FilesOfOtherLayouts))]
    public void A_file_gives_its_codestream_and_colour(string id, long offset, long length, string space)
    {
        var warnings = new List<DecodeWarning>();
        Jp2File file = Read(Case(id), warnings);

        Assert.True(file.IsContainer);
        Assert.Equal((offset, length), (file.CodestreamOffset, file.CodestreamLength));
        Assert.Equal(space, file.Colour.Space.ToString());
        Assert.Empty(warnings);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void What_was_read_is_written_back_byte_for_byte(string id, long offset, long length, string space)
    {
        byte[] bytes = Case(id);
        Jp2File file = Read(bytes);
        ReadOnlySpan<byte> size = bytes.AsSpan((int)offset + 8);
        ReadOnlySpan<byte> depths = bytes.AsSpan((int)offset + 42);
        var components = new CodestreamComponent[BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan((int)offset + 40))];
        for (int c = 0; c < components.Length; c++)
            components[c] = new CodestreamComponent(depths[3 * c + 1], depths[3 * c + 2], depths[3 * c] + 1, false);
        CodestreamHeader header = Header(
            BinaryPrimitives.ReadInt32BigEndian(size),
            BinaryPrimitives.ReadInt32BigEndian(size[4..]),
            components
        );

        Assert.Equal(space, file.Colour.Space.ToString());
        Assert.Equal(Convert.ToHexString(bytes.AsSpan(0, (int)offset)), Convert.ToHexString(Written(header, file, length)));
    }

    // The bytes opj_compress writes before the codestream of the encode corpus' jp2 cases, but for the 40 bytes of the
    // signature, file type and jp2h boxes that never change: the ihdr payload, the enumerated colour space and the jp2c
    // box's length.
    [Theory]
    [InlineData("gray8-lossless-jp2", 131, 97, 1, 8, "Gray", "0000006100000083000107070000", "00000011", 0x2385)]
    [InlineData("rgb8-lossless-jp2", 131, 97, 3, 8, "Srgb", "0000006100000083000307070000", "00000010", 0x7490)]
    [InlineData("rgb8-lossy-r10-jp2", 131, 97, 3, 8, "Srgb", "0000006100000083000307070000", "00000010", 0x0EA6)]
    [InlineData("rgb8-lossy-layers-jp2", 131, 97, 3, 8, "Srgb", "0000006100000083000307070000", "00000010", 0x0E6F)]
    [InlineData("rgb8-tiles-lossy-jp2", 131, 97, 3, 8, "Srgb", "0000006100000083000307070000", "00000010", 0x0A94)]
    [InlineData("rgba8-lossless-jp2", 131, 97, 4, 8, "Srgb", "0000006100000083000407070000", "00000010", 0x96EC)]
    [InlineData("gray16-lossless-jp2", 131, 97, 1, 16, "Gray", "000000610000008300010F070000", "00000011", 0x58E9)]
    [InlineData("ga8-lossless-jp2", 131, 97, 2, 8, "Unspecified", "0000006100000083000207070000", "00000000", 0x4681)]
    [InlineData("dot-lossless-jp2", 1, 1, 3, 8, "Srgb", "0000000100000001000307070000", "00000010", 0x0077)]
    [InlineData("column-lossless-jp2", 3, 90, 1, 8, "Gray", "0000005A00000003000107070000", "00000011", 0x0154)]
    public void An_encode_starts_with_the_bytes_of_opj_compress(
        string id,
        int width,
        int height,
        int components,
        int bits,
        string space,
        string imageHeader,
        string enumerated,
        int boxLength
    )
    {
        string expected =
            "0000000C6A5020200D0A870A00000014667479706A703220000000006A7032200000002D6A703268"
            + $"0000001669686472{imageHeader}0000000F636F6C72010000{enumerated}{boxLength:X8}6A703263";
        CodestreamHeader header = Header(
            width,
            height,
            [.. Enumerable.Repeat(new CodestreamComponent(1, 1, bits, false), components)]
        );
        var file = new Jp2File
        {
            IsContainer = true,
            CodestreamOffset = 0,
            CodestreamLength = 0,
            Colour = new Jp2Colour(Enum.Parse<Jp2ColourSpace>(space)),
        };

        int size = Jpeg2000Assets.Encodes[id].GetProperty("size").GetInt32();
        Assert.Equal(expected, Convert.ToHexString(Written(header, file, size - 85)));
    }

    [Fact]
    public void A_palette_file_gives_its_entries_and_channels()
    {
        Jp2File file = Read(Case("jp2-palette-4"));

        // Entries 7 and 8 as the reference picture shows them.
        Assert.Equal((11, 3, 33), (file.Palette!.Entries, file.Palette.Columns.Count, file.Palette.Values.Length));
        Assert.Equal([65, 72, 59, 78, 72, 73], file.Palette.Values[21..27]);
        Assert.All(file.Palette.Columns, column => Assert.Equal((8, false), (column.Precision, column.Signed)));
        Assert.Equal([new(0, 0), new(0, 1), new Jp2ChannelSource(0, 2)], file.Channels!);
    }

    [Fact]
    public void Channel_definitions_ranges_and_profiles_are_kept_as_stored()
    {
        Assert.Equal(
            [
                new(0, Jp2ChannelKind.Opacity, 0),
                new(1, Jp2ChannelKind.Colour, 1),
                new(2, Jp2ChannelKind.Colour, 2),
                new Jp2ChannelDefinition(3, Jp2ChannelKind.Colour, 3),
            ],
            Read(Case("jp2-rgba-alpha-first")).Definitions
        );
        Assert.Equal(Jp2ChannelKind.PremultipliedOpacity, Read(Case("jp2-rgba-premultiplied")).Definitions[3].Kind);
        Assert.Equal(new Jp2LabRange(100, 0, 200, 2048, 180, 1900), Read(Case("jp2-lab-12-ranges")).Colour.Lab);
        Assert.Null(Read(Case("jp2-lab")).Colour.Lab);
        byte[] profile = Read(Case("jp2-icc-cmyk")).Colour.Profile!;
        Assert.Equal(132, profile.Length);
        Assert.Equal("CMYK"u8, profile.AsSpan(16, 4));
    }

    [Fact]
    public void A_bare_codestream_is_the_whole_source()
    {
        byte[] bytes = Case("gray-8", "j2k");
        Jp2File file = Read(bytes);

        Assert.False(file.IsContainer);
        Assert.Equal((0L, bytes.Length), (file.CodestreamOffset, file.CodestreamLength));
        Assert.Equal(Jp2ColourSpace.Unspecified, file.Colour.Space);
    }

    [Theory]
    [InlineData("0000000C6A5020200D0A870A", true)]
    [InlineData("0000000C6A5020200D0A870B", false)]
    [InlineData("0000000C6A5020200D0A87", false)]
    [InlineData("FF4FFF51002F", true)]
    [InlineData("FF4FFF52", false)]
    [InlineData("", false)]
    public void The_first_bytes_tell_the_format(string head, bool known)
    {
        byte[] bytes = Convert.FromHexString(head);

        Assert.Equal(known, Jp2Boxes.IsJpeg2000(bytes));
        if (!known)
            Assert.Throws<MalformedFileException>(() => Read(bytes));
    }

    [Theory]
    [InlineData("refuse-jp2-no-codestream")]
    [InlineData("refuse-jp2-no-header")]
    public void A_file_without_a_header_or_a_codestream_is_malformed(string id) =>
        Assert.Throws<MalformedFileException>(() => Read(Case(id)));

    [Fact]
    public void Metadata_is_found_on_both_sides_of_the_codestream()
    {
        byte[] exif = [0x49, 0x49, 0x2A, 0, 8, 0, 0, 0],
            xmp = [.. "<x:xmpmeta/>"u8];
        Jp2File before = Read(
            Join(Uuid(ExifId, exif), Uuid(XmpId, xmp), Uuid(ExifId, [9]), HeaderBox(GrayColour), Box("jp2c", 1))
        );
        Jp2File behind = Read(
            Join(HeaderBox(GrayColour), Box("jp2c", 1), Uuid(new byte[16], [5]), Uuid(XmpId, xmp), Uuid(ExifId, exif))
        );

        Assert.Equal((exif, xmp), (before.Exif!, before.Xmp!), SameBytes);
        Assert.Equal((exif, xmp), (behind.Exif!, behind.Xmp!), SameBytes);
    }

    // The six bytes open the EXIF segment of a JPEG file; ImageInfo.Exif starts at the byte-order mark.
    [Fact]
    public void An_exif_block_is_reported_without_the_prefix_of_a_jpeg_segment()
    {
        byte[] exif = [0x4D, 0x4D, 0, 0x2A, 0, 0, 0, 8];

        Assert.Equal(exif, Exif([.. "Exif\0\0"u8, .. exif])!);
        Assert.Equal([.. "Exif\0"u8], Exif([.. "Exif\0"u8])!);
        Assert.Null(Exif([.. "Exif\0\0"u8]));

        static byte[]? Exif(byte[] payload) => Read(Join(HeaderBox(GrayColour), Uuid(ExifId, payload), Box("jp2c", 1))).Exif;
    }

    // Motion JPEG 2000 and JPM hold their pictures in boxes of their own, and a JPX file may.
    [Theory]
    [InlineData("mjp2", "mjp2", false)]
    [InlineData("jpm ", "jpm ", false)]
    [InlineData("jpx ", "jpx jpxb", false)]
    [InlineData("jpx ", "jpx jp2 ", true)]
    [InlineData("jp2 ", "", true)]
    [InlineData("jph ", "jph ", true)]
    public void A_file_of_another_kind_is_unsupported_and_no_damaged_JP2(string brand, string compatible, bool known)
    {
        byte[] type = Box("ftyp", [.. Encoding.ASCII.GetBytes(brand), 0, 0, 0, 0, .. Encoding.ASCII.GetBytes(compatible)]);
        byte[][] files =
        [
            [.. SignatureBox, .. type, .. Box("moov", new byte[8]), .. Box("mdat", 1)],
            [.. SignatureBox, .. type, .. HeaderBox(GrayColour)],
        ];

        foreach (byte[] file in files)
        {
            var error = Assert.ThrowsAny<FileFormatException>(() => Read(file));
            Assert.Equal(known, error is MalformedFileException);
            Assert.Equal(!known, error is UnsupportedFormatException);
            Assert.Equal(!known, error.Message.Contains($"'{brand}'", StringComparison.Ordinal));
        }

        // What it needs is there, whatever it is called.
        Assert.Equal(1, Read([.. SignatureBox, .. type, .. HeaderBox(GrayColour), .. Box("jp2c", 1)]).CodestreamLength);
    }

    [Fact]
    public void Metadata_and_definitions_written_are_read_again_and_do_not_depend_on_the_codestream()
    {
        var file = new Jp2File
        {
            IsContainer = true,
            CodestreamOffset = 0,
            CodestreamLength = 0,
            Colour = new Jp2Colour(Jp2ColourSpace.Srgb),
            Definitions = [new(0, Jp2ChannelKind.Colour, 1), new(1, Jp2ChannelKind.Unspecified, 65535)],
            Exif = [0x4D, 0x4D, 0, 0x2A],
            Xmp = [1, 2, 3],
        };
        CodestreamHeader header = Header(5, 4, [new(1, 1, 8, false), new(1, 1, 5, true)]);
        byte[] none = Written(header, file, 0),
            most = Written(header, file, uint.MaxValue - 8L);

        Assert.Equal(none.Length, most.Length);
        Assert.Equal("000000086A703263", Convert.ToHexString(none.AsSpan(none.Length - 8)));
        Assert.Equal("FFFFFFFF6A703263", Convert.ToHexString(most.AsSpan(most.Length - 8)));

        // Different depths: the ihdr box refers to a bpcc box.
        Assert.Contains(
            "0000001669686472000000040000000500" + "02FF070000" + "0000000A627063630784" + "0000000F636F6C72",
            Convert.ToHexString(none)
        );
        Jp2File read = Read(Join(none));
        Assert.Equal(file.Definitions, read.Definitions);
        Assert.Equal((file.Exif, file.Xmp), (read.Exif!, read.Xmp!), SameBytes);
        Assert.Throws<ArgumentOutOfRangeException>(() => Written(header, file, uint.MaxValue - 7L));
        Assert.Throws<ArgumentOutOfRangeException>(() => Written(header, file, -1));
    }

    [Fact]
    public void A_box_that_cannot_be_stepped_over_ends_the_walk()
    {
        byte[] start = Join(HeaderBox(GrayColour), Box("jp2c", 1, 2, 3));

        // Past the end, shorter than its own header, and a long length whose second half is missing.
        foreach (string tail in new[] { "00000040" + "75756964", "00000004" + "75756964", "00000001" + "75756964" + "0000" })
        {
            Jp2File file = Read([.. start, .. Convert.FromHexString(tail)]);
            Assert.Equal((start.Length - 3, 3), (file.CodestreamOffset, file.CodestreamLength));
            Assert.Null(file.Exif);
        }

        byte[] cut = Join(Box("jp2h", GrayColour))[..^1];
        Assert.Throws<MalformedFileException>(() => Read(cut));
    }

    [Fact]
    public void The_first_codestream_counts_and_a_header_behind_it_does_not()
    {
        Assert.Equal(1, Read(Join(HeaderBox(GrayColour), Box("jp2c", 1), Box("jp2c", 1, 2))).CodestreamLength);
        Assert.Throws<MalformedFileException>(() => Read(Join(Box("jp2c", 1), HeaderBox(GrayColour))));
    }

    [Fact]
    public void A_misplaced_header_box_counts_only_behind_the_header()
    {
        Assert.Equal(Jp2ColourSpace.Srgb, Read(Join(HeaderBox(), SrgbColour, Box("jp2c", 1))).Colour.Space);
        Assert.Equal(Jp2ColourSpace.Unspecified, Read(Join(SrgbColour, HeaderBox(), Box("jp2c", 1))).Colour.Space);
    }

    [Fact]
    public void The_first_colour_box_that_is_understood_counts()
    {
        byte[] vendor = Box("colr", 4, 0, 0, 1, 2, 3),
            unknown = Box("colr", 1, 0, 0, 0, 0, 0, 99),
            preferred = Box("colr", 1, 5, 1, 0, 0, 0, 18);

        Assert.Equal(Jp2ColourSpace.Srgb, Colour(vendor, unknown, SrgbColour, preferred));
        Assert.Equal(Jp2ColourSpace.Unspecified, Colour(vendor, unknown));

        static Jp2ColourSpace Colour(params byte[][] boxes)
        {
            var warnings = new List<DecodeWarning>();
            Jp2File file = Read(Join(HeaderBox(boxes), Box("jp2c", 1)), warnings);
            Assert.Empty(warnings);
            return file.Colour.Space;
        }
    }

    [Theory]
    [InlineData("0000000A636F6C720100")] // colr without its method's fields
    [InlineData("0000000E636F6C72010000000000")] // colr cut in the enumerated space
    [InlineData("0000000A636465660000")] // cdef of no channel
    [InlineData("00000010636465660002000000000001")] // cdef cut
    [InlineData("0000001663646566000200000000000100000001" + "0000")] // cdef that defines a channel twice
    public void A_damaged_box_is_dropped_with_one_warning(string box)
    {
        var warnings = new List<DecodeWarning>();
        byte[] damaged = Convert.FromHexString(box);
        Jp2File file = Read(Join(HeaderBox(damaged, damaged, GrayColour), Box("jp2c", 1), Box("uuid", 1)), warnings);

        Assert.Equal(Jp2ColourSpace.Gray, file.Colour.Space);
        Assert.Empty(file.Definitions);
        Assert.Equal(["jpeg2000.damaged"], warnings.Select(warning => warning.Code));
    }

    [Fact]
    public void Palette_values_have_their_columns_depth_and_sign()
    {
        // Two entries: a column of 12 bits, and a signed one of 4, whose high bits are padding.
        byte[] palette = Box("pclr", 0, 2, 2, 11, 0x83, 0x0F, 0xFF, 0x08, 0xF1, 0x23, 0xF7);
        Jp2File file = Read(Join(HeaderBox(Box("cmap", 0, 0, 1, 1, 0, 1, 0, 0), palette), Box("jp2c", 1)));

        Assert.Equal([4095, -8, 0x123, 7], file.Palette!.Values);
        Assert.Equal((12, false), (file.Palette.Columns[0].Precision, file.Palette.Columns[0].Signed));
        Assert.Equal((4, true), (file.Palette.Columns[1].Precision, file.Palette.Columns[1].Signed));
        Assert.Equal([new(0, 1), new Jp2ChannelSource(1, null)], file.Channels!);
    }

    [Theory]
    [InlineData("0000000B70636C72000001", "0000000C636D617000000100")] // no entry
    [InlineData("0000000C70636C7204010107", "0000000C636D617000000100")] // 1,025 entries
    [InlineData("0000000B70636C72000100", "0000000C636D617000000100")] // no column
    [InlineData("0000000D70636C720002010705", "0000000C636D617000000100")] // one value of two
    [InlineData("0000000D70636C720001010705", "0000000C636D617000000101")] // a column that is not there
    [InlineData("0000000D70636C720001010705", "0000000C636D617000000200")] // an unknown mapping
    [InlineData("0000000D70636C720001010705", "00000008636D6170")] // no channel
    [InlineData("0000000D70636C7200010107050000000D70636C720001010705", "0000000C636D617000000100")] // two palettes
    [InlineData("", "0000000C636D617000000100")] // no palette
    public void A_palette_that_does_not_fit_is_malformed(string palette, string mapping)
    {
        byte[] header = HeaderBox(Convert.FromHexString(palette), Convert.FromHexString(mapping));
        Assert.Throws<MalformedFileException>(() => Read(Join(header, Box("jp2c", 1))));
    }

    [Fact]
    public void A_palette_of_32_bits_is_unsupported_and_one_without_a_mapping_is_left_out()
    {
        byte[] deep = Box("pclr", 0, 1, 1, 31, 1, 2, 3, 4);
        Assert.Throws<UnsupportedFormatException>(() => Read(Join(HeaderBox(deep), Box("jp2c", 1))));

        var warnings = new List<DecodeWarning>();
        Assert.Null(Read(Join(HeaderBox(Box("pclr", 0, 1, 1, 7, 1)), Box("jp2c", 1)), warnings).Palette);
        Assert.Equal("jpeg2000.damaged", Assert.Single(warnings).Code);
    }

    [Fact]
    public void Boxes_and_the_bytes_kept_of_them_are_limited()
    {
        // Signature, file type, header, skipped, codestream and EXIF box: six, of which 15 + 20 bytes are kept.
        byte[] profile = Box("colr", [2, 0, 0, .. new byte[15]]);
        byte[] file = Join(
            HeaderBox(profile, SrgbColour),
            Box("free", new byte[500]),
            Box("jp2c", 1),
            Uuid(ExifId, new byte[20])
        );

        Assert.NotNull(Read(file, limits: new DecodeLimits { MaxItems = 6, MaxMetadataBytes = 35 }).Exif);
        Assert.Throws<ImageLimitExceededException>(() => Read(file, limits: new DecodeLimits { MaxItems = 5 }));
        Assert.Throws<ImageLimitExceededException>(() => Read(file, limits: new DecodeLimits { MaxMetadataBytes = 34 }));
        Assert.Throws<ImageLimitExceededException>(() => Read(file, limits: new DecodeLimits { MaxMetadataBytes = 14 }));
    }

    [Fact]
    public void Each_box_is_a_place_to_cancel()
    {
        using var cancellation = new CancellationTokenSource();
        byte[] bytes = Join(HeaderBox(GrayColour), Box("free", 1), Box("free", 2), Box("jp2c", 1));
        long last = 0;
        using var source = new WatchedSource(
            bytes,
            offset =>
            {
                last = offset;
                if (offset >= 32)
                    cancellation.Cancel();
            }
        );

        Assert.Throws<OperationCanceledException>(() => Jp2Boxes.Read(source, DecodeLimits.Default, [], cancellation.Token));
        Assert.True(last < bytes.Length - 9, $"read on to {last}");
    }

    private static bool SameBytes((byte[] Exif, byte[] Xmp) a, (byte[] Exif, byte[] Xmp) b) =>
        a.Exif.AsSpan().SequenceEqual(b.Exif) && a.Xmp.AsSpan().SequenceEqual(b.Xmp);

    private static byte[] Case(string id, string extension = "jp2") => Jpeg2000Assets.Bytes($"jpeg2000/cases/{id}.{extension}");

    private static Jp2File Read(byte[] bytes, List<DecodeWarning>? warnings = null, DecodeLimits? limits = null) =>
        Jp2Boxes.Read(ByteSource.FromMemory(bytes), limits ?? DecodeLimits.Default, warnings ?? [], CancellationToken.None);

    private static byte[] Written(CodestreamHeader header, Jp2File file, long codestreamLength)
    {
        using var output = new MemoryStream();
        Jp2Boxes.WriteBefore(output, header, file, codestreamLength);
        return output.ToArray();
    }

    private static CodestreamHeader Header(int width, int height, IReadOnlyList<CodestreamComponent> components)
    {
        var area = new RectI(0, 0, width, height);
        return new CodestreamHeader(area, area, components);
    }

    // The boxes behind a signature and a file type box, unless they bring their own.
    private static byte[] Join(params byte[][] boxes)
    {
        byte[] all = [.. boxes.SelectMany(box => box)];
        return all.AsSpan().StartsWith(SignatureBox) ? all : [.. SignatureBox, .. FileTypeBox, .. all];
    }

    private static byte[] HeaderBox(params byte[][] children) => Box("jp2h", [.. children.SelectMany(child => child)]);

    private static byte[] Uuid(byte[] id, byte[] payload) => Box("uuid", [.. id, .. payload]);

    private static byte[] Box(string type, params byte[] payload)
    {
        byte[] box = new byte[8 + payload.Length];
        BinaryPrimitives.WriteInt32BigEndian(box, box.Length);
        for (int i = 0; i < 4; i++)
            box[4 + i] = (byte)type[i];
        payload.CopyTo(box, 8);
        return box;
    }

    private sealed class WatchedSource(byte[] bytes, Action<long> onRead) : IByteSource
    {
        private readonly IByteSource _inner = ByteSource.FromMemory(bytes);

        public long Length => _inner.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            onRead(offset);
            return _inner.ReadAt(offset, destination);
        }

        public void Dispose() => _inner.Dispose();
    }
}
