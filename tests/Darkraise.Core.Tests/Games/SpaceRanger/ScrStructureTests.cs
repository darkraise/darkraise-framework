using System;
using System.Linq;
using Darkraise.Games.SpaceRanger.Res.Formats.Scr;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Compile;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Derive;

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

    /// <summary>One of every quest record, wired the way the compiler reads them: a group reaches its
    /// planet and its state through LINKS, but its dialog through a payload id.</summary>
    internal static ScriptSourceDocument Quest()
    {
        var document = new ScriptSourceDocument { ScriptName = "t" };
        int id = 0;

        var star = Add(document, ref id, "TStar", "Sol");
        var planet = Add(document, ref id, "TPlanet", "Earth");
        Link(document, star, planet);

        var dialog = Add(document, ref id, "TDialog", "Greet");

        var message = Add(document, ref id, "TDialogMsg", "");
        ScriptPayload.SetText(message.Payload, "Msg", "hello there");
        ScriptPayload.SetInt(message.Payload, "DMsg.Num", 0);
        Link(document, dialog, message);

        var answer = Add(document, ref id, "TDialogAnswer", "restart");
        ScriptPayload.SetText(answer.Payload, "Msg", "again");
        ScriptPayload.SetInt(answer.Payload, "AMsg.Num", 0);
        Link(document, message, answer);

        var state = Add(document, ref id, "TState", "Patrol");
        ScriptPayload.SetInt(state.Payload, "Move", 0); // NONE: carries no object
        ScriptPayload.SetBool(state.Payload, "TakeAllItem", true);
        ScriptPayload.SetText(state.Payload, "OnTalk", "Greet"); // a dialog name, not a hook
        ScriptPayload.SetText(state.Payload, "OnActCode", "");
        ScriptPayload.SetText(state.Payload, "EUnique", "");
        ScriptPayload.SetText(state.Payload, "EMsg", "");

        var group = Add(document, ref id, "TGroup", "Raiders");
        ScriptPayload.SetInt(group.Payload, "Owner", 2);
        ScriptPayload.SetInt(group.Payload, "Group.Type", 3);
        ScriptPayload.SetInt(group.Payload, "CntShipMin", 1);
        ScriptPayload.SetInt(group.Payload, "CntShipMax", 4);
        ScriptPayload.SetInt(group.Payload, "DistSearch", 900);
        ScriptPayload.SetBool(group.Payload, "AddPlayer", true);
        ScriptPayload.SetSingle(group.Payload, "StrengthMin", 0.5f);
        ScriptPayload.SetSingle(group.Payload, "StrengthMax", 1.5f);
        ScriptPayload.SetText(group.Payload, "Ruins", "hulk");
        Link(document, group, planet);
        Link(document, group, state);

        // Dialog is an object id, NOT a link: WriteGroups resolves it through ReferencedName.
        ScriptPayload.SetInt(group.Payload, "Dialog", dialog.Id);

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
    public void ReadsAGroupWithItsNameKeyedAndIndexKeyedReferences()
    {
        var group = Assert.Single(ReadBack(Quest()).Groups);

        Assert.Equal("Raiders", group.Name);
        Assert.Equal("Earth", group.Planet); // name-keyed
        Assert.Equal(0, group.State); // index-keyed: the only state in the document
        Assert.Equal("Greet", group.Dialog);
        Assert.Equal(4, group.CountMax);
        Assert.Equal(900, group.SearchDistance);
        Assert.True(group.AddPlayer);
        Assert.Equal(1.5f, group.StrengthMax);
        Assert.Equal("hulk", group.Ruins);
    }

    [Fact]
    public void ReadsAStateHeaderAndItsDialogHook()
    {
        var state = Assert.Single(ReadBack(Quest()).States);

        Assert.Equal("Patrol", state.Name);
        Assert.Equal(0u, state.Move);
        Assert.Equal(string.Empty, state.MoveObject); // mt_NONE carries no object
        Assert.True(state.TakeAll);
        Assert.Equal("Greet", state.OutMessage);
        Assert.Equal("StateCode", state.Code.Kind);
    }

    [Fact]
    public void ReadsTheAnswerLineSeparatelyFromTheAnswerCode()
    {
        var answer = Assert.Single(ReadBack(Quest()).Answers);

        Assert.Equal("restart", answer.Command);
        // The message half is extracted like any other double-quoted literal, so the stored line reads
        // DAnswer('restart~'+CT("Script.t.N")) rather than carrying the text itself.
        Assert.Contains("DAnswer('restart~'+", answer.Line, StringComparison.Ordinal);
        Assert.Contains("CT(\"Script.t.", answer.Line, StringComparison.Ordinal);
        Assert.Equal("DialogAnswerCode", answer.Code.Kind);
    }

    [Fact]
    public void ReadsAMessageCommandAndPairsItWithItsSpan()
    {
        var message = Assert.Single(ReadBack(Quest()).Messages);

        Assert.Equal(string.Empty, message.Command);
        Assert.Equal("DialogMsgCode", message.Code.Kind);
    }

    [Fact]
    public void EveryLocatedSpanBelongsToOneRecordOrOneSection()
    {
        var structure = ReadBack(Quest());

        Assert.Equal(
            structure.Spans.Count,
            3 + structure.States.Count + structure.Dialogs.Count + structure.Messages.Count + structure.Answers.Count
        );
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

    /// <summary>
    /// A whole tail holding exactly one array local, hand-assembled. Every count after it has to be
    /// written too — ScrTailScanner.Read walks the entire tail and throws before returning if the
    /// stream ends early, so a partial tail proves nothing.
    /// </summary>
    private static byte[] TailWithArrayLocal(ScrVarType elementType, int elementValue)
    {
        var bytes = new List<byte>();

        void Int32(int value) => bytes.AddRange(BitConverter.GetBytes(value));
        void WideString(string value)
        {
            bytes.AddRange(System.Text.Encoding.Unicode.GetBytes(value));
            bytes.AddRange([0, 0]);
        }

        Int32(1); // localVarCount
        WideString("a");
        bytes.Add((byte)ScrVarType.Array);
        Int32(1); // element count
        WideString(""); // every corpus element is unnamed
        bytes.Add((byte)elementType);
        if (elementType is ScrVarType.Integer or ScrVarType.Dword)
            Int32(elementValue);

        Int32(0); // constellations, a scalar rather than a count
        Int32(0); // starCount
        Int32(0); // placeCount
        Int32(0); // itemCount
        Int32(0); // groupCount
        Int32(0); // groupLinkCount
        WideString(""); // InitCode
        WideString(""); // TurnCode
        WideString(""); // DialogBeginCode
        Int32(0); // stateCount
        Int32(0); // dialogCount
        Int32(0); // msgCount
        Int32(0); // answerCount

        return [.. bytes];
    }

    [Fact]
    public void AnArrayElementKeepsItsTypeAndValue()
    {
        var structure = ScrTailScanner.Read(TailWithArrayLocal(ScrVarType.Integer, 1), version: 8);
        var array = Assert.Single(structure.LocalVars, v => v.Type == ScrVarType.Array);

        Assert.Equal("1", array.Init);
        var element = Assert.Single(array.Elements);
        Assert.Equal("", element.Name);
        Assert.Equal(ScrVarType.Integer, element.Type);
        Assert.Equal("1", element.Value);
    }

    /// <summary>Measure and Write must agree exactly: the buffer is sized from the former and filled by
    /// the latter, so a disagreement leaves zero padding inside the file.</summary>
    [Theory]
    [InlineData(ScrVarType.Unknown, "", 2 + 2 + 1 + 4 + 2 + 1)]
    [InlineData(ScrVarType.Integer, "1", 2 + 2 + 1 + 4 + 2 + 1 + 4)]
    [InlineData(ScrVarType.Dword, "-1", 2 + 2 + 1 + 4 + 2 + 1 + 4)]
    [InlineData(ScrVarType.Float, "1.5", 2 + 2 + 1 + 4 + 2 + 1 + 8)]
    public void AnArrayVariableWritesItsElementPayloads(ScrVarType type, string value, int expected)
    {
        var variable = new ScrVar
        {
            Name = "a",
            Type = ScrVarType.Array,
            ArrayCount = 1,
            ArrayElements = [new ScrArrayElement("", type, value)],
        };

        // name "a" + terminator + type byte + count, then the element: empty name terminator, its type
        // byte, and its payload.
        Assert.Equal(expected, ScrVarIo.MeasureForTest(variable));
        Assert.Equal(expected, ScrVarIo.WriteForTest(variable).Length);
    }

    /// <summary>
    /// The whole array path end to end: a tail holding an array whose element carries a value, derived
    /// into a source document and compiled back. This is the round trip Mod_ShuWarriors and
    /// Mod_ArtiDesignDepartment failed by four and 116 bytes.
    /// </summary>
    [Theory]
    [InlineData(ScrVarType.Integer, 1)]
    [InlineData(ScrVarType.Integer, -7)]
    [InlineData(ScrVarType.Dword, 42)]
    public void AnArrayElementSurvivesDeriveAndCompile(ScrVarType type, int value)
    {
        byte[] tail = TailWithArrayLocal(type, value);
        var script = new ScrScript
        {
            Version = 8,
            GlobalVars = [],
            GlobalCode = "",
            Tail = tail,
        };

        var derived = ScriptDeriver.Derive(script, new ScriptDeriveOptions { ScriptName = "t", TableName = "t" });
        Assert.Empty(derived.Diagnostics);

        var rebuilt = ScrTailScanner.Read(
            ScrReader.Read(ScriptCompiler.Compile(derived.Document, new ScriptCompileOptions { Version = 8 }).Script).Tail,
            8
        );
        var element = Assert.Single(Assert.Single(rebuilt.LocalVars, v => v.Type == ScrVarType.Array).Elements);

        Assert.Equal(type, element.Type);
        Assert.Equal(value.ToString(System.Globalization.CultureInfo.InvariantCulture), element.Value);
    }

    /// <summary>
    /// Mod_RevElection stores an answer whose record command is <c>Planet</c> while its own line reads
    /// <c>'planet~'</c>. One name field cannot hold both spellings, so the payload carries the record's.
    /// </summary>
    [Fact]
    public void AnAnswersRecordCommandCanDifferFromItsLine()
    {
        var document = new ScriptSourceDocument
        {
            FileId = 0x22334455,
            FileVersion = 8,
            ScriptName = "t",
        };
        var dialog = new ScriptObject
        {
            Id = 0,
            Type = "TDialog",
            Category = "TDialog",
            Name = "d",
        };
        var answer = new ScriptObject
        {
            Id = 1,
            Type = "TDialogAnswer",
            Category = "TDialogAnswer",
            Name = "planet",
        };
        ScriptPayload.SetText(answer.Payload, "Msg", "pick");
        ScriptPayload.SetText(answer.Payload, "Command", "Planet");
        document.Objects.Add(dialog);
        document.Objects.Add(answer);

        var stored = Assert.Single(ReadBack(document).Answers);

        Assert.Equal("Planet", stored.Command);
        Assert.Contains("DAnswer('planet~'", stored.Line, StringComparison.Ordinal);
    }

    /// <summary>An array with no modelled elements still writes the placeholder it always did.</summary>
    [Fact]
    public void AnArrayWithNoModelledElementsWritesPlaceholders()
    {
        var variable = new ScrVar
        {
            Name = "a",
            Type = ScrVarType.Array,
            ArrayCount = 2,
        };

        Assert.Equal(2 + 2 + 1 + 4 + (2 + 1) * 2, ScrVarIo.MeasureForTest(variable));
        Assert.Equal(ScrVarIo.MeasureForTest(variable), ScrVarIo.WriteForTest(variable).Length);
    }

    /// <summary>The placeholder element most of the corpus writes carries nothing, and must stay
    /// distinguishable from one that does.</summary>
    [Fact]
    public void ATrivialArrayElementCarriesNoValue()
    {
        var structure = ScrTailScanner.Read(TailWithArrayLocal(ScrVarType.Unknown, 0), version: 8);
        var element = Assert.Single(Assert.Single(structure.LocalVars, v => v.Type == ScrVarType.Array).Elements);

        Assert.Equal(ScrVarType.Unknown, element.Type);
        Assert.Equal("", element.Value);
    }
}
