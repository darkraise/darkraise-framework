using System.Linq;
using Darkraise.Games.SpaceRanger.Res.Formats.Scr;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Compile;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Derive;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class ScriptDeriverTests
{
    private static ScriptSourceDocument Derive(ScriptSourceDocument source, uint version = 8)
    {
        var compiled = ScriptCompiler.Compile(source, new ScriptCompileOptions { Version = version });
        var script = ScrReader.Read(compiled.Script);

        return ScriptDeriver
            .Derive(script, new ScriptDeriveOptions { ScriptName = source.ScriptName, Text = compiled.Text })
            .Document;
    }

    private static ScriptObject Only(ScriptSourceDocument document, string type) =>
        Assert.Single(document.Objects.Where(o => o.Type == type));

    [Fact]
    public void RecoversAStarAndItsPlanet()
    {
        var derived = Derive(ScrStructureTests.World());
        var star = Only(derived, "TStar");
        var planet = Only(derived, "TPlanet");

        Assert.Equal("Sol", star.Name);

        // The compiler writes Constellation minus one, so the payload must carry the stored value plus
        // one or every round trip drifts it down.
        Assert.Equal(3, ScriptPayload.Int(star.Payload, "Constellation"));
        Assert.Equal("Earth", planet.Name);
        Assert.Equal(4, ScriptPayload.Int(planet.Payload, "Goverment"));
        Assert.Contains(derived.Links, l => l.Begin == star.Id && l.End == planet.Id);
    }

    [Fact]
    public void RecoversTheGroupToStateLinkFromItsIndex()
    {
        var derived = Derive(ScrStructureTests.Quest());
        var group = Only(derived, "TGroup");
        var state = Only(derived, "TState");

        Assert.Contains(derived.Links, l => l.Begin == group.Id && l.End == state.Id);
    }

    [Fact]
    public void AGroupsDialogIsAnObjectIdNotALink()
    {
        var derived = Derive(ScrStructureTests.Quest());
        var group = Only(derived, "TGroup");
        var dialog = Only(derived, "TDialog");

        // WriteGroups resolves Dialog through ReferencedName, which reads an INTEGER payload. A name
        // string reads as absent and the field goes out empty.
        Assert.Equal(dialog.Id, ScriptPayload.Int(group.Payload, "Dialog", -1));
    }

    [Fact]
    public void EveryObjectCarriesACategoryAndAContiguousId()
    {
        var derived = Derive(ScrStructureTests.Quest());

        Assert.All(derived.Objects, o => Assert.NotEqual(string.Empty, o.Category));
        Assert.Equal(Enumerable.Range(0, derived.Objects.Count), derived.Objects.Select(o => o.Id).OrderBy(i => i));
    }

    [Fact]
    public void IdsAscendWithinEachTypeInRecordOrder()
    {
        var derived = Derive(ScrStructureTests.Quest());

        foreach (var group in derived.Objects.GroupBy(o => o.Type))
            Assert.Equal(group.Select(o => o.Id), group.Select(o => o.Id).OrderBy(i => i));
    }

    [Fact]
    public void OnlyTheDeclaredTVarsBecomeVariables()
    {
        // World() declares one TVar; its star, planet, place and item names also sit in the local
        // table, and turning those into variables would double every object.
        Assert.Equal("counter", Only(Derive(ScrStructureTests.World()), "TVar").Name);
    }

    [Fact]
    public void NoLinkIsInventedBetweenADialogAndItsMessage()
    {
        var derived = Derive(ScrStructureTests.Quest());
        var dialog = Only(derived, "TDialog");
        var message = Only(derived, "TDialogMsg");

        // Such a link would make EmitDialogAnswers inject a DAdd line into a span Task 7 reproduces
        // verbatim, and the file would stop round-tripping.
        Assert.DoesNotContain(
            derived.Links,
            l => (l.Begin == dialog.Id && l.End == message.Id) || (l.Begin == message.Id && l.End == dialog.Id)
        );
    }

    [Fact]
    public void MessageAndAnswerOrdinalsAreDocumentWide()
    {
        var derived = Derive(ScrStructureTests.Quest());

        Assert.Equal(0, ScriptPayload.Int(Only(derived, "TDialogMsg").Payload, "DMsg.Num"));
        Assert.Equal(0, ScriptPayload.Int(Only(derived, "TDialogAnswer").Payload, "AMsg.Num"));
    }

    [Fact]
    public void AnItemHeldByAGroupIsStillLinked()
    {
        // Items are written before groups, so resolving a container while walking items finds an empty
        // group list. The link then never exists and the record is emitted with an empty container
        // name -- silently, because a missing link is not an error the compiler reports.
        var source = ScrStructureTests.Quest();
        int id = source.Objects.Count;
        var item = new ScriptObject
        {
            Id = id,
            Type = "TItem",
            Name = "Loot",
            Category = ScriptCategories.CategoryFor("TItem")!,
        };
        ScriptPayload.SetInt(item.Payload, "Class", 1);
        source.Objects.Add(item);
        source.Links.Add(new ScriptLink { Begin = item.Id, End = source.Objects.First(o => o.Type == "TGroup").Id });

        var derived = Derive(source);
        var derivedItem = Only(derived, "TItem");
        var derivedGroup = Only(derived, "TGroup");

        Assert.Contains(
            derived.Links,
            l =>
                (l.Begin == derivedItem.Id && l.End == derivedGroup.Id) || (l.Begin == derivedGroup.Id && l.End == derivedItem.Id)
        );
    }
}
