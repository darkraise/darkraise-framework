using System.Diagnostics;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Trees;

namespace Darkraise.Tests.Git;

public sealed class GitRunnerOutputTests : IDisposable
{
    private const int BlobBytes = 300000;

    private readonly GitTestEnvironment _environment = new();

    internal static async Task<(string Repository, byte[] Blob)> CommitBlobAsync(GitTestEnvironment environment, int length)
    {
        var repository = await environment.InitRepositoryAsync("repo");
        var blob = new byte[length];
        new Random(27).NextBytes(blob);
        await File.WriteAllBytesAsync(Path.Combine(repository, "blob.bin"), blob);
        await environment.GitAsync(repository, "add", "--", "blob.bin");
        await environment.GitAsync(repository, "commit", "-q", "-m", "blob");
        return (repository, blob);
    }

    private static GitInvocation ReadBlob(string repository) => new(repository, ["cat-file", "blob", "HEAD:blob.bin"]);

    [Theory]
    [InlineData(null)]
    [InlineData(0L)]
    [InlineData(BlobBytes / 2L)]
    [InlineData((long)BlobBytes)]
    [InlineData(BlobBytes * 2L)]
    public async Task A27_output_comes_back_exactly_whatever_the_hint(long? hint)
    {
        var (repository, blob) = await CommitBlobAsync(_environment, BlobBytes);

        var result = await _environment.Runner.RunAsync(ReadBlob(repository) with { ExpectedOutputBytes = hint });

        Assert.True(result.Success, result.StandardError);
        Assert.Equal(blob, result.StandardOutput);
        Assert.False(result.IsTruncated);
    }

    [Theory]
    [InlineData("run", true)]
    [InlineData("run", false)]
    [InlineData("streaming", true)]
    [InlineData("streaming", false)]
    [InlineData("start", true)]
    [InlineData("start", false)]
    public async Task A27_a_negative_hint_or_cap_throws_before_git_starts(string entry, bool hint)
    {
        var observer = new RecordingObserver();
        var runner = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, Observer = observer }
        );
        var invocation = new GitInvocation(_environment.Root, ["--version"]);
        invocation = hint ? invocation with { ExpectedOutputBytes = -1 } : invocation with { MaxOutputBytes = -1 };

        var exception = entry switch
        {
            "run" => await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => runner.RunAsync(invocation)),
            "streaming" => await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                runner.RunStreamingAsync(invocation, _ => true)
            ),
            _ => Assert.Throws<ArgumentOutOfRangeException>(() => runner.Start(invocation)),
        };

        Assert.Equal("invocation", exception.ParamName);
        Assert.Equal(0, observer.Started);
    }

    [Theory]
    [InlineData(BlobBytes - 1L, true)]
    [InlineData((long)BlobBytes, false)]
    [InlineData(BlobBytes + 1L, false)]
    [InlineData(0L, true)]
    public async Task A16_output_past_the_cap_is_cut_and_succeeds(long cap, bool truncated)
    {
        var (repository, blob) = await CommitBlobAsync(_environment, BlobBytes);

        var result = await _environment.Runner.RunAsync(ReadBlob(repository) with { MaxOutputBytes = cap });

        Assert.True(result.Success, result.StandardError);
        Assert.Equal(truncated, result.IsTruncated);
        Assert.Equal(blob.AsSpan(0, (int)Math.Min(cap, BlobBytes)).ToArray(), result.StandardOutput);
    }

    [Fact]
    public async Task A16_a_producer_that_never_stops_is_stopped_at_the_cap()
    {
        var result = await _environment
            .Runner.RunAsync(new GitInvocation(_environment.Root, ["-c", "alias.flood=!yes", "flood"]) { MaxOutputBytes = 1000 })
            .WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(result.Success, result.StandardError);
        Assert.True(result.IsTruncated);
        Assert.Equal(1000, result.StandardOutput.Length);
        for (var index = 0; index < result.StandardOutput.Length; index++)
            Assert.Equal(index % 2 == 0 ? (byte)'y' : (byte)'\n', result.StandardOutput[index]);
    }

    [Fact]
    public async Task A_cap_larger_than_any_array_returns_the_whole_output()
    {
        var (repository, blob) = await CommitBlobAsync(_environment, BlobBytes);

        var result = await _environment.Runner.RunAsync(ReadBlob(repository) with { MaxOutputBytes = long.MaxValue });

        Assert.True(result.Success, result.StandardError);
        Assert.False(result.IsTruncated);
        Assert.Equal(blob, result.StandardOutput);
    }

    [Fact]
    public async Task A_failure_git_already_reported_is_not_held_back_by_a_descendant_holding_stdout()
    {
        var progress = new ThrowingProgress();
        var run = _environment.Runner.RunAsync(
            new GitInvocation(
                _environment.Root,
                ["-c", "alias.orphan=!sleep 20 2>/dev/null & echo 'Counting objects:  50% (1/2)' >&2", "orphan"]
            )
            {
                Progress = progress,
            }
        );

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => run.WaitAsync(TimeSpan.FromSeconds(10)));

        Assert.Equal("progress failed", failure.Message);
    }

    private sealed class ThrowingProgress : IProgress<GitProgress>
    {
        public void Report(GitProgress value) => throw new InvalidOperationException("progress failed");
    }

    [Fact]
    public async Task An_uncapped_read_past_the_output_limit_throws_and_stops_git()
    {
        var run = _environment.Runner.RunAsync(
            new GitInvocation(_environment.Root, ["-c", "alias.flood=!yes", "flood"]) { OutputLimitForTest = 200000 }
        );

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => run.WaitAsync(TimeSpan.FromSeconds(10)));

        Assert.Equal("git output exceeds the largest array .NET can allocate", exception.Message);
    }

    [Fact]
    public void A15_output_text_is_decoded_once_per_result_and_follows_a_replaced_array()
    {
        var original = new GitRunResult(["x"], 0, "abc"u8.ToArray(), "", TimeSpan.Zero)
        {
            OperationId = "op",
            IsTruncated = true,
        };
        var copy = original with { StandardOutput = "xyz"u8.ToArray() };

        var firstOriginal = original.OutputText;
        var firstCopy = copy.OutputText;
        Assert.Same(firstOriginal, original.OutputText);
        Assert.Same(firstCopy, copy.OutputText);
        Assert.Same(firstOriginal, original.OutputText);
        Assert.Same(firstCopy, copy.OutputText);
        Assert.Equal("abc", firstOriginal);
        Assert.Equal("xyz", firstCopy);

        var bytes = "same"u8.ToArray();
        IReadOnlyList<string> arguments = ["x"];
        var left = new GitRunResult(arguments, 0, bytes, "", TimeSpan.Zero);
        var right = new GitRunResult(arguments, 0, bytes, "", TimeSpan.Zero);
        _ = left.OutputText;
        Assert.Equal(left, right);
        Assert.Equal(left.GetHashCode(), right.GetHashCode());

        var failed = original with { ExitCode = 1 };
        Assert.Equal("op", failed.OperationId);
        Assert.True(failed.IsTruncated);
        Assert.Same(original.StandardOutput, failed.StandardOutput);
        Assert.Equal("abc", failed.OutputText);
    }

    private sealed class RecordingObserver : IGitRunObserver
    {
        private int _started;

        public int Started => Volatile.Read(ref _started);

        public void OnStarted(GitRunStarted run) => Interlocked.Increment(ref _started);

        public void OnCompleted(GitRunCompleted run) { }
    }

    public void Dispose() => _environment.Dispose();
}

