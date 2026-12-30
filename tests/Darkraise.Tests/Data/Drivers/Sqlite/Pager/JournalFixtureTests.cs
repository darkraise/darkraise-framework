using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;
using static Darkraise.Tests.Data.Drivers.Sqlite.Wal.Logs;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Pager;

// A1 and D5 on files native SQLite left: each journal fixture opens to the rows Python read after its own recovery
// (the reading tests compare them cell for cell through SqliteFixtures.OpenAsync); here, what recovery does to the files.
public sealed class JournalFixtureTests
{
    private static readonly string[] Cold = ["zero-length-journal.db", "zeroed-header-journal.db"];

    public static TheoryData<string> Journals => [.. SqliteFixtures.Names.Where(SqliteFixtures.HasJournal)];

    public static TheoryData<string> Hot =>
        [.. SqliteFixtures.Names.Where(n => SqliteFixtures.HasJournal(n) && !Cold.Contains(n))];

    [Theory]
    [MemberData(nameof(Journals))]
    public async Task Opening_leaves_the_journal_cold_and_the_database_sound(string name)
    {
        FaultFileSystem fs = SqliteFixtures.FileSystem(name);
        byte[] original = SqliteFixtures.Bytes(name);

        await using (SqliteDatabase db = await OpenAsync(fs))
        {
            Assert.False(await RollbackJournal.IsHotAsync(fs, "db-journal", None));
            var report = await IntegrityCheck.RunAsync(db.Engine.Store, SqliteFixtures.Shapes(name), None);
            Assert.Empty(report.Problems);
        }

        bool rolledBack = !Cold.Contains(name) && name != "super-journal-missing.db";
        Assert.Equal(rolledBack, !original.AsSpan().SequenceEqual(fs.ReadFile("db")));
    }

    [Theory]
    [MemberData(nameof(Journals))]
    public async Task A_cold_journal_costs_no_write_at_open(string name)
    {
        FaultFileSystem fs = SqliteFixtures.FileSystem(name);
        await using SqliteDatabase db = await OpenAsync(fs);
        Assert.Equal(Cold.Contains(name), fs.Trace.Count == 0);
    }

    [Theory]
    [MemberData(nameof(Hot))]
    public async Task A_read_only_open_refuses_a_hot_journal(string name)
    {
        FaultFileSystem fs = SqliteFixtures.FileSystem(name);
        await Assert.ThrowsAsync<DatabaseProtocolException>(() => OpenAsync(fs, Options() with { ReadOnly = true }));
        Assert.Empty(fs.Trace);
    }

    [Fact]
    public async Task A_super_journal_that_is_empty_counts_as_gone()
    {
        FaultFileSystem fs = new();
        fs.AddFile("db", SqliteFixtures.Bytes("super-journal-present.db"));
        fs.AddFile("db-journal", SqliteFixtures.Bytes("super-journal-present.db-journal"));
        fs.AddFile("super-journal-present.db-super", []);

        await using (await OpenAsync(fs)) { }

        Assert.Equal(SqliteFixtures.Bytes("super-journal-present.db"), fs.ReadFile("db"));
    }

