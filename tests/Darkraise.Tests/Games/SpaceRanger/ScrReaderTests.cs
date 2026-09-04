namespace Darkraise.Tests.Games.SpaceRanger;

using System.Text;
using Darkraise.Games.SpaceRanger.Res;
using Darkraise.Games.SpaceRanger.Res.Formats.Scr;

public class ScrReaderTests
{
    /// <summary>Builds a minimal but structurally real v8 script: two global vars and a code block.</summary>
    private static byte[] BuildScript(string code, params (string Name, ScrVarType Type, object? Value)[] vars)
    {
        var body = new MemoryStream();
        var w = new BinaryWriter(body);
        w.Write(vars.Length);
        foreach (var (name, type, value) in vars)
        {
            WriteWide(w, name);
            w.Write((byte)type);
            switch (type)
            {
                case ScrVarType.Integer:
                    w.Write((int)value!);
                    break;
                case ScrVarType.Dword:
                    w.Write((uint)value!);
                    break;
                case ScrVarType.Float:
                    w.Write((double)value!);
                    break;
                case ScrVarType.String:
                    WriteWide(w, (string)value!);
                    break;
                case ScrVarType.Array:
                    int elementCount = (int)value!;
                    w.Write(elementCount);
                    for (int i = 0; i < elementCount; i++)
                    {
                        WriteWide(w, "");
                        w.Write((byte)0);
                    }
                    break;
            }
        }
        WriteWide(w, code);
        var bodyBytes = body.ToArray();

        var all = new MemoryStream();
        var hw = new BinaryWriter(all);
        hw.Write(8u); // version
        hw.Write((uint)(8 + bodyBytes.Length)); // offset: past header + body
        hw.Write(bodyBytes);
        hw.Write(0); // localVarCount = 0 (start of the tail)
        return all.ToArray();
    }

    private static void WriteWide(BinaryWriter w, string s)
    {
        w.Write(Encoding.Unicode.GetBytes(s));
        w.Write((ushort)0);
    }

    [Fact]
    public void Reads_version_and_global_code()
    {
        var bytes = BuildScript("  GRun();\r", ("tdwd", ScrVarType.Integer, 16));
        var script = ScrReader.Read(bytes);

        Assert.Equal(8u, script.Version);
        Assert.Equal("  GRun();\r", script.GlobalCode);
        Assert.Single(script.GlobalVars);
        Assert.Equal("tdwd", script.GlobalVars[0].Name);
        Assert.Equal(ScrVarType.Integer, script.GlobalVars[0].Type);
    }

    [Fact]
    public void Array_variable_payload_is_consumed_whole()
    {
        // ARRAY is type tag 9, not 5. Getting this wrong desynchronises the whole parse.
        var body = new MemoryStream();
        var w = new BinaryWriter(body);
        w.Write(1);
        WriteWide(w, "arr");
        w.Write((byte)ScrVarType.Array);
        w.Write(2);
        for (int i = 0; i < 2; i++)
        {
            WriteWide(w, "");
            w.Write((byte)0);
        }
        WriteWide(w, "x=1;");
        var bodyBytes = body.ToArray();

        var all = new MemoryStream();
        var hw = new BinaryWriter(all);
        hw.Write(7u);
        hw.Write((uint)(8 + bodyBytes.Length));
        hw.Write(bodyBytes);
        hw.Write(0);

        var script = ScrReader.Read(all.ToArray());
        Assert.Equal("x=1;", script.GlobalCode);
    }

    [Fact]
    public void Offset_mismatch_is_rejected()
    {
        var bytes = BuildScript("x=1;");
        bytes[4] = 0xFF; // corrupt the offset pointer
        Assert.Throws<ResFormatException>(() => ScrReader.Read(bytes));
    }

    [Fact]
    public void Unsupported_version_is_rejected()
    {
        var bytes = BuildScript("x=1;");
        bytes[0] = 99;
        Assert.Throws<ResFormatException>(() => ScrReader.Read(bytes));
    }

    [Fact]
    public void Odd_length_trailing_byte_is_preserved_in_tail()
    {
        var bytes = BuildScript("x=1;").Append((byte)0x42).ToArray();
        var script = ScrReader.Read(bytes);
        Assert.Equal(0x42, script.Tail[^1]);
    }

