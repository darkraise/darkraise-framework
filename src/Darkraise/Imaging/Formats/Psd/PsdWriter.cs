using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Psd;

/// <summary>
/// A node of a document handed to <see cref="PsdWriter"/>; not the reader's <see cref="PsdNode"/>.
/// </summary>
public abstract record PsdWriteNode(string Name);

/// <summary>
/// A pixel layer placed at <see cref="Bounds"/> on the canvas. <see cref="BgraStraight"/> holds
/// <c>Bounds.Width × Bounds.Height</c> straight-alpha BGRA8 pixels, top-down.
/// </summary>
public sealed record PsdLayer(string Name, RectI Bounds, byte[] BgraStraight) : PsdWriteNode(Name);

/// <summary>A layer group; <see cref="Children"/> are listed top-most first.</summary>
public sealed record PsdGroup(string Name, IReadOnlyList<PsdWriteNode> Children) : PsdWriteNode(Name);

/// <summary>
/// A document to write. <see cref="Nodes"/> are listed top-most first, as a Layers panel shows them;
/// <see cref="MergedBgraStraight"/> is the flattened canvas in straight-alpha BGRA8, top-down.
/// </summary>
public sealed record PsdDocument(SizeI Size, IReadOnlyList<PsdWriteNode> Nodes, byte[] MergedBgraStraight);

/// <summary>
/// Writes an 8-bit RGB PSD with transparency: PackBits channels, groups as <c>lsct</c> section
/// dividers, and each layer's full name in a <c>luni</c> block beside its Latin-1 Pascal name.
/// </summary>
public static class PsdWriter
{
    private const int MaxSide = 30_000;
    private const int MaxRecords = short.MaxValue;
    private const string DividerName = "</Layer group>";
    private const ushort RawCompression = 0;
    private const ushort PackBitsCompression = 1;

    // Channel table order, each id with the BGRA byte its plane is read from.
    private static readonly (short Id, int Offset)[] LayerChannels = [(-1, 3), (0, 2), (1, 1), (2, 0)];

    // The merged image's planes are red, green, blue, alpha.
    private static readonly int[] MergedOffsets = [2, 1, 0, 3];

    private readonly record struct FlatRecord(string Name, RectI Bounds, byte[]? BgraStraight, PsdSectionKind Section);

    /// <summary>Writes the document.</summary>
    /// <param name="output">Takes the file.</param>
    /// <param name="doc">The document.</param>
    public static void Write(Stream output, PsdDocument doc)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(doc);
        Validate(doc);

        var records = new List<FlatRecord>();
        Flatten(doc.Nodes, records);

        output.Write("8BPS"u8);
        WriteU16(output, 1); // version
        output.Write(stackalloc byte[6]); // reserved
        WriteU16(output, 4); // channels
        WriteU32(output, (uint)doc.Size.Height);
        WriteU32(output, (uint)doc.Size.Width);
        WriteU16(output, 8); // depth
        WriteU16(output, (ushort)PsdColorMode.Rgb);
        WriteU32(output, 0); // colour mode data
        WriteU32(output, 0); // image resources

        using var layerInfo = LayerInfo(records);
        uint layerInfoLength = (uint)layerInfo.Length;
        WriteU32(output, 4 + layerInfoLength + 4); // layer and mask section
        WriteU32(output, layerInfoLength);
        output.Write(layerInfo.GetBuffer(), 0, (int)layerInfoLength);
        WriteU32(output, 0); // global layer mask

