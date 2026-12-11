using System;
using System.Collections.Generic;
using System.Linq;
using Darkraise.Games.SpaceRanger.Quests.Io;
using Darkraise.Games.SpaceRanger.Quests.Model;
using Darkraise.Games.SpaceRanger.Quests.Player;
using Darkraise.Games.SpaceRanger.Res.Formats.Qmm;
using Darkraise.Tests.Games.SpaceRanger.Quests.Player;

namespace Darkraise.Tests.Games.SpaceRanger.Quests;

public class QmConversionTests
{
    public static TheoryData<string> Qm() => [.. QuestFixtures.QmNames];

    [Theory]
    [MemberData(nameof(Qm))]
    public void Every_qm_fixture_converts_to_a_qmm_that_reads_back(string name)
    {
        var qm = QuestFixtures.LoadQuest(name);
        byte[] bytes = QuestWriter.Write(QmConversion.ToQmm(qm));
        var back = QuestReader.Read(bytes);
        Assert.Equal(QmmHeaders.V7OldTge, back.Header);
        Assert.Equal((1, 0, (string?)null), (back.MajorVersion, back.MinorVersion, back.ChangeLogString));
        Assert.Equal(qm.Locations.Select(l => (l.Id, l.Type, l.X, l.Y)), back.Locations.Select(l => (l.Id, l.Type, l.X, l.Y)));
        Assert.Equal(
            qm.Jumps.Select(j => (j.Id, j.FromLocationId, j.ToLocationId, j.Text)),
            back.Jumps.Select(j => (j.Id, j.FromLocationId, j.ToLocationId, j.Text))
        );
        Assert.Equal(bytes, QuestWriter.Write(back));
    }

    [Theory]
    [MemberData(nameof(Qm))]
    public void A_converted_quest_plays_as_the_qm_does(string name)
    {
        var qm = QuestFixtures.LoadQuest(name);
        var qmm = QuestReader.Read(QuestWriter.Write(QmConversion.ToQmm(qm)));
        var played = Play(qm);
        Assert.Contains(played, line => line.StartsWith("end ", StringComparison.Ordinal));
        Assert.Equal(played, Play(qmm));
    }

    [Fact]
    public void Converting_leaves_the_qm_document_alone_and_normalises_the_copy()
    {
        static QuestDocument Load()
        {
            var doc = QuestFixtures.LoadQuest("test4-forqmm.qm");
            doc.MajorVersion = 7;
            doc.MinorVersion = 3;
            doc.ChangeLogString = "log";
            doc.Parameters[0].Unknown1 = 5;
            doc.Parameters[0].Unknown2 = 6;
            doc.Parameters[0].Unknown3 = 7;
            return doc;
        }
        static byte[] Written(QuestDocument doc)
        {
            uint header = doc.Header;
            doc.Header = QmmHeaders.V7;
            try
            {
                return QuestWriter.Write(doc);
            }
            finally
            {
                doc.Header = header;
            }
        }
        var qm = Load();
        var copy = QmConversion.ToQmm(qm);
        Assert.Equal(Load().Header, qm.Header);
        Assert.Equal(Written(Load()), Written(qm));
        Assert.Equal(
            (QmmHeaders.V7OldTge, 1, 0, (string?)null),
            (copy.Header, copy.MajorVersion, copy.MinorVersion, copy.ChangeLogString)
        );
        Assert.All(copy.Parameters, p => Assert.Equal(((byte)0, (byte)0, (byte)0), (p.Unknown1, p.Unknown2, p.Unknown3)));
    }

    [Fact]
    public void ToQmm_drops_the_inert_slots_and_keeps_the_rest_in_slot_order()
    {
        var changeVariants = new Action<QuestParameterChange>[]
        {
            c => c.Change = 1,
            c => c.Kind = QuestChangeKind.Percentage,
            c => c.Kind = QuestChangeKind.Value,
            c => c.Formula = "[p1]",
            c => c.CritText = "x",
            c => c.ShowingType = QuestShowingType.Show,
        };
        foreach (var vary in changeVariants)
        {
            var copy = QmConversion.ToQmm(Dense(vary, null));
            Assert.Equal(new[] { 1, 3 }, copy.Locations[0].Changes.Select(c => c.ParameterNumber));
            Assert.Equal(new[] { 1, 3 }, copy.Jumps[0].Changes.Select(c => c.ParameterNumber));
            Assert.Empty(copy.Jumps[0].Conditions);
        }
        var conditionVariants = new Action<QuestJumpCondition>[]
        {
            c => c.MustFrom = 1,
            c => c.MustTo = 9,
            c => c.MustEqualValues.Add(3),
            c => c.MustModValues.Add(2),
        };
        foreach (var vary in conditionVariants)
        {
            var copy = QmConversion.ToQmm(Dense(null, vary));
            Assert.Empty(copy.Locations[0].Changes);
            Assert.Empty(copy.Jumps[0].Changes);
            Assert.Equal(new[] { 1, 3 }, copy.Jumps[0].Conditions.Select(c => c.ParameterNumber));
        }
    }

