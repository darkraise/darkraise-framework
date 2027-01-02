using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Darkraise.IO;

namespace Darkraise.Imaging.Metadata.Xmp;

// JPEG extended XMP (Adobe XMP Specification Part 3, §1.1.3.1). A packet over one APP1 segment is split into a main
// packet, which names the extension by xmpNote:HasExtendedXMP, and an extension serialized without a packet wrapper.
// The extension travels in chunks, each the payload of an APP1 segment after its namespace signature: the GUID (32
// upper-case hex digits of the extension's MD5), the extension's full length and this chunk's offset (both 32-bit
// big-endian), then at most 65,458 bytes of the extension.
internal static class ExtendedXmp
{
    public const int MaxMainBytes = 65_502;
    public const int MaxChunkData = 65_458;
    public const int ChunkHeader = 40;

    private const string XmpNoteNs = "http://ns.adobe.com/xmp/note/";
    private const string HasExtendedXmp = "HasExtendedXMP";

    public static XmpPacket? Join(
        ReadOnlySpan<byte> main,
        IReadOnlyList<ReadOnlyMemory<byte>> chunks,
        MetadataReadOptions options,
        List<MetadataWarning> warnings
    ) => Join(main, chunks, options, warnings, out _);

    // The GUID is of the extension that the main packet names, or null.
    public static XmpPacket? Join(
        ReadOnlySpan<byte> main,
        IReadOnlyList<ReadOnlyMemory<byte>> chunks,
        MetadataReadOptions options,
        List<MetadataWarning> warnings,
        out string? guid
    )
    {
        ArgumentNullException.ThrowIfNull(chunks);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(warnings);
        var packet = XmpReader.Read(main, options, warnings, CancellationToken.None);
        guid = packet?.Get(XmpNoteNs, HasExtendedXmp)?.Value;
        if (packet is null || guid is null)
        {
            return packet;
        }

        try
        {
            byte[] extension = Assemble(guid, chunks, options.Limits);
            if (!Convert.ToHexString(Md5(extension)).Equals(guid, StringComparison.OrdinalIgnoreCase))
            {
                throw new MalformedFileException($"The extended XMP {guid} does not match its MD5 digest.");
            }

            var extended =
                XmpReader.Read(extension, options with { Strict = true }, warnings, CancellationToken.None)
                ?? throw new MalformedFileException($"The extended XMP {guid} is empty.");
            return packet.Remove(XmpNoteNs, HasExtendedXmp).Merge(extended);
        }
        catch (Exception e) when (e is MalformedFileException or LimitExceededException && !options.Strict)
        {
            warnings.Add(new MetadataWarning(MetadataWarningKind.Xmp, 0, e.GetType().Name, e.Message));
            return packet.WithIncomplete();
        }
    }

    public static (byte[] Main, IReadOnlyList<byte[]> Chunks, string Guid) Split(XmpPacket packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        byte[] whole = packet.ToBytes();
        if (whole.Length <= MaxMainBytes)
        {
            return (whole, [], "");
        }

        // The largest properties move to the extension until the main packet, which names it, fits one segment. Moving
        // one more never grows the main packet, so a binary search over the count finds the smallest cut that fits
        // (all of them when none does) in log2(n) serializations.
        var stem = packet.Remove(XmpNoteNs, HasExtendedXmp);
        var order = stem
            .Properties.Select((property, index) => (property, index, size: XmpWriter.MeasureProperty(stem, property)))
            .OrderByDescending(p => p.size)
            .ThenBy(p => p.index)
            .Select(p => p.property)
            .ToList();
        const string Placeholder = "00000000000000000000000000000000";
        int low = Math.Min(1, order.Count);
        int high = order.Count;
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            if (Main(stem, First(order, middle), Placeholder).Length <= MaxMainBytes)
            {
                high = middle;
            }
            else
            {
                low = middle + 1;
            }
        }

        var moved = First(order, low);

