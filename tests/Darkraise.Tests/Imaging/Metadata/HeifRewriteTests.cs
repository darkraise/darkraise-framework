using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Metadata;
using Darkraise.IO;
using Darkraise.IO.Containers;
using Xunit;
using static Darkraise.Imaging.Tests.Metadata.MetadataWriterTests;

namespace Darkraise.Imaging.Tests.Metadata;

// The HEIF and AVIF rewrite (spec §4): meta rebuilt, new item data in an mdat at the end, offsets past the old meta and
// stco/co64 entries shifted, old extents of replaced or removed items zeroed (A4, A13, A32).
public sealed class HeifRewriteTests
{
    private const string Dc = "http://purl.org/dc/elements/1.1/";
    private const string IccProperty = "colr-icc";

    private static readonly byte[] Latitude =
    [
        0x00,
        0x00,
        0x00,
        0x2F,
        0x00,
        0x00,
        0x00,
        0x01,
        0x00,
        0x00,
        0x00,
        0x11,
        0x00,
        0x00,
        0x00,
        0x01,
        0x00,
        0x0B,
        0x9A,
        0x5D,
        0x00,
        0x00,
        0x27,
        0x10,
    ];

    public static TheoryData<string> Rows => new() { "heic-full", "avif-full", "avif-sequence", "heif-zero-length-extent" };

    public static TheoryData<string> RefusedRows =>
        new() { "moof", "saio", "trak-iloc", "stco-past-4gib", "stco-into-meta", "co64-into-meta" };

    [Theory]
    [MemberData(nameof(Rows))]
    public void Image_items_unchanged(string row)
    {
        byte[] source = Source(row);
        byte[] profile = OtherProfile();
        var edit = new MetadataEdit()
            .SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Artist, 2, 7, "Artist\0"u8.ToArray())
            .SetXmpProperty(Dc, "description", XmpProperty.LangAlt("A description"))
            .SetIccProfile(profile);

        byte[] output = Rewrite(source, edit);

        var before = Parse(source);
        var after = Parse(output);
        Assert.Contains(before.Items, i => IsImage(i.Value.Type));
        foreach (var (id, item) in before.Items.Where(i => IsImage(i.Value.Type)))
        {
            Assert.Equal(item.Data, after.Items[id].Data);
        }

        AssertExplicit(after);
        Assert.Equal("mdat", after.TopLevel[^1]);
        Assert.Equal(before.PrimaryProperties.Where(p => p != IccProperty), after.PrimaryProperties.Where(p => p != IccProperty));
        Assert.Single(after.PrimaryProperties, IccProperty);
        AssertChunkOffsets(source, output);

        MetadataSet set = Read(output);
        Assert.True(set.Exif!.Ifd0.Find(ExifTags.Artist)!.TryGetAscii(out string artist));
        Assert.Equal("Artist", artist);
        Assert.Equal("A description", Assert.Single(set.Xmp!.Get(Dc, "description")!.Items).Value);
        Assert.Equal(profile, set.Icc!.Bytes.ToArray());

        // An XMP-only edit keeps every other item's bytes, a zero-length extent made explicit.
        byte[] xmpOnly = Rewrite(
            source,
            new MetadataEdit().SetXmpProperty(Dc, "description", XmpProperty.LangAlt("Another description"))
        );
        var kept = Parse(xmpOnly);
        foreach (var (id, item) in before.Items.Where(i => i.Value.Type != "mime"))
        {
            Assert.Equal(item.Data, kept.Items[id].Data);
        }

