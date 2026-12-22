using System.Buffers.Binary;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Malformed;

// A5 and D11 for the rollback journal: an impossible header fails as malformed; a bad record ends the playback.
public sealed class MalformedJournalTests
{
    private const string Fixture = "hot-spilled.db";
    private const int PageSize = 1024;
    private const int Record = PageSize + 8;
    private static readonly CancellationToken None = CancellationToken.None;

    // The fixture's journal: segments at 0 and 4096, each with a 512-byte header.
    private static byte[] Journal() => SqliteFixtures.Bytes(Fixture + "-journal");

    private static async Task<FaultFileSystem> OpenAsync(byte[] journal)
    {
        var fs = new FaultFileSystem();
        fs.AddFile("db", SqliteFixtures.Bytes(Fixture));
        fs.AddFile("db-journal", journal);
        await using (await SqliteDatabase.OpenAsync(fs, "db", new SqliteEngineOptions(), None)) { }
        return fs;
    }

    private static void Put(byte[] journal, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32BigEndian(journal.AsSpan(offset), value);

    [Theory]
    [InlineData(20, 3u)]
    [InlineData(20, 0u)]
    [InlineData(20, 131072u)]
    [InlineData(24, 1000u)]
    [InlineData(24, 256u)]
    [InlineData(8, 1_000_000u)]
    [InlineData(4096 + 24, 2048u)]
    [InlineData(4096 + 8, 1_000_000u)]
    public async Task An_impossible_header_fails_as_malformed(int offset, uint value)
    {
        byte[] journal = Journal();
        Put(journal, offset, value);

        await Assert.ThrowsAsync<DatabaseProtocolException>(() => OpenAsync(journal));
    }

    [Fact]
    public async Task A_journal_cut_inside_its_records_fails_as_malformed()
    {
        byte[] journal = Journal()[..(512 + Record + 100)];

        await Assert.ThrowsAsync<DatabaseProtocolException>(() => OpenAsync(journal));
    }

    [Theory]
    [InlineData(512 + 4 + PageSize)]
    [InlineData(512)]
    [InlineData(512 + Record)]
    public async Task A_record_with_a_bad_checksum_or_page_number_ends_the_playback(int offset)
    {
        byte[] journal = Journal();
        Put(journal, offset, offset == 512 + Record ? (uint)(0x40000000 / PageSize + 1) : 0u);

        FaultFileSystem fs = await OpenAsync(journal);

        Assert.False(await RollbackJournal.IsHotAsync(fs, "db-journal", None));
        // The database is truncated to the first header's page count whatever the records held.
        Assert.Equal(11 * PageSize, fs.ReadFile("db")!.Length);
    }

    [Fact]
    public async Task A_second_segment_with_a_wrong_magic_ends_the_playback_after_the_first()
    {
        byte[] journal = Journal();
        journal[4096] ^= 0xFF;

        FaultFileSystem fs = await OpenAsync(journal);

        Assert.Equal(11 * PageSize, fs.ReadFile("db")!.Length);
    }

    // Neither field is under a checksum: believed, they would write a page two gigabytes past the file.
    [Fact]
    public async Task A_page_count_past_what_the_files_can_hold_fails_as_malformed_before_any_write()
    {
        byte[] journal = Journal();
        Put(journal, 16, uint.MaxValue);
        Put(journal, 512, 0x0020_0000);
        var fs = new FaultFileSystem();
        fs.AddFile("db", SqliteFixtures.Bytes(Fixture));
        fs.AddFile("db-journal", journal);

        await Assert.ThrowsAsync<DatabaseProtocolException>(async () =>
            await SqliteDatabase.OpenAsync(fs, "db", new SqliteEngineOptions(), None)
        );

        Assert.Empty(fs.Trace);
    }
}
