using System.Globalization;
using System.Text;
using Darkraise.Git.Log;
using Darkraise.Git.Refs;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

public sealed class SharedStringsTests : IDisposable
{
    private const string Ada = "Ada <ada@example.com>";
    private const string Grace = "Grace <grace@example.com>";
    private const long Epoch = 1_700_000_000;

    private readonly GitTestEnvironment _environment = new();

    [Theory]
    [InlineData("git")]
    [InlineData("managed-graph")]
    [InlineData("managed-forced")]
    public async Task Two_commits_by_one_author_share_the_name_and_email_strings(string reader)
    {
        var repository = await ImportAsync("authors", [(Ada, 0), (Ada, 0), (Grace, 0), (Ada, 0)]);

        var commits = await ReadAsync(repository, reader);

        var adas = commits.Where(commit => commit.Author.Email == "ada@example.com").ToList();
        Assert.Equal(3, adas.Count);
        Assert.Same(adas[0].Author.Name, adas[1].Author.Name);
        Assert.Same(adas[0].Author.Email, adas[1].Author.Email);
        Assert.Equal("Grace", Assert.Single(commits, commit => commit.Author.Email == "grace@example.com").Author.Name);
    }

    [Theory]
    [InlineData("git")]
    [InlineData("managed-graph")]
    [InlineData("managed-forced")]
    public async Task A_parent_id_is_the_parent_commit_s_sha_instance(string reader)
    {
        var script = new StringBuilder();
        for (var i = 1; i <= 50; i++)
        {
            AppendCommit(script, i, Ada, Ada, 0);
            if (i > 1)
                script.Append(CultureInfo.InvariantCulture, $"from :{i - 1}\n");
            if (i is 20 or 40)
                script.Append(CultureInfo.InvariantCulture, $"merge :{i - 5}\n");
            script.Append('\n');
        }
        var repository = await ImportScriptAsync("parents", script);

        var commits = await ReadAsync(repository, reader);

        Assert.Equal(50, commits.Count);
        Assert.Equal(2, commits.Count(commit => commit.Parents.Count == 2));
        for (var i = 0; i < commits.Count; i++)
        {
            foreach (var parent in commits[i].Parents)
                Assert.Same(commits.Skip(i + 1).Single(later => later.Sha == parent).Sha, parent);
        }
    }

    [Theory]
    [InlineData("git")]
    [InlineData("managed-graph")]
    [InlineData("managed-forced")]
    public async Task An_author_who_is_the_committer_at_the_same_time_shares_one_signature(string reader)
    {
        var repository = await ImportAsync("signatures", [(Ada, 0), (Ada, 1)]);

        var commits = await ReadAsync(repository, reader);

        var first = Assert.Single(commits, commit => commit.Subject == "c1");
        var second = Assert.Single(commits, commit => commit.Subject == "c2");
        Assert.Same(first.Author, first.Committer);
        Assert.NotSame(second.Author, second.Committer);
        Assert.Equal(TimeSpan.FromSeconds(1), second.Committer.When - second.Author.When);
    }

    [Theory]
    [InlineData("git")]
    [InlineData("managed-graph")]
    [InlineData("managed-forced")]
    public async Task Two_commits_with_one_subject_share_the_subject_string(string reader)
    {
        var script = new StringBuilder();
        string[] messages = ["Fix lint issue\n", "Other change\n", "Fix lint issue\n\nWith a body.\n", "Fix lint issue\n"];
        for (var i = 1; i <= messages.Length; i++)
        {
            script.Append(CultureInfo.InvariantCulture, $"commit refs/heads/main\nmark :{i}\n");
            script.Append(CultureInfo.InvariantCulture, $"author {Ada} {Epoch + i * 10} +0000\n");
            script.Append(CultureInfo.InvariantCulture, $"committer {Ada} {Epoch + i * 10} +0000\n");
            script.Append(CultureInfo.InvariantCulture, $"data {Encoding.UTF8.GetByteCount(messages[i - 1])}\n{messages[i - 1]}");
            if (i > 1)
                script.Append(CultureInfo.InvariantCulture, $"from :{i - 1}\n");
            script.Append('\n');
        }
        var repository = await ImportScriptAsync("subjects", script);

        var commits = await ReadAsync(repository, reader);

        var fixes = commits.Where(commit => commit.Subject == "Fix lint issue").ToList();
        Assert.Equal(3, fixes.Count);
        Assert.Same(fixes[0].Subject, fixes[1].Subject);
        Assert.Same(fixes[0].Subject, fixes[2].Subject);
        Assert.Equal("Other change", Assert.Single(commits, commit => !fixes.Contains(commit)).Subject);
    }

