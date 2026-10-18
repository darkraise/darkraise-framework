using System.Linq;
using Darkraise.Games.SpaceRanger.Quests.Player;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger.Quests.Player;

public class DiamondReferenceTests
{
    [Fact]
    public void Plain_and_formula_references_are_found_in_order()
    {
        var refs = QuestSubstitution.DiamondReferences("a [d1] b [d12:[p2]+1] c").ToList();
        Assert.Equal(
            [new QuestDiamondReference(2, 1, null, false, true), new QuestDiamondReference(9, 12, "[p2]+1", false, true)],
            refs
        );
    }

    [Fact]
    public void Brackets_inside_the_formula_are_counted()
    {
        var reference = Assert.Single(QuestSubstitution.DiamondReferences("[d2: [p1] + [p3]] tail"));
        Assert.Equal(" [p1] + [p3]", reference.Formula);
        Assert.True(reference.Closed);
    }

    [Fact]
    public void A_curly_formula_is_unwrapped_and_flagged()
    {
        var reference = Assert.Single(QuestSubstitution.DiamondReferences("[d1:{[p1]*2}]"));
        Assert.Equal("[p1]*2", reference.Formula);
        Assert.True(reference.Curly);
    }

    [Fact]
    public void An_unclosed_formula_is_empty_and_not_closed()
    {
        var reference = Assert.Single(QuestSubstitution.DiamondReferences("[d1:[p1]+1"));
        Assert.Equal("", reference.Formula);
        Assert.False(reference.Closed);
    }

    [Fact]
    public void A_bracket_d_without_digits_is_skipped_and_a_malformed_one_ends_the_scan()
    {
        Assert.Empty(QuestSubstitution.DiamondReferences("[dx] [d]"));
        Assert.Equal([3L], QuestSubstitution.DiamondReferences("[dq [d3] [d4x [d5]").Select(r => r.Slot));
    }
}
