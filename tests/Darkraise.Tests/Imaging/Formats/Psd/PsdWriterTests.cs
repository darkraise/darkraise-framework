using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Formats.Psd;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Psd;

public sealed class PsdWriterTests
{
    private static readonly SizeI Canvas = new(6, 4);

    private static byte[] Bgra(int w, int h, Func<int, int, (byte B, byte G, byte R, byte A)> pixel)
    {
        var bytes = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                var (b, g, r, a) = pixel(x, y);
                int o = ((y * w) + x) * 4;
                bytes[o] = b;
                bytes[o + 1] = g;
                bytes[o + 2] = r;
                bytes[o + 3] = a;
            }
        }
        return bytes;
    }

    private static PsdLayer Layer(string name, RectI r, Func<int, int, (byte B, byte G, byte R, byte A)> pixel) =>
        new(name, r, Bgra(r.Width, r.Height, pixel));

    // Top-most first. The two groups share the name "run" and are separated by a lone layer, as an
    // interleaved animation layer would produce.
    private static PsdDocument SampleDocument(out Dictionary<string, PsdLayer> layers)
    {
        var l1 = Layer(
            "a-1",
            new RectI(1, 1, 2, 2),
            (x, y) => ((byte)(10 + x), (byte)(20 + y), 30, x == 1 && y == 1 ? (byte)77 : (byte)200)
        );
        var l2 = Layer("a-2", new RectI(0, 0, 3, 1), (_, _) => (10, 20, 30, 255));
        var l3 = Layer(
            "b-1",
            new RectI(2, 2, 4, 2),
            (x, y) => ((byte)((x * 60) + y), (byte)(255 - (x * 50)), (byte)(y * 100), (byte)(255 - (x * 10)))
        );
        var l4 = Layer("c-3", new RectI(0, 0, 1, 1), (_, _) => (1, 2, 3, 255));
        layers = new[] { l1, l2, l3, l4 }.ToDictionary(l => l.Name);
        byte[] merged = Bgra(
            6,
            4,
            (x, y) => ((byte)(x * 40), (byte)(y * 60), (byte)(x * y * 9), x == 0 ? (byte)0 : (byte)(255 - (y * 20)))
        );
        return new PsdDocument(Canvas, [new PsdGroup("run", [l1, l2]), l3, new PsdGroup("run", [l4])], merged);
    }

    private static byte[] Write(PsdDocument doc)
    {
        using var ms = new MemoryStream();
        PsdWriter.Write(ms, doc);
        return ms.ToArray();
    }

    private static PsdDocument Doc(params PsdWriteNode[] nodes) => new(Canvas, nodes, new byte[Canvas.Width * Canvas.Height * 4]);

    private static uint U32(byte[] file, int at) => BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at));

    private static byte[] ReadLayer(byte[] file, PsdLayerRecord record)
    {
        int w = record.Bounds.Width,
            h = record.Bounds.Height;
        var planes = new Dictionary<short, byte[]>();
        long cursor = record.ChannelDataOffset;
        foreach (var channel in record.Channels)
        {
            var plane = new byte[w * h];
            PsdChannelData.Decode(file.AsSpan((int)cursor, (int)channel.Length), w, h, 8, plane);
            planes[channel.Id] = plane;
            cursor += channel.Length;
        }
        var bgra = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++)
        {
            bgra[i * 4] = planes[2][i];
            bgra[(i * 4) + 1] = planes[1][i];
            bgra[(i * 4) + 2] = planes[0][i];
            bgra[(i * 4) + 3] = planes[-1][i];
        }
        return bgra;
    }

    private static byte[] ReadMerged(byte[] file, SizeI size)
    {
        int pos = 26; // signature, version, reserved, channels, height, width, depth, mode
        pos += 4 + (int)U32(file, pos); // colour mode data
        pos += 4 + (int)U32(file, pos); // image resources
        pos += 4 + (int)U32(file, pos); // layer and mask information
        Assert.Equal(1, BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(pos))); // PackBits
        pos += 2;
        int w = size.Width,
            h = size.Height;
        int table = pos;
        pos += 4 * h * 2;
        var planes = new byte[4][];
        for (int c = 0; c < 4; c++)
        {
            planes[c] = new byte[w * h];
            for (int y = 0; y < h; y++)
            {
                int count = BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(table + (((c * h) + y) * 2)));
                PsdRle.DecodeScanline(file.AsSpan(pos, count), planes[c].AsSpan(y * w, w));
                pos += count;
            }
        }
        Assert.Equal(file.Length, pos); // nothing trails the image data
        var bgra = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++)
        {
            bgra[i * 4] = planes[2][i];
            bgra[(i * 4) + 1] = planes[1][i];
            bgra[(i * 4) + 2] = planes[0][i];
            bgra[(i * 4) + 3] = planes[3][i];
        }
        return bgra;
    }

    [Fact]
    public void TheHeaderAndRecordOrder_ReadBackAsGroupsOfRuns()
    {
        byte[] file = Write(SampleDocument(out _));

        var psd = PsdReader.ReadStructure(file);

        Assert.Equal(Canvas, psd.Size);
        Assert.Equal(4, psd.Channels);
        Assert.Equal(8, psd.Depth);
        Assert.Equal(PsdColorMode.Rgb, psd.ColorMode);
        Assert.True(psd.FirstAlphaIsTransparency);
        // File order is bottom-to-top: the last node first, a group's divider before its children and its folder after.
        Assert.Equal(
            new (string, PsdSectionKind)[]
            {
                ("</Layer group>", PsdSectionKind.Divider),
                ("c-3", PsdSectionKind.Layer),
                ("run", PsdSectionKind.OpenFolder),
                ("b-1", PsdSectionKind.Layer),
                ("</Layer group>", PsdSectionKind.Divider),
                ("a-2", PsdSectionKind.Layer),
                ("a-1", PsdSectionKind.Layer),
                ("run", PsdSectionKind.OpenFolder),
            },
            psd.Layers.Select(l => (l.Name, l.Section)).ToArray()
        );
    }

    [Fact]
    public void TheLayerTree_HasTwoGroupsOfOneName_KeepingDrawOrder()
    {
        var psd = PsdReader.ReadStructure(Write(SampleDocument(out _)));

        var tree = PsdLayerTree.Build(psd.Layers);

        Assert.Equal(new[] { "run", "b-1", "run" }, tree.Select(n => n.Record.Name).ToArray());
        Assert.Equal(new[] { true, false, true }, tree.Select(n => n.IsGroup).ToArray());
        Assert.Equal(new[] { "c-3" }, tree[0].Children.Select(n => n.Record.Name).ToArray());
        Assert.Equal(new[] { "a-2", "a-1" }, tree[2].Children.Select(n => n.Record.Name).ToArray());
    }

    [Fact]
    public void EveryLayer_ReadsBackWithItsRectangleAndStraightAlphaPixels()
    {
        byte[] file = Write(SampleDocument(out var layers));
        var psd = PsdReader.ReadStructure(file);

        foreach (var record in psd.Layers.Where(l => l.Section == PsdSectionKind.Layer))
        {
            var source = layers[record.Name];
            Assert.Equal(source.Bounds, record.Bounds);
            Assert.Equal(source.BgraStraight, ReadLayer(file, record));
        }
    }

    [Fact]
    public void TheMergedImage_ReadsBackWithItsAlpha()
    {
        var doc = SampleDocument(out _);

        byte[] file = Write(doc);

        Assert.Equal(doc.MergedBgraStraight, ReadMerged(file, Canvas));
    }

    [Fact]
    public void ANameBeyondLatin1_KeepsItsFullFormInAUnicodeBlock()
    {
        const string name = "épée-木";
        var doc = new PsdDocument(new SizeI(2, 2), [new PsdLayer(name, new RectI(0, 0, 1, 1), [1, 2, 3, 255])], new byte[16]);

        byte[] file = Write(doc);

        Assert.Equal("épée-?", PsdReader.ReadStructure(file).Layers[0].Name);
        Assert.True(file.AsSpan().IndexOf("luni"u8) >= 0);
        Assert.True(file.AsSpan().IndexOf(Encoding.BigEndianUnicode.GetBytes(name)) >= 0);
    }

    [Fact]
    public void ALayerWithAPixelBufferOfTheWrongLength_IsRefused() =>
        Assert.Throws<ArgumentException>(() => Write(Doc(new PsdLayer("x", new RectI(0, 0, 2, 2), new byte[15]))));

    [Fact]
    public void ALayerWithNoArea_IsRefused() =>
        Assert.Throws<ArgumentException>(() => Write(Doc(new PsdLayer("x", new RectI(0, 0, 0, 2), []))));

    [Fact]
    public void AMergedImageOfTheWrongLength_IsRefused() =>
        Assert.Throws<ArgumentException>(() =>
            Write(new PsdDocument(Canvas, [new PsdLayer("x", new RectI(0, 0, 1, 1), new byte[4])], new byte[10]))
        );

    [Fact]
    public void ADocumentWithNoNode_IsRefused() => Assert.Throws<ArgumentException>(() => Write(Doc()));

    [Fact]
    public void ACanvasBeyond30000Pixels_IsRefused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Write(
                new PsdDocument(
                    new SizeI(30_001, 1),
                    [new PsdLayer("x", new RectI(0, 0, 1, 1), new byte[4])],
                    new byte[30_001 * 4]
                )
            )
        );

    [Fact]
    public void MoreRecordsThanAPsdCanCount_AreRefused()
    {
        PsdWriteNode[] nodes = Enumerable
            .Range(0, 32_768)
            .Select(i => (PsdWriteNode)new PsdLayer($"l{i}", new RectI(0, 0, 1, 1), new byte[4]))
            .ToArray();

        Assert.Throws<ArgumentException>(() => Write(Doc(nodes)));
    }
}
