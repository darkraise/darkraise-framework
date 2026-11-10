namespace Darkraise.Tests.Games.DontStarve.Lua;

using Darkraise.Games.DontStarve.Lua;

public class DstAssetDeclarationsTests
{
    private static string Lf(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static DstAssetFileFacts Collect(string text) => DstAssetDeclarations.Collect(LuaParsedText.Parse(Lf(text)));

    // 0-based (line, column) of the index-th occurrence of `needle` in the LF text.
    private static (int Line, int Column) Pos(string text, string needle, int occurrence = 0)
    {
        text = Lf(text);
        int at = -1;
        for (int i = 0; i <= occurrence; i++)
            at = text.IndexOf(needle, at + 1, StringComparison.Ordinal);
        Assert.True(at >= 0, $"{needle} not found");
        int line = 0,
            lineStart = 0;
        for (int i = 0; i < at; i++)
        {
            if (text[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }
        return (line, at - lineStart);
    }

    private const string PrefabFile = """
        local assets =
        {
            Asset("ANIM", "anim/myhat.zip"),
            Asset("IMAGE", "images\\hat.tex"),
            Asset("ATLAS", "images/hat.xml", "extra"),
            Asset("ANIM", "anim/flag.zip", true),
        }

        local function fn()
            local sounds = { Asset("SOUND", "sound/x.fsb") }
            return sounds
        end

        return Prefab("myhat", fn, assets)
        """;

    [Fact]
    public void LiteralAssets_AreListedInSourceOrder_WithTypePathParamAndThePathRange()
    {
        var assets = Collect(PrefabFile).Assets;
        string[] literals =
        [
            "\"anim/myhat.zip\"",
            "\"images\\\\hat.tex\"",
            "\"images/hat.xml\"",
            "\"anim/flag.zip\"",
            "\"sound/x.fsb\"",
        ];
        string[] types = ["ANIM", "IMAGE", "ATLAS", "ANIM", "SOUND"];
        string[] paths = ["anim/myhat.zip", "images/hat.tex", "images/hat.xml", "anim/flag.zip", "sound/x.fsb"];
        string?[] parameters = [null, null, "\"extra\"", "true", null];
        Assert.Equal(5, assets.Count);
        for (int i = 0; i < 5; i++)
        {
            var (line, column) = Pos(PrefabFile, literals[i]);
            Assert.Equal(
                new DstAssetDeclaration(types[i], paths[i], null, parameters[i], line, column, line, column + literals[i].Length),
                assets[i]
            );
        }
    }

    [Theory]
    [InlineData("\"images/inventoryimages/\"..name..\".xml\"", null, "images/inventoryimages/*.xml")]
    [InlineData("base..\"x.xml\"", null, "*x.xml")]
    [InlineData("prefix..\"x\"..suffix", null, "*x*")]
    [InlineData("\"anim/\"..a..b..\".zip\"", null, "anim/*.zip")]
    [InlineData("\"anim/\"..name:lower()..\".zip\"", null, "anim/*.zip")]
    [InlineData("(\"anim/\"..name)..\".zip\"", null, "anim/*.zip")]
    [InlineData("\"anim\\\\\"..name..\".zip\"", null, "anim/*.zip")]
    [InlineData("\"anim/\"..\"hat.zip\"", "anim/hat.zip", null)]
    public void ConcatenatedPaths_BecomeAPatternOrALiteral(string argument, string? path, string? pattern)
    {
        string text = "Asset(\"ANIM\", " + argument + ")";
        var declaration = Assert.Single(Collect(text).Assets);
        Assert.Equal(path, declaration.Path);
        Assert.Equal(pattern, declaration.Pattern);
        Assert.Equal(0, declaration.Line);
        Assert.Equal("Asset(\"ANIM\", ".Length, declaration.StartColumn);
        Assert.Equal(text.Length - 1, declaration.EndColumn);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("GroundImage(x)")]
    [InlineData("name..other")]
    [InlineData("string.format(\"anim/%s.zip\", name)")]
    [InlineData("\"\"..name")]
    public void PathsWithNoLiteralPart_HaveNeitherPathNorPattern_AndTheCallIsTheirRange(string argument)
    {
        string text = "local x = 1\nAsset(\"ANIM\", " + argument + ")";
        var declaration = Assert.Single(Collect(text).Assets);
        Assert.Equal(
            new DstAssetDeclaration("ANIM", null, null, null, 1, 0, 1, text.Length - "local x = 1\n".Length),
            declaration
        );
    }

    [Fact]
    public void CallsThatDeclareNothing_AreSkipped()
    {
        const string text = """
            Asset(kind, "anim/a.zip")
            Asset("ANIM")
            Asset("ANIM", "")
            GLOBAL.Asset("ANIM", "anim/b.zip")
            Other("ANIM", "anim/c.zip")
            Asset("ANIM", "anim/kept.zip")
            """;
        var declaration = Assert.Single(Collect(text).Assets);
        Assert.Equal("anim/kept.zip", declaration.Path);
    }

    [Fact]
    public void ABrokenStatement_DoesNotHideTheDeclarationsAfterIt()
    {
        const string text = """
            x = = 3
            Assets = { Asset("ANIM", "anim/after.zip"), }
            """;
        Assert.Contains(Collect(text).Assets, a => a.Path == "anim/after.zip");
    }

    [Fact]
    public void ADirectLiteralTable_IsAPrefabAssetsCandidate_WithItsPositionsAndSeparator()
    {
        const string text = """
            return Prefab("direct", fn, {
                Asset("ANIM", "anim/a.zip"),
                Asset("ANIM", "anim/b.zip"), -- note, with a comma
            })
            """;
        var table = Assert.Single(Collect(text).AssetTables);
        var open = Pos(text, "{");
        var lastEnd = Pos(text, "\"anim/b.zip\")");
        var close = Pos(text, "}");
        Assert.Equal(
            new DstAssetTable(
                DstAssetTableKind.PrefabAssets,
                "direct",
                open.Line,
                open.Column,
                close.Line,
                close.Column,
                2,
                lastEnd.Line,
                lastEnd.Column + "\"anim/b.zip\")".Length,
                true,
                "    "
            ),
            table
        );
    }

    [Fact]
    public void ALocalBoundTable_IsFoundThroughThePrefabArgument_AndAMissingTrailingCommaIsReported()
    {
        const string text =
            "local assets = {\n\tAsset(\"ANIM\", \"anim/a.zip\") -- last, entry\n}\nlocal function fn() end\nreturn Prefab(\"viaLocal\", fn, assets)";
        var table = Assert.Single(Collect(text).AssetTables);
        Assert.Equal(DstAssetTableKind.PrefabAssets, table.Kind);
        Assert.Equal("viaLocal", table.PrefabName);
        Assert.Equal(1, table.EntryCount);
        Assert.False(table.LastEntryHasComma);
        Assert.Equal("\t", table.EntryIndent);
        Assert.Equal((1, "\tAsset(\"ANIM\", \"anim/a.zip\")".Length), (table.LastEntryEndLine, table.LastEntryEndColumn));
        Assert.Equal((0, "local assets = ".Length), (table.OpenLine, table.OpenColumn));
        Assert.Equal((2, 0), (table.CloseLine, table.CloseColumn));
    }

    [Fact]
    public void ASemicolonAfterTheLastEntry_CountsAsItsSeparator()
    {
        const string text = """
            local assets = { Asset("ANIM", "anim/a.zip"); }
            return Prefab("semi", fn, assets)
            """;
        var table = Assert.Single(Collect(text).AssetTables);
        Assert.True(table.LastEntryHasComma);
        Assert.Equal("", table.EntryIndent);
    }

    [Fact]
    public void AnEmptyTable_HasNoLastEntry()
    {
        const string text = """
            local assets = {}
            return Prefab("empty", fn, assets)
            """;
        var table = Assert.Single(Collect(text).AssetTables);
        Assert.Equal(0, table.EntryCount);
        Assert.Equal((-1, -1), (table.LastEntryEndLine, table.LastEntryEndColumn));
        Assert.False(table.LastEntryHasComma);
        Assert.Null(table.EntryIndent);
        Assert.Equal((0, "local assets = ".Length), (table.OpenLine, table.OpenColumn));
        Assert.Equal((0, "local assets = {".Length), (table.CloseLine, table.CloseColumn));
    }

    [Fact]
    public void PrefabTables_OneSharedTableIsListedOnce_UnderTheFirstPrefab_AndTablesFollowSourceOrder()
    {
        const string text = """
            local shared = { Asset("ANIM", "anim/s.zip") }
            local own = { Asset("ANIM", "anim/o.zip") }
            local function a() end
            local function b() end
            return Prefab("first", a, shared), Prefab("second", b, shared), Prefab("third", b, own)
            """;
        var tables = Collect(text).AssetTables;
        Assert.Equal(new string?[] { "first", "third" }, tables.Select(t => t.PrefabName));
        Assert.True(tables[0].OpenLine < tables[1].OpenLine);
    }

    [Fact]
    public void PrefabTables_AreOnlyFoundForLiteralTables_BoundBeforeThePrefabCall()
    {
        const string text = """
            local made = MakeAssets()
            local function a() end
            local x = Prefab("calls", a, made)
            local y = Prefab("inline", a, MakeAssets())
            local z = Prefab("late", a, later)
            local later = { Asset("ANIM", "anim/l.zip") }
            local two = { Asset("ANIM", "anim/1.zip") }
            local two = { Asset("ANIM", "anim/2.zip") }
            local w = Prefab("nearest", a, two)
            """;
        var table = Assert.Single(Collect(text).AssetTables);
        Assert.Equal("nearest", table.PrefabName);
        Assert.Equal(7, table.OpenLine);
    }

    [Fact]
    public void ATopLevelAssetsLiteral_IsTheModmainCandidate()
    {
        const string text = """
            PrefabFiles = { "a" }
            Assets = {
                Asset("ANIM", "anim/a.zip"),
                Asset("ATLAS", "images/a.xml");
            }
            """;
        var facts = Collect(text);
        var table = Assert.Single(facts.AssetTables);
        Assert.Equal(DstAssetTableKind.ModmainAssets, table.Kind);
        Assert.Null(table.PrefabName);
        Assert.Equal(2, table.EntryCount);
        Assert.True(table.LastEntryHasComma);
        Assert.Equal("    ", table.EntryIndent);
        Assert.Equal((1, "Assets = ".Length), (table.OpenLine, table.OpenColumn));
        Assert.Equal((4, 0), (table.CloseLine, table.CloseColumn));
        Assert.False(facts.AssignsAssetsNonLiterally);
    }

    [Theory]
    [InlineData("Assets = {}\nAssets = Assets or {}", 1)]
    [InlineData("Assets = Assets or {}", 0)]
    [InlineData("Assets = assets", 0)]
    [InlineData("function setup()\n  Assets = {}\nend", 0)]
    [InlineData("if x then\n  Assets = {}\nend", 0)]
    [InlineData("Assets = {}\nAssets = {}", 1)]
    public void AnyOtherAssignmentToAssets_IsReported(string text, int tables)
    {
        var facts = Collect(text);
        Assert.True(facts.AssignsAssetsNonLiterally);
        Assert.Equal(tables, facts.AssetTables.Count);
    }

    [Theory]
    [InlineData("local Assets = {}")]
    [InlineData("Assets = {}\ntable.insert(Assets, Asset(\"ANIM\", \"anim/x.zip\"))")]
    [InlineData("Assets = {}\nAssets[#Assets + 1] = Asset(\"ANIM\", \"anim/x.zip\")")]
    [InlineData("MyAssets = Assets")]
    public void UsingAssetsWithoutReassigningIt_IsNotReported(string text)
    {
        Assert.False(Collect(text).AssignsAssetsNonLiterally);
    }

    [Fact]
    public void AtlasRegistrationCalls_AreReferences_WithTheirLiteralPathAndRange()
    {
        const string text = """
            AddMinimapAtlas("images/map_icons/myhat.xml")
            RegisterInventoryItemAtlas("images/inventoryimages/myhat.xml", "myhat.tex")
            GLOBAL.RegisterScrapbookIconAtlas("images\\scrap.xml", "x")
            env.AddMinimapAtlas("images/b.xml")
            AddMinimapAtlas(path)
            AddMinimapAtlas("")
            """;
        var references = Collect(text).References;
        Assert.Equal(4, references.Count);
        (string Call, string Path, string Literal)[] expected =
        [
            ("AddMinimapAtlas", "images/map_icons/myhat.xml", "\"images/map_icons/myhat.xml\""),
            ("RegisterInventoryItemAtlas", "images/inventoryimages/myhat.xml", "\"images/inventoryimages/myhat.xml\""),
            ("RegisterScrapbookIconAtlas", "images/scrap.xml", "\"images\\\\scrap.xml\""),
            ("AddMinimapAtlas", "images/b.xml", "\"images/b.xml\""),
        ];
        for (int i = 0; i < 4; i++)
        {
            var (line, column) = Pos(text, expected[i].Literal);
            Assert.Equal(
                new DstAssetReference(expected[i].Call, expected[i].Path, line, column, column + expected[i].Literal.Length),
                references[i]
            );
        }
    }

    [Fact]
    public void BanksAndBuilds_AreTheLiteralAnimStateArguments_InSourceOrder_WithoutRepeats()
    {
        const string text = """
            local function fn()
                inst.AnimState:SetBank("myhat")
                inst.AnimState:SetBuild("myhat_skin")
                self.inst.AnimState:SetBank("other")
                AnimState:SetBuild("plain")
                inst.AnimState:SetBank("myhat")
                inst.AnimState:SetBuild(build)
                inst.Other:SetBank("no")
                inst.AnimState:PlayAnimation("idle")
            end
            """;
        var facts = Collect(text);
        Assert.Equal(new[] { "myhat", "other" }, facts.Banks);
        Assert.Equal(new[] { "myhat_skin", "plain" }, facts.Builds);
    }

    [Fact]
    public void PathLiterals_AreTheOtherStringsShapedLikeAModAssetPath()
    {
        const string text = """
            local wormhole_tex = "images/wormholes.tex"
            local skins = { "anim/skin_a.zip", "/anim\\skin_b.zip", "ANIM/skin_a.zip" }
            local label = "Wormhole"
            local nofolder = "hat.tex"
            local code = "scripts/foo.lua"
            Asset("IMAGE", "images/declared.tex")
            AddMinimapAtlas("images/map_icons/myhat.xml")
            Use("SOUND/Theme.FEV")
            """;
        Assert.Equal(
            new[] { "images/wormholes.tex", "anim/skin_a.zip", "anim/skin_b.zip", "SOUND/Theme.FEV" },
            Collect(text).PathLiterals
        );
    }

    [Theory]
    [InlineData("icon_atlas = \"modicon.xml\"\nicon = \"modicon.tex\"", new[] { "modicon.xml", "modicon.tex" })]
    [InlineData(
        "icon_atlas = \"images/ui/modicon.xml\"\nicon = \"modicon.tex\"",
        new[] { "images/ui/modicon.xml", "images/ui/modicon.tex" }
    )]
    [InlineData(
        "icon = \"modicon.tex\"\nicon_atlas = \"images\\\\modicon.xml\"",
        new[] { "images/modicon.xml", "images/modicon.tex" }
    )]
    [InlineData("icon_atlas = \"modicon.xml\"", new[] { "modicon.xml" })]
    [InlineData("icon = \"modicon.tex\"", new[] { "modicon.tex" })]
    [InlineData("icon_atlas = ICON\nname = \"x\"", new string[0])]
    [InlineData("name = \"x\"", new string[0])]
    public void ModInfoIconPaths_AreTheLiteralIconFields(string modinfo, string[] expected)
    {
        Assert.Equal(expected, DstAssetDeclarations.ModInfoIconPaths(LuaParsedText.Parse(modinfo)));
    }

    [Theory]
    [InlineData("images/inventoryimages/*.xml", "images/inventoryimages/hat.xml", true)]
    [InlineData("*x.xml", "images/x.xml", true)]
    [InlineData("*x.xml", "x.xml", true)]
    [InlineData("anim/*.zip", "anim/sub/dir/a.zip", true)]
    [InlineData("anim/*.zip", "anim/a.tex", false)]
    [InlineData("anim/*.zip", "anim/a.zip.bak", false)]
    [InlineData("ANIM/*.ZIP", "anim/a.zip", true)]
    [InlineData("anim/a.zip", "anim/A.zip", true)]
    [InlineData("anim/a.zip", "anim/b.zip", false)]
    [InlineData("*", "anything/at/all", true)]
    [InlineData("a*b*c", "aXXbYYc", true)]
    [InlineData("a*b*c", "aXXbYY", false)]
    [InlineData("*x*", "images/xylo.png", true)]
    [InlineData("*.xml", "a.xml/b", false)]
    [InlineData("a**b", "ab", true)]
    public void PatternMatches_IsAWholeStringWildcard_AcrossSlashes_IgnoringCase(string pattern, string path, bool expected)
    {
        Assert.Equal(expected, DstAssetDeclarations.PatternMatches(pattern, path));
    }

    [Theory]
    [InlineData("INV_IMAGE", "myhat", true)]
    [InlineData("MINIMAP_IMAGE", "myhat", true)]
    [InlineData("PKGREF", "anim/dynamic/x.dyn", true)]
    [InlineData("PKGREF", "anim/dynamic/x.DYN", true)]
    [InlineData("PKGREF", "sound/x.fev", false)]
    [InlineData("ANIM", "anim/x.dyn", false)]
    [InlineData("inv_image", "myhat", false)]
    public void IsNameOnly_IsTheTypesThatAreNamesNotFiles(string type, string path, bool expected)
    {
        Assert.Equal(expected, DstAssetDeclarations.IsNameOnly(type, path));
    }

    [Theory]
    [InlineData("SOUND", "anything", true)]
    [InlineData("SOUNDPACKAGE", "sound/x.fev", true)]
    [InlineData("PKGREF", "sound/x.fev", true)]
    [InlineData("FILE", "sound/x.fsb", true)]
    [InlineData("FILE", "movies/x.ogv", true)]
    [InlineData("PKGREF", "anim/x.dyn", false)]
    [InlineData("ANIM", "anim/x.zip", false)]
    [InlineData("IMAGE", "images/x.tex", false)]
    public void IsSoundAsset_IsWhatADedicatedServerSkips(string type, string path, bool expected)
    {
        Assert.Equal(expected, DstAssetDeclarations.IsSoundAsset(type, path));
    }

    [Fact]
    public void TheCollectedFacts_CannotBeChangedThroughTheirLists()
    {
        var facts = Collect(
            """
            Assets = { Asset("ANIM", "anim/a.zip") }
            AddMinimapAtlas("images/map.xml")
            inst.AnimState:SetBank("bank")
            inst.AnimState:SetBuild("build")
            local t = "images/x.tex"
            """
        );
        IList<string>[] strings = [(IList<string>)facts.Banks, (IList<string>)facts.Builds, (IList<string>)facts.PathLiterals];
        foreach (var list in strings)
        {
            Assert.Single(list);
            Assert.Throws<NotSupportedException>(() => list.Add("x"));
            Assert.Throws<NotSupportedException>(() => list[0] = "x");
        }
        var references = (IList<DstAssetReference>)facts.References;
        Assert.Throws<NotSupportedException>(() => references[0] = references[0] with { Path = "x" });
        var assets = (IList<DstAssetDeclaration>)facts.Assets;
        Assert.Throws<NotSupportedException>(() => assets[0] = assets[0] with { Path = "x" });
        var tables = (IList<DstAssetTable>)facts.AssetTables;
        Assert.Throws<NotSupportedException>(() => tables[0] = tables[0] with { EntryCount = 9 });
    }

    [Fact]
    public void KnownTypes_AreTheThirteenTypesTheCorporaUse_AndCaseSensitive()
    {
        Assert.Equal(
            new[]
            {
                "ANIM",
                "ATLAS",
                "ATLAS_BUILD",
                "DYNAMIC_ANIM",
                "FILE",
                "IMAGE",
                "INV_IMAGE",
                "MINIMAP_IMAGE",
                "PKGREF",
                "SCRIPT",
                "SHADER",
                "SOUND",
                "SOUNDPACKAGE",
            }.Order(StringComparer.Ordinal),
            DstAssetDeclarations.KnownTypes.Order(StringComparer.Ordinal)
        );
        Assert.DoesNotContain("anim", DstAssetDeclarations.KnownTypes);
        Assert.DoesNotContain("SOOUNDPACKAGE", DstAssetDeclarations.KnownTypes);
    }
}
