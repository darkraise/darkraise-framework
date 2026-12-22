using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;
using static Darkraise.Tests.Data.Drivers.Sqlite.Wal.Logs;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Wal;

// D3 in WAL mode: a read-only engine follows a log that another process appends to, checkpoints and restarts. That
// process is an engine over files of its own, whose bytes are copied into the read-only engine's files after each step.
public sealed class ReadOnlyLogTests
{
    private static readonly SqliteEngineOptions ReadOnly = Options() with { ReadOnly = true };

    [Fact]
    public async Task Each_read_sees_the_commits_another_process_made_before_it()
    {
        await using Pair pair = await Pair.CreateAsync();
        await CommitAsync(pair.Writer, (2, 0x21), (3, 0x31));
        await pair.CopyAsync();
        await using SqliteDatabase db = await OpenAsync(pair.Files, ReadOnly);
        using ReadTransaction first = await db.BeginReadAsync(None);
        byte[] before = await ImageAsync(first);
        Assert.Equal(0x21, Mark(before, PageSize, 2));

        await CommitAsync(pair.Writer, (2, 0x22));
        await pair.CopyAsync();

        using ReadTransaction second = await db.BeginReadAsync(None);
        Assert.Equal((0x22, 0x31), (await MarkOfAsync(second, 2), await MarkOfAsync(second, 3)));
        Assert.Equal(before, await ImageAsync(first));
        int start = pair.Files.Operations;
        await db.DisposeAsync();
        Assert.Empty(TraceFrom(pair.Files, start));
    }

    [Fact]
    public async Task A_read_whose_log_was_restarted_fails_as_transient_and_the_next_one_sees_the_new_run()
    {
        await using Pair pair = await Pair.CreateAsync();
        await CommitAsync(pair.Writer, (2, 0x21), (3, 0x31));
        await pair.CopyAsync();
        await using SqliteDatabase db = await OpenAsync(pair.Files, ReadOnly);
        using ReadTransaction old = await db.BeginReadAsync(None);
        await pair.Writer.CheckpointAsync(None);
        await CommitAsync(pair.Writer, (2, 0x22));
        await pair.CopyAsync();

        var overwritten = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await old.GetPageAsync(2, None));

        Assert.True(overwritten.IsTransient);
        using ReadTransaction next = await db.BeginReadAsync(None);
        Assert.Equal((0x22, 0x31), (await MarkOfAsync(next, 2), await MarkOfAsync(next, 3)));

