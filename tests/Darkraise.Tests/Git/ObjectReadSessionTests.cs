using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class ObjectReadSessionTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<string> LooseRepositoryAsync(string name = "repo")
    {
        var repository = await _environment.InitRepositoryAsync(name);
        await _environment.CommitFileAsync(repository, "src/app/main.txt", "first", "one");
        await _environment.CommitFileAsync(repository, "src/app/main.txt", "second", "two");
        await _environment.GitAsync(repository, "tag", "-a", "v1", "-m", "release one");
        return repository;
    }

    private async Task<ObjectDatabase> OpenAsync(string repository) =>
        ObjectDatabase.Open(await CatFileOracle.LayoutAsync(_environment, repository));

    [Fact]
    public async Task Every_loose_object_matches_git()
    {
        var repository = await LooseRepositoryAsync();
        using var session = (await OpenAsync(repository)).OpenSession();

        var count = await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            repository,
            sha => session.TryRead(sha, out var found) ? found : null
        );

        Assert.Equal(11, count);
    }

    [Fact]
    public async Task Object_ids_are_accepted_in_upper_case()
    {
        var repository = await LooseRepositoryAsync();
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        using var session = (await OpenAsync(repository)).OpenSession();

        Assert.True(session.TryRead(head.ToUpperInvariant(), out var commit));
        Assert.Equal(GitObjectType.Commit, commit.Type);
    }

    [Fact]
    public async Task A_missing_object_returns_false()
    {
        var repository = await LooseRepositoryAsync();
        using var session = (await OpenAsync(repository)).OpenSession();

        Assert.False(session.TryRead(new string('0', 40), out var missing));
        Assert.Null(missing);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("zz00000000000000000000000000000000000000")]
    public async Task A_malformed_object_id_is_an_argument_error(string sha)
    {
        var repository = await LooseRepositoryAsync();
        using var session = (await OpenAsync(repository)).OpenSession();

        Assert.Throws<ArgumentException>(() => session.TryRead(sha, out _));
    }

    [Fact]
    public async Task Objects_in_an_alternate_are_found()
    {
        var source = await LooseRepositoryAsync("source");
        var clone = Path.Combine(_environment.Root, "clone");
        await _environment.GitAsync(_environment.Root, "clone", "-q", "--shared", source, clone);
        await _environment.CommitFileAsync(clone, "clone.txt", "only in the clone", "clone commit");
        using var session = (await OpenAsync(clone)).OpenSession();

        var count = await CatFileOracle.AssertMatchesGitAsync(
            _environment,
            clone,
            sha => session.TryRead(sha, out var found) ? found : null
        );

        // 11 objects from the source plus the clone's commit, root tree and blob.
        Assert.Equal(14, count);
    }

    [Fact]
    public async Task A_loose_object_whose_content_does_not_match_its_id_is_invalid_data()
    {
        var repository = await LooseRepositoryAsync();
        var blob = await _environment.GitAsync(repository, "rev-parse", "HEAD:src/app/main.txt");
        var path = Path.Combine(repository, ".git", "objects", blob[..2], blob[2..]);
        File.SetAttributes(path, FileAttributes.Normal);
        using (var output = new FileStream(path, FileMode.Create))
        using (var zlib = new System.IO.Compression.ZLibStream(output, System.IO.Compression.CompressionLevel.Optimal))
            zlib.Write("blob 6\0SECOND"u8);
        using var session = (await OpenAsync(repository)).OpenSession();

        // The file inflates cleanly to a well-formed blob, but not to the blob this id names.
        Assert.Throws<InvalidDataException>(() => session.TryRead(blob, out _));
    }

    [Fact]
    public async Task A_loose_object_that_cannot_be_opened_reads_as_missing_until_it_can()
    {
        var repository = await LooseRepositoryAsync();
        var blob = await _environment.GitAsync(repository, "rev-parse", "HEAD:src/app/main.txt");
        var path = Path.Combine(repository, ".git", "objects", blob[..2], blob[2..]);
        File.SetAttributes(path, FileAttributes.Normal);
        File.Move(path, path + ".away");
        // Opening a directory as a file is denied on every platform, which surfaces as UnauthorizedAccessException.
        Directory.CreateDirectory(path);
        using var session = (await OpenAsync(repository)).OpenSession();

        Assert.False(session.TryRead(blob, out _));

        Directory.Delete(path);
        File.Move(path + ".away", path);
        Assert.True(session.TryRead(blob, out var found));
        Assert.Equal(GitObjectType.Blob, found.Type);
    }

    [Fact]
    public async Task A_loose_object_locked_by_another_process_reads_as_missing_until_it_is_released()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses an open that conflicts with FileShare.None.");
        var repository = await LooseRepositoryAsync();
        var blob = await _environment.GitAsync(repository, "rev-parse", "HEAD:src/app/main.txt");
        var path = Path.Combine(repository, ".git", "objects", blob[..2], blob[2..]);
        using var session = (await OpenAsync(repository)).OpenSession();

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.False(session.TryRead(blob, out _));

        Assert.True(session.TryRead(blob, out var found));
        Assert.Equal(GitObjectType.Blob, found.Type);
    }

    [Fact]
    public async Task A_disposed_session_refuses_reads()
    {
        var repository = await LooseRepositoryAsync();
        var session = (await OpenAsync(repository)).OpenSession();

        session.Dispose();
        session.Dispose();

        Assert.Throws<ObjectDisposedException>(() => session.TryRead(new string('0', 40), out _));
    }

    [Fact]
    public async Task Opening_a_sha256_repository_is_not_supported()
    {
        var repository = await _environment.InitRepositoryAsync("sha256", "--object-format=sha256");
        var layout = await CatFileOracle.LayoutAsync(_environment, repository);

        Assert.Throws<NotSupportedException>(() => ObjectDatabase.Open(layout));
    }

    public void Dispose() => _environment.Dispose();
}
