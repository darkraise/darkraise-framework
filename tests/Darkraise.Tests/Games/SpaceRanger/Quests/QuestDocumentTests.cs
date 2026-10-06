using Darkraise.Games.SpaceRanger.Quests.Model;
using Darkraise.Games.SpaceRanger.Res.Formats.Qmm;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger.Quests;

public sealed class QuestDocumentTests
{
    [Fact]
    public void Header_words_are_the_three_qmm_versions()
    {
        Assert.True(QmmHeaders.IsKnown(QmmHeaders.V6));
        Assert.True(QmmHeaders.IsKnown(QmmHeaders.V7));
        Assert.True(QmmHeaders.IsKnown(QmmHeaders.V7OldTge));
        Assert.False(QmmHeaders.IsKnown(0x423A35D3u));
        Assert.False(QmmHeaders.HasVersionBlock(QmmHeaders.V6));
        Assert.True(QmmHeaders.HasVersionBlock(QmmHeaders.V7));
        Assert.True(QmmHeaders.HasVersionBlock(QmmHeaders.V7OldTge));
    }

    [Fact]
    public void CreateNew_copies_tge_defaults()
    {
        var doc = QuestDocument.CreateNew();

        Assert.Equal(QmmHeaders.V7, doc.Header);
        Assert.Equal(1, doc.MajorVersion);
        Assert.Equal(0, doc.MinorVersion);
        Assert.Null(doc.ChangeLogString);
        Assert.Equal(31, doc.GivingRace);
        Assert.Equal(1, doc.WhenDone);
        Assert.Equal(64, doc.PlanetRace);
        Assert.Equal(7, doc.PlayerCareer);
        Assert.Equal(31, doc.PlayerRace);
        Assert.Equal(0, doc.ReputationChange);
        Assert.Equal(1920, doc.ScreenSizeX);
        Assert.Equal(1080, doc.ScreenSizeY);
        Assert.Equal(10, doc.WidthSize);
        Assert.Equal(8, doc.HeightSize);
        Assert.Equal(0, doc.DefaultJumpCountLimit);
        Assert.Equal(50, doc.Hardness);
        Assert.Empty(doc.Parameters);
        Assert.Equal("<ToStar>", doc.Strings.ToStar);
        Assert.Equal("<ToPlanet>", doc.Strings.ToPlanet);
        Assert.Equal("<Date>", doc.Strings.Date);
        Assert.Equal("<Money>", doc.Strings.Money);
        Assert.Equal("<FromPlanet>", doc.Strings.FromPlanet);
        Assert.Equal("<FromStar>", doc.Strings.FromStar);
        Assert.Equal("<Ranger>", doc.Strings.Ranger);
        Assert.Equal("", doc.SuccessText);
        Assert.Equal("", doc.TaskText);
    }

    [Fact]
    public void CreateNew_has_a_start_a_success_and_one_jump()
    {
        var doc = QuestDocument.CreateNew();

        Assert.Equal(2, doc.Locations.Count);
        var start = doc.Locations[0];
        var success = doc.Locations[1];
        Assert.Equal((1, QuestLocationType.Start, 480, 540), (start.Id, start.Type, start.X, start.Y));
        Assert.Equal((2, QuestLocationType.Success, 1440, 540), (success.Id, success.Type, success.X, success.Y));
        foreach (var location in doc.Locations)
        {
            var text = Assert.Single(location.Texts);
            Assert.Equal("", text.Text);
            Assert.Null(text.Image);
            Assert.Empty(location.Changes);
            Assert.Equal("", location.TextSelectFormula);
        }

        var jump = Assert.Single(doc.Jumps);
        Assert.Equal((1, 1, 2), (jump.Id, jump.FromLocationId, jump.ToLocationId));
        Assert.Equal(1.0, jump.Priority);
        Assert.Equal(5, jump.ShowingOrder);
        Assert.Equal("", jump.Text);
        Assert.Equal("", jump.Description);
        Assert.Equal("", jump.FormulaToPass);
        Assert.Empty(jump.Conditions);
        Assert.Empty(jump.Changes);
    }
}
