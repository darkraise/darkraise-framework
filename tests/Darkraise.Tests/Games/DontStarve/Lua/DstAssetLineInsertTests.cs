namespace Darkraise.Tests.Games.DontStarve.Lua;

using Darkraise.Games.DontStarve.Lua;

public class DstAssetLineInsertTests
{
    private static readonly HashSet<string> None = [];

    // Case-sensitive on purpose: the planner, not the caller's comparer, must ignore case.
    private static HashSet<string> Declared(params string[] paths) => new HashSet<string>(paths);

    [Theory]
    [InlineData("anim/myhat.zip", null, "ANIM")]
    [InlineData("anim/MyHat.ZIP", null, "ANIM")]
    [InlineData("anim/dynamic/skin.zip", null, "DYNAMIC_ANIM")]
    [InlineData("Anim/Dynamic/skin.zip", null, "DYNAMIC_ANIM")]
    [InlineData("images/hat.tex", null, "IMAGE")]
    [InlineData("sound/myhat.fev", null, "SOUNDPACKAGE")]
    [InlineData("sound/myhat.fsb", null, "SOUND")]
    [InlineData("shaders/hat.ksh", null, "SHADER")]
    [InlineData("anim/dynamic/skin.dyn", null, "PKGREF")]
    [InlineData("images/hat.xml", null, "ATLAS")]
    public void LinesFor_OneFile_GivesTheLineOfItsExtension(string path, string? texture, string type)
    {
        Assert.Equal([$"Asset(\"{type}\", \"{path}\")"], DstAssetLineInsert.LinesFor(path, texture, None));
    }

    [Fact]
    public void LinesFor_AtlasWithATexture_GivesTheImageLineThenTheAtlasLine()
    {
        Assert.Equal(
            ["Asset(\"IMAGE\", \"images/hat.tex\")", "Asset(\"ATLAS\", \"images/hat.xml\")"],
            DstAssetLineInsert.LinesFor("images/hat.xml", "images/hat.tex", None)
        );
    }

    [Fact]
    public void LinesFor_SkipsPathsAlreadyDeclaredLiterally_IgnoringCase()
    {
        Assert.Equal(
            ["Asset(\"ATLAS\", \"images/hat.xml\")"],
            DstAssetLineInsert.LinesFor("images/hat.xml", "images/hat.tex", Declared("IMAGES/HAT.TEX"))
        );
        Assert.Equal(
            ["Asset(\"IMAGE\", \"images/hat.tex\")"],
            DstAssetLineInsert.LinesFor("images/hat.xml", "images/hat.tex", Declared("images/hat.xml"))
        );
        Assert.Empty(
            DstAssetLineInsert.LinesFor("images/hat.xml", "images/hat.tex", Declared("images/hat.xml", "images/hat.tex"))
        );
        Assert.Empty(DstAssetLineInsert.LinesFor("anim/myhat.zip", null, Declared("anim/myhat.zip")));
    }

    [Fact]
    public void LinesFor_EscapesQuotesBackslashesAndControlCharacters_AsLuaStringEscapes()
    {
        Assert.Equal(
            ["Asset(\"IMAGE\", \"images/we\\\"ird\\\\na\\tme\\n\\r\\001\\127.tex\")", "Asset(\"ATLAS\", \"images/hat.xml\")"],
            DstAssetLineInsert.LinesFor("images/hat.xml", "images/we\"ird\\na\tme\n\r\u0001\u007F.tex", None)
        );
    }

    [Theory]
    [InlineData("images/x\") os.execute(\"rm.tex")]
    [InlineData("images/two\nlines.tex")]
    [InlineData("images/bell\u00071.tex")]
    [InlineData("images/café.tex")]
    public void LinesFor_AnInsertedLine_ParsesBackToOneAssetCallNamingTheSamePath(string texture)
    {
        string line = DstAssetLineInsert.LinesFor("images/hat.xml", texture, None)[0];
        var facts = DstAssetDeclarations.Collect(LuaParsedText.Parse(line));
        var asset = Assert.Single(facts.Assets);
        Assert.Equal(("IMAGE", texture), (asset.Type, asset.Path));
        Assert.DoesNotContain('\n', line);
    }

