using Darkraise.Git.Conflicts;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Win32UI.Tests;

public sealed class MergeResolutionTests
{
    internal static ConflictRegion Common(params string[] lines) => new(ConflictRegionKind.Common, lines, lines, lines);

    internal static ConflictRegion Conflict(string[] ours, string[] @base, string[] theirs) =>
        new(ConflictRegionKind.Conflict, ours, @base, theirs);

    // "a", a conflict (ours b1 / base b0 / theirs b2 b3), "c", a conflict where ours deleted d0 and theirs changed it, "e".
    internal static ConflictDocument Sample(string lineEnding = "\n") =>
        new(
            "src/a.txt",
            [Common("a"), Conflict(["b1"], ["b0"], ["b2", "b3"]), Common("c"), Conflict([], ["d0"], ["d2"]), Common("e")],
            lineEnding
        );

    [Fact]
    public void Only_conflicts_start_unresolved()
    {
        var resolution = new MergeResolution(Sample());

        Assert.Equal([null, null, null, null, null], resolution.Choices);
        Assert.Equal([1, 3], resolution.ConflictRegions);
        Assert.Equal(2, resolution.UnresolvedCount);
        Assert.Equal(["a"], resolution.ResolutionAt(0));
        Assert.Null(resolution.ResolutionAt(1));
    }

    [Theory]
    [InlineData(ConflictChoice.Ours, new[] { "b1" })]
    [InlineData(ConflictChoice.Theirs, new[] { "b2", "b3" })]
    [InlineData(ConflictChoice.OursThenTheirs, new[] { "b1", "b2", "b3" })]
    [InlineData(ConflictChoice.TheirsThenOurs, new[] { "b2", "b3", "b1" })]
    [InlineData(ConflictChoice.Base, new[] { "b0" })]
    public void Each_choice_takes_its_lines(ConflictChoice choice, string[] expected)
    {
        var resolution = new MergeResolution(Sample());

        Assert.True(resolution.Choose(1, choice));

        Assert.Equal(choice, resolution.Choices[1]);
        Assert.Equal(expected, resolution.ResolutionAt(1));
        Assert.Equal(1, resolution.UnresolvedCount);
        Assert.False(resolution.Choose(1, choice));
    }

    [Theory]
    [InlineData("\n", "a\nb2\nb3\nc\ne\n")]
    [InlineData("\r\n", "a\r\nb2\r\nb3\r\nc\r\ne\r\n")]
    public void The_result_joins_every_line_with_the_document_line_ending(string lineEnding, string expected)
    {
        var resolution = new MergeResolution(Sample(lineEnding));
        resolution.Choose(1, ConflictChoice.Theirs);
        resolution.Choose(3, ConflictChoice.Ours);

        Assert.Equal(expected, resolution.BuildResult());
    }

    [Fact]
    public void The_result_is_refused_while_a_conflict_is_unresolved()
    {
        var resolution = new MergeResolution(Sample());
        resolution.Choose(1, ConflictChoice.Ours);

        var refused = Assert.Throws<InvalidOperationException>(resolution.BuildResult);

        Assert.Equal("1 conflict(s) are not resolved yet.", refused.Message);
    }

    [Fact]
    public void Custom_text_is_set_only_through_set_custom_and_a_later_choice_replaces_it()
    {
        var resolution = new MergeResolution(Sample());

        Assert.True(resolution.SetCustom(1, ["x", "y"]));
        var custom = resolution.ResolutionAt(1);
        Assert.False(resolution.SetCustom(1, ["x", "y"]));
        Assert.Throws<ArgumentException>(() => resolution.Choose(1, ConflictChoice.Custom));
        resolution.Choose(1, ConflictChoice.Ours);

        Assert.Equal(["x", "y"], custom);
        Assert.Equal(["b1"], resolution.ResolutionAt(1));
        Assert.Equal(ConflictChoice.Ours, resolution.Choices[1]);
    }

    [Fact]
    public void Only_conflict_regions_take_choices_and_clear_unresolves_one()
    {
        var resolution = new MergeResolution(Sample());

        Assert.Throws<ArgumentException>(() => resolution.Choose(0, ConflictChoice.Ours));
        Assert.Throws<ArgumentOutOfRangeException>(() => resolution.Choose(5, ConflictChoice.Ours));
        Assert.Throws<ArgumentException>(() => resolution.SetCustom(2, ["x"]));
        Assert.False(resolution.Clear(3));
        resolution.Choose(3, ConflictChoice.Base);
        Assert.True(resolution.Clear(3));
        Assert.Null(resolution.Choices[3]);
        Assert.Equal(2, resolution.UnresolvedCount);
    }

    [Fact]
    public void The_conflict_regions_cannot_be_changed_through_a_cast()
    {
        var regions = new MergeResolution(MergeViewTests.Long()).ConflictRegions;

        Assert.Throws<NotSupportedException>(() => ((IList<int>)regions).Add(9));
    }
}
