using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Pager;

// D5: the page-level write transaction's commit, in each journal mode, and what a crash at any of its operations leaves.
public sealed class CommitTests
{
    private const int PageSize = 4096;
    private const int Record = PageSize + 8;

    [Theory]
    [InlineData((int)JournalMode.Truncate)]
    [InlineData((int)JournalMode.Persist)]
    [InlineData((int)JournalMode.Delete)]
    public async Task A_commit_syncs_the_journal_twice_then_the_database_then_its_commit_point(int modeValue)
    {
        var mode = (JournalMode)modeValue;
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs, Options(mode));
        int start = fs.Operations;

        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            await MarkAsync(tx, 2, 0x22);
            await MarkAsync(tx, 3, 0x33);
            await tx.CommitAsync(None);
        }

        List<string> expected =
        [
            "Create db-journal",
            "Write db-journal @0+512",
            "Write db-journal @512+" + Record,
            "Write db-journal @" + (512 + Record) + "+" + Record,
            "Write db-journal @" + (512 + 2 * Record) + "+" + Record,
            "Sync db-journal",
            "Write db-journal @0+12",
            "Sync db-journal",
            "Write db @0+4096",
            "Write db @4096+4096",
            "Write db @8192+4096",
            "Sync db",
        ];
        expected.AddRange(
            mode switch
            {
                JournalMode.Truncate => ["Truncate db-journal 0", "Sync db-journal"],
                JournalMode.Persist => ["Write db-journal @0+28", "Sync db-journal"],
                _ => ["Write db-journal @0+28", "Sync db-journal", "Delete db-journal"],
            }
        );
        Assert.Equal(expected, TraceFrom(fs, start));
        Assert.Equal(mode != JournalMode.Delete, fs.Exists("db-journal"));
    }

    [Fact]
    public async Task A_commit_advances_the_change_counter_and_states_the_page_count()
    {
        FaultFileSystem fs = Fixture();
        byte[] before = fs.ReadFile("db")!;
        await using SqliteDatabase db = await OpenAsync(fs);

        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            await MarkAsync(tx, 4, 0x44);
            await tx.CommitAsync(None);
        }

        byte[] after = fs.ReadFile("db")!;
        Assert.Equal(ChangeCounter(before) + 1, ChangeCounter(after));
        Assert.Equal(ChangeCounter(after), ValidFor(after));
        Assert.Equal(9u, StatedPages(after));
        Assert.Equal(0x44, Mark(after, PageSize, 4));
        Assert.Equal(before.AsSpan(PageSize, PageSize).ToArray(), after.AsSpan(PageSize, PageSize).ToArray());
        using ReadTransaction read = await db.BeginReadAsync(None);
        Assert.Equal(ChangeCounter(after), read.Header.ChangeCounter);
        Assert.Equal(0x44, (await read.GetPageAsync(4, None))[DatabaseHeader.Size]);
    }

    [Fact]
    public async Task A_transaction_that_changes_nothing_writes_nothing()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs);
        int start = fs.Operations;

        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            await tx.GetPageAsync(2, None);
            await tx.CommitAsync(None);
        }

        Assert.Empty(TraceFrom(fs, start));
    }

    [Fact]
    public async Task A_new_file_is_written_at_its_first_commit()
    {
        var fs = new FaultFileSystem();
        await using SqliteDatabase db = await OpenAsync(fs);

        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            Assert.Equal(1u, tx.PageCount);
            byte[] one = await tx.GetWritablePageAsync(1, None);
            one[63] = 7;
            Assert.Equal(2u, await tx.AllocatePageAsync(None));
            await MarkAsync(tx, 2, 0x22);
            await tx.CommitAsync(None);
        }

        byte[] image = fs.ReadFile("db")!;
        Assert.Equal(2 * PageSize, image.Length);
        DatabaseHeader header = DatabaseHeader.Parse(image);
        Assert.Equal(1u, header.ChangeCounter);
        Assert.Equal(1u, header.VersionValidFor);
        Assert.Equal(2u, header.StatedPageCount);
        Assert.Equal(7u, header.UserVersion);
        Assert.Equal(0x22, Mark(image, PageSize, 2));
    }

    [Fact]
    public async Task The_file_grows_with_allocated_pages_and_shrinks_at_the_commit_of_a_lower_page_count()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs);

        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            Assert.Equal(10u, await tx.AllocatePageAsync(None));
            Assert.Equal(11u, await tx.AllocatePageAsync(None));
            await MarkAsync(tx, 11, 0x11);
            await tx.CommitAsync(None);
        }
        byte[] grown = fs.ReadFile("db")!;
        Assert.Equal(11 * PageSize, grown.Length);
        Assert.Equal(11u, StatedPages(grown));
        Assert.Equal(0, Mark(grown, PageSize, 10));
        Assert.Equal(0x11, Mark(grown, PageSize, 11));

        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            await tx.SetPageCountAsync(5, None);
            await Assert.ThrowsAsync<DatabaseProtocolException>(async () => await tx.GetPageAsync(6, None));
            await tx.CommitAsync(None);
        }
        byte[] shrunk = fs.ReadFile("db")!;
        Assert.Equal(5 * PageSize, shrunk.Length);
        Assert.Equal(5u, StatedPages(shrunk));
        Assert.Equal(grown.AsSpan(PageSize, 4 * PageSize).ToArray(), shrunk.AsSpan(PageSize, 4 * PageSize).ToArray());
        using ReadTransaction read = await db.BeginReadAsync(None);
        Assert.Equal(5u, read.PageCount);
    }

    [Fact]
    public async Task Allocation_skips_the_lock_byte_page()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs, Options() with { LockOffset = 10 * PageSize });

        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        Assert.Equal(10u, await tx.AllocatePageAsync(None));
        Assert.Equal(12u, await tx.AllocatePageAsync(None));
        Assert.Equal(12u, tx.PageCount);
        await tx.CommitAsync(None);
        byte[] image = fs.ReadFile("db")!;
        Assert.Equal(12u, StatedPages(image));
        Assert.Equal(new byte[PageSize], image.AsSpan(10 * PageSize, PageSize).ToArray());
    }

    [Fact]
    public async Task A_rollback_before_any_spill_leaves_the_database_untouched()
    {
        FaultFileSystem fs = Fixture();
        byte[] before = fs.ReadFile("db")!;
        await using SqliteDatabase db = await OpenAsync(fs);
        int start = fs.Operations;

        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            await MarkAsync(tx, 2, 0x22);
            await tx.AllocatePageAsync(None);
            await tx.RollbackAsync(None);
        }

        Assert.Equal(before, fs.ReadFile("db"));
        Assert.DoesNotContain(
            TraceFrom(fs, start),
            line => line.Contains(" db ", StringComparison.Ordinal) || line.EndsWith(" db", StringComparison.Ordinal)
        );
        Assert.Empty(fs.ReadFile("db-journal")!);
        using ReadTransaction read = await db.BeginReadAsync(None);
        Assert.Equal(before.AsSpan(PageSize, PageSize).ToArray(), await read.GetPageAsync(2, None));
    }

    [Fact]
    public async Task The_stale_header_guard_zeroes_a_magic_in_the_next_header_slot_before_the_record_count()
    {
        FaultFileSystem fs = Fixture();
        // A cold journal another tool left: a zeroed header, then a journal magic where this transaction's next header
        // would start (after a 512-byte header and two records: page 2 and page 1).
        int slot = (int)RollbackJournal.Align(512 + 2 * Record);
        byte[] left = new byte[slot + 64];
        left.AsSpan(512, slot - 512).Fill(0x5A);
        new byte[] { 0xD9, 0xD5, 0x05, 0xF9, 0x20, 0xA1, 0x63, 0xD7 }.CopyTo(left, slot);
        fs.AddFile("db-journal", left);
        await using SqliteDatabase db = await OpenAsync(fs, Options(JournalMode.Persist));
        int start = fs.Operations;

        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            await MarkAsync(tx, 2, 0x22);
            await tx.CommitAsync(None);
        }

        List<string> trace = TraceFrom(fs, start);
        int guard = trace.IndexOf("Write db-journal @" + slot + "+8");
        Assert.True(guard >= 0, string.Join('\n', trace));
        Assert.True(guard < trace.IndexOf("Sync db-journal"));
        Assert.True(guard < trace.IndexOf("Write db-journal @0+12"));
        Assert.Equal(new byte[8], fs.ReadFile("db-journal")!.AsSpan(slot, 8).ToArray());
    }

    [Fact]
    public async Task The_stale_header_guard_zeroes_the_segment_header_of_a_longer_journal_the_engine_left()
    {
        FaultFileSystem fs = Fixture();
        // A spilled PERSIST transaction: pages 2 to 4 in the first segment, page 1 in a second one at the slot.
        int slot = (int)RollbackJournal.Align(512 + 3 * Record);
        await using (SqliteDatabase db = await OpenAsync(fs, Options(JournalMode.Persist, cachePages: 2)))
        {
            await using WriteTransaction tx = await db.BeginWriteAsync(None);
            for (uint page = 2; page <= 4; page++)
                await MarkAsync(tx, page, 0xAA);
            await tx.CommitAsync(None);
        }
        byte[] magic = [0xD9, 0xD5, 0x05, 0xF9, 0x20, 0xA1, 0x63, 0xD7];
        Assert.Equal(magic, fs.ReadFile("db-journal")!.AsSpan(slot, 8).ToArray());
        await using SqliteDatabase again = await OpenAsync(fs, Options(JournalMode.Persist));
        int start = fs.Operations;

        // Pages 2 and 3, then page 1 at the commit: three records end where the old second segment began.
        await using (WriteTransaction tx = await again.BeginWriteAsync(None))
        {
            await MarkAsync(tx, 2, 0x22);
            await MarkAsync(tx, 3, 0x33);
            await tx.CommitAsync(None);
        }

        List<string> trace = TraceFrom(fs, start);
        int guard = trace.IndexOf("Write db-journal @" + slot + "+8");
        Assert.True(guard >= 0 && guard < trace.IndexOf("Sync db-journal"), string.Join('\n', trace));
        Assert.Equal(new byte[8], fs.ReadFile("db-journal")!.AsSpan(slot, 8).ToArray());
    }

    [Fact]
    public async Task The_stale_header_guard_leaves_a_slot_without_the_magic()
    {
        FaultFileSystem fs = Fixture();
        int slot = (int)RollbackJournal.Align(512 + 2 * Record);
        byte[] left = new byte[slot + 64];
        left.AsSpan(512).Fill(0x5A);
        fs.AddFile("db-journal", left);
        await using SqliteDatabase db = await OpenAsync(fs, Options(JournalMode.Persist));
        int start = fs.Operations;

        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            await MarkAsync(tx, 2, 0x22);
            await tx.CommitAsync(None);
        }

        Assert.DoesNotContain("Write db-journal @" + slot + "+8", TraceFrom(fs, start));
    }

    [Fact]
    public async Task A_read_only_open_refuses_a_hot_journal_and_a_writable_one_rolls_it_back()
    {
        FaultFileSystem fs = Fixture();
        byte[] before = fs.ReadFile("db")!;
        int start;
        await using (SqliteDatabase db = await OpenAsync(fs))
        {
            start = fs.Operations;
            await using WriteTransaction tx = await db.BeginWriteAsync(None);
            await MarkAsync(tx, 2, 0x22);
            await tx.CommitAsync(None);
        }
        // Just before the database's sync: its pages written and kept, the journal synced and hot.
        int dbSync = fs.Trace.First(op => op.Index >= start && op.Kind == FileOperationKind.Sync && op.Path == "db").Index;
        FaultFileSystem crashed = fs.Crash(dbSync, LossPattern.KeepUnsynced, seed: 0, inFlightFrom: start);
        Assert.NotEqual(before, crashed.ReadFile("db"));

        await Assert.ThrowsAsync<DatabaseProtocolException>(() => OpenAsync(crashed, Options() with { ReadOnly = true }));
        await using (await OpenAsync(crashed)) { }

        Assert.Equal(before, crashed.ReadFile("db"));
        Assert.Empty(crashed.ReadFile("db-journal")!);
    }

    // As pager.c does: the records before the broken one are restored, and nothing from it on.
    [Fact]
    public async Task A_hot_journals_playback_stops_at_a_record_whose_checksum_is_wrong()
    {
        FaultFileSystem fs = Fixture();
        byte[] before = fs.ReadFile("db")!;
        await using (SqliteDatabase db = await OpenAsync(fs))
        {
            await using WriteTransaction tx = await db.BeginWriteAsync(None);
            for (uint page = 2; page <= 4; page++)
                await MarkAsync(tx, page, 0xEE);
            await tx.CommitAsync(None);
        }
        int dbSync = fs.Trace.First(op => op.Kind == FileOperationKind.Sync && op.Path == "db").Index;
        FaultFileSystem crashed = fs.Crash(dbSync, LossPattern.KeepUnsynced, seed: 0, inFlightFrom: 0);
        byte[] journal = crashed.ReadFile("db-journal")!;
        // The second record, page 3's: the first byte of its content that the checksum covers.
        journal[512 + Record + 4 + PageSize % 200] ^= 1;
        var broken = new FaultFileSystem();
        broken.AddFile("db", crashed.ReadFile("db")!);
        broken.AddFile("db-journal", journal);

        await using (await OpenAsync(broken)) { }

        byte[] image = broken.ReadFile("db")!;
        Assert.Equal(Mark(before, PageSize, 2), Mark(image, PageSize, 2));
        Assert.Equal((0xEE, 0xEE), (Mark(image, PageSize, 3), Mark(image, PageSize, 4)));
    }

    [Theory]
    [MemberData(nameof(CrashCases))]
    public async Task A_crash_at_any_operation_of_a_shrinking_commit_keeps_the_dropped_pages_until_it_commits(
        int modeValue,
        int patternValue
    )
    {
        var mode = (JournalMode)modeValue;
        FaultFileSystem fs = Fixture();
        int start;
        byte[] before;
        await using (SqliteDatabase db = await OpenAsync(fs, Options(mode)))
        {
            await using (WriteTransaction first = await db.BeginWriteAsync(None))
            {
                await MarkAsync(first, 5, 0x55);
                await first.CommitAsync(None);
            }
            before = fs.ReadFile("db")!;
            start = fs.Operations;
            await using WriteTransaction tx = await db.BeginWriteAsync(None);
            await MarkAsync(tx, 8, 0x88);
            await tx.SetPageCountAsync(4, None);
            await tx.CommitAsync(None);
        }
        byte[] after = fs.ReadFile("db")!;
        Assert.Equal(4 * PageSize, after.Length);

        for (int at = start; at <= fs.Operations; at++)
        {
            FaultFileSystem crashed = fs.Crash(at, (LossPattern)patternValue, seed: at, inFlightFrom: start);
            await using (await OpenAsync(crashed, Options(mode))) { }
            byte[] image = crashed.ReadFile("db")!;
            Assert.True(image.AsSpan().SequenceEqual(before) || image.AsSpan().SequenceEqual(after), $"crash at {at}");
        }
    }

    public static TheoryData<int, int> CrashCases()
    {
        var data = new TheoryData<int, int>();
        foreach (JournalMode mode in Enum.GetValues<JournalMode>())
        {
            foreach (LossPattern pattern in Enum.GetValues<LossPattern>())
            {
                // DELETE mode creates its journal in every transaction: decision 4's window, counted in phase 6.
                if (mode != JournalMode.Delete || pattern != LossPattern.DirectoryLoss)
                    data.Add((int)mode, (int)pattern);
            }
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(CrashCases))]
    public async Task A_crash_at_any_operation_of_a_commit_leaves_the_state_before_or_after_it(int modeValue, int patternValue)
    {
        var mode = (JournalMode)modeValue;
        var pattern = (LossPattern)patternValue;
        FaultFileSystem fs = Fixture();
        int start;
        byte[] before;
        await using (SqliteDatabase db = await OpenAsync(fs, Options(mode)))
        {
            await using (WriteTransaction first = await db.BeginWriteAsync(None))
            {
                await MarkAsync(first, 5, 0x55);
                await first.CommitAsync(None);
            }
            before = fs.ReadFile("db")!;
            start = fs.Operations;
            await using WriteTransaction tx = await db.BeginWriteAsync(None);
            await MarkAsync(tx, 2, 0x22);
            await MarkAsync(tx, 3, 0x33);
            uint grown = await tx.AllocatePageAsync(None);
            await MarkAsync(tx, grown, 0x77);
            await tx.CommitAsync(None);
        }
        byte[] after = fs.ReadFile("db")!;
        int end = fs.Operations;
        Assert.NotEqual(before, after);

        for (int at = start; at <= end; at++)
        {
            FaultFileSystem crashed = fs.Crash(at, pattern, seed: at, inFlightFrom: start);
            await using (await OpenAsync(crashed, Options(mode))) { }
            byte[] image = crashed.ReadFile("db")!;
            if (at == end)
                Assert.Equal(after, image);
            else
                Assert.True(image.AsSpan().SequenceEqual(before) || image.AsSpan().SequenceEqual(after), $"crash at {at}");
        }
    }
}
