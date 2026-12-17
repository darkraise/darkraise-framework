using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heif;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Darkraise.IO.Containers;
using Xunit;
using F = Darkraise.Imaging.Tests.Codecs.Heif.HeifTestFile;
using RectI = Darkraise.Imaging.Primitives.RectI;
using SizeI = Darkraise.Imaging.Primitives.SizeI;

namespace Darkraise.Imaging.Tests.Codecs.Heif;

// One test per point of the shared HEIF layer's contract (HeifLayerContract.Points), each driving synthetic files
// through HeifImageReader and HeifImageComposer with a fake decoder; RGB(A) is always checked against YuvToRgb over the
// planes the layer should have built.
public sealed class HeifLayerContractTests
{
    private static readonly IReadOnlySet<string> Understood = new HashSet<string>(StringComparer.Ordinal) { "av1C" };
    private static readonly CicpColour Bt709 = new(1, 1, 1, true);
    private static readonly HeifTransforms None = new(null, 1);

    [Fact]
    [Trait("Contract", "C1")]
    public void C1_reads_identifies_and_composes_a_coded_item()
    {
        var image = new FakeImage(65, 47);
        Run run = Open(Single(image, F.Nclx(1, 13, 6, true)));

        HeifCodedNode node = Assert.IsType<HeifCodedNode>(run.Description.Primary);
        Assert.Equal(new SizeI(65, 47), node.Size);
        Assert.Null(run.Description.Alpha);
        ImageInfo info = run.Composer.Identify(CancellationToken.None);
        Assert.Equal(
            ("heif", 65, 47, PixelFormat.Rgb8, 8),
            (info.FormatId, info.Width, info.Height, info.PixelFormat, info.BitsPerSample)
        );
        Assert.Equal(new CicpColour(1, 13, 6, true), info.Cicp);

        (ImageInfo composed, MemoryPixelSink sink) = Compose(run);
        Assert.Equal(info, composed with { Warnings = info.Warnings });
        Same(Convert(image.Planes(), null, false, new CicpColour(1, 13, 6, true), None), sink);
    }

    [Fact]
    [Trait("Contract", "C2")]
    public void C2_the_decoder_gets_the_item_data_and_configuration_the_layer_read()
    {
        var image = new FakeImage(64, 64);
        Run run = Open(Single(image));
        Compose(run);
        (byte[] data, byte[] configuration, IReadOnlyList<HeifPropertyAssociation> properties) = run.Decoder.Inputs[1];
        Assert.Equal(image.Data(), data);
        Assert.Equal(new byte[] { 0x81, 0, 0x0C, 0 }, configuration);
        Assert.Contains(properties, p => p.Property is HeifOtherProperty { Box.TypeName: "av1C" });
        Assert.Contains(properties, p => p.Property is HeifIspe { Width: 64, Height: 64 });

        // The item's 13 bytes and the 4-byte av1C payload are read under MaxItemBytes, before any decoder call.
        Run small = Open(Single(image), DecodeLimits.Default with { MaxItemBytes = 12 });
        Assert.Throws<ImageLimitExceededException>(() => small.Composer.Identify(CancellationToken.None));
        Assert.Empty(small.Decoder.Headers);
        Assert.Throws<ImageLimitExceededException>(() => Open(Single(image), DecodeLimits.Default with { MaxItemBytes = 3 }));
    }

    [Theory]
    [Trait("Contract", "C3")]
    [InlineData(0, 8, 8)]
    [InlineData(1, 10, 10)]
    [InlineData(2, 12, 12)]
    [InlineData(3, 8, 8)]
    [InlineData(1, 10, 8)]
    [InlineData(3, 12, 10)]
    public void C3_planes_keep_each_layout_and_depth_and_an_absent_colour(int layoutIndex, int luma, int chroma)
    {
        var layout = (YuvLayout)layoutIndex;
        var image = new FakeImage(37, 21, layout, luma, chroma);
        Run run = Open(Single(image));

        YuvPlanes planes = run.Composer.ComposePlanes(run.Description.Primary, null, CancellationToken.None).Planes;
        SamePlanes(image.Planes(), planes);
        Assert.Null(planes.BitstreamColour);
        Assert.Equal(YuvToRgb.OutputFormat(layout, luma, false), run.Composer.Identify(CancellationToken.None).PixelFormat);
    }

