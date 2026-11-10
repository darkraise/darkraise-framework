namespace Darkraise.Tests.Games.DontStarve.Lua;

using Darkraise.Games.DontStarve.Lua;

public class DstDefinitionTests
{
    private const string ModMain = """
        PrefabFiles = {
            "esctemplate",
        }

        local function MakeLoud(inst)
            inst:AddTag("loud")
        end

        AddPrefabPostInit("beefalo", function(inst)
            MakeLoud(inst)
            inst.components.health:SetMaxHealth(10)
            inst.AnimState:PlayAnimation("idle")
            inst:AddComponent("charge")
            local spear = SpawnPrefab("spear")
            local common = require("prefabs/player_common")
            MakeMediumBurnableCharacter(inst, "torso")
            inst:ListenForEvent("attacked", MakeLoud)
            --[[
            inst.components.health:SetMaxHealth(20)
            ]]
            unknownword(inst)
        end)

        AddComponentPostInit("health", function(self)
        end)

        modimport("util.lua")
        modimport("scripts/extra")
        """;

    private static readonly DstApiIndex Game = DstIndexBuilder.Build(DstMiniCorpus.Files);
    private static readonly DstApiIndex Mod = DstIndexBuilder.Build(DstMiniCorpus.ModFiles, Game);
    private static readonly string[] Lines = LuaAnalyzer.SplitLines(ModMain);
    private static readonly LuaFileAnalysis Analysis = LuaAnalyzer.Analyze(ModMain, "modmain");

    // The definition with the caret one character into `word`, on the first line whose text starts with `lineStart`.
    private static DstDefinition? DefinitionAt(string lineStart, string word, Func<int, int>? above = null)
    {
        int line = Array.FindIndex(Lines, l => l.TrimStart().StartsWith(lineStart, StringComparison.Ordinal));
        int column =
            Lines[line].IndexOf(lineStart, StringComparison.Ordinal) + lineStart.IndexOf(word, StringComparison.Ordinal) + 1;
        return new DstCompletionEngine(Mod).Definition(
            new DstEditorRequest
            {
                LineCount = Lines.Length,
                GetLine = i => Lines[i],
                Line = line,
                Column = column,
                Analysis = Analysis,
                ModEnvironment = true,
                OpenLongBracketLevelAbove = above,
            }
        );
    }

    private static DstDefinition InModule(string module, int line) => new(DstDefinitionTarget.Module, module, line, 0, null);

    private static int LineOf(string text, string needle) =>
        Array.FindIndex(LuaAnalyzer.SplitLines(text), l => l.Contains(needle, StringComparison.Ordinal));

    [Fact]
    public void A28_ComponentMethod_IsItsLineInTheComponentModule()
    {
        Assert.Equal(
            InModule("components/health", Game.FindComponent("health")!.Methods["SetMaxHealth"].Line),
            DefinitionAt("inst.components.health:SetMaxHealth(10)", "SetMaxHealth")
        );
        Assert.Equal(
            InModule("components/health", Game.FindComponent("health")!.Line),
            DefinitionAt("inst.components.health:SetMaxHealth(10)", "health")
        );
    }

    [Fact]
    public void A30_LocalFunction_IsItsLineInThisFile()
    {
        var expected = new DstDefinition(DstDefinitionTarget.ThisFile, null, 4, "local function ".Length, null);
        Assert.Equal(expected, DefinitionAt("MakeLoud(inst)", "MakeLoud"));
        Assert.Equal(expected, DefinitionAt("inst:ListenForEvent(\"attacked\", MakeLoud)", "MakeLoud"));
    }