        var extensionPacket = stem.WithProperties([.. stem.Properties.Where(moved.Contains)]);
        byte[] extension = Encoding.UTF8.GetBytes(XmpWriter.Serialize(extensionPacket, extensionPacket.Properties, 0, false));
        string guid = Convert.ToHexString(Md5(extension));
        var chunks = new List<byte[]>((extension.Length + MaxChunkData - 1) / MaxChunkData);
        for (int offset = 0; offset < extension.Length; offset += MaxChunkData)
        {
            int length = Math.Min(MaxChunkData, extension.Length - offset);
            var chunk = new byte[ChunkHeader + length];
            Encoding.ASCII.GetBytes(guid, chunk);
            BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(32), (uint)extension.Length);
            BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(36), (uint)offset);
            extension.AsSpan(offset, length).CopyTo(chunk.AsSpan(ChunkHeader));
            chunks.Add(chunk);
        }

        return (Main(stem, moved, guid), chunks, guid);
    }

    private static HashSet<XmpProperty> First(List<XmpProperty> order, int count) =>
        new(order.Take(count), ReferenceEqualityComparer.Instance);

    private static byte[] Main(XmpPacket stem, HashSet<XmpProperty> moved, string guid) =>
        stem.WithProperties([.. stem.Properties.Where(p => !moved.Contains(p))])
            .Set(XmpNoteNs, HasExtendedXmp, XmpProperty.Simple(guid))
            .ToBytes();

    // The chunks of the named extension, checked to share one full length and to cover it exactly once; chunks of
    // another GUID belong to no packet here and are ignored.
    public static bool BelongsTo(ReadOnlySpan<byte> chunk, string? guid) =>
        chunk.Length >= ChunkHeader && Encoding.ASCII.GetString(chunk[..32]).Equals(guid, StringComparison.OrdinalIgnoreCase);

    private static byte[] Assemble(string guid, IReadOnlyList<ReadOnlyMemory<byte>> chunks, MetadataLimits limits)
    {
        var mine = new List<(uint Offset, ReadOnlyMemory<byte> Data)>();
        uint? total = null;
        foreach (var chunk in chunks)
        {
            var span = chunk.Span;
            if (span.Length < ChunkHeader)
            {
                throw new MalformedFileException($"An extended XMP chunk holds {span.Length} bytes, less than its header.");
            }

            if (!BelongsTo(span, guid))
            {
                continue;
            }

            uint length = BinaryPrimitives.ReadUInt32BigEndian(span[32..]);
            if (total is { } known && known != length)
            {
                throw new MalformedFileException($"The extended XMP {guid} chunks disagree on its length.");
            }

            total = length;
            mine.Add((BinaryPrimitives.ReadUInt32BigEndian(span[36..]), chunk[ChunkHeader..]));
        }

        if (total is not { } size || mine.Count == 0)
        {
            throw new MalformedFileException($"The extended XMP {guid} has no chunks.");
        }

        if (size > limits.MaxBlockBytes)
        {
            throw new LimitExceededException(
                $"The extended XMP {guid} takes {size} bytes, more than the limit of {limits.MaxBlockBytes}."
            );
        }

        mine.Sort((a, b) => a.Offset.CompareTo(b.Offset));
        long expected = 0;
        foreach (var (offset, data) in mine)
        {
            if (offset != expected || offset + (long)data.Length > size)
            {
                throw new MalformedFileException($"The extended XMP {guid} has a chunk at offset {offset}, expected {expected}.");
            }

            expected += data.Length;
        }

        if (expected != size)
        {
            throw new MalformedFileException($"The extended XMP {guid} chunks hold {expected} of its {size} bytes.");
        }

        var extension = new byte[size];
        foreach (var (offset, data) in mine)
        {
            data.Span.CopyTo(extension.AsSpan((int)offset));
        }

        return extension;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "Adobe XMP Part 3 defines the extended XMP GUID as the MD5 of the extension; it is a check, not security."
    )]
    private static byte[] Md5(ReadOnlySpan<byte> bytes) => MD5.HashData(bytes);
}
