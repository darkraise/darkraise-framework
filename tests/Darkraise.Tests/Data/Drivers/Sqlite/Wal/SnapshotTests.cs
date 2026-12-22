using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Storage;
using Darkraise.Data.Drivers.Sqlite.Wal;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;
using static Darkraise.Tests.Data.Drivers.Sqlite.Wal.Logs;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Wal;

// D8 in WAL mode: a read sees the last commit before it, whatever writers and checkpoints do meanwhile, and nobody
// waits for a reader.
public sealed class SnapshotTests
{
    private static readonly SqliteEngineOptions Impatient = Options() with { BusyTimeout = TimeSpan.FromMilliseconds(50) };

    [Fact]
    public async Task Each_reader_keeps_its_commit_across_later_commits_and_checkpoints()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs, Impatient);
        var readers = new List<(ReadTransaction Read, byte[] Image)>();
        for (byte round = 1; round <= 6; round++)
        {
            ReadTransaction read = await db.BeginReadAsync(None);
            readers.Add((read, await ImageAsync(read)));
            await using (WriteTransaction tx = await db.BeginWriteAsync(None))
            {
                await MarkAsync(tx, round, round);
                await MarkAsync(tx, 7, round);
                await MarkAsync(tx, await tx.AllocatePageAsync(None), round);
                await tx.CommitAsync(None);
            }
            await db.CheckpointAsync(None);
            db.Engine.Store.ClearCache();
            foreach ((ReadTransaction other, byte[] image) in readers)
                Assert.Equal(image, await ImageAsync(other));
        }
        while (readers.Count > 0)
        {
            readers[0].Read.Dispose();
            readers.RemoveAt(0);
            await db.CheckpointAsync(None);
            db.Engine.Store.ClearCache();
            foreach ((ReadTransaction other, byte[] image) in readers)
                Assert.Equal(image, await ImageAsync(other));
        }
        CheckpointResult last = await db.CheckpointAsync(None);
        Assert.Equal(last.LogFrames, last.CopiedFrames);
    }

    [Fact]
    public async Task A_checkpoint_copies_no_further_than_the_oldest_reader()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs);
        await CommitAsync(db, (2, 0x21));
        ReadTransaction old = await db.BeginReadAsync(None);
        await CommitAsync(db, (2, 0x22), (3, 0x32));
        ReadTransaction recent = await db.BeginReadAsync(None);
        await CommitAsync(db, (3, 0x33));

        Assert.Equal(new CheckpointResult(4, 1, null), await db.CheckpointAsync(None));
        Assert.Equal(0x21, Mark(fs.ReadFile("db")!, PageSize, 2));
        old.Dispose();
        Assert.Equal(new CheckpointResult(4, 3, null), await db.CheckpointAsync(None));
        Assert.Equal((0x22, 0x32), (Mark(fs.ReadFile("db")!, PageSize, 2), Mark(fs.ReadFile("db")!, PageSize, 3)));
        recent.Dispose();
        Assert.Equal(new CheckpointResult(4, 4, null), await db.CheckpointAsync(None));
        Assert.Equal(0x33, Mark(fs.ReadFile("db")!, PageSize, 3));
    }

    // Such a reader reads the database file alone, so nothing may be copied over it, and the log may restart under it.
    [Fact]
    public async Task A_reader_that_began_with_every_frame_copied_lets_the_log_restart_and_holds_checkpoints_back()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs);
        await CommitAsync(db, (2, 0x21), (3, 0x31));
        await db.CheckpointAsync(None);
        WalHeader first = (await ScanAsync(fs)).Header!;
        using (ReadTransaction reader = await db.BeginReadAsync(None))
        {
            byte[] image = await ImageAsync(reader);
            await CommitAsync(db, (2, 0x22));

            WalHeader second = (await ScanAsync(fs)).Header!;
            Assert.Equal((first.Salt1 + 1, first.Sequence + 1), (second.Salt1, second.Sequence));
            Assert.Equal(new CheckpointResult(1, 0, null), await db.CheckpointAsync(None));
            db.Engine.Store.ClearCache();
            Assert.Equal(image, await ImageAsync(reader));
        }
        Assert.Equal(new CheckpointResult(1, 1, null), await db.CheckpointAsync(None));
        Assert.Equal(0x22, await MarkOfAsync(db.Engine.Store, 2));
    }

    [Fact]
    public async Task A_reader_that_needs_the_log_keeps_the_next_writer_from_restarting_it()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs);
        await CommitAsync(db, (2, 0x21));
        using (ReadTransaction reader = await db.BeginReadAsync(None))
        {
            Assert.Equal(new CheckpointResult(1, 1, null), await db.CheckpointAsync(None));
            await CommitAsync(db, (2, 0x22));
            Assert.Equal(2u, db.Engine.Log!.Frames);
            db.Engine.Store.ClearCache();
            Assert.Equal(0x21, await MarkOfAsync(reader, 2));
        }
        await db.CheckpointAsync(None);
        await CommitAsync(db, (2, 0x23));
        Assert.Equal(1u, db.Engine.Log!.Frames);
    }

    [Fact]
    public async Task A_second_writer_waits_for_the_first_and_fails_as_busy_after_the_timeout()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs, Impatient);
        await using WriteTransaction first = await db.BeginWriteAsync(None);

        var busy = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.BeginWriteAsync(None));

        Assert.True(busy.IsTransient);
        using ReadTransaction read = await db.BeginReadAsync(None);
        await first.RollbackAsync(None);
        await CommitAsync(db, (2, 0x22));
    }

    // Real threads and files: every read must see pages 2 to 5 from one commit, and nobody may fail.
    [Fact]
    public async Task Readers_beside_a_writer_and_its_checkpoints_always_see_one_whole_commit()
    {
        string folder = Path.Combine(Path.GetTempPath(), "sqlite-wal-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string path = Path.Combine(folder, "shared.db");
            await File.WriteAllBytesAsync(path, SqliteFixtures.Bytes("page-4096.db"));
            SqliteEngineOptions options = Options(cachePages: 4) with { AutoCheckpointFrames = 20 };
            await using SqliteDatabase db = await SqliteDatabase.OpenAsync(path, options, None);
            await db.SwitchToWalAsync(None);
            await CommitAsync(db, (2, 0), (3, 0), (4, 0), (5, 0));
            using var stop = new CancellationTokenSource();
            Task<int>[] readers =
            [
                .. Enumerable
                    .Range(0, 4)
                    .Select(_ =>
                        Task.Run(async () =>
                        {
                            int reads = 0;
                            for (; !stop.IsCancellationRequested; reads++)
                            {
                                using ReadTransaction read = await db.BeginReadAsync(None);
                                byte mark = await MarkOfAsync(read, 2);
                                for (uint page = 3; page <= 5; page++)
                                    Assert.Equal(mark, await MarkOfAsync(read, page));
                            }
                            return reads;
                        })
                    ),
            ];

            for (int round = 1; round <= 400; round++)
                await CommitAsync(db, (2, (byte)round), (3, (byte)round), (4, (byte)round), (5, (byte)round));
            await stop.CancelAsync();

            Assert.All(await Task.WhenAll(readers), reads => Assert.True(reads > 0));
            Assert.Equal((byte)(400 & 0xFF), await MarkOfAsync(db.Engine.Store, 4));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
