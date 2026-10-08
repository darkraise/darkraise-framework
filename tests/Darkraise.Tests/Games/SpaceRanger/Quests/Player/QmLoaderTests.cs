using System.Linq;
using Darkraise.Games.SpaceRanger.Quests.Model;
using Darkraise.Games.SpaceRanger.Quests.Player;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger.Quests.Player;

public class QmLoaderTests
{
    public static TheoryData<string> Qm() => [.. QuestFixtures.QmNames];

    [Theory]
    [MemberData(nameof(Qm))]
    public void Every_qm_fixture_loads_with_a_start_and_dense_entries(string name)
    {
        var doc = QuestFixtures.LoadQuest(name);
        Assert.True(QuestPlayer.IsOldTge(doc.Header));
        Assert.Contains(doc.Locations, l => l.Type == QuestLocationType.Start);
        Assert.All(doc.Locations, l => Assert.Equal(doc.Parameters.Count, l.Changes.Count));
        Assert.All(doc.Jumps, j => Assert.Equal(doc.Parameters.Count, j.Conditions.Count));
    }

    [Fact]
    public void The_same_quest_reads_alike_from_qm_and_qmm()
    {
        var qm = QuestFixtures.LoadQuest("test4-forqmm.qm");
        var qmm = QuestFixtures.LoadQuest("test4-forqmm.qmm");
        Assert.Equal(qmm.Locations.Select(l => (l.Id, l.Type)), qm.Locations.Select(l => (l.Id, l.Type)));
        Assert.Equal(
            qmm.Jumps.Select(j => (j.Id, j.FromLocationId, j.ToLocationId)),
            qm.Jumps.Select(j => (j.Id, j.FromLocationId, j.ToLocationId))
        );
    }
}
