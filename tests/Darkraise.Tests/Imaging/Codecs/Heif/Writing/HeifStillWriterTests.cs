using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Codecs.Heif;
using Darkraise.Imaging.Codecs.Heif.Writing;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Codecs.Heic;
using Darkraise.Imaging.Tests.Codecs.Heic.Encoding;
using Darkraise.IO;
using Darkraise.IO.Containers;
using Xunit;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Codecs.Heif.Writing;

public sealed class HeifStillWriterTests
{
    private const string Slow = "smooth-8-420-q25-slow";
    private const string Fast = "smooth-8-420-q25-fast";
    private const string GraySlow = "smooth-8-400-q25-slow";
    private const string GrayFast = "smooth-8-400-q25-fast";

    private static readonly byte[] Exif = [.. "MM\0*"u8, 0, 0, 0, 8, 0, 0];
    private static readonly byte[] Xmp = Encoding.UTF8.GetBytes("<x:xmpmeta xmlns:x='adobe:ns:meta/'/>");
    private static readonly byte[] Icc = [.. Enumerable.Range(0, 40).Select(i => (byte)(i * 7))];

    [Theory]
    [InlineData("smooth-8-420-q25-slow")]
    [InlineData("smooth-10-420-q25-slow")]
    [InlineData("smooth-8-400-q25-slow")]
    [InlineData("smooth-10-400-q25-fast")]
    [InlineData("alpha-8-420-q25-slow")]
    public void A_picture_is_read_back(string id)
    {
        HeicEncodeCase row = HeicEncodeCorpus.Case(id);
        var size = new SizeI(row.CodedWidth, row.CodedHeight);
        HeicCorpus.Opened opened = Open(Still(HevcStills.Image(size, 1, id)));

        var node = Assert.IsType<HeifCodedNode>(opened.Description.Primary);
        Assert.Equal((1u, size), (node.ItemId, node.Size));
        Assert.Equal(new HeifTransforms(null, 1), opened.Description.Transforms);
        Assert.Equal(new CicpColour(1, 13, 6, true), opened.Description.Nclx);
        AssertTile(id, Planes(opened, node), 0, 0);
    }

    [Fact]
    public void A_still_holds_its_items_in_order()
    {
        var size = new SizeI(192, 128);
        byte[] file = Write(
            Still(HevcStills.Image(size, 1, Slow)) with
            {
                Alpha = HevcStills.Image(size, 1, GraySlow),
                Icc = Icc,
                Exif = Exif,
                Xmp = Xmp,
            }
        );

        HeifMeta meta = Meta(file);
        Assert.Equal(
            [(1u, "hvc1", "Color"), (2u, "hvc1", "Alpha"), (3u, "Exif", "Exif"), (4u, "mime", "XMP")],
            meta.Items.Select(i => (i.Id, i.Type, i.Name))
        );
        Assert.Equal(["ispe", "pixi", "hvcC*", "colr", "colr"], Properties(meta, 1));
        Assert.Equal(["ispe", "pixi", "hvcC*", "auxC"], Properties(meta, 2));
        Assert.Equal(["3", "4", "2", "1"], MediaOrder(meta));
        Assert.Equal("heic", Encoding.ASCII.GetString(file, 8, 4));
        Assert.Equal("heicmif1miaf", Encoding.ASCII.GetString(file, 16, 12));

        HeifImageDescription read = HeicCorpus.Open(file).Description;
        Assert.Equal("urn:mpeg:hevc:2015:auxid:1", read.Alpha!.Urn);
        Assert.Equal((2u, 1u, size), (read.Alpha.ItemId, read.Alpha.BelongsTo, read.Alpha.Size));
        Assert.Equal(Icc, read.IccProfile);
        Assert.Equal(Exif, read.Exif);
        Assert.Equal(Xmp, read.Xmp);
    }

