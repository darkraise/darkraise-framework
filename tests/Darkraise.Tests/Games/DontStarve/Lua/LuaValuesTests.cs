namespace Darkraise.Tests.Games.DontStarve.Lua;

using Darkraise.Games.DontStarve.Lua;

public class LuaValuesTests
{
    private static FunctionValue NewFunction(params string[] parameters) =>
        new()
        {
            ModulePath = "prefabs/x",
            Parameters = [.. parameters],
            Line = 0,
            EndLine = 1,
            BodyLine = 0,
            BodyColumn = 0,
        };

    [Fact]
    public void Scope_FindsTheInnermostDeclaration_AndSetsIt()
    {
        var outer = new Scope(null);
        outer.Declare("a", LuaValue.Text("outer"));
        var inner = new Scope(outer);
        inner.Declare("a", LuaValue.Text("inner"));
        Assert.True(inner.TryFind("a", out var found));
        Assert.Equal("inner", found.Name);
        Assert.True(inner.TrySet("a", LuaValue.Text("changed")));
        Assert.True(outer.TryFind("a", out var untouched));
        Assert.Equal("outer", untouched.Name);
        Assert.False(inner.TryFind("missing", out _));
    }

    [Fact]
    public void ScopeMark_SeesOnlyWhatWasDeclaredBeforeIt_InnermostFirst()
    {
        var outer = new Scope(null);
        outer.Declare("x", LuaValue.Unknown);
        var inner = new Scope(outer);
        inner.Declare("x", LuaValue.Text("shadow"));
        var mark = inner.Mark();
        inner.Declare("later", LuaValue.Unknown);
        var visible = mark.Visible();
        var x = Assert.Single(visible);
        Assert.Equal("shadow", x.Value.Name);
    }

    [Fact]
    public void Bind_KeepsTheStrongestRank()
    {
        var fn = NewFunction("inst");
        fn.Bind(0, BindingRank.Generic, LuaValue.Text("generic"));
        fn.Bind(0, BindingRank.Factory, LuaValue.Text("factory"));
        fn.Bind(0, BindingRank.Callback, LuaValue.Text("callback"));
        Assert.Equal("factory", fn.Bindings[0].Value.Name);
        Assert.Equal(BindingRank.Factory, fn.Bindings[0].Rank);
    }

    [Fact]
    public void ParamEntity_IsCreatedOnceAndKnowsItsOwner()
    {
        var fn = NewFunction("inst");
        var entity = fn.ParamEntity(0);
        Assert.Same(entity, fn.ParamEntity(0));
        Assert.Same(fn, entity.ParamOwner);
    }

    [Fact]
    public void Including_WrapsOneEvent()
    {
        var value = LuaValue.Including(EntityEvent.Prefab("beefalo"));
        Assert.Equal(ValueKind.Entity, value.Kind);
        var only = Assert.Single(value.Entity!.Events);
        Assert.Equal(EntityEventKind.IncludePrefab, only.Kind);
        Assert.Equal("beefalo", only.Name);
    }

    [Fact]
    public void KeyTree_AddsPathsAndMerges()
    {
        var tree = new DstKeyTree();
        tree.AddPath(["NAMES", "SPEAR"]);
        var other = new DstKeyTree();
        other.AddPath(["NAMES", "BEEFALO"]);
        other.AddPath(["CHARACTERS"]);
        tree.Merge(other);
        Assert.Equal(new[] { "CHARACTERS", "NAMES" }, tree.Children.Keys);
        Assert.Equal(new[] { "BEEFALO", "SPEAR" }, tree.Children["NAMES"].Children.Keys);
    }

    [Fact]
    public void Harvest_CountsEngineCalls()
    {
        var harvest = new LuaHarvest();
        harvest.AddEngineCall("AnimState", "SetBank", 1);
        harvest.AddEngineCall("AnimState", "SetBank", 1);
        harvest.AddEngineCall("AnimState", "PlayAnimation", 2);
        Assert.Equal(2, harvest.EngineCalls["AnimState"]["SetBank"].Uses);
        Assert.Contains(2, harvest.EngineCalls["AnimState"]["PlayAnimation"].ArgumentCounts);
    }
}
