using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.BTree;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Records;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.BTree.Trees;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;

namespace Darkraise.Tests.Data.Drivers.Sqlite.BTree;

// D9: the page holding the first lock byte is never allocated and never on the freelist, as the file grows past it and
// pages are freed and taken again; tested at a moved lock offset in memory, and past 1 GiB against the reference.
public sealed class LockBytePageTests
{
    [Fact]
    public async Task A_file_grown_past_the_lock_byte_page_never_uses_it()
    {
        const int PageSize = 512;
        const uint LockPage = 31;
        var fs = new FaultFileSystem();
        fs.AddFile("db", []);
        var options = new SqliteEngineOptions { NewPageSize = PageSize, LockOffset = (LockPage - 1) * PageSize };
        await using SqliteDatabase db = await OpenAsync(fs, options);

        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            uint root = await tx.CreateTableAsync(None);
            BTreeCursor schema = await BTreeCursor.OpenAsync(tx, 1, None);
            await schema.InsertAsync(1, TreeLifecycleTests.SchemaRow("table", "t", "t", root, "CREATE TABLE t(a, b)"), None);
            BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, root, None);
            for (long rowid = 1; rowid <= 800; rowid++)
                await cursor.InsertAsync(rowid, Row(rowid, new string('k', 60)), None);
            Assert.True(tx.PageCount > 2 * LockPage);
            await AssertSoundAsync(tx, "empty.db");
            while (await cursor.FirstAsync(None))
                await cursor.DeleteAsync(None);
            for (long rowid = 1; rowid <= 800; rowid++)
                await cursor.InsertAsync(rowid, Row(rowid, new string('m', 70)), None);
            await AssertSoundAsync(tx, "empty.db");
            await tx.CommitAsync(None);
        }

        byte[] image = fs.ReadFile("db")!;
        Assert.All(image.AsSpan((int)(LockPage - 1) * PageSize, PageSize).ToArray(), b => Assert.Equal(0, b));
    }

    // sqlite3 fills 64 KiB pages up to just below the lock byte at 1 GiB with zeroed blobs; the engine appends a row
    // whose overflow chain crosses the lock-byte page, and sqlite3 checks the file and reads the row.
    [Fact]
    [Trait("Category", ReferenceSqlite.Category)]
    public async Task A_file_grown_past_1_GiB_skips_the_lock_byte_page_for_the_reference()
    {
        _ = ReferenceSqlite.Executable;
        string folder = Path.Combine(Path.GetTempPath(), "sqlite-lockbyte-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string path = Path.Combine(folder, "big.db");
            const long Rest = 1_073_741_824L - 16 * 65_536 - 2 * 500_000_000;
            ReferenceSqlite.Result created = ReferenceSqlite.Run(
                path,
                "PRAGMA page_size=65536; CREATE TABLE t(x); INSERT INTO t VALUES (zeroblob(500000000));"
                    + $" INSERT INTO t VALUES (zeroblob(500000000)); INSERT INTO t VALUES (zeroblob({Rest}));"
            );
            Assert.True(created.ExitCode == 0, created.Error);

            await using (SqliteDatabase db = await SqliteDatabase.OpenAsync(path, new SqliteEngineOptions(), None))
            {
                await using WriteTransaction tx = await db.BeginWriteAsync(None);
                uint before = tx.PageCount;
                Assert.True(before < tx.LockBytePage);
                BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, 2, None);
                byte[] blob = new byte[20 * 65_536];
                new Random(5).NextBytes(blob);
                await cursor.InsertAsync(4, Record(SqliteValue.Blob(blob)), None);
                Assert.True(tx.PageCount > tx.LockBytePage);
                await tx.CommitAsync(None);
            }

            Assert.Equal("ok", ReferenceSqlite.Run(path, "PRAGMA integrity_check;").Output);
            Assert.Equal("1310720", ReferenceSqlite.Run(path, "SELECT length(x) FROM t WHERE rowid = 4;").Output);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