    // libavif also gives each tile its grid's colr or auxC, clap, irot and imir; everything else is the same.
    [Fact]
    public void A_grid_is_the_one_libavif_writes_but_for_its_tiles_properties()
    {
        byte[] theirs = LibavifStills.Grid;
        HeifMeta meta = Meta(theirs);
        byte[] ours = Write(
            Avif(
                Avif(meta, [2, 3, 4, 5], new SizeI(64, 64), new SizeI(125, 125), 3),
                Avif(meta, [7, 8, 9, 10], new SizeI(64, 64), new SizeI(125, 125), 1)
            )
        );

        foreach (string path in (string[])["ftyp", "meta/hdlr", "meta/pitm", "meta/iinf", "meta/iref", "meta/iprp/ipco", "mdat"])
            Assert.Equal(Convert.ToHexString(Payload(theirs, path)), Convert.ToHexString(Payload(ours, path)));
        HeifMeta written = Meta(ours);
        int moved = theirs.Length - ours.Length;
        foreach ((HeifItem want, HeifItem have) in meta.Items.Zip(written.Items))
        {
            Assert.Equal(want.Extents.Select(e => (e.Offset - moved, e.Length)), have.Extents.Select(e => (e.Offset, e.Length)));
            IEnumerable<HeifPropertyAssociation> kept = want.Hidden ? want.Properties.Take(3) : want.Properties;
            Assert.Equal(kept.Select(p => (p.Index, p.Essential)), have.Properties.Select(p => (p.Index, p.Essential)));
        }
    }

    [Fact]
    public void A_clean_aperture_is_written_as_libavif_writes_it()
    {
        HeifMeta meta = Meta(LibavifStills.CleanAperture);
        byte[] ours = Write(
            Avif(
                Avif(meta, [1], new SizeI(68, 46), new SizeI(67, 45), 3),
                Avif(meta, [2], new SizeI(68, 46), new SizeI(67, 45), 1)
            )
        );
        Assert.Equal(Convert.ToHexString(LibavifStills.CleanAperture), Convert.ToHexString(ours));
    }

