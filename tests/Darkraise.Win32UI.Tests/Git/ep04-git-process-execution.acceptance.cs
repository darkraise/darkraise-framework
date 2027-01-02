using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Git;

namespace Darkraise.Win32UI.Tests.Git;

[CollectionDefinition("Ep04AcceptanceWindows", DisableParallelization = true)]
public sealed class Ep04AcceptanceWindowsGroup;

// Acceptance tests of the EP-04 spec (git process execution) that need the Windows launcher and job containment.
[Collection("Ep04AcceptanceWindows")]
public sealed class Ep04GitProcessExecutionWindowsAcceptanceTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "darkraise-ep04-qa-win", Guid.NewGuid().ToString("N"));
    private readonly string _home;
    private readonly GitExecutable _git;
    private readonly List<IDisposable> _cleanup = [];

    public Ep04GitProcessExecutionWindowsAcceptanceTests()
    {
        _home = Path.Combine(_root, "home");
        Directory.CreateDirectory(_home);
        File.WriteAllText(Path.Combine(_home, ".gitconfig"), string.Empty);
        _git =
            GitExecutable.ResolveAsync().GetAwaiter().GetResult()
            ?? throw new InvalidOperationException("git is required to run these tests.");
    }

    public void Dispose()
    {
        foreach (var item in _cleanup)
        {
            try
            {
                item.Dispose();
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
            { }
        }
        for (var attempt = 0; attempt < 5 && Directory.Exists(_root); attempt++)
        {
            try
            {
                foreach (var file in Directory.GetFiles(_root, "*", SearchOption.AllDirectories))
                    File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(_root, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }
    }

    private GitRunner JobRunner(GitProcessScheduler? scheduler, IGitRunObserver? observer = null) =>
        new(
            _git,
            new GitRunnerOptions
            {
                Isolation = new GitIsolation(_home),
                Containment = new WindowsJobContainment(),
                Scheduler = scheduler,
                Observer = observer,
            }
        );

    private string Dir(string name)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(path);
        return path;
    }

    private ProcessStartInfo StartInfo(string directory, params string[] arguments)
    {
        var start = new ProcessStartInfo(_git.Path)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = directory,
        };
        start.Environment["HOME"] = _home;
        start.Environment["USERPROFILE"] = _home;
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        return start;
    }

    private static async Task<GitRunResult> RunAsync(GitRunner runner, string directory, bool read, params string[] arguments)
    {
        var result = await runner.RunAsync(new GitInvocation(directory, arguments) { IsRead = read }).WaitAsync(Patience);
        Assert.True(result.Success, $"git {string.Join(' ', arguments)}: {result.StandardError}");
        return result;
    }

    private sealed class Gate(Action entered) : Stream
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _entered;

        public void Release() => _release.TrySetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _entered, 1) == 0)
                entered();
            await _release.Task.WaitAsync(cancellationToken);
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class CountingObserver : IGitRunObserver
    {
        public int Started;

        public void OnStarted(GitRunStarted run) => Interlocked.Increment(ref Started);

        public void OnCompleted(GitRunCompleted run) { }
    }

    // ---------------------------------------------------------------- A1

    [Fact(DisplayName = "A1: every standard stream of a git started through WindowsJobContainment.Launch is an async FileStream")]
    public async Task a1_streams_are_async_file_streams()
    {
        var launched = new WindowsJobContainment().Launch(StartInfo(Dir("repo"), "hash-object", "--stdin"));
        Assert.NotNull(launched);
        try
        {
            foreach (
                var (name, stream) in new[]
                {
                    ("StandardInput", launched.StandardInput),
                    ("StandardOutput", launched.StandardOutput),
                    ("StandardError", launched.StandardError),
                }
            )
            {
                var file = Assert.IsType<FileStream>(stream);
                Assert.True(file.IsAsync, $"{name} is not an asynchronous FileStream");
            }

            await launched.StandardInput.DisposeAsync();
            Assert.True(launched.Process.WaitForExit(30_000), "git did not end when its stdin closed");
            Assert.Equal(0, launched.Process.ExitCode);
        }
        finally
        {
            launched.Scope.Terminate();
            launched.StandardOutput.Dispose();
            launched.StandardError.Dispose();
            launched.Process.Dispose();
            launched.Scope.Dispose();
        }
    }

    // ---------------------------------------------------------------- A2

    [Fact(DisplayName = "A2: 64 gits blocked on stdin leave the thread pool free (work item runs within 100 ms)")]
    [Trait("Category", "Timing")]
    public async Task a2_blocked_gits_do_not_hold_pool_threads()
    {
        var observer = new CountingObserver();
        var runner = JobRunner(scheduler: null, observer);
        var directory = Dir("repo");
        var entered = 0;
        var gates = Enumerable.Range(0, 64).Select(_ => new Gate(() => Interlocked.Increment(ref entered))).ToList();
        var runs = gates
            .Select(gate =>
                runner.RunAsync(new GitInvocation(directory, ["hash-object", "--stdin"]) { StandardInputStream = gate })
            )
            .ToList();
        try
        {
            var stopwatch = Stopwatch.StartNew();
            while (Volatile.Read(ref entered) < 64 || observer.Started < 64)
            {
                Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(120), $"only {entered} of 64 gits reached their stdin");
                await Task.Delay(20);
            }
            await Task.Delay(1000);

            var best = TimeSpan.MaxValue;
            for (var probe = 0; probe < 3; probe++)
            {
                var timer = Stopwatch.StartNew();
                await Task.Run(() => { });
                var elapsed = timer.Elapsed;
                if (elapsed < best)
                    best = elapsed;
                await Task.Delay(100);
            }
            Assert.True(best < TimeSpan.FromMilliseconds(100), $"a thread-pool work item waited {best.TotalMilliseconds:F0} ms");
        }
        finally
        {
            foreach (var gate in gates)
                gate.Release();
            await Task.WhenAll(runs).WaitAsync(Patience);
        }
    }

    // ---------------------------------------------------------------- A3, A31: launcher seam

    private static readonly ReaderWriterLockSlim? StartLock = WindowsProcessLauncher.ProcessStartLock.Value;

    [Fact(DisplayName = "A3: a second CreateFileW on a launched git's pipe name fails while that git runs")]
    public async Task a3_no_other_client_can_attach()
    {
        Assert.NotNull(StartLock);
        var names = new List<string>();
        Func<string> naming = () =>
        {
            var name = $@"\\.\pipe\darkraise-qa-a3-{Environment.ProcessId}-{Guid.NewGuid():N}";
            names.Add(name);
            return name;
        };

        using var job = new JobObject();
        var (process, input, output, error) = WindowsProcessLauncher.Launch(
            StartInfo(Dir("repo"), "hash-object", "--stdin"),
            job.Handle,
            StartLock,
            naming
        );
        try
        {
            Assert.Equal(3, names.Count);
            Assert.False(process.HasExited, "git ended before the attach attempts");

            var control = NativeMethods.CreateFileW(
                $@"\\.\pipe\darkraise-qa-a3-absent-{Guid.NewGuid():N}",
                NativeMethods.GENERIC_READ,
                3,
                0,
                NativeMethods.OPEN_EXISTING,
                0,
                0
            );
            Assert.Equal(-1, control);
            Assert.Equal(2, System.Runtime.InteropServices.Marshal.GetLastPInvokeError());

            foreach (var name in names)
            {
                foreach (
                    var access in new[]
                    {
                        NativeMethods.GENERIC_READ,
                        NativeMethods.GENERIC_WRITE,
                        NativeMethods.GENERIC_READ | NativeMethods.GENERIC_WRITE,
                    }
                )
                {
                    var handle = NativeMethods.CreateFileW(name, access, 3, 0, NativeMethods.OPEN_EXISTING, 0, 0);
                    var lastError = System.Runtime.InteropServices.Marshal.GetLastPInvokeError();
                    if (handle != -1)
                        _ = NativeMethods.CloseHandle(handle);
                    Assert.True(handle == -1, $"a second client attached to {name} with access {access:X}");
                    Assert.NotEqual(2, lastError);
                }
            }
            Assert.False(process.HasExited, "git ended during the attach attempts");

            await input.DisposeAsync();
            Assert.True(process.WaitForExit(30_000));
        }
        finally
        {
            job.Terminate();
            output.Dispose();
            error.Dispose();
            input.Dispose();
            process.Dispose();
        }
    }

    private static int HandleCount()
    {
        using var self = Process.GetCurrentProcess();
        return self.HandleCount;
    }

    [Fact(DisplayName = "A31: a pipe that cannot be created throws Win32Exception, starts no git and leaks no handle")]
    public async Task a31_pipe_creation_failure_leaks_nothing()
    {
        Assert.NotNull(StartLock);
        var directory = Dir("repo");
        var marker = Path.Combine(directory, "launched.txt");

        string Unique() => $@"\\.\pipe\darkraise-qa-a31-{Environment.ProcessId}-{Guid.NewGuid():N}";

        // Each plan names the pipes of one attempt; a repeated name makes the later CreateNamedPipeW (first instance) fail.
        var plans = new Func<Func<string>>[]
        {
            () => () => "this is not a pipe name",
            () =>
            {
                var first = Unique();
                var calls = 0;
                return () => ++calls == 1 ? first : first;
            },
            () =>
            {
                var first = Unique();
                var second = Unique();
                var calls = 0;
                return () =>
                    ++calls switch
                    {
                        1 => first,
                        2 => second,
                        _ => first,
                    };
            },
        };

        foreach (var plan in plans)
        {
            // One warm-up attempt so lazy one-time handles do not count.
            using (var warm = new JobObject())
            {
                Assert.Throws<Win32Exception>(() =>
                    WindowsProcessLauncher.Launch(
                        StartInfo(directory, "-c", "alias.mk=!echo launched > launched.txt", "mk"),
                        warm.Handle,
                        StartLock,
                        plan()
                    )
                );
            }

            var steady = false;
            for (var attempt = 0; attempt < 6 && !steady; attempt++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                var before = HandleCount();
                using (var job = new JobObject())
                {
                    Assert.Throws<Win32Exception>(() =>
                        WindowsProcessLauncher.Launch(
                            StartInfo(directory, "-c", "alias.mk=!echo launched > launched.txt", "mk"),
                            job.Handle,
                            StartLock,
                            plan()
                        )
                    );
                }
                GC.Collect();
                GC.WaitForPendingFinalizers();
                steady = HandleCount() == before;
                if (!steady)
                    await Task.Delay(50);
            }
            Assert.True(steady, "the handle count never returned to its value before the failed launch");
        }

        await Task.Delay(500);
        Assert.False(File.Exists(marker), "a git process was started for a launch that threw");
    }

    // ---------------------------------------------------------------- A4

    [Fact(
        DisplayName = "A4: the new launcher pipes more than 64 KiB through sh and cat, relays hook output, and serves a local fetch"
    )]
    public async Task a4_launcher_end_to_end()
    {
        var runner = JobRunner(scheduler: null);
        var directory = Dir("plain");
        var payload = new byte[300_000];
        new Random(4).NextBytes(payload);

        // (a) an alias through sh and cat: the same bytes come back, and the run ends when stdin closes.
        var fromBytes = await runner
            .RunAsync(new GitInvocation(directory, ["-c", "alias.through=!cat", "through"]) { StandardInput = payload })
            .WaitAsync(Patience);
        Assert.Equal(0, fromBytes.ExitCode);
        Assert.Equal(payload, fromBytes.StandardOutput);

        using var stream = new MemoryStream(payload);
        var fromStream = await runner
            .RunAsync(new GitInvocation(directory, ["-c", "alias.through=!cat", "through"]) { StandardInputStream = stream })
            .WaitAsync(Patience);
        Assert.Equal(0, fromStream.ExitCode);
        Assert.Equal(payload, fromStream.StandardOutput);

        // (b) a hook writing more than 64 KiB to stdout and to stderr: both arrive whole in StandardError.
        var repository = Dir("hooked");
        await RunAsync(runner, repository, false, "init", "-q");
        var hook = Path.Combine(repository, ".git", "hooks", "pre-commit");
        Directory.CreateDirectory(Path.GetDirectoryName(hook)!);
        await File.WriteAllTextAsync(
            hook,
            "#!/bin/sh\nhead -c 100000 /dev/zero | tr '\\0' 'a'\necho\nhead -c 100000 /dev/zero | tr '\\0' 'b' >&2\necho >&2\nexit 0\n",
            new UTF8Encoding(false)
        );
        var commit = await RunAsync(runner, repository, false, "commit", "--allow-empty", "-q", "-m", "hooked");
        Assert.Contains(new string('a', 100_000), commit.StandardError, StringComparison.Ordinal);
        Assert.Contains(new string('b', 100_000), commit.StandardError, StringComparison.Ordinal);

        // (c) a fetch from a local repository runs git-upload-pack through the launcher.
        var source = Dir("source");
        await RunAsync(runner, source, false, "init", "-q");
        await File.WriteAllTextAsync(Path.Combine(source, "f.txt"), "content");
        await RunAsync(runner, source, false, "add", "--", "f.txt");
        await RunAsync(runner, source, false, "commit", "-q", "-m", "one");
        var expected = (await RunAsync(runner, source, true, "rev-parse", "HEAD")).OutputText.Trim();
        var destination = Dir("destination");
        await RunAsync(runner, destination, false, "init", "-q");
        var fetch = await RunAsync(runner, destination, false, "fetch", source, "HEAD");
        Assert.Equal(0, fetch.ExitCode);
        var fetched = (await RunAsync(runner, destination, true, "rev-parse", "FETCH_HEAD")).OutputText.Trim();
        Assert.Equal(expected, fetched);
    }

    // ---------------------------------------------------------------- A18

    [Fact(
        DisplayName = "A18: cancelling a run launched in the job ends git and every descendant within 2 s with no process-table walk"
    )]
    public async Task a18_job_cancellation_ends_the_tree()
    {
        var runner = JobRunner(scheduler: null);
        var directory = Dir("repo");
        using var source = new CancellationTokenSource();
        var script = "(while :; do echo beat >> beat.txt; sleep 1; done) & echo ready; wait";
        await using var process = runner.Start(
            new GitInvocation(directory, ["-c", $"alias.slow=!{script}", "slow"]),
            source.Token
        );
        using var reader = new StreamReader(process.StandardOutput, Encoding.UTF8);
        Assert.Equal("ready", await reader.ReadLineAsync().WaitAsync(Patience));
        var beats = Path.Combine(directory, "beat.txt");
        await WaitUntilAsync(() => File.Exists(beats), "the descendant to start");

        var stopwatch = Stopwatch.StartNew();
        await source.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => process.Completion.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(2), $"took {stopwatch.Elapsed}");
        Assert.Equal("", await reader.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(0, process.TreeKillsForTest);

        // No descendant is left writing.
        await Task.Delay(200);
        var length = new FileInfo(beats).Length;
        await Task.Delay(TimeSpan.FromSeconds(2.5));
        Assert.Equal(length, new FileInfo(beats).Length);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!condition())
        {
            if (stopwatch.Elapsed > TimeSpan.FromSeconds(30))
                throw new TimeoutException($"Timed out waiting for: {what}");
            await Task.Delay(10);
        }
    }

    // ---------------------------------------------------------------- A24

    [Fact(DisplayName = "A24: a run whose git exited while a descendant holds its stdout no longer holds a slot")]
    public async Task a24_the_slot_frees_when_git_exits()
    {
        var scheduler = new GitProcessScheduler(globalLimit: 1, repositoryLimit: 1);
        var runner = JobRunner(scheduler);
        var directory = Dir("repo");
        using var source = new CancellationTokenSource();

        var orphaning = runner.RunAsync(
            new GitInvocation(directory, ["-c", "alias.orphan=!sleep 90 & echo ready", "orphan"])
            {
                OperationId = "QA24-orphaning",
            },
            source.Token
        );
        try
        {
            await WaitUntilAsync(
                () => scheduler.Snapshot().Holders.Any(entry => entry.OperationId == "QA24-orphaning"),
                "the run to be admitted"
            );
            await WaitUntilAsync(() => scheduler.Snapshot().Holders.Count == 0, "git to exit and free its slot");
            Assert.False(orphaning.IsCompleted, "the first run ended: the descendant no longer holds its stdout");

            var next = await runner
                .RunAsync(
                    new GitInvocation(directory, ["hash-object", "--stdin"])
                    {
                        OperationId = "QA24-next",
                        StandardInput = Array.Empty<byte>(),
                    }
                )
                .WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(next.Success, next.StandardError);
            Assert.False(orphaning.IsCompleted, "the descendant ended before the next run was admitted");
        }
        finally
        {
            await source.CancelAsync();
            try
            {
                await orphaning.WaitAsync(Patience);
            }
            catch (OperationCanceledException) { }
        }
    }
}
