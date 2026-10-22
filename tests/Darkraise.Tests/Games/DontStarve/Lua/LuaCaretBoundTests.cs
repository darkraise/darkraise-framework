namespace Darkraise.Tests.Games.DontStarve.Lua;

using System.Globalization;
using System.Text;
using Darkraise.Games.DontStarve.Lua;

/// <summary>The caret pass re-reads a bounded stretch of text whatever the caret's place, so it stays inside A20's
/// 10 ms on a large file in top-level code, after a header edit, and before the first background analysis.</summary>
public class LuaCaretBoundTests
{
    private const double BudgetMs = 10;

    private static List<string> LargeModmain()
    {
        var text = new StringBuilder("local helpers = {}\n");
        for (int i = 0; i < 834; i++)
        {
            text.Append(CultureInfo.InvariantCulture, $"local function Setup{i}(inst)\n");
            text.Append("    inst:AddComponent(\"health\")\n");
            text.Append(CultureInfo.InvariantCulture, $"    inst.components.health:SetMaxHealth({i})\n");
            text.Append("end\n");
            text.Append(CultureInfo.InvariantCulture, $"AddPrefabPostInit(\"pig{i}\", Setup{i})\n");
            text.Append(CultureInfo.InvariantCulture, $"TUNING.MYMOD_{i} = {i}\n");
        }
        text.Append("local last = CreateEntity()\n");
        text.Append("last:AddComponent(\"inventory\")\n");
        text.Append('\n');
        text.Append("last:AddComponent(\"later\")\n");
        return LuaAnalyzer.SplitLines(text.ToString()).ToList();
    }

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

    // The best of several runs, so a busy machine's one slow run does not decide the budget.
    private static (CaretScope Scope, double Milliseconds) Best(DstEditorRequest request)
    {
        CaretScope? scope = null;
        double best = double.MaxValue;
        for (int run = 0; run < 7; run++)
        {
            scope = LuaCaretAnalyzer.Analyze(request, out double milliseconds);
            best = Math.Min(best, milliseconds);
        }
        return (scope!, best);
    }

    [Fact]
    public void TopLevelCaret_InALargeFile_StaysInsideTheBudget_AndKeepsTheProgramPoint()
    {
        var lines = LargeModmain();
        Assert.True(lines.Count >= 5000, lines.Count.ToString(CultureInfo.InvariantCulture));
        var stale = LuaAnalyzer.Analyze(string.Join("\n", lines), "modmain");
        int caret = lines.Count - 3;
        var (scope, milliseconds) = Best(Request(lines, caret, stale));
        Assert.True(milliseconds < BudgetMs, $"top-level caret pass took {milliseconds:F2} ms");
        Assert.Null(scope.Enclosing);
        Assert.Equal(new[] { "inventory" }, Components(scope.Visible["last"]));
        Assert.Contains("helpers", scope.Visible.Keys);
        Assert.Contains("Setup0", scope.Visible.Keys);
    }

    [Fact]
    public void TopLevelCaret_AfterAnEditAboveIt_StaysInsideTheBudget()
    {
        var lines = LargeModmain();
        var stale = LuaAnalyzer.Analyze(string.Join("\n", lines), "modmain");
        lines.Insert(lines.Count - 2, "local typed = CreateEntity()");
        lines.Insert(lines.Count - 2, "");
        int caret = lines.Count - 3;
        var (scope, milliseconds) = Best(Request(lines, caret, stale));
        Assert.True(milliseconds < BudgetMs, $"top-level caret pass took {milliseconds:F2} ms");
        Assert.Contains("typed", scope.Visible.Keys);
        Assert.Equal(new[] { "inventory" }, Components(scope.Visible["last"]));
    }

    [Fact]
    public void QueryBeforeTheFirstAnalysis_InALargeFile_StaysInsideTheBudget()
    {
        var lines = LargeModmain();
        int caret = lines.Count - 3;
        var (scope, milliseconds) = Best(Request(lines, caret, null));
        Assert.True(milliseconds < BudgetMs, $"caret pass without an analysis took {milliseconds:F2} ms");
        Assert.Equal(new[] { "inventory" }, Components(scope.Visible["last"]));
    }