    [Fact]
    public void Array_element_with_nonempty_name_is_rejected()
    {
        // Every array element across the real corpus is (empty string, 0); a name here would be
        // silently dropped by the count-only model. Refuse rather than quietly corrupt on rewrite.
        var body = new MemoryStream();
        var w = new BinaryWriter(body);
        w.Write(1);
        WriteWide(w, "arr");
        w.Write((byte)ScrVarType.Array);
        w.Write(1);
        WriteWide(w, "unexpected");
        w.Write((byte)0);
        WriteWide(w, "x=1;");
        var bodyBytes = body.ToArray();

        var all = new MemoryStream();
        var hw = new BinaryWriter(all);
        hw.Write(7u);
        hw.Write((uint)(8 + bodyBytes.Length));
        hw.Write(bodyBytes);
        hw.Write(0);

        Assert.Throws<ResFormatException>(() => ScrReader.Read(all.ToArray()));
    }

    [Fact]
    public void Absurd_global_var_count_is_rejected_as_format_error()
    {
        // A corrupt count near int.MaxValue must fail as a diagnosable format error, not escape as
        // ArgumentOutOfRangeException from an unguarded List<T> allocation or read loop.
        var bytes = BuildScript("x=1;");
        BitConverter.GetBytes(int.MaxValue).CopyTo(bytes, 8); // globalVarCount field
        Assert.Throws<ResFormatException>(() => ScrReader.Read(bytes));
    }

    [Fact]
    public void Absurd_array_element_count_is_rejected_as_format_error()
    {
        // Immediately after the corrupt count sits a single trivial (already-terminated) widestr and
        // nothing else: without an upfront bound check, the loop reads that one element, then the
        // next read runs off the end of the buffer and would surface as ArgumentOutOfRangeException
        // rather than a diagnosable ResFormatException.
        var body = new MemoryStream();
        var w = new BinaryWriter(body);
        w.Write(1);
        WriteWide(w, "arr");
        w.Write((byte)ScrVarType.Array);
        w.Write(int.MaxValue);
        w.Write((ushort)0);
        var bodyBytes = body.ToArray();

        var all = new MemoryStream();
        var hw = new BinaryWriter(all);
        hw.Write(7u);
        hw.Write((uint)(8 + bodyBytes.Length));
        hw.Write(bodyBytes);

        Assert.Throws<ResFormatException>(() => ScrReader.Read(all.ToArray()));
    }

    [Fact]
    public void Round_trip_is_byte_identical()
    {
        var original = BuildScript("  GRun();\r", ("tdwd", ScrVarType.Integer, 16), ("s", ScrVarType.String, "hi"));
        var rewritten = ScrWriter.Write(ScrReader.Read(original));
        Assert.Equal(original, rewritten);
    }

    [Fact]
    public void Editing_code_recomputes_the_offset_pointer()
    {
        var script = ScrReader.Read(BuildScript("x=1;"));
        script.GlobalCode = "x=1; y=2; // a much longer body";

        var rewritten = ScrWriter.Write(script);
        var reread = ScrReader.Read(rewritten); // throws if the offset pointer is stale

        Assert.Equal("x=1; y=2; // a much longer body", reread.GlobalCode);
    }

    [Fact]
    public void Shrinking_code_also_recomputes_the_offset_pointer()
    {
        var script = ScrReader.Read(BuildScript("a much longer original body here"));
        script.GlobalCode = "";
        Assert.Equal("", ScrReader.Read(ScrWriter.Write(script)).GlobalCode);
    }

    [Fact]
    public void Array_variable_round_trips_at_element_count_boundaries()
    {
        // 4 + count * 3 sizing arithmetic in ScrWriter: exercise 0, 1, and 2+ elements.
        var original = BuildScript(
            "x=1;",
            ("empty", ScrVarType.Array, 0),
            ("one", ScrVarType.Array, 1),
            ("many", ScrVarType.Array, 3)
        );
        var rewritten = ScrWriter.Write(ScrReader.Read(original));
        Assert.Equal(original, rewritten);
    }

    [Fact]
    public void Fixture_scripts_expose_their_top_level_code_blocks()
    {
        var files = ScrCorpus.FixtureFiles();
        if (files.Count == 0)
            return; // xunit 2.9.3 has no dynamic Assert.Skip; degrade to a pass.

        foreach (var path in files)
        {
            var script = ScrReader.Read(File.ReadAllBytes(path));
            var kinds = script.CodeSpans.Select(s => s.Kind).ToHashSet();

            Assert.Contains("InitCode", kinds);
            Assert.Contains("TurnCode", kinds);
            Assert.Contains("DialogBeginCode", kinds);
        }
    }

