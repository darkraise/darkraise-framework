using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

public class Jpeg2000DecoderTests
{
    public static TheoryData<string> Decodes => [.. Jpeg2000Assets.Decodes.Keys];

    // Whole, reduced, windowed and stored decodes, against the SHA-256 of OpenJPEG's samples of each component.
    [Theory]
    [MemberData(nameof(Decodes))]
    public void A_file_decodes_to_the_components_of_the_reference(string id)
    {
        JsonElement expected = Jpeg2000Assets.Decodes[id];
        RectI? area = expected.TryGetProperty("area", out JsonElement corners) ? Corners(corners) : null;
        int reduction = expected.TryGetProperty("reduce", out JsonElement halvings) ? halvings.GetInt32() : 0;

        DecodedPicture picture = DecodeAll(
            CodestreamBytes.Case(expected.GetProperty("input").GetString()!).File,
            new ComponentRequest(reduction, area),
            applyPalette: !expected.TryGetProperty("stored", out _)
        );

        JsonElement[] components = [.. expected.GetProperty("components").EnumerateArray()];
        Assert.Equal(components.Length, picture.Components.Count);
        for (int c = 0; c < components.Length; c++)
        {
            Assert.Equal(Grid(components[c]), picture.Components[c].Component);
            int[] samples = OnReferenceSize(
                picture.Components[c],
                components[c].GetProperty("w").GetInt32(),
                components[c].GetProperty("h").GetInt32()
            );
            Assert.Equal(components[c].GetProperty("sha256").GetString(), Jpeg2000Assets.Hash(samples));
        }
    }

    public static TheoryData<string> Cases => [.. CodestreamBytes.Ids("decode")];

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_file_warns_as_the_manifest_records(string id)
    {
        DecodedPicture picture = DecodeAll(CodestreamBytes.Case(id).File, new ComponentRequest());

        Assert.Equal(
            CodestreamBytes.Row(id).GetProperty("warnings").EnumerateArray().Select(warning => warning.GetString()),
            picture.Warnings.Select(warning => warning.Code)
        );
    }

    // Each call's bands hold what the pixels they complete need: mapping from them alone gives the picture that the
    // whole components give.
    [Theory]
    [InlineData("tiles-offset", 0)]
    [InlineData("tiles-offset-lossy", 2)]
    [InlineData("tiles-offset-subsampled", 0)]
    [InlineData("tiles-offset-subsampled", 1)]
    [InlineData("tiles-tiny", 0)]
    [InlineData("ht-tiles", 1)]
    [InlineData("ycc-420-tiles", 0)]
    [InlineData("ycc-420-tiles", 1)]
    [InlineData("ycc-420-tiles", 2)]
    [InlineData("ycc-420-tiles-36", 0)]
    [InlineData("ycc-420-tiles-36", 1)]
    [InlineData("ycc-420-tiles-36", 2)]
    [InlineData("grid-3x2", 0)]
    [InlineData("grid-mixed", 0)]
    public void The_bands_of_a_row_of_tiles_complete_its_pixels(string id, int reduction)
    {
        byte[] file = CodestreamBytes.Case(id).File;
        CodestreamIndex index = CodestreamBytes.ReadCase(id);
        Jp2File container = Jp2Boxes.Read(ByteSource.FromMemory(file), DecodeLimits.Default, [], CancellationToken.None);
        SampleMapping mapping = SampleMapping.Create(index.Header, container, []);
        var request = new ComponentRequest(reduction, Components: mapping.Components);
        ComponentBand[] whole =
        [
            .. DecodeAll(file, request).Components.Select(c => new ComponentBand(c.Samples, c.X, c.Y, c.Width, c.Height)),
        ];
        SizeI size = mapping.ReducedSize(index.Header, reduction);
        int finest = Enumerable.Range(0, whole.Length).MinBy(i => index.Header.Components[mapping.Components[i]].Dy);

        int row = 0;
        Decode(
            file,
            request,
            bands =>
            {
                for (int end = bands[finest].Y + bands[finest].Height - whole[finest].Y; row < end; row++)
                    Assert.Equal(Map(whole, row), Map(bands, row));
            }
        );

        Assert.Equal(size.Height, row);

        byte[] Map(ReadOnlySpan<ComponentBand> bands, int y)
        {
            var pixels = new byte[size.Width * mapping.Format.BytesPerPixel(0)];
            mapping.MapRow(bands, index.Header, container, reduction, 0, y, size.Width, pixels);
            return pixels;
        }
    }

