using Darkraise.Tests.Assets.Sweep;

namespace Darkraise.Tests.Assets.Fixtures;

public sealed class FixtureTableTests
{
    private const string Made = """ "made": { "origin": "written for the tests", "licence": "MIT" } """;

    private static IReadOnlyList<string> Check(string sources, string files, params string[] present)
    {
        using TempTree tree = new();
        foreach (string file in present)
            tree.Write(file, 1);
        tree.Write(
            FixtureTable.FileName,
            System.Text.Encoding.UTF8.GetBytes($$"""{ "schemaVersion": 1, "sources": { {{sources}} }, "files": { {{files}} } }""")
        );
        return FixtureTable.Check(tree.Root);
    }

    [Fact]
    public void A_folder_whose_every_file_names_a_source_with_an_origin_and_a_licence_has_no_problem()
    {
        var problems = Check(Made, """ "png/a.png": "made", "gltf/parts/a.bin": "made" """, "png/a.png", "gltf/parts/a.bin");

        Assert.Empty(problems);
    }

    [Fact]
    public void A_file_the_table_does_not_list_is_a_problem()
    {
        var problems = Check(Made, """ "png/a.png": "made" """, "png/a.png", "png/b.png");

        Assert.Equal("png/b.png", Assert.Single(problems).Split(':')[0]);
    }

    [Theory]
    [InlineData(""" "made": { "origin": "written for the tests" } """, "licence")]
    [InlineData(""" "made": { "origin": "written for the tests", "licence": " " } """, "licence")]
    [InlineData(""" "made": { "licence": "MIT" } """, "origin")]
    [InlineData(""" "made": { "origin": "", "licence": "MIT" } """, "origin")]
    public void A_file_whose_source_lacks_an_origin_or_a_licence_is_a_problem(string sources, string missing)
    {
        var problems = Check(sources, """ "png/a.png": "made" """, "png/a.png");

        string problem = Assert.Single(problems);
        Assert.StartsWith("png/a.png:", problem);
        Assert.Contains(missing, problem);
    }

    [Fact]
    public void A_file_that_names_a_source_the_table_does_not_have_is_a_problem()
    {
        var problems = Check(Made, """ "png/a.png": "found" """, "png/a.png");

        string problem = Assert.Single(problems);
        Assert.StartsWith("png/a.png:", problem);
        Assert.Contains("'found'", problem);
    }

    [Fact]
    public void An_entry_whose_file_is_gone_is_a_problem()
    {
        var problems = Check(Made, """ "png/a.png": "made", "png/gone.png": "made" """, "png/a.png");

        Assert.Equal("png/gone.png", Assert.Single(problems).Split(':')[0]);
    }

    [Fact]
    public void Files_lists_every_file_but_the_table_itself_by_its_path_under_the_folder()
    {
        using TempTree tree = new();
        tree.Write("wav/tone.wav", 1);
        tree.Write("gltf/parts/a.bin", 1);
        tree.Write(FixtureTable.FileName, 1);

        Assert.Equal(["gltf/parts/a.bin", "wav/tone.wav"], FixtureTable.Files(tree.Root));
    }
}
