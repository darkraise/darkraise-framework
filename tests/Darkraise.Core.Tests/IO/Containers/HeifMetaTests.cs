using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Tests.IO.Containers;

public sealed class HeifMetaTests
{
    private static readonly ContainerLimits Limits = new(4, 8, 1 << 20, 1 << 20);

    private const string AuxType = "urn:mpeg:hevc:2015:auxid:1";

    [Theory]
    [InlineData(0, 2, 0, 0, 0, 0)]
    [InlineData(1, 3, 1, 1, 1, 1)]
    [InlineData(0, 3, 2, 1, 0, 1)]
    public void Reads_the_item_model(
        int pitmVersion,
        int infeVersion,
        int ilocVersion,
        int irefVersion,
        int ipmaVersion,
        int ipmaFlags
    )
    {
        (int offsetSize, int lengthSize, int baseSize, int indexSize) = ilocVersion switch
        {
            0 => (4, 4, 0, 0),
            1 => (8, 4, 4, 4),
            _ => (4, 8, 8, 8),
        };
        bool wideGrid = ilocVersion != 0;
        byte[] grid = wideGrid ? [0, 1, 1, 2, .. U32(70_000), .. U32(96)] : [0, 0, 1, 2, .. U16(192), .. U16(96)];
        byte[] payload = Bytes(64);
        grid.CopyTo(payload, 30);
        byte[] mdat = Box("mdat", payload);

        byte[] Infe(uint id, string type, string name, bool hidden = false, params byte[][] extra) =>
            FullBox("infe", infeVersion, hidden ? 1u : 0u, [Id(id, infeVersion == 3), U16(0), Ascii(type), Str(name), .. extra]);
        byte[] iinf = FullBox(
            "iinf",
            infeVersion - 2,
            0,
            infeVersion == 2 ? U16(5) : U32(5),
            Infe(1, "hvc1", "Image"),
            Infe(2, "grid", "Grid"),
            Infe(3, "Exif", "Exif", hidden: true),
            Infe(4, "mime", "XMP", false, Str("application/rdf+xml")),
            Infe(5, "uri ", "Uri", false, Str("urn:example:x"))
        );

        byte[] Location(uint id, int method, long baseOffset, params (ulong Index, long Offset, long Length)[] extents)
        {
            List<byte> entry = [.. Id(id, ilocVersion == 2)];
            if (ilocVersion >= 1)
                entry.AddRange(U16(method));
            entry.AddRange(U16(0));
            entry.AddRange(Sized(baseOffset, baseSize));
            entry.AddRange(U16(extents.Length));
            foreach ((ulong index, long offset, long length) in extents)
            {
                if (ilocVersion >= 1)
                    entry.AddRange(Sized((long)index, indexSize));
                entry.AddRange(Sized(offset, offsetSize));
                entry.AddRange(Sized(length, lengthSize));
            }
            return [.. entry];
        }
        byte[] iloc = FullBox(
            "iloc",
            ilocVersion,
            0,
            [(byte)((offsetSize << 4) | lengthSize), (byte)((baseSize << 4) | indexSize)],
            ilocVersion < 2 ? U16(3) : U32(3),
            ilocVersion == 0 ? Location(1, 0, 0, (0, 8, 10), (0, 28, 6)) : Location(1, 0, 8, (3, 0, 10), (4, 20, 6)),
            ilocVersion == 0 ? Location(2, 0, 0, (0, 38, grid.Length)) : Location(2, 1, 0, (0, 0, 0)),
            ilocVersion == 0 ? Location(3, 0, 0, (0, 58, 0)) : Location(3, 0, 8, (0, 50, 0))
        );

        bool wideRef = irefVersion == 1;
        byte[] iref = FullBox(
            "iref",
            irefVersion,
            0,
            Box("thmb", Id(1, wideRef), U16(1), Id(2, wideRef)),
            Box("dimg", Id(2, wideRef), U16(2), Id(1, wideRef), Id(1, wideRef)),
            Box("cdsc", Id(3, wideRef), U16(1), Id(1, wideRef)),
            Box("auxl", Id(5, wideRef), U16(1), Id(1, wideRef))
        );

        byte[] ipco = Box(
            "ipco",
            FullBox("ispe", 0, 0, U32(64), U32(48)),
            FullBox("pixi", 0, 0, [3, 8, 8, 8]),
            Box("colr", Ascii("nclx"), U16(1), U16(13), U16(6), [0x80]),
            Box("colr", Ascii("prof"), [1, 2, 3]),
            Box("colr", Ascii("rICC"), [4, 5]),
            Box("irot", [1]),
            Box("imir", [1]),
            Box("clap", U32(64), U32(1), U32(48), U32(1), U32(unchecked((uint)-2)), U32(1), U32(3), U32(2)),
            FullBox("auxC", 0, 0, Str(AuxType)),
            Box("av1C", [0x81, 0, 0, 0])
        );
        byte[] ipmaA = Ipma(
            ipmaVersion,
            ipmaFlags,
            (1, [(1, true), (2, false), (3, true), (6, false), (7, false), (8, false)]),
            (2, [(1, false), (0, false)])
        );
        byte[] ipmaB = Ipma(ipmaVersion, ipmaFlags ^ 1, (3, [(4, false)]), (4, [(5, false)]), (5, [(9, true), (10, true)]));
        byte[] iprp = Box("iprp", ipco, ipmaA, ipmaB);

        byte[] hdlr = FullBox("hdlr", 0, 0, U32(0), Ascii("pict"), U32(0), U32(0), U32(0), Str(""));
        byte[] pitm = FullBox("pitm", pitmVersion, 0, pitmVersion == 0 ? U16(1) : U32(1));
        byte[][] children =
            ilocVersion == 0 ? [hdlr, pitm, iinf, iloc, iref, iprp] : [hdlr, pitm, iinf, iloc, iref, iprp, Box("idat", grid)];
        byte[] file = [.. mdat, .. FullBox("meta", 0, 0, children)];

        IsoBmffReader reader = IsoBmffReader.Open(ByteSource.FromMemory(file), Limits);
        HeifMeta heif = HeifMeta.Read(reader, reader.TopLevel()[1]);

        Assert.Equal(1u, heif.PrimaryItemId);
        string imageExtents = ilocVersion == 0 ? "8+10#0,28+6#0|0|0" : "0+10#3,20+6#4|0|8";
        string gridExtents = ilocVersion == 0 ? $"38+{grid.Length}#0|0|0" : "0+0#0|1|0";
        string exifExtents = ilocVersion == 0 ? "58+0#0|0|0" : "50+0#0|0|8";
        Assert.Equal(
            new[]
            {
                $"1|hvc1|Image|||False|{imageExtents}|thmb>2|1!=ispe 64x48,2=pixi 8.8.8,3!=nclx 1/13/6/True,6=irot 90,7=imir 1,8=clap 64/1 48/1 -2/1 3/2",
                $"2|grid|Grid|||False|{gridExtents}|dimg>1/1|1=ispe 64x48",
                $"3|Exif|Exif|||True|{exifExtents}|cdsc>1|4=prof 010203",
                "4|mime|XMP|application/rdf+xml||False||0|0||5=rICC 0405",
                $"5|uri |Uri||urn:example:x|False||0|0|auxl>1|9!=auxC {AuxType}/,10!=other av1C 12 81000000",
            },
            heif.Items.Select(Describe)
        );
        Assert.Same(heif.Items[2], heif.Find(3));
        Assert.Null(heif.Find(99));

        byte[] image = [.. payload[..10], .. payload[20..26]];
        Assert.Equal(image, heif.ReadItemData(heif.Items[0]));
        Assert.Equal(grid, heif.ReadItemData(heif.Items[1]));
        Assert.Equal(file[58..], heif.ReadItemData(heif.Items[2]));
        var unlocated = Assert.Throws<MalformedFileException>(() => heif.ReadItemData(heif.Items[3]));
        Assert.Contains("item 4 has no entry in box 'iloc'", unlocated.Message, StringComparison.Ordinal);
        Assert.Equal(wideGrid ? new HeifGrid(2, 3, 70_000, 96) : new HeifGrid(2, 3, 192, 96), heif.ReadGrid(heif.Items[1]));
    }

