using Darkraise.Scripting.Parsing;

namespace Darkraise.Tests.Scripting.Parser;

[Trait("Category", "Webview")]
public sealed class ScopeTests
{
    private static List<Identifier> Identifiers(Node node)
    {
        List<Identifier> found = [];
        Collect(node, found);
        return found;
    }

    private static void Collect(Node? node, List<Identifier> found)
    {
        if (node is null)
            return;
        if (node is Identifier identifier)
            found.Add(identifier);
        node.ShowChildren(new Children(found));
    }

    private sealed class Children(List<Identifier> found) : NodeVisitor
    {
        public override void Take(Node? child) => Collect(child, found);
    }

    // Each identifier as name:kind@scope, in source order; a global is name:global.
    private static string Resolutions(string source)
    {
        ScriptProgram program = ScriptDump.Program(source);
        return string.Join(
            " ",
            Identifiers(program)
                .Select(i => i.Binding is null ? $"{i.Name}:global" : $"{i.Name}:{i.Binding.Kind}@{i.Binding.Scope.Kind}")
        );
    }

    [Fact]
    public void Identifiers_bind_to_the_nearest_declaration_or_stay_global()
    {
        Assert.Equal(
            "a:Var@Program b:Let@Program c:Const@Block a:Var@Program b:Let@Program c:Const@Block d:global",
            Resolutions("var a; let b; { const c = a + b; c; d; }")
        );
    }

    [Fact]
    public void Declarations_hoist_so_uses_before_them_resolve()
    {
        Assert.Equal(
            "f:Function@Program x:Var@Program y:Let@Program f:Function@Program x:Var@Program y:Let@Program",
            Resolutions("f(x, y); function f() {} var x; let y;")
        );
    }

    [Fact]
    public void Var_hoists_through_blocks_to_the_function()
    {
        Assert.Equal("f:Function@Program a:Var@Function a:Var@Function", Resolutions("function f() { { var a; } return a; }"));
    }

    [Fact]
    public void Block_functions_parameters_catch_and_loop_bindings_have_their_scopes()
    {
        Assert.Equal(
            "f:Function@Program p:Parameter@Function g:Function@Block g:Function@Block p:Parameter@Function",
            Resolutions("function f(p) { { function g() {} g(); } p; }")
        );
        Assert.Equal("e:CatchParameter@Catch e:CatchParameter@Catch", Resolutions("try {} catch (e) { e; }"));
        Assert.Equal("i:Let@Block i:Let@Block i:Let@Block i:Let@Block", Resolutions("for (let i = 0; i < 1; i++) i;"));
        Assert.Equal("k:Const@Block o:global k:Const@Block", Resolutions("for (const k in o) k;"));
        Assert.Equal("x:Let@Block x:Let@Block", Resolutions("switch (1) { case 1: let x; x; }"));
    }

    [Fact]
    public void Annex_b_catch_var_assigns_the_catch_parameter()
    {
        Assert.Equal("e:CatchParameter@Catch e:CatchParameter@Catch", Resolutions("try {} catch (e) { var e = 1; }"));
        ScriptProgram program = ScriptDump.Program("try {} catch (e) { var e = 1; }");
        Assert.NotNull(program.Scope.Find("e"));
    }

    [Fact]
    public void Named_function_and_class_expressions_see_their_own_names()
    {
        Assert.Equal("f:FunctionName@FunctionName f:FunctionName@FunctionName", Resolutions("(function f() { f; })"));
        Assert.Equal("f:FunctionName@FunctionName f:Var@Function", Resolutions("(function f() { var f; })"));
        Assert.Equal("C:ClassName@Class C:ClassName@Class", Resolutions("(class C { m() { C; } })"));
        Assert.Equal("C:Class@Program C:ClassName@Class", Resolutions("class C { m() { C; } }"));
    }