    [Fact]
    public void Scanning_the_tail_does_not_change_the_bytes()
    {
        var files = ScrCorpus.FixtureFiles();
        if (files.Count == 0)
            return; // xunit 2.9.3 has no dynamic Assert.Skip; degrade to a pass.

        foreach (var path in files)
        {
            var original = File.ReadAllBytes(path);
            Assert.Equal(original, ScrWriter.Write(ScrReader.Read(original)));
        }
    }

    [Fact]
    public void Replacing_a_tail_code_block_round_trips()
    {
        var files = ScrCorpus.FixtureFiles();
        if (files.Count == 0)
            return; // xunit 2.9.3 has no dynamic Assert.Skip; degrade to a pass.

        var path = files.First();
        var script = ScrReader.Read(File.ReadAllBytes(path));
        var span = script.CodeSpans.First(s => s.Kind == "TurnCode");

        script.SetCode(span, "// replaced\r\nGRun();\r\n");
        var reread = ScrReader.Read(ScrWriter.Write(script));

        Assert.Equal("// replaced\r\nGRun();\r\n", reread.GetCode(reread.CodeSpans.First(s => s.Kind == "TurnCode")));
    }

    [Fact]
    public void Replacing_a_code_block_leaves_later_blocks_intact()
    {
        var files = ScrCorpus.FixtureFiles();
        if (files.Count == 0)
            return; // xunit 2.9.3 has no dynamic Assert.Skip; degrade to a pass.

        var path = files.First();
        var script = ScrReader.Read(File.ReadAllBytes(path));
        var initSpan = script.CodeSpans.First(s => s.Kind == "InitCode");
        var dialogBefore = script.GetCode(script.CodeSpans.First(s => s.Kind == "DialogBeginCode"));

        // Growing an earlier block shifts every later one; the spans must be recomputed, not stale.
        script.SetCode(initSpan, new string('x', 5000));
        var reread = ScrReader.Read(ScrWriter.Write(script));

        Assert.Equal(dialogBefore, reread.GetCode(reread.CodeSpans.First(s => s.Kind == "DialogBeginCode")));
    }

    [Fact]
    public void Reusing_a_span_after_a_write_throws()
    {
        var files = ScrCorpus.FixtureFiles();
        if (files.Count == 0)
            return; // xunit 2.9.3 has no dynamic Assert.Skip; degrade to a pass.

        var script = ScrReader.Read(File.ReadAllBytes(files.First()));
        var initSpan = script.CodeSpans.First(s => s.Kind == "InitCode");
        var turnSpanBeforeWrite = script.CodeSpans.First(s => s.Kind == "TurnCode");

        // Growing InitCode shifts TurnCode's true position; turnSpanBeforeWrite is now stale even
        // though nobody edited TurnCode directly.
        script.SetCode(initSpan, new string('x', 5000));
        ScrWriter.Write(script);

        Assert.Throws<ArgumentException>(() => script.GetCode(turnSpanBeforeWrite));
        Assert.Throws<ArgumentException>(() => script.SetCode(turnSpanBeforeWrite, "// stale"));
    }

    [Fact]
    public void Code_containing_nul_is_rejected()
    {
        var files = ScrCorpus.FixtureFiles();
        if (files.Count == 0)
            return; // xunit 2.9.3 has no dynamic Assert.Skip; degrade to a pass.

        var script = ScrReader.Read(File.ReadAllBytes(files.First()));
        var span = script.CodeSpans.First(s => s.Kind == "TurnCode");

        // A NUL is 0x0000 in UTF-16LE: it would terminate the spliced widestr early and desynchronise
        // every field the tail scanner reads after it.
        Assert.Throws<ArgumentException>(() => script.SetCode(span, "abc\0def"));
    }

    [Fact]
    public void Assigning_tail_directly_clears_pending_edits()
    {
        var files = ScrCorpus.FixtureFiles();
        if (files.Count == 0)
            return; // xunit 2.9.3 has no dynamic Assert.Skip; degrade to a pass.

        var path = files.First();
        var original = File.ReadAllBytes(path);
        var script = ScrReader.Read(original);
        var span = script.CodeSpans.First(s => s.Kind == "TurnCode");
        script.SetCode(span, "// should not survive\r\n");

        // Reassigning Tail directly (bypassing ScrWriter.Write) must not let the pending edit above
        // splice into bytes it was never recorded against on the next Write.
        script.Tail = script.Tail;

        Assert.Equal(original, ScrWriter.Write(script));
    }