    [Fact]
    public void Heif_failures()
    {
        byte[] oneItem = FullBox("iinf", 0, 0, U16(1), FullBox("infe", 2, 0, U16(1), U16(0), Ascii("hvc1"), Str("")));
        byte[] Iloc(int method, int dataReference, params (long Offset, long Length)[] extents)
        {
            List<byte> body = [0x44, 0x00, .. U16(1), .. U16(1), .. U16(method), .. U16(dataReference), .. U16(extents.Length)];
            foreach ((long offset, long length) in extents)
                body.AddRange([.. U32(offset), .. U32(length)]);
            return FullBox("iloc", 1, 0, [.. body]);
        }

        Assert.Throws<UnsupportedFormatException>(() => Read(Meta(oneItem, Iloc(2, 0))));
        Assert.Throws<UnsupportedFormatException>(() => Read(Meta(oneItem, Iloc(0, 1))));

        byte[] threeItems = FullBox(
            "iinf",
            0,
            0,
            U16(3),
            FullBox("infe", 2, 0, U16(1), U16(0), Ascii("hvc1"), Str("")),
            FullBox("infe", 2, 0, U16(2), U16(0), Ascii("hvc1"), Str("")),
            FullBox("infe", 2, 0, U16(3), U16(0), Ascii("hvc1"), Str(""))
        );
        var items = Assert.Throws<ImageLimitExceededException>(() => Read(Meta(threeItems), Limits with { MaxChainLength = 2 }));
        Assert.Contains("box 'iinf'", items.Message, StringComparison.Ordinal);
        Assert.Contains("over the MaxChainLength cap of 2", items.Message, StringComparison.Ordinal);

        byte[] alias = [.. Box("mdat", Bytes(32)), .. Meta(oneItem, Iloc(0, 0, (0, 0), (0, 0), (0, 0)))];
        HeifMeta aliased = Read(alias, Limits with { MaxTotalBytes = 2 * alias.Length });
        var total = Assert.Throws<ImageLimitExceededException>(() => aliased.ReadItemData(aliased.Items[0]));
        Assert.Contains("over the MaxTotalBytes cap", total.Message, StringComparison.Ordinal);

        byte[] past = [.. Box("mdat", Bytes(32)), .. Meta(oneItem, Iloc(0, 0, (1_000_000, 4)))];
        HeifMeta outside = Read(past);
        var extent = Assert.Throws<MalformedFileException>(() => outside.ReadItemData(outside.Items[0]));
        Assert.Contains("item 1 extent at 1000000 declares 4 bytes, 0 available", extent.Message, StringComparison.Ordinal);

        HeifMeta noIdat = Read(Meta(oneItem, Iloc(1, 0, (0, 4))));
        var missing = Assert.Throws<MalformedFileException>(() => noIdat.ReadItemData(noIdat.Items[0]));
        Assert.Contains("item 1 is stored in box 'idat', which its meta box lacks", missing.Message, StringComparison.Ordinal);

        byte[] twice = FullBox(
            "iinf",
            0,
            0,
            U16(2),
            FullBox("infe", 2, 0, U16(1), U16(0), Ascii("hvc1"), Str("")),
            FullBox("infe", 2, 0, U16(1), U16(0), Ascii("hvc1"), Str(""))
        );
        var listedTwice = Assert.Throws<MalformedFileException>(() => Read(Meta(twice)));
        Assert.Contains("lists item 1 twice", listedTwice.Message, StringComparison.Ordinal);

        byte[] locatedTwice = FullBox(
            "iloc",
            1,
            0,
            [0x44, 0x00, .. U16(2), .. U16(1), .. U16(0), .. U16(0), .. U16(0), .. U16(1), .. U16(0), .. U16(0), .. U16(0)]
        );
        var ilocTwice = Assert.Throws<MalformedFileException>(() => Read(Meta(oneItem, locatedTwice)));
        Assert.Contains("box 'iloc'", ilocTwice.Message, StringComparison.Ordinal);
        Assert.Contains("lists item 1 twice", ilocTwice.Message, StringComparison.Ordinal);

        byte[] badField = FullBox("iloc", 1, 0, [0x34, 0x00, .. U16(0)]);
        var field = Assert.Throws<MalformedFileException>(() => Read(Meta(oneItem, badField)));
        Assert.Contains("declares a 3-byte field; only 0, 4 and 8 bytes are allowed", field.Message, StringComparison.Ordinal);

        // No stored fields: 65,535 extents would cost nothing in the payload and 1.5 MiB in extents.
        byte[] fieldless = FullBox("iloc", 1, 0, [0x00, 0x00, .. U16(1), .. U16(1), .. U16(0), .. U16(0), .. U16(65_535)]);
        var amplified = Assert.Throws<MalformedFileException>(() => Read(Meta(oneItem, fieldless)));
        Assert.Contains("gives item 1 65535 extents with no stored fields", amplified.Message, StringComparison.Ordinal);
        byte[] oneFieldless = FullBox("iloc", 1, 0, [0x00, 0x00, .. U16(1), .. U16(1), .. U16(0), .. U16(0), .. U16(1)]);
        byte[] whole = [.. Box("mdat", Bytes(8)), .. Meta(oneItem, oneFieldless)];
        HeifMeta wholeFile = Read(whole);
        Assert.Equal(whole, wholeFile.ReadItemData(wholeFile.Items[0]));

        byte[] repeated = Meta(oneItem, Iloc(0, 0, (0, 4)), Iloc(0, 0, (4, 4)));
        var second = Assert.Throws<MalformedFileException>(() => Read(repeated));
        Assert.Contains("holds a second 'iloc' box", second.Message, StringComparison.Ordinal);

        byte[] hugeBase = FullBox(
            "iloc",
            1,
            0,
            [0x44, 0x80, .. U16(1), .. U16(1), .. U16(1), .. U16(0), .. Sized(long.MaxValue, 8), .. U16(1), .. U32(0), .. U32(1)]
        );
        HeifMeta based = Read(Meta(oneItem, hugeBase, Box("idat", Bytes(4))));
        var saturated = Assert.Throws<MalformedFileException>(() => based.ReadItemData(based.Items[0]));
        Assert.Contains(
            $"item 1 extent at {long.MaxValue} declares 1 bytes, 0 available",
            saturated.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Keeps_configuration_and_auxiliary_payloads_under_MaxItemBytes()
    {
        byte[] iinf = FullBox("iinf", 0, 0, U16(1), FullBox("infe", 2, 0, U16(1), U16(0), Ascii("av01"), Str("")));
        byte[] ipco = Box(
            "ipco",
            Box("av1C", [0x81, 0x20, 0x0C, 0x00]),
            Box("hvcC", Bytes(23)),
            FullBox("auxC", 0, 0, Str(AuxType), [7, 8, 9]),
            FullBox("auxC", 0, 0, Str("urn:x")),
            Box("abcd", Bytes(40)),
            Box("a1op", [2])
        );
        byte[] meta = Meta(
            iinf,
            Box("iprp", ipco, Ipma(0, 0, (1, [(1, true), (2, false), (3, false), (4, false), (5, false), (6, false)])))
        );

        IReadOnlyList<HeifPropertyAssociation> properties = Read(meta).Items[0].Properties;
        Assert.Equal(new byte[] { 0x81, 0x20, 0x0C, 0x00 }, ((HeifOtherProperty)properties[0].Property).Payload);
        Assert.Equal(Bytes(23), ((HeifOtherProperty)properties[1].Property).Payload);
        var auxiliary = (HeifAuxC)properties[2].Property;
        Assert.Equal(AuxType, auxiliary.AuxType);
        Assert.Equal(new byte[] { 7, 8, 9 }, auxiliary.Subtype);
        Assert.Empty(((HeifAuxC)properties[3].Property).Subtype);
        Assert.Null(((HeifOtherProperty)properties[4].Property).Payload);
        Assert.Equal(new byte[] { 2 }, ((HeifOtherProperty)properties[5].Property).Payload);

        // Only a kept payload is weighed: the 40-byte box no codec needs passes the cap of the largest kept one, 34 bytes.
        Assert.Equal(6, Read(meta, Limits with { MaxItemBytes = 34 }).Items[0].Properties.Count);
        var kept = Assert.Throws<ImageLimitExceededException>(() => Read(meta, Limits with { MaxItemBytes = 33 }));
        Assert.Contains("box 'auxC'", kept.Message, StringComparison.Ordinal);
        Assert.Contains("declares 34 payload bytes, over the MaxItemBytes cap of 33", kept.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Item_data_is_capped_per_item_and_per_reader()
    {
        byte[] iinf = FullBox("iinf", 0, 0, U16(1), FullBox("infe", 2, 0, U16(1), U16(0), Ascii("av01"), Str("")));
        byte[] file = [.. Box("mdat", Bytes(32)), .. Meta(iinf, IlocV1(1, (8, 10), (12, 10)))];

        var item = Assert.Throws<ImageLimitExceededException>(() =>
        {
            HeifMeta heif = Read(file, Limits with { MaxItemBytes = 19 });
            heif.ReadItemData(heif.Items[0]);
        });
        Assert.Contains("item 1 at 8 declares 20 bytes, over the MaxItemBytes cap of 19", item.Message, StringComparison.Ordinal);

        // Overlapping extents and a second read of the same item count each time.
        HeifMeta capped = Read(file, Limits with { MaxInputBytes = 50 });
        Assert.Equal([.. file[8..18], .. file[12..22]], capped.ReadItemData(capped.Items[0]));
        Assert.Equal(20, capped.ReadItemData(capped.Items[0]).Length);
        var total = Assert.Throws<ImageLimitExceededException>(() => capped.ReadItemData(capped.Items[0]));
        Assert.Contains(
            "declares 20 bytes with 40 item bytes already read, over the MaxInputBytes cap of 50",
            total.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void The_iloc_ipma_and_extent_loops_check_cancellation()
    {
        const int Count = 3 * ContainerCheckpoints.Stride;
        ContainerLimits limits = Limits with { MaxChainLength = Count, MaxValueBytes = 1 << 22, MaxTotalBytes = 1 << 24 };
        List<byte> locations = [];
        List<byte> associations = [];
        for (int i = 0; i < Count; i++)
        {
            locations.AddRange([.. U16(i + 1), .. U16(0), .. U16(0), .. U16(0)]);
            associations.AddRange([.. U16(i + 1), 0]);
        }

        byte[] iloc = Meta(FullBox("iloc", 1, 0, [0x00, 0x00], U16(Count), [.. locations]));
        byte[] ipma = Meta(Box("iprp", Box("ipco"), FullBox("ipma", 0, 0, U32(Count), [.. associations])));
        long[] strides = [0, ContainerCheckpoints.Stride, 2 * ContainerCheckpoints.Stride];
        foreach (
            (string id, byte[] file) in new[] { (ContainerCheckpoints.HeifIloc, iloc), (ContainerCheckpoints.HeifIpma, ipma) }
        )
        {
            Assert.Equal(strides, Firings(id, token => Read(file, limits, token)));
            Assert.Equal(strides[..2], FiringsUntilCancelled(id, token => Read(file, limits, token)));
        }

        byte[] iinf = FullBox("iinf", 0, 0, U16(1), FullBox("infe", 2, 0, U16(1), U16(0), Ascii("av01"), Str("")));
        byte[] items = [.. Box("mdat", Bytes(32)), .. Meta(iinf, IlocV1(1, (8, 4), (12, 4), (16, 4)))];
        void ReadItem(CancellationToken token)
        {
            HeifMeta heif = Read(items, limits, token);
            heif.ReadItemData(heif.Items[0]);
        }

        Assert.Equal([0L, 1L, 2L], Firings(ContainerCheckpoints.HeifItemExtent, ReadItem));
        Assert.Equal([0L, 1L], FiringsUntilCancelled(ContainerCheckpoints.HeifItemExtent, ReadItem));
    }

    internal static List<long> Firings(string id, Action<CancellationToken> read)
    {
        var seen = new List<long>();
        ContainerCheckpoints.Hook = (name, position) =>
        {
            if (name == id)
                seen.Add(position);
        };
        try
        {
            read(CancellationToken.None);
        }
        finally
        {
            ContainerCheckpoints.Hook = null;
        }

        return seen;
    }

    // The token is cancelled at the second firing of the loop, which must stop the read there.
    internal static List<long> FiringsUntilCancelled(string id, Action<CancellationToken> read)
    {
        var seen = new List<long>();
        using var source = new CancellationTokenSource();
        ContainerCheckpoints.Hook = (name, position) =>
        {
            if (name != id)
                return;
            seen.Add(position);
            if (seen.Count == 2)
                source.Cancel();
        };
        try
        {
            Assert.Throws<OperationCanceledException>(() => read(source.Token));
        }
        finally
        {
            ContainerCheckpoints.Hook = null;
        }

        return seen;
    }

    private static byte[] IlocV1(uint id, params (long Offset, long Length)[] extents)
    {
        List<byte> body = [0x44, 0x00, .. U16(1), .. U16((int)id), .. U16(0), .. U16(0), .. U16(extents.Length)];
        foreach ((long offset, long length) in extents)
            body.AddRange([.. U32(offset), .. U32(length)]);
        return FullBox("iloc", 1, 0, [.. body]);
    }

    private static HeifMeta Read(byte[] file, ContainerLimits limits, CancellationToken cancellationToken)
    {
        IsoBmffReader reader = IsoBmffReader.Open(ByteSource.FromMemory(file), limits, cancellationToken);
        return HeifMeta.Read(reader, reader.TopLevel()[^1]);
    }

    private static HeifMeta Read(byte[] file, ContainerLimits? limits = null)
    {
        IsoBmffReader reader = IsoBmffReader.Open(ByteSource.FromMemory(file), limits ?? Limits);
        return HeifMeta.Read(reader, reader.TopLevel()[^1]);
    }

    private static byte[] Meta(params byte[][] children) => FullBox("meta", 0, 0, children);

    private static string Describe(HeifItem i) =>
        $"{i.Id}|{i.Type}|{i.Name}|{i.ContentType}|{i.UriType}|{i.Hidden}|"
        + $"{string.Join(",", i.Extents.Select(e => $"{e.Offset}+{e.Length}#{e.Index}"))}|{i.ConstructionMethod}|{i.BaseOffset}|"
        + $"{string.Join(",", i.References.Select(r => $"{r.Type}>{string.Join("/", r.To)}"))}|"
        + string.Join(",", i.Properties.Select(p => $"{p.Index}{(p.Essential ? "!" : "")}={DescribeProperty(p.Property)}"));

    private static string DescribeProperty(HeifProperty property) =>
        property switch
        {
            HeifIspe s => $"ispe {s.Width}x{s.Height}",
            HeifPixi x => $"pixi {string.Join(".", x.BitsPerChannel)}",
            HeifColrNclx n => $"nclx {n.Primaries}/{n.Transfer}/{n.Matrix}/{n.FullRange}",
            HeifColrIcc c => $"{c.Type} {Convert.ToHexString(c.Profile)}",
            HeifIrot r => $"irot {r.Angle}",
            HeifImir m => $"imir {m.Axis}",
            HeifClap c =>
                $"clap {c.WidthN}/{c.WidthD} {c.HeightN}/{c.HeightD} {c.HorizOffN}/{c.HorizOffD} {c.VertOffN}/{c.VertOffD}",
            HeifAuxC a => $"auxC {a.AuxType}/{Convert.ToHexString(a.Subtype)}",
            HeifOtherProperty o =>
                $"other {o.Box.TypeName} {o.Box.Size}{(o.Payload is { } payload ? " " + Convert.ToHexString(payload) : "")}",
            _ => property.GetType().Name,
        };

    private static byte[] Ipma(int version, int flags, params (uint Id, (int Index, bool Essential)[] Associations)[] entries)
    {
        List<byte> body = [.. U32(entries.Length)];
        foreach ((uint id, (int Index, bool Essential)[] associations) in entries)
        {
            body.AddRange(Id(id, version != 0));
            body.Add((byte)associations.Length);
            foreach ((int index, bool essential) in associations)
            {
                if ((flags & 1) != 0)
                    body.AddRange(U16((essential ? 0x8000 : 0) | index));
                else
                    body.Add((byte)((essential ? 0x80 : 0) | index));
            }
        }
        return FullBox("ipma", version, (uint)flags, [.. body]);
    }

    private static byte[] Box(string type, params byte[][] parts)
    {
        byte[] payload = [.. parts.SelectMany(p => p)];
        var box = new byte[8 + payload.Length];
        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(box, 4);
        payload.CopyTo(box, 8);
        return box;
    }

    private static byte[] FullBox(string type, int version, uint flags, params byte[][] parts) =>
        Box(
            type,
            [
                [(byte)version, (byte)(flags >> 16), (byte)(flags >> 8), (byte)flags],
                .. parts,
            ]
        );

    private static byte[] Id(uint id, bool wide) => wide ? U32(id) : U16((int)id);

    private static byte[] U16(int value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)value);
        return bytes;
    }

    private static byte[] U32(long value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)value);
        return bytes;
    }

    private static byte[] Sized(long value, int size)
    {
        if (size == 0)
            return [];
        if (size == 4)
            return U32(value);
        var bytes = new byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(bytes, (ulong)value);
        return bytes;
    }

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    private static byte[] Str(string text) => [.. Encoding.UTF8.GetBytes(text), 0];

    private static byte[] Bytes(int count) => [.. Enumerable.Range(0, count).Select(i => (byte)(i + 1))];
}
