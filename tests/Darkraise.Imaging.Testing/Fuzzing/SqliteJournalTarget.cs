using System.Buffers.Binary;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;
using Darkraise.Data.Drivers.Sqlite.Wal;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>data-sqlite-journal</c> target: a selector byte, the database image's length as four bytes big-endian, the
/// database image, then the image of what is beside it, both held in memory. The selector's low two bits name it: a
/// rollback journal in TRUNCATE, PERSIST or DELETE mode (0 to 2), or a write-ahead log (3). The engine opens them
/// writable, which rolls a hot journal back or recovers the log; then it walks the database as
/// <see cref="SqliteFileTarget"/> does and commits a write transaction that changes page 1 and grows the file by a page.
/// A log is then checkpointed, read again beside a second commit, and copied and cut by the close. With bit 2 set the
/// target first seals the log: the header's checksum, and each frame's salts and checksum, are written anew, so that a
/// changed page number, page count or page gets past the checksums that would otherwise end the log there.
/// </summary>
public static class SqliteJournalTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger input returns before the reader.</summary>
    public const int MaxInputBytes = 1_048_576;

    private const int Limit = 1_048_576;

    internal const long MaxRequest = Limit;

    public static FuzzTarget Target { get; } =
        new(
            "data-sqlite-journal",
            [PostgresMessagesTarget.Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/SqliteJournalTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/SqliteFileTarget.cs",
                .. SqliteFileTarget.SharedSources,
            ],
            PostgresMessagesTarget.Budgets(MaxRequest),
            null,
            false,
            Run,
            e => e is DatabaseException
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length < 5 || input.Length - 5 > MaxInputBytes)
            return;
        uint length = BinaryPrimitives.ReadUInt32BigEndian(input.Span[1..]);
        if (length > input.Length - 5)
            return;
        int selector = input.Span[0] & 7;
        ReadOnlyMemory<byte> database = input.Slice(5, (int)length);
        ReadOnlyMemory<byte> journal = input[(5 + (int)length)..];
        // Every operation of the in-memory files completes at once, so the awaits below finish on the oracle's thread.
        RecoverAsync(database, journal, selector, context).AsTask().GetAwaiter().GetResult();
    }

    private static async ValueTask RecoverAsync(
        ReadOnlyMemory<byte> database,
        ReadOnlyMemory<byte> journal,
        int selector,
        FuzzContext context
    )
    {
        CancellationToken token = context.CancellationToken;
        bool log = (selector & 3) == 3;
        var fs = new FaultFileSystem();
        fs.AddFile("db", database.Span);
        fs.AddFile(log ? "db-wal" : "db-journal", selector == 7 ? Sealed(journal.Span) : journal.Span);
        PagerOptions pager = SqliteFileTarget.Options();
        var options = new SqliteEngineOptions
        {
            JournalMode = log ? JournalMode.Truncate : (JournalMode)(selector & 3),
            PageCachePages = pager.PageCachePages,
            Limits = pager.Limits,
        };
        await using SqliteDatabase db = await SqliteDatabase.OpenAsync(fs, "db", options, token);
        context.MarkIdentifyDone();
        using (ReadTransaction read = await db.BeginReadAsync(token))
            await SqliteFileTarget.WalkAsync(read, 8L * Math.Max(database.Length + journal.Length, 4096), token);
        await GrowAsync(db, token);
        if (!log)
            return;
        await db.CheckpointAsync(token);
        using ReadTransaction reader = await db.BeginReadAsync(token);
        await GrowAsync(db, token);
        for (uint page = 1; page <= Math.Min(reader.PageCount, 64); page++)
            await reader.GetPageAsync(page, token);
    }

    private static async ValueTask GrowAsync(SqliteDatabase db, CancellationToken token)
    {
        await using WriteTransaction write = await db.BeginWriteAsync(token);
        byte[] one = await write.GetWritablePageAsync(1, token);
        one[60] ^= 1;
        await write.AllocatePageAsync(token);
        await write.CommitAsync(token);
    }

    // The log with sound checksums over whatever its header and frames hold; unchanged when the header names no page
    // size a log can have.
    private static byte[] Sealed(ReadOnlySpan<byte> image)
    {
        byte[] log = image.ToArray();
        if (log.Length < WalHeader.Size)
            return log;
        int pageSize = BinaryPrimitives.ReadInt32BigEndian(log.AsSpan(8));
        if (pageSize is < 512 or > 65536 || !int.IsPow2(pageSize))
            return log;
        WalHeader header = WalHeader.First(pageSize);
        header.ToBytes().CopyTo(log, 0);
        WalChecksum running = header.Checksum;
        int size = WalFrame.Size(pageSize);
        for (int at = WalHeader.Size; at + size <= log.Length; at += size)
        {
            Span<byte> frame = log.AsSpan(at, size);
            uint page = BinaryPrimitives.ReadUInt32BigEndian(frame);
            uint pages = BinaryPrimitives.ReadUInt32BigEndian(frame[4..]);
            running = WalFrame.Write(frame, header, page, pages, frame[WalFrame.HeaderSize..], running);
        }
        return log;
    }
}
