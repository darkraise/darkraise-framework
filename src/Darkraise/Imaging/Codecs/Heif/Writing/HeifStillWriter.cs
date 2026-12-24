// Origin: https://github.com/AOMediaCodec/libavif/blob/v1.4.2/src/write.c
// Version: libavif 1.4.2, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Heif.Writing;

// avifEncoderFinish for a still without layers or gain map: ftyp, a meta box (hdlr, pitm, iloc, iinf, iref, iprp with
// deduplicated properties) and mdat, holding the metadata payloads first, then alpha, then colour. Items are numbered
// from 1 in the order libavif creates them: colour, alpha when present, then EXIF and XMP, a grid's tiles after the grid.
internal static class HeifStillWriter
{
    private const string XmpContentType = "application/rdf+xml";
    private const string GridType = "grid";
    private const int MaxGridSide = 256;
    private const int MinTileSide = 64;

    // A file whose images have one tile each, without a clean aperture and in AVIF's types, equals the one libavif writes.
    // Throws ArgumentException, before anything is written, when the format cannot hold the still or its file would pass
    // the largest array or, with tiles, 4 GiB. The token is checked once the file's boxes are built: a cancelled call
    // writes nothing.
    internal static void Write(Stream output, HeifStill still, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(still);
        if (still.Colour.Tiles.Count == 1 && still.Alpha is null or { Tiles.Count: 1 })
        {
            HeifBoxWriter file = Build(still);
            cancellationToken.ThrowIfCancellationRequested();
            file.CopyTo(output);
            return;
        }

        (HeifBoxWriter header, List<Entry> items) = WriteHeader(still);
        List<byte[]> chunks = PlaceMediaData(header, items);
        cancellationToken.ThrowIfCancellationRequested();
        header.CopyTo(output);
        foreach (byte[] chunk in chunks)
            output.Write(chunk);
    }

    // The whole file of a still without tiles.
    internal static HeifBoxWriter Build(HeifStill still)
    {
        (HeifBoxWriter w, List<Entry> items) = WriteHeader(still);
        WriteMediaData(w, items);
        return w;
    }

    private static (HeifBoxWriter Writer, List<Entry> Items) WriteHeader(HeifStill still)
    {
        List<Entry> items = Entries(still);
        var w = new HeifBoxWriter();
        WriteFileType(w, still.Brands);
        WriteMeta(w, items, still);
        return (w, items);
    }

    internal static List<Entry> Entries(HeifStill still)
    {
        ArgumentNullException.ThrowIfNull(still);
        var items = new List<Entry>();
        AddImage(items, still.Colour, "Color", isAlpha: false);
        if (still.Alpha is { } alpha)
            AddImage(items, alpha, "Alpha", isAlpha: true);
        if (still.Exif is { Length: > 0 } exif)
            items.Add(new Entry(items.Count + 1, "Exif", "Exif", ExifPayload(exif)) { RefType = "cdsc" });
        if (still.Xmp is { Length: > 0 } xmp)
            items.Add(new Entry(items.Count + 1, "mime", "XMP", xmp) { RefType = "cdsc" });
        // iloc and iinf of version 0 count items, and dimg its references, in 16 bits.
        if (items.Count > ushort.MaxValue)
            throw new ArgumentException($"A HEIF still holds at most {ushort.MaxValue} items, not {items.Count}.", nameof(still));
        return items;
    }

    // avifEncoderAddImageItems: the image's item, or a grid item followed by its hidden tiles in raster order.
    private static void AddImage(List<Entry> items, HeifCodedImage image, string name, bool isAlpha)
    {
        Check(image);
        string? reference = isAlpha ? "auxl" : null;
        int first = items.Count + 1;
        if (image.Tiles.Count == 1)
        {
            items.Add(
                new Entry(first, image.ItemType, name, image.Tiles[0])
                {
                    Image = image,
                    IsAlpha = isAlpha,
                    Extent = image.CodedSize,
                    RefType = reference,
                }
            );
            return;
        }

        SizeI output = GridSize(image);
        items.Add(
            new Entry(first, GridType, name, GridPayload(image, output))
            {
                Image = image,
                IsAlpha = isAlpha,
                Extent = output,
                RefType = reference,
            }
        );
        foreach (byte[] tile in image.Tiles)
        {
            items.Add(
                new Entry(items.Count + 1, image.ItemType, name, tile)
                {
                    Image = image,
                    IsAlpha = isAlpha,
                    Extent = image.CodedSize,
                    GridId = first,
                }
            );
        }
    }

