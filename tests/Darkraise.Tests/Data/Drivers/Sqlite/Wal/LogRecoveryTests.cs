using System.Text.Json;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;
using Darkraise.Data.Drivers.Sqlite.Wal;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;
using static Darkraise.Tests.Data.Drivers.Sqlite.Wal.Logs;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Wal;

// A1 and D7 on logs native SQLite left: the reading tests compare each fixture's recovered rows cell for cell through
// SqliteFixtures.OpenAsync; here, what an open does to the files, and logs at the edges of what SQLite accepts.
public sealed class LogRecoveryTests
{
    private const uint TableRoot = 2;

    public static TheoryData<string> Fixtures => [.. SqliteFixtures.Names.Where(SqliteFixtures.HasLog)];

    [Fact]
    public void The_fixtures_with_a_log_are_the_four_the_generator_writes() => Assert.Equal(4, Fixtures.Count);

    [Theory]
    [MemberData(nameof(Fixtures))]
    public async Task A_log_is_read_at_open_and_copied_into_the_database_at_the_last_close(string name)
    {
        FaultFileSystem fs = SqliteFixtures.FileSystem(name);
        List<List<string>> expected = Rows(name);
        await using (SqliteDatabase db = await OpenAsync(fs))
        {
            Assert.True(db.Engine.IsWal);
            // The commit cut in half leaves ten sound frames in front of it.
            Assert.Equal(name == "wal-torn.db" ? ["Truncate db-wal 46144"] : [], TraceFrom(fs, 0));
            using ReadTransaction read = await db.BeginReadAsync(None);
            Assert.Equal(expected, await SqliteFixtures.ReadTreeAsync(read, TableRoot, read.Header.TextEncoding, 0));
            Assert.Empty((await IntegrityCheck.RunAsync(read, SqliteFixtures.Shapes(name), None)).Problems);
        }

        Assert.Empty(fs.ReadFile("db-wal")!);
        await using SqliteFixtures.Opened alone = await SqliteFixtures.OpenAsync(fs.ReadFile("db")!);
        Assert.Equal(expected, await SqliteFixtures.ReadTreeAsync(alone.Store, TableRoot, 0));
        Assert.Empty((await IntegrityCheck.RunAsync(alone.Store, SqliteFixtures.Shapes(name), None)).Problems);
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public async Task A_read_only_open_reads_the_log_and_writes_nothing(string name)
    {
        FaultFileSystem fs = SqliteFixtures.FileSystem(name);
        await using (SqliteDatabase db = await OpenAsync(fs, Options() with { ReadOnly = true }))
        {
            Assert.True(db.Engine.IsWal);
            using ReadTransaction read = await db.BeginReadAsync(None);
            Assert.Equal(Rows(name), await SqliteFixtures.ReadTreeAsync(read, TableRoot, read.Header.TextEncoding, 0));
        }
        Assert.Empty(fs.Trace);
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public async Task Commits_go_on_behind_the_recovered_ones(string name)
    {
        FaultFileSystem fs = SqliteFixtures.FileSystem(name);
        await using SqliteDatabase db = await OpenAsync(fs);
        uint frames = db.Engine.Log!.Frames;
        await CommitAsync(db, (3, 0x33));
        Assert.Equal(frames + 1, db.Engine.Log.Frames);
        byte[] image = await ImageAsync(db);
        Assert.Equal(image, await ReopenedImageAsync(fs.Crash(fs.Operations, LossPattern.DropUnsynced, 0, fs.Operations)));
    }

    [Fact]
    public async Task A_log_with_big_endian_checksums_is_read_and_continued()
    {
        FaultFileSystem fs = SqliteFixtures.FileSystem("wal.db");
        byte[] expected = await ReopenedImageAsync(fs);
        FaultFileSystem big = new();
        big.AddFile("db", SqliteFixtures.Bytes("wal.db"));
        big.AddFile("db-wal", BigEndian(SqliteFixtures.Bytes("wal.db-wal")));

        await using SqliteDatabase db = await OpenAsync(big);

        Assert.Equal(expected, await ImageAsync(db));
        await CommitAsync(db, (3, 0x33));
        byte[] image = await ImageAsync(db);
        Assert.Equal(image, await ReopenedImageAsync(big.Crash(big.Operations, LossPattern.DropUnsynced, 0, big.Operations)));
    }

    // SQLite uses a log whenever one is there. A crash cannot leave this one: the version bytes change only while the log
    // is empty.
    [Fact]
    public async Task A_log_with_commits_beside_a_database_in_rollback_mode_is_copied_into_it_at_open()
    {
        FaultFileSystem fs = SqliteFixtures.FileSystem("wal.db");
        byte[] expected = await ReopenedImageAsync(fs);
        FaultFileSystem mixed = await WithoutPageOneAsync();

        await using (SqliteDatabase db = await OpenAsync(mixed))
        {
            Assert.False(db.Engine.IsWal);
            Assert.Empty(mixed.ReadFile("db-wal")!);
            Assert.Equal((0x22, 0x33), (await MarkOfAsync(db.Engine.Store, 2), await MarkOfAsync(db.Engine.Store, 3)));
            await CommitAsync(db, (4, 0x44));
        }
        Assert.Equal((1, 1), Versions(mixed));

        FaultFileSystem readOnly = await WithoutPageOneAsync();
        await using SqliteDatabase reader = await OpenAsync(readOnly, Options() with { ReadOnly = true });
        Assert.Equal(0x22, await MarkOfAsync(reader.Engine.Store, 2));
        Assert.NotEmpty(expected);
    }

    [Fact]
    public async Task A_log_beside_an_empty_database_belongs_to_another_one_and_is_emptied()
    {
        var fs = new FaultFileSystem();
        fs.AddFile("db", []);
        fs.AddFile("db-wal", SqliteFixtures.Bytes("wal.db-wal"));

        await using (SqliteDatabase db = await OpenAsync(fs))
        {
            Assert.Equal(0u, db.Engine.Store.PageCount);
            Assert.False(db.Engine.IsWal);
            Assert.Equal(["Truncate db-wal 0", "Sync db-wal"], TraceFrom(fs, 0));
            await CommitAsync(db, (1, 0));
        }
        await using SqliteDatabase again = await OpenAsync(fs);
        Assert.Equal(1u, again.Engine.Store.PageCount);
    }

    // A crash between a checkpoint's writes: page 1 already states pages the file does not hold yet.
    [Fact]
    public async Task A_half_checkpointed_database_file_opens_from_its_log()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs);
        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            for (int i = 0; i < 5; i++)
                await MarkAsync(tx, await tx.AllocatePageAsync(None), 0x55);
            await tx.CommitAsync(None);
        }
        byte[] image = await ImageAsync(db);
        int start = fs.Operations;
        await db.CheckpointAsync(None);
        int second = fs.Trace.Where(op => op.Index >= start && op.Kind == FileOperationKind.Write).ElementAt(1).Index;