    // Tiles of 40 rows, a component of every second row: the second row of tiles begins at row 20 of it, and its band
    // one row before that.
    [Fact]
    public void The_band_of_a_coarse_component_begins_with_the_row_above_the_tiles()
    {
        byte[] file = CodestreamBytes.Case("ycc-420-tiles").File;
        CodestreamHeader header = CodestreamBytes.ReadCase("ycc-420-tiles").Header;
        List<(int Y, int Bottom)[]> calls = Rows(file, new ComponentRequest());

        Assert.Equal((2, 2), (header.Components[1].Dx, header.Components[1].Dy));
        for (int call = 1; call < calls.Count; call++)
        {
            int top = header.Tile.Y + call * header.Tile.Height;
            Assert.Equal(top, calls[call][0].Y);
            Assert.Equal((top + 1) / 2 - 1, calls[call][1].Y);
            Assert.Equal(calls[call - 1][1].Bottom - 1, calls[call][1].Y);
        }
    }

    // A picture of rows 1 to 12 in tiles of two rows, whose second component has the rows 4, 8 and 12 of the grid.
    [Fact]
    public void A_component_without_a_row_in_the_tiles_keeps_its_last_one()
    {
        byte[] file = CodestreamBytes.Join(
            CodestreamBytes.Size(8, 13, 8, 2, 8, 8),
            CodestreamBytes.Coding(0),
            CodestreamBytes.Quantization(0, 8),
            CodestreamBytes.TilePart(0, 0, 1, [], 0x00, 0x00)
        );
        file[23] = 1; // YOsiz
        file[39] = 1; // YTOsiz
        file[47] = 4; // YRsiz of the second component

        List<(int Y, int Bottom)[]> calls = Rows(file, new ComponentRequest());

        Assert.Equal([(1, 5), (5, 7), (7, 9), (9, 11), (11, 13)], calls.Select(call => call[0]));
        Assert.Equal([(1, 2), (1, 2), (1, 3), (2, 3), (2, 4)], calls.Select(call => call[1]));
    }

    [Theory]
    [InlineData("tiles-offset", 0, 21, 15, 40, 30)]
    [InlineData("tiles-offset-lossy", 1, 14, 7, 1, 59)]
    [InlineData("tiles-offset-subsampled", 0, 30, 40, 17, 1)]
    [InlineData("resolutions-6", 0, 17, 9, 5, 7)]
    [InlineData("resolutions-6-lossy", 0, 17, 9, 5, 7)]
    [InlineData("resolutions-6-lossy", 2, 20, 11, 25, 23)]
    [InlineData("precincts-small", 1, 9, 33, 31, 8)]
    [InlineData("ht-tiles", 0, 3, 5, 50, 30)]
    [InlineData("ht-rgb-12-lossy", 0, 12, 20, 9, 9)]
    [InlineData("roi-lossy", 0, 5, 31, 20, 10)]
    // Two tiles of a row, of which the first alone has every row the area has of a component of half the size.
    [InlineData("ycc-420-tiles", 3, 39, 23, 35, 40)]
    [InlineData("ycc-420-tiles", 3, 34, 64, 42, 2)]
    public void An_area_holds_the_samples_of_the_whole_picture(string id, int reduction, int x, int y, int width, int height)
    {
        byte[] file = CodestreamBytes.Case(id).File;
        DecodedPicture whole = DecodeAll(file, new ComponentRequest(reduction));

        DecodedPicture part = DecodeAll(file, new ComponentRequest(reduction, new RectI(x, y, width, height)));

        Assert.Equal(whole.Components.Count, part.Components.Count);
        foreach (var (all, cut) in whole.Components.Zip(part.Components))
        {
            Assert.True(cut.Width > 0 && cut.Height > 0 && cut.Width * cut.Height <= width * height);
            Assert.Equal(Cut(all, new RectI(cut.X, cut.Y, cut.Width, cut.Height)), cut.Samples);
        }
    }

