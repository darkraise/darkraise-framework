// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/lib.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Text.Fonts.Sfnt;

internal readonly record struct TableRecord(uint Tag, uint Offset, uint Length);

// One face's table directory. Every record lies inside the file and no tag repeats; the records are kept in tag order,
// which the file promises but does not always keep.
internal sealed class SfntDirectory
{
    private const int HeaderBytes = 12;
    private const int RecordBytes = 16;

    private readonly FontBytes _bytes;
    private readonly TableRecord[] _records;

    private SfntDirectory(FontBytes bytes, TableRecord[] records)
    {
        _bytes = bytes;
        _records = records;
    }

    public ReadOnlySpan<TableRecord> Records => _records;

    // The directory of every face: one for a plain font, and one per member of a collection.
    public static SfntDirectory[] ReadAll(FontBytes bytes, FontLimits limits, CancellationToken cancellationToken)
    {
        uint signature = bytes.Length < 4 ? 0 : BinaryPrimitives.ReadUInt32BigEndian(bytes.Read(0, 4, "signature").Span);
        if (SfntTag.IsFace(signature))
        {
            return [Read(bytes, 0, limits)];
        }

        if (signature != SfntTag.Collection)
        {
            throw new UnsupportedFormatException("The data does not start with a font signature this module reads.");
        }

        var header = new FontReader(bytes.Read(0, HeaderBytes, "collection header").Span, "collection header");
        header.Skip(4);
        ushort major = header.ReadUInt16();
        header.Skip(2);
        uint count = header.ReadUInt32();
        if (major is not (1 or 2))
        {
            throw new UnsupportedFormatException($"The font collection has version {major}; versions 1 and 2 are read.");
        }

        if (count == 0)
        {
            throw new MalformedFileException("The font collection holds no face.");
        }

        if (count > limits.MaxFaces)
        {
            throw new ImageLimitExceededException($"The font collection holds {count} faces; the limit is {limits.MaxFaces}.");
        }

        var offsets = new FontReader(bytes.Read(HeaderBytes, 4L * count, "collection offsets").Span, "collection offsets");
        var faces = new SfntDirectory[count];
        for (int i = 0; i < faces.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            faces[i] = Read(bytes, offsets.ReadUInt32(), limits);
        }

        return faces;
    }

    // One face's directory from its records, each of which lies inside `bytes`.
    public static SfntDirectory FromTables(FontBytes bytes, TableRecord[] records)
    {
        records.AsSpan().Sort(static (a, b) => a.Tag.CompareTo(b.Tag));
        for (int i = 1; i < records.Length; i++)
        {
            if (records[i].Tag == records[i - 1].Tag)
            {
                throw new MalformedFileException($"The font has two {SfntTag.ToText(records[i].Tag)} tables.");
            }
        }

        return new SfntDirectory(bytes, records);
    }

    public bool TryGet(uint tag, out TableRecord record)
    {
        int low = 0;
        int high = _records.Length - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            record = _records[middle];
            if (record.Tag == tag)
            {
                return true;
            }

            if (record.Tag < tag)
            {
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        record = default;
        return false;
    }

    public bool Has(uint tag) => TryGet(tag, out _);

    public ReadOnlyMemory<byte> Data(TableRecord record) =>
        _bytes.Read(record.Offset, record.Length, $"{SfntTag.ToText(record.Tag)} table");

    // Only the first bytes of a table, for a reader that fetches what it needs.
    public ReadOnlyMemory<byte> Start(TableRecord record, int count) =>
        _bytes.Read(record.Offset, Math.Min(record.Length, count), $"{SfntTag.ToText(record.Tag)} table");

    public TableRecord Require(uint tag) =>
        TryGet(tag, out TableRecord record)
            ? record
            : throw new MalformedFileException($"The font has no {SfntTag.ToText(tag)} table.");

    private static SfntDirectory Read(FontBytes bytes, long offset, FontLimits limits)
    {
        var header = new FontReader(bytes.Read(offset, HeaderBytes, "font header").Span, "font header");
        uint signature = header.ReadUInt32();
        if (!SfntTag.IsFace(signature))
        {
            throw new MalformedFileException($"The font header at {offset} has the signature 0x{signature:X8}.");
        }

        int count = header.ReadUInt16();
        if (count > limits.MaxTables)
        {
            throw new ImageLimitExceededException($"The font has {count} tables; the limit is {limits.MaxTables}.");
        }

        ReadOnlyMemory<byte> entries = bytes.Read(offset + HeaderBytes, (long)count * RecordBytes, "table directory");
        TableRecord[] records = AllocationHook.Allocate<TableRecord>(count);
        var reader = new FontReader(entries.Span, "table directory");
        for (int i = 0; i < records.Length; i++)
        {
            uint tag = reader.ReadUInt32();
            reader.Skip(4);
            var record = new TableRecord(tag, reader.ReadUInt32(), reader.ReadUInt32());
            if ((long)record.Offset + record.Length > bytes.Length)
            {
                throw new MalformedFileException(
                    $"The {SfntTag.ToText(tag)} table at {record.Offset} needs {record.Length} bytes, past the end of the "
                        + $"{bytes.Length}-byte font."
                );
            }

            records[i] = record;
        }

        return FromTables(bytes, records);
    }
}
