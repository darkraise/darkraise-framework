using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Darkraise.Jobs;
using Darkraise.Jobs.Storage;

namespace Darkraise.Tests.Jobs.Storage;

public class FileJobStorageDurabilityTests : IDisposable
{
    private const string JobsFile = "jobs.json";
    private const string RecurringFile = "recurring.json";

    private readonly List<string> _directories = [];
    private readonly List<FileJobStorage> _stores = [];

    public void Dispose()
    {
        foreach (var store in _stores)
        {
            store.Dispose();
        }

        foreach (var directory in _directories)
        {
            try
            {
                Directory.Delete(directory, true);
            }
            catch { }
        }

        GC.SuppressFinalize(this);
    }

    private string NewDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "darkraise_durable_" + Guid.NewGuid().ToString("N")[..8]);
        _directories.Add(directory);
        return directory;
    }

    private FileJobStorage Open(string directory, JobsRecordingLogger? logger = null)
    {
        var store = new FileJobStorage(new FileStorageOptions { Directory = directory }, logger ?? new JobsRecordingLogger());
        _stores.Add(store);
        return store;
    }

    private static JobRecord Job(string id, JobState state = JobState.Enqueued) =>
        new()
        {
            Id = id,
            JobTypeName = "TestJob, TestAssembly",
            State = state,
            CreatedAt = DateTime.UtcNow,
            MaxRetries = 3,
        };

    private static RecurringJobRecord Recurring(string id) =>
        new()
        {
            Id = id,
            JobTypeName = "TestJob, TestAssembly",
            CronExpression = "* * * * *",
            CreatedAt = DateTime.UtcNow,
        };

    private static JobHistoryEntry Entry(string reason) =>
        new()
        {
            State = JobState.Processing,
            Timestamp = DateTime.UtcNow,
            Reason = reason,
        };

    private static Task AddAsync(FileJobStorage store, string file, string id) =>
        file == JobsFile ? store.CreateJobAsync(Job(id)) : store.UpsertRecurringJobAsync(Recurring(id));

    private static async Task<List<string>> ReadIdsAsync(FileJobStorage store, string file) =>
        file == JobsFile
            ? [.. (await store.GetJobsByStateAsync(JobState.Enqueued)).Select(job => job.Id).Order()]
            : [.. (await store.GetAllRecurringJobsAsync()).Select(job => job.Id).Order()];

    private static List<string> ParseIds(string path, string file)
    {
        var json = File.ReadAllText(path);
        return file == JobsFile
            ? [.. JsonSerializer.Deserialize(json, JobStorageJsonContext.Default.ListJobRecord)!.Select(job => job.Id).Order()]
            :
            [
                .. JsonSerializer
                    .Deserialize(json, JobStorageJsonContext.Default.ListRecurringJobRecord)!
                    .Select(job => job.Id)
                    .Order(),
            ];
    }

    private static string[] KeptCopies(string path) =>
        Directory.GetFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + ".corrupted-*");

    private static string KeptCopyName(string path, byte[] bytes) =>
        path + ".corrupted-" + Convert.ToHexStringLower(SHA256.HashData(bytes))[..16];

    [Theory]
    [InlineData(JobsFile)]
    [InlineData(RecurringFile)]
    public async Task An_unreadable_file_is_restored_from_its_backup(string file)
    {
        var directory = NewDirectory();
        var store = Open(directory);
        await AddAsync(store, file, "first");
        await AddAsync(store, file, "second");
        var path = Path.Combine(directory, file);
        var backup = await File.ReadAllBytesAsync(path + ".bak");
        await File.WriteAllTextAsync(path, "{ not json");

        var ids = await ReadIdsAsync(store, file);

        Assert.Equal(new[] { "first" }, ids);
        Assert.Equal(new[] { "first" }, ParseIds(path, file));
        var copy = Assert.Single(KeptCopies(path));
        Assert.Matches(new Regex(Regex.Escape(path + ".corrupted-") + "[0-9a-f]{16}$"), copy);
        Assert.Equal("{ not json"u8.ToArray(), await File.ReadAllBytesAsync(copy));
        Assert.Equal(backup, await File.ReadAllBytesAsync(path + ".bak"));
    }

    [Theory]
    [InlineData(JobsFile)]
    [InlineData(RecurringFile)]
    public async Task An_unreadable_file_without_a_readable_backup_throws_on_every_operation(string file)
    {
        var directory = NewDirectory();
        var store = Open(directory);
        await AddAsync(store, file, "first");
        await AddAsync(store, file, "second");
        var path = Path.Combine(directory, file);
        await File.WriteAllTextAsync(path, "{ not json");
        await File.WriteAllTextAsync(path + ".bak", "[ not json either");
        var corrupt = await File.ReadAllBytesAsync(path);

        Func<Task>[] operations =
            file == JobsFile
                ?
                [
                    () => store.CreateJobAsync(Job("third")),
                    () => store.GetJobAsync("first"),
                    () => store.FetchNextJobAsync("server"),
                ]
                :
                [
                    () => store.UpsertRecurringJobAsync(Recurring("third")),
                    () => store.GetRecurringJobAsync("first"),
                    () => store.GetAllRecurringJobsAsync(),
                ];

        foreach (var operation in operations)
        {
            var exception = await Assert.ThrowsAsync<JobStorageCorruptedException>(operation);
            Assert.Equal(path, exception.FilePath);
            Assert.True(File.Exists(exception.PreservedCopyPath));
            Assert.Contains($"'{path}'", exception.Message);
            Assert.Contains($"'{path}.bak'", exception.Message);
        }

        Assert.Equal(corrupt, await File.ReadAllBytesAsync(path));
        Assert.Single(KeptCopies(path));
        Assert.Single(KeptCopies(path + ".bak"));
    }

    [Fact]
    public async Task A_missing_file_is_restored_from_its_backup()
    {
        var directory = NewDirectory();
        var store = Open(directory);
        await AddAsync(store, JobsFile, "first");
        await AddAsync(store, JobsFile, "second");
        var path = Path.Combine(directory, JobsFile);
        File.Delete(path);

        var ids = await ReadIdsAsync(store, JobsFile);

        Assert.Equal(new[] { "first" }, ids);
        Assert.True(File.Exists(path));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("""[{"id": null, "jobTypeName": "TestJob, TestAssembly"}]""")]
    [InlineData(
        """[{"id": "same", "jobTypeName": "TestJob, TestAssembly"}, {"id": "same", "jobTypeName": "TestJob, TestAssembly"}]"""
    )]
    public async Task Files_the_store_never_writes_are_unreadable(string content)
    {
        var directory = NewDirectory();
        var store = Open(directory);
        await AddAsync(store, JobsFile, "first");
        await AddAsync(store, JobsFile, "second");
        var path = Path.Combine(directory, JobsFile);
        await File.WriteAllTextAsync(path, content);

        var ids = await ReadIdsAsync(store, JobsFile);

        Assert.Equal(new[] { "first" }, ids);
        Assert.Single(KeptCopies(path));
    }

    [Fact]
    public async Task An_unreadable_history_file_is_restored_from_its_backup()
    {
        var directory = NewDirectory();
        var store = Open(directory);
        await store.AddHistoryEntryAsync("job", Entry("one"));
        await store.AddHistoryEntryAsync("job", Entry("two"));
        var path = Path.Combine(directory, "history", "job.json");
        var backup = await File.ReadAllBytesAsync(path + ".bak");
        await File.WriteAllTextAsync(path, "{ not json");

        var history = await store.GetJobHistoryAsync("job");

        Assert.Equal("one", Assert.Single(history).Reason);
        var copy = Assert.Single(KeptCopies(path));
        Assert.Equal("{ not json"u8.ToArray(), await File.ReadAllBytesAsync(copy));
        Assert.Equal(backup, await File.ReadAllBytesAsync(path + ".bak"));
    }

    [Fact]
    public async Task An_unreadable_history_file_without_a_backup_restarts_empty()
    {
        var directory = NewDirectory();
        var store = Open(directory);
        await store.AddHistoryEntryAsync("job", Entry("one"));
        var path = Path.Combine(directory, "history", "job.json");
        var corrupt = "{ not json"u8.ToArray();
        await File.WriteAllBytesAsync(path, corrupt);

        await store.AddHistoryEntryAsync("job", Entry("two"));
        var history = await store.GetJobHistoryAsync("job");

        Assert.Equal("two", Assert.Single(history).Reason);
        var copy = KeptCopyName(path, corrupt);
        Assert.True(File.Exists(copy));
        Assert.Equal(corrupt, await File.ReadAllBytesAsync(copy));
    }

    [Fact]
    public async Task A_restore_is_reported_once()
    {
        var unreadableDirectory = NewDirectory();
        var unreadableLogger = new JobsRecordingLogger();
        var unreadableStore = Open(unreadableDirectory, unreadableLogger);
        await AddAsync(unreadableStore, JobsFile, "first");
        await AddAsync(unreadableStore, JobsFile, "second");
        var unreadablePath = Path.Combine(unreadableDirectory, JobsFile);
        var corrupt = "{ not json"u8.ToArray();
        await File.WriteAllBytesAsync(unreadablePath, corrupt);

        await ReadIdsAsync(unreadableStore, JobsFile);
        await ReadIdsAsync(unreadableStore, JobsFile);

        var unreadableWarning = Assert.Single(unreadableLogger.Warnings);
        Assert.Contains($"'{unreadablePath}'", unreadableWarning);
        Assert.Contains($"'{KeptCopyName(unreadablePath, corrupt)}'", unreadableWarning);
        Assert.Contains("The last change to the file is lost.", unreadableWarning);

        var missingDirectory = NewDirectory();
        var missingLogger = new JobsRecordingLogger();
        var missingStore = Open(missingDirectory, missingLogger);
        await AddAsync(missingStore, JobsFile, "first");
        await AddAsync(missingStore, JobsFile, "second");
        var missingPath = Path.Combine(missingDirectory, JobsFile);
        File.Delete(missingPath);

        await ReadIdsAsync(missingStore, JobsFile);
        await ReadIdsAsync(missingStore, JobsFile);

        var missingWarning = Assert.Single(missingLogger.Warnings);
        Assert.Contains($"'{missingPath}'", missingWarning);
        Assert.Contains("The last change to the file may be lost.", missingWarning);
    }

    [Fact]
    public async Task Purging_a_job_deletes_its_history_file_and_backup()
    {
        var directory = NewDirectory();
        var store = Open(directory);
        await store.CreateJobAsync(Job("gone", JobState.Deleted));
        await store.AddHistoryEntryAsync("gone", Entry("one"));
        await store.AddHistoryEntryAsync("gone", Entry("two"));
        var path = Path.Combine(directory, "history", "gone.json");
        Assert.True(File.Exists(path + ".bak"));

        await store.PurgeJobsAsync(DateTime.UtcNow, DateTime.UtcNow);

        Assert.False(File.Exists(path));
        Assert.False(File.Exists(path + ".bak"));
        Assert.False(File.Exists(path + ".tmp"));
    }

    private static string[] HistoryFilesOf(string directory, string id) =>
        Directory.GetFiles(Path.Combine(directory, "history"), id + ".json*");

    [Fact]
    public async Task Purging_deletes_the_corrupted_copies()
    {
        var directory = NewDirectory();
        var store = Open(directory);
        var old = Job("old", JobState.Succeeded);
        old.CompletedAt = DateTime.UtcNow.AddDays(-1);
        await store.CreateJobAsync(old);
        await store.CreateJobAsync(Job("old-2"));
        var history = Path.Combine(directory, "history");
        var path = Path.Combine(history, "old.json");
        await File.WriteAllBytesAsync(path, "{ not json"u8.ToArray());
        Assert.Empty(await store.GetJobHistoryAsync("old"));
        Assert.True(File.Exists(KeptCopyName(path, "{ not json"u8.ToArray())));
        await File.WriteAllTextAsync(path + ".bak.corrupted-0000000000000000", "junk");
        await File.WriteAllTextAsync(path + ".corrupted-ffffffffffffffff.tmp", "junk");
        var survivor = Path.Combine(history, "old-2.json.corrupted-0000000000000000");
        await File.WriteAllTextAsync(survivor, "junk");

        Assert.Equal(1, await store.PurgeJobsAsync(DateTime.UtcNow, DateTime.UtcNow));

        Assert.Empty(HistoryFilesOf(directory, "old"));
        Assert.True(File.Exists(survivor));
        Assert.Null(await store.GetJobAsync("old"));
    }

    [Fact]
    public async Task A_failed_history_delete_keeps_the_record()
    {
        var directory = NewDirectory();
        var logger = new JobsRecordingLogger();
        var store = Open(directory, logger);
        await store.CreateJobAsync(Job("kept", JobState.Deleted));
        await store.AddHistoryEntryAsync("kept", Entry("one"));
        await store.AddHistoryEntryAsync("kept", Entry("two"));
        var path = Path.Combine(directory, "history", "kept.json");
        store.DeleteFileForTest = file =>
        {
            if (file == path + ".bak")
                throw new IOException("locked");
            File.Delete(file);
        };

        Assert.Equal(0, await store.PurgeJobsAsync(DateTime.UtcNow, DateTime.UtcNow));

        Assert.NotNull(await store.GetJobAsync("kept"));
        Assert.Equal(["one", "two"], (await store.GetJobHistoryAsync("kept")).Select(entry => entry.Reason));
        Assert.True(File.Exists(path));
        Assert.Equal(
            $"Job kept was not purged: '{path}.bak' could not be deleted; the next purge tries again.",
            Assert.Single(logger.Warnings)
        );

        store.DeleteFileForTest = null;
        Assert.Equal(1, await store.PurgeJobsAsync(DateTime.UtcNow, DateTime.UtcNow));

        Assert.Null(await store.GetJobAsync("kept"));
        Assert.Empty(HistoryFilesOf(directory, "kept"));
    }

    [Theory]
    [InlineData("io")]
    [InlineData("access")]
    public async Task An_unlistable_history_directory_warns_and_still_purges(string failure)
    {
        var directory = NewDirectory();
        var logger = new JobsRecordingLogger();
        var store = Open(directory, logger);
        await store.CreateJobAsync(Job("gone", JobState.Deleted));
        await store.AddHistoryEntryAsync("gone", Entry("one"));
        var history = Path.Combine(directory, "history");
        Exception thrown = failure == "io" ? new IOException("unreadable") : new UnauthorizedAccessException("unreadable");
        store.EnumerateFilesForTest = (_, _) => throw thrown;

        Assert.Equal(1, await store.PurgeJobsAsync(DateTime.UtcNow, DateTime.UtcNow));

        Assert.Null(await store.GetJobAsync("gone"));
        Assert.Equal(
            $"History directory '{history}' could not be listed (unreadable); jobs purged now keep their .corrupted-* copies.",
            Assert.Single(logger.Warnings)
        );
    }

    [Fact]
    public async Task A_missing_history_directory_purges_without_a_warning()
    {
        var directory = NewDirectory();
        var logger = new JobsRecordingLogger();
        var store = Open(directory, logger);
        await store.CreateJobAsync(Job("gone", JobState.Deleted));
        store.EnumerateFilesForTest = (path, _) => throw new DirectoryNotFoundException(path);

        Assert.Equal(1, await store.PurgeJobsAsync(DateTime.UtcNow, DateTime.UtcNow));

        Assert.Null(await store.GetJobAsync("gone"));
        Assert.Empty(logger.Warnings);
    }
}
