using System;
using System.Linq;
using Darkraise.Games.SpaceRanger.Quests.Io;
using Darkraise.Games.SpaceRanger.Quests.Model;
using Darkraise.Games.SpaceRanger.Quests.Player;
using Darkraise.Games.SpaceRanger.Res;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger.Quests;

public class QmReaderTests
{
    public static TheoryData<string> Qm() => [.. QuestFixtures.QmNames];

    [Theory]
    [MemberData(nameof(Qm))]
    public void Every_qm_fixture_loads_with_a_start_and_dense_entries(string name)
    {
        var doc = QuestFixtures.LoadQuest(name);
        Assert.True(QmReader.IsQmHeader(doc.Header));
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

    [Fact]
    public void An_absent_string_reads_as_null_and_a_present_empty_one_as_empty()
    {
        Assert.Null(new QmReader.Reader([0, 0, 0, 0]).String());
        Assert.Equal("", new QmReader.Reader([1, 0, 0, 0, 0, 0, 0, 0]).String());
        Assert.Equal("ab", new QmReader.Reader([1, 0, 0, 0, 2, 0, 0, 0, (byte)'a', 0, (byte)'b', 0]).String());
    }

    [Theory]
    [InlineData(false, false, true, true, false, QuestLocationType.Death)]
    [InlineData(true, false, false, false, false, QuestLocationType.Start)]
    [InlineData(false, true, false, false, false, QuestLocationType.Success)]
    [InlineData(false, false, true, false, false, QuestLocationType.Fail)]
    [InlineData(false, false, false, true, false, QuestLocationType.Death)]
    [InlineData(false, false, false, false, true, QuestLocationType.Empty)]
    [InlineData(false, false, false, false, false, QuestLocationType.Ordinary)]
    public void A_location_type_comes_from_its_one_flag(
        bool start,
        bool success,
        bool fail,
        bool death,
        bool empty,
        QuestLocationType expected
    ) => Assert.Equal(expected, QmReader.LocationType(1, 0, start, success, fail, death, empty));

    [Fact]
    public void Two_type_flags_are_refused_naming_the_location()
    {
        var ex = Assert.Throws<ResFormatException>(() => QmReader.LocationType(7, 100, true, true, false, false, false));
        Assert.Contains("Location 7", ex.Message, StringComparison.Ordinal);
        Assert.Equal("qm", ex.FormatName);
    }

    [Fact]
    public void A_qmm_header_is_refused()
    {
        var ex = Assert.Throws<ResFormatException>(() => QmReader.Read(new byte[] { 0xD7, 0x35, 0x3A, 0x42, 0, 0, 0, 0 }));
        Assert.Contains("0x423A35D7", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_truncated_quest_is_refused()
    {
        byte[] data = QuestFixtures.Load("test4-forqmm.qm");
        Assert.Throws<ResFormatException>(() => QmReader.Read(data.AsSpan(0, 100)));
    }

    [Fact]
    public void A_truncated_quest_keeps_the_cause()
    {
        byte[] data = QuestFixtures.Load("test4-forqmm.qm");
        var ex = Assert.Throws<ResFormatException>(() => QmReader.Read(data.AsSpan(0, 100)));
        Assert.True(
            ex.InnerException is ArgumentOutOfRangeException or IndexOutOfRangeException,
            ex.InnerException?.GetType().Name ?? "no inner exception"
        );
    }

    [Fact]
    public void Bytes_after_the_last_jump_are_refused()
    {
        byte[] data = QuestFixtures.Load("test4-forqmm.qm");
        Assert.Throws<ResFormatException>(() => QmReader.Read([.. data, 0]));
    }
}