    [Fact]
    public void The_pool_returns_one_instance_per_byte_sequence()
    {
        var pool = new IdentityPool();
        byte[] invalid = [0xC3, 0x28];

        var first = pool.Get(Encoding.UTF8.GetBytes("Ada").AsSpan());
        var second = pool.Get(Encoding.UTF8.GetBytes("Ada").AsSpan());
        var lower = pool.Get("ada"u8);
        var badFirst = pool.Get(invalid.AsSpan());
        var badSecond = pool.Get(((byte[])[0xC3, 0x28]).AsSpan());

        Assert.Same(first, second);
        Assert.Equal("Ada", first);
        Assert.NotSame(first, lower);
        Assert.Equal("ada", lower);
        Assert.Same(badFirst, badSecond);
        Assert.Equal(Encoding.UTF8.GetString(invalid), badFirst);
    }

    [Theory]
    [InlineData("git")]
    [InlineData("managed-graph")]
    public async Task A_mailmapped_name_is_still_shared(string reader)
    {
        var repository = await ImportAsync("mailmap", [(Ada, 0), (Ada, 0)]);
        await File.WriteAllTextAsync(Path.Combine(repository, ".mailmap"), "Ada Lovelace <ada@example.com>\n");

        var commits = await ReadAsync(repository, reader);

        Assert.Equal(2, commits.Count);
        Assert.Equal("Ada Lovelace", commits[0].Author.Name);
        Assert.Same(commits[0].Author.Name, commits[1].Author.Name);
    }

    // One commit per entry on a main line: the author, and the committer the same person that many seconds later.
    private Task<string> ImportAsync(string name, IReadOnlyList<(string Who, int CommitterDelay)> commits)
    {
        var script = new StringBuilder();
        for (var i = 1; i <= commits.Count; i++)
        {
            AppendCommit(script, i, commits[i - 1].Who, commits[i - 1].Who, commits[i - 1].CommitterDelay);
            if (i > 1)
                script.Append(CultureInfo.InvariantCulture, $"from :{i - 1}\n");
            script.Append('\n');
        }
        return ImportScriptAsync(name, script);
    }

    private static void AppendCommit(StringBuilder script, int i, string author, string committer, int committerDelay)
    {
        script.Append(CultureInfo.InvariantCulture, $"commit refs/heads/main\nmark :{i}\n");
        script.Append(CultureInfo.InvariantCulture, $"author {author} {Epoch + i * 10} +0000\n");
        script.Append(CultureInfo.InvariantCulture, $"committer {committer} {Epoch + i * 10 + committerDelay} +0000\n");
        script.Append(CultureInfo.InvariantCulture, $"data <<EOF\nc{i}\nEOF\n");
    }

    private async Task<string> ImportScriptAsync(string name, StringBuilder script)
    {
        var repository = await _environment.InitRepositoryAsync(name);
        await SyntheticHistory.ImportAsync(_environment, repository, Encoding.UTF8.GetBytes(script.ToString()));
        return repository;
    }

    private async Task<List<CommitInfo>> ReadAsync(string repository, string reader)
    {
        if (reader == "managed-graph")
            await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);
        var options = new HistoryReadOptions
        {
            Preferred = reader == "git" ? LogSource.Git : LogSource.Managed,
            ForceManagedWalk = reader == "managed-forced",
        };

        var read = GitHistory.ReadAsync(_environment.Runner, layout, refs, LogQuery.AllRefs(refs), options);
        var commits = new List<CommitInfo>();
        await foreach (var commit in read)
            commits.Add(commit);

        Assert.Equal(reader == "git" ? LogSource.Git : LogSource.Managed, read.Reader);
        return commits;
    }

    public void Dispose() => _environment.Dispose();
}