    private static void Check(HeifCodedImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.Channels is not (1 or 3))
            throw new ArgumentException($"A coded image has 1 or 3 channels, not {image.Channels}.", nameof(image));
        SizeI extent = image.CodedSize;
        if (image.Tiles.Count != 1)
        {
            int rows = image.Columns < 1 ? 0 : image.Tiles.Count / image.Columns;
            if (rows == 0 || rows * image.Columns != image.Tiles.Count || rows > MaxGridSide || image.Columns > MaxGridSide)
            {
                throw new ArgumentException(
                    $"{image.Tiles.Count} tiles in rows of {image.Columns} make no grid of at most {MaxGridSide}x{MaxGridSide}.",
                    nameof(image)
                );
            }

            // HEIF 6.6.2.3.1 and MIAF 7.3.11.4.2: the tiles cover the output, and the last row and column overlap it.
            extent = GridSize(image);
            SizeI tile = image.CodedSize;
            if (
                tile.Width < MinTileSide
                || tile.Height < MinTileSide
                || (long)tile.Width * image.Columns < extent.Width
                || (long)tile.Height * rows < extent.Height
                || (long)tile.Width * (image.Columns - 1) >= extent.Width
                || (long)tile.Height * (rows - 1) >= extent.Height
            )
            {
                throw new ArgumentException(
                    $"{image.Columns}x{rows} tiles of {tile.Width}x{tile.Height} cannot make a {extent.Width}x{extent.Height} grid.",
                    nameof(image)
                );
            }
        }

