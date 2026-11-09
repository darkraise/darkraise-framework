namespace Darkraise.Tests.Games.DontStarve.Lua;

using Darkraise.Games.DontStarve.Lua;

public class DstAssetManifestTests
{
    // One in-memory mod: Lua texts, the M6 asset files (on-disk spelling, write time), the game's files, and the
    // answers the IO-backed delegates would give.
    private sealed class Mod
    {
        public List<(string File, string Lua)> Lua { get; } = [];

        public List<(string Path, long Ticks)> Files { get; } = [];

        public HashSet<string> Game { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<string> Icons { get; } = [];

        public Dictionary<string, DstAtlasTexture> Atlases { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, string> ZipFailures { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, DstScmlSource> Scml { get; } = new(StringComparer.OrdinalIgnoreCase);

        public string? UnknownCause { get; set; }

        public List<string> ZipFailureAsked { get; } = [];

        public Mod WithLua(string file, string lua)
        {
            Lua.Add((file, lua));
            return this;
        }

        public Mod WithFiles(params string[] paths)
        {
            foreach (string path in paths)
                Files.Add((path, 100));
            return this;
        }

        private DstAssetResolution Resolve(string type, string path)
        {
            if (DstAssetDeclarations.IsNameOnly(type, path))
                return new DstAssetResolution(DstAssetLocation.NameOnly, null);
            string bare = path.StartsWith('/') ? path[1..] : path;
            if (Files.Any(f => string.Equals(f.Path, bare, StringComparison.OrdinalIgnoreCase)))
                return new DstAssetResolution(DstAssetLocation.Mod, null);
            if (Game.Contains(bare))
                return new DstAssetResolution(DstAssetLocation.Game, null);
            return UnknownCause is null
                ? new DstAssetResolution(DstAssetLocation.Missing, null)
                : new DstAssetResolution(DstAssetLocation.Unknown, UnknownCause);
        }

        public DstManifest Build() =>
            DstAssetManifest.Build(
                new DstManifestInput(
                    Lua.Select(l => new DstManifestLuaFile(l.File, DstAssetDeclarations.Collect(LuaParsedText.Parse(l.Lua))))
                        .ToList(),
                    Files.Select(f => new DstManifestAssetFile(f.Path, f.Ticks)).ToList(),
                    Icons,
                    Resolve,
                    xml => Atlases.TryGetValue(xml, out var texture) ? texture : new DstAtlasTexture(null, null),
                    zip =>
                    {
                        ZipFailureAsked.Add(zip);
                        return ZipFailures.GetValueOrDefault(zip);
                    },
                    zip => Scml.GetValueOrDefault(zip)
                )
            );
    }

    private static string Text(DstManifestRow row) =>
        $"{row.Group}/{row.Severity} {row.Type ?? "-"} {row.Path} @{row.DeclaredIn ?? "-"}:{row.Line} {row.Location?.ToString() ?? "-"} | {row.Reason}";

    private static string[] Texts(DstManifest manifest) => manifest.Rows.Select(Text).ToArray();

    [Fact]
    public void A1_DeclaredFilesInTheModOrTheGame_AreOk_AMissingOneIsMissing_AnUndeclaredZipIsUnused()
    {
        var mod = new Mod().WithFiles("anim/a.zip", "anim/spare.zip");
        mod.Game.Add("anim/vanilla.zip");
        mod.WithLua(
            "modmain.lua",
            """
            Assets = {
                Asset("ANIM", "anim/a.zip"),
                Asset("ANIM", "anim/gone.zip"),
                Asset("ANIM", "anim/vanilla.zip"),
            }
            """
        );
        Assert.Equal(
            new[]
            {
                "Missing/Error ANIM anim/gone.zip @modmain.lua:2 Missing | The game stops loading with \"Could not find an asset matching anim/gone.zip\" when this loads.",
                "Unused/Info ANIM anim/spare.zip @-:-1 Mod | not declared",
                "Ok/None ANIM anim/a.zip @modmain.lua:1 Mod | In this mod",
                "Ok/None ANIM anim/vanilla.zip @modmain.lua:3 Game | Game file",
            },
            Texts(mod.Build())
        );
    }

    [Theory]
    [InlineData("modmain.lua", "print(\"nothing declared here\")")]
    [InlineData("scripts/prefabs/hat.lua", "local x = 1")]
    public void NoDeclarationsRead_IsTrue_WhenNoLuaFileOutsideModinfoHoldsAnAssetFact(string file, string lua)
    {
        var manifest = new Mod().WithFiles("anim/spare.zip").WithLua(file, lua).Build();
        Assert.True(manifest.NoDeclarationsRead);
        Assert.Contains(manifest.Rows, r => r.Group == DstManifestGroup.Unused && r.Path == "anim/spare.zip");
    }

    [Fact]
    public void NoDeclarationsRead_IsTrue_WhenThereAreNoLuaFilesAtAll()
    {
        Assert.True(new Mod().WithFiles("anim/spare.zip").Build().NoDeclarationsRead);
    }

    [Theory]
    [InlineData("modinfo.lua")]
    [InlineData("MODINFO.LUA")]
    public void TheRootModinfo_IsLeftOutOfTheRule(string modinfo)
    {
        var manifest = new Mod()
            .WithLua(modinfo, "Asset(\"ANIM\", \"anim/a.zip\")")
            .WithLua("modmain.lua", "local x = 1")
            .Build();
        Assert.True(manifest.NoDeclarationsRead);
    }

    [Fact]
    public void AModinfoInAFolder_IsNotTheRootModinfo()
    {
        var manifest = new Mod().WithLua("scripts/modinfo.lua", "Asset(\"ANIM\", \"anim/a.zip\")").Build();
        Assert.False(manifest.NoDeclarationsRead);
    }

    [Theory]
    [InlineData("Asset(\"ANIM\", \"anim/a.zip\")")]
    [InlineData("Asset(\"FILE\", GetPath())")]
    [InlineData("local name = \"x\"\nAsset(\"FILE\", \"sound/\" .. name .. \".fev\")")]
    [InlineData("AddMinimapAtlas(\"images/map.xml\")")]
    [InlineData("Assets = {}")]
    [InlineData("Assets = GetAssets()")]
    public void NoDeclarationsRead_IsFalse_WhenAFileHoldsADeclarationARegistrationOrAComputedPattern(string lua)
    {
        var manifest = new Mod().WithFiles("anim/spare.zip").WithLua("modmain.lua", lua).Build();
        Assert.False(manifest.NoDeclarationsRead);
    }

    [Theory]
    [InlineData("SOUND", "sound/gone.fsb")]
    [InlineData("SOUNDPACKAGE", "sound/gone.fev")]
    [InlineData("FILE", "movies/gone.ogv")]
    public void AMissingSoundAsset_SaysClientsStopLoadingAndServersSkipIt(string type, string path)
    {
        var mod = new Mod().WithLua("modmain.lua", $"Asset(\"{type}\", \"{path}\")");
        var row = Assert.Single(mod.Build().Rows);
        Assert.Equal(DstManifestGroup.Missing, row.Group);
        Assert.Equal(
            $"Clients stop loading with \"Could not find an asset matching {path}\"; dedicated servers skip sound assets.",
            row.Reason
        );
    }

    [Fact]
    public void NamesAndUnprobedPaths_AreOk_WithTheirReason()
    {
        var mod = new Mod { UnknownCause = "no install" }.WithFiles("anim/dynamic/myhat_skin.dyn");
        mod.WithLua(
            "modmain.lua",
            """
            Asset("INV_IMAGE", "myhat")
            Asset("MINIMAP_IMAGE", "myhat")
            Asset("PKGREF", "anim/dynamic/myhat_skin.dyn")
            Asset("ANIM", "anim/elsewhere.zip")
            """
        );
        Assert.Equal(
            new[]
            {
                "Ok/None PKGREF anim/dynamic/myhat_skin.dyn @modmain.lua:2 NameOnly | Name, not a file",
                "Ok/None ANIM anim/elsewhere.zip @modmain.lua:3 Unknown | Game not checked (no install)",
                "Ok/None INV_IMAGE myhat @modmain.lua:0 NameOnly | Name, not a file",
                "Ok/None MINIMAP_IMAGE myhat @modmain.lua:1 NameOnly | Name, not a file",
            },
            Texts(mod.Build())
        );
    }

    [Theory]
    [InlineData("SOUND", "sound/myhat.fev", "SOUND expects a .fsb file.")]
    [InlineData("SOUNDPACKAGE", "sound/myhat.fsb", "SOUNDPACKAGE expects a .fev file.")]
    [InlineData("ANIM", "anim/myhat.tex", "ANIM expects a .zip file.")]
    [InlineData("DYNAMIC_ANIM", "anim/dynamic/myhat.xml", "DYNAMIC_ANIM expects a .zip file.")]
    [InlineData("ATLAS", "images/myhat.tex", "ATLAS expects a .xml file.")]
    [InlineData("ATLAS_BUILD", "images/myhat.zip", "ATLAS_BUILD expects a .xml file.")]
    [InlineData("IMAGE", "images/myhat.xml", "IMAGE expects a .tex file.")]
    [InlineData("SHADER", "shaders/myhat.fx", "SHADER expects a .ksh file.")]
    [InlineData("ANIM", "anim/MYHAT.ZIP", null)]
    [InlineData("ATLAS", "images/myhat.xml", null)]
    [InlineData("FILE", "anything.bin", null)]
    [InlineData("PKGREF", "anything.bin", null)]
    [InlineData("SCRIPT", "scripts/myhat.lua", null)]
    public void M7_Case1_TheExtensionMustFitTheType(string type, string path, string? reason)
    {
        var mod = new Mod().WithFiles(path).WithLua("modmain.lua", $"Asset(\"{type}\", \"{path}\")");
        var row = Assert.Single(mod.Build().Rows);
        if (reason is null)
        {
            Assert.Equal((DstManifestGroup.Ok, "In this mod"), (row.Group, row.Reason));
            return;
        }
        Assert.Equal((DstManifestGroup.Mismatched, DstManifestSeverity.Warning, reason), (row.Group, row.Severity, row.Reason));
    }

    [Fact]
    public void M7_Case2_AnUnknownType_IsMismatched_AndItsPathIsStillResolved()
    {
        var mod = new Mod().WithFiles("sound/myhat.fev");
        mod.WithLua(
            "modmain.lua",
            """
            Asset("SOOUNDPACKAGE", "sound/myhat.fev")
            Asset("anim", "anim/gone.zip")
            """
        );
        Assert.Equal(
            new[]
            {
                "Missing/Error anim anim/gone.zip @modmain.lua:1 Missing | The game stops loading with \"Could not find an asset matching anim/gone.zip\" when this loads.",
                "Mismatched/Warning anim anim/gone.zip @modmain.lua:1 Missing | Unknown asset type anim; the game may ignore this asset",
                "Mismatched/Warning SOOUNDPACKAGE sound/myhat.fev @modmain.lua:0 Mod | Unknown asset type SOOUNDPACKAGE; the game may ignore this asset",
            },
            Texts(mod.Build())
        );
    }

    [Fact]
    public void M7_Case3_AnAtlasWhoseTextureIsNowhere_IsMismatched_AndATextureInTheGameIsFine()
    {
        var mod = new Mod().WithFiles("images/noatlas.xml", "images/ingame.xml");
        mod.Game.Add("images/ingame.tex");
        mod.Atlases["images/noatlas.xml"] = new DstAtlasTexture("images/noatlas.tex", null);
        mod.Atlases["images/ingame.xml"] = new DstAtlasTexture("images/ingame.tex", null);
        mod.WithLua(
            "modmain.lua",
            """
            Asset("ATLAS", "images/noatlas.xml")
            Asset("ATLAS", "images/ingame.xml")
            """
        );
        Assert.Equal(
            new[]
            {
                "Mismatched/Warning ATLAS images/noatlas.xml @modmain.lua:0 Mod | The atlas names images/noatlas.tex, which is not in this mod or the game.",
                "Ok/None ATLAS images/ingame.xml @modmain.lua:1 Mod | In this mod",
            },
            Texts(mod.Build())
        );
    }

    [Fact]
    public void AnAtlasXmlThatCannotBeRead_IsMismatchedWithTheParsersReason()
    {
        var mod = new Mod().WithFiles("images/bad.xml");
        mod.Atlases["images/bad.xml"] = new DstAtlasTexture(null, "unexpected end of file");
        mod.WithLua("modmain.lua", "Asset(\"ATLAS\", \"images/bad.xml\")");
        var row = Assert.Single(mod.Build().Rows);
        Assert.Equal(
            (DstManifestGroup.Mismatched, "Atlas XML could not be read: unexpected end of file"),
            (row.Group, row.Reason)
        );
    }

    [Fact]
    public void M7_Case4_ALetterCaseDifferenceFromTheFileInTheMod_IsMismatched_ButNotForGameFiles()
    {
        var mod = new Mod().WithFiles("images/inventoryimages/myhat.xml", "images/inventoryimages/myhat.tex");
        mod.Game.Add("anim/vanilla.zip");
        mod.Atlases["images/inventoryimages/myhat.xml"] = new DstAtlasTexture("images/inventoryimages/myhat.tex", null);
        mod.WithLua(
            "scripts/prefabs/myhat.lua",
            """
            local assets = {
                Asset("ATLAS", "images/inventoryimages/MyHat.xml"),
                Asset("ANIM", "anim/Vanilla.zip"),
            }
            """
        );
        Assert.Equal(
            new[]
            {
                "Mismatched/Warning ATLAS images/inventoryimages/MyHat.xml @scripts/prefabs/myhat.lua:1 Mod | Letter case differs from images/inventoryimages/myhat.xml; fails on a Linux dedicated server",
                "Ok/None ANIM anim/Vanilla.zip @scripts/prefabs/myhat.lua:2 Game | Game file",
                "Ok/None - images/inventoryimages/myhat.tex @scripts/prefabs/myhat.lua:1 Mod | Used by atlas images/inventoryimages/myhat.xml",
            },
            Texts(mod.Build())
        );
    }

    [Fact]
    public void ALeadingSlashAndBackslashes_StillReachTheFileInTheMod()
    {
        var mod = new Mod().WithFiles("anim/a.zip", "images/x.tex");
        mod.WithLua(
            "modmain.lua",
            """
            Asset("ANIM", "/anim/a.zip")
            Asset("IMAGE", "images\\x.tex")
            """
        );
        Assert.Equal(
            new[]
            {
                "Ok/None ANIM /anim/a.zip @modmain.lua:0 Mod | In this mod",
                "Ok/None IMAGE images/x.tex @modmain.lua:1 Mod | In this mod",
            },
            Texts(mod.Build())
        );
    }

    [Fact]
    public void M7_Cases5And6_AnUnreadableZipAndAZipEditedAfterItsScml_AreMismatched_ForZipsInTheModOnly()
    {
        var mod = new Mod();
        mod.Files.Add(("anim/broken.zip", 100));
        mod.Files.Add(("anim/scmlhat.zip", 200));
        mod.Files.Add(("anim/fresh.zip", 100));
        mod.Files.Add(("anim/same.zip", 100));
        mod.Game.Add("anim/vanilla.zip");
        mod.ZipFailures["anim/broken.zip"] = "not a zip file";
        mod.Scml["anim/scmlhat.zip"] = new DstScmlSource("exported/scmlhat/scmlhat.scml", 100);
        mod.Scml["anim/fresh.zip"] = new DstScmlSource("exported/fresh/fresh.scml", 200);
        mod.Scml["anim/same.zip"] = new DstScmlSource("exported/same/same.scml", 100);
        mod.WithLua(
            "scripts/prefabs/myhat.lua",
            """
            local assets = {
                Asset("ANIM", "anim/broken.zip"),
                Asset("ANIM", "anim/scmlhat.zip"),
                Asset("ANIM", "anim/fresh.zip"),
                Asset("ANIM", "anim/same.zip"),
                Asset("ANIM", "anim/vanilla.zip"),
            }
            """
        );
        Assert.Equal(
            new[]
            {
                "Mismatched/Warning ANIM anim/broken.zip @scripts/prefabs/myhat.lua:1 Mod | The animation index could not read this zip: not a zip file",
                "Mismatched/Warning ANIM anim/scmlhat.zip @scripts/prefabs/myhat.lua:2 Mod | Edited after exported/scmlhat/scmlhat.scml; saving the SCML rebuilds this zip and drops those edits.",
                "Ok/None ANIM anim/fresh.zip @scripts/prefabs/myhat.lua:3 Mod | In this mod",
                "Ok/None ANIM anim/same.zip @scripts/prefabs/myhat.lua:4 Mod | In this mod",
                "Ok/None ANIM anim/vanilla.zip @scripts/prefabs/myhat.lua:5 Game | Game file",
            },
            Texts(mod.Build())
        );
        Assert.DoesNotContain("anim/vanilla.zip", mod.ZipFailureAsked);
    }

    [Fact]
    public void A3_FilesAComputedPathMatches_AreNeverUnused_AndTheirAtlasTexturesAreUsedThroughThem()
    {
        var mod = new Mod().WithFiles("images/inventoryimages/hat.xml", "images/inventoryimages/hat.tex");
        mod.Atlases["images/inventoryimages/hat.xml"] = new DstAtlasTexture("images/inventoryimages/hat.tex", null);
        mod.WithLua("modmain.lua", "Asset(\"ATLAS\", \"images/inventoryimages/\"..name..\".xml\")");
        var manifest = mod.Build();
        Assert.Equal(
            new[]
            {
                "Computed/None ATLAS images/inventoryimages/*.xml @modmain.lua:0 - | matches 1 file",
                "Ok/None - images/inventoryimages/hat.tex @modmain.lua:0 Mod | Used by atlas images/inventoryimages/hat.xml",
            },
            Texts(manifest)
        );
        Assert.Equal(1, manifest.Rows[0].Matches);
        Assert.DoesNotContain(manifest.Rows, r => r.Group == DstManifestGroup.Unused);
    }

    [Fact]
    public void AComputedPathWithALeadingSlash_MatchesTheFilesItsBareFormNames()
    {
        var mod = new Mod().WithFiles("images/inv/hat.xml", "images/inv/hat.tex");
        mod.Atlases["images/inv/hat.xml"] = new DstAtlasTexture("images/inv/hat.tex", null);
        mod.WithLua("modmain.lua", "Asset(\"ATLAS\", \"/images/inv/\"..name..\".xml\")");
        var manifest = mod.Build();
        Assert.Equal(
            new[]
            {
                "Computed/None ATLAS /images/inv/*.xml @modmain.lua:0 - | matches 1 file",
                "Ok/None - images/inv/hat.tex @modmain.lua:0 Mod | Used by atlas images/inv/hat.xml",
            },
            Texts(manifest)
        );
        Assert.DoesNotContain(manifest.Rows, r => r.Group == DstManifestGroup.Unused);
    }

    [Fact]
    public void TwoAtlasesNamingOneTexture_GiveItOneUsedByAtlasRow_EvenWhenTheFirstHasNoSite()
    {
        var mod = new Mod().WithFiles("images/a.xml", "images/b.xml", "images/shared.tex");
        mod.Atlases["images/a.xml"] = new DstAtlasTexture("images/shared.tex", null);
        mod.Atlases["images/b.xml"] = new DstAtlasTexture("images/shared.tex", null);
        mod.WithLua(
            "modmain.lua",
            """
            local first = "images/a.xml"
            Asset("ATLAS", "images/b.xml")
            """
        );
        Assert.Equal(
            new[]
            {
                "Ok/None ATLAS images/b.xml @modmain.lua:1 Mod | In this mod",
                "Ok/None - images/shared.tex @modmain.lua:1 Mod | Used by atlas images/b.xml",
            },
            Texts(mod.Build())
        );

        var both = new Mod().WithFiles("images/a.xml", "images/b.xml", "images/shared.tex");
        both.Atlases["images/a.xml"] = new DstAtlasTexture("images/shared.tex", null);
        both.Atlases["images/b.xml"] = new DstAtlasTexture("images/shared.tex", null);
        both.WithLua(
            "modmain.lua",
            """
            Asset("ATLAS", "images/b.xml")
            Asset("ATLAS", "images/a.xml")
            """
        );
        Assert.Single(both.Build().Rows, r => r.Path == "images/shared.tex");
    }

    [Theory]
    [InlineData(0, "matches 0 files")]
    [InlineData(2, "matches 2 files")]
    public void AComputedRow_CountsTheFilesItsPatternMatches(int count, string reason)
    {
        var mod = new Mod();
        for (int i = 0; i < count; i++)
            mod.WithFiles($"images/x{i}.tex");
        mod.WithLua("modmain.lua", "Asset(\"IMAGE\", \"images/x\"..i..\".tex\")");
        var row = mod.Build().Rows.First(r => r.Group == DstManifestGroup.Computed);
        Assert.Equal((reason, count, "images/x*.tex"), (row.Reason, row.Matches, row.Path));
    }

    [Fact]
    public void APathBuiltInCode_IsComputedWithoutAPath_AndMatchesNothing()
    {
        var mod = new Mod().WithFiles("images/x.tex");
        mod.WithLua("modmain.lua", "Asset(\"IMAGE\", GroundImage(name))");
        Assert.Equal(
            new[]
            {
                "Unused/Info IMAGE images/x.tex @-:-1 Mod | not declared",
                "Computed/None IMAGE  @modmain.lua:0 - | path built in code",
            },
            Texts(mod.Build())
        );
    }

    [Fact]
    public void A18_FilesNamedByModinfoOrAnAtlasRegistrationCall_AreOkWithWhoNamedThem_NeverUnused()
    {
        var mod = new Mod().WithFiles(
            "modicon.xml",
            "modicon.tex",
            "images/map_icons/myhat.xml",
            "images/map_icons/myhat.tex",
            "images/hat.xml",
            "images/hat.tex"
        );
        mod.Icons.AddRange(["modicon.xml", "modicon.tex"]);
        mod.Atlases["modicon.xml"] = new DstAtlasTexture("modicon.tex", null);
        mod.Atlases["images/map_icons/myhat.xml"] = new DstAtlasTexture("images/map_icons/myhat.tex", null);
        mod.Atlases["images/hat.xml"] = new DstAtlasTexture("images/hat.tex", null);
        mod.WithLua(
            "modmain.lua",
            """
            local x = 1
            AddMinimapAtlas("images/map_icons/myhat.xml")
            """
        );
        Assert.Equal(
            new[]
            {
                "Unused/Info IMAGE images/hat.tex @-:-1 Mod | not declared",
                "Unused/Info ATLAS images/hat.xml @-:-1 Mod | not declared",
                "Ok/None - images/map_icons/myhat.tex @modmain.lua:1 Mod | Used by atlas images/map_icons/myhat.xml",
                "Ok/None - images/map_icons/myhat.xml @modmain.lua:1 Mod | Named by AddMinimapAtlas in modmain.lua:2",
                "Ok/None - modicon.tex @modinfo.lua:0 Mod | Named by modinfo.lua",
                "Ok/None - modicon.xml @modinfo.lua:0 Mod | Named by modinfo.lua",
            },
            Texts(mod.Build())
        );
    }

    [Fact]
    public void AFileNamedOnlyByAPathLikeString_IsNeverUnusedAndHasNoRow()
    {
        var mod = new Mod().WithFiles("images/wormholes.tex", "images/spare.tex", "images/ui/frame.xml", "images/ui/frame.tex");
        mod.Atlases["images/ui/frame.xml"] = new DstAtlasTexture("images/ui/frame.tex", null);
        mod.WithLua(
            "modmain.lua",
            """
            local wormhole_tex = "IMAGES/wormholes.tex"
            local frame = "images/ui/frame.xml"
            """
        );
        Assert.Equal(new[] { "Unused/Info IMAGE images/spare.tex @-:-1 Mod | not declared" }, Texts(mod.Build()));
    }

    [Fact]
    public void AFileBothDeclaredAndNamed_HasOnlyItsDeclarationRow()
    {
        var mod = new Mod().WithFiles("images/map_icons/myhat.xml");
        mod.WithLua(
            "modmain.lua",
            """
            Asset("ATLAS", "images/map_icons/myhat.xml")
            AddMinimapAtlas("images/map_icons/myhat.xml")
            """
        );
        Assert.Equal(new[] { "Ok/None ATLAS images/map_icons/myhat.xml @modmain.lua:0 Mod | In this mod" }, Texts(mod.Build()));
    }

    [Fact]
    public void AnUnusedFile_CarriesTheAssetTypeItsExtensionDeclaresAs()
    {
        var mod = new Mod().WithFiles(
            "anim/a.zip",
            "anim/dynamic/b.zip",
            "images/c.xml",
            "images/c.tex",
            "sound/d.fev",
            "sound/e.fsb",
            "shaders/f.ksh",
            "anim/dynamic/g.dyn"
        );
        var types = mod.Build().Rows.ToDictionary(r => r.Path, r => r.Type);
        Assert.Equal(
            new Dictionary<string, string?>
            {
                ["anim/a.zip"] = "ANIM",
                ["anim/dynamic/b.zip"] = "DYNAMIC_ANIM",
                ["images/c.xml"] = "ATLAS",
                ["images/c.tex"] = "IMAGE",
                ["sound/d.fev"] = "SOUNDPACKAGE",
                ["sound/e.fsb"] = "SOUND",
                ["shaders/f.ksh"] = "SHADER",
                ["anim/dynamic/g.dyn"] = "PKGREF",
            }.OrderBy(p => p.Key, StringComparer.Ordinal),
            types.OrderBy(p => p.Key, StringComparer.Ordinal)
        );
    }

    [Fact]
    public void Rows_AreOrderedByGroup_ThenPathIgnoringCase_ThenDeclaringFile_ThenLine()
    {
        var mod = new Mod();
        mod.WithLua("b.lua", "Asset(\"ANIM\", \"anim/Zed.zip\")\nAsset(\"ANIM\", \"anim/zed.zip\")");
        mod.WithLua("a.lua", "Asset(\"ANIM\", \"anim/zed.zip\")\nAsset(\"ANIM\", \"anim/alpha.zip\")");
        Assert.Equal(
            new[] { "anim/alpha.zip a.lua:1", "anim/zed.zip a.lua:0", "anim/Zed.zip b.lua:0", "anim/zed.zip b.lua:1" },
            mod.Build().Rows.Select(r => $"{r.Path} {r.DeclaredIn}:{r.Line}")
        );
    }

    [Fact]
    public void ASeverityFollowsTheGroup_AndAnEmptyModHasNoRows()
    {
        Assert.Empty(new Mod().Build().Rows);
        var mod = new Mod().WithFiles("sound/spare.fsb");
        mod.WithLua(
            "modmain.lua",
            "Asset(\"ANIM\", \"anim/gone.zip\")\nAsset(\"ANIM\", name)\nAsset(\"ANIM\", \"anim/\"..n..\".zip\")"
        );
        Assert.Equal(
            new[]
            {
                (DstManifestGroup.Missing, DstManifestSeverity.Error),
                (DstManifestGroup.Unused, DstManifestSeverity.Info),
                (DstManifestGroup.Computed, DstManifestSeverity.None),
                (DstManifestGroup.Computed, DstManifestSeverity.None),
            },
            mod.Build().Rows.Select(r => (r.Group, r.Severity))
        );
    }
}
