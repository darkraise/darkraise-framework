using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;
using static Darkraise.Tests.Data.Drivers.Sqlite.Wal.Logs;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Wal;

// D7: a database enters and leaves WAL mode through a commit of its version bytes, and the file keeps the mode.
public sealed class SwitchTests
{
    private const int Record = PageSize + 8;

    private static readonly string[] HeaderCommit =
    [
        "Write db-journal @0+512",
        "Write db-journal @512+" + Record,
        "Sync db-journal",
        "Write db-journal @0+12",
        "Sync db-journal",
        "Write db @0+4096",
        "Sync db",
        "Truncate db-journal 0",
        "Sync db-journal",
    ];

    [Fact]
    public async Task Entering_creates_an_empty_log_and_then_commits_the_version_bytes()
    {
        FaultFileSystem fs = Fixture();
        byte[] before = fs.ReadFile("db")!;
        await using (SqliteDatabase db = await OpenAsync(fs))
        {
            int start = fs.Operations;

            await db.SwitchToWalAsync(None);

            Assert.True(db.Engine.IsWal);
            Assert.Equal(["Create db-wal", "Create db-journal", .. HeaderCommit], TraceFrom(fs, start));
            Assert.Equal((2, 2), Versions(fs));
            Assert.Equal(ChangeCounter(before) + 1, ChangeCounter(fs.ReadFile("db")!));
            Assert.Empty(fs.ReadFile("db-wal")!);
            using ReadTransaction read = await db.BeginReadAsync(None);
            Assert.Equal(2, read.Header.ReadVersion);
        }
        Assert.Equal(WithoutVersions(before), WithoutVersions(fs.ReadFile("db")!));
        await using SqliteDatabase again = await OpenAsync(fs);
        Assert.True(again.Engine.IsWal);
    }

    [Fact]
    public async Task Leaving_copies_the_log_into_the_database_empties_it_and_then_commits_the_version_bytes()
    {
        FaultFileSystem fs = Fixture();
        await using (SqliteDatabase db = await OpenWalAsync(fs))
        {
            await CommitAsync(db, (2, 0x22));
            await CommitAsync(db, (2, 0x23), (4, 0x44));
            byte[] before = await ImageAsync(db);
            int start = fs.Operations;

            await db.SwitchToRollbackAsync(None);

            Assert.False(db.Engine.IsWal);
            Assert.Equal(
                [
                    "Sync db-wal",
                    "Write db @4096+4096",
                    "Write db @12288+4096",
                    "Sync db",
                    "Truncate db-wal 0",
                    "Sync db-wal",
                    .. HeaderCommit,
                    "Delete db-wal",
                ],
                TraceFrom(fs, start)
            );
            Assert.Equal((1, 1), Versions(fs));
            Assert.Equal(WithoutVersions(before), WithoutVersions(fs.ReadFile("db")!));
            await CommitAsync(db, (3, 0x33));
            Assert.Equal(0x33, Mark(fs.ReadFile("db")!, PageSize, 3));
        }
        Assert.False(fs.Exists("db-wal"));
        await using SqliteDatabase again = await OpenAsync(fs);
        Assert.False(again.Engine.IsWal);
    }

