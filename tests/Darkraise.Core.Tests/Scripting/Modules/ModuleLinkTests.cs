using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting.Modules;

[Trait("Category", "Webview")]
public sealed class ModuleLinkTests
{
    [Fact]
    public void Every_form_of_import_and_export_names_the_same_bindings()
    {
        const string Library = """
            export const one = 1;
            export let two = 2, { three, ...rest } = { three: 3, four: 4 };
            export function add(a, b) { return a + b; }
            export class Point { x = 5; }
            const hidden = 6;
            export { hidden as six, hidden as 'a name' };
            export default hidden + 1;
            """;
        const string Main = """
            import seven, { one, two as deux, 'a name' as named, three } from './library.js';
            import * as all from './library.js';
            import again, * as same from './library.js';
            import './library.js';
            console.log(seven, one, deux, named, three, again, all === same);
            console.log(all.add(1, 2), new all.Point().x, all.six, all.rest.four, Object.keys(all).join());
            """;
        Assert.Equal(
            "7 1 2 6 3 7 true|3 5 6 4 Point,a name,add,default,one,rest,six,three,two",
            ModuleSite.Run(("main.js", Main), ("library.js", Library))
        );
    }

    [Fact]
    public void An_imported_binding_shows_each_change_and_takes_none()
    {
        const string Main = """
            import { count, up } from './counter.js';
            import * as counter from './counter.js';
            let sum = 0;
            for (let i = 0; i < 300; i++) { up(); sum += count; }
            console.log(count, counter.count, sum);
            try { count = 1; } catch (e) { console.log(e.message); }
            try { counter.count = 1; } catch (e) { console.log(e.message); }
            """;
        Assert.Equal(
            "300 300 45150|Assignment to constant variable.|Cannot assign to read only property 'count' of object '[object Module]'",
            ModuleSite.Run(("main.js", Main), ("counter.js", "export let count = 0; export const up = () => { count++; };"))
        );
    }

    [Fact]
    public void Modules_of_a_cycle_have_each_others_functions_before_they_run()
    {
        const string A = """
            import { b, late } from './b.js';
            export function a() { return 'a'; }
            export const value = 'value of a';
            console.log('a runs', b(), late());
            """;
        const string B = """
            import { a, value } from './main.js';
            export function b() { return 'b'; }
            export const late = () => value;
            console.log('b runs', a());
            try { value; } catch (e) { console.log(e.name + ': ' + e.message); }
            """;
        Assert.Equal(
            "b runs a|ReferenceError: Cannot access 'value' before initialization|a runs b value of a",
            ModuleSite.Run(("main.js", A), ("b.js", B))
        );
    }

    [Fact]
    public void Names_that_two_stars_give_differently_are_left_out_and_cannot_be_imported()
    {
        (string, string)[] library =
        [
            (
                "stars.js",
                "export * from './a.js'; export * from './b.js'; export * as whole from './a.js'; export const own = 1;"
            ),
            ("a.js", "export const x = 1; export const own = 2; export default 3; export { shared } from './c.js';"),
            ("b.js", "export const x = 4; export const y = 5; export { shared } from './c.js';"),
            ("c.js", "export const shared = 6;"),
        ];
        Assert.Equal(
            "own,shared,whole,y 1 6 2",
            ModuleSite.Run([
                ("main.js", "import * as s from './stars.js'; console.log(Object.keys(s).join(), s.own, s.shared, s.whole.own)"),
                .. library,
            ])
        );
        Assert.Equal(
            "not loaded: SyntaxError: The requested module './stars.js' contains conflicting star exports for name 'x' with the "
                + "previous requested module './b.js'",
            ModuleSite.Run([("main.js", "import { x } from './stars.js'; console.log('runs')"), .. library])
        );
    }

    [Theory]
    [InlineData("import { b } from './a.js'", "The requested module './a.js' does not provide an export named 'b'")]
    [InlineData("import d from './a.js'", "The requested module './a.js' does not provide an export named 'default'")]
    [InlineData("export { b } from './a.js'", "The requested module './a.js' does not provide an export named 'b'")]
    public void An_export_that_is_not_there_keeps_the_module_from_running(string source, string message)
    {
        ModuleSite site = new(
            new ModuleTexts(
                ("main.js", "console.log('runs');\n  " + source),
                ("a.js", "export const a = 1; console.log('a runs');")
            )
        );
        site.Load("main.js");
        Assert.Equal("not loaded: SyntaxError: " + message, site.Output);
        Assert.Equal(2, site.Failure!.Error.Line);
        Assert.Equal("main.js", site.Failure.Error.Origin);
    }