    [Theory]
    [Trait("Contract", "C4")]
    [InlineData(10, 8)]
    [InlineData(8, 10)]
    [InlineData(12, 10)]
    public void C4_chroma_of_another_depth_is_brought_to_the_luma_depth(int luma, int chroma)
    {
        var image = new FakeImage(33, 19, YuvLayout.Y420, luma, chroma, FullRange: false, Colour: new CicpColour(1, 1, 1, false));
        (_, MemoryPixelSink sink) = Compose(Open(Single(image)));

        YuvPlanes planes = image.Planes();
        int max = (1 << luma) - 1;
        ushort Bring(ushort c) =>
            chroma < luma
                ? (ushort)(c << (luma - chroma))
                : (ushort)Math.Min(max, (c + (1 << (chroma - luma - 1))) >> (chroma - luma));
        YuvPlanes equal = planes with { ChromaDepth = luma, U = [.. planes.U!.Select(Bring)], V = [.. planes.V!.Select(Bring)] };
        Same(Convert(equal, null, false, new CicpColour(1, 1, 1, false), None), sink);
    }

    [Theory]
    [Trait("Contract", "C5")]
    [InlineData(HeifAuxiliaryItem.AlphaUrn)]
    [InlineData(HeifAuxiliaryItem.HevcAlphaUrn)]
    public void C5_auxiliary_items_are_listed_and_alpha_is_recognised(string alphaUrn)
    {
        var colour = new FakeImage(64, 48);
        var alpha = new FakeImage(64, 48, YuvLayout.Mono, Seed: 2);
        var depth = new FakeImage(32, 24, YuvLayout.Mono, 10, 10, Seed: 3);
        byte[] file = new F()
            .Item(1, "av01", colour.Data(), F.Av1C(), F.Ispe(64, 48))
            .Item(2, "av01", alpha.Data(), F.Av1C(), F.Ispe(64, 48), F.AuxC(alphaUrn))
            .Item(3, "av01", depth.Data(), F.Av1C(), F.Ispe(32, 24), F.AuxC("urn:mpeg:hevc:2015:auxid:2", 1, 2, 3), F.Irot(1))
            .Reference("auxl", 2, 1)
            .Reference("auxl", 3, 1)
            .Build();
        HeifImageDescription description = Open(file).Description;

        Assert.Equal(2u, description.Alpha?.ItemId);
        Assert.Collection(
            description.Auxiliaries,
            a =>
                Assert.Equal(
                    (2u, alphaUrn, 0, new SizeI(64, 48), None, 1u),
                    (a.ItemId, a.Urn, a.Subtype.Length, a.Size, a.Transforms, a.BelongsTo)
                ),
            a =>
            {
                Assert.Equal((3u, "urn:mpeg:hevc:2015:auxid:2", new SizeI(32, 24), 1u), (a.ItemId, a.Urn, a.Size, a.BelongsTo));
                Assert.Equal(new byte[] { 1, 2, 3 }, a.Subtype);
                Assert.Equal(new HeifTransforms(null, 8), a.Transforms);
                Assert.False(a.IsAlpha);
            }
        );

        // Per-tile alpha with no alpha grid: an alpha grid in the colour grid's layout, under an unused item id.
        Grid grid = GridFile(2, 2, 64, 64, 128, 120, perTileAlpha: true);
        Run run = Open(grid.File.Build());
        HeifGridNode alphaGrid = Assert.IsType<HeifGridNode>(run.Description.Alpha?.Image);
        Assert.Equal(grid.AlphaIds, alphaGrid.Tiles.Select(t => t.ItemId));
        Assert.Null(run.Description.Meta.Find(alphaGrid.ItemId));
        Assert.Equal(run.Description.Alpha!.ItemId, alphaGrid.ItemId);
        (_, MemoryPixelSink sink) = Compose(run);
        Same(Convert(grid.Colour(), grid.Alpha(), false, Bt709, None), sink);
    }

