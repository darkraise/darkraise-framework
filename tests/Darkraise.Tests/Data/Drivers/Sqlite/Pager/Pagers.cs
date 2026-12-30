using System.Buffers.Binary;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Pager;

// Shared steps of the pager tests: engines over FaultFileSystem copies of the fixtures, page marks and trace lines.
internal static class Pagers
{
    public static readonly CancellationToken None = CancellationToken.None;

    public static SqliteEngineOptions Options(JournalMode mode = JournalMode.Truncate, int cachePages = 2_000) =>
        new() { JournalMode = mode, PageCachePages = cachePages };

    public static FaultFileSystem Fixture(string name = "page-4096.db", LockScope scope = LockScope.Handle)
    {
        var fs = new FaultFileSystem(scope);
        fs.AddFile("db", SqliteFixtures.Bytes(name));
        return fs;
    }

    public static Task<SqliteDatabase> OpenAsync(SqliteFileSystem fs, SqliteEngineOptions? options = null) =>
        SqliteDatabase.OpenAsync(fs, "db", options ?? Options(), None).AsTask();

    // Fills a page past its first 100 bytes, which on page 1 hold the database header, then reaches a spill point.
    public static async Task MarkAsync(WriteTransaction transaction, uint page, byte mark)
    {
        byte[] data = await transaction.GetWritablePageAsync(page, None);
        data.AsSpan(DatabaseHeader.Size).Fill(mark);
        await transaction.SpillIfNeededAsync(None);
    }

    public static byte Mark(byte[] image, int pageSize, uint page) => image[(page - 1) * pageSize + DatabaseHeader.Size];

    public static uint ChangeCounter(byte[] image) => BinaryPrimitives.ReadUInt32BigEndian(image.AsSpan(24));

    public static uint StatedPages(byte[] image) => BinaryPrimitives.ReadUInt32BigEndian(image.AsSpan(28));

    public static uint ValidFor(byte[] image) => BinaryPrimitives.ReadUInt32BigEndian(image.AsSpan(92));

    public static string Line(FaultFileSystem.FileOperation op) =>
        op.Kind switch
        {
            FileOperationKind.Write => $"Write {op.Path} @{op.Offset}+{op.Data!.Length}",
            FileOperationKind.Truncate => $"Truncate {op.Path} {op.Offset}",
            _ => $"{op.Kind} {op.Path}",
        };

    public static List<string> TraceFrom(FaultFileSystem fs, int start) =>
        [.. fs.Trace.Where(op => op.Index >= start).Select(Line)];
}
