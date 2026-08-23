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

    /// <summary>
    /// The derivation-faithfulness invariant, self-contained: compile, derive, compile again, and
    /// require the same bytes. Non-circular in the direction that matters — the deriver is being
    /// checked against a compiler pinned independently by 35 shipped binaries.
    /// </summary>
    private static void RoundTrips(ScriptSourceDocument source)
    {
        var first = ScriptCompiler.Compile(source, new ScriptCompileOptions { Version = 8 });
        var script = ScrReader.Read(first.Script);
        var result = ScriptDeriver.Derive(script, new ScriptDeriveOptions { ScriptName = source.ScriptName, Text = first.Text });

        Assert.Empty(result.Diagnostics);

        var second = ScriptCompiler.Compile(result.Document, new ScriptCompileOptions { Version = 8 });
        Assert.Equal(first.Script, second.Script);
        Assert.Equal(first.Text.Select(e => (e.Id, e.Text)), second.Text.Select(e => (e.Id, e.Text)));
    }

    [Fact]
    public void AWorldOnlyScriptRoundTrips() => RoundTrips(ScrStructureTests.World());

    [Fact]
    public void AQuestScriptRoundTrips() => RoundTrips(ScrStructureTests.Quest());

    [Fact]
    public void ASectionOfCodeRoundTrips()
    {
        var document = ScrStructureTests.World();
        ScrStructureTests.CodeRoot(document, "Turn", "GRun();\r\nb=1;");
        RoundTrips(document);
    }

    [Fact]
    public void ALocalisedSectionRoundTrips()
    {
        var document = ScrStructureTests.Quest();
        ScrStructureTests.CodeRoot(document, "Init", "DText(\"a~quot~b\");");
        RoundTrips(document);
    }

    [Fact]
    public void AMessageTextIsRecoveredIntoItsOwnField()
    {
        var source = ScrStructureTests.Quest();
        var first = ScriptCompiler.Compile(source, new ScriptCompileOptions { Version = 8 });
        var derived = ScriptDeriver
            .Derive(ScrReader.Read(first.Script), new ScriptDeriveOptions { ScriptName = source.ScriptName, Text = first.Text })
            .Document;

        Assert.Equal("hello there", ScriptPayload.Text(Only(derived, "TDialogMsg").Payload, "Msg"));
        Assert.Equal("again", ScriptPayload.Text(Only(derived, "TDialogAnswer").Payload, "Msg"));
        Assert.Equal("restart", Only(derived, "TDialogAnswer").Name);
    }

    [Fact]
    public void AnEarlierRowStealingAReferencedTextIsDiagnosed()
    {
        var source = ScrStructureTests.World();
        ScrStructureTests.CodeRoot(source, "Turn", "DText(\"same\");");
        var first = ScriptCompiler.Compile(source, new ScriptCompileOptions { Version = 8 });

        // A stale row left behind by an edit, sorted AHEAD of the referenced one. IdFor returns the
        // first content match, so a recompile reissues the stale id in the live one's place.
        var text = first.Text.Select(e => new ScriptTextEntry { Id = e.Id, Text = e.Text }).ToList();
        text.Insert(0, new ScriptTextEntry { Id = 0, Text = text[0].Text });

        var stolen = ScriptDeriver.Derive(
            ScrReader.Read(first.Script),
            new ScriptDeriveOptions { ScriptName = source.ScriptName, Text = text }
        );
        Assert.NotEmpty(stolen.Diagnostics);

        // A duplicate sorted AFTER the referenced row cannot steal anything, and the 45 corpus tables
        // that carry duplicates are all of that shape. It must stay silent.
        var harmless = first.Text.Select(e => new ScriptTextEntry { Id = e.Id, Text = e.Text }).ToList();
        harmless.Add(new ScriptTextEntry { Id = 900, Text = harmless[0].Text });

        Assert.Empty(
            ScriptDeriver
                .Derive(ScrReader.Read(first.Script), new ScriptDeriveOptions { ScriptName = source.ScriptName, Text = harmless })
                .Diagnostics
        );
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

    /// <summary>The whole point, end to end: derive a compiled script without inlining, compile the result,
    /// and require the bytes it came from — with no table supplied at all, which is the situation of the 19
    /// scripts whose table cannot be resolved.</summary>
    [Fact]
    public void APreserveModeRoundTripNeedsNoTable()
    {
        var source = ScrStructureTests.Quest();
        var first = ScriptCompiler.Compile(source, new ScriptCompileOptions { Version = 8 });

        var derived = ScriptDeriver.Derive(
            ScrReader.Read(first.Script),
            new ScriptDeriveOptions { ScriptName = source.ScriptName, PreserveTextReferences = true }
        );

        Assert.Empty(derived.Diagnostics);
        Assert.True(derived.Document.PreserveTextReferences);
        Assert.Equal(first.Script, ScriptCompiler.Compile(derived.Document, new ScriptCompileOptions { Version = 8 }).Script);
    }

    /// <summary>An author's own Format wrapper around a reference is the second head the 28 preserve-mode
    /// scripts carry, and Mod_GTLFacilitate is the fixture that ships it. It has to survive the round trip
    /// whole, wrapper and all, rather than being read as text.</summary>
    [Fact]
    public void APreserveModeRoundTripKeepsAFormatWrappedReference()
    {
        var source = ScrStructureTests.Quest();
        var message = source.Objects.First(o => o.Type == "TDialogMsg");
        ScriptPayload.SetText(message.Payload, "Msg", "");
        ScriptPayload.SetText(message.Payload, "Msg.Code", "Format(CT(\"Script.q.9\"),\"<0>\",count)");
        source.PreserveTextReferences = true;

        var first = ScriptCompiler.Compile(source, new ScriptCompileOptions { Version = 8 });

        var derived = ScriptDeriver.Derive(
            ScrReader.Read(first.Script),
            new ScriptDeriveOptions { ScriptName = source.ScriptName, PreserveTextReferences = true }
        );

        Assert.Empty(derived.Diagnostics);
        Assert.Equal(
            "Format(CT(\"Script.q.9\"),\"<0>\",count)",
            ScriptPayload.JoinedText(derived.Document.Objects.First(o => o.Type == "TDialogMsg").Payload, "Msg.Code")
        );
        Assert.Equal(first.Script, ScriptCompiler.Compile(derived.Document, new ScriptCompileOptions { Version = 8 }).Script);
    }
}