    [Fact]
    public void An_inert_change_is_dropped_and_one_differing_in_a_single_field_is_kept()
    {
        static QuestParameterChange Inert() => new() { ParameterNumber = 1, Kind = QuestChangeKind.Units };
        Assert.True(QmConversion.IsInert(Inert()));
        var variants = new Action<QuestParameterChange>[]
        {
            c => c.Change = 1,
            c => c.Kind = QuestChangeKind.Percentage,
            c => c.Kind = QuestChangeKind.Value,
            c => c.Formula = "[p1]",
            c => c.CritText = "x",
            c => c.ShowingType = QuestShowingType.Show,
            c => c.Image = "a.png",
            c => c.Sound = "a.wav",
            c => c.Track = "a.ogg",
        };
        foreach (var vary in variants)
        {
            var change = Inert();
            vary(change);
            Assert.False(QmConversion.IsInert(change));
        }
    }

    [Fact]
    public void A_full_range_condition_is_dropped_and_one_that_restricts_is_kept()
    {
        var parameters = new List<QuestParameter>
        {
            new() { Min = 0, Max = 10 },
        };
        static QuestJumpCondition Full() =>
            new()
            {
                ParameterNumber = 1,
                MustFrom = 0,
                MustTo = 10,
            };
        Assert.True(QmConversion.IsUnrestricted(Full(), parameters));
        var variants = new Action<QuestJumpCondition>[]
        {
            c => c.MustFrom = 1,
            c => c.MustTo = 9,
            c => c.MustEqualValues.Add(3),
            c => c.MustModValues.Add(2),
            c => c.ParameterNumber = 2,
        };
        foreach (var vary in variants)
        {
            var condition = Full();
            vary(condition);
            Assert.False(QmConversion.IsUnrestricted(condition, parameters));
        }
    }

    /// <summary>A dense three-slot quest, one location and one jump, every entry inert except slots 1 and 3, which
    /// <paramref name="change"/> and <paramref name="condition"/> vary.</summary>
    private static QuestDocument Dense(Action<QuestParameterChange>? change, Action<QuestJumpCondition>? condition)
    {
        var doc = new QuestDocument { Header = QmReader.HeaderV4 };
        var location = new QuestLocation { Id = 1, Type = QuestLocationType.Start };
        var jump = new QuestJump
        {
            Id = 1,
            FromLocationId = 1,
            ToLocationId = 1,
        };
        for (int slot = 1; slot <= 3; slot++)
        {
            doc.Parameters.Add(new QuestParameter { Min = 0, Max = 10 });
            var locationChange = new QuestParameterChange { ParameterNumber = slot, Kind = QuestChangeKind.Units };
            var jumpChange = new QuestParameterChange { ParameterNumber = slot, Kind = QuestChangeKind.Units };
            var jumpCondition = new QuestJumpCondition
            {
                ParameterNumber = slot,
                MustFrom = 0,
                MustTo = 10,
            };
            if (slot != 2)
            {
                change?.Invoke(locationChange);
                change?.Invoke(jumpChange);
                condition?.Invoke(jumpCondition);
            }
            location.Changes.Add(locationChange);
            jump.Changes.Add(jumpChange);
            jump.Conditions.Add(jumpCondition);
        }
        doc.Locations.Add(location);
        doc.Jumps.Add(jump);
        return doc;
    }

    /// <summary>A seeded run that takes the active choices in turn, recording each state's digest and what it shows, and
    /// last the digest of the state it ended in (after the sixtieth jump, too). A QuestPlayException ends the run as a
    /// record of its own, so a quest that fails fails the same way on both sides; one that fails in Init has no
    /// <c>end</c> record, which the test refuses.</summary>
    private static List<string> Play(QuestDocument doc)
    {
        var trace = new List<string>();
        QuestGameState state;
        try
        {
            state = QuestPlayer.Init(doc, "file-host");
        }
        catch (QuestPlayException ex)
        {
            trace.Add("throw " + ex.Message);
            return trace;
        }
        for (int step = 0; step < 60; step++)
        {
            QuestView view;
            try
            {
                view = QuestPlayer.View(doc, state, UpstreamPlayer.Rus);
            }
            catch (QuestPlayException ex)
            {
                trace.Add("throw " + ex.Message);
                break;
            }
            trace.Add(
                state.Digest()
                    + "|"
                    + view.Text
                    + "|"
                    + string.Join(";", view.Choices.Select(c => $"{c.JumpId}:{c.Active}:{c.Text}"))
            );
            var active = view.Choices.Where(c => c.Active).ToList();
            if (view.Outcome != QuestOutcome.Running || active.Count == 0)
                break;
            try
            {
                state = QuestPlayer.Jump(doc, state, active[step % active.Count].JumpId);
            }
            catch (QuestPlayException ex)
            {
                trace.Add("throw " + ex.Message);
                break;
            }
        }
        trace.Add("end " + state.Digest());
        return trace;
    }
}
