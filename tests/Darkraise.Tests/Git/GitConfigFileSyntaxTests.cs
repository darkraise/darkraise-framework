using Darkraise.Git;
using Darkraise.Text.Ini;

namespace Darkraise.Tests.Git;

public sealed class GitConfigFileSyntaxTests
{
    // Every expectation below is what `git config -f <file> --list -z` printed for this text (git 2.53, 2026-10-07).
    private const string Content =
        "# whole-line hash\n; whole-line semicolon\n[core]\n\tbare = false # trailing hash\n\teditor = vim ; trailing semi\n"
        + "[remote \"Origin\"]\n\turl = \"https://example.invalid/a#b\" # c\n"
        + "\tfetch = +refs/heads/*:refs/remotes/origin/*\n\tfetch = +refs/tags/*:refs/tags/*\n"
        + "[flag]\n\tbare\n\tempty =\n"
        + "[esc]\n\tmsg = \"a\\\"b\\\\c\\td\\ne\"\n\tcont = one \\\n\t  two\n\tspaced = x   y   \n\tmixed = \"  q  \" tail  \n\tback = x\\by\n"
        + "[Sec.Sub]\n\tK = 1\n[same] k = v\n[sub \"a\\\"b\\\\c\\d\"]\n\tk = w\n[Up]\n\tName-2 = n\n";

    [Fact]
    public void Comments_are_dropped_outside_quotes_and_kept_inside_them()
    {
        var config = GitConfigFile.Parse(Content);

        Assert.Equal("false", config.Get("core.bare"));
        Assert.Equal("vim", config.Get("core.editor"));
        Assert.Equal("https://example.invalid/a#b", config.Get("remote.Origin.url"));
    }

    [Fact]
    public void A_repeated_key_keeps_every_value_in_order_and_Get_returns_the_last()
    {
        var config = GitConfigFile.Parse(Content);

        Assert.Equal(["+refs/heads/*:refs/remotes/origin/*", "+refs/tags/*:refs/tags/*"], config.GetAll("remote.Origin.fetch"));
        Assert.Equal("+refs/tags/*:refs/tags/*", config.Get("remote.Origin.fetch"));
        Assert.Empty(config.GetAll("remote.Origin.pushurl"));
        Assert.Null(config.Get("remote.Origin.pushurl"));
    }

    [Fact]
    public void A_name_without_a_value_is_true_and_an_empty_value_is_false()
    {
        var config = GitConfigFile.Parse(Content);

        Assert.Equal("true", config.Get("flag.bare"));
        Assert.True(config.GetBool("flag.bare"));
        Assert.Equal("", config.Get("flag.empty"));
        Assert.False(config.GetBool("flag.empty"));
        Assert.False(config.GetBool("core.bare"));
    }

    [Fact]
    public void Quotes_escapes_continuations_and_whitespace_follow_git()
    {
        var config = GitConfigFile.Parse(Content);

        Assert.Equal("a\"b\\c\td\ne", config.Get("esc.msg"));
        Assert.Equal("one \t  two", config.Get("esc.cont"));
        Assert.Equal("x   y", config.Get("esc.spaced"));
        Assert.Equal("  q   tail", config.Get("esc.mixed"));
        Assert.Equal("x\by", config.Get("esc.back"));
    }

    [Fact]
    public void Section_and_name_match_case_insensitively_and_the_subsection_exactly()
    {
        var config = GitConfigFile.Parse(Content);

        Assert.Equal("https://example.invalid/a#b", config.Get("REMOTE.Origin.URL"));
        Assert.Null(config.Get("remote.origin.url"));
        Assert.Equal("1", config.Get("sec.sub.k"));
        Assert.Equal("v", config.Get("same.k"));
        Assert.Equal("w", config.Get("sub.a\"b\\cd.k"));
        Assert.Equal("n", config.Get("up.name-2"));
    }

    [Fact]
    public void Windows_line_endings_read_the_same()
    {
        var config = GitConfigFile.Parse(Content.Replace("\n", "\r\n"));

        Assert.Equal("one \t  two", config.Get("esc.cont"));
        Assert.Equal("x   y", config.Get("esc.spaced"));
        Assert.Equal(["+refs/heads/*:refs/remotes/origin/*", "+refs/tags/*:refs/tags/*"], config.GetAll("remote.Origin.fetch"));
    }

    [Theory]
    [InlineData("[core]\n\tbad = a\\cb\n")]
    [InlineData("[core]\n\tbad = \"open\n")]
    [InlineData("[core\n\tbare = true\n")]
    [InlineData("[core]\n\tbare # comment\n")]
    public void Content_git_rejects_throws_when_read_but_not_when_constructed(string content)
    {
        var config = GitConfigFile.Parse(content);

        Assert.Throws<FormatException>(() => config.Get("core.bare"));
    }

    [Fact]
    public void A_name_before_any_section_reads_as_the_bare_name()
    {
        var config = GitConfigFile.Parse("bare = true\n[core]\n\tx = 1\n");

        Assert.Equal("true", config.Get("bare"));
        Assert.Equal("1", config.Get("core.x"));
    }

    [Fact]
    public void A_leading_byte_order_mark_is_skipped()
    {
        var config = GitConfigFile.Parse((char)0xFEFF + "[core]\n\tbare = true\n");

        Assert.True(config.GetBool("core.bare"));
    }

    [Fact]
    public void The_older_members_still_read_a_plain_file_as_before()
    {
        var config = GitConfigFile.Parse(
            "[user]\n\tname = Darkraise\n[remote \"origin\"]\n\turl = https://example.invalid/repo.git\n"
        );

        Assert.Equal("Darkraise", config.UserName);
        Assert.Equal(config.UserName, config.Get("user.name"));
        Assert.Equal(config.GetRemote("origin")?.Url, config.Get("remote.origin.url"));
    }

    [Fact]
    public void A_config_built_from_an_ini_file_answers_from_that_file()
    {
        var ini = new IniParser().Parse("[core]\nbare = true\n");
        var config = new GitConfigFile(ini);

        Assert.True(config.GetBool("core.bare"));
        Assert.Equal(["true"], config.GetAll("CORE.BARE"));
    }

    [Fact]
    public void Load_reads_the_file_with_git_syntax()
    {
        var path = Path.Combine(Path.GetTempPath(), $"darkraise-config-{Guid.NewGuid():N}");
        File.WriteAllText(path, Content);
        try
        {
            var config = GitConfigFile.Load(path);

            Assert.Equal("x   y", config.Get("esc.spaced"));
            Assert.Equal(2, config.GetAll("remote.Origin.fetch").Count);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
