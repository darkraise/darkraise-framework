using System.Text;
using Darkraise.Git.Conflicts;

namespace Darkraise.Tests.Git;

public sealed class ConflictDocumentBuilderTests
{
    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    // ConflictRegion holds lists, which records compare by reference, so regions are compared through this shape.
    internal static (ConflictRegionKind, string, string, string)[] Shape(IEnumerable<ConflictRegion> regions) =>
        [
            .. regions.Select(region =>
                (region.Kind, string.Join("|", region.Ours), string.Join("|", region.Base), string.Join("|", region.Theirs))
            ),
        ];

    [Fact]
    public void Diff3_output_becomes_common_and_conflict_regions()
    {
        // `git merge-file -p --diff3 --marker-size=12 -L ours -L base -L theirs` output (probe, 2026-10-06).
        const string merged =
            "ONE\ntwo\nthree\n<<<<<<<<<<<< ours\nfour main\n|||||||||||| base\nfour\n============\nfour topic\n>>>>>>>>>>>> theirs\nfive\nsix\n";

        var regions = ConflictDocumentBuilder.ParseMerged(merged, 12);

        Assert.Equal(
            new[]
            {
                (ConflictRegionKind.Common, "ONE|two|three", "ONE|two|three", "ONE|two|three"),
                (ConflictRegionKind.Conflict, "four main", "four", "four topic"),
                (ConflictRegionKind.Common, "five|six", "five|six", "five|six"),
            },
            Shape(regions)
        );
    }

    [Fact]
    public void Crlf_output_loses_its_carriage_returns_and_an_empty_side_stays_empty()
    {
        const string merged = "<<<<<<< ours\r\nTWO o\r\n||||||| base\r\n=======\r\n>>>>>>> theirs\r\nthree\r\n\r\n";

        var regions = ConflictDocumentBuilder.ParseMerged(merged, 7);

        Assert.Equal(
            new[] { (ConflictRegionKind.Conflict, "TWO o", "", ""), (ConflictRegionKind.Common, "three|", "three|", "three|") },
            Shape(regions)
        );
        Assert.Empty(regions[0].Base);
        Assert.Empty(regions[0].Theirs);
    }

    [Fact]
    public void Lines_that_only_look_like_shorter_markers_are_content()
    {
        const string merged =
            "=======\n<<<<<<<<< ours\n<<<<<<< ours\n||||||||| base\n=======\n=========\n>>>>>>> theirs\n>>>>>>>>> theirs\n";

        var regions = ConflictDocumentBuilder.ParseMerged(merged, 9);

        Assert.Equal(
            new[]
            {
                (ConflictRegionKind.Common, "=======", "=======", "======="),
                (ConflictRegionKind.Conflict, "<<<<<<< ours", "=======", ">>>>>>> theirs"),
            },
            Shape(regions)
        );
    }

    [Fact]
    public void Output_that_ends_inside_a_conflict_is_rejected()
    {
        Assert.Throws<FormatException>(() => ConflictDocumentBuilder.ParseMerged("<<<<<<< ours\na\n", 7));
    }

    [Fact]
    public void Empty_output_has_no_regions()
    {
        Assert.Empty(ConflictDocumentBuilder.ParseMerged("", 7));
    }

    [Fact]
    public void Conflicts_with_nothing_between_them_have_no_common_region_between()
    {
        const string merged =
            "<<<<<<< ours\na\n||||||| base\nb\n=======\nc\n>>>>>>> theirs\n"
            + "<<<<<<< ours\nd\n||||||| base\ne\n=======\nf\n>>>>>>> theirs\n";

        var regions = ConflictDocumentBuilder.ParseMerged(merged, 7);

        Assert.Equal(
            new[] { (ConflictRegionKind.Conflict, "a", "b", "c"), (ConflictRegionKind.Conflict, "d", "e", "f") },
            Shape(regions)
        );
    }

    [Fact]
    public void A_conflict_at_the_very_end_has_no_common_region_after_it()
    {
        const string merged = "keep\n<<<<<<< ours\na\n||||||| base\nb\n=======\nc\n>>>>>>> theirs\n";

        var regions = ConflictDocumentBuilder.ParseMerged(merged, 7);

        Assert.Equal(
            new[] { (ConflictRegionKind.Common, "keep", "keep", "keep"), (ConflictRegionKind.Conflict, "a", "b", "c") },
            Shape(regions)
        );
    }

    [Fact]
    public void The_marker_is_longer_than_every_line_and_at_least_seven()
    {
        var stages = new ConflictStages(Bytes("short\n"), Bytes(new string('=', 40) + "\r\nx"), null);

        Assert.Equal(42, ConflictDocumentBuilder.MarkerSize(stages));
        Assert.Equal(7, ConflictDocumentBuilder.MarkerSize(new ConflictStages(Bytes("a\n"), Bytes(""), Bytes("b"))));
    }

    [Fact]
    public void A_missing_stage_makes_the_whole_file_one_conflict()
    {
        var addAdd = ConflictDocumentBuilder.WholeFile(new ConflictStages(null, Bytes("main\n"), Bytes("topic\n")));
        var deletedByThem = ConflictDocumentBuilder.WholeFile(
            new ConflictStages(Bytes("keep\nme\n"), Bytes("changed\r\nme\r\n"), null)
        );

        Assert.Equal(new[] { (ConflictRegionKind.Conflict, "main", "", "topic") }, Shape(addAdd));
        Assert.Equal(new[] { (ConflictRegionKind.Conflict, "changed|me", "keep|me", "") }, Shape(deletedByThem));
    }

    [Theory]
    [InlineData("a\r\nb\r\nc\n", "\r\n")]
    [InlineData("a\nb\r\nc\n", "\n")]
    [InlineData("a\r\nb\n", "\n")]
    [InlineData("no line break", "\n")]
    public void The_line_ending_is_the_one_most_lines_use(string content, string expected)
    {
        Assert.Equal(expected, ConflictDocumentBuilder.DetectLineEnding(Bytes(content)));
    }

    [Fact]
    public void Binary_stages_are_recognised()
    {
        Assert.True(ConflictDocumentBuilder.IsBinary(new ConflictStages(null, [0, 1, 2], Bytes("text"))));
        Assert.False(ConflictDocumentBuilder.IsBinary(new ConflictStages(Bytes("a"), Bytes("b"), null)));
    }

    [Fact]
    public void Splitting_keeps_empty_lines_but_not_the_final_line_break()
    {
        Assert.Equal(new[] { "a", "", "b" }, ConflictDocumentBuilder.SplitLines("a\n\nb\n"));
        Assert.Equal(new[] { "a", "b" }, ConflictDocumentBuilder.SplitLines("a\r\nb"));
        Assert.Empty(ConflictDocumentBuilder.SplitLines(""));
    }
}