    [Fact]
    public void A31_StringsInComponentPrefabAndRequireCalls_OpenTheirDefinitions()
    {
        Assert.Equal(
            InModule("components/charge", Mod.FindComponent("charge")!.Line),
            DefinitionAt("inst:AddComponent(\"charge\")", "charge")
        );
        Assert.Equal(
            InModule("components/health", Game.FindComponent("health")!.Line),
            DefinitionAt("AddComponentPostInit(\"health\"", "health")
        );
        Assert.Equal(
            InModule("prefabs/spear", LineOf(DstMiniCorpus.Spear, "return Prefab(\"spear\"")),
            DefinitionAt("local spear = SpawnPrefab(\"spear\")", "spear\"")
        );
        Assert.Equal(
            InModule("prefabs/beefalo", LineOf(DstMiniCorpus.Beefalo, "return Prefab(\"beefalo\"")),
            DefinitionAt("AddPrefabPostInit(\"beefalo\"", "beefalo")
        );
        Assert.Equal(
            InModule("prefabs/esctemplate", LineOf(DstMiniCorpus.ModCharacter, "return MakePlayerCharacter(")),
            DefinitionAt("\"esctemplate\"", "esctemplate")
        );
        Assert.Equal(
            InModule("prefabs/player_common", 0),
            DefinitionAt("local common = require(\"prefabs/player_common\")", "prefabs")
        );
    }

    [Fact]
    public void GlobalAndEntityScriptFunctions_AreTheirLinesInTheirModules()
    {
        Assert.Equal(
            InModule("standardcomponents", Game.FindFunction("G:MakeMediumBurnableCharacter")!.Line),
            DefinitionAt("MakeMediumBurnableCharacter(inst", "MakeMediumBurnableCharacter")
        );
        Assert.Equal(
            InModule("entityscript", Game.FindClass("EntityScript")!.Methods["ListenForEvent"].Line),
            DefinitionAt("inst:ListenForEvent", "ListenForEvent")
        );
    }

    [Fact]
    public void A35_EngineMethod_HasAReason_AndAnUnknownWordHasNothing()
    {
        Assert.Equal(
            new DstDefinition(
                DstDefinitionTarget.ThisFile,
                null,
                0,
                0,
                "AnimState:PlayAnimation is defined by the game engine; it has no Lua source."
            ),
            DefinitionAt("inst.AnimState:PlayAnimation", "PlayAnimation")
        );
        Assert.Null(DefinitionAt("unknownword(inst)", "unknownword"));
    }

    [Fact]
    public void A42_Modimport_IsTheModFile_WithTheGamesLuaSuffixRule()
    {
        Assert.Equal(
            new DstDefinition(DstDefinitionTarget.ModFile, "util.lua", 0, 0, null),
            DefinitionAt("modimport(\"util.lua\")", "util")
        );
        Assert.Equal(
            new DstDefinition(DstDefinitionTarget.ModFile, "scripts/extra.lua", 0, 0, null),
            DefinitionAt("modimport(\"scripts/extra\")", "extra")
        );
    }

    [Fact]
    public void A42_FunctionFromModmain_CalledInAModimportedFile_IsInModmain()
    {
        const string modmain = "function MakeLoud(inst)\n    inst:AddTag(\"loud\")\nend\n\nmodimport(\"util.lua\")\n";
        const string util = "AddPlayerPostInit(function(inst)\n    MakeLoud(inst)\nend)\n";
        var mod = DstIndexBuilder.Build([new DstScriptFile("modmain", modmain)], Game);
        string[] lines = LuaAnalyzer.SplitLines(util);
        var definition = new DstCompletionEngine(mod).Definition(
            new DstEditorRequest
            {
                LineCount = lines.Length,
                GetLine = i => lines[i],
                Line = 1,
                Column = 6,
                Analysis = LuaAnalyzer.Analyze(util, "util"),
                ModEnvironment = true,
            }
        );
        Assert.Equal(InModule("modmain", 0), definition);
    }

    [Fact]
    public void InsideALongCommentOpenedAbove_ThereIsNoDefinition_AndTheHostsStateIsUsed()
    {
        Assert.Null(DefinitionAt("inst.components.health:SetMaxHealth(20)", "SetMaxHealth"));
        Assert.Null(DefinitionAt("inst.components.health:SetMaxHealth(10)", "SetMaxHealth", above: _ => 0));
    }
}