    // The aperture's centre is half a sample left of and above the picture's: 67 - 68 and 45 - 46, over 2.
    [Fact]
    public void An_odd_size_is_cut_by_a_clean_aperture()
    {
        byte[] file = Write(Still(HevcStills.Image(new SizeI(67, 45), 1, "odd-8-420-q0-slow")));

        HeifMeta meta = Meta(file);
        Assert.Equal(["ispe", "pixi", "hvcC*", "colr", "clap*"], Properties(meta, 1));
        Assert.Equal(new HeifIspe(68, 46), meta.Find(1)!.Properties[0].Property);
        Assert.Equal(new HeifClap(67, 1, 45, 1, -1, 2, -1, 2), meta.Find(1)!.Properties[4].Property);
        Assert.Equal(new RectI(0, 0, 67, 45), HeicCorpus.Open(file).Description.Transforms.CleanAperture);
        Assert.Equal(new SizeI(67, 45), DecodedSize(file));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void An_orientation_follows_the_clean_aperture(int orientation)
    {
        var size = new SizeI(191, 125);
        byte[] file = Write(
            Still(HevcStills.Image(size, 1, Slow)) with
            {
                Alpha = HevcStills.Image(size, 1, GraySlow),
                Orientation = orientation,
            }
        );

        string[] transforms = orientation switch
        {
            1 => ["clap*"],
            2 or 4 => ["clap*", "imir*"],
            3 or 6 or 8 => ["clap*", "irot*"],
            _ => ["clap*", "irot*", "imir*"],
        };
        HeifMeta meta = Meta(file);
        Assert.Equal(["ispe", "pixi", "hvcC*", "colr", .. transforms], Properties(meta, 1));
        Assert.Equal(["ispe", "pixi", "hvcC*", "auxC", .. transforms], Properties(meta, 2));
        HeifImageDescription read = HeicCorpus.Open(file).Description;
        var expected = new HeifTransforms(new RectI(0, 0, 191, 125), orientation);
        Assert.Equal(expected, read.Transforms);
        Assert.Equal(expected, read.Alpha!.Transforms);
    }

    [Fact]
    public void A_grid_holds_its_tiles_in_raster_order()
    {
        string[] tiles = [Slow, Slow, Fast, Fast, Slow, Fast];
        byte[] file = Write(Still(HevcStills.Image(new SizeI(576, 256), 3, tiles)));

        HeifMeta meta = Meta(file);
        Assert.Equal(["grid", "hvc1", "hvc1", "hvc1", "hvc1", "hvc1", "hvc1"], meta.Items.Select(i => i.Type));
        Assert.Equal([false, true, true, true, true, true, true], meta.Items.Select(i => i.Hidden));
        HeifReference dimg = Assert.Single(meta.Find(1)!.References);
        Assert.Equal("dimg", dimg.Type);
        Assert.Equal([2u, 3u, 4u, 5u, 6u, 7u], dimg.To);
        Assert.Equal([0, 0, 1, 2, 0x02, 0x40, 0x01, 0x00], meta.ReadItemData(meta.Find(1)!));
        Assert.Equal(["ispe", "pixi", "colr"], Properties(meta, 1));
        Assert.All(Enumerable.Range(2, 6), id => Assert.Equal(["ispe", "pixi", "hvcC*"], Properties(meta, (uint)id)));

        HeicCorpus.Opened opened = HeicCorpus.Open(file);
        YuvPlanes planes = Planes(opened, opened.Description.Primary);
        for (int i = 0; i < tiles.Length; i++)
            AssertTile(tiles[i], planes, i % 3 * 192, i / 3 * 128);
    }

    [Fact]
    public void An_odd_grid_has_an_even_output_and_a_clean_aperture()
    {
        var size = new SizeI(351, 127);
        byte[] file = Write(
            Still(HevcStills.Image(size, 2, Slow, Fast)) with
            {
                Alpha = HevcStills.Image(size, 2, GrayFast, GraySlow),
                Exif = Exif,
                Orientation = 6,
            }
        );

        HeifMeta meta = Meta(file);
        Assert.Equal(["grid", "hvc1", "hvc1", "grid", "hvc1", "hvc1", "Exif"], meta.Items.Select(i => i.Type));
        Assert.Equal(["ispe", "pixi", "colr", "clap*", "irot*"], Properties(meta, 1));
        Assert.Equal(["ispe", "pixi", "auxC", "clap*", "irot*"], Properties(meta, 4));
        Assert.Equal(["ispe", "pixi", "hvcC*"], Properties(meta, 5));
        Assert.Equal(new HeifIspe(352, 128), meta.Find(1)!.Properties[0].Property);
        Assert.Equal([(1u, "dimg"), (4u, "dimg"), (4u, "auxl"), (7u, "cdsc")], References(meta));
        // Metadata, then the alpha grid and its tiles, then the colour's; the two grids' payloads are one.
        Assert.Equal(["7", "1+4", "5", "6", "2", "3"], MediaOrder(meta));

        HeicCorpus.Opened opened = HeicCorpus.Open(file);
        var expected = new HeifTransforms(new RectI(0, 0, 351, 127), 6);
        Assert.Equal(expected, opened.Description.Transforms);
        Assert.Equal(expected, opened.Description.Alpha!.Transforms);
        AssertTile(Slow, Planes(opened, opened.Description.Primary), 0, 0);
        AssertTile(GrayFast, Planes(opened, opened.Description.Alpha.Image), 0, 0);
        Assert.Equal(size, DecodedSize(file));
    }

    [Fact]
    public void A_grid_wider_than_16_bits_has_32_bit_sizes()
    {
        byte[][] tiles = [.. Enumerable.Range(0, 17).Select(i => new byte[] { (byte)i })];
        byte[] file = Write(Still(Tiled(tiles, 17, new SizeI(4096, 64), new SizeI(65537, 63))));

        HeifMeta meta = Meta(file);
        Assert.Equal([0, 1, 0, 16, 0, 1, 0, 2, 0, 0, 0, 64], meta.ReadItemData(meta.Find(1)!));
        Assert.Equal(new HeifClap(65537, 1, 63, 1, -1, 2, -1, 2), meta.Find(1)!.Properties[3].Property);
    }

    [Fact]
    public void Equal_tiles_are_written_once_and_a_tile_inside_another_is_not_shared()
    {
        byte[][] tiles =
        [
            [1, 2, 3, 4],
            [2, 3],
            [1, 2, 3, 4],
            [9],
        ];
        byte[] file = Write(Still(Tiled(tiles, 2, new SizeI(64, 64), new SizeI(128, 128))));

        HeifMeta meta = Meta(file);
        Assert.Equal(tiles, meta.Items.Skip(1).Select(meta.ReadItemData));
        Assert.Equal(meta.Find(2)!.Extents, meta.Find(4)!.Extents);
        // The grid's eight bytes and three distinct tiles, behind mdat's header, end the file.
        Assert.Equal(15, file.Length - meta.Items.Min(i => i.Extents[0].Offset));
        Assert.Equal(23u, BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(file.Length - 23)));
    }

