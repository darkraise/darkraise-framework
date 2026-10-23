namespace Darkraise.Tests.Games.DontStarve.Lua;

using Darkraise.Games.DontStarve.Lua;

public class LuaCaretAnalyzerTests
{
    private const string Prefab = """
        local function fn()
            local inst = CreateEntity()
            inst:AddComponent("weapon")

            return inst
        end
        """;

    private static DstEditorRequest Request(List<string> lines, int line, LuaFileAnalysis? analysis) =>
        new()
        {
            LineCount = lines.Count,
            GetLine = i => lines[i],
            Line = line,
            Column = lines[line].Length,
            Analysis = analysis,
        };

    private static List<string> Components(LuaValue value) =>
        new EntityExpander(DstApiIndex.Empty).Expand(value.Entity!.Events).Components.Keys.ToList();

    [Fact]
    public void LineMap_MapsAroundTheEditedRegion()
    {
        var map = new LuaLineMap(["a", "b", "c", "d"], 5, i => new[] { "a", "X", "Y", "c", "d" }[i]);
        Assert.Equal(0, map.ToStale(0));
        Assert.Equal(1, map.ToStale(1));
        Assert.Equal(2, map.ToStale(3));
        Assert.Equal(3, map.ToStale(4));
        Assert.Equal(0, map.ToCurrent(0));
        Assert.Null(map.ToCurrent(1));
        Assert.Equal(3, map.ToCurrent(2));
        Assert.Equal(4, map.ToCurrent(3));
    }

    [Fact]
    public void NewlyTypedLocal_IsVisible_WithoutANewBackgroundAnalysis()
    {
        var stale = LuaAnalyzer.Analyze(Prefab, "prefabs/x");
        var lines = LuaAnalyzer.SplitLines(Prefab).ToList();
        lines.Insert(3, "    local h = inst.components.health");
        var scope = LuaCaretAnalyzer.Analyze(Request(lines, 4, stale), out double milliseconds);
        Assert.Equal((ValueKind.Component, "health"), (scope.Visible["h"].Kind, scope.Visible["h"].Name));
        Assert.Equal(new[] { "weapon" }, Components(scope.Visible["inst"]));
        Assert.Equal("fn", scope.Enclosing!.Name);
        Assert.True(milliseconds >= 0);
    }

    [Fact]
    public void ProgramPoint_OnlyStatementsBeforeTheCaretCount()
    {
        string text = """
            local function fn()
                local inst = CreateEntity()

                inst:AddComponent("weapon")
                return inst
            end
            """;
        var lines = LuaAnalyzer.SplitLines(text).ToList();
        var scope = LuaCaretAnalyzer.Analyze(Request(lines, 2, LuaAnalyzer.Analyze(text, "prefabs/x")), out _);
        Assert.Empty(Components(scope.Visible["inst"]));
    }

    [Fact]
    public void Bindings_FromTheBackgroundAnalysisSeedTheParameters()
    {
        string text = """
            AddPrefabPostInit("beefalo", function(inst)

            end)
            """;
        var lines = LuaAnalyzer.SplitLines(text).ToList();
        var scope = LuaCaretAnalyzer.Analyze(Request(lines, 1, LuaAnalyzer.Analyze(text, "modmain")), out _);
        var include = Assert.Single(scope.Visible["inst"].Entity!.Events);
        Assert.Equal(EntityEventKind.IncludeEntity, include.Kind);
        Assert.Equal(EntityEventKind.IncludePrefab, Assert.Single(include.Source!.Events).Kind);
    }

    [Fact]
    public void LinesInsertedAboveTheFunction_StillFindIt()
    {
        var stale = LuaAnalyzer.Analyze(Prefab, "prefabs/x");
        var lines = LuaAnalyzer.SplitLines(Prefab).ToList();
        lines.InsertRange(0, ["local a = 1", "local b = 2", ""]);
        var scope = LuaCaretAnalyzer.Analyze(Request(lines, 6, stale), out _);
        Assert.Equal("fn", scope.Enclosing!.Name);
        Assert.Equal(new[] { "weapon" }, Components(scope.Visible["inst"]));
    }

    [Fact]
    public void NoAnalysis_FallsBackToAFullOne()
    {
        var lines = LuaAnalyzer.SplitLines(Prefab).ToList();
        var scope = LuaCaretAnalyzer.Analyze(Request(lines, 3, null), out _);
        Assert.Equal(new[] { "weapon" }, Components(scope.Visible["inst"]));
    }

    [Fact]
    public void TopLevel_SeesTheChunksLocals()
    {
        var lines = new List<string> { "local thing = CreateEntity()", "thing:AddComponent(\"x\")", "" };
        var scope = LuaCaretAnalyzer.Analyze(
            Request(lines, 2, LuaAnalyzer.Analyze(string.Join("\n", lines), "prefabs/y")),
            out _
        );
        Assert.Null(scope.Enclosing);
        Assert.Equal(new[] { "x" }, Components(scope.Visible["thing"]));
    }
}