    [Fact]
    [Trait("Contract", "C6")]
    public void C6_an_auxiliary_composes_alone_and_planes_compose_by_region()
    {
        var colour = new FakeImage(64, 48);
        var depth = new FakeImage(40, 30, YuvLayout.Mono, 10, 10, FullRange: false, Seed: 3);
        var mask = new FakeImage(64, 48, YuvLayout.Mono, Seed: 4);
        byte[] file = new F()
            .Item(1, "av01", colour.Data(), F.Av1C(), F.Ispe(64, 48))
            .Item(
                2,
                "av01",
                depth.Data(),
                F.Av1C(),
                F.Ispe(40, 30),
                F.AuxC("urn:example:depth"),
                F.Clap(20, 1, 10, 1, 1, 1, 0, 1),
                F.Irot(2)
            )
            .Item(3, "av01", mask.Data(), F.Av1C(), F.Ispe(64, 48), F.AuxC("urn:example:mask"))
            .Reference("auxl", 2, 1)
            .Reference("auxl", 3, 1)
            .Build();
        Run run = Open(file);

        // The 20x10 crop centred one column right of centre: (40 - 20) / 2 + 1 = 11, (30 - 10) / 2 = 10.
        var sink = new MemoryPixelSink();
        AuxiliaryInfo info = run.Composer.ComposeAuxiliary(run.Description.Auxiliaries[0], sink, CancellationToken.None);
        Assert.Equal(
            new AuxiliaryInfo(new SizeI(40, 30), new RectI(11, 10, 20, 10), new SizeI(20, 10), 10, false, 3, PixelFormat.Gray16),
            info
        );
        ushort[] samples = depth.Planes().Y;
        ushort[] expected = [.. Enumerable.Range(0, 10).SelectMany(y => samples.AsSpan(((10 + y) * 40) + 11, 20).ToArray())];
        Assert.Equal(expected, System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(sink.Pixels).ToArray());

        var gray = new MemoryPixelSink();
        Assert.Equal(
            PixelFormat.Gray8,
            run.Composer.ComposeAuxiliary(run.Description.Auxiliaries[1], gray, CancellationToken.None).Format
        );
        Assert.Equal(mask.Planes().Y.Select(v => (byte)v), gray.Pixels);

        // A 4:2:0 region rounds outward to even positions: (3, 5, 10, 7) gives the planes of (2, 4, 12, 8).
        ComposedPlanes part = run.Composer.ComposePlanes(run.Description.Primary, new RectI(3, 5, 10, 7), CancellationToken.None);
        Assert.Equal(new Darkraise.Imaging.Primitives.PointI(2, 4), part.Origin);
        SamePlanes(Crop(colour.Planes(), new RectI(2, 4, 12, 8)), part.Planes);
    }

    [Fact]
    [Trait("Contract", "C7")]
    public void C7_colour_comes_from_nclx_then_the_bitstream_then_BT601()
    {
        var coded = new FakeImage(40, 20, Colour: new CicpColour(1, 13, 5, true));
        ImageInfo fromNclx = Open(Single(coded, F.Nclx(9, 16, 9, false))).Composer.Identify(CancellationToken.None);
        Assert.Equal(new CicpColour(9, 16, 9, false), fromNclx.Cicp);
        Assert.Empty(fromNclx.Warnings);

        ImageInfo fromBitstream = Open(Single(coded)).Composer.Identify(CancellationToken.None);
        Assert.Equal(new CicpColour(1, 13, 5, true), fromBitstream.Cicp);
        Assert.Empty(fromBitstream.Warnings);

        var silent = new FakeImage(40, 20, FullRange: false);
        Run run = Open(Single(silent));
        (ImageInfo unspecified, MemoryPixelSink sink) = Compose(run);
        Assert.Equal(new CicpColour(2, 2, 6, false), unspecified.Cicp);
        Assert.Equal("heif.colour-unspecified", Assert.Single(unspecified.Warnings).Code);
        Same(Convert(silent.Planes(), null, false, new CicpColour(2, 2, 6, false), None), sink);
    }

