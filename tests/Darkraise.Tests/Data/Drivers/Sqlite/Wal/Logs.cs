using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;
using Darkraise.Data.Drivers.Sqlite.Wal;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Wal;

// Shared steps of the write-ahead log tests: engines in WAL mode over FaultFileSystem copies of a nine-page fixture,
// commits that mark pages, and the database as a read transaction sees it.
internal static class Logs
{
    public const int PageSize = 4096;
    public const int Frame = PageSize + WalFrame.HeaderSize;

    // Every loss pattern a crash test runs under when the log file existed before the transaction.
    public static TheoryData<int> Patterns => [.. Enum.GetValues<LossPattern>().Select(pattern => (int)pattern)];

    public static async Task<SqliteDatabase> OpenWalAsync(SqliteFileSystem fs, SqliteEngineOptions? options = null)
    {
        SqliteDatabase db = await OpenAsync(fs, options);
        await db.SwitchToWalAsync(None);
        return db;
    }

    // One commit that fills each page with its mark.
    public static async Task CommitAsync(SqliteDatabase db, params (uint Page, byte Mark)[] marks)
    {
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        foreach ((uint page, byte mark) in marks)
            await MarkAsync(tx, page, mark);
        await tx.CommitAsync(None);
    }

    public static async Task<byte> MarkOfAsync(IPageSource source, uint page) =>
        (await source.GetPageAsync(page, None))[DatabaseHeader.Size];

    // Every page a read sees, in order: the database's logical state, wherever its pages are.
    public static async Task<byte[]> ImageAsync(IPageSource source)
    {
        var image = new MemoryStream();
        for (uint page = 1; page <= source.PageCount; page++)
            image.Write(await source.GetPageAsync(page, None));
        return image.ToArray();
    }

    public static async Task<byte[]> ImageAsync(SqliteDatabase db)
    {
        using ReadTransaction read = await db.BeginReadAsync(None);
        return await ImageAsync(read);
    }

    public static async Task<byte[]> ReopenedImageAsync(FaultFileSystem fs, SqliteEngineOptions? options = null)
    {
        await using SqliteDatabase db = await OpenAsync(fs, options);
        return await ImageAsync(db);
    }

    // The image without what a switch of modes changes: the version bytes, the change counter, the count it is valid
    // for, and the page count that a commit states.
    public static byte[] WithoutVersions(byte[] image)
    {
        byte[] copy = [.. image];
        copy.AsSpan(DatabaseHeader.WriteVersionOffset, 2).Clear();
        copy.AsSpan(24, 8).Clear();
        copy.AsSpan(92, 8).Clear();
        return copy;
    }

    public static (byte Write, byte Read) Versions(FaultFileSystem fs)
    {
        byte[] image = fs.ReadFile("db")!;
        return (image[DatabaseHeader.WriteVersionOffset], image[DatabaseHeader.ReadVersionOffset]);
    }

    public static async Task<ScannedLog> ScanAsync(FaultFileSystem fs, string path = "db-wal")
    {
        var copy = new FaultFileSystem();
        copy.AddFile(path, fs.ReadFile(path)!);
        SqliteFile file = await copy.OpenAsync(path, SqliteOpenMode.ReadOnly, None);
        return await ScannedLog.ReadAsync(file, verify: false, None);
    }
}