    [Fact]
    public async Task A_switch_to_the_mode_the_database_is_in_writes_nothing()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs);
        int start = fs.Operations;
        await db.SwitchToRollbackAsync(None);
        Assert.Empty(TraceFrom(fs, start));

        await db.SwitchToWalAsync(None);
        start = fs.Operations;
        await db.SwitchToWalAsync(None);
        Assert.Empty(TraceFrom(fs, start));
        await CommitAsync(db, (2, 0x22));
        Assert.Equal(0x22, await MarkOfAsync(db.Engine.Store, 2));
    }

    [Fact]
    public async Task A_new_file_enters_wal_mode_as_a_database_of_one_page()
    {
        var fs = new FaultFileSystem();
        await using (SqliteDatabase db = await OpenAsync(fs))
        {
            await db.SwitchToWalAsync(None);
            Assert.Equal(PageSize, fs.ReadFile("db")!.Length);
            await using WriteTransaction tx = await db.BeginWriteAsync(None);
            uint page = await tx.AllocatePageAsync(None);
            await MarkAsync(tx, page, 0x22);
            await tx.CommitAsync(None);
        }
        Assert.Equal((2, 2), Versions(fs));
        Assert.Equal(2u, StatedPages(fs.ReadFile("db")!));
        Assert.Equal(0x22, Mark(fs.ReadFile("db")!, PageSize, 2));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_switch_that_a_reader_outlasts_fails_as_busy_and_changes_nothing(bool toWal)
    {
        FaultFileSystem fs = Fixture();
        SqliteEngineOptions options = Options() with { BusyTimeout = TimeSpan.FromMilliseconds(50) };
        await using SqliteDatabase db = toWal ? await OpenAsync(fs, options) : await OpenWalAsync(fs, options);
        ReadTransaction reader = await db.BeginReadAsync(None);
        int start = fs.Operations;

        var busy = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await SwitchAsync(db, toWal));

        Assert.True(busy.IsTransient);
        Assert.Equal(!toWal, db.Engine.IsWal);
        Assert.Empty(TraceFrom(fs, start));
        await MarkOfAsync(reader, 2);
        reader.Dispose();
        await SwitchAsync(db, toWal);
        Assert.Equal(toWal, db.Engine.IsWal);
    }

    [Fact]
    public async Task A_read_only_connection_and_an_auto_vacuum_database_refuse_a_switch()
    {
        FaultFileSystem fs = Fixture();
        await using (SqliteDatabase db = await OpenAsync(fs, Options() with { ReadOnly = true }))
            await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.SwitchToWalAsync(None));

        await using SqliteDatabase vacuum = await OpenAsync(Fixture("auto-vacuum.db"));
        await Assert.ThrowsAsync<DatabaseProtocolException>(async () => await vacuum.SwitchToWalAsync(None));
    }

    [Fact]
    public async Task Entering_empties_what_an_unrelated_log_left_at_the_path()
    {
        FaultFileSystem fs = Fixture();
        fs.AddFile("db-wal", new byte[500]);
        await using SqliteDatabase db = await OpenAsync(fs);
        Assert.False(db.Engine.IsWal);
        int start = fs.Operations;

        await db.SwitchToWalAsync(None);

        Assert.Equal(["Truncate db-wal 0", "Sync db-wal", "Create db-journal"], TraceFrom(fs, start).Take(3));
    }

    public static TheoryData<bool, int> CrashCases()
    {
        var data = new TheoryData<bool, int>();
        foreach (LossPattern pattern in Enum.GetValues<LossPattern>())
        {
            data.Add(true, (int)pattern);
            data.Add(false, (int)pattern);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(CrashCases))]
    public async Task A_crash_at_any_operation_of_a_switch_keeps_every_commit(bool toWal, int pattern)
    {
        (FaultFileSystem fs, byte[] expected, int start) = await SwitchedAsync(toWal, null);

        for (int at = start; at <= fs.Operations; at++)
        {
            FaultFileSystem crashed = fs.Crash(at, (LossPattern)pattern, seed: at, inFlightFrom: start);
            await using SqliteDatabase db = await OpenAsync(crashed);
            Assert.True(
                WithoutVersions(await ImageAsync(db)).AsSpan().SequenceEqual(expected),
                $"crash at {at}: {(at < fs.Operations ? fs.Trace.FirstOrDefault(op => op.Index >= at)?.Kind : null)}"
            );
            if (at == fs.Operations)
                Assert.Equal(toWal, db.Engine.IsWal);
            await CommitAsync(db, (3, 0xAB));
            Assert.Equal(0xAB, await MarkOfAsync(db.Engine.Store, 3));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_io_error_at_any_operation_of_a_switch_keeps_every_commit(bool toWal)
    {
        (FaultFileSystem clean, byte[] expected, int start) = await SwitchedAsync(toWal, null);

        for (int at = start; at < clean.Operations; at++)
        {
            (FaultFileSystem fs, _, _) = await SwitchedAsync(toWal, at);
            Assert.Equal(expected, WithoutVersions(await ReopenedImageAsync(fs)));
        }
    }

    // A database with two commits, then a switch, which an I/O error interrupts at the operation failAt. After an error
    // the engine works on in either mode, or refuses every call.
    private static async Task<(FaultFileSystem Fs, byte[] Expected, int Start)> SwitchedAsync(bool toWal, int? failAt)
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = toWal ? await OpenAsync(fs) : await OpenWalAsync(fs);
        await CommitAsync(db, (2, 0x22), (3, 0x33));
        await CommitAsync(db, (3, 0x34));
        byte[] expected = WithoutVersions(await ImageAsync(db));
        int start = fs.Operations;
        if (failAt is not { } at)
        {
            await SwitchAsync(db, toWal);
            return (fs, expected, start);
        }
        fs.Fail(at, FaultKind.IoError);
        bool failed = false;
        try
        {
            await SwitchAsync(db, toWal);
        }
        catch (DatabaseConnectionException)
        {
            failed = true;
        }
        if (failed && !db.Engine.Storage.IsFailed)
            Assert.Equal(expected, WithoutVersions(await ImageAsync(db)));
        return (fs, expected, start);
    }

    private static async Task SwitchAsync(SqliteDatabase db, bool toWal)
    {
        if (toWal)
            await db.SwitchToWalAsync(None);
        else
            await db.SwitchToRollbackAsync(None);
    }
}
