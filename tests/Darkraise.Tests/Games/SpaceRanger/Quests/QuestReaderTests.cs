using System.Linq;
using Darkraise.Games.SpaceRanger.Quests.Io;
using Darkraise.Games.SpaceRanger.Quests.Model;
using Darkraise.Games.SpaceRanger.Res;
using Darkraise.Games.SpaceRanger.Res.Formats.Qmm;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger.Quests;

public sealed class QuestReaderTests
{
    [Theory]
    [MemberData(nameof(QuestFixtures.All), MemberType = typeof(QuestFixtures))]
    public void Reads_every_vendored_fixture(string name)
    {
        var doc = QuestReader.Read(QuestFixtures.Load(name));

        Assert.True(QmmHeaders.IsKnown(doc.Header));
        Assert.NotEmpty(doc.Locations);
    }

    [Fact]
    public void Reads_upstream_qmreader_1_header_and_parameters()
    {
        var doc = QuestReader.Read(QuestFixtures.Load("qmreader-1.qmm"));

        Assert.Equal(68, doc.Hardness);
        Assert.Equal("TaskText", doc.TaskText);
        Assert.Equal("SuccessText", doc.SuccessText);
        Assert.Equal("R", doc.Strings.Ranger);
        Assert.Equal("TP", doc.Strings.ToPlanet);
        Assert.Equal("TS", doc.Strings.ToStar);
        Assert.Equal("FP", doc.Strings.FromPlanet);
        Assert.Equal("FS", doc.Strings.FromStar);
        Assert.Equal(34, doc.DefaultJumpCountLimit);

        var p1 = doc.Parameters[0];
        Assert.Equal(("param1", QuestParameterType.Normal, 0, 1), (p1.Name, p1.Type, p1.Min, p1.Max));
        Assert.NotEqual(0, p1.Active);
        Assert.NotEqual(0, p1.ShowWhenZero);
        Assert.Equal(0, p1.IsMoney);

        var p2 = doc.Parameters[1];
        Assert.Equal(("param2success", QuestParameterType.Success, QuestCritType.Min), (p2.Name, p2.Type, p2.CritType));
        Assert.Equal("def_param2_msg", p2.CritText);
        Assert.Equal(("p2img", "p2sound", "p2track"), (p2.Image, p2.Sound, p2.Track));

        var p3 = doc.Parameters[2];
        Assert.Equal(("param3fail", QuestParameterType.Fail, QuestCritType.Max), (p3.Name, p3.Type, p3.CritType));
        Assert.Equal("p3_def_msg", p3.CritText);

        Assert.Equal(QuestParameterType.Death, doc.Parameters[3].Type);
        Assert.Equal(0, doc.Parameters[4].ShowWhenZero);

        var p6 = doc.Parameters[5];
        Assert.Equal(("param6startingval", 40, 60, "[41]"), (p6.Name, p6.Min, p6.Max, p6.Starting));

        var p7 = doc.Parameters[6];
        Assert.Equal(
            new (int, int, string?)[] { (0, 2, "range1 <>"), (3, 5, "range2 <>"), (6, 10, "range3 <>") },
            p7.Ranges.Select(r => (r.From, r.To, r.Text)).ToArray()
        );

        Assert.NotEqual(0, doc.Parameters[7].IsMoney);
    }

