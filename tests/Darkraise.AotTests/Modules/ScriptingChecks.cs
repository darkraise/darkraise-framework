using Darkraise.Scripting;
using Darkraise.Scripting.Parsing;

namespace Darkraise.AotTests.Modules;

internal static class ScriptingChecks
{
    private const string Script = """
        'use strict';
        const items = [{ price: 2 }, { price: 3 }];
        class Cart extends Array { get total() { return this.reduce((sum, { price = 0 }) => sum + price, 0); } }
        async function load(url) { try { return await fetch(url); } catch { return null; } }
        let label = `total: ${items.length > 1 ? 'many' : 'one'}`, pattern = /a[/]b/gi;
        for (const [key, value] of Object.entries({ a: 1 })) label += key + value;
        outer: for (let i = 0; i < 2; i++) { if (i) continue outer; }
        const f = function g() { return arguments.length + g.length; }, h = items?.[0]?.price ?? 0;
        """;

    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Scripting/Parsing", "Scripts parse with scopes, early errors, positions and the nesting cap", Parse));
    }

    private static void Parse(CheckContext context)
    {
        ParseResult result = ScriptParser.Parse(Script);
        context.Require(result.Error is null, $"the script failed: {result.Error}");
        ScriptProgram program = result.Program!;
        context.Require(program.Strict, "the directive did not make the script strict");
        context.Require(program.Body.Count == 8, $"{program.Body.Count} statements, not 8");
        context.Require(
            program
                .Scope.Bindings.Select(b => b.Name)
                .Order(StringComparer.Ordinal)
                .SequenceEqual(["Cart", "f", "h", "items", "label", "load", "pattern"]),
            $"program bindings [{string.Join(", ", program.Scope.Bindings.Select(b => b.Name))}]"
        );

        var declaration = (VariableDeclaration)program.Body[7];
        FunctionNode g = ((FunctionExpression)declaration.Declarations[0].Init!).Function;
        context.Require(g.ArgumentsBinding is not null, "arguments was not made for the function that uses it");
        context.Require(g.NameScope?.Find("g") is { Kind: BindingKind.FunctionName }, "the expression's own name was not bound");

        ScriptError? error = ScriptParser.Parse("let a;\nfunction f() {\n  let a; var a;\n}").Error;
        context.Require(
            error is { Kind: ScriptErrorKind.Syntax, Line: 3, Column: 14, Message: "Identifier 'a' has already been declared" },
            $"the redeclaration gave {error}"
        );
        ScriptError? unsupported = ScriptParser.Parse("function* g() {}").Error;
        context.Require(unsupported?.Message == "Generators are not supported", $"the generator gave {unsupported}");

        string deep = new string('[', 200) + new string(']', 200);
        ScriptError? limit = ScriptParser.Parse(deep).Error;
        context.Require(limit is { Kind: ScriptErrorKind.Limit, Name: "RangeError" }, $"the deep script gave {limit}");
    }
}