    // One component of a picture stored through a component transform needs all three of them.
    [Theory]
    [InlineData("rgb-8")]
    [InlineData("rgb-8-lossy")]
    [InlineData("ht-rgb-8")]
    [InlineData("jp2-rgba")]
    [InlineData("tiles-offset-lossy")]
    public void A_component_decoded_alone_is_that_of_the_whole_picture(string id)
    {
        byte[] file = CodestreamBytes.Case(id).File;
        DecodedPicture whole = DecodeAll(file, new ComponentRequest());

        for (int c = 0; c < whole.Components.Count; c++)
        {
            DecodedComponent alone = Assert.Single(DecodeAll(file, new ComponentRequest(Components: [c])).Components);
            Assert.Equal(whole.Components[c] with { Samples = [] }, alone with { Samples = [] });
            Assert.Equal(whole.Components[c].Samples, alone.Samples);
        }
    }

    [Fact]
    public void A_reduction_past_the_least_levels_is_held_to_them()
    {
        byte[] file = CodestreamBytes.Case("resolutions-4").File;
        int levels = CodestreamBytes.ReadCase("resolutions-4").LeastLevels;

        Assert.Equal(
            DecodeAll(file, new ComponentRequest(levels)).Components[0].Samples,
            DecodeAll(file, new ComponentRequest(32)).Components[0].Samples
        );
    }

    // The grid's column 1 alone, halved: ceil(2 / 2) - ceil(1 / 2) columns.
    [Fact]
    public void A_picture_whose_samples_a_reduction_leaves_out_has_empty_components()
    {
        byte[] file = CodestreamBytes.Join(
            CodestreamBytes.Size(2, 1, 2, 1, 8),
            CodestreamBytes.Coding(1),
            CodestreamBytes.Quantization(1, 8),
            CodestreamBytes.TilePart(0, 0, 1, [], 0x00, 0x00)
        );
        file[19] = 1; // XOsiz

        Assert.Equal([128], DecodeAll(file, new ComponentRequest()).Components[0].Samples);
        DecodedComponent halved = DecodeAll(file, new ComponentRequest(1)).Components[0];
        Assert.Equal((0, 1), (halved.Width, halved.Height));
        Assert.Empty(halved.Samples);
    }

    // One code-block of 4 by 4 quantiser indexes, 100 -128 5 -6, 127 -1 0 64, -128 3 -7 127 and 1 0 -100 2, of which the
    // first two of the first two rows are a region of interest: shift bit-planes above the others. The bytes are from an
    // encoder written from ITU-T T.800, annexes C, D and H. A decoder has 30 bit-planes: the background loses as many of
    // its lowest as the block has more, and stands in the middle of what is left (T.800 H.3.4).
    [Theory]
    // The background's -128 has the highest plane under the region.
    [InlineData(8, 16, "174EB0910CCC409E2029FBD6A7B65C70FA6EFAEE2C", 0)]
    [InlineData(24, 32, "174EB0910CCC40A469FB7E6334C6253E3A4E1A76A28E70459F", 2)]
    [InlineData(30, 38, "174EB0910CCC40A469FB7FDFAAF104B5111C5A5BAFE8B95BD7", 8)]
    [InlineData(37, 45, "174EB0910CCC40A469FB7FFD221C60486E918AA8EC520486CD0F", 15)]
    public void A_region_of_interest_is_whole_at_every_shift(int shift, int planes, string block, int lost)
    {
        int[] background = lost switch
        {
            0 => [5, -6, 0, 64, -128, 3, -7, 127, 1, 0, -100, 2],
            2 => [6, -6, 0, 66, -128, 0, -6, 126, 0, 0, -102, 0],
            _ => new int[12],
        };

        DecodedPicture picture = DecodeAll(OneBlock(shift, planes, block), new ComponentRequest());

        Assert.Equal(
            [100, -128, .. background[..2], 127, -1, .. background[2..]],
            picture.Components[0].Samples.Select(sample => sample - 128)
        );
        Assert.Equal(lost > 0 ? ["jpeg2000.precision-reduced"] : [], picture.Warnings.Select(warning => warning.Code));
    }

