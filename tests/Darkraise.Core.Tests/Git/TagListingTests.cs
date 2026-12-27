using Darkraise.Git.Layout;
using Darkraise.Git.Listing;

namespace Darkraise.Tests.Git;

public sealed class TagListingTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    [Fact]
    public async Task Lightweight_annotated_and_nested_tags_resolve_to_their_commit()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var commit = await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        await _environment.GitAsync(repository, "tag", "light");
        await _environment.GitAsync(repository, "tag", "-a", "v1", "-m", "Release one\n\nBody line\nSecond line");
        await _environment.GitAsync(repository, "tag", "-a", "v1-outer", "v1", "-m", "Phát hành ✓");
        var layout = await LayoutAsync(repository);

        var tags = await GitListing.TagsAsync(_environment.Runner, layout);

        Assert.Equal(new[] { "light", "v1", "v1-outer" }, tags.Select(tag => tag.Name));
        Assert.Equal(new TagInfo("light", commit, commit, null, null), tags[0]);
        var annotated = tags[1];
        Assert.Equal(await _environment.GitAsync(repository, "rev-parse", "v1"), annotated.Sha);
        Assert.NotEqual(commit, annotated.Sha);
        Assert.Equal(commit, annotated.CommitSha);
        Assert.Equal("Release one\n\nBody line\nSecond line", annotated.Message);
        Assert.Equal(("Darkraise Test", "test@darkraise.invalid"), (annotated.Tagger?.Name, annotated.Tagger?.Email));
        Assert.Equal(commit, tags[2].CommitSha);
        Assert.Equal("Phát hành ✓", tags[2].Message);
    }

    [Fact]
    public async Task A_repository_without_tags_or_stashes_lists_none()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        var layout = await LayoutAsync(repository);

        Assert.Empty(await GitListing.TagsAsync(_environment.Runner, layout));
        Assert.Empty(await GitListing.StashesAsync(_environment.Runner, layout));
    }

    [Fact]
    public void A_tag_still_pointing_at_a_tag_is_marked_for_peeling()
    {
        var output =
            "refs/tags/outer\0aaaa\0tag\0bbbb\0tag\0T\0<t@example.com>\02026-10-05T22:40:23+07:00\0outer\0\0\n"
            + "refs/tags/plain\0cccc\0commit\0\0\0\0\0\0plain subject\0\0\n";

        var tags = GitListing.ParseTags(output, out var unpeeled);

        Assert.Equal(new[] { 0 }, unpeeled);
        Assert.Equal(("outer", "aaaa", "bbbb", "outer"), (tags[0].Name, tags[0].Sha, tags[0].CommitSha, tags[0].Message));
        Assert.Equal(new DateTimeOffset(2026, 10, 5, 22, 40, 23, TimeSpan.FromHours(7)), tags[0].Tagger?.When);
        Assert.Equal(new TagInfo("plain", "cccc", "cccc", null, null), tags[1]);
    }

    [Fact]
    public async Task A_tag_message_keeps_the_line_breaks_of_its_first_paragraph()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        await _environment.GitAsync(repository, "tag", "-a", "v2", "-m", "Release two\nstill the subject\n\nBody line");
        var layout = await LayoutAsync(repository);

        var tag = Assert.Single(await GitListing.TagsAsync(_environment.Runner, layout));

        Assert.Equal("Release two\nstill the subject\n\nBody line", tag.Message);
    }

    [Fact]
    public void A_signed_tag_message_leaves_out_its_signature()
    {
        const string signature = "-----BEGIN PGP SIGNATURE-----\nabc\n-----END PGP SIGNATURE-----\n";
        var output =
            "refs/tags/signed\0aaaa\0tag\0bbbb\0commit\0T\0<t@example.com>\02026-10-05T22:40:23+07:00\0"
            + "Release\nnotes\n\nBody\n"
            + signature
            + "\0"
            + signature
            + "\0\n";

        var tags = GitListing.ParseTags(output, out _);

        Assert.Equal("Release\nnotes\n\nBody", Assert.Single(tags).Message);
    }

    [Fact]
    public async Task Tags_left_pointing_at_a_tag_are_peeled_to_their_commit()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var commit = await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        await _environment.GitAsync(repository, "tag", "-a", "inner", "-m", "inner");
        await _environment.GitAsync(repository, "tag", "-a", "outer", "inner", "-m", "outer");
        var inner = await _environment.GitAsync(repository, "rev-parse", "inner");
        var outer = await _environment.GitAsync(repository, "rev-parse", "outer");
        var layout = await LayoutAsync(repository);
        // What git before the full-peel change reports: the outer tag's peeled object is still the inner tag.
        var tags = new List<TagInfo> { new("plain", commit, commit, null, null), new("outer", outer, inner, "outer", null) };

        await GitListing.PeelAsync(_environment.Runner, layout, tags, [1], CancellationToken.None);

        Assert.Equal(commit, tags[1].CommitSha);
        Assert.Equal(commit, tags[0].CommitSha);
    }

    [Fact]
    public async Task Stashes_are_listed_newest_first()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "one");
        await _environment.GitAsync(repository, "stash", "push", "-q", "-m", "first stash");
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "two");
        await _environment.GitAsync(repository, "stash", "push", "-q");
        await _environment.GitAsync(repository, "config", "log.showSignature", "true");
        var layout = await LayoutAsync(repository);

        var stashes = await GitListing.StashesAsync(_environment.Runner, layout);

        Assert.Equal(new[] { 0, 1 }, stashes.Select(stash => stash.Index));
        Assert.Equal(await _environment.GitAsync(repository, "rev-parse", "stash@{0}"), stashes[0].Sha);
        Assert.Equal(await _environment.GitAsync(repository, "rev-parse", "stash@{1}"), stashes[1].Sha);
        Assert.StartsWith("WIP on main: ", stashes[0].Message);
        Assert.Equal("On main: first stash", stashes[1].Message);
        Assert.True(stashes[0].When > DateTimeOffset.Now.AddMinutes(-10));
    }

    [Fact]
    public async Task A_stash_carries_its_commit_as_the_history_reads_it()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(
            repository,
            ".mailmap",
            "Mapped Name <mapped@darkraise.invalid> <test@darkraise.invalid>\n",
            "mailmap"
        );
        var head = await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "one");
        await File.WriteAllTextAsync(Path.Combine(repository, "new.txt"), "untracked");
        await _environment.GitAsync(repository, "stash", "push", "-q", "-u", "-m", "Phát\nline two\n\nbody");
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "two");
        await _environment.GitAsync(repository, "stash", "push", "-q", "-m", "plain");
        var layout = await LayoutAsync(repository);

        var stashes = await GitListing.StashesAsync(_environment.Runner, layout);

        Assert.Equal([0, 1], stashes.Select(stash => stash.Index));
        Assert.Equal(2, stashes[0].Commit.Parents.Count);
        Assert.False(stashes[0].Commit.HasBody);
        var commit = stashes[1].Commit;
        Assert.Equal(await _environment.GitAsync(repository, "rev-parse", "stash@{1}"), commit.Sha);
        Assert.Equal(commit.Sha, stashes[1].Sha);
        Assert.Equal(
            [
                head,
                await _environment.GitAsync(repository, "rev-parse", "stash@{1}^2"),
                await _environment.GitAsync(repository, "rev-parse", "stash@{1}^3"),
            ],
            commit.Parents
        );
        Assert.Equal(("Mapped Name", "mapped@darkraise.invalid"), (commit.Author.Name, commit.Author.Email));
        Assert.Equal(("Mapped Name", "mapped@darkraise.invalid"), (commit.Committer.Name, commit.Committer.Email));
        Assert.Equal(stashes[1].When, commit.Committer.When);
        Assert.Equal("On main: Phát line two", commit.Subject);
        Assert.True(commit.HasBody);
        Assert.StartsWith("On main: Phát line two", stashes[1].Message);
        Assert.DoesNotContain('\n', stashes[1].Message);
    }

    [Fact]
    public void An_unexpected_stash_record_is_a_format_error()
    {
        Assert.Empty(GitListing.ParseStashes(""));
        Assert.Throws<FormatException>(() => GitListing.ParseStashes("no selector\nmessage\nrest\0"));
        Assert.Throws<FormatException>(() => GitListing.ParseStashes("stash@{0}\nmessage\naaaa\n\0"));
        Assert.Throws<FormatException>(() => GitListing.ParseStashes("stash@{0}\0"));
    }

    [Fact]
    public async Task An_annotated_tag_of_a_tree_or_a_blob_reports_that_object_as_its_target()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        var tree = await _environment.GitAsync(repository, "rev-parse", "HEAD^{tree}");
        var blob = await _environment.GitAsync(repository, "rev-parse", "HEAD:a.txt");
        await _environment.GitAsync(repository, "tag", "-a", "tree-tag", tree, "-m", "tag of a tree");
        await _environment.GitAsync(repository, "tag", "-a", "blob-tag", blob, "-m", "tag of a blob");
        var layout = await LayoutAsync(repository);

        var tags = await GitListing.TagsAsync(_environment.Runner, layout);

        Assert.Equal(new[] { "blob-tag", "tree-tag" }, tags.Select(tag => tag.Name));
        Assert.Equal((blob, "tag of a blob"), (tags[0].CommitSha, tags[0].Message));
        Assert.Equal((tree, "tag of a tree"), (tags[1].CommitSha, tags[1].Message));
        Assert.All(tags, tag => Assert.NotEqual(tag.CommitSha, tag.Sha));
    }

    public void Dispose() => _environment.Dispose();
}
