using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts.Sfnt;

namespace Darkraise.Text.Fonts.Woff;

// Where a table lies in the file, and where in the unpacked font. It is compressed when it is shorter in the file.
internal readonly record struct WoffTable(uint Offset, uint StoredLength, TableRecord Record)
{
    public bool IsCompressed => StoredLength < Record.Length;
}

// A WOFF font (version 1): the tables of one sfnt font, each compressed alone or stored as it is. Its blocks must follow
// one another without a gap or an overlap, as the format demands of a reader; the metadata and private blocks are not read.
internal static class WoffFile
{
    private const int HeaderBytes = 44;
    private const int EntryBytes = 20;
    private const int SfntHeaderBytes = 12;
    private const int SfntRecordBytes = 16;

    // Deflate cannot expand by more than 258 bytes per 2 bits.
    private const int MaxDeflateRatio = 1_032;

    public static bool IsWoff(ReadOnlySpan<byte> start) => start.StartsWith("wOFF"u8);

    // Unpacks every table, for a font that is kept.
    public static SfntDirectory Load(FontBytes file, LoadContext context)
    {
        WoffTable[] tables = ReadTables(file, context.Limits);
        return Directory(new WoffFontBytes(file, tables, context).Unpack(), tables);
    }

    // Unpacks each table when it is read, for a font that is only described.
    public static SfntDirectory Open(FontBytes file, LoadContext context)
    {
        WoffTable[] tables = ReadTables(file, context.Limits);
        return Directory(new WoffFontBytes(file, tables, context), tables);
    }

    private static SfntDirectory Directory(FontBytes bytes, WoffTable[] tables) =>
        SfntDirectory.FromTables(bytes, [.. tables.Select(table => table.Record)]);

    private static WoffTable[] ReadTables(FontBytes file, FontLimits limits)
    {
        var header = new FontReader(file.Read(0, HeaderBytes, "WOFF header").Span, "WOFF header");
        header.Skip(4);
        uint flavor = header.ReadUInt32();
        uint length = header.ReadUInt32();
        int count = header.ReadUInt16();
        int reserved = header.ReadUInt16();
        uint unpackedLength = header.ReadUInt32();
        header.Skip(4);
        (uint Offset, uint Length) metadata = (header.ReadUInt32(), header.ReadUInt32());
        header.Skip(4);
        (uint Offset, uint Length) privateData = (header.ReadUInt32(), header.ReadUInt32());
        if (!SfntTag.IsFace(flavor))
        {
            throw new UnsupportedFormatException($"The WOFF font holds a font with the signature 0x{flavor:X8}.");
        }

        if (length != file.Length || reserved != 0 || count == 0)
        {
            throw new MalformedFileException(
                $"The WOFF header declares {length} bytes and {count} tables in a {file.Length}-byte font."
            );
        }

        if (count > limits.MaxTables)
        {
            throw new ImageLimitExceededException($"The WOFF font has {count} tables; the limit is {limits.MaxTables}.");
        }

        var entries = new FontReader(
            file.Read(HeaderBytes, count * EntryBytes, "WOFF table directory").Span,
            "WOFF table directory"
        );
        WoffTable[] tables = AllocationHook.Allocate<WoffTable>(count);
        long sfntLength = SfntHeaderBytes + (count * SfntRecordBytes);
        long start = 0;
        for (int i = 0; i < tables.Length; i++)
        {
            uint tag = entries.ReadUInt32();
            uint offset = entries.ReadUInt32();
            uint storedLength = entries.ReadUInt32();
            uint tableLength = entries.ReadUInt32();
            entries.Skip(4);
            if (storedLength > tableLength || tableLength > (long)storedLength * MaxDeflateRatio)
            {
                throw new MalformedFileException(
                    $"The WOFF font's {SfntTag.ToText(tag)} table cannot unpack from {storedLength} bytes to {tableLength}."
                );
            }

            tables[i] = new WoffTable(offset, storedLength, new TableRecord(tag, (uint)start, tableLength));
            start += tableLength;
            sfntLength += Padded(tableLength);
        }

        if (sfntLength != unpackedLength)
        {
            throw new MalformedFileException(
                $"The WOFF header declares {unpackedLength} unpacked bytes, which its tables do not add up to."
            );
        }

        CheckBlocks(file.Length, HeaderBytes + (count * EntryBytes), tables, metadata, privateData);
        return tables;
    }

    private static void CheckBlocks(
        long fileLength,
        long directoryEnd,
        WoffTable[] tables,
        (uint Offset, uint Length) metadata,
        (uint Offset, uint Length) privateData
    )
    {
        long end = directoryEnd;
        foreach (WoffTable table in tables.OrderBy(table => table.Offset).ThenBy(table => table.StoredLength))
        {
            Follow((table.Offset, table.StoredLength), $"{SfntTag.ToText(table.Record.Tag)} table");
            // Every table is padded, the last one too.
            end = Padded(end);
        }

        if (metadata != default)
        {
            Follow(metadata, "metadata");
        }

        if (privateData != default)
        {
            Follow(privateData, "private data");
        }

        if (fileLength != end && fileLength != Padded(end))
        {
            throw new MalformedFileException($"The WOFF font has {fileLength} bytes; its blocks end at {end}.");
        }

        void Follow((uint Offset, uint Length) block, string name)
        {
            if (block.Offset != Padded(end))
            {
                throw new MalformedFileException(
                    $"The WOFF font's {name} lies at {block.Offset}; the block before it ends at {end}."
                );
            }

            end = (long)block.Offset + block.Length;
        }
    }

    private static long Padded(long length) => (length + 3) & ~3L;
}
