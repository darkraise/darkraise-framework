using Darkraise.Win32UI.Automation.FileSystem;

namespace Darkraise.Win32UI.Tests.Automation.FileSystem;

public class FileWatcherTests : IDisposable
{
    readonly string _testDir;

    public FileWatcherTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), "darkraise_fwtest_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_testDir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_testDir, true);
        }
        catch { }
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void Watch_NullPath_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => FileWatcher.Watch(null!, _ => { }));
    }

    [Fact]
    public void Watch_NullCallback_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => FileWatcher.Watch(_testDir, null!));
    }

    [Fact]
    public void Watch_SetsPath()
    {
        using var watcher = FileWatcher.Watch(_testDir, _ => { });
        Assert.Equal(_testDir, watcher.Path);
    }

    [Fact]
    public void Watch_WithFilter_SetsFilter()
    {
        using var watcher = FileWatcher.Watch(_testDir, "*.txt", _ => { });
        Assert.Equal("*.txt", watcher.Filter);
    }

    [Fact]
    public void Watch_DefaultFilter_IsStar()
    {
        using var watcher = FileWatcher.Watch(_testDir, _ => { });
        Assert.Equal("*", watcher.Filter);
    }

    [Fact]
    public void IsPaused_InitiallyFalse()
    {
        using var watcher = FileWatcher.Watch(_testDir, _ => { });
        Assert.False(watcher.IsPaused);
    }

    [Fact]
    public void Pause_SetsIsPausedTrue()
    {
        using var watcher = FileWatcher.Watch(_testDir, _ => { });
        watcher.Pause();
        Assert.True(watcher.IsPaused);
    }

    [Fact]
    public void Resume_SetsIsPausedFalse()
    {
        using var watcher = FileWatcher.Watch(_testDir, _ => { });
        watcher.Pause();
        Assert.True(watcher.IsPaused);
        watcher.Resume();
        Assert.False(watcher.IsPaused);
    }

    [Fact]
    public void Dispose_CanBeCalledMultipleTimes()
    {
        var watcher = FileWatcher.Watch(_testDir, _ => { });
        watcher.Dispose();
        watcher.Dispose(); // should not throw
    }

    [Fact]
    public async Task Watch_DetectsCreatedFile()
    {
        var tcs = new TaskCompletionSource<FileWatchChange>();
        using var watcher = FileWatcher.Watch(_testDir, args => tcs.TrySetResult(args));

        var filePath = Path.Combine(_testDir, "test.txt");
        await File.WriteAllTextAsync(filePath, "hello");

        var result = await Task.WhenAny(tcs.Task, Task.Delay(5000));
        Assert.Equal(tcs.Task, result);

        var args = await tcs.Task;
        Assert.Contains("test.txt", args.FullPath);
        Assert.Equal("test.txt", args.Name);
    }

    [Fact]
    public async Task Watch_DetectsDeletedFile()
    {
        var filePath = Path.Combine(_testDir, "todelete.txt");
        await File.WriteAllTextAsync(filePath, "hello");

        var events = new List<FileWatchChange>();
        using var watcher = FileWatcher.Watch(_testDir, args => events.Add(args));

        // Short delay to ensure watcher is ready
        await Task.Delay(100);

        File.Delete(filePath);

        await Task.Delay(1000);
        Assert.Contains(events, e => e.ChangeType == FileWatchChangeType.Deleted);
    }

    [Fact]
    public async Task Watch_WithFilter_OnlyMatchesFilter()
    {
        var events = new List<FileWatchChange>();
        using var watcher = FileWatcher.Watch(_testDir, "*.txt", args => events.Add(args));

        // Create a .log file (should NOT be detected by *.txt filter)
        await File.WriteAllTextAsync(Path.Combine(_testDir, "other.log"), "ignored");
        await Task.Delay(500);

        // Create a .txt file (should be detected)
        await File.WriteAllTextAsync(Path.Combine(_testDir, "found.txt"), "detected");
        await Task.Delay(500);

        Assert.DoesNotContain(events, e => e.Name == "other.log");
        Assert.Contains(events, e => e.Name == "found.txt");
    }

    [Fact]
    public void FileWatchEventArgs_Properties()
    {
        var args = new FileWatchChange("/path/to/file.txt", "file.txt", FileWatchChangeType.Created);
        Assert.Equal("/path/to/file.txt", args.FullPath);
        Assert.Equal("file.txt", args.Name);
        Assert.Equal(FileWatchChangeType.Created, args.ChangeType);
    }

    [Fact]
    public void FileWatchChangeType_HasExpectedValues()
    {
        Assert.Equal(0, (int)FileWatchChangeType.Created);
        Assert.Equal(1, (int)FileWatchChangeType.Changed);
        Assert.Equal(2, (int)FileWatchChangeType.Deleted);
        Assert.Equal(3, (int)FileWatchChangeType.Renamed);
    }

    static bool WaitFor(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                return false;
            Thread.Sleep(20);
        }
        return true;
    }

    [Fact]
    public void Watch_WithSubdirectories_ReportsAChangeInASubfolder()
    {
        var sub = Directory.CreateDirectory(Path.Combine(_testDir, "sub")).FullName;
        var changes = new System.Collections.Concurrent.ConcurrentQueue<FileWatchChange>();
        using var watcher = FileWatcher.Watch(_testDir, "*.txt", true, changes.Enqueue, null);

        File.WriteAllText(Path.Combine(sub, "a.txt"), "x");

        Assert.True(
            WaitFor(() => changes.Any(change => change.FullPath == Path.Combine(sub, "a.txt"))),
            "no change was reported for the file in the subfolder"
        );
    }

    [Fact]
    public void Watch_WithoutSubdirectories_IgnoresASubfolder_ButReportsTheFolderItself()
    {
        var sub = Directory.CreateDirectory(Path.Combine(_testDir, "sub")).FullName;
        var changes = new System.Collections.Concurrent.ConcurrentQueue<FileWatchChange>();
        using var watcher = FileWatcher.Watch(_testDir, "*.txt", false, changes.Enqueue, null);

        File.WriteAllText(Path.Combine(sub, "a.txt"), "x");
        File.WriteAllText(Path.Combine(_testDir, "b.txt"), "x");

        Assert.True(WaitFor(() => changes.Any(change => change.Name == "b.txt")), "the folder's own file was not reported");
        Assert.DoesNotContain(changes, change => change.FullPath.StartsWith(sub, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Watch_ReportsAnError_WhenTheWatchedFolderIsDeleted()
    {
        var watched = Directory.CreateDirectory(Path.Combine(_testDir, "watched")).FullName;
        var errors = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        using var watcher = FileWatcher.Watch(watched, "*", false, _ => { }, errors.Enqueue);

        Directory.Delete(watched, true);

        Assert.True(WaitFor(() => !errors.IsEmpty), "deleting the watched folder reported no error");
    }

    [Fact]
    public void Watch_TheShortOverloads_DoNotWatchSubfolders()
    {
        Directory.CreateDirectory(Path.Combine(_testDir, "sub"));
        var changes = new System.Collections.Concurrent.ConcurrentQueue<FileWatchChange>();
        using var watcher = FileWatcher.Watch(_testDir, changes.Enqueue);

        File.WriteAllText(Path.Combine(_testDir, "sub", "a.txt"), "x");
        File.WriteAllText(Path.Combine(_testDir, "b.txt"), "x");

        Assert.True(WaitFor(() => changes.Any(change => change.Name == "b.txt")), "the folder's own file was not reported");
        Assert.DoesNotContain(changes, change => change.Name.EndsWith("a.txt", StringComparison.OrdinalIgnoreCase));
    }
}
