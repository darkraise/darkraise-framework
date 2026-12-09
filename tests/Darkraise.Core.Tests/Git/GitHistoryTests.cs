using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

public sealed class GitHistoryTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<(string Repository, RepositoryLayout Layout)> CreateAsync(
        string name = "repo",
        params string[] initArguments
    )
    {
        var repository = await _environment.InitRepositoryAsync(name, initArguments);
        await _environment.CommitFileAsync(repository, "a.txt", "1", "one");
        await _environment.CommitFileAsync(repository, "a.txt", "2", "two");
        return (repository, await CrossCheckHarness.LayoutAsync(_environment, repository));
    }

    private async Task<List<string>> ReadAsync(RepositoryLayout layout, LogQuery query, LogSource preferred = LogSource.Managed)
    {
        var records = new List<string>();
        await foreach (var commit in GitHistory.ReadAsync(_environment.Runner, layout, query, preferred))
            records.Add(CrossCheckHarness.FormatRecord(commit));
        return records;
    }

    [Theory]
    [InlineData("--branches")]
    [InlineData("--remotes")]
    [InlineData("--tags")]
    [InlineData("HEAD")]
    [InlineData("refs/heads/main")]
    [InlineData("refs/remotes/origin/feature/x")]
    [InlineData("0123456789abcdef0123456789ABCDEF01234567")]
    public void Supported_revisions(string revision)
    {
        Assert.True(GitHistory.IsSupportedRevision(revision));
    }

    [Theory]
    [InlineData("main")]
    [InlineData("--all")]
    [InlineData("HEAD~1")]
    [InlineData("^HEAD")]
    [InlineData("main..HEAD")]
    [InlineData("refs/heads/a..b")]
    [InlineData("@{-1}")]
    [InlineData("refs/")]
    [InlineData("refs/heads/x.lock")]
    [InlineData("refs/heads/with space")]
    [InlineData("0123456789abcdef")]
    [InlineData("refs/heads/.hidden")]
    [InlineData("refs/heads/a.lock/child")]
    [InlineData("refs/heads/tab\there")]
    [InlineData("refs/heads//empty")]
    public void Unsupported_revisions(string revision)
    {
        Assert.False(GitHistory.IsSupportedRevision(revision));
    }

    [Fact]
    public async Task Plain_queries_resolve_to_the_managed_reader()
    {
        var (repository, layout) = await CreateAsync();
        Assert.Equal(LogSource.Git, GitHistory.Resolve(layout, new LogQuery(["HEAD"]), LogSource.Managed));
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");

        Assert.Equal(
            LogSource.Managed,
            GitHistory.Resolve(layout, new LogQuery(["--branches", "--remotes", "--tags", "HEAD"]), LogSource.Managed)
        );
        Assert.Equal(LogSource.Managed, GitHistory.Resolve(layout, new LogQuery(["HEAD"], MaxCount: 5), LogSource.Managed));
        Assert.Equal(LogSource.Git, GitHistory.Resolve(layout, new LogQuery(["HEAD"]), LogSource.Git));
        Assert.Equal(LogSource.Git, GitHistory.Resolve(layout, new LogQuery(["main"]), LogSource.Managed));
    }

    [Fact]
    public async Task Repositories_the_object_store_cannot_serve_resolve_to_git()
    {
        var (source, _) = await CreateAsync();
        await _environment.GitAsync(_environment.Root, "clone", "-q", "--bare", source, "bare.git");
        var bare = await CrossCheckHarness.LayoutAsync(_environment, Path.Combine(_environment.Root, "bare.git"));
        var (_, reftable) = await CreateAsync("reftable", "--ref-format=reftable");
        var (_, sha256) = await CreateAsync("sha256", "--object-format=sha256");
        var query = new LogQuery(["HEAD"]);

        Assert.Equal(LogSource.Git, GitHistory.Resolve(bare, query, LogSource.Managed));
        Assert.Equal(LogSource.Git, GitHistory.Resolve(reftable, query, LogSource.Managed));
        Assert.Equal(LogSource.Git, GitHistory.Resolve(sha256, query, LogSource.Managed));
        Assert.Equal(2, (await ReadAsync(sha256, query)).Count);
    }

    [Fact]
    public async Task Empty_revisions_yield_nothing()
    {
        var (_, layout) = await CreateAsync();

        Assert.Empty(await ReadAsync(layout, new LogQuery([])));
    }

    [Fact]
    public async Task A_malformed_shallow_file_sends_the_read_to_git()
    {
        var (repository, layout) = await CreateAsync();
        await File.WriteAllTextAsync(Path.Combine(repository, ".git", "shallow"), "not a commit\n");

        // The managed walk rejects the file before producing anything, so git log runs and reports the error.
        var error = await Assert.ThrowsAsync<GitCommandException>(() => ReadAsync(layout, new LogQuery(["HEAD"])));
        Assert.Contains("shallow", error.Result.StandardError);
    }

    [Fact]
    public async Task An_unborn_head_sends_the_read_to_git()
    {
        var repository = await _environment.InitRepositoryAsync("empty");
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);

        await Assert.ThrowsAsync<GitCommandException>(() => ReadAsync(layout, new LogQuery(["HEAD"])));
    }

    [Fact]
    public async Task A_repack_between_batches_does_not_disturb_the_stream()
    {
        var repository = await _environment.InitRepositoryAsync("batches");
        await SyntheticHistory.ImportAsync(_environment, repository, SyntheticHistory.MainLineScript(1200));
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        var query = new LogQuery(["HEAD"]);
        var oldPacks = ObjectFixtures.IndexPaths(repository);

        // ReadManagedAsync, not ReadAsync: a fallback to git must not hide a managed failure here.
        var records = new List<string>();
        await foreach (var commit in GitHistory.ReadManagedAsync(_environment.Runner, layout, query))
        {
            records.Add(CrossCheckHarness.FormatRecord(commit));
            if (records.Count == GitHistory.FirstBatchSize)
                await _environment.GitAsync(repository, "repack", "-adfq");
        }

        Assert.DoesNotContain(ObjectFixtures.IndexPaths(repository), oldPacks.Contains);
        Assert.All(oldPacks, index => Assert.False(File.Exists(Path.ChangeExtension(index, ".pack"))));
        CrossCheckHarness.AssertSameRecords(await CrossCheckHarness.GitRecordsAsync(_environment.Runner, layout, query), records);
    }

    // 1,200 older commits in a pack with a version-1 index, which git reads and F1's reader rejects, then 800
    // newer commits in a normal pack, and a commit-graph: the walk succeeds from the graph alone, and only
    // reading commit objects fails.
    // Its first pack has a version-1 index, which the managed store rejects and git reads.
    internal static async Task<RepositoryLayout> CreateVersionOneIndexRepositoryAsync(
        GitTestEnvironment environment,
        bool multiPackIndex,
        bool separateAuthor = false
    )
    {
        var repository = await environment.InitRepositoryAsync("v1-index");
        await SyntheticHistory.ImportAsync(environment, repository, SyntheticHistory.MainLineScript(1200));
        await environment.GitAsync(repository, "-c", "pack.indexVersion=1", "repack", "-adfq");
        var later = new System.Text.StringBuilder();
        for (var i = 1; i <= 800; i++)
        {
            later.Append(System.Globalization.CultureInfo.InvariantCulture, $"commit refs/heads/main\nmark :{i}\n");
            if (separateAuthor)
            {
                later.Append(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"author Writer <writer@example.invalid> {1_800_000_000 + i} +0000\n"
                );
            }
            later.Append(
                System.Globalization.CultureInfo.InvariantCulture,
                $"committer Bench <bench@example.invalid> {1_800_000_000 + i} +0000\n"
            );
            later.Append(System.Globalization.CultureInfo.InvariantCulture, $"data <<EOF\nlater {i}\nEOF\n");
            later.Append(i == 1 ? "from refs/heads/main^0\n\n" : $"from :{i - 1}\n\n");
        }
        await SyntheticHistory.ImportAsync(environment, repository, System.Text.Encoding.ASCII.GetBytes(later.ToString()));
        if (multiPackIndex)
            await environment.GitAsync(repository, "multi-pack-index", "write");
        await environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        return await CrossCheckHarness.LayoutAsync(environment, repository);
    }

    [Fact]
    public async Task A_first_batch_the_reader_rejects_is_read_through_git()
    {
        var layout = await CreateVersionOneIndexRepositoryAsync(_environment, multiPackIndex: false);
        var query = new LogQuery(["HEAD"]);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            CrossCheckHarness.ManagedRecordsAsync(_environment.Runner, layout, query)
        );
        var records = await ReadAsync(layout, query);

        Assert.Equal(2000, records.Count);
        CrossCheckHarness.AssertSameRecords(await CrossCheckHarness.GitRecordsAsync(_environment.Runner, layout, query), records);
    }

    [Fact]
    public async Task A_later_batch_the_reader_rejects_continues_from_git_without_repeats()
    {
        // The multi-pack-index keeps the old pack closed until the second batch reaches its commits.
        var layout = await CreateVersionOneIndexRepositoryAsync(_environment, multiPackIndex: true);
        var query = new LogQuery(["HEAD"]);
        var managed = 0;
        var error = await Record.ExceptionAsync(async () =>
        {
            await foreach (var _ in GitHistory.ReadManagedAsync(_environment.Runner, layout, query))
                managed++;
        });
        Assert.IsType<InvalidDataException>(error);
        Assert.Equal(GitHistory.FirstBatchSize, managed);

        var records = await ReadAsync(layout, query);

        CrossCheckHarness.AssertSameRecords(await CrossCheckHarness.GitRecordsAsync(_environment.Runner, layout, query), records);
    }

    [Fact]
    public async Task A_later_fallback_after_a_mailmap_edit_fails_instead_of_mixing_identities()
    {
        var layout = await CreateVersionOneIndexRepositoryAsync(_environment, multiPackIndex: true);
        var commits = GitHistory.ReadAsync(_environment.Runner, layout, new LogQuery(["HEAD"])).GetAsyncEnumerator();
        try
        {
            // The first batch is read with the mailmap as it is now (none).
            Assert.True(await commits.MoveNextAsync());
            await File.WriteAllTextAsync(
                Path.Combine(_environment.Root, "v1-index", ".mailmap"),
                "Renamed <renamed@example.invalid> <bench@example.invalid>\n"
            );

            // The second batch reaches the rejected pack and the stream continues from git log, whose identities
            // now differ from the ones already produced.
            await Assert.ThrowsAsync<InvalidDataException>(async () =>
            {
                while (await commits.MoveNextAsync()) { }
            });
        }
        finally
        {
            await commits.DisposeAsync();
        }
    }

    private static readonly DateTimeOffset Noon = new(2026, 10, 22, 12, 0, 0, TimeSpan.Zero);

    private static CommitInfo Sample(DateTimeOffset when) =>
        new(
            "1111111111111111111111111111111111111111",
            ["2222222222222222222222222222222222222222", "3333333333333333333333333333333333333333"],
            new GitSignature("Author", "author@example.invalid", when),
            new GitSignature("Committer", "committer@example.invalid", when),
            "subject"
        );

    [Fact]
    public void A_fingerprint_ignores_the_offset_of_the_same_instant()
    {
        Assert.Equal(GitHistory.Fingerprint(Sample(Noon)), GitHistory.Fingerprint(Sample(Noon.ToOffset(TimeSpan.FromHours(7)))));
    }

    [Fact]
    public void A_fingerprint_changes_with_every_compared_field()
    {
        var sample = Sample(Noon);
        var later = Noon.AddSeconds(1);
        CommitInfo[] variants =
        [
            sample with
            {
                Sha = "4444444444444444444444444444444444444444",
            },
            sample with
            {
                Subject = "subject!",
            },
            sample with
            {
                Author = sample.Author with { Name = "Other" },
            },
            sample with
            {
                Author = sample.Author with { Email = "other@example.invalid" },
            },
            sample with
            {
                Author = sample.Author with { When = later },
            },
            sample with
            {
                Committer = sample.Committer with { Name = "Other" },
            },
            sample with
            {
                Committer = sample.Committer with { Email = "other@example.invalid" },
            },
            sample with
            {
                Committer = sample.Committer with { When = later },
            },
            sample with
            {
                Parents = [sample.Parents[1], sample.Parents[0]],
            },
            sample with
            {
                Parents = [sample.Parents[0]],
            },
            sample with
            {
                Parents = [.. sample.Parents, "5555555555555555555555555555555555555555"],
            },
        ];
        var fingerprint = GitHistory.Fingerprint(sample);

        Assert.All(variants, variant => Assert.NotEqual(fingerprint, GitHistory.Fingerprint(variant)));
        // Field boundaries cannot shift: the same characters split differently between two fields differ.
        Assert.NotEqual(
            GitHistory.Fingerprint(sample with { Author = sample.Author with { Name = "ab", Email = "c" } }),
            GitHistory.Fingerprint(sample with { Author = sample.Author with { Name = "a", Email = "bc" } })
        );
    }

    [Fact]
    public async Task A_later_fallback_after_a_committer_only_mailmap_edit_fails()
    {
        var layout = await CreateVersionOneIndexRepositoryAsync(_environment, multiPackIndex: true, separateAuthor: true);
        var query = new LogQuery(["HEAD"]);
        var commits = GitHistory.ReadAsync(_environment.Runner, layout, query).GetAsyncEnumerator();
        try
        {
            Assert.True(await commits.MoveNextAsync());
            Assert.Equal("Writer", commits.Current.Author.Name);
            // The mailmap maps the committer's email only, so the produced commits and git's later ones differ in
            // their committer alone.
            await File.WriteAllTextAsync(
                Path.Combine(_environment.Root, "v1-index", ".mailmap"),
                "Renamed <renamed@example.invalid> <bench@example.invalid>\n"
            );

            await Assert.ThrowsAsync<InvalidDataException>(async () =>
            {
                while (await commits.MoveNextAsync()) { }
            });
        }
        finally
        {
            await commits.DisposeAsync();
        }

        var git = await CrossCheckHarness.GitRecordsAsync(_environment.Runner, layout, query);
        Assert.Contains("Writer", git[0]);
        Assert.Contains("Renamed", git[0]);
    }

    [Fact]
    public async Task Cancelling_between_commits_stops_the_stream()
    {
        var repository = await _environment.InitRepositoryAsync("cancel");
        await SyntheticHistory.ImportAsync(_environment, repository, SyntheticHistory.MainLineScript(50));
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        using var cancellation = new CancellationTokenSource();
        var commits = GitHistory
            .ReadAsync(_environment.Runner, layout, new LogQuery(["HEAD"]), cancellationToken: cancellation.Token)
            .GetAsyncEnumerator();
        try
        {
            Assert.True(await commits.MoveNextAsync());
            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await commits.MoveNextAsync());
        }
        finally
        {
            await commits.DisposeAsync();
        }
    }

    public void Dispose() => _environment.Dispose();
}
