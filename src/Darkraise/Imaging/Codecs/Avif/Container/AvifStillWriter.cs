// Origin: https://github.com/AOMediaCodec/libavif/blob/v1.4.2/src/write.c
// Version: libavif 1.4.2, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Avif.Container;

// One coded AV1 image item: its OBUs (the sample), its av1C property payload as written (libavif writes the 4-byte
// record without configOBUs), its size, and the bit depth and channel count its pixi property states.
internal sealed record AvifItem(byte[] Av1Data, byte[] Av1C, SizeI Size, int Depth, int Channels);

// The colr property of type nclx: CICP colour primaries, transfer characteristics, matrix coefficients and range.
internal readonly record struct AvifColourBox(int Primaries, int Transfer, int Matrix, bool FullRange);

// avifEncoderFinish for a still without grid, layers, gain map or transforms: ftyp, a meta box (hdlr, pitm, iloc, iinf,
// iref, iprp with deduplicated properties) and mdat, holding the metadata payloads first, then alpha, then colour.
// Item ids are 1 for colour, 2 for alpha when present, then EXIF and XMP, in the order libavif creates them.
internal static class AvifStillWriter
{
    internal const string AlphaUrn = "urn:mpeg:mpegB:cicp:systems:auxiliary:alpha";
    private const string XmpContentType = "application/rdf+xml";

    internal static void Write(
        Stream output,
        AvifItem colour,
        AvifItem? alpha,
        byte[]? exif,
        byte[]? xmp,
        byte[]? icc,
        AvifColourBox nclx,
        int orientation = 1
    )
    {
        ArgumentNullException.ThrowIfNull(output);
        Build(colour, alpha, exif, xmp, icc, nclx, orientation).CopyTo(output);
    }

    internal static AvifBoxWriter Build(
        AvifItem colour,
        AvifItem? alpha,
        byte[]? exif,
        byte[]? xmp,
        byte[]? icc,
        AvifColourBox nclx,
        int orientation = 1
    )
    {
        List<Entry> items = Entries(colour, alpha, exif, xmp);
        var w = new AvifBoxWriter();
        WriteFileType(w, colour, sequence: false);
        WriteMeta(w, items, icc, nclx, orientation);
        WriteMediaData(w, items);
        return w;
    }

    // The items in libavif's order: colour, alpha when present, then EXIF and XMP, numbered from 1.
    internal static List<Entry> Entries(AvifItem colour, AvifItem? alpha, byte[]? exif, byte[]? xmp)
    {
        ArgumentNullException.ThrowIfNull(colour);
        Check(colour, nameof(colour));
        if (alpha is not null)
            Check(alpha, nameof(alpha));

        var items = new List<Entry> { new(1, "av01", "Color", colour.Av1Data, colour, IsAlpha: false) };
        if (alpha is not null)
            items.Add(new Entry(2, "av01", "Alpha", alpha.Av1Data, alpha, IsAlpha: true) { RefType = "auxl" });
        if (exif is { Length: > 0 })
            items.Add(new Entry(items.Count + 1, "Exif", "Exif", ExifPayload(exif), null, IsAlpha: false) { RefType = "cdsc" });
        if (xmp is { Length: > 0 })
            items.Add(new Entry(items.Count + 1, "mime", "XMP", xmp, null, IsAlpha: false) { RefType = "cdsc" });
        return items;
    }

