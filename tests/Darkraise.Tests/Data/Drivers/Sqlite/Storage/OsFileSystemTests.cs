using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Storage;

// D2's registry key and D12's real file system, without the reference tool.
public sealed class OsFileSystemTests : IDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "sqlite-os-" + Guid.NewGuid().ToString("N"));

    public OsFileSystemTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task A_file_reached_through_a_linked_folder_and_a_linked_file_has_one_storage()
    {
        string real = Path.Combine(_folder, "real");
        Directory.CreateDirectory(real);
        string path = Path.Combine(real, "test.db");
        await File.WriteAllBytesAsync(path, new byte[100]);
        string folderLink = Path.Combine(_folder, "linked");
        string fileLink = Path.Combine(_folder, "file.db");
        try
        {
            Directory.CreateSymbolicLink(folderLink, real);
            File.CreateSymbolicLink(fileLink, Path.Combine("linked", "test.db"));
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            Assert.Skip("this account cannot create symbolic links: " + e.Message);
        }

        await using StorageLease direct = await DatabaseStorage.OpenAsync(
            OsFileSystem.Instance,
            path,
            new StorageOptions(),
            None
        );
        await using StorageLease viaFolder = await DatabaseStorage.OpenAsync(
            OsFileSystem.Instance,
            Path.Combine(folderLink, "test.db"),
            new StorageOptions(),
            None
        );
        await using StorageLease viaFile = await DatabaseStorage.OpenAsync(
            OsFileSystem.Instance,
            fileLink,
            new StorageOptions(),
            None
        );

        Assert.Same(direct.Storage, viaFolder.Storage);
        Assert.Same(direct.Storage, viaFile.Storage);
        Assert.Equal(OsFileSystem.Instance.Canonicalize(path), direct.Storage.Path);
    }

    // macOS (D4): the database file is held for the process alone, and D2's checks still reach the journal and the log.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Without_byte_range_locks_the_database_file_is_held_exclusively_and_commits_work(bool wal)
    {
        var system = new OsFileSystem(rangeLocks: false);
        string path = Path.Combine(_folder, "exclusive.db");
        for (byte round = 1; round <= 2; round++)
        {
            await using SqliteDatabase db = await SqliteDatabase.OpenAsync(system, path, new SqliteEngineOptions(), None);
            if (wal)
                await db.SwitchToWalAsync(None);
            for (int commit = 0; commit < 2; commit++)
            {
                await using WriteTransaction tx = await db.BeginWriteAsync(None);
                (await tx.GetWritablePageAsync(1, None))[63]++;
                await tx.CommitAsync(None);
            }
            Assert.Throws<IOException>(() => File.OpenRead(path).Dispose());
            using ReadTransaction read = await db.BeginReadAsync(None);
            Assert.Equal(2u * round, read.Header.UserVersion);
        }
    }

    [Fact]
    public async Task The_journal_and_the_log_of_a_private_database_are_private()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Unix permissions only");
            return;
        }
        const UnixFileMode owner = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        string path = Path.Combine(_folder, "private.db");
        await File.WriteAllBytesAsync(path, []);
        File.SetUnixFileMode(path, owner);

        await using SqliteDatabase db = await SqliteDatabase.OpenAsync(path, new SqliteEngineOptions(), None);
        await db.SwitchToWalAsync(None);

        Assert.Equal(owner, File.GetUnixFileMode(path + "-journal"));
        Assert.Equal(owner, File.GetUnixFileMode(path + "-wal"));
    }

    [Theory]
    [InlineData("-journal")]
    [InlineData("-wal")]
    public async Task A_journal_or_log_that_is_a_symbolic_link_is_refused_and_its_target_left_alone(string suffix)
    {
        string path = Path.Combine(_folder, "new.db");
        string target = Path.Combine(_folder, "target.txt");
        await File.WriteAllTextAsync(target, "precious");
        try
        {
            File.CreateSymbolicLink(path + suffix, target);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            Assert.Skip("this account cannot create symbolic links: " + e.Message);
        }

        await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
        {
            await using SqliteDatabase db = await SqliteDatabase.OpenAsync(path, new SqliteEngineOptions(), None);
            await db.SwitchToWalAsync(None);
        });

        Assert.Equal("precious", await File.ReadAllTextAsync(target));
    }

    [Fact]
    public void A_missing_file_keeps_its_name_under_a_resolved_folder()
    {
        string path = Path.Combine(_folder, "missing.db");

        Assert.Equal(
            Path.Combine(OsFileSystem.Instance.Canonicalize(_folder), "missing.db"),
            OsFileSystem.Instance.Canonicalize(path)
        );
    }

    [Fact]
    public async Task Reads_writes_truncates_and_syncs_reach_the_file()
    {
        string path = Path.Combine(_folder, "file.bin");

        using (SqliteFile file = await OsFileSystem.Instance.OpenAsync(path, SqliteOpenMode.ReadWriteCreate, None))
        {
            await file.WriteAsync(2, new byte[] { 7, 8, 9 }, None);
            await file.SyncAsync(None);
            await file.TruncateAsync(4, None);
            byte[] buffer = new byte[8];
            Assert.Equal(4, await file.ReadAsync(0, buffer, None));
            Assert.Equal(4, await file.GetLengthAsync(None));
        }

        Assert.Equal(new byte[] { 0, 0, 7, 8 }, await File.ReadAllBytesAsync(path));
        await OsFileSystem.Instance.DeleteAsync(path, None);
        Assert.False(OsFileSystem.Instance.Exists(path));
        await OsFileSystem.Instance.DeleteAsync(path, None);
    }

    [Fact]
    public void The_lock_scope_follows_the_system()
    {
        LockScope expected =
            OperatingSystem.IsWindows() ? LockScope.Handle
            : OperatingSystem.IsMacOS() || OperatingSystem.IsFreeBSD() ? LockScope.None
            : LockScope.Process;

        Assert.Equal(expected, OsFileSystem.Instance.LockScope);
    }

    [Fact]
    public async Task A_temporary_file_reads_back_and_leaves_nothing_named_behind()
    {
        string[] before = Directory.GetFiles(Path.GetTempPath(), "darkraise-sqlite-*.tmp");
        using (SqliteFile file = await OsFileSystem.Instance.OpenTemporaryAsync(None))
        {
            await file.WriteAsync(0, new byte[] { 1, 2, 3 }, None);
            byte[] buffer = new byte[3];
            Assert.Equal(3, await file.ReadAsync(0, buffer, None));
            Assert.Equal(new byte[] { 1, 2, 3 }, buffer);
            if (!OperatingSystem.IsWindows())
                Assert.Subset(before.ToHashSet(), Directory.GetFiles(Path.GetTempPath(), "darkraise-sqlite-*.tmp").ToHashSet());
        }
        Assert.Subset(before.ToHashSet(), Directory.GetFiles(Path.GetTempPath(), "darkraise-sqlite-*.tmp").ToHashSet());
    }

    [Fact]
    public void A_super_journal_counts_as_present_when_it_is_a_non_empty_file_or_no_regular_file()
    {
        string folder = Path.Combine(Path.GetTempPath(), "darkraise-super-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string empty = Path.Combine(folder, "empty");
            string full = Path.Combine(folder, "full");
            File.WriteAllBytes(empty, []);
            File.WriteAllBytes(full, [1]);

            Assert.False(OsFileSystem.Instance.SuperJournalPresent(empty));
            Assert.False(OsFileSystem.Instance.SuperJournalPresent(Path.Combine(folder, "missing")));
            Assert.True(OsFileSystem.Instance.SuperJournalPresent(full));
            Assert.True(OsFileSystem.Instance.SuperJournalPresent(folder));
            if (OperatingSystem.IsWindows())
            {
                foreach (
                    string remote in new[]
                    {
                        @"\\unreachable.invalid\share\super",
                        @"\/unreachable.invalid/share/super",
                        @"/\unreachable.invalid\share\super",
                        @"\\?\UNC\unreachable.invalid\share\super",
                        empty + ":stream",
                    }
                )
                    Assert.True(OsFileSystem.Instance.SuperJournalPresent(remote), remote);
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