    // The same indexes without a region: no plane of theirs reaches the shift.
    [Fact]
    public void A_block_without_a_part_of_the_region_is_kept_at_every_shift()
    {
        DecodedPicture picture = DecodeAll(OneBlock(37, 8, "06C1D66706720D81B06FAE2EC2BC6A4403BF"), new ComponentRequest());

        Assert.Equal(
            [100, -128, 5, -6, 127, -1, 0, 64, -128, 3, -7, 127, 1, 0, -100, 2],
            picture.Components[0].Samples.Select(sample => sample - 128)
        );
        Assert.Empty(picture.Warnings);
    }

    [Fact]
    public void A_block_of_more_bit_planes_than_a_decoder_has_is_left_out_with_a_warning_of_its_own()
    {
        byte[] file = OneBlock(0, 32, "0102030405", exponent: 31);

        DecodedPicture picture = DecodeAll(file, new ComponentRequest());

        Assert.All(picture.Components[0].Samples, sample => Assert.Equal(128, sample));
        Assert.Equal(["jpeg2000.precision-reduced"], picture.Warnings.Select(warning => warning.Code));
    }

    // 65,535 layers, of which the last is the first with a block; its header follows 65,534 of empty packets.
    [Fact]
    public void A_block_may_come_first_in_the_last_layer()
    {
        const int Layers = 65535;
        byte[] block = Convert.FromHexString("06C1D66706720D81B06FAE2EC2BC6A4403BF");
        // The value of the block is over each of the layers before, whose packets, being empty, did not tell.
        byte[] packet = Packet('1' + new string('0', Layers - 1) + '1', 0, 22, block);

        DecodedPicture picture = DecodeAll(File(0, 7, Layers, [.. new byte[Layers - 1], .. packet]), new ComponentRequest());

        Assert.Equal([100, -128, 5, -6], picture.Components[0].Samples[..4].Select(sample => sample - 128));
        Assert.Empty(picture.Warnings);
    }

    // The whole planes are transformed, converted and looked up in parts, each after a check.
    [Theory]
    [InlineData("gray-8", 1)]
    [InlineData("rgb-8", 1 + 3)]
    [InlineData("rgb-8-lossy", 1 + 3)]
    [InlineData("jp2-palette-8", 1 + 3)]
    public void Every_walk_over_a_plane_checks_for_cancellation(string id, int walks)
    {
        int checks = 0;
        Jpeg2000Checkpoints.Hook = (checkpoint, _) => checks = checkpoint == Jpeg2000Checkpoint.Rows ? checks + 1 : 0;
        try
        {
            DecodeAll(CodestreamBytes.Case(id).File, new ComponentRequest(), applyPalette: true);
        }
        finally
        {
            Jpeg2000Checkpoints.Hook = null;
        }

        Assert.Equal(walks, checks);
    }

    [Fact]
    public void A_plane_is_walked_a_million_samples_at_a_time()
    {
        IEnumerable<Range> bands = TileDecoder.Bands(new RectI(5, 7, 2048, 1025), CancellationToken.None);

        Assert.Equal([0..1048576, 1048576..2097152, 2097152..2099200], bands);
        Assert.Equal([0..2000000, 2000000..4000000], TileDecoder.Bands(new RectI(0, 0, 2000000, 2), CancellationToken.None));
        Assert.Empty(TileDecoder.Bands(new RectI(0, 0, 3, 0), CancellationToken.None));
    }

    internal static void Decode(byte[] file, ComponentRequest request, ComponentBandHandler onBand) =>
        Decode(file, request, DecodeLimits.Default, [], onBand, CancellationToken.None);

    internal static void Decode(
        byte[] file,
        ComponentRequest request,
        DecodeLimits limits,
        List<DecodeWarning> warnings,
        ComponentBandHandler onBand,
        CancellationToken cancellationToken
    )
    {
        IByteSource source = ByteSource.FromMemory(file);
        Jp2File container = Jp2Boxes.Read(source, limits, warnings, cancellationToken);
        CodestreamIndex index = CodestreamReader.Read(
            source,
            container.CodestreamOffset,
            container.CodestreamLength,
            limits,
            warnings,
            cancellationToken
        );
        Jpeg2000Decoder.Decode(source, index, request, limits, warnings, onBand, cancellationToken);
    }

    internal static DecodedPicture DecodeAll(byte[] file, ComponentRequest request, bool applyPalette = false) =>
        Jpeg2000Decoder.DecodeComponents(
            ByteSource.FromMemory(file),
            request,
            applyPalette,
            DecodeLimits.Default,
            CancellationToken.None
        );