    [Fact]
    public void LinesFor_AnExtensionTheRulesDoNotName_GivesNothing()
    {
        Assert.Empty(DstAssetLineInsert.LinesFor("scripts/hat.lua", null, None));
        Assert.Empty(DstAssetLineInsert.LinesFor("images/hat", null, None));
    }

    private const string Swap = "Asset(\"ANIM\", \"anim/swap.zip\")";

    private static string Join(string eol, params string[] lines) => string.Join(eol, lines);

    private static DstAssetTable Table(
        (int Line, int Column) open,
        (int Line, int Column) close,
        int entries,
        (int Line, int Column) lastEnd,
        bool hasComma,
        string? indent
    ) =>
        new(
            DstAssetTableKind.PrefabAssets,
            "myhat",
            open.Line,
            open.Column,
            close.Line,
            close.Column,
            entries,
            lastEnd.Line,
            lastEnd.Column,
            hasComma,
            indent
        );

    private const string A = "    Asset(\"ANIM\", \"anim/a.zip\")";
    private const string B = "    Asset(\"ANIM\", \"anim/b.zip\")";

    public static TheoryData<string, DstAssetTable?, bool, string[], string, int, int> ApplyRows =>
        new()
        {
            // The last entry ends on line 3 at column 34 (4 spaces and a 30-character call) and has its comma.
            {
                Join(
                    "\n",
                    "local assets =",
                    "{",
                    A + ",",
                    "    Asset(\"ATLAS\", \"images/a.xml\"),",
                    "}",
                    "return Prefab(\"myhat\", fn, assets)"
                ),
                Table((1, 0), (4, 0), 2, (3, 34), true, "    "),
                false,
                [Swap],
                Join(
                    "\n",
                    "local assets =",
                    "{",
                    A + ",",
                    "    Asset(\"ATLAS\", \"images/a.xml\"),",
                    "    " + Swap + ",",
                    "}",
                    "return Prefab(\"myhat\", fn, assets)"
                ),
                4,
                4
            },
            // No comma after the last entry: it gets one, right after the call.
            {
                Join("\n", "Assets = {", A + ",", B, "}"),
                Table((0, 9), (3, 0), 2, (2, 31), false, "    "),
                false,
                [Swap],
                Join("\n", "Assets = {", A + ",", B + ",", "    " + Swap + ",", "}"),
                3,
                3
            },
            // A trailing comment stays on its line; the new line goes below it, not before the comment.
            {
                Join("\n", "Assets = {", A + ", -- keep", "}"),
                Table((0, 9), (2, 0), 1, (1, 31), true, "    "),
                false,
                [Swap],
                Join("\n", "Assets = {", A + ", -- keep", "    " + Swap + ",", "}"),
                2,
                2
            },
            {
                Join("\n", "Assets = {", A + " -- keep", "}"),
                Table((0, 9), (2, 0), 1, (1, 31), false, "    "),
                false,
                [Swap],
                Join("\n", "Assets = {", A + ", -- keep", "    " + Swap + ",", "}"),
                2,
                2
            },
            // The text's own line endings and the entry's own indentation, for two lines.
            {
                Join("\r\n", "local t =", "{", "\tAsset(\"ANIM\", \"anim/a.zip\"),", "}", ""),
                Table((1, 0), (3, 0), 1, (2, 28), true, "\t"),
                false,
                [Swap, "Asset(\"SOUND\", \"sound/c.fsb\")"],
                Join(
                    "\r\n",
                    "local t =",
                    "{",
                    "\tAsset(\"ANIM\", \"anim/a.zip\"),",
                    "\t" + Swap + ",",
                    "\tAsset(\"SOUND\", \"sound/c.fsb\"),",
                    "}",
                    ""
                ),
                3,
                4
            },
            // An empty table gets its line between the braces, one tab in from the line the table opens on.
            {
                Join("\n", "local assets = {}", "return Prefab(\"x\", fn, assets)"),
                Table((0, 15), (0, 16), 0, (-1, -1), false, null),
                false,
                [Swap],
                Join("\n", "local assets = {", "\t" + Swap + ",", "}", "return Prefab(\"x\", fn, assets)"),
                1,
                1
            },
            {
                Join("\n", "do", "    local assets =", "    {", "    }", "end"),
                Table((2, 4), (3, 4), 0, (-1, -1), false, null),
                false,
                [Swap],
                Join("\n", "do", "    local assets =", "    {", "    \t" + Swap + ",", "    }", "end"),
                3,
                3
            },
            // The brace closes on the last entry's line: the entry stays, the new line follows it, and the brace gets its own line.
            {
                "local assets = { Asset(\"ANIM\", \"anim/a.zip\") }",
                Table((0, 15), (0, 45), 1, (0, 44), false, ""),
                false,
                [Swap],
                Join("\n", "local assets = { Asset(\"ANIM\", \"anim/a.zip\"),", "\t" + Swap + ",", "}"),
                1,
                1
            },
            // No table: modmain gets an Assets table at the end of the file.
            {
                "PrefabFiles = {}\n",
                null,
                true,
                [Swap],
                Join("\n", "PrefabFiles = {}", "Assets = {", "\t" + Swap + ",", "}", ""),
                2,
                2
            },
            { "x = 1", null, true, [Swap], Join("\n", "x = 1", "Assets = {", "\t" + Swap + ",", "}", ""), 2, 2 },
            {
                "x = 1\r\n",
                null,
                true,
                [Swap, "Asset(\"SOUND\", \"sound/c.fsb\")"],
                Join("\r\n", "x = 1", "Assets = {", "\t" + Swap + ",", "\tAsset(\"SOUND\", \"sound/c.fsb\"),", "}", ""),
                2,
                3
            },
            { "", null, true, [Swap], Join("\n", "Assets = {", "\t" + Swap + ",", "}", ""), 1, 1 },
        };