    [Fact]
    [Trait("Contract", "C8")]
    public void C8_grids_and_identities_resolve_and_a_region_decodes_only_its_tiles()
    {
        Grid grid = GridFile(2, 2, 64, 64, 120, 100);
        (_, MemoryPixelSink whole) = Compose(Open(grid.File.Build()));
        Same(Convert(grid.Colour(), null, false, Bt709, None), whole);

        // An identity over the grid composes the same image.
        byte[] identity = GridFile(2, 2, 64, 64, 120, 100, gridId: 10)
            .File.Item(1, "iden", [], F.Ispe(120, 100))
            .Reference("dimg", 1, 10)
            .Build();
        (_, MemoryPixelSink viaIdentity) = Compose(Open(identity));
        Assert.Equal(whole.Pixels, viaIdentity.Pixels);

        // A region inside the first tile decodes that tile alone.
        Run run = Open(grid.File.Build());
        (_, MemoryPixelSink region) = Compose(run, new DecodeRequest { Region = new RectI(3, 5, 20, 30) });
        Assert.Equal([grid.TileIds[0]], run.Decoder.Decodes);
        Same(Convert(grid.Colour(), null, false, Bt709, None, new RectI(3, 5, 20, 30)), region);

        var tile = new FakeImage(64, 64);
        Assert.Throws<MalformedFileException>(() =>
            Open(new F().Item(1, "iden", []).Item(2, "iden", []).Reference("dimg", 1, 2).Reference("dimg", 2, 1).Build())
        );
        // Five identities over a coded item: derived 5 deep. MaxNestingDepth also bounds the boxes (meta, iprp, ipco).
        F chained = new F();
        for (uint id = 1; id <= 5; id++)
        {
            chained.Item(id, "iden", []).Reference("dimg", id, id + 1);
        }

        byte[] chain = chained.Item(6, "av01", tile.Data(), F.Av1C(), F.Ispe(64, 64)).Build();
        Assert.Throws<ImageLimitExceededException>(() => Open(chain, DecodeLimits.Default with { MaxNestingDepth = 4 }));
        Open(chain, DecodeLimits.Default with { MaxNestingDepth = 5 });
        Assert.Throws<UnsupportedFormatException>(() =>
            Open(
                new F()
                    .Item(1, "iovl", [0, 0])
                    .Item(2, "av01", tile.Data(), F.Av1C(), F.Ispe(64, 64))
                    .Reference("dimg", 1, 2)
                    .Build()
            )
        );
        Assert.Throws<MalformedFileException>(() => Open(TwoTileGrid(tile).Reference("dimg", 1, 2, 2).Build()));
        Assert.Throws<UnsupportedFormatException>(() =>
            Open(
                TwoTileGrid(tile)
                    .Item(4, "grid", F.Grid(1, 2, 128, 64))
                    .Reference("dimg", 1, 2, 3)
                    .Reference("dimg", 4, 3, 2)
                    .Build()
            )
        );
        Assert.Throws<MalformedFileException>(() => Open(TwoTileGrid(tile, width: 64).Reference("dimg", 1, 2, 3).Build()));
        Assert.Throws<MalformedFileException>(() => Open(TwoTileGrid(tile, width: 140).Reference("dimg", 1, 2, 3).Build()));
        Assert.Throws<MalformedFileException>(() => Open(TwoTileGrid(tile).Reference("dimg", 1, 2).Build()));

        // A tile unlike the first in layout, depth or range, and an item whose ispe is not its coded size, are malformed.
        foreach (
            FakeImage other in new[]
            {
                tile with
                {
                    Layout = YuvLayout.Y444,
                    Seed = 7,
                },
                tile with
                {
                    LumaDepth = 10,
                    ChromaDepth = 10,
                    Seed = 7,
                },
                tile with
                {
                    FullRange = false,
                    Seed = 7,
                },
            }
        )
        {
            byte[] mismatched = new F()
                .Item(1, "grid", F.Grid(1, 2, 128, 64))
                .Item(2, "av01", tile.Data(), F.Av1C(), F.Ispe(64, 64))
                .Item(3, "av01", other.Data(), F.Av1C(), F.Ispe(64, 64))
                .Reference("dimg", 1, 2, 3)
                .Build();
            Assert.Throws<MalformedFileException>(() => Compose(Open(mismatched)));
        }

        byte[] wrongIspe = new F().Item(1, "av01", tile.Data(), F.Av1C(), F.Ispe(64, 48)).Build();
        Assert.Throws<MalformedFileException>(() => Compose(Open(wrongIspe)));
    }

