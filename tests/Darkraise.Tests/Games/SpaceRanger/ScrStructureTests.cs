using System.Linq;
using Darkraise.Games.SpaceRanger.Res.Formats.Scr;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Compile;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class ScrStructureTests
{
    /// <summary>
    /// The document builders every later task's tests reuse. They live here, internal from the start,
    /// so the derivation suites consume them without editing this file.
    /// </summary>
    internal static ScriptObject CodeRoot(ScriptSourceDocument document, string section, string code)
    {
        var node = new ScriptObject
        {
            Id = document.Objects.Count,
            Type = "Top",
            Name = "",
            Category = ScriptCategories.CategoryFor("Top")!,
            PosY = document.Objects.Count * 40,
        };
        ScriptPayload.SetText(node.Payload, "Code.Type", section);
        ScriptPayload.SetLines(node.Payload, "Code", code.Split("\r\n"));
        document.Objects.Add(node);
        return node;
    }

    /// <summary>
    /// A document with one of every world record, compiled by the real compiler and read back.
    /// Reading a binary this suite wrote is not circular here: the compiler is pinned independently by
    /// the differential oracle against 35 shipped binaries, so what this asserts is that the new
    /// reader inverts a writer already known to be right.
    /// </summary>
    internal static ScriptSourceDocument World()
    {
        var document = new ScriptSourceDocument { ScriptName = "t" };
        int id = 0;

        var star = Add(document, ref id, "TStar", "Sol");
        ScriptPayload.SetInt(star.Payload, "Constellation", 3); // stored as 2: the compiler writes this minus one
        ScriptPayload.SetBool(star.Payload, "NoKling", true);

        var planet = Add(document, ref id, "TPlanet", "Earth");
        ScriptPayload.SetInt(planet.Payload, "Race", 1);
        ScriptPayload.SetInt(planet.Payload, "Owner", 2);
        ScriptPayload.SetInt(planet.Payload, "Economy", 3);
        ScriptPayload.SetInt(planet.Payload, "Goverment", 4); // the corpus spelling; the correct one does not exist
        ScriptPayload.SetInt(planet.Payload, "RangeMin", 10);
        ScriptPayload.SetInt(planet.Payload, "RangeMax", 20);
        Link(document, star, planet);

        var ship = Add(document, ref id, "TStarShip", "Escort");
        ScriptPayload.SetInt(ship.Payload, "Count", 7);
        ScriptPayload.SetInt(ship.Payload, "Ship.Type", 2); // not "Type"
        ScriptPayload.SetSingle(ship.Payload, "StrengthMin", 1.5f);
        ScriptPayload.SetSingle(ship.Payload, "StrengthMax", 2.5f);
        ScriptPayload.SetText(ship.Payload, "Ruins", "wreck");
        Link(document, star, ship);

        var place = Add(document, ref id, "TPlace", "Drop");
        ScriptPayload.SetInt(place.Payload, "Place.Type", 0); // FREE: carries angle, distance and radius
        ScriptPayload.SetSingle(place.Payload, "Angle", 0.25f);
        ScriptPayload.SetSingle(place.Payload, "Dist", 0.75f); // the key is "Dist", not "Distance"
        ScriptPayload.SetInt(place.Payload, "Radius", 50);
        Link(document, place, star);

        var item = Add(document, ref id, "TItem", "Cargo");
        ScriptPayload.SetInt(item.Payload, "Class", 1);
        ScriptPayload.SetInt(item.Payload, "Item.Type", 2);
        ScriptPayload.SetInt(item.Payload, "Size", 3);
        ScriptPayload.SetInt(item.Payload, "Level", 4);
        ScriptPayload.SetInt(item.Payload, "Radius", 5);
        ScriptPayload.SetInt(item.Payload, "Owner", 6);
        ScriptPayload.SetText(item.Payload, "Useless", "no");
        Link(document, item, place);

        var local = Add(document, ref id, "TVar", "counter");
        ScriptPayload.SetText(local.Payload, "Var.Type", "Int"); // the corpus spelling; not "Integer"
        ScriptPayload.SetText(local.Payload, "Init", "42");

        return document;
    }

    private static ScriptObject Add(ScriptSourceDocument document, ref int id, string type, string name)
    {
        var node = new ScriptObject
        {
            Id = id++,
            Type = type,
            Name = name,
            Category = ScriptCategories.CategoryFor(type) ?? "",
        };
        document.Objects.Add(node);
        return node;
    }

    private static void Link(ScriptSourceDocument document, ScriptObject begin, ScriptObject end) =>
        document.Links.Add(new ScriptLink { Begin = begin.Id, End = end.Id });

    private static ScrStructure ReadBack(ScriptSourceDocument document, uint version = 8)
    {
        var compiled = ScriptCompiler.Compile(document, new ScriptCompileOptions { Version = version });
        var script = ScrReader.Read(compiled.Script);
        return ScrTailScanner.Read(script.Tail, script.Version);
    }

    [Fact]
    public void ScanStillReturnsExactlyWhatReadLocates()
    {
        var compiled = ScriptCompiler.Compile(World(), new ScriptCompileOptions { Version = 8 });
        var script = ScrReader.Read(compiled.Script);

        Assert.Equal(
            ScrTailScanner.Scan(script.Tail, script.Version).Select(s => (s.Kind, s.Name, s.Start, s.Length)),
            ScrTailScanner.Read(script.Tail, script.Version).Spans.Select(s => (s.Kind, s.Name, s.Start, s.Length))
        );
    }

    [Fact]
    public void ReadsAStarWithItsPlanetAndShip()
    {
        var star = Assert.Single(ReadBack(World()).Stars);

        Assert.Equal("Sol", star.Name);
        Assert.Equal(2, star.Constellation); // the payload's 3 minus the compiler's bias
        Assert.True(star.NoKling);

        var planet = Assert.Single(star.Planets);
        Assert.Equal("Earth", planet.Name);
        Assert.Equal(4u, planet.Government);
        Assert.Equal(20, planet.RangeMax);

        var ship = Assert.Single(star.Ships);
        Assert.Equal(7, ship.Count);
        Assert.Equal(2u, ship.Type);
        Assert.Equal(1.5f, ship.StrengthMin);
        Assert.Equal("wreck", ship.Ruins);
    }

    [Fact]
    public void ReadsAPlaceWithItsSinglePrecisionFields()
    {
        var place = Assert.Single(ReadBack(World()).Places);

        Assert.Equal("Drop", place.Name);
        Assert.Equal("Sol", place.Star);
        Assert.Equal(0u, place.Type);
        Assert.Equal(0.25f, place.Angle);
        Assert.Equal(0.75f, place.Distance);
        Assert.Equal(50, place.Radius);
    }

    [Fact]
    public void ReadsAnItemAndItsContainer()
    {
        var item = Assert.Single(ReadBack(World()).Items);

        Assert.Equal("Cargo", item.Name);
        Assert.Equal("Drop", item.Container);
        Assert.Equal(1, item.Kind);
        Assert.Equal(6, item.Owner);
        Assert.Equal("no", item.Useless);
    }

    [Fact]
    public void ReadsLocalVariablesWithTheirTypeAndInit()
    {
        // Only the TVar is a declared local here; the compiler appends the star, planet, place and
        // item names to the same table, so the TVars are the leading run.
        var local = ReadBack(World()).LocalVars[0];

        Assert.Equal("counter", local.Name);
        Assert.Equal(ScrVarType.Integer, local.Type);
        Assert.Equal("42", local.Init);
    }

    [Fact]
    public void ReadsVersionSevenTheSameWayAsEight()
    {
        var seven = ReadBack(World(), 7);
        var eight = ReadBack(World(), 8);

        // 7 and 8 share one tail layout; only 6 carries the extra legacy fields.
        Assert.Equal(eight.Stars.Single().Planets.Single().Name, seven.Stars.Single().Planets.Single().Name);
        Assert.Equal(eight.Places.Single().Radius, seven.Places.Single().Radius);
    }

    [Fact]
    public void AnEmptyDocumentReadsAsEmptyRatherThanThrowing()
    {
        var structure = ReadBack(new ScriptSourceDocument { ScriptName = "t" });

        Assert.Empty(structure.Stars);
        Assert.Empty(structure.Places);
        Assert.Empty(structure.Items);
        Assert.Equal(3, structure.Spans.Count); // InitCode, TurnCode, DialogBeginCode always exist
    }
}