    [Fact]
    public void Bindings_used_by_inner_functions_are_captured()
    {
        ScriptProgram program = ScriptDump.Program("function f(a, b) { let c, d; const g = () => a + c; return b + d; }");
        FunctionNode f = ((FunctionDeclaration)program.Body[0]).Function;
        Dictionary<string, bool> captured = f.Scope.Bindings.ToDictionary(b => b.Name, b => b.Captured);
        Assert.Equal(
            new Dictionary<string, bool>
            {
                ["a"] = true,
                ["b"] = false,
                ["c"] = true,
                ["d"] = false,
                ["g"] = false,
            },
            captured
        );
    }

    [Fact]
    public void Arguments_is_made_only_where_used_and_arrows_use_their_function_s()
    {
        ScriptProgram program = ScriptDump.Program(
            "function f() { return () => arguments[0]; } function g(arguments) { arguments; } function h() {} arguments;"
        );
        FunctionNode f = ((FunctionDeclaration)program.Body[0]).Function;
        FunctionNode g = ((FunctionDeclaration)program.Body[1]).Function;
        FunctionNode h = ((FunctionDeclaration)program.Body[2]).Function;
        Assert.NotNull(f.ArgumentsBinding);
        Assert.True(f.ArgumentsBinding.Captured);
        Assert.Null(g.ArgumentsBinding);
        Assert.Equal(BindingKind.Parameter, g.Scope.Find("arguments")!.Kind);
        Assert.Null(h.ArgumentsBinding);
        Assert.Null(((Identifier)((ExpressionStatement)program.Body[3]).Expression).Binding);
    }

    [Fact]
    public void This_belongs_to_the_nearest_function_that_is_not_an_arrow()
    {
        ScriptProgram program = ScriptDump.Program(
            "function f() { return () => () => this; } function g() {} const h = () => this;"
        );
        FunctionNode f = ((FunctionDeclaration)program.Body[0]).Function;
        var outer = (FunctionExpression)((ReturnStatement)f.Body!.Body[0]).Argument!;
        var inner = (FunctionExpression)outer.Function.ExpressionBody!;
        Assert.True(f.UsesThis);
        Assert.True(outer.Function.CapturesThis);
        Assert.True(inner.Function.CapturesThis);
        Assert.False(((FunctionDeclaration)program.Body[1]).Function.UsesThis);
        Assert.True(program.UsesThis);
    }

    [Fact]
    public void Scopes_get_their_parent_and_function_from_the_tree()
    {
        // The arrow's parameters are read as an expression first; the class in its default belongs to the arrow.
        ScriptProgram program = ScriptDump.Program("const f = (a = class K { m() { a; } }) => a;");
        var arrow = (FunctionExpression)((VariableDeclaration)program.Body[0]).Declarations[0].Init!;
        var pattern = (AssignmentPattern)arrow.Function.Parameters[0];
        ClassNode klass = ((ClassExpression)pattern.Default).Class;
        Assert.Same(arrow.Function, klass.Scope.Function);
        Assert.Same(arrow.Function.Scope, klass.Scope.Parent);
        Assert.Same(program.Scope, arrow.Function.Scope.Parent);
        Assert.True(arrow.Function.Scope.Find("a")!.Captured);
    }

    [Fact]
    public void Empty_blocks_get_no_scope()
    {
        ScriptProgram program = ScriptDump.Program("{ a; } { let b; } for (var i;;) {} for (let j;;) {}");
        Assert.Null(((BlockStatement)program.Body[0]).Scope);
        Assert.NotNull(((BlockStatement)program.Body[1]).Scope);
        Assert.Null(((ForStatement)program.Body[2]).Scope);
        Assert.NotNull(((ForStatement)program.Body[3]).Scope);
    }

    [Fact]
    public void Hoisted_functions_are_listed_in_their_scope()
    {
        ScriptProgram program = ScriptDump.Program("function a() {} { function b() {} } function c() { function d() {} }");
        Assert.Equal(["a", "c"], program.Scope.HoistedFunctions.ToArray().Select(f => f.Name!.Name));
        Assert.Equal(["b"], ((BlockStatement)program.Body[1]).Scope!.HoistedFunctions.ToArray().Select(f => f.Name!.Name));
    }
}