    // SQLite's hasHotJournal: a journal beside a database with no pages belongs to a deleted database of that name.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_hot_journal_beside_a_database_without_pages_is_emptied_not_played_back(bool exists)
    {
        FaultFileSystem fs = new();
        if (exists)
            fs.AddFile("db", []);
        fs.AddFile("db-journal", SqliteFixtures.Bytes("hot-spilled.db-journal"));

        await using SqliteDatabase db = await OpenAsync(fs);

        Assert.Equal(0u, db.Engine.Store.PageCount);
        Assert.Empty(fs.ReadFile("db")!);
        Assert.Empty(fs.ReadFile("db-journal")!);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_read_only_open_of_a_database_without_pages_ignores_a_hot_journal(bool asked)
    {
        FaultFileSystem fs = new();
        fs.AddFile("db", []);
        fs.AddFile("db-journal", SqliteFixtures.Bytes("hot-spilled.db-journal"));
        if (!asked)
            fs.Fail(fs.Operations, FaultKind.AccessDenied);

        await using SqliteDatabase db = await OpenAsync(fs, Options() with { ReadOnly = asked });

        Assert.True(db.Engine.Storage.IsReadOnly);
        for (int i = 0; i < 2; i++)
        {
            using ReadTransaction read = await db.BeginReadAsync(None);
            Assert.Equal(0u, read.PageCount);
        }
        await using (SqliteDatabase again = await OpenAsync(fs, Options() with { ReadOnly = true }))
        using (ReadTransaction read = await again.BeginReadAsync(None))
            Assert.Equal(0u, read.PageCount);
        Assert.Empty(fs.Trace);
    }

    // The journal stops being ignored once the database has pages: then it is one another process wrote meanwhile.
    [Fact]
    public async Task A_read_only_engine_finds_a_hot_journal_once_the_database_has_pages()
    {
        FaultFileSystem fs = new();
        fs.AddFile("db", []);
        fs.AddFile("db-journal", SqliteFixtures.Bytes("hot-spilled.db-journal"));
        await using SqliteDatabase db = await OpenAsync(fs, Options() with { ReadOnly = true });
        using (SqliteFile other = await fs.OpenAsync("db", SqliteOpenMode.ReadWrite, None))
            await other.WriteAsync(4096, new byte[4096], None);

        await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.BeginReadAsync(None));
    }

    // A journal ends with the name of its super-journal. Left behind a zeroed header, that name would end the next,
    // shorter journal too, and a crash in that transaction would pass for one its super-journal had committed.
    [Theory]
    [InlineData("super-journal-missing.db")]
    [InlineData("super-journal-present.db")]
    public async Task A_recovered_journal_s_super_journal_does_not_outlive_it_in_persist_mode(string name)
    {
        FaultFileSystem fs = SqliteFixtures.FileSystem(name);
        SqliteEngineOptions persist = Options(JournalMode.Persist);
        await using SqliteDatabase db = await OpenAsync(fs, persist);
        await fs.DeleteAsync(name + "-super", None);
        byte[] before = fs.ReadFile("db")!;
        int start = fs.Operations;
        await CommitAsync(db, (2, 0xEE));
        int commitPoint = fs.Trace.Last(op => op is { Kind: FileOperationKind.Write, Path: "db-journal", Offset: 0 }).Index;

        FaultFileSystem crashed = fs.Crash(commitPoint, LossPattern.KeepUnsynced, seed: 0, inFlightFrom: start);

        Assert.NotEqual(before, crashed.ReadFile("db"));
        await using (await OpenAsync(crashed, persist)) { }
        Assert.Equal(before, crashed.ReadFile("db"));
    }

    // The name also ends a journal that was never hot: a process killed between writing it and the journal's first sync.
    [Fact]
    public async Task A_cold_journal_s_super_journal_does_not_outlive_it_in_persist_mode()
    {
        const string name = "super-journal-missing.db";
        byte[] journal = [.. SqliteFixtures.Bytes(name + "-journal")];
        journal.AsSpan(0, 12).Clear();
        FaultFileSystem fs = new();
        fs.AddFile("db", SqliteFixtures.Bytes(name));
        fs.AddFile("db-journal", journal);
        SqliteEngineOptions persist = Options(JournalMode.Persist);
        await using SqliteDatabase db = await OpenAsync(fs, persist);
        byte[] before = fs.ReadFile("db")!;
        int start = fs.Operations;
        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            await MarkAsync(tx, 2, 0xEE);
            await MarkAsync(tx, await tx.AllocatePageAsync(None), 0xEE);
            await tx.CommitAsync(None);
        }
        byte[] after = fs.ReadFile("db")!;
        int end = fs.Operations;

        for (int at = start; at <= end; at++)
        {
            foreach (LossPattern pattern in Enum.GetValues<LossPattern>())
            {
                FaultFileSystem crashed = fs.Crash(at, pattern, seed: at, inFlightFrom: start);
                await using (await OpenAsync(crashed, persist)) { }
                byte[] image = crashed.ReadFile("db")!;
                Assert.True(
                    image.AsSpan().SequenceEqual(before) || image.AsSpan().SequenceEqual(after),
                    $"operation {at}, {pattern}"
                );
            }
        }
    }
}
