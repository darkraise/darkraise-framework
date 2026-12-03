using Darkraise.Git.Execution;
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class ObjectReadSessionGcTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    [Fact]
    public async Task Git_gc_deletes_packs_a_session_holds_open()
    {
        // Two packs plus a loose commit, so gc has packs to delete and loose objects to pack.
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 20);
        await _environment.GitAsync(repository, "repack", "-adq");
        await _environment.CommitFileAsync(repository, "second.txt", "second pack", "second");
        await _environment.GitAsync(repository, "repack", "-dq");
        var looseSha = await _environment.CommitFileAsync(repository, "loose.txt", "still loose", "loose");
        var looseFile = Path.Combine(repository, ".git", "objects", looseSha[..2], looseSha[2..]);
        var oldPacks = ObjectFixtures.IndexPaths(repository).Select(path => Path.ChangeExtension(path, ".pack")).ToList();
        Assert.Equal(2, oldPacks.Count);
        Assert.True(File.Exists(looseFile));
        var database = ObjectDatabase.Open(await CatFileOracle.LayoutAsync(_environment, repository));
        var inSecondPack = await _environment.GitAsync(repository, "rev-parse", "HEAD~1");
        var inFirstPack = await _environment.GitAsync(repository, "rev-parse", "HEAD~2");

        using var session = database.OpenSession();
        Assert.True(session.TryRead(inSecondPack, out _));
        Assert.True(session.TryRead(inFirstPack, out _));
        Assert.Equal(2, session.Packs.Count);

        // The token reaches the runner, which kills git's whole process tree if gc overruns.
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var gc = await _environment.Runner.RunAsync(
            new GitInvocation(repository, ["gc", "-q"]) { IsRead = false },
            deadline.Token
        );
        Assert.True(gc.Success, gc.StandardError);

        // Without FileShare.Delete gc still exits 0 but leaves the old packs behind, so assert they are gone.
        foreach (var pack in oldPacks)
            Assert.False(File.Exists(pack), $"{Path.GetFileName(pack)} survived gc");
        Assert.False(File.Exists(looseFile));

        // The old packs are gone from disk, but the handles the session already holds still serve their objects.
        // This runs before any read that misses: a miss rescans and opens gc's new pack, which then serves every read.
        var expected = await CatFileOracle.ReadAllAsync(_environment, repository);
        foreach (var sha in new[] { inFirstPack, inSecondPack })
        {
            Assert.True(session.TryRead(sha, out var held));
            Assert.Equal(expected[sha].Type, held.Type);
            Assert.True(expected[sha].Content.Span.SequenceEqual(held.Content.Span), $"{sha} differs from git");
        }

        Assert.Equal(2, session.Packs.Count);

        Assert.True(session.TryRead(looseSha, out var moved));
        Assert.Equal(GitObjectType.Commit, moved.Type);

        using var fresh = database.OpenSession();
        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => fresh.TryRead(sha, out var found) ? found : null
        );
    }

    [Fact]
    public async Task Disposing_a_session_releases_every_pack_handle()
    {
        var repository = await ObjectFixtures.CreateEditedFileRepositoryAsync(_environment, "repo", revisions: 10);
        await _environment.GitAsync(repository, "repack", "-adq");
        var database = ObjectDatabase.Open(await CatFileOracle.LayoutAsync(_environment, repository));
        var session = database.OpenSession();
        await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => session.TryRead(sha, out var found) ? found : null
        );
        var packPath = Path.ChangeExtension(Assert.Single(ObjectFixtures.IndexPaths(repository)), ".pack");

        session.Dispose();

        // FileShare.None succeeds only when no other handle to the file remains open.
        using var exclusive = new FileStream(packPath, FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.Empty(session.Packs);
    }

    public void Dispose() => _environment.Dispose();
}