    [Fact]
    public void An_export_that_leads_round_to_itself_is_not_there()
    {
        ModuleSite site = new(
            new ModuleTexts(
                ("main.js", "import './round.js'"),
                ("round.js", "export { b } from './there.js'"),
                ("there.js", "export { b } from './round.js'")
            )
        );
        site.Load("main.js");
        Assert.Equal(
            "not loaded: SyntaxError: The requested module './round.js' does not provide an export named 'b'",
            site.Output
        );
        Assert.Equal("there.js", site.Failure!.Error.Origin);
    }

    [Fact]
    public void A_namespace_is_a_sealed_object_of_sorted_names_without_a_prototype()
    {
        const string Main = """
            import * as ns from './a.js';
            const tell = f => { try { return String(f()); } catch (e) { return e.name; } };
            console.log(ns[Symbol.toStringTag], Object.getPrototypeOf(ns), Object.isSealed(ns), Object.isFrozen(ns));
            console.log(JSON.stringify(Object.getOwnPropertyDescriptor(ns, 'a')), 'z' in ns, 'a' in ns, ns.z);
            console.log(tell(() => delete ns.a), tell(() => delete ns.z), tell(() => { ns.z = 1; }), tell(() => Object.freeze(ns)));
            console.log(Reflect.ownKeys(ns).length, Reflect.set(ns, 'a', 1), Reflect.defineProperty(ns, 'a', { value: 1 }));
            console.log(JSON.stringify({ ...ns }), Object.setPrototypeOf(ns, null) === ns);
            """;
        Assert.Equal(
            """Module null true false|{"value":1,"writable":true,"enumerable":true,"configurable":false} false true undefined"""
                + "|TypeError true TypeError TypeError|3 false true|"
                + """{"a":1,"b":2} true""",
            ModuleSite.Run(("main.js", Main), ("a.js", "export const b = 2, a = 1;"))
        );
    }

    [Fact]
    public void Namespaces_that_hand_on_each_other_end()
    {
        Assert.Equal(
            "true true",
            ModuleSite.Run(
                ("main.js", "import * as a from './a.js'; console.log(a.b.a === a, a.b.a.b === a.b)"),
                ("a.js", "import * as b from './b.js'; export { b };"),
                ("b.js", "import * as a from './a.js'; export { a };")
            )
        );
    }

    [Fact]
    public void A_default_export_without_a_name_is_called_default()
    {
        Assert.Equal(
            "default default default default 42",
            ModuleSite.Run(
                (
                    "main.js",
                    """
                    import a from './a.js'; import b from './b.js'; import c from './c.js'; import d from './d.js';
                    import e from './e.js';
                    console.log(a.name, b.name, c.name, d.name, e);
                    """
                ),
                ("a.js", "export default function () {}"),
                ("b.js", "export default class {}"),
                ("c.js", "export default () => {};"),
                ("d.js", "export default async function* () {}"),
                ("e.js", "import f from './f.js'; export default f();"),
                ("f.js", "import './e.js'; export default function () { return 42; }")
            )
        );
    }

    [Theory]
    [InlineData("export { a }; ", "Export 'a' is not defined in module")]
    [InlineData("const a = 1; export { a, a };", "Duplicate export of 'a'")]
    [InlineData("export default 1; export default 2;", "Duplicate export of 'default'")]
    [InlineData("import { a } from './x.js'; let a;", "Identifier 'a' has already been declared")]
    [InlineData("import { a, b as a } from './x.js';", "Identifier 'a' has already been declared")]
    [InlineData("import a from './x.js'; var a;", "Identifier 'a' has already been declared")]
    [InlineData("import a from './x.js'; function a() {}", "Identifier 'a' has already been declared")]
    [InlineData("import { if } from './x.js';", "Unexpected reserved word")]
    [InlineData("import { 'a' } from './x.js';", "Unexpected reserved word")]
    [InlineData("import * from './x.js';", "Unexpected identifier 'from'")]
    [InlineData("{ import './x.js' }", "Cannot use import statement outside a module")]
    [InlineData("export { 'a' };", "String literal module export names must be followed by a 'from' clause")]
    [InlineData("import './x.js' with { type: 'a', type: 'b' };", "Import attribute has duplicate key 'type'")]
    [InlineData("export { a as '\\uD800' } from './x.js'", "Invalid module export name: contains unpaired surrogate character")]
    public void A_module_that_cannot_be_read_asks_for_nothing(string source, string message)
    {
        ModuleSite site = new(new ModuleTexts(("main.js", source)));
        site.Load("main.js");
        Assert.Equal("not loaded: SyntaxError: " + message, site.Output);
        Assert.Equal(["main.js"], site.Texts.Asked);
        Assert.Equal(ScriptErrorKind.Syntax, site.Failure!.Error.Kind);
    }
}
