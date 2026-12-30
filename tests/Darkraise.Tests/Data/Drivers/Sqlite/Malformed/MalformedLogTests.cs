using System.Buffers.Binary;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Storage;
using Darkraise.Data.Drivers.Sqlite.Wal;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;
using static Darkraise.Tests.Data.Drivers.Sqlite.Wal.Logs;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Malformed;

// A5 and D11 for the write-ahead log: as in SQLite, a log ends at its first unsound frame and one without a sound header
// holds nothing; a log that claims what cannot be is malformed. Nothing else is thrown.
public sealed class MalformedLogTests
{
    // Three commits of one page each: page 2 marked 1, 2 and 3 in frames 1 to 3.
    private static async Task<(byte[] Database, byte[] Log)> SampleAsync()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs);
        for (byte mark = 1; mark <= 3; mark++)
            await CommitAsync(db, (2, mark));
        return (fs.ReadFile("db")!, fs.ReadFile("db-wal")!);
    }

    private static async Task<byte> MarkAfterOpenAsync(byte[] database, byte[] log)
    {
        var fs = new FaultFileSystem();
        fs.AddFile("db", database);
        fs.AddFile("db-wal", log);
        await using SqliteDatabase db = await OpenAsync(fs);
        byte mark = await MarkOfAsync(db.Engine.Store, 2);
        await CommitAsync(db, (3, 0x33));
        Assert.Equal((mark, (byte)0x33), (await MarkOfAsync(db.Engine.Store, 2), await MarkOfAsync(db.Engine.Store, 3)));
        return mark;
    }

    [Theory]
    [InlineData(0, 0x377F0681u)]
    [InlineData(8, 1000u)]
    [InlineData(8, 256u)]
    [InlineData(8, 131072u)]
    [InlineData(16, 0u)]
    [InlineData(24, 0u)]
    public async Task A_log_without_a_sound_header_holds_nothing(int offset, uint value)
    {
        (byte[] database, byte[] log) = await SampleAsync();
        BinaryPrimitives.WriteUInt32BigEndian(log.AsSpan(offset), value);

        Assert.Equal(Mark(database, PageSize, 2), await MarkAfterOpenAsync(database, log));
        Assert.Equal(Mark(database, PageSize, 2), await MarkAfterOpenAsync(database, log[..20]));
    }

    [Fact]
    public async Task A_sound_header_of_another_format_version_is_refused()
    {
        (byte[] database, byte[] log) = await SampleAsync();
        BinaryPrimitives.WriteUInt32BigEndian(log.AsSpan(4), 3_007_001);
        WalHeader.WriteChecksum(log.AsSpan(24), default(WalChecksum).Add(log.AsSpan(0, 24), bigEndian: false));

        await Assert.ThrowsAsync<DatabaseProtocolException>(() => MarkAfterOpenAsync(database, log));
    }

    // Each cut of the second frame: its page number, commit field, salts, checksum and content.
    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(12)]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(WalFrame.HeaderSize)]
    [InlineData(Frame - 4)]
    public async Task A_log_ends_before_its_first_unsound_frame(int offset)
    {
        (byte[] database, byte[] log) = await SampleAsync();
        log[WalHeader.Size + Frame + offset + 3] ^= 1;

        Assert.Equal(1, await MarkAfterOpenAsync(database, log));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(WalFrame.HeaderSize)]
    [InlineData(Frame - 1)]
    public async Task A_log_cut_inside_a_frame_ends_before_it(int kept)
    {
        (byte[] database, byte[] log) = await SampleAsync();
        Assert.Equal(2, await MarkAfterOpenAsync(database, log[..(WalHeader.Size + 2 * Frame + kept)]));
    }

    [Fact]
    public async Task A_frame_of_page_0_ends_the_log_even_with_a_sound_checksum()
    {
        (byte[] database, byte[] log) = await SampleAsync();
        Assert.Equal(1, await MarkAfterOpenAsync(database, Sealed(log, (frame, page, pages) => (frame == 2 ? 0 : page, pages))));
    }

    [Fact]
    public async Task A_commit_that_states_more_pages_than_the_file_and_the_log_hold_is_malformed()
    {
        (byte[] database, byte[] log) = await SampleAsync();
        byte[] most = Sealed(log, (frame, page, _) => (page, 9u + 3 + 1));
        byte[] tooMany = Sealed(log, (frame, page, _) => (page, 9u + 3 + 2));

        Assert.Equal(3, await MarkAfterOpenAsync(database, most));
        await Assert.ThrowsAsync<DatabaseProtocolException>(() => MarkAfterOpenAsync(database, tooMany));
        await Assert.ThrowsAsync<DatabaseProtocolException>(() =>
            MarkAfterOpenAsync(database, Sealed(log, (_, page, _) => (page, uint.MaxValue)))
        );
    }

    [Fact]
    public async Task A_frame_past_the_page_count_is_never_written_into_the_database()
    {
        (byte[] database, byte[] log) = await SampleAsync();
        var fs = new FaultFileSystem();
        fs.AddFile("db", database);
        fs.AddFile("db-wal", Sealed(log, (frame, page, pages) => (frame == 1 ? 4_000_000_000 : page, pages)));

        await using (await OpenAsync(fs)) { }

        Assert.Equal(9 * PageSize, fs.ReadFile("db")!.Length);
        Assert.Equal(3, Mark(fs.ReadFile("db")!, PageSize, 2));
    }

    // A log that holds page 1 brings its own page size; this one holds page 2 alone.
    [Fact]
    public async Task A_log_without_page_1_and_of_another_page_size_is_malformed()
    {
        (_, byte[] log) = await SampleAsync();
        byte[] database = SqliteFixtures.Bytes("page-1024.db");
        await Assert.ThrowsAsync<DatabaseProtocolException>(() => MarkAfterOpenAsync(database, log));
    }

    [Fact]
    public async Task Any_byte_changed_in_a_native_log_opens_or_fails_as_a_database_error()
    {
        byte[] database = SqliteFixtures.Bytes("wal.db");
        byte[] log = SqliteFixtures.Bytes("wal.db-wal");
        for (int at = 0; at < log.Length; at += at < 200 ? 1 : 97)
        {
            foreach (bool resealed in new[] { false, true })
            {
                byte[] changed = [.. log];
                changed[at] ^= 0x41;
                if (resealed && at >= WalHeader.Size)
                    changed = Sealed(changed, (_, page, pages) => (page, pages));
                var fs = new FaultFileSystem();
                fs.AddFile("db", database);
                fs.AddFile("db-wal", changed);
                try
                {
                    await using SqliteDatabase db = await OpenAsync(fs);
                    using ReadTransaction read = await db.BeginReadAsync(None);
                    await IntegrityCheck.RunAsync(read, SqliteFixtures.Shapes("wal.db"), None);
                }
                catch (DatabaseException) { }
            }
        }
    }

    // The log with each frame's page number and commit field replaced and its checksums made sound again.
    private static byte[] Sealed(byte[] image, Func<int, uint, uint, (uint Page, uint Pages)> change)
    {
        byte[] log = [.. image];
        Assert.True(WalHeader.TryParse(log, out WalHeader? header));
        WalChecksum running = header.Checksum;
        int size = WalFrame.Size(header.PageSize);
        for (int number = 1, at = WalHeader.Size; at + size <= log.Length; number++, at += size)
        {
            Span<byte> frame = log.AsSpan(at, size);
            (uint page, uint pages) = change(number, SqliteFixtures.ReadUInt32(log, at), SqliteFixtures.ReadUInt32(log, at + 4));
            running = WalFrame.Write(frame, header, page, pages, frame[WalFrame.HeaderSize..], running);
        }
        return log;
    }
}