    [Fact]
    public void Reads_upstream_qmreader_1_locations_and_jumps()
    {
        var doc = QuestReader.Read(QuestFixtures.Load("qmreader-1.qmm"));

        Assert.NotEqual(0, doc.Locations.Single(l => l.Id == 9).DayPassed);
        Assert.Equal(78, doc.Locations.Single(l => l.Id == 10).MaxVisits);
        Assert.Equal(312, doc.Locations.Single(l => l.Id == 5).MaxVisits);

        var j2 = doc.Jumps.Single(j => j.Id == 2);
        Assert.Equal(
            ("J2text", 2, 1, 0, 4),
            (j2.Text, j2.FromLocationId, j2.ToLocationId, j2.JumpingCountLimit, j2.ShowingOrder)
        );
        Assert.True(string.IsNullOrEmpty(j2.Description));
        Assert.True(string.IsNullOrEmpty(j2.FormulaToPass));
        Assert.Equal(0, j2.DayPassed);
        Assert.Equal(0, j2.AlwaysShow);
        Assert.Equal(1.0, j2.Priority, 6);

        var j3 = doc.Jumps.Single(j => j.Id == 3);
        Assert.Equal(("J3text", "J3desciption", 7, 9), (j3.Text, j3.Description, j3.FromLocationId, j3.ToLocationId));
        Assert.Equal("[p4]*[p2]", j3.FormulaToPass);
        Assert.Equal(("j3_img", "j3_sound", "j3_track"), (j3.Image, j3.Sound, j3.Track));
        Assert.NotEqual(0, j3.DayPassed);
        Assert.Equal((34, 5), (j3.JumpingCountLimit, j3.ShowingOrder));
        Assert.Equal(1.5, j3.Priority, 6);

        var j4 = doc.Jumps.Single(j => j.Id == 4);
        Assert.Equal(("alwaysShow", 78, 9), (j4.Text, j4.JumpingCountLimit, j4.ShowingOrder));
        Assert.NotEqual(0, j4.AlwaysShow);
        Assert.Equal(0.2, j4.Priority, 6);

        var j5 = doc.Jumps.Single(j => j.Id == 5);
        var c9 = j5.Conditions.Single(c => c.ParameterNumber == 9);
        Assert.Equal((77, 222), (c9.MustFrom, c9.MustTo));
        var c10 = j5.Conditions.Single(c => c.ParameterNumber == 10);
        Assert.Equal(new[] { 56, 58, 81 }, c10.MustEqualValues);
        Assert.NotEqual(0, c10.MustEqualValuesEqual);
        var c11 = j5.Conditions.Single(c => c.ParameterNumber == 11);
        Assert.Equal(new[] { 66, 69 }, c11.MustEqualValues);
        Assert.Equal(0, c11.MustEqualValuesEqual);
        var c12 = j5.Conditions.Single(c => c.ParameterNumber == 12);
        Assert.Equal(new[] { 44 }, c12.MustModValues);
        Assert.NotEqual(0, c12.MustModValuesMod);
        var c13 = j5.Conditions.Single(c => c.ParameterNumber == 13);
        Assert.Equal(new[] { 45, 46 }, c13.MustModValues);
        Assert.Equal(0, c13.MustModValuesMod);
    }

    [Fact]
    public void Reads_upstream_qmreader_1_location_texts_and_changes()
    {
        var doc = QuestReader.Read(QuestFixtures.Load("qmreader-1.qmm"));

        var loc2 = doc.Locations.Single(l => l.Id == 2);
        Assert.Equal(("loc2start", QuestLocationType.Start, 0), (loc2.Texts[0].Text, loc2.Type, loc2.MaxVisits));

        var loc1 = doc.Locations.Single(l => l.Id == 1);
        Assert.NotEqual(QuestLocationType.Start, loc1.Type);
        Assert.Equal(3, loc1.Texts.Count);
        for (int i = 0; i < 3; i++)
        {
            string stem = $"loc1text{i + 1}";
            var text = loc1.Texts[i];
            Assert.Equal((stem, stem + "img", stem + "sound", stem + "track"), (text.Text, text.Image, text.Sound, text.Track));
        }
        Assert.Equal(0, loc1.IsTextByFormula);

        var loc3 = doc.Locations.Single(l => l.Id == 3);
        Assert.NotEqual(0, loc3.IsTextByFormula);
        Assert.Equal("[p1]+1", loc3.TextSelectFormula);

        Assert.Equal(QuestLocationType.Empty, doc.Locations.Single(l => l.Id == 5).Type);
        Assert.Equal(QuestLocationType.Success, doc.Locations.Single(l => l.Id == 6).Type);
        Assert.Equal(QuestLocationType.Fail, doc.Locations.Single(l => l.Id == 7).Type);
        Assert.Equal(QuestLocationType.Death, doc.Locations.Single(l => l.Id == 8).Type);

        var loc4 = doc.Locations.Single(l => l.Id == 4).Changes;
        var l4p2 = loc4.Single(c => c.ParameterNumber == 2);
        Assert.Equal(
            (-1, QuestChangeKind.Units, QuestShowingType.Hide, "l4_param2_msg"),
            (l4p2.Change, l4p2.Kind, l4p2.ShowingType, l4p2.CritText)
        );
        Assert.Equal(("l4p2img", "l4p2sound", "l4p2track"), (l4p2.Image, l4p2.Sound, l4p2.Track));
        var l4p3 = loc4.Single(c => c.ParameterNumber == 3);
        Assert.Equal(
            (44, QuestChangeKind.Percentage, QuestShowingType.Show, "l4_p3_msg"),
            (l4p3.Change, l4p3.Kind, l4p3.ShowingType, l4p3.CritText)
        );
        var l4p6 = loc4.Single(c => c.ParameterNumber == 6);
        Assert.Equal((53, QuestChangeKind.Value), (l4p6.Change, l4p6.Kind));
        var l4p7 = loc4.Single(c => c.ParameterNumber == 7);
        Assert.Equal((QuestChangeKind.Formula, "[p3]-[p1]"), (l4p7.Kind, l4p7.Formula));

        var j6 = doc.Jumps.Single(j => j.Id == 6).Changes;
        var j6p9 = j6.Single(c => c.ParameterNumber == 9);
        Assert.Equal((QuestShowingType.Hide, -46, QuestChangeKind.Percentage), (j6p9.ShowingType, j6p9.Change, j6p9.Kind));
        var j6p10 = j6.Single(c => c.ParameterNumber == 10);
        Assert.Equal((QuestShowingType.Show, 48, QuestChangeKind.Value), (j6p10.ShowingType, j6p10.Change, j6p10.Kind));
        var j6p11 = j6.Single(c => c.ParameterNumber == 11);
        Assert.Equal(
            (QuestShowingType.DontTouch, QuestChangeKind.Formula, "[p10]-[p4]+[p2]"),
            (j6p11.ShowingType, j6p11.Kind, j6p11.Formula)
        );
        var j6p12 = j6.Single(c => c.ParameterNumber == 12);
        Assert.Equal((QuestShowingType.DontTouch, 27, QuestChangeKind.Units), (j6p12.ShowingType, j6p12.Change, j6p12.Kind));
        var j6p3 = j6.Single(c => c.ParameterNumber == 3);
        Assert.Equal(
            ("j6_p3_fail_msg", "j6p3img", "j6p3sound", "j6p3track"),
            (j6p3.CritText, j6p3.Image, j6p3.Sound, j6p3.Track)
        );
    }