        if (image.Size.Width < 1 || image.Size.Height < 1 || image.Size.Width > extent.Width || image.Size.Height > extent.Height)
        {
            throw new ArgumentException(
                $"An image of {image.Size.Width}x{image.Size.Height} is not a part of the coded {extent.Width}x{extent.Height}.",
                nameof(image)
            );
        }
    }

    private static SizeI GridSize(HeifCodedImage image) =>
        new(image.Size.Width + (image.Size.Width & 1), image.Size.Height + (image.Size.Height & 1));

    // avifWriteGridPayload: the ImageGrid of ISO/IEC 23008-12 6.6.2.3.2.
    private static byte[] GridPayload(HeifCodedImage image, SizeI output)
    {
        var w = new HeifBoxWriter();
        bool large = output.Width > ushort.MaxValue || output.Height > ushort.MaxValue;
        w.WriteU8(0); // version
        w.WriteU8(large ? 1 : 0); // flags: 32-bit sizes
        w.WriteU8((image.Tiles.Count / image.Columns) - 1);
        w.WriteU8(image.Columns - 1);
        if (large)
        {
            w.WriteU32((uint)output.Width);
            w.WriteU32((uint)output.Height);
        }
        else
        {
            w.WriteU16(output.Width);
            w.WriteU16(output.Height);
        }

        return w.ToArray();
    }

    // The meta box; each item's iloc offset is left at 0 at its OffsetFixup for the caller to patch.
    internal static void WriteMeta(HeifBoxWriter w, List<Entry> items, HeifStill still)
    {
        int meta = w.BeginFullBox("meta", 0, 0);
        WriteHandler(w, "pict");

        int pitm = w.BeginFullBox("pitm", 0, 0);
        w.WriteU16(1);
        w.FinishBox(pitm);

        int iloc = w.BeginFullBox("iloc", 0, 0);
        w.WriteU8(0x44); // offset_size 4, length_size 4
        w.WriteU8(0x00); // base_offset_size 0, reserved
        w.WriteU16(items.Count);
        foreach (Entry item in items)
        {
            w.WriteU16(item.Id);
            w.WriteU16(0); // data_reference_index
            w.WriteU16(1); // extent_count
            item.OffsetFixup = w.Offset;
            w.WriteU32(0);
            w.WriteU32((uint)item.Payload.Length);
        }
        w.FinishBox(iloc);

        int iinf = w.BeginFullBox("iinf", 0, 0);
        w.WriteU16(items.Count);
        foreach (Entry item in items)
        {
            int infe = w.BeginFullBox("infe", 2, item.GridId != 0 ? 1u : 0u); // flags 1: a hidden item
            w.WriteU16(item.Id);
            w.WriteU16(0); // item_protection_index
            w.WriteFourCc(item.Type);
            w.WriteString(item.Name);
            if (item.Type == "mime")
                w.WriteString(XmpContentType);
            w.FinishBox(infe);
        }
        w.FinishBox(iinf);

        WriteReferences(w, items);
        WriteProperties(w, items, still);
        w.FinishBox(meta);
    }

    private static void WriteReferences(HeifBoxWriter w, List<Entry> items)
    {
        int iref = -1;
        foreach (Entry item in items)
        {
            bool grid = item.Type == GridType;
            if (!grid && item.RefType is null)
                continue;
            if (iref < 0)
                iref = w.BeginFullBox("iref", 0, 0);
            if (grid)
            {
                int tiles = item.Image!.Tiles.Count;
                int dimg = w.BeginBox("dimg");
                w.WriteU16(item.Id);
                w.WriteU16(tiles); // reference_count
                for (int i = 1; i <= tiles; i++)
                    w.WriteU16(item.Id + i);
                w.FinishBox(dimg);
            }

            if (item.RefType is not null)
            {
                int reference = w.BeginBox(item.RefType);
                w.WriteU16(item.Id);
                w.WriteU16(1); // reference_count
                w.WriteU16(1); // to_item_ID: the colour item
                w.FinishBox(reference);
            }
        }
        if (iref >= 0)
            w.FinishBox(iref);
    }

    // avifRWStreamWriteHandlerBox.
    internal static void WriteHandler(HeifBoxWriter w, string handler)
    {
        int hdlr = w.BeginFullBox("hdlr", 0, 0);
        w.WriteU32(0); // pre_defined
        w.WriteFourCc(handler);
        w.WriteU32(0);
        w.WriteU32(0);
        w.WriteU32(0);
        w.WriteString("");
        w.FinishBox(hdlr);
    }

    internal static void WriteFileType(HeifBoxWriter w, IReadOnlyList<string> brands)
    {
        if (!brands.Skip(1).Contains(brands[0], StringComparer.Ordinal))
            throw new ArgumentException($"The major brand '{brands[0]}' is not among the compatible ones.", nameof(brands));
        int ftyp = w.BeginBox("ftyp");
        w.WriteFourCc(brands[0]);
        w.WriteU32(0); // minor_version
        foreach (string brand in brands.Skip(1))
            w.WriteFourCc(brand);
        w.FinishBox(ftyp);
    }

    // avifRWStreamWriteProperties: per image item its descriptive properties (ispe, pixi, the codec's configuration, then
    // auxC for alpha or the colr boxes for colour) and its transforms, each written once into ipco and associated by
    // index; then ipma. A tile has the first three alone, where libavif repeats its grid's others: a tile's own
    // transforms apply before the grid is assembled, and HeifImageReader refuses them.
    private static void WriteProperties(HeifBoxWriter w, List<Entry> items, HeifStill still)
    {
        int iprp = w.BeginBox("iprp");
        int ipco = w.BeginBox("ipco");
        var written = new List<(int Offset, int Size)>();
        for (int i = 0; i < items.Count; i++)
        {
            Entry item = items[i];
            item.Associations.Clear();
            if (item.Image is not { } image)
                continue;

            if (item.GridId != 0 && items[i - 1].GridId == item.GridId)
            {
                item.Associations.AddRange(items[i - 1].Associations);
                continue;
            }

            Property(w, written, item, essential: false, p => WriteExtent(p, item.Extent));
            Property(w, written, item, essential: false, p => WritePixelInformation(p, image));
            if (item.Type != GridType)
                Property(w, written, item, essential: true, p => WriteConfiguration(p, image));
            if (item.GridId != 0)
                continue;

            if (item.IsAlpha)
            {
                Property(w, written, item, essential: false, p => WriteAuxiliaryType(p, still.AlphaUrn));
            }
            else
            {
                if (still.Icc is { Length: > 0 } icc)
                    Property(w, written, item, essential: false, p => WriteIcc(p, icc));
                Property(w, written, item, essential: false, p => WriteNclx(p, still.Nclx));
            }

            WriteTransforms(w, written, item, still.Orientation);
        }
        w.FinishBox(ipco);

        int ipma = w.BeginFullBox("ipma", 0, 0);
        List<Entry> associated = [.. items.Where(i => i.Associations.Count > 0)];
        w.WriteU32((uint)associated.Count);
        foreach (Entry item in associated)
        {
            w.WriteU16(item.Id);
            w.WriteU8(item.Associations.Count);
            foreach ((int index, bool essential) in item.Associations)
                w.WriteU8((essential ? 0x80 : 0) | index);
        }
        w.FinishBox(ipma);
        w.FinishBox(iprp);
    }

    private static void WriteExtent(HeifBoxWriter w, SizeI size)
    {
        int ispe = w.BeginFullBox("ispe", 0, 0);
        w.WriteU32((uint)size.Width);
        w.WriteU32((uint)size.Height);
        w.FinishBox(ispe);
    }

    private static void WritePixelInformation(HeifBoxWriter w, HeifCodedImage image)
    {
        int pixi = w.BeginFullBox("pixi", 0, 0);
        w.WriteU8(image.Channels);
        for (int c = 0; c < image.Channels; c++)
            w.WriteU8(image.Depth);
        w.FinishBox(pixi);
    }

    private static void WriteConfiguration(HeifBoxWriter w, HeifCodedImage image)
    {
        int configuration = w.BeginBox(image.ConfigurationType);
        w.WriteBytes(image.Configuration);
        w.FinishBox(configuration);
    }

    private static void WriteAuxiliaryType(HeifBoxWriter w, string urn)
    {
        int auxC = w.BeginFullBox("auxC", 0, 0);
        w.WriteString(urn);
        w.FinishBox(auxC);
    }

    // avifEncoderWriteTransformativeProperties after avifImageExtractExifOrientationToIrotImir: clap where a reader shows
    // less than the item holds, then irot and imir for an EXIF orientation, each essential, on the colour item and its
    // alpha (libavif applies them to both).
    private static void WriteTransforms(HeifBoxWriter w, List<(int Offset, int Size)> written, Entry item, int orientation)
    {
        SizeI shown = item.Image!.Size;
        if (shown != item.Extent)
            Property(w, written, item, essential: true, p => WriteClap(p, shown, item.Extent));
        (int? angle, int? axis) = Transforms(orientation);
        if (angle is { } a)
            Property(w, written, item, essential: true, p => WriteIrot(p, a));
        if (axis is { } m)
            Property(w, written, item, essential: true, p => WriteImir(p, m));
    }

    // exif.c's mapping from an EXIF orientation to the irot angle (anticlockwise quarter turns) and imir axis; null
    // where the box is not written.
    internal static (int? Angle, int? Axis) Transforms(int orientation) =>
        orientation switch
        {
            2 => (null, 1),
            3 => (2, null),
            4 => (null, 0),
            5 => (1, 0),
            6 => (3, null),
            7 => (3, 0),
            8 => (1, null),
            _ => (null, null),
        };

    // A clean aperture of shown at the top left of extent. Its offsets are those of its centre from the extent's, so they
    // are negative, and halves where the difference is odd.
    private static void WriteClap(HeifBoxWriter w, SizeI shown, SizeI extent)
    {
        int clap = w.BeginBox("clap");
        w.WriteU32((uint)shown.Width);
        w.WriteU32(1);
        w.WriteU32((uint)shown.Height);
        w.WriteU32(1);
        w.WriteU32(unchecked((uint)(shown.Width - extent.Width)));
        w.WriteU32(2);
        w.WriteU32(unchecked((uint)(shown.Height - extent.Height)));
        w.WriteU32(2);
        w.FinishBox(clap);
    }

    internal static void WriteIrot(HeifBoxWriter w, int angle)
    {
        int irot = w.BeginBox("irot");
        w.WriteU8(angle & 3);
        w.FinishBox(irot);
    }

    internal static void WriteImir(HeifBoxWriter w, int axis)
    {
        int imir = w.BeginBox("imir");
        w.WriteU8(axis & 1);
        w.FinishBox(imir);
    }

    internal static void WriteIcc(HeifBoxWriter w, byte[] icc)
    {
        int colr = w.BeginBox("colr");
        w.WriteFourCc("prof");
        w.WriteBytes(icc);
        w.FinishBox(colr);
    }

    internal static void WriteNclx(HeifBoxWriter w, HeifColourBox nclx)
    {
        int colr = w.BeginBox("colr");
        w.WriteFourCc("nclx");
        w.WriteU16(nclx.Primaries);
        w.WriteU16(nclx.Transfer);
        w.WriteU16(nclx.Matrix);
        w.WriteU8(nclx.FullRange ? 0x80 : 0x00);
        w.FinishBox(colr);
    }

    // avifItemPropertyDedupFinish: a property whose bytes equal one already in ipco reuses its index.
    private static void Property(
        HeifBoxWriter w,
        List<(int Offset, int Size)> written,
        Entry item,
        bool essential,
        Action<HeifBoxWriter> write
    )
    {
        var scratch = new HeifBoxWriter();
        write(scratch);
        ReadOnlySpan<byte> bytes = scratch.Written;
        int index = 0;
        for (int i = 0; i < written.Count; i++)
        {
            if (w.Written.Slice(written[i].Offset, written[i].Size).SequenceEqual(bytes))
            {
                index = i + 1;
                break;
            }
        }

        if (index == 0)
        {
            // ipma version 0 with flags 0 holds 7-bit property indexes.
            if (written.Count == 127)
                throw new ArgumentException("A HEIF still holds at most 127 item properties.");
            written.Add((w.Offset, bytes.Length));
            w.WriteBytes(bytes);
            index = written.Count;
        }

        item.Associations.Add((index, essential));
    }

    // The order of avifEncoderWriteMediaDataBox's three passes: metadata, alpha, colour.
    private static IEnumerable<Entry> MediaOrder(List<Entry> items)
    {
        for (int pass = 0; pass < 3; pass++)
        {
            foreach (Entry item in items)
            {
                int itemPass =
                    item.Image is null ? 0
                    : item.IsAlpha ? 1
                    : 2;
                if (itemPass == pass && item.Payload.Length != 0)
                    yield return item;
            }
        }
    }

    // avifEncoderWriteMediaDataBox: a payload already present anywhere in mdat is not written again, and its iloc extent
    // points at the earlier copy.
    private static void WriteMediaData(HeifBoxWriter w, List<Entry> items)
    {
        int mdat = w.BeginBox("mdat");
        int start = w.Offset;
        foreach (Entry item in MediaOrder(items))
        {
            int found = w.Written[start..].IndexOf(item.Payload);
            int offset = found >= 0 ? start + found : w.Offset;
            if (found < 0)
                w.WriteBytes(item.Payload);
            w.PatchU32(item.OffsetFixup, (uint)offset);
        }
        w.FinishBox(mdat);
    }

    // As WriteMediaData for a file with tiles: writes mdat's header and patches the offsets, and returns the payloads that
    // follow it. Only whole payloads are compared, because a search of all of mdat costs the square of a grid's bytes.
    private static List<byte[]> PlaceMediaData(HeifBoxWriter w, List<Entry> items)
    {
        int mdat = w.BeginBox("mdat");
        long end = w.Offset;
        var chunks = new List<byte[]>();
        var placed = new Dictionary<int, List<(byte[] Payload, uint Offset)>>();
        foreach (Entry item in MediaOrder(items))
        {
            List<(byte[] Payload, uint Offset)> sameLength = CollectionsMarshal.GetValueRefOrAddDefault(
                placed,
                item.Payload.Length,
                out _
            ) ??= [];
            int found = sameLength.FindIndex(other => other.Payload.AsSpan().SequenceEqual(item.Payload));
            if (found < 0)
            {
                found = sameLength.Count;
                sameLength.Add((item.Payload, (uint)end));
                chunks.Add(item.Payload);
                end = Advance(end, item.Payload.Length);
            }
            w.PatchU32(item.OffsetFixup, sameLength[found].Offset);
        }
        w.PatchU32(mdat, (uint)(end - mdat));
        return chunks;
    }

    // The file offset after length bytes at offset. iloc's offsets have 32 bits.
    internal static long Advance(long offset, int length)
    {
        long end = offset + length;
        return end <= uint.MaxValue ? end : throw new ArgumentException($"A HEIF still of {end} bytes is past 4 GiB.");
    }

    // The offset of the first TIFF header in an EXIF block, which at least a byte must follow. Throws ArgumentException
    // when there is none; an encoder asks before it codes the picture that the block goes with.
    internal static int TiffHeader(byte[] exif)
    {
        for (int i = 0; i + 4 < exif.Length; i++)
        {
            if (exif.AsSpan(i, 4).SequenceEqual("MM\0*"u8) || exif.AsSpan(i, 4).SequenceEqual("II*\0"u8))
                return i;
        }

        throw new ArgumentException("The EXIF block holds no TIFF header.", nameof(exif));
    }

    // avifEncoderDataCreateExifItem: the payload is the offset of the TIFF header within the block, then the block.
    private static byte[] ExifPayload(byte[] exif)
    {
        int offset = TiffHeader(exif);
        var payload = new byte[4 + exif.Length];
        BinaryPrimitives.WriteUInt32BigEndian(payload, (uint)offset);
        exif.CopyTo(payload, 4);
        return payload;
    }

    // One item: Image is null for metadata; Extent is its ispe; GridId is the grid a tile belongs to, else 0.
    internal sealed record Entry(int Id, string Type, string Name, byte[] Payload)
    {
        public HeifCodedImage? Image { get; init; }

        public bool IsAlpha { get; init; }

        public SizeI Extent { get; init; }

        public int GridId { get; init; }

        public string? RefType { get; init; }

        public int OffsetFixup { get; set; }

        public List<(int Index, bool Essential)> Associations { get; } = [];
    }
}