    /// <summary>
    /// The four real fixtures are versions 7 and 8 only, so the round-trip oracle above never
    /// exercises the "version &lt; 7" field branches on Star, StarLink, Ship and Group (is_subspace,
    /// StarLink's angle/relation/deviation, Ship's rating/score, Group's friendship/rating/score).
    /// This hand-built v6 tail — one star with one starlink, one planet and one ship, plus one group —
    /// exercises every one of those branches: if any is mis-sized, the walk desynchronises and either
    /// throws or lands on the wrong bytes for the three top-level code blocks that follow.
    /// </summary>
    [Fact]
    public void Version_6_only_fields_are_skipped_correctly()
    {
        var body = new MemoryStream();
        var w = new BinaryWriter(body);
        w.Write(0); // localVarCount
        w.Write(0); // constellations

        w.Write(1); // starCount
        WriteWide(w, "S1");
        w.Write(0); // constellation
        w.Write((byte)0); // is_subspace (v6 only)
        w.Write((byte)0); // no_kling
        w.Write((byte)0); // no_come_kling
        w.Write(1); // starlinks count
        w.Write(0); // end_star
        w.Write(0); // angle (v6 only)
        w.Write(0);
        w.Write(0); // distance min/max
        w.Write(0);
        w.Write(0); // relation min/max (v6 only)
        w.Write(0); // deviation (v6 only)
        w.Write((byte)0); // is_hole
        w.Write(1); // planets count
        WriteWide(w, "P1");
        w.Write(0);
        w.Write(0);
        w.Write(0);
        w.Write(0); // race, owner, economy, government
        w.Write(0);
        w.Write(0); // range min/max
        WriteWide(w, ""); // dialog
        w.Write(1); // ships count
        w.Write(0); // count
        w.Write(0);
        w.Write(0); // owner, type
        w.Write((byte)0); // is_player
        w.Write(0);
        w.Write(0); // speed min/max
        w.Write(0); // weapon
        w.Write(0);
        w.Write(0); // cargohook, emptyspace
        w.Write(0);
        w.Write(0); // rating min/max (v6 only)
        for (int i = 0; i < 6; i++)
            w.Write(0); // status: trader/warrior/pirate min/max
        w.Write(0);
        w.Write(0); // score min/max (v6 only)
        w.Write(0f);
        w.Write(0f); // strength min/max (single)
        WriteWide(w, ""); // ruins

        w.Write(0); // placeCount
        w.Write(0); // itemCount

        w.Write(1); // groupCount
        WriteWide(w, "G1");
        WriteWide(w, ""); // planet
        w.Write(0); // state
        w.Write(0);
        w.Write(0); // owner, type
        w.Write(0);
        w.Write(0); // count min/max
        w.Write(0);
        w.Write(0); // speed min/max
        w.Write(0); // weapon
        w.Write(0);
        w.Write(0); // cargohook, emptyspace
        w.Write(0); // friendship (v6 only)
        w.Write((byte)0); // add_player
        w.Write(0);
        w.Write(0); // rating min/max (v6 only)
        w.Write(0);
        w.Write(0); // score min/max (v6 only)
        for (int i = 0; i < 6; i++)
            w.Write(0); // status: trader/warrior/pirate min/max
        w.Write(0); // search_distance
        WriteWide(w, ""); // dialog
        w.Write(0f);
        w.Write(0f); // strength min/max (single)
        WriteWide(w, ""); // ruins

        w.Write(1); // groupLinkCount
        w.Write(0);
        w.Write(0); // begin, end
        w.Write(0);
        w.Write(0); // relation[0], relation[1]
        w.Write(0f);
        w.Write(0f); // war_weight min/max (single)

        WriteWide(w, "init();");
        WriteWide(w, "turn();");
        WriteWide(w, "dlgbegin();");

        w.Write(0); // stateCount
        w.Write(0); // dialogCount
        w.Write(0); // msgCount
        w.Write(0); // answerCount

        var bodyBytes = body.ToArray();

        var globalSection = new MemoryStream();
        var gw = new BinaryWriter(globalSection);
        gw.Write(0); // globalVarCount = 0
        WriteWide(gw, ""); // globalCode = ""
        var globalBytes = globalSection.ToArray();

        var all = new MemoryStream();
        var hw = new BinaryWriter(all);
        hw.Write(6u); // version
        hw.Write((uint)(8 + globalBytes.Length)); // offset: past header + globalvar/globalcode section
        hw.Write(globalBytes);
        hw.Write(bodyBytes);

        var script = ScrReader.Read(all.ToArray());
        var spans = script.CodeSpans;

        Assert.Equal("init();", script.GetCode(spans.First(s => s.Kind == "InitCode")));
        Assert.Equal("turn();", script.GetCode(spans.First(s => s.Kind == "TurnCode")));
        Assert.Equal("dlgbegin();", script.GetCode(spans.First(s => s.Kind == "DialogBeginCode")));
        Assert.Equal(all.ToArray(), ScrWriter.Write(script));
    }