    [Fact]
    public void Keeps_raw_bytes_and_odd_condition_lists()
    {
        byte[] bytes = QuestBytes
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

        var doc = QuestReader.Read(bytes);

        var p = doc.Parameters[0];
        Assert.Equal(((QuestParameterType)9, (byte)1, (byte)2, (byte)3), (p.Type, p.Unknown1, p.Unknown2, p.Unknown3));
        Assert.Equal((QuestLocationType)7, doc.Locations[0].Type);
        Assert.Equal(new[] { 3, 1 }, doc.Jumps[0].Conditions.Select(c => c.ParameterNumber).ToArray());
        var c = doc.Jumps[0].Conditions[0];
        Assert.Equal((0, 10, (byte)1, (byte)0), (c.MustFrom, c.MustTo, c.MustEqualValuesEqual, c.MustModValuesMod));
        Assert.Equal(new[] { 5 }, c.MustEqualValues);
        Assert.Equal(new[] { 3 }, c.MustModValues);
    }

    [Fact]
    public void Keeps_absent_and_empty_strings_apart()
    {
        byte[] bytes = QuestBytes.V6Preamble().I32(0).I32(0).Str(null).Str("").ToArray();

        var doc = QuestReader.Read(bytes);

        Assert.Equal(QmmHeaders.V6, doc.Header);
        Assert.Null(doc.SuccessText);
        Assert.Equal("", doc.TaskText);
        Assert.Equal(0, doc.MajorVersion);
        Assert.Null(doc.ChangeLogString);
    }

    [Fact]
    public void Keeps_a_lone_surrogate()
    {
        byte[] bytes = QuestBytes.V6Preamble().I32(0).I32(0).Str("a\uD800b").Str("").ToArray();

        Assert.Equal("a\uD800b", QuestReader.Read(bytes).SuccessText);
    }

    [Fact]
    public void Keeps_change_lists_in_file_order_with_default_looking_entries()
    {
        byte[] bytes = QuestBytes
            .V6Preamble()
            .I32(1)
            .I32(0)
            .Str("")
            .Str("")
            .Location(1, QuestLocationType.Start, (3, 0), (1, 5))
            .ToArray();

        var changes = QuestReader.Read(bytes).Locations[0].Changes;

        Assert.Equal(new[] { 3, 1 }, changes.Select(c => c.ParameterNumber).ToArray());
        Assert.Equal(new[] { 0, 5 }, changes.Select(c => c.Change).ToArray());
        Assert.All(changes, c => Assert.Equal(QuestChangeKind.Units, c.Kind));
    }

    [Fact]
    public void Keeps_semantically_wrong_data()
    {
        byte[] bytes = QuestBytes
            .V6Preamble()
            .I32(2)
            .I32(1)
            .Str("")
            .Str("")
            .Location(1, QuestLocationType.Start, (99, 1))
            .Location(1, QuestLocationType.Success)
            .Jump(1, 1, 42)
            .ToArray();

        var doc = QuestReader.Read(bytes);

        Assert.Equal(99, doc.Locations[0].Changes[0].ParameterNumber);
        Assert.Equal(new[] { 1, 1 }, doc.Locations.Select(l => l.Id).ToArray());
        Assert.Equal(42, doc.Jumps[0].ToLocationId);
    }