    [Fact]
    [Trait("Contract", "C9")]
    public void C9_clap_is_applied_after_conversion_and_irot_imir_are_reported()
    {
        // 65x47: centre (32.5, 23.5); a 40x30 crop offset by (1/2, -1/2) starts at (13, 8).
        var image = new FakeImage(65, 47, Colour: Bt709);
        HeifTestProperty clap = F.Clap(40, 1, 30, 1, 1, 2, -1, 2);
        Run run = Open(Single(image, clap, F.Irot(1), F.Imir(0)));
        var transforms = new HeifTransforms(new RectI(13, 8, 40, 30), 5);
        Assert.Equal(transforms, run.Description.Transforms);
        (ImageInfo info, MemoryPixelSink sink) = Compose(run);
        Assert.Equal((40, 30, 5), (info.Width, info.Height, info.Orientation));
        Same(Convert(image.Planes(), null, false, Bt709, transforms), sink);

        var region = new RectI(1, 3, 11, 9);
        (_, MemoryPixelSink part) = Compose(Open(Single(image, clap)), new DecodeRequest { Region = region });
        Same(Convert(image.Planes(), null, false, Bt709, transforms with { Orientation = 1 }, region), part);

        Assert.Throws<MalformedFileException>(() => Open(Single(image, F.Clap(40, 1, 30, 1, 0, 1, 0, 1))));
        Assert.Throws<UnsupportedFormatException>(() => Open(Single(image, F.Imir(0), F.Irot(1))));
        var tile = new FakeImage(64, 64);
        Assert.Throws<UnsupportedFormatException>(() =>
            Open(
                new F()
                    .Item(1, "grid", F.Grid(1, 2, 128, 64))
                    .Item(2, "av01", tile.Data(), F.Av1C(), F.Ispe(64, 64), F.Irot(1))
                    .Item(3, "av01", tile.Data(), F.Av1C(), F.Ispe(64, 64))
                    .Reference("dimg", 1, 2, 3)
                    .Build()
            )
        );
        Assert.Throws<UnsupportedFormatException>(() =>
            Open(
                new F()
                    .Item(1, "iden", [])
                    .Item(2, "av01", tile.Data(), F.Av1C(), F.Ispe(64, 64), F.Imir(1))
                    .Reference("dimg", 1, 2)
                    .Build()
            )
        );
    }

    [Fact]
    [Trait("Contract", "C10")]
    public void C10_alpha_takes_its_colour_items_transforms_and_is_widened_and_unmultiplied()
    {
        var colour = new FakeImage(65, 47, Colour: Bt709);
        var limited = new FakeImage(65, 47, YuvLayout.Mono, FullRange: false, Seed: 5);
        HeifTestProperty clap = F.Clap(40, 1, 30, 1, 1, 2, -1, 2);
        byte[] Build(FakeImage alpha, bool premultiplied, params HeifTestProperty[] alphaTransforms)
        {
            F file = new F()
                .Item(1, "av01", colour.Data(), F.Av1C(), F.Ispe(65, 47), clap, F.Irot(3))
                .Item(
                    2,
                    "av01",
                    alpha.Data(),
                    [F.Av1C(), F.Ispe(alpha.Width, alpha.Height), F.AuxC(HeifAuxiliaryItem.AlphaUrn), .. alphaTransforms]
                )
                .Reference("auxl", 2, 1);
            return (premultiplied ? file.Reference("prem", 1, 2) : file).Build();
        }

        var transforms = new HeifTransforms(new RectI(13, 8, 40, 30), 6);
        (_, MemoryPixelSink inherits) = Compose(Open(Build(limited, premultiplied: true)));
        Same(Convert(colour.Planes(), limited.Planes(), true, Bt709, transforms), inherits);
        (_, MemoryPixelSink same) = Compose(Open(Build(limited, false, clap, F.Irot(3))));
        Same(Convert(colour.Planes(), limited.Planes(), false, Bt709, transforms), same);

        Assert.Throws<UnsupportedFormatException>(() => Open(Build(limited, false, F.Irot(1))));
        Assert.Throws<UnsupportedFormatException>(() => Open(Build(limited with { Width = 64 }, false)));
        Run deeper = Open(Build(limited with { LumaDepth = 10, ChromaDepth = 10 }, false));
        Assert.Throws<UnsupportedFormatException>(() => deeper.Composer.Identify(CancellationToken.None));
    }

    [Fact]
    [Trait("Contract", "C11")]
    public void C11_items_auxiliaries_and_item_bytes_have_their_own_caps_and_frames_do_not_count_tiles()
    {
        Grid grid = GridFile(2, 2, 64, 64, 128, 128);
        byte[] file = grid.File.Build();
        var limits = DecodeLimits.Default with { MaxFrames = 1, MaxItems = 5 };
        Assert.Equal(5, new HeifDecodeBudget(limits).ContainerLimits.MaxChainLength);
        Compose(Open(file, limits));
        Assert.Throws<ImageLimitExceededException>(() => Open(file, limits with { MaxItems = 4 }));

        // All item data read in one call: the grid's 8 bytes and four tiles of 13.
        Compose(Open(file, DecodeLimits.Default with { MaxInputBytes = 60 }));
        Assert.Throws<ImageLimitExceededException>(() => Compose(Open(file, DecodeLimits.Default with { MaxInputBytes = 59 })));

        var image = new FakeImage(64, 64);
        var mask = new FakeImage(64, 64, YuvLayout.Mono, Seed: 2);
        byte[] twoAuxiliaries = new F()
            .Item(1, "av01", image.Data(), F.Av1C(), F.Ispe(64, 64))
            .Item(2, "av01", mask.Data(), F.Av1C(), F.Ispe(64, 64), F.AuxC("urn:example:a"))
            .Item(3, "av01", mask.Data(), F.Av1C(), F.Ispe(64, 64), F.AuxC("urn:example:b"))
            .Reference("auxl", 2, 1)
            .Reference("auxl", 3, 1)
            .Build();
        Assert.Equal(2, Open(twoAuxiliaries, DecodeLimits.Default with { MaxAuxiliaryItems = 2 }).Description.Auxiliaries.Count);
        Assert.Throws<ImageLimitExceededException>(() =>
            Open(twoAuxiliaries, DecodeLimits.Default with { MaxAuxiliaryItems = 1 })
        );
    }