        // The older run's frames keep the log's length, so neither the length nor the salts show the next commit.
        long length = pair.Files.ReadFile("db-wal")!.Length;
        await CommitAsync(pair.Writer, (3, 0x32));
        await pair.CopyAsync();
        Assert.Equal(length, pair.Files.ReadFile("db-wal")!.Length);
        using ReadTransaction last = await db.BeginReadAsync(None);
        Assert.Equal((0x22, 0x32), (await MarkOfAsync(last, 2), await MarkOfAsync(last, 3)));
    }

    [Fact]
    public async Task A_read_whose_log_was_cut_short_fails_as_transient_and_the_next_one_reads_the_database()
    {
        await using Pair pair = await Pair.CreateAsync();
        await CommitAsync(pair.Writer, (2, 0x21), (3, 0x31));
        await pair.CopyAsync();
        await using SqliteDatabase db = await OpenAsync(pair.Files, ReadOnly);
        using ReadTransaction old = await db.BeginReadAsync(None);
        Assert.Equal(0x21, await MarkOfAsync(old, 2));
        await pair.Writer.SwitchToRollbackAsync(None);
        await pair.Writer.SwitchToWalAsync(None);
        await pair.CopyAsync();

        var cut = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await old.GetPageAsync(3, None));

        Assert.True(cut.IsTransient);
        using ReadTransaction next = await db.BeginReadAsync(None);
        Assert.Equal((0x21, 0x31), (await MarkOfAsync(next, 2), await MarkOfAsync(next, 3)));
    }

    [Fact]
    public async Task A_log_that_appears_after_the_open_is_followed()
    {
        await using Pair pair = await Pair.CreateAsync();
        await using SqliteDatabase db = await OpenAsync(pair.Files, ReadOnly);
        Assert.True(db.Engine.IsWal);
        Assert.False(pair.Files.Exists("db-wal"));
        byte before;
        using (ReadTransaction read = await db.BeginReadAsync(None))
            before = await MarkOfAsync(read, 2);

        await CommitAsync(pair.Writer, (2, 0x21));
        await pair.CopyAsync();

        using ReadTransaction after = await db.BeginReadAsync(None);
        Assert.NotEqual(before, await MarkOfAsync(after, 2));
        Assert.Equal(0x21, await MarkOfAsync(after, 2));
    }

    // A log that is absent or empty at both reads says nothing about what happened between them.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_commit_that_was_checkpointed_and_cut_from_the_log_between_two_reads_is_seen(bool present)
    {
        FaultFileSystem own = Fixture();
        await using (await OpenWalAsync(own)) { }
        var files = new FaultFileSystem(LockScope.Process);
        files.AddFile("db", own.ReadFile("db")!);
        if (present)
            files.AddFile("db-wal", []);
        await using SqliteDatabase db = await OpenAsync(files, ReadOnly);
        using ReadTransaction first = await db.BeginReadAsync(None);
        byte[] before = await ImageAsync(first);

        await using (SqliteDatabase writer = await OpenAsync(own))
        await using (WriteTransaction tx = await writer.BeginWriteAsync(None))
        {
            await MarkAsync(tx, 2, 0x21);
            await tx.AllocatePageAsync(None);
            await tx.CommitAsync(None);
        }
        Assert.Empty(own.ReadFile("db-wal")!);
        using (SqliteFile file = await files.OpenAsync("db", SqliteOpenMode.ReadWrite, None))
            await file.WriteAsync(0, own.ReadFile("db")!, None);

        using ReadTransaction second = await db.BeginReadAsync(None);
        Assert.Equal(first.PageCount + 1, second.PageCount);
        Assert.Equal(0x21, await MarkOfAsync(second, 2));
        Assert.Equal(before, await ImageAsync(first));
    }

    [Fact]
    public async Task Reads_of_an_unchanged_log_keep_their_page_cache()
    {
        await using Pair pair = await Pair.CreateAsync();
        await CommitAsync(pair.Writer, (2, 0x21));
        await pair.CopyAsync();
        await using SqliteDatabase db = await OpenAsync(pair.Files, ReadOnly);
        using (ReadTransaction read = await db.BeginReadAsync(None))
            await ImageAsync(read);
        int cached = db.Engine.Store.CachedPages;
        Assert.True(cached > 0);

        using ReadTransaction again = await db.BeginReadAsync(None);

        Assert.Equal(cached, db.Engine.Store.CachedPages);
        Assert.Equal(0x21, await MarkOfAsync(again, 2));
    }

    [Fact]
    public async Task A_refresh_that_fails_at_any_operation_is_made_good_by_the_next_read()
    {
        int operations = 1;
        for (int offset = 0; offset < operations; offset++)
        {
            await using Pair pair = await Pair.CreateAsync();
            await CommitAsync(pair.Writer, (2, 0x21));
            await pair.CopyAsync();
            await using SqliteDatabase db = await OpenAsync(pair.Files, ReadOnly);
            using (ReadTransaction read = await db.BeginReadAsync(None))
                Assert.Equal(0x21, await MarkOfAsync(read, 2));
            await CommitAsync(pair.Writer, (1, 0x11), (2, 0x22));
            await pair.CopyAsync();
            int start = pair.Files.Operations;
            pair.Files.Fail(start + offset, FaultKind.IoError);

            await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.BeginReadAsync(None));

            start = pair.Files.Operations;
            using ReadTransaction next = await db.BeginReadAsync(None);
            if (offset == 0)
                operations = pair.Files.Operations - start;
            Assert.Equal(0x22, await MarkOfAsync(next, 2));
        }
        Assert.True(operations >= 5);
    }

    [Fact]
    public async Task A_page_size_that_changes_under_the_engine_is_malformed_and_running_reads_keep_theirs()
    {
        await using Pair pair = await Pair.CreateAsync();
        await CommitAsync(pair.Writer, (2, 0x21));
        await pair.CopyAsync();
        await using SqliteDatabase db = await OpenAsync(pair.Files, ReadOnly);
        using ReadTransaction running = await db.BeginReadAsync(None);
        byte[] image = await ImageAsync(running);
        db.Engine.Store.ClearCache();
        using (SqliteFile file = await pair.Files.OpenAsync("db", SqliteOpenMode.ReadWrite, None))
            await file.WriteAsync(16, new byte[] { 0x02, 0x00 }, None);
        await pair.Files.DeleteAsync("db-wal", None);

        await Assert.ThrowsAsync<DatabaseProtocolException>(async () => await db.BeginReadAsync(None));

        Assert.Equal(image.AsSpan(2 * PageSize, PageSize).ToArray(), await running.GetPageAsync(3, None));
    }

    // Only where nothing keeps other processes from deleting the log; the handles on the old ones are not kept.
    [Fact]
    public async Task A_log_replaced_again_and_again_is_followed_without_keeping_its_old_handles()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "counts the process's open files in /proc");
        string folder = Path.Combine(Path.GetTempPath(), "sqlite-replaced-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string path = Path.Combine(folder, "test.db");
            await using Pair pair = await Pair.CreateAsync();
            await File.WriteAllBytesAsync(path, pair.Files.ReadFile("db")!);
            await using SqliteDatabase db = await SqliteDatabase.OpenAsync(path, ReadOnly, None);
            for (byte round = 1; round <= 5; round++)
            {
                await pair.Writer.CheckpointAsync(None);
                await CommitAsync(pair.Writer, (2, round));
                await pair.CopyAsync();
                File.Delete(path + "-wal");
                await File.WriteAllBytesAsync(path + "-wal", pair.Files.ReadFile("db-wal")!);
                using ReadTransaction read = await db.BeginReadAsync(None);
                Assert.Equal(round, await MarkOfAsync(read, 2));
            }
            int open = Directory
                .EnumerateFiles("/proc/self/fd")
                .Count(fd => new FileInfo(fd).LinkTarget?.StartsWith(path + "-wal", StringComparison.Ordinal) == true);
            Assert.Equal(1, open);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // A read-only connection of a process that has the file open for writing reads through that engine.
    [Fact]
    public async Task A_read_only_connection_beside_a_writable_one_shares_its_log()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase writer = await OpenWalAsync(fs);
        await using SqliteDatabase reader = await OpenAsync(fs, ReadOnly);
        await CommitAsync(writer, (2, 0x22));

        using ReadTransaction read = await reader.BeginReadAsync(None);

        Assert.Same(writer.Engine, reader.Engine);
        Assert.Equal(0x22, await MarkOfAsync(read, 2));
    }

    private sealed class Pair : IAsyncDisposable
    {
        private readonly FaultFileSystem _own;

        private Pair(FaultFileSystem own, SqliteDatabase writer)
        {
            _own = own;
            Writer = writer;
            Files.AddFile("db", own.ReadFile("db")!);
        }

        public SqliteDatabase Writer { get; }

        public FaultFileSystem Files { get; } = new(LockScope.Process);

        public static async Task<Pair> CreateAsync()
        {
            FaultFileSystem own = Fixture();
            return new Pair(own, await OpenWalAsync(own));
        }

        // Another process's writes: the bytes change in place, and the log is created when it is not there yet.
        public async Task CopyAsync()
        {
            foreach (string name in new[] { "db", "db-wal" })
            {
                byte[] bytes = _own.ReadFile(name)!;
                using SqliteFile file = await Files.OpenAsync(name, SqliteOpenMode.ReadWriteCreate, None);
                await file.WriteAsync(0, bytes, None);
                await file.TruncateAsync(bytes.Length, None);
            }
        }

        public ValueTask DisposeAsync() => Writer.DisposeAsync();
    }
}