    [Fact]
    public void HeaderEdit_InALargeFile_StaysInsideTheBudget_AndSeesTheNewParameter()
    {
        var lines = LargeModmain();
        var stale = LuaAnalyzer.Analyze(string.Join("\n", lines), "modmain");
        int header = lines.FindLastIndex(l => l.StartsWith("local function Setup", StringComparison.Ordinal));
        lines[header] = lines[header].Replace("(inst)", "(inst, extra)", StringComparison.Ordinal);
        lines.Insert(header + 2, "");
        var (scope, milliseconds) = Best(Request(lines, header + 2, stale));
        Assert.True(milliseconds < BudgetMs, $"caret pass after a header edit took {milliseconds:F2} ms");
        Assert.Contains("extra", scope.Visible.Keys);
        Assert.Contains("inst", scope.Visible.Keys);
    }

    // Two edits far apart leave the map vouching only for the lines before the first and after the second.
    [Fact]
    public void TwoFarApartEdits_TopLevelCaret_StaysInsideTheBudget()
    {
        var lines = LargeModmain();
        var stale = LuaAnalyzer.Analyze(string.Join("\n", lines), "modmain");
        lines.Insert(5, "local early = 1");
        lines.Insert(lines.Count - 2, "local near = CreateEntity()");
        lines.Insert(lines.Count - 2, "");
        int caret = lines.Count - 3;
        var (scope, milliseconds) = Best(Request(lines, caret, stale));
        Assert.True(milliseconds < BudgetMs, $"caret pass after two far-apart edits took {milliseconds:F2} ms");
        Assert.Null(scope.Enclosing);
        Assert.Contains("near", scope.Visible.Keys);
        Assert.Contains("Setup0", scope.Visible.Keys);
    }

    [Fact]
    public void TwoFarApartEdits_CaretInAFunction_KeepsItsOwnFunction()
    {
        var lines = LargeModmain();
        var stale = LuaAnalyzer.Analyze(string.Join("\n", lines), "modmain");
        lines.Insert(2, "    local early = 1");
        int header = lines.FindLastIndex(l => l.StartsWith("local function Setup", StringComparison.Ordinal));
        lines.Insert(header + 2, "");
        var (scope, milliseconds) = Best(Request(lines, header + 2, stale));
        Assert.True(milliseconds < BudgetMs, $"caret pass in a function after two far-apart edits took {milliseconds:F2} ms");
        Assert.Null(scope.Enclosing);
        Assert.Contains("inst", scope.Visible.Keys);
    }

    [Fact]
    public void QueryBeforeTheFirstAnalysis_WithNoColumnZeroStatement_StaysInsideTheBudget()
    {
        var lines = new List<string> { "AddPrefabPostInit(\"pig\", function(inst)" };
        for (int i = 0; i < 5000; i++)
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"    local value{i} = {i}"));
        lines.Add("");
        var (scope, milliseconds) = Best(Request(lines, lines.Count - 1, null));
        Assert.True(milliseconds < BudgetMs, $"caret pass with no column-0 statement took {milliseconds:F2} ms");
        Assert.Contains("value4999", scope.Visible.Keys);
    }

    // The long-bracket check behind every query lexes the lines above the caret; a header comment keeps it busy to the end.
    [Fact]
    public void LongBracketCheck_InALargeFile_StaysInsideTheBudget()
    {
        var lines = LargeModmain();
        lines.InsertRange(0, ["--[[", "    Large mod header", "]]"]);
        var request = Request(lines, lines.Count - 3, null);
        double best = double.MaxValue;
        bool wordless = true;
        for (int run = 0; run < 7; run++)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            wordless = DstCompletionEngine.IsWordlessContext(request);
            best = Math.Min(best, clock.Elapsed.TotalMilliseconds);
        }
        Assert.False(wordless);
        Assert.True(best < BudgetMs, $"long-bracket check took {best:F2} ms");
    }

    [Fact]
    public void TopLevelCaret_DoesNotSeeComponentsAddedBelowIt()
    {
        var lines = new List<string>
        {
            "local thing = CreateEntity()",
            "thing:AddComponent(\"x\")",
            "",
            "thing:AddComponent(\"y\")",
        };
        var scope = LuaCaretAnalyzer.Analyze(Request(lines, 2, LuaAnalyzer.Analyze(string.Join("\n", lines), "modmain")), out _);
        Assert.Equal(new[] { "x" }, Components(scope.Visible["thing"]));
    }

    [Fact]
    public void TopLevelCaret_SeesAnEntityOnlyFromWhereItWasBound()
    {
        var lines = new List<string> { "local thing = nil", "", "thing = CreateEntity()", "thing:AddComponent(\"y\")" };
        var scope = LuaCaretAnalyzer.Analyze(Request(lines, 1, LuaAnalyzer.Analyze(string.Join("\n", lines), "modmain")), out _);
        Assert.NotEqual(ValueKind.Entity, scope.Visible["thing"].Kind);
    }
}