    [Fact]
    [Trait("Contract", "C12")]
    public void C12_planes_are_compared_exactly_and_rgba_through_the_conversion()
    {
        Grid grid = GridFile(2, 2, 64, 64, 120, 100, perTileAlpha: true, gridProperties: [F.Clap(100, 1, 80, 1, 0, 1, 0, 1)]);
        Run run = Open(grid.File.Build());
        YuvPlanes colour = run.Composer.ComposePlanes(run.Description.Primary, null, CancellationToken.None).Planes;
        YuvPlanes alpha = run.Composer.ComposePlanes(run.Description.Alpha!.Image, null, CancellationToken.None).Planes;
        SamePlanes(grid.Colour(), colour);
        SamePlanes(grid.Alpha(), alpha);

        (_, MemoryPixelSink sink) = Compose(Open(grid.File.Build()));
        Same(Convert(colour, alpha, false, Bt709, new HeifTransforms(new RectI(10, 10, 100, 80), 1)), sink);
    }

    [Fact]
    [Trait("Contract", "C13")]
    public void C13_an_essential_property_nobody_understands_is_refused()
    {
        var image = new FakeImage(64, 64);
        Assert.Throws<UnsupportedFormatException>(() => Open(Single(image, F.Other("abcd", true, 1))));
        Open(Single(image, F.Other("abcd", false, 1)));
        Open(Single(image, F.Other("abcd", true, 1)), understood: new HashSet<string>(StringComparer.Ordinal) { "av1C", "abcd" });
        Assert.Equal(8, Open(Single(image, F.Irot(1) with { Essential = false })).Description.Transforms.Orientation);
        Assert.Throws<UnsupportedFormatException>(() =>
            Open(
                new F()
                    .Item(1, "grid", F.Grid(1, 2, 128, 64))
                    .Item(2, "av01", image.Data(), F.Av1C(), F.Ispe(64, 64), F.Other("abcd", true))
                    .Item(3, "av01", image.Data(), F.Av1C(), F.Ispe(64, 64))
                    .Reference("dimg", 1, 2, 3)
                    .Build()
            )
        );
    }

    [Fact]
    [Trait("Contract", "C14")]
    public void C14_one_budget_charges_each_buffer_once_and_identify_reads_headers_only()
    {
        Grid grid = GridFile(2, 2, 64, 64, 128, 128, perTileAlpha: true);
        byte[] file = grid.File.Build();
        Run identify = Open(file);
        ImageInfo info = identify.Composer.Identify(CancellationToken.None);
        Assert.Empty(identify.Decoder.Decodes);
        Assert.Equal([grid.TileIds[0], grid.AlphaIds[0]], identify.Decoder.Headers);

        Run run = Open(file);
        (ImageInfo composed, _) = Compose(run);
        Assert.Equal(info, composed with { Warnings = info.Warnings });

        // The colour and alpha canvases and one tile's planes, reused across the four colour tiles; the alpha tiles reuse
        // the released colour tiles' luma buffer, which has their length.
        const long canvas = (128 * 128 + 2 * 64 * 64) * 2;
        const long tile = (64 * 64 + 2 * 32 * 32) * 2;
        const long alphaCanvas = 128 * 128 * 2;
        Assert.Equal(canvas + tile + alphaCanvas, run.Budget.Charged);
        Assert.Throws<ImageLimitExceededException>(() =>
            Compose(Open(file, DecodeLimits.Default with { MaxDecompressedBytes = canvas + tile + alphaCanvas - 1 }))
        );
    }