    [Theory]
    [MemberData(nameof(ApplyRows))]
    public void Apply_ChangesOnlyTheInsertedLinesAndTheCommaBeforeThem(
        string text,
        DstAssetTable? table,
        bool appendModmainTable,
        string[] lines,
        string expected,
        int firstLine,
        int lastLine
    )
    {
        var edit = DstAssetLineInsert.Apply(text, table, appendModmainTable, lines);

        Assert.Equal(expected, edit.NewText);
        Assert.Equal(firstLine, edit.FirstLine);
        Assert.Equal(lastLine, edit.LastLine);
    }

    [Fact]
    public void Apply_NeedsALineAndAPlaceToPutIt()
    {
        var table = Table((0, 9), (2, 0), 1, (1, 31), true, "    ");
        Assert.Throws<ArgumentException>(() => DstAssetLineInsert.Apply("Assets = {\n}", table, false, []));
        Assert.Throws<ArgumentException>(() => DstAssetLineInsert.Apply("x = 1", null, false, [Swap]));
    }

    [Fact]
    public void Apply_OnTheTablesTheCollectorFound_EditsAPrefabFileAndAModmain()
    {
        string prefab = string.Join(
            "\n",
            "local assets =",
            "{",
            "    Asset(\"ANIM\", \"anim/a.zip\"),",
            "    Asset(\"ATLAS\", \"images/a.xml\")",
            "}",
            "",
            "return Prefab(\"myhat\", fn, assets)",
            ""
        );
        var prefabTable = DstAssetDeclarations
            .Collect(LuaParsedText.Parse(prefab))
            .AssetTables.Single(t => t.Kind == DstAssetTableKind.PrefabAssets);
        Assert.Equal(
            string.Join(
                "\n",
                "local assets =",
                "{",
                "    Asset(\"ANIM\", \"anim/a.zip\"),",
                "    Asset(\"ATLAS\", \"images/a.xml\"),",
                "    " + Swap + ",",
                "}",
                "",
                "return Prefab(\"myhat\", fn, assets)",
                ""
            ),
            DstAssetLineInsert.Apply(prefab, prefabTable, false, [Swap]).NewText
        );

        string modmain = "PrefabFiles = {}\nAssets = {}\n";
        var modmainTable = DstAssetDeclarations
            .Collect(LuaParsedText.Parse(modmain))
            .AssetTables.Single(t => t.Kind == DstAssetTableKind.ModmainAssets);
        Assert.Equal(
            string.Join("\n", "PrefabFiles = {}", "Assets = {", "\t" + Swap + ",", "}", ""),
            DstAssetLineInsert.Apply(modmain, modmainTable, false, [Swap]).NewText
        );
    }
}