        AssertExplicit(kept);
        Assert.Equal(before.PrimaryProperties, kept.PrimaryProperties);
        AssertChunkOffsets(source, xmpOnly);
    }

    [Fact]
    public void Old_extents_zeroed()
    {
        byte[] source = Rewrite(
            CaseBytes("heic-full"),
            new MetadataEdit()
                .SetExifEntry(ExifIfdKind.Gps, ExifTags.GpsLatitudeRef, 2, 2, "N\0"u8.ToArray())
                .SetExifEntry(ExifIfdKind.Gps, ExifTags.GpsLatitude, 5, 3, Latitude)
        );
        Assert.NotNull(Read(source).Exif!.Gps);
        var before = Parse(source);
        var exif = before.Extents.Single(e => before.Items[e.Id].Type == "Exif");
        var xmp = before.Extents.Single(e => before.Items[e.Id].Type == "mime");
        byte[] packet = before.Items[xmp.Id].Data;
        Assert.True(source.AsSpan().IndexOf(Latitude) >= 0);

        byte[] output = Rewrite(
            source,
            new MetadataEdit().RemoveExifEntry(ExifIfdKind.Ifd0, ExifTags.GpsIfd).Remove(MetadataKinds.Xmp)
        );

        var after = Parse(output);
        long delta = after.MetaSize - before.MetaSize;
        Assert.True(output.AsSpan().IndexOf(Latitude) < 0, "The removed GPS latitude is still in the output.");
        Assert.True(output.AsSpan().IndexOf(packet) < 0, "The removed XMP packet is still in the output.");
        AssertZeros(output, exif.Start + delta, exif.Length);
        AssertZeros(output, xmp.Start + delta, xmp.Length);
        Assert.Equal(source.AsSpan(0, (int)before.MetaStart).ToArray(), output.AsSpan(0, (int)before.MetaStart).ToArray());
        for (long i = before.MetaStart + before.MetaSize; i < source.Length; i++)
        {
            bool removed = (i >= exif.Start && i < exif.Start + exif.Length) || (i >= xmp.Start && i < xmp.Start + xmp.Length);
            if (!removed && output[i + delta] != source[i])
            {
                Assert.Fail(
                    $"Source byte {i} changed from 0x{source[i]:X2} to 0x{output[i + delta]:X2} outside the zeroed extents."
                );
            }
        }

        MetadataSet set = Read(output);
        Assert.Null(set.Xmp);
        Assert.Null(set.Exif!.Gps);
        Assert.DoesNotContain(after.Items.Values, i => i.Type == "mime");

        // An extent another item still references is not zeroed.
        byte[] shared = Synthetic(shareXmp: true);
        var sharedBefore = Parse(shared);
        byte[] sharedOutput = Rewrite(shared, new MetadataEdit().Remove(MetadataKinds.Xmp));
        var sharedAfter = Parse(sharedOutput);
        Assert.False(sharedAfter.Items.ContainsKey(3));
        Assert.Equal(sharedBefore.Items[4].Data, sharedAfter.Items[4].Data);
        Assert.Null(Read(sharedOutput).Xmp);
    }

    [Theory]
    [MemberData(nameof(RefusedRows))]
    public void Refusals(string row)
    {
        byte[] trailing = row switch
        {
            "moof" => Box("moof", FullBox("mfhd", 0, 0, U32(1))),
            "saio" => SampleTable(FullBox("saio", 0, 0, U32(1), U32(100))),
            "trak-iloc" => Box("moov", Box("trak", FullBox("meta", 0, 0, FullBox("iloc", 0, 0, [0x44, 0x00], U16(0))))),
            "stco-into-meta" => SampleTable(FullBox("stco", 0, 0, U32(1), U32(MetaOffset() + 8))),
            "co64-into-meta" => SampleTable(FullBox("co64", 0, 0, U32(1), U64(MetaOffset() + 8))),
            _ => SampleTable(FullBox("stco", 0, 0, U32(1), U32(0xFFFF_FFF0))),
        };
        byte[] source = Synthetic(trailing: trailing);
        Assert.NotNull(Read(source).Exif);

        using IByteSource bytes = ByteSource.FromMemory(source);
        using var output = new MemoryStream();
        Assert.Throws<UnsupportedFormatException>(() =>
            MetadataWriter.Rewrite(
                bytes,
                output,
                new MetadataEdit().SetIccProfile(OtherProfile()),
                cancellationToken: TestContext.Current.CancellationToken
            )
        );
        Assert.Equal(0, output.Length);
    }

    // Items 3 and 5 describe picture 1, the primary, and items 4 and 6 picture 2; item 7 describes the primary again.
    [Fact]
    public void An_edit_of_the_primary_picture_keeps_the_metadata_of_the_other()
    {
        byte[] source = TwoPictures();
        var before = Parse(source);

        var after = Parse(Rewrite(source, new MetadataEdit().SetRating(3).SetGps(1, 2, null)));

        Assert.Equal([1u, 2u, 3u, 4u, 5u, 6u], after.Items.Keys.Order());
        Assert.Equal(before.Items[4].Data, after.Items[4].Data);
        Assert.Equal(before.Items[6].Data, after.Items[6].Data);
        Assert.NotEqual(before.Items[3].Data, after.Items[3].Data);
        Assert.NotEqual(before.Items[5].Data, after.Items[5].Data);
    }

    [Fact]
    public void Remove_gps_takes_the_position_from_every_picture()
    {
        byte[] source = TwoPictures();
        Assert.True(source.AsSpan().IndexOf(Latitude) > 0);

        byte[] output = Rewrite(source, new MetadataEdit().RemoveGps());

        var after = Parse(output);
        Assert.Equal(-1, output.AsSpan().IndexOf(Latitude));
        Assert.Equal(-1, output.AsSpan().IndexOf("GPSLatitude"u8));
        ImageMetadata other = new(Exif: after.Items[4].Data[4..], Xmp: after.Items[6].Data);
        MetadataSet set = MetadataReader.Parse(other);
        Assert.True(set.Exif!.Ifd0.Find(ExifTags.Artist)!.TryGetAscii(out string artist));
        Assert.Equal("Other", artist);
        Assert.Equal("image/heic", set.Xmp!.Get("http://purl.org/dc/elements/1.1/", "format")!.Value);
    }

    [Fact]
    public void A_removed_kind_goes_with_every_picture()
    {
        byte[] output = Rewrite(TwoPictures(), new MetadataEdit().Remove(MetadataKinds.Exif | MetadataKinds.Xmp));

        Assert.Equal([1u, 2u], Parse(output).Items.Keys.Order());
    }

    [Fact]
    public void Metadata_of_another_picture_that_cannot_be_read_refuses_the_removal_of_the_position()
    {
        byte[] source = TwoPictures();
        var item = Parse(source).Extents.Single(e => e.Id == 4);
        source.AsSpan((int)item.Start + 4, 2).Clear();

        Assert.Throws<MalformedFileException>(() => Rewrite(source, new MetadataEdit().RemoveGps()));
        Assert.NotEmpty(Rewrite(source, new MetadataEdit().SetRating(3)));
    }

    private static byte[] TwoPictures()
    {
        const string ExifSchema = "http://ns.adobe.com/exif/1.0/";
        ImageMetadata Blocks(string artist) =>
            MetadataWriter.Apply(
                new ImageMetadata(),
                new MetadataEdit()
                    .SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Artist, 2, (uint)artist.Length + 1, Ascii(artist + "\0"))
                    .SetExifEntry(ExifIfdKind.Gps, ExifTags.GpsLatitudeRef, 2, 2, "N\0"u8.ToArray())
                    .SetExifEntry(ExifIfdKind.Gps, ExifTags.GpsLatitude, 5, 3, Latitude)
                    .SetXmpProperty("http://purl.org/dc/elements/1.1/", "format", XmpProperty.Simple("image/heic"))
                    .SetXmpProperty(ExifSchema, "GPSLatitude", XmpProperty.Simple("47,2.9789N")),
                "heif"
            );
        ImageMetadata first = Blocks("First"),
            other = Blocks("Other");
        byte[] image = [.. Enumerable.Repeat((byte)0x40, 64)];
        byte[][] items =
        [
            image,
            image,
            [.. U32(0), .. first.Exif!],
            [.. U32(0), .. other.Exif!],
            first.Xmp!,
            other.Xmp!,
            first.Xmp!,
        ];
        string[] types = ["hvc1", "hvc1", "Exif", "Exif", "mime", "mime", "mime"];
        byte[] ftyp = Box("ftyp", Ascii("heic"), U32(0), Ascii("mif1"), Ascii("heic"));

        byte[] Meta(long payload)
        {
            var locations = new List<byte>();
            var infos = new List<byte>();
            var references = new List<byte>();
            for (int i = 0; i < items.Length; i++)
            {
                ushort id = (ushort)(i + 1);
                locations.AddRange(Location(id, payload, items[i].Length));
                payload += items[i].Length;
                infos.AddRange(
                    Info(id, types[i], IsImage(types[i]) ? 0u : 1u, types[i] == "mime" ? "application/rdf+xml" : null)
                );
                if (!IsImage(types[i]))
                {
                    references.AddRange(Box("cdsc", U16(id), U16(1), U16((ushort)(id is 4 or 6 ? 2 : 1))));
                }
            }

            return FullBox(
                "meta",
                0,
                0,
                FullBox("hdlr", 0, 0, U32(0), Ascii("pict"), U32(0), U32(0), U32(0), [0]),
                FullBox("pitm", 0, 0, U16(1)),
                FullBox("iloc", 1, 0, [0x44, 0x00], U16((ushort)items.Length), [.. locations]),
                FullBox("iinf", 0, 0, U16((ushort)items.Length), [.. infos]),
                FullBox("iref", 0, 0, [.. references]),
                Box("iprp", Box("ipco", FullBox("ispe", 0, 0, U32(8), U32(8))), FullBox("ipma", 0, 0, U32(1), U16(1), [1, 0x81]))
            );
        }

        return [.. ftyp, .. Meta(ftyp.Length + Meta(0).Length + 8), .. Box("mdat", items)];
    }

    // An ipma index of 0 associates nothing: the new profile still goes in, and the empty association is dropped.
    [Fact]
    public void Icc_added_past_an_association_with_property_index_zero()
    {
        byte[] source = Synthetic(associations: [3, 0x00, 0x81, 0x02]);
        Assert.Null(Read(source).Icc);
        byte[] profile = OtherProfile();

        byte[] output = Rewrite(source, new MetadataEdit().SetIccProfile(profile));

        Assert.Equal(profile, Read(output).Icc!.Bytes.ToArray());
    }

    private static byte[] Source(string row) => row == "avif-sequence" ? WithMovie(CaseBytes("avif-full")) : CaseBytes(row);

    // The AVIF with a last moov box of size 0 whose stco and co64 point at the file's start and into the image item.
    private static byte[] WithMovie(byte[] avif)
    {
        var parsed = Parse(avif);
        long image = parsed.Extents.First(e => parsed.Items[e.Id].Type == "av01").Start;
        byte[] moov = SampleTable(
            FullBox("stco", 0, 0, U32(2), U32(0), U32((uint)image)),
            FullBox("co64", 0, 0, U32(1), U64((ulong)image + 1))
        );
        BinaryPrimitives.WriteUInt32BigEndian(moov, 0);
        return [.. avif, .. moov];
    }

    // The synthetic file's meta box follows its ftyp box.
    private static uint MetaOffset() => BinaryPrimitives.ReadUInt32BigEndian(Synthetic());

    private static byte[] SampleTable(params byte[][] boxes) =>
        Box("moov", Box("trak", Box("mdia", Box("minf", Box("stbl", boxes)))));

    // ftyp, meta (iloc v1 with 4-byte offsets and lengths, iinf, iref cdsc, iprp with ispe and nclx), an mdat holding
    // the image item, the Exif item and the XMP item, then the trailing boxes. With shareXmp, a text/plain item 4 is
    // stored in the XMP item's extent.
    private static byte[] Synthetic(bool shareXmp = false, byte[]? trailing = null, byte[]? associations = null)
    {
        byte[] image = [.. Enumerable.Repeat((byte)0x40, 64)];
        byte[] tiff =
        [
            .. "MM"u8,
            .. U16(42),
            .. U32(8),
            .. U16(1),
            .. U16(ExifTags.Artist),
            .. U16(2),
            .. U32(7),
            .. U32(26),
            .. U32(0),
            .. "Source\0"u8,
        ];
        byte[] exif = [.. U32(0), .. tiff];
        byte[] xmp = Encoding.UTF8.GetBytes(
            "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">"
                + "<rdf:Description rdf:about=\"\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:format>image/heic</dc:format>"
                + "</rdf:Description></rdf:RDF></x:xmpmeta>"
        );
        byte[] ftyp = Box("ftyp", Ascii("heic"), U32(0), Ascii("mif1"), Ascii("heic"));

        byte[] Meta(long payload)
        {
            long xmpAt = payload + image.Length + exif.Length;
            List<byte[]> locations =
            [
                Location(1, payload, image.Length),
                Location(2, payload + image.Length, exif.Length),
                Location(3, xmpAt, xmp.Length),
            ];
            List<byte[]> infos = [Info(1, "hvc1", 0), Info(2, "Exif", 1), Info(3, "mime", 1, "application/rdf+xml")];
            if (shareXmp)
            {
                locations.Add(Location(4, xmpAt, xmp.Length));
                infos.Add(Info(4, "mime", 1, "text/plain"));
            }

            return FullBox(
                "meta",
                0,
                0,
                FullBox("hdlr", 0, 0, U32(0), Ascii("pict"), U32(0), U32(0), U32(0), [0]),
                FullBox("pitm", 0, 0, U16(1)),
                FullBox(
                    "iloc",
                    1,
                    0,
                    [
                        [0x44, 0x00],
                        U16((ushort)locations.Count),
                        .. locations,
                    ]
                ),
                FullBox("iinf", 0, 0, [.. U16((ushort)infos.Count), .. infos.SelectMany(i => i)]),
                FullBox("iref", 0, 0, Box("cdsc", U16(2), U16(1), U16(1)), Box("cdsc", U16(3), U16(1), U16(1))),
                Box(
                    "iprp",
                    Box(
                        "ipco",
                        FullBox("ispe", 0, 0, U32(8), U32(8)),
                        Box("colr", Ascii("nclx"), U16(1), U16(13), U16(6), [0x80])
                    ),
                    FullBox("ipma", 0, 0, U32(1), U16(1), associations ?? [2, 0x81, 0x02])
                )
            );
        }

        long payloadAt = ftyp.Length + Meta(0).Length + 8;
        return [.. ftyp, .. Meta(payloadAt), .. Box("mdat", image, exif, xmp), .. trailing ?? []];
    }

    private static byte[] Location(ushort id, long offset, int length) =>
        [.. U16(id), .. U16(0), .. U16(0), .. U16(1), .. U32((uint)offset), .. U32((uint)length)];

    private static byte[] Info(ushort id, string type, uint flags, string? contentType = null) =>
        FullBox(
            "infe",
            2,
            flags,
            U16(id),
            U16(0),
            Ascii(type),
            [0],
            contentType is null ? [] : [.. Encoding.ASCII.GetBytes(contentType), 0]
        );

    private static bool IsImage(string type) => type is not ("Exif" or "mime");

    private static void AssertExplicit(Parsed parsed)
    {
        foreach (var extent in parsed.Extents)
        {
            Assert.True(extent.Stored > 0, $"Item {extent.Id}'s extent at {extent.Start} keeps a zero length.");
        }
    }

    // Every stco and co64 entry of the output points at the bytes its source entry pointed at.
    private static void AssertChunkOffsets(byte[] source, byte[] output)
    {
        var before = ChunkOffsets(source);
        var after = ChunkOffsets(output);
        Assert.Equal(before.Count, after.Count);
        for (int i = 0; i < before.Count; i++)
        {
            Assert.Equal(source.AsSpan((int)before[i], 16).ToArray(), output.AsSpan((int)after[i], 16).ToArray());
        }
    }

    private static List<long> ChunkOffsets(byte[] file)
    {
        var found = new List<long>();
        void Walk(long start, long end)
        {
            long at = start;
            while (at + 8 <= end)
            {
                long size = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan((int)at));
                size = size == 0 ? end - at : size;
                string type = Encoding.ASCII.GetString(file, (int)at + 4, 4);
                if (type is "moov" or "trak" or "mdia" or "minf" or "stbl")
                {
                    Walk(at + 8, at + size);
                }
                else if (type is "stco" or "co64")
                {
                    int width = type == "stco" ? 4 : 8;
                    uint count = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan((int)at + 12));
                    for (int i = 0; i < count; i++)
                    {
                        var entry = file.AsSpan((int)(at + 16 + (i * width)), width);
                        found.Add(
                            width == 4
                                ? BinaryPrimitives.ReadUInt32BigEndian(entry)
                                : (long)BinaryPrimitives.ReadUInt64BigEndian(entry)
                        );
                    }
                }

                at += size;
            }
        }

        Walk(0, file.Length);
        return found;
    }

    private sealed record Parsed(
        long MetaStart,
        long MetaSize,
        IReadOnlyList<string> TopLevel,
        Dictionary<uint, (string Type, byte[] Data)> Items,
        IReadOnlyList<(uint Id, long Start, long Length, long Stored)> Extents,
        IReadOnlyList<string> PrimaryProperties
    );

    // The file's items through the codec module's HEIF reader: data, construction-method-0 extents (absolute start,
    // effective length, stored length) and the primary item's properties in association order.
    private static Parsed Parse(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        var reader = IsoBmffReader.Open(
            source,
            new ContainerLimits(
                MaxNestingDepth: 8,
                MaxChainLength: 10_000,
                MaxValueBytes: 16 << 20,
                MaxTotalBytes: 64 << 20,
                MaxEntries: 100_000
            )
        );
        var top = reader.TopLevel();
        var meta = top.Single(b => b.TypeName == "meta");
        var model = HeifMeta.Read(reader, meta);
        var items = model.Items.ToDictionary(i => i.Id, i => (i.Type, model.ReadItemData(i)));
        var extents = new List<(uint, long, long, long)>();
        foreach (var item in model.Items.Where(i => i.ConstructionMethod == 0))
        {
            foreach (var extent in item.Extents)
            {
                long start = item.BaseOffset + extent.Offset;
                extents.Add((item.Id, start, extent.Length == 0 ? file.Length - start : extent.Length, extent.Length));
            }
        }

        var primary = model.Find(model.PrimaryItemId)!;
        List<string> properties =
        [
            .. primary.Properties.Select(a =>
                a.Property switch
                {
                    HeifColrIcc => IccProperty,
                    HeifOtherProperty other => Convert.ToHexString(file, (int)other.Box.Offset, (int)other.Box.Size),
                    HeifPixi pixi => $"pixi {Convert.ToHexString([.. pixi.BitsPerChannel])}",
                    _ => $"{a.Property} {a.Essential}",
                }
            ),
        ];
        return new Parsed(meta.Offset, meta.Size, [.. top.Select(b => b.TypeName)], items, extents, properties);
    }

    private static void AssertZeros(byte[] output, long start, long length)
    {
        int at = output.AsSpan((int)start, (int)length).IndexOfAnyExcept((byte)0);
        Assert.True(at < 0, $"Byte {start + at} of the old extent {start}..{start + length} is not zero.");
    }

    private static byte[] Rewrite(byte[] source, MetadataEdit edit)
    {
        using IByteSource bytes = ByteSource.FromMemory(source);
        using var output = new MemoryStream();
        MetadataWriter.Rewrite(bytes, output, edit, cancellationToken: TestContext.Current.CancellationToken);
        return output.ToArray();
    }

    private static MetadataSet Read(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return MetadataReader.Read(source, cancellationToken: TestContext.Current.CancellationToken);
    }

    // png-full's profile with its creation year changed: valid, and unlike the HEIF corpus's.
    private static byte[] OtherProfile()
    {
        byte[] profile = Read(CaseBytes("png-full")).Icc!.Bytes.ToArray();
        profile[25] ^= 0x01;
        return profile;
    }

    private static byte[] Box(string type, params byte[][] parts)
    {
        byte[] body = [.. parts.SelectMany(p => p)];
        return [.. U32((uint)(8 + body.Length)), .. Ascii(type), .. body];
    }

    private static byte[] FullBox(string type, byte version, uint flags, params byte[][] parts) =>
        Box(
            type,
            [
                [version, (byte)(flags >> 16), (byte)(flags >> 8), (byte)flags],
                .. parts,
            ]
        );

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    private static byte[] U16(ushort value)
    {
        byte[] bytes = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        return bytes;
    }

    private static byte[] U32(uint value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }

    private static byte[] U64(ulong value)
    {
        byte[] bytes = new byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(bytes, value);
        return bytes;
    }
}