    // A picture of 4 by 4 samples of 8 bits in one block of all its passes and without zero bit-planes above it.
    private static byte[] OneBlock(int shift, int planes, string block, int exponent = 7) =>
        File(shift, exponent, 1, Packet("11", exponent + 1 + shift - planes, 3 * planes - 2, Convert.FromHexString(block)));

    // No decomposition, and exponent + 1 bit-planes besides the shift.
    private static byte[] File(int shift, int exponent, int layers, byte[] packets) =>
        CodestreamBytes.Join(
            CodestreamBytes.Size(4, 4, 4, 4, 8),
            CodestreamBytes.Segment(0x52, 0, 0, (byte)(layers >> 8), (byte)layers, 0, 0, 4, 4, 0, 1),
            CodestreamBytes.Quantization(0, exponent),
            CodestreamBytes.Segment(0x5E, 0, 0, (byte)shift),
            CodestreamBytes.TilePart(0, 0, 1, [], packets),
            CodestreamBytes.End
        );

    // A packet of one block that begins with the bits start, those of its inclusion last (ITU-T T.800 B.10). Its length has
    // 3 bits, and floor(log2 passes) more.
    private static byte[] Packet(string start, int zeroPlanes, int passes, byte[] block)
    {
        int lengthBits = 5 + int.Log2(passes);
        string bits =
            start
            + new string('0', zeroPlanes)
            + "1"
            + (passes < 37 ? $"1111{passes - 6:b5}" : $"111111111{passes - 37:b7}")
            + "110"
            + Convert.ToString(block.Length, 2).PadLeft(lengthBits, '0');
        List<byte> header = [];
        for (int at = 0; at < bits.Length; )
        {
            // The byte after 0xFF begins with a zero.
            int count = header.Count > 0 && header[^1] == 0xFF ? 7 : 8;
            header.Add(Convert.ToByte(bits[at..Math.Min(at + count, bits.Length)].PadRight(count, '0'), 2));
            at += count;
        }
        Assert.NotEqual(0xFF, header[^1]);
        return [.. header, .. block];
    }

    // The first row and the row after the last that each component's band holds, call by call.
    private static List<(int Y, int Bottom)[]> Rows(byte[] file, ComponentRequest request)
    {
        List<(int, int)[]> calls = [];
        Decode(file, request, bands => calls.Add([.. bands.ToArray().Select(band => (band.Y, band.Y + band.Height))]));
        return calls;
    }

    private static int[] Cut(DecodedComponent component, RectI area)
    {
        var samples = new int[area.Width * area.Height];
        for (int y = 0; y < area.Height; y++)
            component
                .Samples.AsSpan((area.Y + y - component.Y) * component.Width + area.X - component.X, area.Width)
                .CopyTo(samples.AsSpan(y * area.Width));
        return samples;
    }

    // OpenJPEG gives a reduced component ceil((x1 - x0) / 2^r) columns (opj_image_comp_header_update), which at an odd
    // origin is one more than its resolution has, and leaves that column zero; the rows likewise.
    private static int[] OnReferenceSize(DecodedComponent component, int width, int height)
    {
        if ((component.Width, component.Height) == (width, height))
            return component.Samples;
        Assert.InRange(width - component.Width, 0, component.X > 0 ? 1 : 0);
        Assert.InRange(height - component.Height, 0, component.Y > 0 ? 1 : 0);
        var samples = new int[width * height];
        for (int y = 0; y < component.Height; y++)
            component.Samples.AsSpan(y * component.Width, component.Width).CopyTo(samples.AsSpan(y * width));
        return samples;
    }

    private static CodestreamComponent Grid(JsonElement component) =>
        new(
            component.GetProperty("dx").GetInt32(),
            component.GetProperty("dy").GetInt32(),
            component.GetProperty("prec").GetInt32(),
            component.GetProperty("sgnd").GetInt32() != 0
        );

    private static RectI Corners(JsonElement corners) =>
        new(
            corners[0].GetInt32(),
            corners[1].GetInt32(),
            corners[2].GetInt32() - corners[0].GetInt32(),
            corners[3].GetInt32() - corners[1].GetInt32()
        );
}
