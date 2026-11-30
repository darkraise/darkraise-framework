using System.Buffers.Binary;
using System.Text;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>The seed files of the container fuzz targets, built in code so a campaign needs no LFS fetch.</summary>
public static class ContainerSeeds
{
    public static IReadOnlyList<(string Name, byte[] Bytes)> For(string targetId)
    {
        ArgumentNullException.ThrowIfNull(targetId);
        return targetId switch
        {
            "tiff-ifd" =>
            [
                ("classic-le", Classic(littleEndian: true)),
                ("classic-be", Classic(littleEndian: false)),
                ("bigtiff", BigTiff()),
                ("dcp", Dcp()),
            ],
            "riff" => [("lossy", Lossy()), ("lossless", Lossless()), ("extended", Extended()), ("animated", Animated())],
            "isobmff" => [("heif-grid", HeifGrid()), ("heif-simple", HeifSimple()), ("track", TwoSampleTrack())],
            _ => throw new ArgumentException($"There are no container seeds for target '{targetId}'.", nameof(targetId)),
        };
    }

    /// <summary>Writes every target's seeds into its store's corpus, one file per seed name. No test runs it.</summary>
    public static void RegenerateManual()
    {
        foreach (string id in new[] { "tiff-ifd", "riff", "isobmff" })
        {
            string corpus = VerificationAssets.Path($"fuzz/{id}/corpus");
            Directory.CreateDirectory(corpus);
            foreach ((string name, byte[] bytes) in For(id))
                File.WriteAllBytes(Path.Combine(corpus, name), bytes);
        }
    }

    // IFD0 with integer, ASCII, rational and pinned maker-note values, EXIF and GPS sub-IFDs and a second IFD.
    private static byte[] Classic(bool littleEndian)
    {
        var writer = new TiffIfdWriter(littleEndian);
        TiffIfdBuilder ifd0 = writer.AddIfd();
        ifd0.Add(0x0100, 4, [640]);
        ifd0.Add(0x0101, 3, [480]);
        ifd0.Add(0x0102, 3, [8, 8, 8]);
        ifd0.AddAscii(0x010F, "Darkraise");
        ifd0.AddRationals(0x011A, 5, [(72, 1)]);
        ifd0.AddBytes(0x927C, 7, [.. Enumerable.Range(0, 40).Select(i => (byte)(i * 3))]);
        ifd0.Pin(0x927C, 400);
        TiffIfdBuilder exif = ifd0.AddSubIfd(34665);
        exif.AddBytes(0x9000, 7, "0232"u8);
        exif.AddRationals(0x9204, 10, [(-1, 3)]);
        TiffIfdBuilder gps = ifd0.AddSubIfd(34853);
        gps.Add(0x0000, 1, [2, 3, 0, 0]);
        TiffIfdBuilder ifd1 = writer.AddIfd();
        ifd1.Add(0x0103, 3, [6]);
        return Write(writer);
    }

