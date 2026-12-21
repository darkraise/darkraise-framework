using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;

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
}
