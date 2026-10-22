namespace Darkraise.Tests.Games.DontStarve.Lua;

using Darkraise.Games.DontStarve.Lua;

public class EntityExpanderTests
{
    private static FunctionValue NewFunction(string name, params string[] parameters) =>
        new()
        {
            ModulePath = "prefabs/x",
            Parameters = [.. parameters],
            Line = 0,
            EndLine = 1,
            BodyLine = 0,
            BodyColumn = 0,
            Name = name,
        };

    private static EntityEvent Add(string component, bool serverOnly = false) =>
        EntityEvent.ComponentAdded(component, "prefabs/x", serverOnly);

    [Fact]
    public void Facts_BecomeTheShape()
    {
        var shape = new EntityExpander(DstApiIndex.Empty).Expand([
            Add("weapon"),
            EntityEvent.PartAdded("AnimState", false),
            EntityEvent.FieldSet("damage"),
        ]);
        Assert.Equal(new[] { "weapon" }, shape.Components.Keys);
        Assert.Equal(new[] { "AnimState" }, shape.Parts);
        Assert.Equal(new[] { "damage" }, shape.Fields);
    }

    [Fact]
    public void ApplyLocal_AddsTheHelpersEffects_AndPassesServerOnlyDown()
    {
        var helper = NewFunction("helper", "inst");
        helper.ParamEntity(0).Events.Add(Add("burnable"));
        var shape = new EntityExpander(DstApiIndex.Empty).Expand([EntityEvent.ApplyLocal(helper, 0, serverOnly: true)]);
        Assert.True(shape.Components["burnable"].ServerOnly);
    }

    [Fact]
    public void ApplyRef_PrefersTheSymbolicFunction_ThenTheIndex()
    {
        var symbolic = NewFunction("MakeSmallBurnable", "inst");
        symbolic.ParamEntity(0).Events.Add(Add("burnable"));
        var index = new DstApiIndex();
        var info = new DstFunctionInfo
        {
            Name = "MakeShiny",
            Parameters = ["inst"],
            File = "x.lua",
        };
        var adds = new EntityShape();
        adds.AddComponent("shiny", "x", serverOnly: false);
        info.ParamAdds[0] = adds;
        index.Functions["G:MakeShiny"] = info;
        var expander = new EntityExpander(index, key => key == "G:MakeSmallBurnable" ? symbolic : null);
        var shape = expander.Expand([
            EntityEvent.ApplyRef("G:MakeSmallBurnable", 0, false),
            EntityEvent.ApplyRef("G:MakeShiny", 0, false),
        ]);
        Assert.Equal(new[] { "burnable", "shiny" }, shape.Components.Keys);
    }

    [Fact]
    public void IncludePrefab_PrefersTheSymbolicEvents_ThenTheIndex()
    {
        var index = new DstApiIndex();
        var beefalo = new EntityShape();
        beefalo.AddComponent("rideable", "prefabs/beefalo", serverOnly: true);
        index.Prefabs["beefalo"] = beefalo;
        var expander = new EntityExpander(index, symbolicPrefab: name => name == "spear" ? [Add("weapon")] : null);
        Assert.Equal(new[] { "weapon" }, expander.Expand([EntityEvent.Prefab("spear")]).Components.Keys);
        Assert.True(expander.Expand([EntityEvent.Prefab("beefalo")]).Components["rideable"].ServerOnly);
    }

    [Fact]
    public void IncludeParamCall_TakesOnlyThatParametersCalls()
    {
        var factory = NewFunction("MakePlayerCharacter", "name", "a", "b", "common_postinit", "master_postinit");
        factory.ParamCalls.Add((3, [Add("talker")]));
        factory.ParamCalls.Add((4, [Add("talker"), Add("health", serverOnly: true)]));
        var expander = new EntityExpander(DstApiIndex.Empty, key => key == "M:prefabs/player_common" ? factory : null);
        var common = expander.Expand([EntityEvent.ParamCall("M:prefabs/player_common", null, 3)]);
        Assert.Equal(new[] { "talker" }, common.Components.Keys);
        var master = expander.Expand([EntityEvent.ParamCall("", factory, 4)]);
        Assert.True(master.Components["health"].ServerOnly);
    }

    [Fact]
    public void IncludeParamCall_FallsBackToTheIndex()
    {
        var index = new DstApiIndex();
        var info = new DstFunctionInfo
        {
            Name = "MakePlayerCharacter",
            Parameters = ["name"],
            File = "prefabs/player_common.lua",
        };
        var called = new EntityShape();
        called.AddComponent("sanity", "prefabs/player_common", serverOnly: true);
        info.ParamCalls[4] = called;
        index.Functions["M:prefabs/player_common"] = info;
        Assert.True(
            new EntityExpander(index)
                .Expand([EntityEvent.ParamCall("M:prefabs/player_common", null, 4)])
                .Components["sanity"]
                .ServerOnly
        );
    }

    [Fact]
    public void IncludeEntity_HonoursItsCount()
    {
        var source = new EntityValue();
        source.Events.Add(Add("first"));
        source.Events.Add(Add("second"));
        Assert.Equal(
            new[] { "first" },
            new EntityExpander(DstApiIndex.Empty).Expand([EntityEvent.Including(source, 1)]).Components.Keys
        );
    }

    [Fact]
    public void Cycles_Terminate()
    {
        var a = NewFunction("a", "inst");
        a.ParamEntity(0).Events.Add(Add("x"));
        a.ParamEntity(0).Events.Add(EntityEvent.ApplyLocal(a, 0, false));
        Assert.Equal(
            new[] { "x" },
            new EntityExpander(DstApiIndex.Empty).Expand([EntityEvent.ApplyLocal(a, 0, false)]).Components.Keys
        );
    }

    [Fact]
    public void Depth_IsCappedAtEight()
    {
        var entities = Enumerable.Range(0, 12).Select(_ => new EntityValue()).ToList();
        for (int i = 0; i < entities.Count; i++)
        {
            entities[i].Events.Add(Add("c" + i));
            if (i + 1 < entities.Count)
                entities[i].Events.Add(EntityEvent.Including(entities[i + 1]));
        }
        var shape = new EntityExpander(DstApiIndex.Empty).Expand(entities[0].Events);
        Assert.Contains("c8", shape.Components.Keys);
        Assert.DoesNotContain("c9", shape.Components.Keys);
    }
}
