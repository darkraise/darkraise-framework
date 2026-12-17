// Origin: https://github.com/google/woff2/blob/v1.0.3/src/woff2_dec.cc
// Version: woff2 1.0.3, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Numerics;
using Darkraise.Text.Fonts.Sfnt;

namespace Darkraise.Text.Fonts.Woff;

// The checksum in head covers the whole font file, so it changes with the tables that were rebuilt. It is worked out for
// a file that holds the directories and then each face's tables in tag order, each once, as Google's decoder writes it.
internal sealed class Woff2Checksum(Woff2Directory directory)
{
    private const int AdjustmentOffset = 8;
    private const int CollectionHeaderBytes = 12;
    private const int SignatureFieldBytes = 12;
    private const int FaceHeaderBytes = 12;
    private const int RecordBytes = 16;
    private const uint Whole = 0xB1B0AFBA;

    private readonly Dictionary<TableRecord, (uint Sum, uint Offset)> _tables = [];
    private long _end =
        directory.Faces.Sum(face => (long)FaceHeaderBytes + (RecordBytes * face.Tables.Length))
        + (directory.IsCollection ? CollectionHeaderBytes + (4L * directory.Faces.Length) : 0)
        + (directory.CollectionVersion == 0x00020000 ? SignatureFieldBytes : 0);

    // Faces are taken in order, and of a head table that several share the last one's checksum stays.
    public void Adjust(Woff2Face face, SfntDirectory tables, byte[] head, bool isGlyfRebuilt, CancellationToken cancellationToken)
    {
        if (head.Length < AdjustmentOffset + 4)
        {
            return;
        }

        Span<byte> adjustment = head.AsSpan(AdjustmentOffset, 4);
        adjustment.Clear();
        uint sum = SumHeader(face.Flavor, tables.Records.Length);
        foreach (TableRecord record in tables.Records)
        {
            cancellationToken.ThrowIfCancellationRequested();
            (uint tableSum, uint offset) = Place(record, tables);
            // The two are rebuilt together.
            if (record.Tag == SfntTag.Glyf && isGlyfRebuilt)
            {
                Place(tables.Require(SfntTag.Loca), tables);
            }

            // Its record repeats the checksum.
            sum += tableSum + record.Tag + tableSum + offset + record.Length;
        }

        BinaryPrimitives.WriteUInt32BigEndian(adjustment, Whole - sum);
    }

    private (uint Sum, uint Offset) Place(TableRecord record, SfntDirectory tables)
    {
        if (!_tables.TryGetValue(record, out (uint Sum, uint Offset) placed))
        {
            placed = (Sum(tables.Data(record).Span), (uint)_end);
            _tables.Add(record, placed);
            _end = WoffLayout.Padded(_end + record.Length);
        }

        return placed;
    }

    private static uint SumHeader(uint flavor, int tables)
    {
        int selector = BitOperations.Log2((uint)tables);
        int range = 16 << selector;
        Span<byte> header = stackalloc byte[FaceHeaderBytes];
        BinaryPrimitives.WriteUInt32BigEndian(header, flavor);
        BinaryPrimitives.WriteUInt16BigEndian(header[4..], (ushort)tables);
        BinaryPrimitives.WriteUInt16BigEndian(header[6..], (ushort)range);
        BinaryPrimitives.WriteUInt16BigEndian(header[8..], (ushort)selector);
        BinaryPrimitives.WriteUInt16BigEndian(header[10..], (ushort)((16 * tables) - range));
        return Sum(header);
    }

    // The sum of the big-endian words, the last one filled up with zeros.
    private static uint Sum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        for (; data.Length >= 4; data = data[4..])
        {
            sum += BinaryPrimitives.ReadUInt32BigEndian(data);
        }

        Span<byte> last = stackalloc byte[4];
        last.Clear();
        data.CopyTo(last);
        return sum + BinaryPrimitives.ReadUInt32BigEndian(last);
    }
}
