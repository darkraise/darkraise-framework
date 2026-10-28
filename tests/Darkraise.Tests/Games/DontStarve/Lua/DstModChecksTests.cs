namespace Darkraise.Tests.Games.DontStarve.Lua;

using Darkraise.Games.DontStarve.Lua;

public class DstModChecksTests
{
    private const string ModMain = """
        PrefabFiles = {
            "nosuchprefab",
            "myitem",
            "beefalo",
        }

        Assets = {
            Asset("ANIM", "anim/missing.zip"),
            Asset("ANIM", "anim/present.zip"),
            Asset("IMAGE", "images\\icon.tex"),
            Asset("ANIM", "anim/" .. name .. ".zip"),
        }
        """;

    private const string PrefabFile = """
        local assets =
        {
            Asset("ANIM", "anim/myitem.zip"),
        }

        local function fn()
            local inst = CreateEntity()
            local sounds = { Asset("SOUND", "sound/missing.fsb") }
            return inst
        end

        PrefabFiles = { "nosuchprefab" }

        return Prefab("myitem", fn, assets)
        """;

    private const string NamesAndTypes = """
        Assets = {
            Asset("INV_IMAGE", "myhat"),
            Asset("MINIMAP_IMAGE", "myhat"),
            Asset("PKGREF", "anim/dynamic/myhat_skin.dyn"),
            Asset("PKGREF", "sound/myhat.fev"),
            Asset("SOOUNDPACKAGE", "sound/typo.fev"),
            Asset("ANIM", ""),
            Asset(kind, "anim/kind.zip"),
        }
        """;

    private const string AssetBeforePrefabFiles = """
        Assets = { Asset("ANIM", "anim/first.zip") }
        PrefabFiles = { "nosuchprefab" }
        Assets = { Asset("ANIM", "anim/second.zip") }
        """;

    private static Func<string, string, bool>? NoInstall => null;

    private static bool PrefabExists(string module) => module is "prefabs/myitem" or "prefabs/beefalo";

    // A Warning on the first occurrence of `literal` (as written in the source, quotes included).
    private static LuaProblem At(string text, string literal, string message)
    {
        string[] lines = LuaAnalyzer.SplitLines(text);
        int line = Array.FindIndex(lines, l => l.Contains(literal, StringComparison.Ordinal));
        int column = lines[line].IndexOf(literal, StringComparison.Ordinal);
        return new LuaProblem(line, column, column + literal.Length, LuaProblemSeverity.Warning, message);
    }

    [Fact]
    public void A25_PrefabFilesEntryWithNoPrefabModule_IsWarnedOnItsString()
    {
        Assert.Equal(
            new[] { At(ModMain, "\"nosuchprefab\"", "No prefab file prefabs/nosuchprefab.lua in this mod or the game.") },
            DstModChecks.CheckReferences(LuaParsedText.Parse(ModMain), checkPrefabFiles: true, PrefabExists, NoInstall)
        );
    }

    [Fact]
    public void A26_AssetPathFoundNowhere_IsWarnedOnThePath_InModmain()
    {
        var asked = new List<(string Type, string Path)>();
        var problems = DstModChecks.CheckReferences(
            LuaParsedText.Parse(ModMain),
            checkPrefabFiles: false,
            PrefabExists,
            (type, path) =>
            {
                asked.Add((type, path));
                return path is "anim/present.zip" or "images/icon.tex";
            }
        );
        Assert.Equal(
            new[] { At(ModMain, "\"anim/missing.zip\"", "No asset file anim/missing.zip in this mod or the game.") },
            problems
        );
        Assert.Equal(new[] { ("ANIM", "anim/missing.zip"), ("ANIM", "anim/present.zip"), ("IMAGE", "images/icon.tex") }, asked);
    }

    [Fact]
    public void A26_AssetPathFoundNowhere_IsWarnedInAPrefabFile_IncludingInsideFunctions()
    {
        Assert.Equal(
            new[] { At(PrefabFile, "\"sound/missing.fsb\"", "No asset file sound/missing.fsb in this mod or the game.") },
            DstModChecks.CheckReferences(
                LuaParsedText.Parse(PrefabFile),
                checkPrefabFiles: false,
                PrefabExists,
                (_, path) => path == "anim/myitem.zip"
            )
        );
    }

    [Fact]
    public void WithNoInstallKnown_AssetsAreNotChecked()
    {
        Assert.Empty(
            DstModChecks.CheckReferences(LuaParsedText.Parse(PrefabFile), checkPrefabFiles: false, PrefabExists, NoInstall)
        );
    }

    [Fact]
    public void A2_NamesAreNeverAsked_AnUnknownTypeIsStillResolved_AndNonLiteralTypesAndEmptyPathsAreSkipped()
    {
        var asked = new List<(string Type, string Path)>();
        var problems = DstModChecks.CheckReferences(
            LuaParsedText.Parse(NamesAndTypes),
            checkPrefabFiles: false,
            PrefabExists,
            (type, path) =>
            {
                asked.Add((type, path));
                return false;
            }
        );
        Assert.Equal(new[] { ("PKGREF", "sound/myhat.fev"), ("SOOUNDPACKAGE", "sound/typo.fev") }, asked);
        Assert.Equal(
            new[]
            {
                At(NamesAndTypes, "\"sound/myhat.fev\"", "No asset file sound/myhat.fev in this mod or the game."),
                At(NamesAndTypes, "\"sound/typo.fev\"", "No asset file sound/typo.fev in this mod or the game."),
            },
            problems
        );
    }

    [Fact]
    public void Problems_AreInSourceOrder_WhateverKindTheyAre()
    {
        var problems = DstModChecks.CheckReferences(
            LuaParsedText.Parse(AssetBeforePrefabFiles),
            checkPrefabFiles: true,
            PrefabExists,
            (_, _) => false
        );
        Assert.Equal(
            new[]
            {
                At(AssetBeforePrefabFiles, "\"anim/first.zip\"", "No asset file anim/first.zip in this mod or the game."),
                At(
                    AssetBeforePrefabFiles,
                    "\"nosuchprefab\"",
                    "No prefab file prefabs/nosuchprefab.lua in this mod or the game."
                ),
                At(AssetBeforePrefabFiles, "\"anim/second.zip\"", "No asset file anim/second.zip in this mod or the game."),
            },
            problems
        );
    }

    [Fact]
    public void ThePathOnlyOverload_AsksTheSameQuestionWithoutTheType()
    {
        var asked = new List<string>();
        var problems = DstModChecks.CheckReferences(
            LuaParsedText.Parse(ModMain),
            checkPrefabFiles: false,
            PrefabExists,
            (Func<string, bool>)(
                path =>
                {
                    asked.Add(path);
                    return path != "anim/missing.zip";
                }
            )
        );
        Assert.Equal(
            new[] { At(ModMain, "\"anim/missing.zip\"", "No asset file anim/missing.zip in this mod or the game.") },
            problems
        );
        Assert.Equal(new[] { "anim/missing.zip", "anim/present.zip", "images/icon.tex" }, asked);
    }
}
