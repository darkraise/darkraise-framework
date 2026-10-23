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
            DstModChecks.CheckReferences(LuaParsedText.Parse(ModMain), checkPrefabFiles: true, PrefabExists, assetExists: null)
        );
    }

    [Fact]
    public void A26_AssetPathFoundNowhere_IsWarnedOnThePath_InModmain()
    {
        var asked = new List<string>();
        var problems = DstModChecks.CheckReferences(
            LuaParsedText.Parse(ModMain),
            checkPrefabFiles: false,
            PrefabExists,
            path =>
            {
                asked.Add(path);
                return path is "anim/present.zip" or "images/icon.tex";
            }
        );
        Assert.Equal(new[] { At(ModMain, "\"anim/missing.zip\"", "No asset file anim/missing.zip in this mod or the game.") }, problems);
        Assert.Equal(new[] { "anim/missing.zip", "anim/present.zip", "images/icon.tex" }, asked);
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
                path => path == "anim/myitem.zip"
            )
        );
    }

    [Fact]
    public void WithNoInstallKnown_AssetsAreNotChecked()
    {
        Assert.Empty(
            DstModChecks.CheckReferences(LuaParsedText.Parse(PrefabFile), checkPrefabFiles: false, PrefabExists, assetExists: null)
        );
    }
}
