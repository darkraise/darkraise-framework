using System.Buffers.Binary;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>data-sqlite-journal</c> target: a selector byte, the database image's length as four bytes big-endian, the
/// database image, then a rollback journal image, both held in memory. The engine opens them writable, which rolls a
/// hot journal back; then it walks the database as <see cref="SqliteFileTarget"/> does and commits a write transaction
/// that changes page 1 and grows the file by a page, in the journal mode the selector names (its value modulo three:
/// TRUNCATE, PERSIST, DELETE).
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
        var mode = (JournalMode)(input.Span[0] % 3);
        ReadOnlyMemory<byte> database = input.Slice(5, (int)length);
        ReadOnlyMemory<byte> journal = input[(5 + (int)length)..];
        // Every operation of the in-memory files completes at once, so the awaits below finish on the oracle's thread.
        RecoverAsync(database, journal, mode, context).AsTask().GetAwaiter().GetResult();
    }

    private static async ValueTask RecoverAsync(
        ReadOnlyMemory<byte> database,
        ReadOnlyMemory<byte> journal,
        JournalMode mode,
        FuzzContext context
    )
    {
        CancellationToken token = context.CancellationToken;
        var fs = new FaultFileSystem();
        fs.AddFile("db", database.Span);
        fs.AddFile("db-journal", journal.Span);
        PagerOptions pager = SqliteFileTarget.Options();
        var options = new SqliteEngineOptions
        {
            JournalMode = mode,
            PageCachePages = pager.PageCachePages,
            Limits = pager.Limits,
        };
        await using SqliteDatabase db = await SqliteDatabase.OpenAsync(fs, "db", options, token);
        context.MarkIdentifyDone();
        using (ReadTransaction read = await db.BeginReadAsync(token))
            await SqliteFileTarget.WalkAsync(read.Store, 8L * Math.Max(database.Length + journal.Length, 4096), token);
        await using WriteTransaction write = await db.BeginWriteAsync(token);
        byte[] one = await write.GetWritablePageAsync(1, token);
        one[60] ^= 1;
        await write.AllocatePageAsync(token);
        await write.CommitAsync(token);
    }
}