    // The meta box; each item's iloc offset is left at 0 at its OffsetFixup for the caller to patch.
    internal static void WriteMeta(AvifBoxWriter w, List<Entry> items, byte[]? icc, AvifColourBox nclx, int orientation = 1)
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
            int infe = w.BeginFullBox("infe", 2, 0);
            w.WriteU16(item.Id);
            w.WriteU16(0); // item_protection_index
            w.WriteFourCc(item.Type);
            w.WriteString(item.Name);
            if (item.Type == "mime")
                w.WriteString(XmpContentType);
            w.FinishBox(infe);
        }
        w.FinishBox(iinf);

        int iref = -1;
        foreach (Entry item in items)
        {
            if (item.RefType is null)
                continue;
            if (iref < 0)
                iref = w.BeginFullBox("iref", 0, 0);
            int reference = w.BeginBox(item.RefType);
            w.WriteU16(item.Id);
            w.WriteU16(1); // reference_count
            w.WriteU16(1); // to_item_ID: the colour item
            w.FinishBox(reference);
        }
        if (iref >= 0)
            w.FinishBox(iref);

        WriteProperties(w, items, icc, nclx, orientation);
        w.FinishBox(meta);
    }

    // avifRWStreamWriteHandlerBox.
    internal static void WriteHandler(AvifBoxWriter w, string handler)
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

    // A sequence made only of sync samples adds avio, then avis, msf1 and iso8.
    internal static void WriteFileType(AvifBoxWriter w, AvifItem colour, bool sequence)
    {
        int ftyp = w.BeginBox("ftyp");
        w.WriteFourCc(sequence ? "avis" : "avif");
        w.WriteU32(0); // minor_version
        w.WriteFourCc("avif");
        if (sequence)
        {
            w.WriteFourCc("avio");
            w.WriteFourCc("avis");
            w.WriteFourCc("msf1");
            w.WriteFourCc("iso8");
        }
        w.WriteFourCc("mif1");
        w.WriteFourCc("miaf");
        // libavif decides the AVIF baseline and advanced profile brands from the image's depth and YUV format alone.
        if (colour.Depth is 8 or 10)
        {
            byte layout = colour.Av1C[2];
            bool monochrome = (layout & 0x10) != 0;
            bool subsampledX = (layout & 0x08) != 0;
            bool subsampledY = (layout & 0x04) != 0;
            if (!monochrome && subsampledX && subsampledY)
                w.WriteFourCc("MA1B");
            else if (!monochrome && !subsampledX && !subsampledY)
                w.WriteFourCc("MA1A");
        }
        w.FinishBox(ftyp);
    }

    // avifRWStreamWriteProperties: per image item its descriptive properties (ispe, pixi, av1C, then auxC for alpha or
    // the colr boxes for colour), each written once into ipco and associated by index; then ipma.
    private static void WriteProperties(AvifBoxWriter w, List<Entry> items, byte[]? icc, AvifColourBox nclx, int orientation)
    {
        int iprp = w.BeginBox("iprp");
        int ipco = w.BeginBox("ipco");
        var written = new List<(int Offset, int Size)>();
        foreach (Entry item in items)
        {
            if (item.Image is not { } image)
                continue;

            Property(
                w,
                written,
                item,
                essential: false,
                p =>
                {
                    int ispe = p.BeginFullBox("ispe", 0, 0);
                    p.WriteU32((uint)image.Size.Width);
                    p.WriteU32((uint)image.Size.Height);
                    p.FinishBox(ispe);
                }
            );
            Property(
                w,
                written,
                item,
                essential: false,
                p =>
                {
                    int pixi = p.BeginFullBox("pixi", 0, 0);
                    p.WriteU8(image.Channels);
                    for (int c = 0; c < image.Channels; c++)
                        p.WriteU8(image.Depth);
                    p.FinishBox(pixi);
                }
            );
            Property(
                w,
                written,
                item,
                essential: true,
                p =>
                {
                    int av1C = p.BeginBox("av1C");
                    p.WriteBytes(image.Av1C);
                    p.FinishBox(av1C);
                }
            );
            if (item.IsAlpha)
            {
                Property(
                    w,
                    written,
                    item,
                    essential: false,
                    p =>
                    {
                        int auxC = p.BeginFullBox("auxC", 0, 0);
                        p.WriteString(AlphaUrn);
                        p.FinishBox(auxC);
                    }
                );
                WriteTransforms(w, written, item, orientation);
                continue;
            }

            if (icc is { Length: > 0 })
            {
                Property(w, written, item, essential: false, p => WriteIcc(p, icc));
            }

            Property(w, written, item, essential: false, p => WriteNclx(p, nclx));
            WriteTransforms(w, written, item, orientation);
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

    // avifEncoderWriteTransformativeProperties after avifImageExtractExifOrientationToIrotImir: irot and imir for an EXIF
    // orientation, each essential, on the colour item and its alpha (libavif applies them to both).
    private static void WriteTransforms(AvifBoxWriter w, List<(int Offset, int Size)> written, Entry item, int orientation)
    {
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

    internal static void WriteIrot(AvifBoxWriter w, int angle)
    {
        int irot = w.BeginBox("irot");
        w.WriteU8(angle & 3);
        w.FinishBox(irot);
    }

    internal static void WriteImir(AvifBoxWriter w, int axis)
    {
        int imir = w.BeginBox("imir");
        w.WriteU8(axis & 1);
        w.FinishBox(imir);
    }

    internal static void WriteIcc(AvifBoxWriter w, byte[] icc)
    {
        int colr = w.BeginBox("colr");
        w.WriteFourCc("prof");
        w.WriteBytes(icc);
        w.FinishBox(colr);
    }

    internal static void WriteNclx(AvifBoxWriter w, AvifColourBox nclx)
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
        AvifBoxWriter w,
        List<(int Offset, int Size)> written,
        Entry item,
        bool essential,
        Action<AvifBoxWriter> write
    )
    {
        var scratch = new AvifBoxWriter();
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
                throw new ArgumentException("An AVIF still holds at most 127 item properties.");
            written.Add((w.Offset, bytes.Length));
            w.WriteBytes(bytes);
            index = written.Count;
        }

        item.Associations.Add((index, essential));
    }

    // avifEncoderWriteMediaDataBox: three passes (metadata, alpha, colour); a payload already present in mdat is not
    // written again, and its iloc extent points at the earlier copy.
    private static void WriteMediaData(AvifBoxWriter w, List<Entry> items)
    {
        int mdat = w.BeginBox("mdat");
        int start = w.Offset;
        for (int pass = 0; pass < 3; pass++)
        {
            foreach (Entry item in items)
            {
                int itemPass =
                    item.Image is null ? 0
                    : item.IsAlpha ? 1
                    : 2;
                if (itemPass != pass || item.Payload.Length == 0)
                    continue;
                int found = w.Written[start..].IndexOf(item.Payload);
                int offset = found >= 0 ? start + found : w.Offset;
                if (found < 0)
                    w.WriteBytes(item.Payload);
                w.PatchU32(item.OffsetFixup, (uint)offset);
            }
        }
        w.FinishBox(mdat);
    }

    // avifEncoderDataCreateExifItem: the payload is the offset of the TIFF header within the block, then the block.
    private static byte[] ExifPayload(byte[] exif)
    {
        int offset = -1;
        for (int i = 0; i + 4 < exif.Length; i++)
        {
            if (exif.AsSpan(i, 4).SequenceEqual("MM\0*"u8) || exif.AsSpan(i, 4).SequenceEqual("II*\0"u8))
            {
                offset = i;
                break;
            }
        }

        if (offset < 0)
            throw new ArgumentException("The EXIF block holds no TIFF header.", nameof(exif));
        var payload = new byte[4 + exif.Length];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(payload, (uint)offset);
        exif.CopyTo(payload, 4);
        return payload;
    }

    private static void Check(AvifItem item, string paramName)
    {
        ArgumentNullException.ThrowIfNull(item.Av1Data, paramName);
        ArgumentNullException.ThrowIfNull(item.Av1C, paramName);
        if (item.Av1C.Length < 4)
            throw new ArgumentException("The av1C record is shorter than its 4 fixed bytes.", paramName);
        if (item.Channels is not (1 or 3))
            throw new ArgumentException($"An AV1 item has 1 or 3 channels, not {item.Channels}.", paramName);
    }

    internal sealed record Entry(int Id, string Type, string Name, byte[] Payload, AvifItem? Image, bool IsAlpha)
    {
        public string? RefType { get; init; }

        public int OffsetFixup { get; set; }

        public List<(int Index, bool Essential)> Associations { get; } = [];
    }
}