    // A DCP profile's shape: a classic little-endian IFD whose header magic is 0x4352 ("IIRC").
    private static byte[] Dcp()
    {
        var writer = new TiffIfdWriter(littleEndian: true);
        TiffIfdBuilder ifd0 = writer.AddIfd();
        ifd0.AddAscii(50708, "Darkraise Camera");
        ifd0.AddRationals(50721, 10, [(1, 1), (0, 1), (0, 1), (0, 1), (1, 1), (0, 1), (0, 1), (0, 1), (1, 1)]);
        ifd0.Add(50778, 3, [21]);
        byte[] file = Write(writer);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(2), 0x4352);
        return file;
    }

    // The writer writes classic TIFF only, so the BigTIFF header case is built by hand: one IFD of one SHORT.
    private static byte[] BigTiff()
    {
        var file = new byte[16 + 8 + 20 + 8];
        "II"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(2), 43);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(8), 16);
        BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(16), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(24), 0x0100);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(26), 3);
        BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(28), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(36), 640);
        return file;
    }

    private static byte[] Lossy() => Riff(Chunk("VP8 ", Filler(23, 0x9D)));

    private static byte[] Lossless() => Riff(Chunk("VP8L", Filler(14, 0x2F)));

    // VP8X with its ICC, EXIF and XMP flags set, then the chunks those flags name around an alpha-carrying frame.
    private static byte[] Extended() =>
        Riff(
            Chunk("VP8X", [0x2C, 0, 0, 0, 63, 0, 0, 31, 0, 0]),
            Chunk("ICCP", Filler(9, 0x11)),
            Chunk("ALPH", Filler(5, 0x01)),
            Chunk("VP8 ", Filler(23, 0x9D)),
            Chunk("EXIF", Filler(12, 0x45)),
            Chunk("XMP ", Encoding.ASCII.GetBytes("<x:xmpmeta/>"))
        );

    // VP8X with its animation and alpha flags, ANIM, and two ANMF frames: a lossy one with alpha and a lossless one.
    private static byte[] Animated() =>
        Riff(
            Chunk("VP8X", [0x12, 0, 0, 0, 63, 0, 0, 31, 0, 0]),
            Chunk("ANIM", [0xFF, 0xFF, 0xFF, 0xFF, 0, 0]),
            Chunk("ANMF", [.. Frame(0, 0), .. Chunk("ALPH", Filler(3, 0x01)), .. Chunk("VP8 ", Filler(23, 0x9D))]),
            Chunk("ANMF", [.. Frame(8, 4), .. Chunk("VP8L", Filler(14, 0x2F))])
        );

    // An ANMF frame header: X and Y offsets (in pairs of pixels), width and height less one, 100 ms, blend and dispose.
    private static byte[] Frame(int x, int y) => [.. U24(x), .. U24(y), .. U24(31), .. U24(15), .. U24(100), 0x02];

    // A grid of two hidden tiles as the primary item, its grid record in idat, a thumbnail and an alpha plane; the
    // coded payloads are filler bytes in mdat.
    private static byte[] HeifGrid()
    {
        byte[] ftyp = Box("ftyp", Ascii("heic"), U32(0), Ascii("mif1"), Ascii("heic"));
        int mdatData = ftyp.Length + 8;
        byte[] mdat = Box("mdat", Filler(48, 0x40));
        byte[] Infe(int id, string type, string name, bool hidden = false) =>
            FullBox("infe", 2, hidden ? 1u : 0u, U16(id), U16(0), Ascii(type), Str(name));
        byte[] Location(int id, int method, long offset, long length) =>
            [.. U16(id), .. U16(method), .. U16(0), .. U16(1), .. U32(offset), .. U32(length)];
        byte[] meta = FullBox(
            "meta",
            0,
            0,
            FullBox("hdlr", 0, 0, U32(0), Ascii("pict"), U32(0), U32(0), U32(0), Str("")),
            FullBox("pitm", 0, 0, U16(1)),
            FullBox(
                "iinf",
                0,
                0,
                U16(5),
                Infe(1, "grid", "Grid"),
                Infe(2, "hvc1", "Tile", hidden: true),
                Infe(3, "hvc1", "Tile", hidden: true),
                Infe(4, "hvc1", "Thumbnail"),
                Infe(5, "hvc1", "Alpha", hidden: true)
            ),
            FullBox(
                "iloc",
                1,
                0,
                [0x44, 0x00],
                U16(5),
                Location(1, 1, 0, 8),
                Location(2, 0, mdatData, 16),
                Location(3, 0, mdatData + 16, 16),
                Location(4, 0, mdatData + 32, 8),
                Location(5, 0, mdatData + 40, 8)
            ),
            FullBox(
                "iref",
                0,
                0,
                Box("dimg", U16(1), U16(2), U16(2), U16(3)),
                Box("thmb", U16(4), U16(1), U16(1)),
                Box("auxl", U16(5), U16(1), U16(1))
            ),
            Box(
                "iprp",
                Box(
                    "ipco",
                    FullBox("ispe", 0, 0, U32(128), U32(64)),
                    FullBox("ispe", 0, 0, U32(64), U32(64)),
                    Box("hvcC", Filler(23, 0x01)),
                    Box("colr", Ascii("nclx"), U16(1), U16(13), U16(6), [0x80]),
                    FullBox("auxC", 0, 0, Str("urn:mpeg:hevc:2015:auxid:1")),
                    FullBox("pixi", 0, 0, [1, 8]),
                    FullBox("ispe", 0, 0, U32(32), U32(16)),
                    Box("irot", [0])
                ),
                Ipma((1, [1, 4, 8]), (2, [0x83, 2]), (3, [0x83, 2]), (4, [0x83, 7]), (5, [0x83, 2, 0x85, 6]))
            ),
            Box("idat", [0, 0, 0, 1, .. U16(128), .. U16(64)])
        );
        return [.. ftyp, .. mdat, .. meta];
    }

    // One primary image with an iloc v0 extent, a pitm v1 and an infe v3 entry under a 32-bit-entry iinf.
    private static byte[] HeifSimple()
    {
        byte[] ftyp = Box("ftyp", Ascii("mif1"), U32(0), Ascii("mif1"));
        byte[] mdat = Box("mdat", Filler(20, 0x40));
        byte[] meta = FullBox(
            "meta",
            0,
            0,
            FullBox("hdlr", 0, 0, U32(0), Ascii("pict"), U32(0), U32(0), U32(0), Str("")),
            FullBox("pitm", 1, 0, U32(1)),
            FullBox("iinf", 1, 0, U32(1), FullBox("infe", 3, 0, U32(1), U16(0), Ascii("av01"), Str("Image"))),
            FullBox("iloc", 0, 0, [0x44, 0x00], U16(1), U16(1), U16(0), U16(1), U32(ftyp.Length + 8), U32(20)),
            Box("iprp", Box("ipco", FullBox("ispe", 0, 0, U32(16), U32(16)), Box("av1C", [0x81, 0, 0, 0])), Ipma((1, [1, 0x82])))
        );
        return [.. ftyp, .. mdat, .. meta];
    }

    // A video track of two samples (5 and 7 bytes) in one chunk, the first a sync sample, both stored in mdat.
    private static byte[] TwoSampleTrack()
    {
        byte[] ftyp = Box("ftyp", Ascii("isom"), U32(0), Ascii("isom"));
        byte[] mdat = Box("mdat", Filler(12, 0x65));
        byte[] stbl = Box(
            "stbl",
            FullBox("stsd", 0, 0, U32(1), Box("avc1", new byte[10])),
            FullBox("stts", 0, 0, U32(1), U32(2), U32(512)),
            FullBox("stsc", 0, 0, U32(1), U32(1), U32(2), U32(1)),
            FullBox("stsz", 0, 0, U32(0), U32(2), U32(5), U32(7)),
            FullBox("stco", 0, 0, U32(1), U32(ftyp.Length + 8)),
            FullBox("stss", 0, 0, U32(1), U32(1))
        );
        byte[] trak = Box(
            "trak",
            FullBox("tkhd", 0, 3, U32(0), U32(0), U32(1), U32(0), U32(1024)),
            Box(
                "mdia",
                FullBox("mdhd", 0, 0, U32(0), U32(0), U32(12_800), U32(1024), U32(0)),
                FullBox("hdlr", 0, 0, U32(0), Ascii("vide"), U32(0), U32(0), U32(0), Str("Video")),
                Box("minf", stbl)
            )
        );
        return [.. ftyp, .. mdat, .. Box("moov", trak)];
    }

    private static byte[] Riff(params byte[][] chunks)
    {
        byte[] body = [.. Ascii("WEBP"), .. chunks.SelectMany(c => c)];
        byte[] file = [.. Ascii("RIFF"), 0, 0, 0, 0, .. body];
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), (uint)body.Length);
        return file;
    }

    // A chunk with its pad byte when the data length is odd.
    private static byte[] Chunk(string fourCc, byte[] data)
    {
        var chunk = new byte[8 + data.Length + (data.Length & 1)];
        Encoding.ASCII.GetBytes(fourCc).CopyTo(chunk, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(chunk.AsSpan(4), (uint)data.Length);
        data.CopyTo(chunk, 8);
        return chunk;
    }

    // ipma version 0 with one-byte associations: the property index, with 0x80 set when it is essential.
    private static byte[] Ipma(params (int Item, byte[] Associations)[] entries) =>
        FullBox(
            "ipma",
            0,
            0,
            [
                .. U32(entries.Length),
                .. entries.SelectMany(e => (byte[])[.. U16(e.Item), (byte)e.Associations.Length, .. e.Associations]),
            ]
        );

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

    private static byte[] U16(int value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)value);
        return bytes;
    }

    private static byte[] U24(int value) => [(byte)value, (byte)(value >> 8), (byte)(value >> 16)];

    private static byte[] U32(long value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)value);
        return bytes;
    }

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    private static byte[] Str(string text) => [.. Encoding.UTF8.GetBytes(text), 0];

    private static byte[] Filler(int count, byte first) => [.. Enumerable.Range(0, count).Select(i => (byte)(first + i))];

    private static byte[] Write(TiffIfdWriter writer)
    {
        TiffLayout layout = writer.Layout(8);
        var bytes = new byte[layout.TotalSize];
        writer.WriteTo(bytes, withHeader: true);
        return bytes;
    }
}
