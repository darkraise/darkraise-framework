using Darkraise.Games.SpaceRanger.Quests.Formula;

namespace Darkraise.Tests.Games.SpaceRanger.Quests.Player;

/// <summary>Hands out the given values in order, as upstream's createDetermenisticRandom does.</summary>
internal sealed class DeterministicRandom(params int[] values) : IQuestRandom
{
    private int _next;

    public double Next(double count)
    {
        if (_next >= values.Length)
            throw new InvalidOperationException("Lots of randoms");
        int value = values[_next++];
        if (value >= count)
            throw new InvalidOperationException("Why stored random value is greater?");
        return value;
    }
}
