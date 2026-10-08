using System.Collections.Generic;
using Darkraise.Games.SpaceRanger.Quests.Player;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger.Quests.Player;

/// <summary>Upstream src/test/08-qmplayer-funcs.ts.</summary>
public class SortJumpsTests
{
    private sealed record J(int Id, int ShowingOrder);

    private static List<J> Sort(J[] input, DeterministicRandom random) =>
        QuestPlayer.SortJumps(input, j => j.ShowingOrder, random);

    [Fact]
    public void Empty_list_returns_empty() => Assert.Empty(Sort([], new DeterministicRandom()));

    [Fact]
    public void Sorting_all_prios_different() =>
        Assert.Equal(
            [new(5, 0), new(2, 2), new(3, 3), new(0, 5), new(1, 6), new(4, 9)],
            Sort([new(0, 5), new(1, 6), new(2, 2), new(3, 3), new(4, 9), new(5, 0)], new DeterministicRandom())
        );

    [Fact]
    public void Sorting_have_duplicated_prios() =>
        Assert.Equal(
            [new(5, 0), new(7, 2), new(2, 2), new(3, 3), new(8, 3), new(9, 3), new(0, 5), new(6, 5), new(1, 6), new(4, 9)],
            Sort(
                [new(0, 5), new(1, 6), new(2, 2), new(3, 3), new(4, 9), new(5, 0), new(6, 5), new(7, 2), new(8, 3), new(9, 3)],
                new DeterministicRandom(1, 0, 0, 1)
            )
        );
}