    [Fact]
    [Trait("Contract", "C14")]
    public void C14_a_codec_charges_its_own_buffers_and_refunds_them()
    {
        var budget = new HeifDecodeBudget(DecodeLimits.Default with { MaxDecompressedBytes = 100 });
        budget.Charge(60, "a frame");
        Assert.Throws<ImageLimitExceededException>(() => budget.Charge(41, "a second frame"));
        Assert.Throws<ImageLimitExceededException>(() => budget.Allocate<ushort>(21, "a plane"));
        budget.Refund(60);
        Assert.Equal(0, budget.Charged);
        Assert.Equal(50, budget.Allocate<ushort>(50, "a plane").Length);
        Assert.Throws<ArgumentOutOfRangeException>(() => budget.Refund(101));
    }

    private sealed record Run(
        HeifImageDescription Description,
        HeifImageComposer Composer,
        FakeCodedImageDecoder Decoder,
        HeifDecodeBudget Budget
    );

    private sealed record Grid(F File, uint[] TileIds, uint[] AlphaIds, Func<YuvPlanes> Colour, Func<YuvPlanes> Alpha);

    private static Run Open(byte[] file, DecodeLimits? limits = null, IReadOnlySet<string>? understood = null)
    {
        var budget = new HeifDecodeBudget(limits ?? DecodeLimits.Default);
        HeifImageDescription description = HeifImageReader.Read(
            ByteSource.FromMemory(file),
            budget,
            understood ?? Understood,
            CancellationToken.None
        );
        var decoder = new FakeCodedImageDecoder();
        return new Run(description, new HeifImageComposer("heif", description, decoder, budget), decoder, budget);
    }

    private static (ImageInfo Info, MemoryPixelSink Sink) Compose(Run run, DecodeRequest? request = null)
    {
        var sink = new MemoryPixelSink();
        ImageInfo info = run.Composer.Compose(request ?? new DecodeRequest(), sink, CancellationToken.None);
        return (info, sink);
    }

    private static MemoryPixelSink Convert(
        YuvPlanes planes,
        YuvPlanes? alpha,
        bool premultiplied,
        CicpColour colour,
        HeifTransforms transforms,
        RectI? region = null
    )
    {
        var sink = new MemoryPixelSink();
        YuvToRgb.Convert(planes, alpha, premultiplied, colour, transforms, region, null, sink, CancellationToken.None);
        return sink;
    }

    private static void Same(MemoryPixelSink expected, MemoryPixelSink actual)
    {
        Assert.Equal(expected.Header, actual.Header);
        Assert.Equal(expected.Pixels, actual.Pixels);
    }

    private static void SamePlanes(YuvPlanes expected, YuvPlanes actual)
    {
        Assert.Equal(
            (expected.Width, expected.Height, expected.Layout, expected.LumaDepth, expected.ChromaDepth, expected.FullRange),
            (actual.Width, actual.Height, actual.Layout, actual.LumaDepth, actual.ChromaDepth, actual.FullRange)
        );
        Assert.Equal(
            expected.Y.AsSpan(0, expected.Width * expected.Height).ToArray(),
            actual.Y.AsSpan(0, actual.Width * actual.Height).ToArray()
        );
        int chroma = expected.ChromaWidth * expected.ChromaHeight;
        Assert.Equal(expected.U?.AsSpan(0, chroma).ToArray(), actual.U?.AsSpan(0, chroma).ToArray());
        Assert.Equal(expected.V?.AsSpan(0, chroma).ToArray(), actual.V?.AsSpan(0, chroma).ToArray());
    }

    private static byte[] Single(FakeImage image, params HeifTestProperty[] properties) =>
        new F().Item(1, "av01", image.Data(), [F.Av1C(), F.Ispe(image.Width, image.Height), .. properties]).Build();

    // A 1x2 grid (item 1) of two tiles (items 2 and 3); the caller adds the dimg reference.
    private static F TwoTileGrid(FakeImage tile, int width = 128) =>
        new F()
            .Item(1, "grid", F.Grid(1, 2, width, tile.Height))
            .Item(2, "av01", tile.Data(), F.Av1C(), F.Ispe(tile.Width, tile.Height))
            .Item(3, "av01", (tile with { Seed = 7 }).Data(), F.Av1C(), F.Ispe(64, 64));