    /// <summary>Builds a v8 script whose tail carries the caller's local-variable and place sections
    /// verbatim, followed by empty star/item/group tables and the three top-level code blocks. A
    /// structure whose size the scanner gets wrong desynchronises the walk before it reaches those
    /// blocks, so what they decode to is a direct read-out of whether it was sized correctly.</summary>
    private static byte[] BuildScriptWithLocalVars(int localVarCount, Action<BinaryWriter> writeLocalVars) =>
        BuildScriptWithTail(localVarCount, writeLocalVars, 0, _ => { });

    private static byte[] BuildScriptWithPlaces(int placeCount, Action<BinaryWriter> writePlaces) =>
        BuildScriptWithTail(0, _ => { }, placeCount, writePlaces);

    private static byte[] BuildScriptWithTail(
        int localVarCount,
        Action<BinaryWriter> writeLocalVars,
        int placeCount,
        Action<BinaryWriter> writePlaces
    )
    {
        var tail = new MemoryStream();
        var w = new BinaryWriter(tail);
        w.Write(localVarCount);
        writeLocalVars(w);
        w.Write(0); // constellations
        w.Write(0); // starCount
        w.Write(placeCount);
        writePlaces(w);
        w.Write(0); // itemCount
        w.Write(0); // groupCount
        w.Write(0); // groupLinkCount
        WriteWide(w, "init();");
        WriteWide(w, "turn();");
        WriteWide(w, "dlgbegin();");
        w.Write(0); // stateCount
        w.Write(0); // dialogCount
        w.Write(0); // msgCount
        w.Write(0); // answerCount
        var tailBytes = tail.ToArray();

        var globals = new MemoryStream();
        var gw = new BinaryWriter(globals);
        gw.Write(0); // globalVarCount
        WriteWide(gw, ""); // globalCode
        var globalBytes = globals.ToArray();

        var all = new MemoryStream();
        var hw = new BinaryWriter(all);
        hw.Write(8u); // version
        hw.Write((uint)(8 + globalBytes.Length)); // offset: past header + global section
        hw.Write(globalBytes);
        hw.Write(tailBytes);
        return all.ToArray();
    }

    private static void AssertTopLevelCodeBlocksFound(byte[] bytes)
    {
        var script = ScrReader.Read(bytes);
        var spans = script.CodeSpans;

        Assert.Equal("init();", script.GetCode(spans.First(s => s.Kind == "InitCode")));
        Assert.Equal("turn();", script.GetCode(spans.First(s => s.Kind == "TurnCode")));
        Assert.Equal("dlgbegin();", script.GetCode(spans.First(s => s.Kind == "DialogBeginCode")));
    }

    /// <summary>
    /// Most files pad an array variable with (empty name, type 0) placeholders, but some carry
    /// elements that are full variable records with a real payload — the shape here mirrors
    /// DD_weapon_exist in Mod_ArtiDesignDepartment.scr, whose nine Integer elements are 7 bytes each,
    /// not 3. Sizing those as name + tag alone under-reads 4 bytes per element and drops the rest of
    /// the walk into the middle of a wide string.
    /// </summary>
    [Fact]
    public void Array_elements_carrying_payloads_do_not_desynchronise_the_tail_scan()
    {
        var bytes = BuildScriptWithLocalVars(
            2,
            w =>
            {
                WriteWide(w, "DD_weapon_exist");
                w.Write((byte)ScrVarType.Array);
                w.Write(3);
                WriteWide(w, "");
                w.Write((byte)ScrVarType.Integer);
                w.Write(0);
                WriteWide(w, "");
                w.Write((byte)ScrVarType.Integer);
                w.Write(1);
                WriteWide(w, "");
                w.Write((byte)ScrVarType.Unknown); // the ordinary 3-byte placeholder

                WriteWide(w, "arr");
                w.Write((byte)ScrVarType.Array);
                w.Write(1);
                WriteWide(w, "");
                w.Write((byte)ScrVarType.Unknown);
            }
        );

        AssertTopLevelCodeBlocksFound(bytes);
    }