        WriteMergedImage(output, doc);
    }

    private static void Validate(PsdDocument doc)
    {
        var size = doc.Size;
        if (size.Width is < 1 or > MaxSide || size.Height is < 1 or > MaxSide)
        {
            throw new ArgumentOutOfRangeException(
                nameof(doc),
                $"A PSD canvas is 1 to 30,000 pixels a side; this one is {size.Width} × {size.Height}."
            );
        }
        if (doc.MergedBgraStraight.Length != (long)size.Width * size.Height * 4)
        {
            throw new ArgumentException(
                $"The merged image holds {doc.MergedBgraStraight.Length} bytes; a {size.Width} × {size.Height} canvas needs "
                    + $"{(long)size.Width * size.Height * 4}.",
                nameof(doc)
            );
        }
        if (doc.Nodes.Count == 0)
        {
            throw new ArgumentException("A PSD needs at least one layer.", nameof(doc));
        }

        int records = CheckNodes(doc.Nodes);
        if (records > MaxRecords)
        {
            throw new ArgumentException(
                $"The document needs {records} layer records, counting two per group; a PSD holds at most {MaxRecords}.",
                nameof(doc)
            );
        }
    }

    private static int CheckNodes(IReadOnlyList<PsdWriteNode> nodes)
    {
        int records = 0;
        foreach (var node in nodes)
        {
            switch (node)
            {
                case PsdLayer layer:
                    CheckLayer(layer);
                    records++;
                    break;
                case PsdGroup group:
                    records += 2 + CheckNodes(group.Children);
                    break;
                default:
                    throw new ArgumentException($"A PSD node must be a {nameof(PsdLayer)} or a {nameof(PsdGroup)}.");
            }
        }
        return records;
    }

    // A layer gets the canvas's 30,000 cap too: an unbounded width would let a PackBits row outgrow the
    // 16-bit row byte count the format stores.
    private static void CheckLayer(PsdLayer layer)
    {
        var bounds = layer.Bounds;
        if (bounds.Width is < 1 or > MaxSide || bounds.Height is < 1 or > MaxSide)
        {
            throw new ArgumentException(
                $"Layer \"{layer.Name}\" is {bounds.Width} × {bounds.Height}; a layer is 1 to 30,000 pixels a side."
            );
        }
        if (layer.BgraStraight.Length != (long)bounds.Width * bounds.Height * 4)
        {
            throw new ArgumentException(
                $"Layer \"{layer.Name}\" holds {layer.BgraStraight.Length} bytes; its {bounds.Width} × {bounds.Height} "
                    + $"rectangle needs {(long)bounds.Width * bounds.Height * 4}."
            );
        }
    }

    // The file stores records bottom-to-top, and a group as its divider, then its children, then its
    // folder record, which is what PsdLayerTree reads back into the same tree.
    private static void Flatten(IReadOnlyList<PsdWriteNode> nodes, List<FlatRecord> into)
    {
        for (int i = nodes.Count - 1; i >= 0; i--)
        {
            switch (nodes[i])
            {
                case PsdLayer layer:
                    into.Add(new FlatRecord(layer.Name, layer.Bounds, layer.BgraStraight, PsdSectionKind.Layer));
                    break;
                case PsdGroup group:
                    into.Add(new FlatRecord(DividerName, default, null, PsdSectionKind.Divider));
                    Flatten(group.Children, into);
                    into.Add(new FlatRecord(group.Name, default, null, PsdSectionKind.OpenFolder));
                    break;
            }
        }
    }

    private static MemoryStream LayerInfo(List<FlatRecord> records)
    {
        var info = new MemoryStream();
        // A negative count marks the first alpha channel as the document's transparency.
        WriteU16(info, unchecked((ushort)(short)-records.Count));

        var channels = new List<byte[][]>(records.Count);
        foreach (var record in records)
        {
            byte[][] data = record.BgraStraight is null ? GroupChannels() : LayerChannelData(record);
            channels.Add(data);
            WriteRecord(info, record, data);
        }
        foreach (var data in channels)
        {
            foreach (var channel in data)
            {
                info.Write(channel);
            }
        }

        if ((info.Length & 1) != 0)
        {
            info.WriteByte(0);
        }
        return info;
    }

    private static void WriteRecord(Stream s, FlatRecord record, byte[][] channels)
    {
        var b = record.Bounds;
        WriteI32(s, b.Y);
        WriteI32(s, b.X);
        WriteI32(s, b.Y + b.Height);
        WriteI32(s, b.X + b.Width);

        WriteU16(s, (ushort)LayerChannels.Length);
        for (int c = 0; c < LayerChannels.Length; c++)
        {
            WriteU16(s, unchecked((ushort)LayerChannels[c].Id));
            WriteU32(s, (uint)channels[c].Length);
        }

        var blendKey = record.Section == PsdSectionKind.OpenFolder ? "pass"u8 : "norm"u8;
        s.Write("8BIM"u8);
        s.Write(blendKey);
        s.WriteByte(255); // opacity
        s.WriteByte(0); // clipping
        s.WriteByte(0); // flags
        s.WriteByte(0); // filler

        using var extra = new MemoryStream();
        WriteU32(extra, 0); // layer mask data
        WriteU32(extra, 0); // blending ranges
        WritePascalName(extra, record.Name);

        extra.Write("8BIMluni"u8);
        WriteU32(extra, (uint)(4 + (2 * record.Name.Length)));
        WriteU32(extra, (uint)record.Name.Length);
        extra.Write(Encoding.BigEndianUnicode.GetBytes(record.Name));

        if (record.Section != PsdSectionKind.Layer)
        {
            extra.Write("8BIMlsct"u8);
            WriteU32(extra, 12);
            WriteU32(extra, (uint)record.Section);
            extra.Write("8BIM"u8);
            extra.Write(blendKey);
        }

        WriteU32(s, (uint)extra.Length);
        s.Write(extra.GetBuffer(), 0, (int)extra.Length);
    }

    private static void WritePascalName(Stream s, string name)
    {
        int length = Math.Min(name.Length, 255);
        s.WriteByte((byte)length);
        for (int i = 0; i < length; i++)
        {
            char c = name[i];
            s.WriteByte(c <= 'ÿ' ? (byte)c : (byte)'?');
        }
        for (int pad = (-(1 + length)) & 3; pad > 0; pad--)
        {
            s.WriteByte(0);
        }
    }

    private static byte[][] GroupChannels()
    {
        var channels = new byte[LayerChannels.Length][];
        for (int c = 0; c < channels.Length; c++)
        {
            channels[c] = [0, (byte)RawCompression];
        }
        return channels;
    }

    private static byte[][] LayerChannelData(FlatRecord record)
    {
        int width = record.Bounds.Width;
        int height = record.Bounds.Height;
        var channels = new byte[LayerChannels.Length][];
        for (int c = 0; c < channels.Length; c++)
        {
            byte[][] rows = PackedRows(record.BgraStraight!, width, height, LayerChannels[c].Offset);
            using var channel = new MemoryStream();
            WriteU16(channel, PackBitsCompression);
            WriteRowCounts(channel, rows);
            WriteRows(channel, rows);
            channels[c] = channel.ToArray();
        }
        return channels;
    }

    private static void WriteMergedImage(Stream output, PsdDocument doc)
    {
        int width = doc.Size.Width;
        int height = doc.Size.Height;
        var planes = new byte[MergedOffsets.Length][][];
        for (int p = 0; p < planes.Length; p++)
        {
            planes[p] = PackedRows(doc.MergedBgraStraight, width, height, MergedOffsets[p]);
        }

        WriteU16(output, PackBitsCompression);
        foreach (var rows in planes)
        {
            WriteRowCounts(output, rows);
        }
        foreach (var rows in planes)
        {
            WriteRows(output, rows);
        }
    }

    private static byte[][] PackedRows(byte[] bgra, int width, int height, int offset)
    {
        var rows = new byte[height][];
        var row = new byte[width];
        for (int y = 0; y < height; y++)
        {
            int at = (y * width * 4) + offset;
            for (int x = 0; x < width; x++, at += 4)
            {
                row[x] = bgra[at];
            }
            rows[y] = PsdPackBits.EncodeRow(row);
        }
        return rows;
    }

    private static void WriteRowCounts(Stream s, byte[][] rows)
    {
        foreach (var row in rows)
        {
            WriteU16(s, (ushort)row.Length);
        }
    }

    private static void WriteRows(Stream s, byte[][] rows)
    {
        foreach (var row in rows)
        {
            s.Write(row);
        }
    }

    private static void WriteU16(Stream s, ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        s.Write(bytes);
    }

    private static void WriteU32(Stream s, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        s.Write(bytes);
    }

    private static void WriteI32(Stream s, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        s.Write(bytes);
    }
}
