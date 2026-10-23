using System.Diagnostics;
using System.Text;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class GitProcessLauncherTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "darkraise-git-tests", Guid.NewGuid().ToString("N"));
    private readonly GitExecutable _git;
    private readonly GitIsolation _isolation;

    public GitProcessLauncherTests()
    {
        var home = Path.Combine(_root, "home");
        Directory.CreateDirectory(home);
        File.WriteAllText(Path.Combine(home, ".gitconfig"), string.Empty);
        _git =
            GitExecutable.ResolveAsync().GetAwaiter().GetResult()
            ?? throw new InvalidOperationException("git 2.43.1+ is required to run these tests.");
        _isolation = new GitIsolation(home);
    }

    // Starts git with Process.Start, as a host launcher would start it inside its containment, and records which path
    // the runner took.
    private sealed class FakeLauncher(bool launches) : IGitProcessContainment, IGitProcessLauncher
    {
        public int Launched;
        public int Contained;
        public int Disposed;
        public bool ScopeDisposeThrows;
        public bool OutputDisposed;

        public GitLaunchedProcess? Launch(ProcessStartInfo startInfo)
        {
            if (!launches)
                return null;
            Interlocked.Increment(ref Launched);
            var process = Process.Start(startInfo) ?? throw new InvalidOperationException("git did not start.");
            return new GitLaunchedProcess(
                process,
                new Scope(this),
                process.StandardInput.BaseStream,
                new TrackingStream(process.StandardOutput.BaseStream, () => OutputDisposed = true),
                process.StandardError.BaseStream
            );
        }

        public IGitProcessScope Contain(Process process)
        {
            Interlocked.Increment(ref Contained);
            return new Scope(this);
        }

        private sealed class Scope(FakeLauncher owner) : IGitProcessScope
        {
            public void Terminate() { }

            public void Dispose()
            {
                Interlocked.Increment(ref owner.Disposed);
                if (owner.ScopeDisposeThrows)
                    throw new InvalidOperationException("the scope could not be released");
            }
        }
    }

    private sealed class TrackingStream(Stream inner, Action onDispose) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer, cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                onDispose();
                inner.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    private GitRunner Runner(FakeLauncher launcher) =>
        new(_git, new GitRunnerOptions { Isolation = _isolation, Containment = launcher });

    [Fact]
    public async Task A_launched_run_uses_the_launchers_streams_and_is_never_contained()
    {
        var launcher = new FakeLauncher(launches: true);
        var runner = Runner(launcher);

        var hash = await runner.RunAsync(
            new GitInvocation(_root, ["hash-object", "--stdin"]) { StandardInput = Encoding.UTF8.GetBytes("hello\n") }
        );
        var failed = await runner.RunAsync(new GitInvocation(_root, ["rev-parse", "--show-prefix"]));

        Assert.True(hash.Success, hash.StandardError);
        Assert.Equal("ce013625030ba8dba906f756967f9e9ca394464a", hash.OutputText.Trim());
        Assert.False(failed.Success);
        Assert.Contains("not a git repository", failed.StandardError);
        Assert.Equal(2, launcher.Launched);
        Assert.Equal(0, launcher.Contained);
        Assert.Equal(2, launcher.Disposed);
    }

    [Fact]
    public async Task A_launcher_that_cannot_launch_falls_back_to_start_and_contain()
    {
        var launcher = new FakeLauncher(launches: false);

        var result = await Runner(launcher).RunAsync(new GitInvocation(_root, ["version"]));

        Assert.True(result.Success, result.StandardError);
        Assert.StartsWith("git version", result.OutputText);
        Assert.Equal(0, launcher.Launched);
        Assert.Equal(1, launcher.Contained);
        Assert.Equal(1, launcher.Disposed);
    }

    [Fact]
    public async Task A_scope_that_throws_on_dispose_still_releases_the_streams_and_the_throw_surfaces()
    {
        var launcher = new FakeLauncher(launches: true) { ScopeDisposeThrows = true };
        var process = Runner(launcher).Start(new GitInvocation(_root, ["version"]));
        await process.Completion;

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(async () => await process.DisposeAsync());

        Assert.Equal("the scope could not be released", thrown.Message);
        Assert.True(launcher.OutputDisposed);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
