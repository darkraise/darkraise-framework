using Darkraise.Git.Log;
using Darkraise.Git.Refs;

namespace Darkraise.Tests.Git;

// The start objects of --branches, --remotes and --tags come in git's order: the byte order of the UTF-8 ref names.
public sealed class StartObjectsTests
{
    private static readonly HeadState Head = new(Id('f'), "main", IsDetached: false);

    [Fact]
    public void A_snapshot_in_ordinal_order_lists_a_name_past_a_surrogate_in_byte_order()
    {
        // RefStore sorts by UTF-16 code units, where U+1F600's surrogate (0xD83D) sorts before U+FF21; in UTF-8,
        // U+FF21 (EF BC A1) sorts before U+1F600 (F0 9F 98 80).
        var refs = new RefSnapshot(Head, [Branch("refs/heads/a\U0001F600", 'a'), Branch("refs/heads/a\uFF21", 'b')]);

        var starts = GitHistory.StartObjects(refs, ["--branches"]);

        Assert.Equal([Id('b'), Id('a')], starts);
    }

    [Fact]
    public void A_snapshot_out_of_order_lists_its_refs_in_byte_order()
    {
        var refs = new RefSnapshot(
            Head,
            [
                Branch("refs/heads/zeta", 'a'),
                Tag("refs/tags/v2", 'b'),
                Branch("refs/heads/alpha", 'c'),
                Remote("refs/remotes/origin/main", 'd'),
                Tag("refs/tags/v1", 'e'),
            ]
        );

        var starts = GitHistory.StartObjects(refs, LogQuery.AllRefs(refs).Revisions);

        Assert.Equal([Id('c'), Id('a'), Id('d'), Id('e'), Id('b'), Id('f')], starts);
    }

    [Fact]
    public void A_snapshot_in_order_lists_each_prefix_in_its_own_order_and_skips_an_invalid_name()
    {
        var refs = new RefSnapshot(
            Head,
            [
                Branch("refs/heads/a", 'a'),
                Branch("refs/heads/b..c", 'b'),
                Branch("refs/heads/c", 'c'),
                Remote("refs/remotes/origin/a", 'd'),
                Tag("refs/tags/a", 'e'),
            ]
        );

        var starts = GitHistory.StartObjects(refs, ["--tags", "--branches", "--remotes"]);

        Assert.Equal([Id('e'), Id('a'), Id('c'), Id('d')], starts);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(7, false)]
    [InlineData(41, false)]
    [InlineData(4096, false)]
    [InlineData(7, true)]
    [InlineData(81920, true)]
    public async Task The_start_objects_reach_git_s_stdin_as_one_line_each_whatever_the_read_size(int size, bool async)
    {
        string[] ids = [Id('a'), Id('b'), Id('c')];
        using var stream = new IdLinesStream(ids);
        var read = new List<byte>();
        var buffer = new byte[size];
        int count;
        while ((count = async ? await stream.ReadAsync(buffer.AsMemory()) : stream.Read(buffer, 0, size)) > 0)
            read.AddRange(buffer.AsSpan(0, count));

        Assert.Equal(string.Concat(ids.Select(id => id + "\n")), System.Text.Encoding.ASCII.GetString([.. read]));
    }

    [Fact]
    public async Task A_cancelled_read_of_the_stdin_stream_is_cancelled()
    {
        using var stream = new IdLinesStream([Id('a')]);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            _ = await stream.ReadAsync(new byte[64].AsMemory(), new CancellationToken(canceled: true))
        );
    }

    private static string Id(char c) => new(c, 40);

    private static GitRef Branch(string name, char id) =>
        new(name, RefKind.LocalBranch, name["refs/heads/".Length..], Id(id), null, null);

    private static GitRef Remote(string name, char id) =>
        new(name, RefKind.RemoteBranch, name["refs/remotes/".Length..], Id(id), null, null);

    private static GitRef Tag(string name, char id) => new(name, RefKind.Tag, name["refs/tags/".Length..], Id(id), null, null);
}
