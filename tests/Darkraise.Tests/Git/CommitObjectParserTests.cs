using System.Globalization;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Objects;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

public sealed class CommitObjectParserTests : IDisposable
{
    private const string Tree = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";
    private const string ParentA = "1111111111111111111111111111111111111111";
    private const string ParentB = "2222222222222222222222222222222222222222";

    private readonly GitTestEnvironment _environment = new();

    private static byte[] Commit(string headerTail, string message) =>
        Encoding.UTF8.GetBytes($"tree {Tree}\n{headerTail}\n{message}");

    // git's %aI: strict ISO 8601, with Z for a zero offset.
    private static string Iso(DateTimeOffset when) =>
        when.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)
        + (when.Offset == TimeSpan.Zero ? "Z" : when.ToString("zzz", CultureInfo.InvariantCulture));

    [Fact]
    public void Parse_reads_every_field()
    {
        var content = Commit(
            $"parent {ParentA}\nparent {ParentB}\nauthor Ada Lovelace <ada@example.invalid> 1700000000 +0530\n"
                + "committer Grace <grace@example.invalid> 1700000100 -0000\n",
            "Subject line\n\nBody\n"
        );

        var commit = CommitObjectParser.Parse("abc", content);

        Assert.Equal("abc", commit.Sha);
        Assert.Equal(Tree, commit.Tree);
        Assert.Equal(new[] { ParentA, ParentB }, commit.Parents);
        Assert.Equal("Ada Lovelace", commit.Author.Name);
        Assert.Equal("ada@example.invalid", commit.Author.Email);
        Assert.Equal(new DateTimeOffset(2023, 11, 15, 3, 43, 20, TimeSpan.FromMinutes(330)), commit.Author.When);
        Assert.Equal(TimeSpan.FromMinutes(330), commit.Author.When.Offset);
        Assert.Equal(TimeSpan.Zero, commit.Committer.When.Offset);
        Assert.Equal(1_700_000_100, commit.Committer.When.ToUnixTimeSeconds());
        Assert.Null(commit.Encoding);
        Assert.Equal("Subject line\n\nBody\n", commit.Message);
    }

    [Theory]
    [InlineData("one line", "one line")]
    [InlineData("first\nsecond\n\nbody", "first second")]
    [InlineData("\n\n  indented  \nnext\t\n\nbody", "  indented next")]
    [InlineData("crlf one\r\ncrlf two\r\n\r\nbody", "crlf one crlf two")]
    [InlineData(" \t\n\n", "")]
    [InlineData("", "")]
    [InlineData("title\n \nnot subject", "title")]
    public void ExtractSubject_joins_the_first_paragraph_like_git(string message, string subject)
    {
        Assert.Equal(subject, CommitObjectParser.ExtractSubject(message));
    }

    [Fact]
    public void The_last_author_and_committer_lines_win_and_a_nul_ends_the_text()
    {
        var content = Commit(
            "author First <first@example.invalid> 1 +0000\ncommitter C <c@example.invalid> 2 +0000\n"
                + "author Second <second@example.invalid> 3 +0100\n",
            "kept\0dropped"
        );

        var commit = CommitObjectParser.Parse("abc", content);

        Assert.Equal("Second", commit.Author.Name);
        Assert.Equal(3, commit.Author.When.ToUnixTimeSeconds());
        Assert.Equal("kept", commit.Message);
    }

    [Theory]
    [InlineData("  Spaced Name  <e@x> 5 +0000", "  Spaced Name", "e@x")]
    [InlineData("<only@x> 5 +0000", "", "only@x")]
    [InlineData("Broken <a>b> 5 +0000", "Broken", "a")]
    public void Identities_split_like_git(string ident, string name, string email)
    {
        var signature = CommitObjectParser.ParseSignature("abc", ident);

        Assert.Equal((name, email), (signature.Name, signature.Email));
        Assert.Equal(5, signature.When.ToUnixTimeSeconds());
    }

    [Theory]
    [InlineData("No Date <e@x>")]
    [InlineData("No Zone <e@x> 5")]
    [InlineData("No Mail 5 +0000")]
    [InlineData("Far Zone <e@x> 5 +1500")]
    [InlineData("Bad Minutes <e@x> 5 +0060")]
    [InlineData("Year Ten Thousand <e@x> 253402300800 +0000")]
    [InlineData("Late Zone <e@x> 253402300799 +1400")]
    public void Identities_git_cannot_show_as_iso_dates_are_rejected(string ident)
    {
        Assert.Throws<InvalidDataException>(() => CommitObjectParser.ParseSignature("abc", ident));
    }

    [Fact]
    public void A_date_beyond_time_t_shows_as_the_epoch_like_git()
    {
        var signature = CommitObjectParser.ParseSignature("abc", "Big <e@x> 99999999999999999999 +0700");

        Assert.Equal(DateTimeOffset.UnixEpoch, signature.When);
        Assert.Equal(TimeSpan.Zero, signature.When.Offset);
    }

    [Theory]
    [InlineData("author A <a@x> 10 +0000\ncommitter C <c@x> 1700000000 +0100\n", 1_700_000_000UL)]
    [InlineData("author A <a@x> 10 +0000\ncommitter C <c@x> 123abc\n", 123UL)]
    [InlineData("committer C <c@x> 1700000000 +0100\nauthor A <a@x> 10 +0000\n", 0UL)]
    [InlineData("author A <a@x> 10 +0000\nencoding x\ncommitter C <c@x> 5 +0000\n", 0UL)]
    [InlineData("author A <a@x> 10 +0000\ncommitter C <c@x> none\n", 0UL)]
    [InlineData("author A <a@x> 10 +0000\ncommitter C <c@x> -5 +0000\n", ulong.MaxValue - 4)]
    public void The_sort_date_follows_parse_commit_date(string header, ulong expected)
    {
        var parsed = CommitObjectParser.ParseHeader("abc", Commit(header, "m"));

        Assert.Equal(expected, parsed.CommitDate);
    }

    [Theory]
    [InlineData("tree 4b825dc642cb6eb9a060e54bf8d69288fbee4904")]
    [InlineData("tree 4b825dc642cb6eb9a060e54bf8d69288fbee490Z\nauthor A <a@x> 1 +0000\n")]
    [InlineData("parent 1111111111111111111111111111111111111111\n")]
    [InlineData(
        "tree 4b825dc642cb6eb9a060e54bf8d69288fbee4904\nparent 11111111111111111111111111111111111111\nauthor A <a@x> 1 +0000\n"
    )]
    public void Bogus_headers_are_rejected(string content)
    {
        Assert.Throws<InvalidDataException>(() => CommitObjectParser.ParseHeader("abc", Encoding.UTF8.GetBytes(content)));
    }

    [Fact]
    public void Encoding_headers_decode_through_the_code_pages()
    {
        var latin1 = Encoding.Latin1;
        byte[] content =
        [
            .. Encoding.ASCII.GetBytes($"tree {Tree}\nauthor "),
            .. latin1.GetBytes("José <j@x> 1 +0000\ncommitter José <j@x> 1 +0000\nencoding ISO-8859-1\n\nCafé"),
        ];
        byte[] undefined =
        [
            .. Encoding.ASCII.GetBytes(
                $"tree {Tree}\nauthor W <w@x> 1 +0000\ncommitter W <w@x> 1 +0000\nencoding windows-1252\n\nbad "
            ),
            0x81,
        ];

        var commit = CommitObjectParser.Parse("abc", content);
        var raw = CommitObjectParser.Parse("abc", undefined);

        Assert.Equal("ISO-8859-1", commit.Encoding);
        Assert.Equal("José", commit.Author.Name);
        Assert.Equal("Café", commit.Message);
        Assert.Equal("bad �", raw.Message);
    }

    [Theory]
    [InlineData("ISO-8859-7")]
    [InlineData("Shift_JIS")]
    [InlineData("x-darkraise-unknown")]
    public void Encodings_not_verified_against_git_are_refused(string encoding)
    {
        var content = Encoding.ASCII.GetBytes(
            $"tree {Tree}\nauthor A <a@x> 1 +0000\ncommitter A <a@x> 1 +0000\nencoding {encoding}\n\nplain"
        );

        Assert.Throws<NotSupportedException>(() => CommitObjectParser.Parse("abc", content));
    }

    [Fact]
    public async Task Every_commit_of_a_random_history_parses_as_git_shows_it()
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_environment, "dag", seed: 7, commits: 60);
        const string format = "%H%n%T%n%P%n%an%n%ae%n%aI%n%cn%n%ce%n%cI%n%s";
        var shown = (await _environment.GitAsync(repository, "log", "-z", "--format=" + format, "--all")).Split(
            '\0',
            StringSplitOptions.RemoveEmptyEntries
        );
        Assert.True(shown.Length >= 30, $"only {shown.Length} commits are reachable");

        foreach (var record in shown)
        {
            var sha = record[..40];
            var raw = await _environment.Runner.RunAsync(new GitInvocation(repository, ["cat-file", "commit", sha]));
            var commit = CommitObjectParser.Parse(sha, raw.StandardOutput);
            var actual = string.Join(
                '\n',
                commit.Sha,
                commit.Tree,
                string.Join(' ', commit.Parents),
                commit.Author.Name,
                commit.Author.Email,
                Iso(commit.Author.When),
                commit.Committer.Name,
                commit.Committer.Email,
                Iso(commit.Committer.When),
                CommitObjectParser.ExtractSubject(commit.Message)
            );
            Assert.Equal(record, actual);
        }
    }

    public void Dispose() => _environment.Dispose();

    [Theory]
    [InlineData("subject", false)]
    [InlineData("subject\n", false)]
    [InlineData("first line\nsecond line\n", false)]
    [InlineData("subject\n\nbody", true)]
    [InlineData("subject\n\nSigned-off-by: Ada <ada@example.com>\n", true)]
    [InlineData("subject\n\n  \n\t\n", false)]
    [InlineData("\n\nsubject\n\nbody\n", true)]
    [InlineData("crlf\r\n\r\nbody\r\n", true)]
    public void HasBody_is_text_after_the_first_paragraph(string message, bool expected) =>
        Assert.Equal(expected, CommitObjectParser.HasBody(message));
}