    /// <summary>An array element is a full variable record, so every payload shape a top-level
    /// variable can take can appear inside one — including another array.</summary>
    [Fact]
    public void Array_elements_of_every_payload_type_are_sized_correctly()
    {
        var bytes = BuildScriptWithLocalVars(
            1,
            w =>
            {
                WriteWide(w, "mixed");
                w.Write((byte)ScrVarType.Array);
                w.Write(5);
                WriteWide(w, "i");
                w.Write((byte)ScrVarType.Integer);
                w.Write(-1);
                WriteWide(w, "d");
                w.Write((byte)ScrVarType.Dword);
                w.Write(uint.MaxValue);
                WriteWide(w, "f");
                w.Write((byte)ScrVarType.Float);
                w.Write(1.5d);
                WriteWide(w, "s");
                w.Write((byte)ScrVarType.String);
                WriteWide(w, "text");
                WriteWide(w, "nested");
                w.Write((byte)ScrVarType.Array);
                w.Write(1);
                WriteWide(w, "");
                w.Write((byte)ScrVarType.Integer);
                w.Write(42);
            }
        );

        AssertTopLevelCodeBlocksFound(bytes);
    }

    /// <summary>A tag with no known payload size must fail loudly. Guessing at one is what made the
    /// array-element bug silent: the walk carried on and surfaced hundreds of bytes later as an
    /// impossible element count.</summary>
    [Fact]
    public void Unknown_local_var_type_tag_is_rejected()
    {
        var bytes = BuildScriptWithLocalVars(
            1,
            w =>
            {
                WriteWide(w, "v");
                w.Write((byte)7);
            }
        );

        var script = ScrReader.Read(bytes);
        Assert.Throws<ResFormatException>(() => _ = script.CodeSpans);
    }

    /// <summary>
    /// Place type 6 sits outside the reference implementation's pt_ enum (0-5) and is shaped
    /// differently from every type in it: two widestrs naming the variables that hold the
    /// coordinates, then the radius. Mod_ShuMercsHQ.scr's "QuestPlace" is the corpus's only instance.
    /// </summary>
    [Fact]
    public void Place_positioned_by_variables_is_sized_correctly()
    {
        var bytes = BuildScriptWithPlaces(
            2,
            w =>
            {
                WriteWide(w, "QuestPlace");
                WriteWide(w, "InitStar"); // star
                w.Write(6u); // type
                WriteWide(w, "QuestPlaceX");
                WriteWide(w, "QuestPlaceY");
                w.Write(150); // radius

                WriteWide(w, "NearHoloTablet");
                WriteWide(w, ""); // star
                w.Write(4u); // type: NEAR_ITEM
                WriteWide(w, "HoloTablet"); // object
                w.Write(50); // radius
            }
        );

        AssertTopLevelCodeBlocksFound(bytes);
    }

    /// <summary>A place type decides which optional fields follow it, so an unrecognised one has no
    /// safe default: the generic path mis-sizes the place and the walk fails later somewhere
    /// unrelated, which is exactly how the type-6 place presented before it was modelled.</summary>
    [Fact]
    public void Unknown_place_type_is_rejected()
    {
        var bytes = BuildScriptWithPlaces(
            1,
            w =>
            {
                WriteWide(w, "P1");
                WriteWide(w, "");
                w.Write(7u);
            }
        );

        var script = ScrReader.Read(bytes);

        // Not merely "it throws": walking on with the generic field set throws too, several
        // structures later and blaming whichever count it lands on.
        var ex = Assert.Throws<ResFormatException>(() => _ = script.CodeSpans);
        Assert.Contains("Unknown place type 7", ex.Message);
    }
}

/// <summary>Locates the committed .scr fixtures by walking up from the test binary to the repo root,
/// then across to the modder checkout. Returns an empty list when the sibling repo is absent, so the
/// suite degrades to its synthetic cases rather than failing on a partial checkout.</summary>
internal static class ScrCorpus
{
    public static IReadOnlyList<string> FixtureFiles()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var candidate = Path.Combine(d.FullName, "..", "darkraise-modder", "tests", "fixtures", "srhd");
            if (Directory.Exists(candidate))
                return Directory.GetFiles(candidate, "*.scr", SearchOption.AllDirectories);
        }
        return [];
    }
}