    // A rows x columns grid of 4:2:0 BT.709 tiles with ids from gridId + 1, optionally an alpha item per tile.
    private static Grid GridFile(
        int rows,
        int columns,
        int tileWidth,
        int tileHeight,
        int width,
        int height,
        bool perTileAlpha = false,
        uint gridId = 1,
        HeifTestProperty[]? gridProperties = null
    )
    {
        var file = new F { Primary = 1 };
        file.Item(gridId, "grid", F.Grid(rows, columns, width, height), [F.Ispe(width, height), .. gridProperties ?? []]);
        var tiles = new FakeImage[rows * columns];
        var alphas = new FakeImage[rows * columns];
        uint[] tileIds = new uint[tiles.Length];
        uint[] alphaIds = new uint[tiles.Length];
        for (int i = 0; i < tiles.Length; i++)
        {
            tiles[i] = new FakeImage(tileWidth, tileHeight, Colour: Bt709, Seed: (byte)(10 + i));
            tileIds[i] = gridId + 1 + (uint)i;
            file.Item(tileIds[i], "av01", tiles[i].Data(), F.Av1C(), F.Ispe(tileWidth, tileHeight));
        }

        file.Reference("dimg", gridId, tileIds);
        if (perTileAlpha)
        {
            for (int i = 0; i < tiles.Length; i++)
            {
                alphas[i] = new FakeImage(tileWidth, tileHeight, YuvLayout.Mono, Seed: (byte)(40 + i));
                alphaIds[i] = gridId + 1 + (uint)(tiles.Length + i);
                file.Item(
                    alphaIds[i],
                    "av01",
                    alphas[i].Data(),
                    F.Av1C(),
                    F.Ispe(tileWidth, tileHeight),
                    F.AuxC(HeifAuxiliaryItem.AlphaUrn)
                );
                file.Reference("auxl", alphaIds[i], tileIds[i]);
            }
        }

        return new Grid(
            file,
            tileIds,
            alphaIds,
            () => Canvas(tiles, columns, width, height),
            () => Canvas(alphas, columns, width, height)
        );
    }

    // The grid's planes built pixel by pixel from each tile's own planes.
    private static YuvPlanes Canvas(FakeImage[] tiles, int columns, int width, int height)
    {
        YuvPlanes[] planes = [.. tiles.Select(t => t.Planes())];
        YuvPlanes first = planes[0];
        var canvas = first with { Width = width, Height = height, Y = new ushort[width * height] };
        int tw = first.Width;
        int th = first.Height;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                YuvPlanes tile = planes[(y / th * columns) + (x / tw)];
                canvas.Y[(y * width) + x] = tile.Y[(y % th * tw) + (x % tw)];
            }
        }

        if (first.Layout == YuvLayout.Mono)
        {
            return canvas;
        }

        int sx = first.Layout == YuvLayout.Y444 ? 0 : 1;
        int sy = first.Layout == YuvLayout.Y420 ? 1 : 0;
        canvas = canvas with
        {
            U = new ushort[canvas.ChromaWidth * canvas.ChromaHeight],
            V = new ushort[canvas.ChromaWidth * canvas.ChromaHeight],
        };
        for (int cy = 0; cy < canvas.ChromaHeight; cy++)
        {
            for (int cx = 0; cx < canvas.ChromaWidth; cx++)
            {
                int x = cx << sx;
                int y = cy << sy;
                YuvPlanes tile = planes[(y / th * columns) + (x / tw)];
                int at = (((y % th) >> sy) * tile.ChromaWidth) + ((x % tw) >> sx);
                canvas.U![(cy * canvas.ChromaWidth) + cx] = tile.U![at];
                canvas.V![(cy * canvas.ChromaWidth) + cx] = tile.V![at];
            }
        }

        return canvas;
    }

    private static YuvPlanes Crop(YuvPlanes planes, RectI rect)
    {
        var part = planes with { Width = rect.Width, Height = rect.Height };
        part = part with
        {
            Y =
            [
                .. Enumerable
                    .Range(0, rect.Height)
                    .SelectMany(r => planes.Y.AsSpan(((rect.Y + r) * planes.Width) + rect.X, rect.Width).ToArray()),
            ],
        };
        int sx = planes.Layout == YuvLayout.Y444 ? 0 : 1;
        int sy = planes.Layout == YuvLayout.Y420 ? 1 : 0;
        ushort[] Chroma(ushort[] plane) =>
            [
                .. Enumerable
                    .Range(0, part.ChromaHeight)
                    .SelectMany(r =>
                        plane.AsSpan((((rect.Y >> sy) + r) * planes.ChromaWidth) + (rect.X >> sx), part.ChromaWidth).ToArray()
                    ),
            ];
        return part with { U = Chroma(planes.U!), V = Chroma(planes.V!) };
    }
}
