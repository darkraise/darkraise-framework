using Darkraise.Scripting;
using Darkraise.Scripting.Compiling;
using Darkraise.Scripting.Parsing;
using Darkraise.Scripting.Runtime;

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
        checks.Add(new("Scripting/Compiling", "Scripts compile to bytecode with registers, environments and globals", Compile));
        checks.Add(
            new(
                "Scripting/Runtime",
                "Scripts run: closures, classes, iteration, exceptions, built-ins, promises, patterns, the deadline and the memory caps",
                Run
            )
        );
        checks.Add(
            new(
                "Scripting/Runtime/Trees",
                "Functions called often run as trees: operators, loops, literals, calls, constructors, exceptions and callbacks",
                RunHot
            )
        );
        checks.Add(
            new(
                "Scripting/Runtime/Modules",
                "Modules load, link and run: cycles, live bindings, namespaces, JSON, import() and top-level await",
                RunModules
            )
        );
    }

    private static void RunModules(CheckContext context)
    {
        var lines = new List<string>();
        var engine = new ScriptEngine(
            new ScriptEngineOptions { Console = (_, text) => lines.Add(text), ModuleHost = new ModuleTexts() }
        );
        ModuleFailure? failure = null;
        ScriptError? error = null;
        engine.LoadModule(
            "https://site.test/main.js",
            null,
            (module, why) =>
            {
                failure = why;
                if (module is not null)
                    error = engine.RunModule(module, late => error = late).Error;
            }
        );
        error ??= engine.RunMicrotasks();
        context.Require(failure is null && error is null, $"the module failed: {failure?.Error ?? error}");
        string printed = string.Join('|', lines);
        context.Require(printed == "1 2 count,raise shop 42 late https://site.test/main.js", $"it printed {printed}");
    }

    private sealed class ModuleTexts : IModuleHost
    {
        private readonly Dictionary<string, string> _texts = new()
        {
            ["https://site.test/main.js"] = """
                import * as counter from './counter.js';
                import data from './data.json' with { type: 'json' };
                const before = counter.count;
                counter.raise();
                const late = await import('./late.js');
                console.log(before, counter.count, Object.keys(counter).join(), data.name, late.default, late.name, import.meta.url);
                """,
            ["https://site.test/counter.js"] = """
                import { step } from './step.js';
                export let count = 1;
                export function raise() { count += step(); }
                """,
            ["https://site.test/step.js"] = """
                import { count } from './counter.js';
                export const step = () => count;
                """,
            ["https://site.test/late.js"] = "export default 42; export const name = 'late';",
            ["https://site.test/data.json"] = """{ "name": "shop" }""",
        };

        public ModuleAddress Resolve(string specifier, ModuleReferrer referrer) =>
            ModuleAddress.At("https://site.test/" + specifier[2..]);

        public void Fetch(ModuleRequest request)
        {
            if (_texts.TryGetValue(request.Address, out string? text))
                request.Complete(text, origin: null);
            else
                request.Fail($"{request.Address} is not there");
        }
    }

    private static void RunHot(CheckContext context)
    {
        var engine = new ScriptEngine();
        ScriptResult result = engine.Evaluate(
            """
            var mix = (a, b, o) => [
                a + b, a - 1, 7 * a, (a + 1) / (b + 1), a % 3, a << 1, a >> 1, -a >>> 28, a & 6, a | 8, (a + 1) ^ b,
                a < b, a > 4, a + 1 <= b, 5 >= a, a === b, o.n == '3', !o.n, -a, ~b, `${a}${o.k}`, 'k' + a, o.list[a - 4], o.list.length,
            ].join();
            var walk = (n) => {
                let sum = 0;
                for (let i = 0; i < n; i++) { if (i % 2) continue; sum += i; }
                for (const { v } of [{ v: 1 }, { v: 2 }]) sum += v;
                try { sum += null.x; } catch (e) { sum += e.name.length; } finally { sum++; }
                return new Pair(sum, n).swap().a + [3, 1, 2].sort((x, y) => x - y).map((x) => x * 2).join('');
            };
            class Pair { constructor(a, b) { this.a = a; this.b = b; } swap() { return new Pair(this.b, this.a); } }
            var show = () => mix(5, 6, { n: 3, k: 'z', list: [7, 8, 9] }) + ' ' + walk(10);
            var first = show(), same = true;
            for (let i = 0; i < 200; i++) same = show() === first && same;
            first + ' ' + same
            """
        );
        context.Require(result.Succeeded, $"the script failed: {result.Error}");
        context.Require(
            result.Value.ToString()
                == "11,4,35,0.8571428571428571,2,10,2,15,4,13,0,true,true,true,true,false,true,false,-5,-7,5z,k5,8,3 10246 true",
            $"it gave {result.Value}"
        );
        foreach (string name in new[] { "mix", "walk" })
        {
            var function = engine.Realm.GlobalObject.Get(name).AsObject as ScriptFunction;
            context.Require(function?.Template.Tree is not null, $"{name} never ran as trees");
        }
    }

    private static void Compile(CheckContext context)
    {
        ParseResult parsed = ScriptParser.Parse(
            "var a = 1; let b = 2; function f(x) { let y = x; return () => y + a; } { let c = 3; }"
        );
        ProgramCode program = Compiler.Compile(parsed.Program!, new ScriptSource("x"));
        context.Require(program.VarNames.SequenceEqual(["a"]), $"var names [{string.Join(", ", program.VarNames)}]");
        context.Require(program.LexicalNames is [("b", false)], "the program's let binding is not global lexical");
        FunctionTemplate f = program.Functions.Single().Function;
        context.Require(f.Environments.Length == 1, $"f pushes {f.Environments.Length} environments, not 1 for y");
        context.Require(f.ParameterCount == 1 && f.Functions.Length == 1, "f's parameter or arrow is missing");
        context.Require(program.Code.Environments.Length == 0, "the block's uncaptured binding went into an environment");
    }

    private static void Run(CheckContext context)
    {
        var lines = new List<string>();
        var engine = new ScriptEngine(new ScriptEngineOptions { Console = (_, text) => lines.Add(text) });
        ScriptResult result = engine.Evaluate(
            """
            function Counter(start) { this.n = start; }
            Counter.prototype.next = function () { return ++this.n; };
            const fns = [];
            for (let i = 0; i < 3; i++) fns[i] = () => i;
            let keys = '';
            for (const k in { b: 1, 2: 0, a: 1 }) keys += k;
            let order = '';
            try { try { null.x; } finally { order += 'f'; } } catch (e) { order += e.name; }
            console.log(new Counter(4).next(), fns[2](), keys, order, `t${1 + 1}`, 0.1 + 0.2, 2 ** 31 | 0);
            """
        );
        context.Require(result.Succeeded, $"the script failed: {result.Error}");
        context.Require(
            lines is ["5 2 2ba fTypeError t2 0.30000000000000004 -2147483648"],
            $"it printed [{string.Join(" / ", lines)}]"
        );

        ScriptError? error = engine.Evaluate("let o;\no.p").Error;
        context.Require(
            error is { Kind: ScriptErrorKind.Exception, Name: "TypeError", Line: 2, Column: 3 },
            $"the read gave {error}"
        );

        lines.Clear();
        result = engine.Evaluate(
            """
            const rows = [{ n: 3, k: 'c' }, { n: 1, k: 'a' }, { n: 2, k: 'b' }];
            const text = rows.toSorted((x, y) => x.n - y.n).map(({ k }, i) => `${k}${i}`).join('');
            const groups = Object.entries(Object.groupBy(rows, (r) => (r.n > 1 ? 'many' : 'one'))).map(([k, v]) => k + v.length);
            const tied = function (...n) { return this.start + n.reduce((s, v) => s + v, 0); }.bind({ start: 10 }, 1);
            console.log(text, groups, tied.apply(null, [2, 3]), Object.isFrozen(Object.freeze(rows)), [[1, [2]], 3].flat(Infinity));
            """
        );
        context.Require(result.Succeeded, $"the built-ins' script failed: {result.Error}");
        context.Require(
            lines is ["a0b1c2 many2,one1 16 true 1,2,3"],
            $"the built-ins' script printed [{string.Join(" / ", lines)}]"
        );

        lines.Clear();
        result = engine.Evaluate(
            """
            class Shape { constructor(...sides) { this.sides = sides; } get count() { return this.sides.length; } }
            class Square extends Shape { constructor(side) { super(...[side, side], side, side); } get count() { return `${super.count}!`; } }
            const { sides: [first, ...others], count } = new Square(3);
            const range = {
              [Symbol.iterator]() {
                let i = 0;
                return { next: () => ({ done: i === 3, value: i++ }), return() { closed = true; return {}; } };
              },
            };
            let closed = false, sum = 0;
            for (const n of range) { if (n === 2) break; sum += n; }
            console.log(count, first, others.length, sum, closed, [...range].length, { ...{ a: 1 }, b: 2 }.b);
            """
        );
        context.Require(result.Succeeded, $"the class script failed: {result.Error}");
        context.Require(lines is ["4! 3 3 1 true 3 2"], $"the class script printed [{string.Join(" / ", lines)}]");

        lines.Clear();
        result = engine.Evaluate(
            """
            const data = JSON.parse(`{"items":[{"name":"éclair","price":2.5},{"name":"Apple","price":10},{"name":"banana","price":0.125}]}`);
            const names = data.items.map((i) => i.name).sort((a, b) => a.localeCompare(b));
            const totals = new Map(data.items.map((i) => [i.name.toUpperCase(), (i.price * 3).toFixed(2)]));
            const copy = structuredClone({ set: new Set(names), at: totals });
            console.log(names.join(), [...totals.values()].join(), copy.set.size, copy.at.get("ÉCLAIR"), (1234.5).toLocaleString(), (255).toString(16), "e\u0301".normalize().length, Math.max(...data.items.map((i) => i.price)), JSON.stringify({ k: [1, "x"] }, null, 1).length);
            """
        );
        context.Require(result.Succeeded, $"the data script failed: {result.Error}");
        context.Require(
            lines is ["Apple,banana,éclair 7.50,30.00,0.38 3 7.50 1,234.5 ff 1 10 25"],
            $"the data script printed [{string.Join(" / ", lines)}]"
        );

        lines.Clear();
        result = engine.Evaluate(
            """
            const found = [..."2024-05 and 1999-12".matchAll(/(?<y>\d{4})-(\d\d)/g)].map((m) => m.groups.y + m[2]).join();
            const swapped = "John Smith".replace(/(\w+)\s(\w+)/, "$2, $1");
            const day = new Date(Date.UTC(2024, 2, 5, 9, 5)).toISOString();
            const money = new Intl.NumberFormat("en-US", { style: "currency", currency: "USD" }).format(1234.5);
            (async () => { const v = await Promise.all([1, Promise.resolve(2)]); console.log(found, swapped, day, money, v.join("+")); })();
            """
        );
        context.Require(result.Succeeded && lines.Count == 0, $"the async script failed or ran early: {result.Error}");
        context.Require(engine.RunMicrotasks() is null, "the promise jobs failed");
        context.Require(
            lines is ["202405,199912 Smith, John 2024-03-05T09:05:00.000Z $1,234.50 1+2"],
            $"the async script printed [{string.Join(" / ", lines)}]"
        );

        var capped = new ScriptEngine(
            new ScriptEngineOptions
            {
                Clock = () => TimeSpan.Zero,
                Limits = new ScriptLimits { MaxTaskAllocation = 4 << 20, MaxLiveBytes = 8 << 20 },
            }
        );
        ScriptError? burst = capped.Evaluate("var held = []; for (;;) ({});").Error;
        context.Require(burst?.Kind == ScriptErrorKind.Limit && capped.StoppedBy is null, $"the endless allocation gave {burst}");
        for (int i = 0; i < 100 && capped.StoppedBy is null; i++)
            capped.Evaluate("for (let i = 0; i < 5000; i++) held[held.length] = { i };");
        context.Require(capped.StoppedBy?.Kind == ScriptErrorKind.Limit, "the growing heap did not stop the engine");

        TimeSpan now = TimeSpan.Zero;
        var timed = new ScriptEngine(new ScriptEngineOptions { Clock = () => now += TimeSpan.FromMilliseconds(400) });
        ScriptError? timeout = timed.Evaluate("for (;;) {}").Error;
        context.Require(timeout?.Kind == ScriptErrorKind.Timeout, $"the endless loop gave {timeout}");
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
        ScriptError? generator = ScriptParser.Parse("function* g() { yield* [yield 1]; }").Error;
        context.Require(generator is null, $"the generator gave {generator}");

        string deep = new string('[', 2000) + new string(']', 2000);
        ScriptError? limit = ScriptParser.Parse(deep).Error;
        context.Require(limit is { Kind: ScriptErrorKind.Limit, Name: "RangeError" }, $"the deep script gave {limit}");
    }
}