[CollectionDefinition("GitAllocation", DisableParallelization = true)]
public sealed class GitAllocationCollectionDefinition;

[Collection("GitAllocation")]
public sealed class GitRunnerOutputAllocationTests : IDisposable
{
    private const int BlobBytes = 32 * 1024 * 1024;

    private readonly GitTestEnvironment _environment = new();

    [Fact]
    public Task A14_a_hinted_read_allocates_the_output_once() => AssertAllocatesAtMostAsync(hinted: true, copies: 1.1);

    [Fact]
    public Task A14_an_unhinted_read_allocates_at_most_twice() => AssertAllocatesAtMostAsync(hinted: false, copies: 2.1);

    [Fact]
    public async Task A14_the_hinted_blob_overload_allocates_the_blob_once()
    {
        var (repository, blob) = await GitRunnerOutputTests.CommitBlobAsync(_environment, BlobBytes);
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        var runner = _environment.Runner;
        Assert.Equal(
            blob.Length,
            (await GitTree.ReadBlobAsync(runner, open.Layout, "HEAD", "blob.bin", BlobBytes, CancellationToken.None)).Length
        );

        GC.Collect();
        var before = GC.GetTotalAllocatedBytes(precise: true);
        var read = await GitTree.ReadBlobAsync(runner, open.Layout, "HEAD", "blob.bin", BlobBytes, CancellationToken.None);
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;

        Assert.Equal(blob.Length, read.Length);
        Assert.True(allocated <= 1.1 * BlobBytes, $"allocated {allocated} bytes for a {BlobBytes}-byte blob");
    }

    private async Task AssertAllocatesAtMostAsync(bool hinted, double copies)
    {
        var (repository, blob) = await GitRunnerOutputTests.CommitBlobAsync(_environment, BlobBytes);
        var invocation = new GitInvocation(repository, ["cat-file", "blob", "HEAD:blob.bin"])
        {
            ExpectedOutputBytes = hinted ? BlobBytes : null,
        };
        Assert.Equal(blob.Length, (await _environment.Runner.RunAsync(invocation)).StandardOutput.Length);

        GC.Collect();
        var before = GC.GetTotalAllocatedBytes(precise: true);
        var result = await _environment.Runner.RunAsync(invocation);
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;

        Assert.Equal(blob.Length, result.StandardOutput.Length);
        Assert.True(allocated <= copies * BlobBytes, $"allocated {allocated} bytes for a {BlobBytes}-byte output");
    }

    public void Dispose() => _environment.Dispose();
}
