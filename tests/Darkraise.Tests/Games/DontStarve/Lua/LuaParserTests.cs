namespace Darkraise.Tests.Games.DontStarve.Lua;

using Darkraise.Games.DontStarve.Lua;

public class LuaParserTests
{
    private static LuaChunk Clean(string text)
    {
        var chunk = LuaParser.Parse(text);
        Assert.Empty(chunk.Errors);
        return chunk;
    }

    private static LuaStatement Only(string text) => Assert.Single(Clean(text).Body.Statements);

    [Fact]
    public void Local_DeclaresNamesAndValues()
    {
        var local = Assert.IsType<LocalStatement>(Only("local a, b = 1, 'x'"));
        Assert.Equal(new[] { "a", "b" }, local.Names);
        Assert.IsType<NumberExpression>(local.Values[0]);
        Assert.Equal("x", Assert.IsType<StringExpression>(local.Values[1]).Value);
    }

    [Fact]
    public void FunctionStatement_KeepsItsNamePathAndImplicitSelf()
    {
        var statement = Assert.IsType<FunctionStatement>(Only("function a.b.c:m(x) return x end"));
        Assert.Equal(new[] { "a", "b", "c", "m" }, statement.NamePath);
        Assert.True(statement.IsMethod);
        Assert.Equal(new[] { "self", "x" }, statement.Function.Parameters);
    }

    [Fact]
    public void LocalFunction_WithVarargs()
    {
        var statement = Assert.IsType<LocalFunctionStatement>(Only("local function f(a, ...) end"));
        Assert.Equal("f", statement.Name);
        Assert.Equal(new[] { "a" }, statement.Function.Parameters);
        Assert.True(statement.Function.IsVararg);
    }

    [Fact]
    public void FunctionBody_StartsAfterTheParameterList()
    {
        var local = Assert.IsType<LocalStatement>(Only("local f = function(a, b) end"));
        var function = Assert.IsType<FunctionExpression>(local.Values[0]);
        Assert.Equal(0, function.BodyLine);
        Assert.Equal("local f = function(a, b)".Length, function.BodyColumn);
    }

    [Fact]
    public void IfChain_HasEveryClauseAndElse()
    {
        var statement = Assert.IsType<IfStatement>(Only("if a then x() elseif b then y() else z() end"));
        Assert.Equal(2, statement.Clauses.Count);
        Assert.NotNull(statement.Else);
    }

    [Fact]
    public void Loops_ParseInOrder()
    {
        var statements = Clean(
            "while a do end repeat x() until b for i = 1, 10, 2 do end for k, v in pairs(t) do end do end"
        ).Body.Statements;
        Assert.Collection(
            statements,
            s => Assert.IsType<WhileStatement>(s),
            s => Assert.IsType<RepeatStatement>(s),
            s => Assert.NotNull(Assert.IsType<NumericForStatement>(s).Step),
            s => Assert.Equal(new[] { "k", "v" }, Assert.IsType<GenericForStatement>(s).Names),
            s => Assert.IsType<DoStatement>(s)
        );
    }

    [Fact]
    public void ReturnAndBreak()
    {
        var statements = Clean("for i = 1, 2 do break end return 1, 2").Body.Statements;
        var loop = Assert.IsType<NumericForStatement>(statements[0]);
        Assert.IsType<BreakStatement>(Assert.Single(loop.Body.Statements));
        Assert.Equal(2, Assert.IsType<ReturnStatement>(statements[1]).Values.Count);
    }

    [Fact]
    public void TableConstructor_HasEveryFieldForm()
    {
        var assign = Assert.IsType<AssignStatement>(Only("t = { [1] = a, name = b, c; d, }"));
        var table = Assert.IsType<TableExpression>(assign.Values[0]);
        Assert.Collection(
            table.Fields,
            f => Assert.NotNull(f.Key),
            f => Assert.Equal("name", f.Name),
            f => Assert.Null(f.Name),
            f => Assert.Null(f.Key)
        );
    }

    [Fact]
    public void CallForms_AllParse()
    {
        var statements = Clean("f\"str\" f{1} a:b(1) a.b[\"c\"](2) require[[x]]").Body.Statements;
        Assert.Equal(5, statements.Count);
        Assert.All(statements, s => Assert.IsType<CallStatement>(s));
        var method = Assert.IsType<MethodCallExpression>(((CallStatement)statements[2]).Call);
        Assert.Equal("b", method.Method);
    }

    [Fact]
    public void Precedence_FollowsLua51()
    {
        var sum = Assert.IsType<BinaryExpression>(((AssignStatement)Only("x = 1 + 2 * 3 ^ 2 ^ 2")).Values[0]);
        Assert.Equal(LuaTokenKind.Plus, sum.Operator);
        var product = Assert.IsType<BinaryExpression>(sum.Right);
        Assert.Equal(LuaTokenKind.Star, product.Operator);
        var power = Assert.IsType<BinaryExpression>(product.Right);
        Assert.Equal(LuaTokenKind.Caret, power.Operator);
        Assert.Equal(LuaTokenKind.Caret, Assert.IsType<BinaryExpression>(power.Right).Operator);

        var negate = Assert.IsType<UnaryExpression>(((AssignStatement)Only("x = -y ^ 2")).Values[0]);
        Assert.Equal(LuaTokenKind.Caret, Assert.IsType<BinaryExpression>(negate.Operand).Operator);

        var concat = Assert.IsType<BinaryExpression>(((AssignStatement)Only("x = a .. b .. c")).Values[0]);
        Assert.IsType<NameExpression>(concat.Left);
        Assert.Equal(LuaTokenKind.Concat, Assert.IsType<BinaryExpression>(concat.Right).Operator);

        var compare = Assert.IsType<BinaryExpression>(((AssignStatement)Only("x = not a == b")).Values[0]);
        Assert.Equal(LuaTokenKind.Equal, compare.Operator);
        Assert.IsType<UnaryExpression>(compare.Left);
    }

