using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Records;

namespace Darkraise.Data.Drivers.Sqlite.Pager;

// The first 100 bytes of a database file (fileformat2 §1.3), checked as SQLite checks them when it opens a file.
[Experimental("DRDATA001")]
internal sealed record DatabaseHeader
{
    public const int Size = 100;

    // Both are 2 in WAL mode and 1 with a rollback journal.
    public const int WriteVersionOffset = 18;
    public const int ReadVersionOffset = 19;

    // SQLite needs room for four cells on a page, so a page keeps at least this many usable bytes.
    public const int MinUsableSize = 480;

    private static ReadOnlySpan<byte> Magic => "SQLite format 3\0"u8;

    public required int PageSize { get; init; }

    public required int ReservedBytes { get; init; }

    public int UsableSize => PageSize - ReservedBytes;

    public required byte WriteVersion { get; init; }

    public required byte ReadVersion { get; init; }

    public required uint ChangeCounter { get; init; }

    // The page count the header states, trusted only when VersionValidFor equals ChangeCounter and it is not zero.
    public required uint StatedPageCount { get; init; }

    public required uint FirstFreelistTrunk { get; init; }

    public required uint FreelistCount { get; init; }

    public required uint SchemaCookie { get; init; }

    public required uint SchemaFormat { get; init; }

    public required uint LargestRootPage { get; init; }

    public required SqliteTextEncoding TextEncoding { get; init; }

    public required uint UserVersion { get; init; }

    public required bool IncrementalVacuum { get; init; }

    public required uint ApplicationId { get; init; }

    public required uint VersionValidFor { get; init; }

    public required uint SqliteVersion { get; init; }

    public bool IsAutoVacuum => LargestRootPage != 0;

    public bool HasValidPageCount => StatedPageCount != 0 && VersionValidFor == ChangeCounter;

    public static DatabaseHeader Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < Size || !bytes[..Magic.Length].SequenceEqual(Magic))
            throw SqliteFormat.Malformed("it is not a database file");
        int pageSize = BinaryPrimitives.ReadUInt16BigEndian(bytes[16..]);
        if (pageSize == 1)
            pageSize = 65536;
        if (pageSize < 512 || !int.IsPow2(pageSize))
            throw SqliteFormat.Malformed("the page size is invalid");
        int reserved = bytes[20];
        if (pageSize - reserved < MinUsableSize)
            throw SqliteFormat.Malformed("the reserved bytes leave too small a page");
        if (bytes[21] != 64 || bytes[22] != 32 || bytes[23] != 32)
            throw SqliteFormat.Malformed("the payload fractions are invalid");
        if (bytes[ReadVersionOffset] > 2)
            throw SqliteFormat.Malformed("the file format version is unsupported");
        uint schemaFormat = Read(bytes, 44);
        if (schemaFormat > 4)
            throw SqliteFormat.Malformed("the schema format is unsupported");
        uint encoding = Read(bytes, 56);
        if (encoding > 3)
            throw SqliteFormat.Malformed("the text encoding is invalid");
        return new DatabaseHeader
        {
            PageSize = pageSize,
            ReservedBytes = reserved,
            WriteVersion = bytes[WriteVersionOffset],
            ReadVersion = bytes[ReadVersionOffset],
            ChangeCounter = Read(bytes, 24),
            StatedPageCount = Read(bytes, 28),
            FirstFreelistTrunk = Read(bytes, 32),
            FreelistCount = Read(bytes, 36),
            SchemaCookie = Read(bytes, 40),
            SchemaFormat = schemaFormat,
            LargestRootPage = Read(bytes, 52),
            TextEncoding = encoding == 0 ? SqliteTextEncoding.Utf8 : (SqliteTextEncoding)encoding,
            UserVersion = Read(bytes, 60),
            IncrementalVacuum = Read(bytes, 64) != 0,
            ApplicationId = Read(bytes, 68),
            VersionValidFor = Read(bytes, 92),
            SqliteVersion = Read(bytes, 96),
        };
    }

    // The header of a file not written yet: SQLite builds page 1 in memory until the first commit.
    public static DatabaseHeader ForNewFile(int pageSize) =>
        new()
        {
            PageSize = pageSize,
            ReservedBytes = 0,
            WriteVersion = 1,
            ReadVersion = 1,
            ChangeCounter = 0,
            StatedPageCount = 0,
            FirstFreelistTrunk = 0,
            FreelistCount = 0,
            SchemaCookie = 0,
            SchemaFormat = 4,
            LargestRootPage = 0,
            TextEncoding = SqliteTextEncoding.Utf8,
            UserVersion = 0,
            IncrementalVacuum = false,
            ApplicationId = 0,
            VersionValidFor = 0,
            SqliteVersion = 0,
        };

    public void WriteTo(Span<byte> bytes)
    {
        bytes[..Size].Clear();
        Magic.CopyTo(bytes);
        BinaryPrimitives.WriteUInt16BigEndian(bytes[16..], (ushort)(PageSize == 65536 ? 1 : PageSize));
        bytes[WriteVersionOffset] = WriteVersion;
        bytes[ReadVersionOffset] = ReadVersion;
        bytes[20] = (byte)ReservedBytes;
        bytes[21] = 64;
        bytes[22] = 32;
        bytes[23] = 32;
        Write(bytes, 24, ChangeCounter);
        Write(bytes, 28, StatedPageCount);
        Write(bytes, 32, FirstFreelistTrunk);
        Write(bytes, 36, FreelistCount);
        Write(bytes, 40, SchemaCookie);
        Write(bytes, 44, SchemaFormat);
        Write(bytes, 52, LargestRootPage);
        Write(bytes, 56, (uint)TextEncoding);
        Write(bytes, 60, UserVersion);
        Write(bytes, 64, IncrementalVacuum ? 1u : 0u);
        Write(bytes, 68, ApplicationId);
        Write(bytes, 92, VersionValidFor);
        Write(bytes, 96, SqliteVersion);
    }

    private static uint Read(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt32BigEndian(bytes[offset..]);

    private static void Write(Span<byte> bytes, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32BigEndian(bytes[offset..], value);
}
