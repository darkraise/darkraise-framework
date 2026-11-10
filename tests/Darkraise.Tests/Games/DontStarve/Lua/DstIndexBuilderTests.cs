namespace Darkraise.Tests.Games.DontStarve.Lua;

using Darkraise.Games.DontStarve.Lua;

public class DstIndexBuilderTests
{
    private static readonly DstApiIndex Game = DstIndexBuilder.Build(DstMiniCorpus.Files);

    [Fact]
    public void Player_IsDerivedThroughTheFactorysCapturedCallbacks()
    {
        var factory = Game.FindFunction("M:prefabs/player_common");
        Assert.NotNull(factory);
        var common = factory.ParamCalls[3];
        Assert.Equal(new[] { "talker" }, common.Components.Keys);
        var master = factory.ParamCalls[4];
        foreach (string name in new[] { "combat", "health", "hunger", "sanity", "burnable", "propagator" })
            Assert.True(master.Components[name].ServerOnly, name);
        Assert.False(master.Components["talker"].ServerOnly);
        Assert.Equal("prefabs/player_common", master.Components["health"].Origin);
        Assert.Equal("standardcomponents", master.Components["burnable"].Origin);
    }

    [Fact]
    public void TwoPhase_ResultDoesNotDependOnFileOrder()
    {
        var reversed = DstIndexBuilder.Build(DstMiniCorpus.Files.Reverse().ToList());
        var master = reversed.FindFunction("M:prefabs/player_common")!.ParamCalls[4];
        Assert.Contains("burnable", master.Components.Keys);
        Assert.Equal(
            Game.FindPrefab("wilson")!.Components.Keys.Order(StringComparer.Ordinal),
            reversed.FindPrefab("wilson")!.Components.Keys.Order(StringComparer.Ordinal)
        );
    }

    [Fact]
    public void Prefabs_IncludeDirectAndFactoryMadeOnes()
    {
        var beefalo = Game.FindPrefab("beefalo")!;
        Assert.Contains("domesticatable", beefalo.Components.Keys);
        Assert.True(beefalo.Components["rideable"].ServerOnly);
        Assert.Contains("weapon", Game.FindPrefab("spear")!.Components.Keys);
        Assert.Contains("health", Game.FindPrefab("wilson")!.Components.Keys);
        Assert.Contains("sanity", Game.FindPlayer()!.Components.Keys);
    }

    [Fact]
    public void Components_AndClasses_CarryTheirMethods()
    {
        var health = Game.FindComponent("health")!;
        Assert.Equal("components/health.lua", health.File);
        Assert.Equal(new[] { "amount" }, health.Methods["SetMaxHealth"].Parameters);
        Assert.Equal("Sets the maximum health and refills to it.", health.Methods["SetMaxHealth"].Doc);
        Assert.Equal(6, health.Methods["DoDelta"].Parameters.Count);
        Assert.Contains("maxhealth", health.Fields);
        var entityScript = Game.FindClass("EntityScript")!;
        Assert.Contains("ListenForEvent", entityScript.Methods.Keys);
        Assert.Equal("Adds the named component to this entity and returns it.", entityScript.Methods["AddComponent"].Doc);
        Assert.Equal(DstTypeRef.Class("M:components/health"), Game.FindModuleExport("components/health"));
        Assert.Equal(DstTypeRef.Function("M:prefabs/player_common"), Game.FindModuleExport("prefabs/player_common"));
        Assert.Equal(DstTypeRef.Function("G:MakeMediumBurnableCharacter"), Game.FindGlobal("MakeMediumBurnableCharacter"));
    }

    [Fact]
    public void Harvests_ReachTheIndex()
    {
        var animState = Game.EngineMethodsOf("AnimState");
        Assert.Equal(3, animState["SetBank"].Uses);
        Assert.Contains("PlayAnimation", animState.Keys);
        Assert.Contains("SetPristine", Game.EngineMethodsOf("entity").Keys);
        Assert.Contains("AnimState", Game.AllEngineParts());
        Assert.All(Game.EngineMethods.Keys, name => Assert.True(name == "entity" || Game.EngineParts.Contains(name), name));
        Assert.Contains("player", Game.AllTags());
        Assert.Contains("attacked", Game.AllEvents());
        Assert.Contains("components/health", Game.AllModulePaths());
        Assert.Contains("WILSON_HEALTH", Game.FindTuning()!.Children.Keys);
        Assert.Contains("SPEAR", Game.FindStrings()!.Children["NAMES"].Children.Keys);
        var environment = Game.AllModEnvironment();
        Assert.Equal(new[] { "prefab", "fn" }, environment["AddPrefabPostInit"]);
        Assert.Null(environment["GLOBAL"]);
        Assert.Equal(new[] { "modulename" }, environment["modimport"]);
    }

    [Fact]
    public void ModIndex_ResolvesAgainstTheGameIndex()
    {
        var mod = DstIndexBuilder.Build(DstMiniCorpus.ModFiles, Game);
        Assert.Same(Game, mod.Base);
        Assert.Equal("Charge", mod.FindComponent("charge")!.Name);
        Assert.Equal("Health", mod.FindComponent("health")!.Name);
        Assert.Contains("health", mod.FindPrefab("esctemplate")!.Components.Keys);
        Assert.Contains("charge", mod.AllComponentNames());
        Assert.Contains("health", mod.AllComponentNames());
    }

    [Fact]
    public void FilesWithErrors_AreListed()
    {
        var index = DstIndexBuilder.Build([new DstScriptFile("broken", "local = ="), new DstScriptFile("fine", "x = 1")]);
        Assert.Equal(new[] { "broken" }, index.ErrorFiles);
        Assert.Equal(2, index.FileCount);
    }

    [Fact]
    public void Build_StopsInTheResolvePhaseOnceCancelled()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => DstIndexBuilder.Build([], cancellationToken: cancel.Token));
    }

    private static int LineOf(string text, string needle) =>
        Array.FindIndex(LuaAnalyzer.SplitLines(text), l => l.Contains(needle, StringComparison.Ordinal));

    [Fact]
    public void PrefabLocations_PointAtThePrefabCall_OrTheFactoryCallThatNamesIt()
    {
        Assert.Equal(
            ("prefabs/beefalo.lua", LineOf(DstMiniCorpus.Beefalo, "return Prefab(\"beefalo\"")),
            Game.FindPrefabLocation("beefalo")
        );
        Assert.Equal(
            ("prefabs/wilson.lua", LineOf(DstMiniCorpus.Wilson, "return MakePlayerCharacter(")),
            Game.FindPrefabLocation("wilson")
        );
        var mod = DstIndexBuilder.Build(DstMiniCorpus.ModFiles, Game);
        Assert.Equal(
            ("prefabs/esctemplate.lua", LineOf(DstMiniCorpus.ModCharacter, "return MakePlayerCharacter(")),
            mod.FindPrefabLocation("esctemplate")
        );
        Assert.Equal(Game.FindPrefabLocation("spear"), mod.FindPrefabLocation("spear"));
        Assert.Null(mod.FindPrefabLocation("nosuchprefab"));
    }
}