    [Fact]
    public void Goto_IsAnOrdinaryName()
    {
        Assert.IsType<AssignStatement>(Only("goto = 1"));
    }

    [Fact]
    public void Comments_SurviveIntoTheChunk()
    {
        Assert.Single(Clean("-- hello\nx = 1").Comments);
    }

    // ── Recovery ──

    [Fact]
    public void UnclosedFunction_ClosesAtTheNextColumnZeroStatement()
    {
        var chunk = LuaParser.Parse(
            "local function broken(inst)\n    inst:AddComponent(\"a\")\nlocal function master_postinit(inst)\n    inst:AddComponent(\"b\")\nend\nreturn 1"
        );
        Assert.NotEmpty(chunk.Errors);
        var names = chunk.Body.Statements.OfType<LocalFunctionStatement>().Select(s => s.Name).ToList();
        Assert.Equal(new[] { "broken", "master_postinit" }, names);
        Assert.IsType<ReturnStatement>(chunk.Body.Statements[^1]);
        Assert.True(chunk.Body.Statements.OfType<LocalFunctionStatement>().First().Function.Body.Unclosed);
    }

    [Fact]
    public void StrayEnd_BecomesAnErrorStatement()
    {
        var statements = LuaParser.Parse("a()\nend\nb()").Body.Statements;
        Assert.Collection(
            statements,
            s => Assert.IsType<CallStatement>(s),
            s => Assert.IsType<LuaErrorStatement>(s),
            s => Assert.IsType<CallStatement>(s)
        );
    }

    [Fact]
    public void HalfTypedMemberAccess_DoesNotSwallowTheNextLine()
    {
        var statements = LuaParser.Parse("inst.components.\ninst:AddComponent(\"a\")").Body.Statements;
        Assert.IsType<LuaErrorStatement>(statements[0]);
        var call = Assert.IsType<CallStatement>(statements[1]);
        Assert.Equal("AddComponent", Assert.IsType<MethodCallExpression>(call.Call).Method);
    }

    [Fact]
    public void BrokenLine_AboveThreeAddComponentCalls_KeepsAllThree()
    {
        var chunk = LuaParser.Parse(
            "local function fn()\n"
                + "    local inst = CreateEntity()\n"
                + "    inst.components.health:SetMaxHealth(\n"
                + "    inst:AddComponent(\"a\")\n"
                + "    inst:AddComponent(\"b\")\n"
                + "    inst:AddComponent(\"c\")\n"
                + "    return inst\n"
                + "end\n"
        );
        var fn = Assert.IsType<LocalFunctionStatement>(Assert.Single(chunk.Body.Statements));
        var added = fn
            .Function.Body.Statements.OfType<CallStatement>()
            .Select(s => s.Call)
            .OfType<MethodCallExpression>()
            .Where(m => m.Method == "AddComponent")
            .Select(m => ((StringExpression)m.Arguments[0]).Value)
            .ToList();
        Assert.Equal(new[] { "a", "b", "c" }, added);
        Assert.Single(chunk.Errors);
        Assert.IsType<ReturnStatement>(fn.Function.Body.Statements[^1]);
    }

    [Fact]
    public void TruncatedText_MarksTheInnermostBlockAsReachingTheEnd()
    {
        var statement = Assert.IsType<IfStatement>(
            Assert.Single(LuaParser.Parse("if a then\n    local x = 1\n").Body.Statements.OfType<IfStatement>())
        );
        Assert.True(statement.Clauses[0].Body.ReachesEnd);
        Assert.True(statement.Clauses[0].Body.Unclosed);
    }

    [Fact]
    public void Offsets_GiveNodesDocumentPositions()
    {
        var local = Assert.IsType<LocalStatement>(Assert.Single(LuaParser.Parse("local h = 1", 40, 8).Body.Statements));
        Assert.Equal((40, 8), (local.Line, local.Column));
    }

    [Fact]
    public void Chunk_CarriesTheUnfinishedLongBracket_ThroughTheColumnZeroReparse()
    {
        // The unclosed function sends the parse through its second, column-0 pass.
        var chunk = LuaParser.Parse("function f()\n  --[[ open\nend");
        Assert.Equal((1, 2, true), chunk.UnfinishedLongBracket);
        Assert.Equal((0, 4, false), LuaParser.Parse("s = [[ open").UnfinishedLongBracket);
        Assert.Null(LuaParser.Parse("x = 1 --[[ closed ]]").UnfinishedLongBracket);
    }
}