    [Theory]
    [InlineData(3, 2, 64, 64, 128, 128)] // the rows are not whole
    [InlineData(2, 0, 64, 64, 128, 64)]
    [InlineData(2, 3, 64, 64, 128, 64)]
    [InlineData(257, 257, 64, 64, 16448, 64)]
    [InlineData(257, 1, 64, 64, 64, 16448)]
    [InlineData(2, 2, 32, 64, 64, 64)] // a tile under 64 samples
    [InlineData(2, 2, 64, 64, 129, 64)] // the tiles do not cover the output
    [InlineData(2, 2, 64, 64, 64, 64)] // the second tile shows nothing
    [InlineData(2, 2, 64, 64, 128, 0)]
    [InlineData(1, 1, 64, 64, 65, 64)]
    [InlineData(1, 1, 64, 64, 64, 0)]
    [InlineData(0, 1, 64, 64, 64, 64)]
    public void A_grid_readers_refuse_is_not_written(int tiles, int columns, int tileW, int tileH, int width, int height)
    {
        using var output = new MemoryStream();
        HeifCodedImage image = Tiled(
            [.. Enumerable.Repeat(new byte[] { 1 }, tiles)],
            columns,
            new SizeI(tileW, tileH),
            new SizeI(width, height)
        );

        Assert.Throws<ArgumentException>(() => HeifStillWriter.Write(output, Still(image)));
        Assert.Equal(0, output.Length);
    }

