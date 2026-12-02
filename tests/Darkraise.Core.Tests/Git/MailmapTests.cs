using System.Text;
using Darkraise.Git.Log;

namespace Darkraise.Tests.Git;

public sealed class MailmapTests : IDisposable
{
    private const string Entries =
        "# a comment\n"
        + "Proper Name <proper@example.invalid>\n"
        + "<fixed@example.invalid> <old@example.invalid>\n"
        + "Both Fixed <both@example.invalid> <Mixed@Example.Invalid>\n"
        + "Named Only <named@example.invalid> Commit Name <shared@example.invalid>\r\n"
        + "Other Named <other@example.invalid> Other Name <shared@example.invalid>\n"
        + "  Padded   <padded@example.invalid>   # trailing text\n"
        + "Nobody <> <empty-first@example.invalid>\n"
        + "Empty Old <empty-old@example.invalid> <>\n"
        + "Later Wins <proper@example.invalid>\n";

    private static readonly string[] Contacts =
    [
        "someone <proper@example.invalid>",
        "x <old@example.invalid>",
        "Y <MIXED@example.INVALID>",
        "Commit Name <shared@example.invalid>",
        "COMMIT NAME <SHARED@EXAMPLE.INVALID>",
        "Unknown Name <shared@example.invalid>",
        "other name <shared@example.invalid>",
        "p <padded@example.invalid>",
        "n <empty-first@example.invalid>",
        "e <>",
        "Untouched <untouched@example.invalid>",
        "Ünïcödé <PROPER@example.invalid>",
    ];

    private readonly GitTestEnvironment _environment = new();

    private static string Format(GitSignature signature) => $"{signature.Name} <{signature.Email}>";

    private static GitSignature Signature(string contact)
    {
        var less = contact.IndexOf('<');
        return new GitSignature(contact[..less].TrimEnd(), contact[(less + 1)..^1], DateTimeOffset.UnixEpoch);
    }

    private async Task AssertMatchesCheckMailmapAsync(string repository, Mailmap mailmap)
    {
        var expected = (await _environment.GitAsync(repository, ["check-mailmap", .. Contacts])).Split('\n').ToArray();

        Assert.Equal(expected, Contacts.Select(contact => Format(mailmap.Apply(Signature(contact)))).ToArray());
    }

    [Fact]
    public async Task The_work_tree_mailmap_maps_like_git_check_mailmap()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await File.WriteAllTextAsync(Path.Combine(repository, ".mailmap"), Entries);

        var mailmap = Mailmap.Load(await CatFileOracle.LayoutAsync(_environment, repository));

        await AssertMatchesCheckMailmapAsync(repository, mailmap);
        Assert.Equal("Later Wins", mailmap.Apply(Signature("a <proper@example.invalid>")).Name);
    }

    [Fact]
    public async Task Mailmap_file_from_the_repository_config_is_read_after_the_work_tree_file()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await File.WriteAllTextAsync(Path.Combine(repository, ".mailmap"), "Tree Name <proper@example.invalid>\n");
        await File.WriteAllTextAsync(Path.Combine(repository, "extra.mailmap"), Entries);
        await _environment.GitAsync(repository, "config", "mailmap.file", "extra.mailmap");

        var mailmap = Mailmap.Load(await CatFileOracle.LayoutAsync(_environment, repository));

        await AssertMatchesCheckMailmapAsync(repository, mailmap);
    }

    [Fact]
    public async Task No_mailmap_leaves_signatures_unchanged()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var signature = new GitSignature("Name", "name@example.invalid", DateTimeOffset.UnixEpoch);

        var mailmap = Mailmap.Load(await CatFileOracle.LayoutAsync(_environment, repository));

        Assert.Equal(0, mailmap.Count);
        Assert.Same(signature, mailmap.Apply(signature));
    }

    [Theory]
    [InlineData("nul")]
    [InlineData("long line")]
    [InlineData("invalid utf-8")]
    [InlineData("replacement character")]
    public async Task Files_git_would_read_differently_are_refused(string defect)
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        byte[] content = defect switch
        {
            "nul" => [.. "Name <a@x>"u8, 0, .. " <b@x>\n"u8],
            "long line" => Encoding.ASCII.GetBytes("Name <a@x> " + new string('x', 1012) + "\n"),
            "invalid utf-8" => [.. "Na"u8, 0xFF, .. "me <a@x>\n"u8],
            _ => Encoding.UTF8.GetBytes("Na�me <a@x>\n"),
        };
        await File.WriteAllBytesAsync(Path.Combine(repository, ".mailmap"), content);
        var layout = await CatFileOracle.LayoutAsync(_environment, repository);

        Assert.Throws<InvalidDataException>(() => Mailmap.Load(layout));
    }

    [Fact]
    public async Task A_line_git_reads_whole_is_accepted()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var line = "Long Name <long@example.invalid> " + new string('x', 989);
        Assert.Equal(1022, line.Length);
        await File.WriteAllTextAsync(Path.Combine(repository, ".mailmap"), line + "\n");

        var mailmap = Mailmap.Load(await CatFileOracle.LayoutAsync(_environment, repository));

        Assert.Equal("Long Name", mailmap.Apply(Signature("n <long@example.invalid>")).Name);
    }

    [Fact]
    public void Lookups_fold_ascii_case_only()
    {
        var mailmap = Mailmap.Parse("Mapped <mapped@x> <ÄBC@x>\n");

        // strcasecmp folds x/X but not ä/Ä.
        Assert.Equal("Mapped", mailmap.Apply(Signature("n <ÄBC@X>")).Name);
        Assert.Equal("n", mailmap.Apply(Signature("n <äBC@x>")).Name);
    }

    public void Dispose() => _environment.Dispose();
}