        FaultFileSystem crashed = fs.Crash(second, LossPattern.KeepUnsynced, 0, start);

        Assert.True(StatedPages(crashed.ReadFile("db")!) * PageSize > crashed.ReadFile("db")!.Length);
        Assert.Equal(image, await ReopenedImageAsync(crashed));
    }

    // A process that ended inside a large transaction leaves its spilled frames behind the last commit; every
    // transaction's look at the log (D2) would read them again.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Frames_without_a_commit_are_cut_from_the_log_at_open(bool committed)
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs, Options(cachePages: 2));
        if (committed)
            await CommitAsync(db, (2, 0x22));
        byte[] before = await ImageAsync(db);
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        for (uint page = 2; page <= 7; page++)
            await MarkAsync(tx, page, 0xEE);
        FaultFileSystem crashed = fs.Crash(fs.Operations, LossPattern.KeepUnsynced, 0, fs.Operations);
        long end = WalFrame.Offset(committed ? 2u : 1u, PageSize);
        Assert.True(crashed.ReadFile("db-wal")!.Length > end);

        await using SqliteDatabase again = await OpenAsync(crashed);

        Assert.Equal(end, crashed.ReadFile("db-wal")!.Length);
        Assert.Equal(before, await ImageAsync(again));
        int start = crashed.Operations;
        using (await again.BeginReadAsync(None)) { }
        // An open, a length, the header and the frame that is not there.
        Assert.Equal(4, crashed.Operations - start);
    }

    [Fact]
    public async Task An_open_that_cannot_cut_the_log_reads_the_last_commit_and_says_so()
    {
        FaultFileSystem clean = SqliteFixtures.FileSystem("wal-torn.db");
        byte[] expected;
        await using (SqliteDatabase db = await OpenAsync(clean))
            expected = await ImageAsync(db);
        FaultFileSystem fs = SqliteFixtures.FileSystem("wal-torn.db");
        fs.Fail(
            Assert.Single(clean.Trace, op => op is { Kind: FileOperationKind.Truncate, Offset: > 0 }).Index,
            FaultKind.IoError
        );
        var warnings = new List<string>();

        await using SqliteDatabase opened = await OpenAsync(fs, Options() with { Warning = warnings.Add });

        Assert.Empty(fs.Trace);
        Assert.Contains("write-ahead log", Assert.Single(warnings), StringComparison.Ordinal);
        Assert.Equal(expected, await ImageAsync(opened));
    }

    private static List<List<string>> Rows(string name)
    {
        JsonElement table = SqliteFixtures.Entry(name).GetProperty("tables").GetProperty("t");
        return SqliteFixtures.Expected(table.GetProperty("rows"));
    }

    // Two commits in a log that holds no page 1, beside a database whose version bytes say rollback mode.
    private static async Task<FaultFileSystem> WithoutPageOneAsync()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs);
        await CommitAsync(db, (2, 0x22));
        await CommitAsync(db, (3, 0x33));
        byte[] file = fs.ReadFile("db")!;
        file.AsSpan(DatabaseHeader.WriteVersionOffset, 2).Fill(1);
        var mixed = new FaultFileSystem();
        mixed.AddFile("db", file);
        mixed.AddFile("db-wal", fs.ReadFile("db-wal")!);
        return mixed;
    }

    // The same header and frames with checksums over big-endian words, as SQLite writes them on such a machine.
    private static byte[] BigEndian(byte[] image)
    {
        byte[] log = [.. image];
        Assert.True(WalHeader.TryParse(log, out WalHeader? little));
        Assert.False(little.BigEndian);
        WalHeader header = little with { BigEndian = true, Checksum = default };
        header = header with { Checksum = default(WalChecksum).Add(header.ToBytes().AsSpan(0, 24), bigEndian: true) };
        header.ToBytes().CopyTo(log, 0);
        WalChecksum running = header.Checksum;
        int size = WalFrame.Size(header.PageSize);
        for (int at = WalHeader.Size; at + size <= log.Length; at += size)
        {
            Span<byte> frame = log.AsSpan(at, size);
            uint page = SqliteFixtures.ReadUInt32(log, at);
            uint pages = SqliteFixtures.ReadUInt32(log, at + 4);
            running = WalFrame.Write(frame, header, page, pages, frame[WalFrame.HeaderSize..], running);
        }
        return log;
    }
}
