namespace Darkraise.Tests.Games.DontStarve.Lua;

using Darkraise.Games.DontStarve.Lua;

public class DstApiIndexTests
{
    private static DstClassInfo Class(string name) => new() { Name = name, File = "components/" + name + ".lua" };

    [Fact]
    public void Shape_KeepsTheFirstOrigin_AndIsServerOnlyOnlyWhenEveryAddIs()
    {
        var shape = new EntityShape();
        shape.AddComponent("health", "prefabs/player_common", serverOnly: true);
        shape.AddComponent("health", "prefabs/other", serverOnly: false);
        shape.AddComponent("sanity", "prefabs/player_common", serverOnly: true);
        Assert.Equal(new ComponentOrigin("prefabs/player_common", false), shape.Components["health"]);
        Assert.True(shape.Components["sanity"].ServerOnly);
        shape.AddPart("AnimState");
        shape.AddPart("AnimState");
        Assert.Single(shape.Parts);
    }

    [Fact]
    public void Union_CanMarkEverythingServerOnly()
    {
        var other = new EntityShape();
        other.AddComponent("burnable", "standardcomponents", serverOnly: false);
        other.AddField("soundsname");
        var shape = new EntityShape();
        shape.UnionWith(other, serverOnly: true);
        Assert.True(shape.Components["burnable"].ServerOnly);
        Assert.Equal(new[] { "soundsname" }, shape.Fields);
    }

    [Fact]
    public void Lookups_FallThroughToTheBase_AndOwnEntriesWin()
    {
        var game = new DstApiIndex();
        game.Components["health"] = Class("Health");
        game.Components["charge"] = Class("GameCharge");
        game.Prefabs["beefalo"] = new EntityShape();
        game.Functions["G:MakeSmallBurnable"] = new DstFunctionInfo
        {
            Name = "MakeSmallBurnable",
            Parameters = ["inst"],
            File = "standardcomponents.lua",
        };
        game.Player = new EntityShape();
        var mod = new DstApiIndex { Base = game };
        mod.Components["charge"] = Class("Charge");
        Assert.Equal("Health", mod.FindComponent("health")!.Name);
        Assert.Equal("Charge", mod.FindComponent("charge")!.Name);
        Assert.NotNull(mod.FindPrefab("beefalo"));
        Assert.NotNull(mod.FindFunction("G:MakeSmallBurnable"));
        Assert.Same(game.Player, mod.FindPlayer());
        Assert.Null(mod.FindComponent("missing"));
        Assert.Equal(new[] { "charge", "health" }, mod.AllComponentNames());
        Assert.True(mod.HasComponent("health"));
        Assert.False(mod.HasComponent("missing"));
        Assert.True(mod.HasPrefab("beefalo"));
    }

    [Fact]
    public void EngineMethods_MergeAcrossTheChain()
    {
        var game = new DstApiIndex();
        game.EngineMethods["AnimState"] = new(StringComparer.Ordinal) { ["SetBank"] = new DstEngineMethod { Uses = 40 } };
        var mod = new DstApiIndex { Base = game };
        mod.EngineMethods["AnimState"] = new(StringComparer.Ordinal) { ["PlayAnimation"] = new DstEngineMethod { Uses = 2 } };
        var merged = mod.EngineMethodsOf("AnimState");
        Assert.Equal(40, merged["SetBank"].Uses);
        Assert.Equal(2, merged["PlayAnimation"].Uses);
        Assert.Empty(mod.EngineMethodsOf("Light"));
    }

    [Fact]
    public void ModEnvironment_AndKeyTrees_ComeFromTheChain()
    {
        var game = new DstApiIndex();
        game.ModEnvironment["AddPrefabPostInit"] = ["prefab", "fn"];
        game.Tuning.AddPath(["WILSON_HEALTH"]);
        var mod = new DstApiIndex { Base = game };
        Assert.Equal(new[] { "prefab", "fn" }, mod.AllModEnvironment()["AddPrefabPostInit"]);
        Assert.Same(game.Tuning, mod.FindTuning());
        Assert.Null(mod.FindStrings());
    }

    [Fact]
    public void TypeRefs_SplitIntoKindAndKey()
    {
        Assert.Equal(("class", "M:components/health"), DstTypeRef.Split(DstTypeRef.Class("M:components/health")));
        Assert.Equal(("function", "G:MakeSmallBurnable"), DstTypeRef.Split(DstTypeRef.Function("G:MakeSmallBurnable")));
        Assert.Equal(("unknown", ""), DstTypeRef.Split(DstTypeRef.Unknown));
    }
}
