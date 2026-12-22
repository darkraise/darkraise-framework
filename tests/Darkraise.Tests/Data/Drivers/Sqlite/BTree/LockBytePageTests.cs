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
    [Theory]
    [InlineData((int)JournalMode.Truncate)]
    [InlineData((int)JournalMode.Persist)]
    [InlineData((int)JournalMode.Delete)]
    [InlineData(null)]
    public async Task A_file_grown_past_the_lock_byte_page_never_uses_it(int? mode)
    {
        const int PageSize = 512;
        const uint LockPage = 31;
        var fs = new FaultFileSystem();
        fs.AddFile("db", []);
        var options = new SqliteEngineOptions
        {
            NewPageSize = PageSize,
            LockOffset = (LockPage - 1) * PageSize,
            JournalMode = (JournalMode)(mode ?? 0),
        };
        await using SqliteDatabase db = await OpenAsync(fs, options);
        if (mode is null)
            await db.SwitchToWalAsync(None);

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

        if (mode is null)
        {
            // Recovered from the log alone, before any checkpoint has grown the file.
            var crashed = fs.Crash(fs.Operations, LossPattern.DropUnsynced, seed: 0, inFlightFrom: fs.Operations);
            Assert.True(crashed.ReadFile("db")!.Length < LockPage * PageSize);
            await using SqliteDatabase recovered = await OpenAsync(crashed, options);
            using ReadTransaction read = await recovered.BeginReadAsync(None);
            await AssertSoundAsync(read, "empty.db");
            await db.CheckpointAsync(None);
        }
        byte[] image = fs.ReadFile("db")!;
        Assert.All(image.AsSpan((int)(LockPage - 1) * PageSize, PageSize).ToArray(), b => Assert.Equal(0, b));
    }

    // sqlite3 fills 64 KiB pages up to just below the lock byte at 1 GiB with zeroed blobs; the engine appends a row
    // whose overflow chain crosses the lock-byte page, and sqlite3 checks the file and reads the row. Each mode starts from
    // that file, put back by restoring its length and the pages the row changes: page 1, the root and its last leaf.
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

            var original = new Dictionary<uint, byte[]>();
            long length = new FileInfo(path).Length;
            await using (FileStream file = File.OpenRead(path))
            {
                foreach (uint page in (uint[])[1, 2])
                    original[page] = await ReadPageAsync(file, page);
                Assert.Equal(BTreePage.TableInterior, original[2][0]);
                uint leaf = SqliteFixtures.ReadUInt32(original[2], 8);
                original[leaf] = await ReadPageAsync(file, leaf);
            }
            foreach (JournalMode? mode in (JournalMode?[])[JournalMode.Truncate, JournalMode.Persist, JournalMode.Delete, null])
            {
                var options = new SqliteEngineOptions { JournalMode = mode ?? default };
                await using (SqliteDatabase db = await SqliteDatabase.OpenAsync(path, options, None))
                {
                    if (mode is null)
                        await db.SwitchToWalAsync(None);
                    await using WriteTransaction tx = await db.BeginWriteAsync(None);
                    Assert.True(tx.PageCount < tx.LockBytePage);
                    BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, 2, None);
                    byte[] blob = new byte[20 * 65_536];
                    new Random(5).NextBytes(blob);
                    await cursor.InsertAsync(4, Record(SqliteValue.Blob(blob)), None);
                    Assert.True(tx.PageCount > tx.LockBytePage);
                    await tx.CommitAsync(None);
                }

                Assert.Equal("ok", ReferenceSqlite.Run(path, "PRAGMA integrity_check;").Output);
                Assert.Equal("1310720", ReferenceSqlite.Run(path, "SELECT length(x) FROM t WHERE rowid = 4;").Output);

                foreach (string left in Directory.EnumerateFiles(folder, "big.db-*"))
                    File.Delete(left);
                await using FileStream restored = File.OpenWrite(path);
                foreach ((uint page, byte[] content) in original)
                {
                    restored.Position = (page - 1) * 65_536L;
                    await restored.WriteAsync(content, None);
                }
                restored.SetLength(length);
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static async Task<byte[]> ReadPageAsync(FileStream file, uint page)
    {
        byte[] content = new byte[65_536];
        file.Position = (page - 1) * 65_536L;
        await file.ReadExactlyAsync(content, None);
        return content;
    }
}
