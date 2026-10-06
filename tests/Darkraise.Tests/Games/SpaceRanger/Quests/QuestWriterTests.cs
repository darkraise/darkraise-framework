using System;
using System.Linq;
using Darkraise.Games.SpaceRanger.Quests.Io;
using Darkraise.Games.SpaceRanger.Quests.Model;
using Darkraise.Games.SpaceRanger.Res.Formats.Qmm;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger.Quests;

public sealed class QuestWriterTests
{
    [Theory]
    [MemberData(nameof(QuestFixtures.All), MemberType = typeof(QuestFixtures))]
    public void Writes_every_vendored_fixture_back_byte_for_byte(string name)
    {
        byte[] original = QuestFixtures.Load(name);

        byte[] written = QuestWriter.Write(QuestReader.Read(original));

        Assert.Equal(original, written);
    }

    [Fact]
    public void A_new_quest_round_trips()
    {
        byte[] first = QuestWriter.Write(QuestDocument.CreateNew());

        var reread = QuestReader.Read(first);

        Assert.Equal(QmmHeaders.V7, reread.Header);
        Assert.Equal(2, reread.Locations.Count);
        Assert.Single(reread.Jumps);
        Assert.Equal(first, QuestWriter.Write(reread));
    }

    [Fact]
    public void Absent_and_empty_strings_write_back_as_read()
    {
        byte[] original = QuestBytes.V6Preamble().I32(0).I32(0).Str(null).Str("").ToArray();
        var doc = QuestReader.Read(original);

        Assert.Equal(original, QuestWriter.Write(doc));

        doc.TaskText = "x";
        Assert.Equal("x", QuestReader.Read(QuestWriter.Write(doc)).TaskText);
        Assert.Null(QuestReader.Read(QuestWriter.Write(doc)).SuccessText);
    }

    [Fact]
    public void Out_of_order_and_default_looking_changes_write_back_as_read()
    {
        byte[] original = QuestBytes
            .V6Preamble()
            .I32(1)
            .I32(0)
            .Str("")
            .Str("")
            .Location(1, QuestLocationType.Start, (3, 0), (1, 5))
            .ToArray();

        Assert.Equal(original, QuestWriter.Write(QuestReader.Read(original)));
    }

    [Fact]
    public void Semantically_wrong_data_writes_back_as_read()
    {
        byte[] original = QuestBytes
            .V6Preamble()
            .I32(2)
            .I32(1)
            .Str("")
            .Str("")
            .Location(1, QuestLocationType.Start, (99, 1))
            .Location(1, QuestLocationType.Success)
            .Jump(1, 1, 42)
            .ToArray();

        Assert.Equal(original, QuestWriter.Write(QuestReader.Read(original)));
    }

    [Fact]
    public void Raw_bytes_and_odd_condition_lists_write_back_as_read()
    {
        byte[] original = QuestBytes
            .V6Header()
            .I32(1)
            .Parameter(type: 9, unknown1: 1, unknown2: 2, unknown3: 3)
            .Substitutions()
            .I32(1)
            .I32(1)
            .Str("")
            .Str("")
            .Location(1, (QuestLocationType)7)
            .Jump(1, 1, 1, 3, 1)
            .ToArray();

        Assert.Equal(original, QuestWriter.Write(QuestReader.Read(original)));
    }

    [Fact]
    public void A_lone_surrogate_writes_back_as_read()
    {
        byte[] original = QuestBytes.V6Preamble().I32(0).I32(0).Str("a\uD800b").Str("").ToArray();

        Assert.Equal(original, QuestWriter.Write(QuestReader.Read(original)));
    }

    [Fact]
    public void Version_6_has_no_version_block()
    {
        var doc = QuestDocument.CreateNew();
        int v7Length = QuestWriter.Write(doc).Length;

        doc.Header = QmmHeaders.V6;
        byte[] v6 = QuestWriter.Write(doc);

        // Major (4) + minor (4) + an absent changelog string (4).
        Assert.Equal(v7Length - 12, v6.Length);
        Assert.Equal(QmmHeaders.V6, QuestReader.Read(v6).Header);
    }

    [Fact]
    public void The_old_tge_header_survives()
    {
        var doc = QuestDocument.CreateNew();
        doc.Header = QmmHeaders.V7OldTge;

        Assert.Equal(QmmHeaders.V7OldTge, QuestReader.Read(QuestWriter.Write(doc)).Header);
    }

    [Fact]
    public void Priority_is_written_bit_for_bit()
    {
        var doc = QuestDocument.CreateNew();
        long bits = 0x7FF8_0000_0000_1234;
        doc.Jumps[0].Priority = BitConverter.Int64BitsToDouble(bits);

        var reread = QuestReader.Read(QuestWriter.Write(doc));

        Assert.Equal(bits, BitConverter.DoubleToInt64Bits(reread.Jumps[0].Priority));
    }

    [Fact]
    public void An_unknown_header_is_refused()
    {
        var doc = QuestDocument.CreateNew();
        doc.Header = 0x423A35D3u;

        Assert.Throws<InvalidOperationException>(() => QuestWriter.Write(doc));
    }

    [Fact]
    public void Edits_survive_a_round_trip()
    {
        var doc = QuestDocument.CreateNew();
        doc.Parameters.Add(
            new QuestParameter
            {
                Name = "Gold",
                Min = 0,
                Max = 100,
                Active = 1,
                Starting = "[10]",
            }
        );
        doc.Locations[0]
            .Changes.Add(
                new QuestParameterChange
                {
                    ParameterNumber = 1,
                    Change = 5,
                    Kind = QuestChangeKind.Units,
                }
            );
        doc.Jumps[0]
            .Conditions.Add(
                new QuestJumpCondition
                {
                    ParameterNumber = 1,
                    MustFrom = 0,
                    MustTo = 50,
                }
            );
        doc.Jumps[0].Conditions[0].MustEqualValues.AddRange([1, 2]);

        var reread = QuestReader.Read(QuestWriter.Write(doc));

        Assert.Equal(("Gold", "[10]"), (reread.Parameters[0].Name, reread.Parameters[0].Starting));
        Assert.Equal(5, reread.Locations[0].Changes[0].Change);
        Assert.Equal(new[] { 1, 2 }, reread.Jumps[0].Conditions[0].MustEqualValues);
    }
}