    // 256x255 tiles and their grid are 65,281 items; the same alpha takes the count past 16 bits.
    [Fact]
    public void More_items_than_16_bits_count_are_refused()
    {
        using var output = new MemoryStream();
        HeifCodedImage image = Tiled(
            [.. Enumerable.Repeat(new byte[] { 1 }, 256 * 255)],
            256,
            new SizeI(64, 64),
            new SizeI(256 * 64, 255 * 64)
        );

        Assert.Throws<ArgumentException>(() => HeifStillWriter.Write(output, Still(image) with { Alpha = image }));
        Assert.Equal(0, output.Length);
        HeifStillWriter.Write(output, Still(image));
        Assert.Equal(65281, Meta(output.ToArray()).Items.Count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void A_cancelled_call_writes_nothing(int tiles)
    {
        using var output = new MemoryStream();
        HeifCodedImage image = Tiled(
            [.. Enumerable.Repeat(new byte[] { 1 }, tiles)],
            tiles,
            new SizeI(64, 64),
            new SizeI(tiles * 64, 64)
        );

        Assert.Throws<OperationCanceledException>(() =>
            HeifStillWriter.Write(output, Still(image), new CancellationToken(canceled: true))
        );
        Assert.Equal(0, output.Length);
    }

    // The buffer that holds the whole file is a request like any other, so a bound on requests covers it.
    [Fact]
    public void The_buffer_of_the_file_is_requested_through_the_hook()
    {
        var size = new SizeI(64, 64);
        HeifStill still = Still(Tiled([new byte[100_000]], 1, size, size));
        using var output = new MemoryStream();
        var requests = new List<long>();
        AllocationHook.Requested = requests.Add;
        try
        {
            HeifStillWriter.Write(output, still);
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.Contains(requests, bytes => bytes >= output.Length);
    }

    [Fact]
    public void An_offset_past_32_bits_is_refused()
    {
        Assert.Equal(uint.MaxValue, HeifStillWriter.Advance(uint.MaxValue - 10L, 10));
        Assert.Throws<ArgumentException>(() => HeifStillWriter.Advance(uint.MaxValue - 10L, 11));
    }

    [Fact]
    public void The_major_brand_must_be_a_compatible_one()
    {
        HeifStill still = Still(HevcStills.Image(new SizeI(192, 128), 1, Slow)) with { Brands = ["heic", "mif1"] };
        Assert.Throws<ArgumentException>(() => HeifStillWriter.Write(Stream.Null, still));
    }

    // A sequence past 4 GiB writes its meta box a second time.
    [Fact]
    public void A_meta_box_written_twice_has_the_same_bytes()
    {
        HeifStill still = Still(HevcStills.Image(new SizeI(351, 127), 2, Slow, Fast)) with { Icc = Icc };
        List<HeifStillWriter.Entry> items = HeifStillWriter.Entries(still);
        var first = new HeifBoxWriter();
        var second = new HeifBoxWriter();
        HeifStillWriter.WriteMeta(first, items, still);
        HeifStillWriter.WriteMeta(second, items, still);
        Assert.Equal(first.ToArray(), second.ToArray());
    }

    internal static HeifStill Still(HeifCodedImage colour) =>
        new()
        {
            Brands = ["heic", "heic", "mif1", "miaf"],
            Colour = colour,
            AlphaUrn = HeifAuxiliaryItem.HevcAlphaUrn,
            Nclx = new HeifColourBox(1, 13, 6, true),
        };

    // The still libavif's files were made from, over their coded tiles.
    private static HeifStill Avif(HeifCodedImage colour, HeifCodedImage alpha) =>
        new()
        {
            Brands = ["avif", "avif", "mif1", "miaf", "MA1B"],
            Colour = colour,
            Alpha = alpha,
            AlphaUrn = HeifAuxiliaryItem.AlphaUrn,
            Nclx = new HeifColourBox(1, 13, 6, true),
            Icc = [.. Enumerable.Range(0, 24).Select(i => (byte)(i * 7))],
            Exif = Exif,
            Xmp = "<x/>"u8.ToArray(),
            Orientation = 5,
        };

    private static HeifCodedImage Avif(HeifMeta meta, uint[] items, SizeI tile, SizeI size, int channels)
    {
        byte[] configuration = meta.Find(items[0])!
            .Properties.Select(p => p.Property)
            .OfType<HeifOtherProperty>()
            .Single(p => p.Box.TypeName == "av1C")
            .Payload!;
        byte[][] tiles = [.. items.Select(id => meta.ReadItemData(meta.Find(id)!))];
        int columns = items.Length == 1 ? 1 : 2;
        return new HeifCodedImage("av01", "av1C", configuration, tiles, columns, tile, size, 8, channels);
    }

    private static HeifCodedImage Tiled(byte[][] tiles, int columns, SizeI tile, SizeI size) =>
        new("hvc1", "hvcC", [1], tiles, columns, tile, size, 8, 3);

    private static byte[] Write(HeifStill still)
    {
        using var output = new MemoryStream();
        HeifStillWriter.Write(output, still);
        return output.ToArray();
    }

    private static HeicCorpus.Opened Open(HeifStill still) => HeicCorpus.Open(Write(still));

    private static YuvPlanes Planes(HeicCorpus.Opened opened, HeifImageNode node) =>
        opened.Composer.ComposePlanes(node, null, CancellationToken.None).Planes;

    private static IsoBmffReader Boxes(byte[] file) =>
        IsoBmffReader.Open(ByteSource.FromMemory(file), new ContainerLimits(8, 1 << 17, 1 << 24, 1 << 26));

    // The payload of the box at a path of box types from the top level.
    private static byte[] Payload(byte[] file, string path)
    {
        IsoBmffReader reader = Boxes(file);
        string[] types = path.Split('/');
        IsoBox box = reader.TopLevel().Single(b => b.TypeName == types[0]);
        foreach (string type in types.Skip(1))
            box = reader.Children(box, box.TypeName == "meta" ? 4 : 0).Single(b => b.TypeName == type);
        return reader.ReadPayload(box);
    }

    private static HeifMeta Meta(byte[] file)
    {
        IsoBmffReader reader = Boxes(file);
        Assert.Equal(["ftyp", "meta", "mdat"], reader.TopLevel().Select(b => b.TypeName));
        Assert.Equal(file.Length, reader.TopLevel()[^1].Offset + reader.TopLevel()[^1].Size);
        return HeifMeta.Read(reader, reader.TopLevel()[1]);
    }

    // The item's property types in order, the essential ones marked.
    private static string[] Properties(HeifMeta meta, uint item) =>
        [.. meta.Find(item)!.Properties.Select(p => HeifImageReader.PropertyType(p.Property) + (p.Essential ? "*" : ""))];

    private static (uint From, string Type)[] References(HeifMeta meta) =>
        [.. meta.Items.SelectMany(i => i.References.Select(r => (i.Id, r.Type)))];

    // The items by their payload's place in mdat; items that share one are joined.
    private static string[] MediaOrder(HeifMeta meta) =>
        [
            .. meta
                .Items.GroupBy(i => Assert.Single(i.Extents).Offset)
                .OrderBy(g => g.Key)
                .Select(g => string.Join('+', g.Select(i => i.Id))),
        ];

    private static SizeI DecodedSize(byte[] file)
    {
        var sink = new MemoryPixelSink();
        ImageInfo info = new HeicCodec().Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, CancellationToken.None);
        Assert.Equal(new SizeI(info.Width, info.Height), sink.Size);
        return sink.Size;
    }

    // The planes hold the case's reconstruction with its top left at (left, top).
    private static void AssertTile(string id, YuvPlanes planes, int left, int top)
    {
        HeicEncodeCase row = HeicEncodeCorpus.Case(id);
        int chromaStride = (planes.Width + 1) / 2;
        (ushort[], int) luma = (planes.Y[(top * planes.Width + left)..], planes.Width);
        int chroma = top / 2 * chromaStride + left / 2;
        string hash = row.HasChroma
            ? HeicEncodeCorpus.Hash(row, luma, (planes.U![chroma..], chromaStride), (planes.V![chroma..], chromaStride))
            : HeicEncodeCorpus.Hash(row, luma);
        Assert.Equal(row.Reconstruction, hash);
    }
}