    [Fact]
    public void Rejects_an_unknown_header()
    {
        var ex = Assert.Throws<ResFormatException>(() => QuestReader.Read(new QuestBytes().U32(0x423A35D3u).ToArray()));
        Assert.Equal(0, ex.Offset);
    }

    [Fact]
    public void Rejects_truncated_data()
    {
        byte[] bytes = QuestBytes.V6Preamble().I32(0).ToArray();

        Assert.Throws<ResFormatException>(() => QuestReader.Read(bytes));
    }

    [Fact]
    public void A_truncated_quest_keeps_the_cause()
    {
        byte[] bytes = QuestBytes.V6Preamble().I32(0).ToArray();
        var ex = Assert.Throws<ResFormatException>(() => QuestReader.Read(bytes));
        Assert.True(
            ex.InnerException is System.ArgumentOutOfRangeException or System.IndexOutOfRangeException,
            ex.InnerException?.GetType().Name ?? "no inner exception"
        );
    }

    [Fact]
    public void Rejects_bytes_after_the_last_jump()
    {
        byte[] bytes = QuestBytes.V6Preamble().I32(0).I32(0).Str("").Str("").U8(7).ToArray();

        var ex = Assert.Throws<ResFormatException>(() => QuestReader.Read(bytes));
        Assert.Equal(bytes.Length - 1, ex.Offset);
    }

    [Fact]
    public void Rejects_a_string_flag_other_than_0_or_1()
    {
        byte[] bytes = QuestBytes.V6Preamble().I32(0).I32(0).RawString(2, "x").Str("").ToArray();

        Assert.Throws<ResFormatException>(() => QuestReader.Read(bytes));
    }

    [Fact]
    public void Reads_each_header_and_location_field_into_its_own_property()
    {
        byte[] bytes = QuestBytes.V6Preamble().I32(1).I32(0).Str("").Str("").Location(7, QuestLocationType.Start).ToArray();

        var doc = QuestReader.Read(bytes);

        Assert.Equal((31, 1, 64, 7, 31), (doc.GivingRace, doc.WhenDone, doc.PlanetRace, doc.PlayerCareer, doc.PlayerRace));
        Assert.Equal(
            (0, 1920, 1080, 10, 8, 0, 50),
            (
                doc.ReputationChange,
                doc.ScreenSizeX,
                doc.ScreenSizeY,
                doc.WidthSize,
                doc.HeightSize,
                doc.DefaultJumpCountLimit,
                doc.Hardness
            )
        );
        Assert.Equal(
            ("TS", "TP", "D", "M", "FP", "FS", "R"),
            (
                doc.Strings.ToStar,
                doc.Strings.ToPlanet,
                doc.Strings.Date,
                doc.Strings.Money,
                doc.Strings.FromPlanet,
                doc.Strings.FromStar,
                doc.Strings.Ranger
            )
        );
        Assert.Equal((7, 10, 20), (doc.Locations[0].Id, doc.Locations[0].X, doc.Locations[0].Y));
    }

    [Fact]
    public void Keeps_a_duplicate_jump_id()
    {
        byte[] bytes = QuestBytes
            .V6Preamble()
            .I32(1)
            .I32(2)
            .Str("")
            .Str("")
            .Location(1, QuestLocationType.Start)
            .Jump(5, 1, 1)
            .Jump(5, 1, 1)
            .ToArray();

        Assert.Equal(new[] { 5, 5 }, QuestReader.Read(bytes).Jumps.Select(j => j.Id).ToArray());
    }

    [Fact]
    public void Rejects_a_count_larger_than_the_remaining_data()
    {
        byte[] bytes = QuestBytes.V6Preamble().I32(int.MaxValue).I32(0).Str("").Str("").ToArray();

        Assert.Throws<ResFormatException>(() => QuestReader.Read(bytes));
    }

    [Fact]
    public void Rejects_a_string_length_larger_than_the_remaining_data()
    {
        byte[] bytes = QuestBytes.V6Preamble().I32(0).I32(0).I32(1).I32(int.MaxValue).ToArray();

        Assert.Throws<ResFormatException>(() => QuestReader.Read(bytes));
    }

    [Fact]
    public void Rejects_a_negative_count()
    {
        byte[] bytes = QuestBytes.V6Preamble().I32(-1).I32(0).Str("").Str("").ToArray();

        Assert.Throws<ResFormatException>(() => QuestReader.Read(bytes));
    }
}
