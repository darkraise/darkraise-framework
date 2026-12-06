using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Jobs;
using Darkraise.Jobs.Storage;

namespace Darkraise.Tests.Jobs.Storage;

public class DurableJsonFileTests : IDisposable
{
    private static readonly byte[] ByteOrderMark = [0xEF, 0xBB, 0xBF];

    private readonly string _dir;
    private readonly string _file;
    private readonly string _backup;
    private readonly JobsRecordingLogger _logger = new();

    public DurableJsonFileTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "darkraise_durable_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_dir);
        _file = Path.Combine(_dir, "jobs.json");
        _backup = _file + ".bak";
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, true);
        }
        catch { }
        GC.SuppressFinalize(this);
    }

    private static List<JobRecord> Jobs(string id) => [new JobRecord { Id = id, JobTypeName = "T" }];

    private static bool IsValid(List<JobRecord> list) => list.All(j => j is not null && j.Id is not null);

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes))[..16];

    private DurableFileOptions Options(bool restartEmpty = false) => new(false, restartEmpty, _logger);

    private Task<List<JobRecord>?> ReadAsync(bool restartEmpty = false) =>
        DurableJsonFile.ReadAsync(_file, JobStorageJsonContext.Default.ListJobRecord, IsValid, Options(restartEmpty), default);

    private Task WriteAsync(List<JobRecord> value) =>
        DurableJsonFile.WriteAsync(_file, value, JobStorageJsonContext.Default.ListJobRecord, Options(), default);

    private async Task<byte[]> WriteBackupAsync(string id)
    {
        await WriteAsync(Jobs(id));
        File.Move(_file, _backup);
        return File.ReadAllBytes(_backup);
    }

    private string[] CorruptedCopies(string fileName) => Directory.GetFiles(_dir, fileName + ".corrupted-*");

    private static string CorruptedMessage(string filePath, string copyPath)
    {
        var file = filePath.EndsWith(".bak", StringComparison.Ordinal) ? filePath[..^4] : filePath;
        return $"Job storage file '{filePath}' is unreadable and has no readable backup. Repair or delete both '{file}' and '{file}.bak'; the unreadable content is kept as '{copyPath}'.";
    }

    [Fact]
    public async Task Read_returns_null_when_file_and_backup_are_missing()
    {
        var result = await ReadAsync();

        Assert.Null(result);
        Assert.Empty(Directory.GetFileSystemEntries(_dir));
    }

    [Fact]
    public async Task Write_keeps_the_previous_content_as_backup()
    {
        await WriteAsync(Jobs("a"));
        var first = File.ReadAllBytes(_file);

        await WriteAsync(Jobs("b"));
        var result = await ReadAsync();

        Assert.Equal("b", Assert.Single(result!).Id);
        Assert.Equal(first, File.ReadAllBytes(_backup));
        Assert.False(File.Exists(_file + ".tmp"));
    }

    [Fact]
    public async Task Write_output_starts_with_the_byte_order_mark()
    {
        var value = Jobs("a");

        await WriteAsync(value);
        var bytes = File.ReadAllBytes(_file);

        Assert.Equal(ByteOrderMark, bytes[..3]);
        Assert.Equal(JsonSerializer.SerializeToUtf8Bytes(value, JobStorageJsonContext.Default.ListJobRecord), bytes[3..]);
    }

    [Fact]
    public async Task Read_loads_a_file_with_or_without_a_byte_order_mark()
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(Jobs("a"), JobStorageJsonContext.Default.ListJobRecord);

        File.WriteAllBytes(_file, [.. ByteOrderMark, .. json]);
        var withMark = await ReadAsync();
        File.WriteAllBytes(_file, json);
        var withoutMark = await ReadAsync();

        Assert.Equal("a", Assert.Single(withMark!).Id);
        Assert.Equal("a", Assert.Single(withoutMark!).Id);
    }

    [Fact]
    public async Task Read_restores_a_missing_file_from_its_backup()
    {
        var backupBytes = await WriteBackupAsync("a");

        var result = await ReadAsync();

        Assert.Equal("a", Assert.Single(result!).Id);
        Assert.Equal(backupBytes, File.ReadAllBytes(_file));
        Assert.Equal(backupBytes, File.ReadAllBytes(_backup));
        var warning = Assert.Single(_logger.Warnings);
        Assert.Equal(
            $"Job storage file '{_file}' was missing and was restored from '{_backup}': a write was interrupted or the file was removed. Nothing acknowledged is lost.",
            warning
        );
    }

    [Fact]
    public async Task Read_restores_an_unreadable_file_and_keeps_its_bytes()
    {
        var backupBytes = await WriteBackupAsync("a");
        var corrupt = Encoding.UTF8.GetBytes("{ not json");
        File.WriteAllBytes(_file, corrupt);
        var copy = _file + ".corrupted-" + Hash(corrupt);

        var result = await ReadAsync();

        Assert.Equal("a", Assert.Single(result!).Id);
        Assert.Equal(backupBytes, File.ReadAllBytes(_file));
        Assert.Equal(backupBytes, File.ReadAllBytes(_backup));
        Assert.Equal(corrupt, File.ReadAllBytes(copy));
        var warning = Assert.Single(_logger.Warnings);
        Assert.Equal(
            $"Job storage file '{_file}' was unreadable and was restored from '{_backup}'; the unreadable copy is kept as '{copy}'. The last change to the file is lost.",
            warning
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Read_throws_and_changes_nothing_without_a_readable_backup(bool withUnreadableBackup)
    {
        var corrupt = Encoding.UTF8.GetBytes("{ not json");
        File.WriteAllBytes(_file, corrupt);
        var backupBytes = Encoding.UTF8.GetBytes("{ also not json");
        if (withUnreadableBackup)
        {
            File.WriteAllBytes(_backup, backupBytes);
        }
        var copy = _file + ".corrupted-" + Hash(corrupt);

        for (var read = 0; read < 3; read++)
        {
            var exception = await Assert.ThrowsAsync<JobStorageCorruptedException>(() => ReadAsync());

            Assert.Equal(_file, exception.FilePath);
            Assert.Equal(copy, exception.PreservedCopyPath);
            Assert.Equal(CorruptedMessage(_file, copy), exception.Message);
        }

        Assert.Equal(corrupt, File.ReadAllBytes(_file));
        Assert.Equal(copy, Assert.Single(CorruptedCopies("jobs.json")));
        if (withUnreadableBackup)
        {
            Assert.Equal(backupBytes, File.ReadAllBytes(_backup + ".corrupted-" + Hash(backupBytes)));
            Assert.Equal(backupBytes, File.ReadAllBytes(_backup));
        }
    }

    [Fact]
    public async Task Read_throws_naming_the_backup_when_the_file_is_missing()
    {
        var backupBytes = Encoding.UTF8.GetBytes("{ also not json");
        File.WriteAllBytes(_backup, backupBytes);
        var copy = _backup + ".corrupted-" + Hash(backupBytes);

        var exception = await Assert.ThrowsAsync<JobStorageCorruptedException>(() => ReadAsync());

        Assert.Equal(_backup, exception.FilePath);
        Assert.Equal(copy, exception.PreservedCopyPath);
        Assert.Equal(CorruptedMessage(_backup, copy), exception.Message);
        Assert.Equal(backupBytes, File.ReadAllBytes(copy));
        Assert.False(File.Exists(_file));
    }

    [Fact]
    public async Task Two_corruptions_leave_two_kept_copies()
    {
        await WriteBackupAsync("a");
        var first = Encoding.UTF8.GetBytes("{ first");
        var second = Encoding.UTF8.GetBytes("{ second");

        File.WriteAllBytes(_file, first);
        await ReadAsync();
        File.WriteAllBytes(_file, second);
        await ReadAsync();

        Assert.Equal(2, CorruptedCopies("jobs.json").Length);
        Assert.Equal(first, File.ReadAllBytes(_file + ".corrupted-" + Hash(first)));
        Assert.Equal(second, File.ReadAllBytes(_file + ".corrupted-" + Hash(second)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("""[{ "id": null, "jobTypeName": "T" }]""")]
    public async Task Content_the_store_never_writes_is_unreadable(string content)
    {
        await WriteBackupAsync("a");
        File.WriteAllText(_file, content);

        var result = await ReadAsync();

        Assert.Equal("a", Assert.Single(result!).Id);
        Assert.Single(CorruptedCopies("jobs.json"));
    }

    [Fact]
    public async Task Restart_empty_mode_removes_what_it_cannot_read()
    {
        var corrupt = Encoding.UTF8.GetBytes("{ not json");
        var backupBytes = Encoding.UTF8.GetBytes("{ also not json");
        File.WriteAllBytes(_file, corrupt);
        File.WriteAllBytes(_backup, backupBytes);

        var result = await ReadAsync(restartEmpty: true);

        Assert.Null(result);
        Assert.False(File.Exists(_file));
        Assert.False(File.Exists(_backup));
        Assert.Equal(corrupt, File.ReadAllBytes(_file + ".corrupted-" + Hash(corrupt)));
        Assert.Equal(backupBytes, File.ReadAllBytes(_backup + ".corrupted-" + Hash(backupBytes)));
        var warning = Assert.Single(_logger.Warnings);
        Assert.Equal(
            $"Job history file '{_file}' was unreadable and has no readable backup; it restarts empty. The unreadable copies are kept beside it.",
            warning
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_access_error_is_not_corruption(bool withValidBackup)
    {
        Directory.CreateDirectory(_file);
        var backupBytes = withValidBackup ? await WriteBackupToAsync("a") : null;

        var exception = await Record.ExceptionAsync(() => ReadAsync());

        Assert.NotNull(exception);
        Assert.IsNotType<JobStorageCorruptedException>(exception);
        Assert.True(exception is UnauthorizedAccessException or IOException, exception.GetType().FullName);
        Assert.Empty(Directory.GetFileSystemEntries(_dir, "*.corrupted-*"));
        Assert.True(Directory.Exists(_file));
        if (backupBytes is not null)
        {
            Assert.Equal(backupBytes, File.ReadAllBytes(_backup));
        }
    }

    private async Task<byte[]> WriteBackupToAsync(string id)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(Jobs(id), JobStorageJsonContext.Default.ListJobRecord);
        byte[] bytes = [.. ByteOrderMark, .. json];
        await File.WriteAllBytesAsync(_backup, bytes);
        return bytes;
    }
}
