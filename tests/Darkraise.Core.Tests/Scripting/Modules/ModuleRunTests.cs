using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting.Modules;

[Trait("Category", "Webview")]
public sealed class ModuleRunTests
{
    [Fact]
    public void A_module_that_waits_holds_those_that_need_it_and_no_other()
    {
        Assert.Equal(
            "a starts|b|c starts|a goes on|c goes on|main 1 2",
            ModuleSite.Run(
                ("main.js", "import { a } from './a.js'; import './b.js'; import { c } from './c.js'; console.log('main', a, c)"),
                ("a.js", "console.log('a starts'); export const a = await 1; console.log('a goes on')"),
                ("b.js", "console.log('b')"),
                ("c.js", "console.log('c starts'); await null; export const c = 2; await null; console.log('c goes on')")
            )
        );
    }

    [Fact]
    public void A_cycle_with_an_await_runs_each_of_its_modules_once()
    {
        Assert.Equal(
            "b|a|main",
            ModuleSite.Run(
                ("main.js", "import './a.js'; import './b.js'; console.log('main')"),
                ("a.js", "import './b.js'; await null; console.log('a')"),
                ("b.js", "import './a.js'; await null; console.log('b')")
            )
        );
    }

    [Fact]
    public void What_a_module_threw_is_kept_for_each_later_import()
    {
        ModuleSite site = new(
            new ModuleTexts(
                ("main.js", "import './bad.js'; console.log('runs')"),
                ("bad.js", "console.log('bad'); globalThis.thrown = new Error('no'); throw thrown;"),
                ("late.js", "import './slow.js'; console.log('runs')"),
                ("slow.js", "await null; throw new TypeError('late')")
            )
        );
        site.Load("main.js");
        site.Load("main.js");
        site.Evaluate("import('./bad.js').catch(e => console.log(e === thrown))");
        site.Load("late.js");
        site.Load("late.js");
        Assert.Equal(
            "bad|uncaught: Error: no|uncaught: Error: no|true|late: TypeError: late|uncaught: TypeError: late",
            site.Output
        );
    }

    [Fact]
    public void A_text_that_cannot_be_read_gives_each_import_the_same_error()
    {
        ModuleSite site = new(new ModuleTexts(("bad.js", "let a = ;"), ("user.js", "import './bad.js'")));
        site.Evaluate(
            """
            const failure = path => import(path).catch(e => e);
            Promise.all([failure('./bad.js'), failure('./bad.js'), failure('./user.js')])
                .then(([a, b, c]) => console.log(a.name, a.message, a === b, a === c));
            """
        );
        Assert.Equal("SyntaxError Unexpected token ';' true true", site.Output);
        Assert.Equal(["bad.js", "user.js"], site.Texts.Asked);
    }

    [Fact]
    public void Each_text_is_asked_for_once_and_as_soon_as_a_text_names_it()
    {
        ModuleSite site = new(
            new ModuleTexts(
                ("main.js", "import './a.js'; import './b.js'; console.log('main')"),
                ("a.js", "import './b.js'; import './c.js'; console.log('a')"),
                ("b.js", "import './a.js'; console.log('b')"),
                ("c.js", "console.log('c')")
            )
            {
                IsHeld = true,
            }
        );
        site.Load("main.js");
        site.Give("main.js");
        Assert.Equal(["main.js", "a.js", "b.js"], site.Texts.Asked);
        site.Give("a.js");
        site.Give("b.js");
        Assert.Equal("", site.Output);
        site.Give("c.js");
        Assert.Equal("b|c|a|main", site.Output);
        Assert.Equal(["main.js", "a.js", "b.js", "c.js"], site.Texts.Asked);
    }

    [Fact]
    public void A_file_that_is_missing_is_named_and_fails_every_module_that_needs_it()
    {
        ModuleSite site = new(new ModuleTexts(("main.js", "import './a.js'"), ("a.js", "import './gone.js'")));
        site.Load("main.js");
        site.Evaluate("import('./a.js').catch(e => console.log(e.name, e.message))");
        Assert.Equal(
            "not loaded: TypeError: gone.js is not there|"
                + "TypeError Failed to fetch dynamically imported module: https://site.test/a.js",
            site.Output
        );
        Assert.Equal((ModuleTexts.AddressOf("gone.js"), true), (site.Failure!.Address, site.Failure.IsFetch));
    }

    [Fact]
    public void Import_as_a_function_works_from_a_classic_script_a_handler_and_a_module()
    {
        ModuleSite site = new(
            new ModuleTexts(
                ("folder/main.js", "const m = await import('./part.js'); console.log(m.default, import.meta.url)"),
                ("folder/part.js", "export default 'part'"),
                ("part.js", "console.log('once'); export default 'root part'")
            )
        );
        site.Load("folder/main.js");
        site.Evaluate("import('./part.js').then(m => import('/part.js').then(n => console.log(m === n, m.default)))");
        Assert.Equal("part https://site.test/folder/main.js|once|true root part", site.Output);
    }

    [Theory]
    [InlineData("import('bare')", "TypeError Failed to resolve module specifier \"bare\"")]
    [InlineData("import({ toString() { throw new RangeError('own') } })", "RangeError own")]
    [InlineData("import('./a.js', 1)", "TypeError The second argument to import() must be an object")]
    [InlineData("import('./a.js', { with: 1 })", "TypeError The 'with' option must be an object")]
    [InlineData("import('./a.js', { with: { type: 1 } })", "TypeError Import attribute value must be a string")]
    [InlineData("import('./a.js', { with: { kind: 'x' } })", "TypeError Invalid attribute key \"kind\".")]
    [InlineData("import('./a.js', { with: { type: 'x' } })", "TypeError \"x\" is not a valid module type.")]
    [InlineData("import('./then.js')", "Error taken")]
    public void An_import_that_fails_rejects_and_never_throws(string source, string message)
    {
        ModuleSite site = new(
            new ModuleTexts(("a.js", ""), ("then.js", "export function then(_, no) { no(new Error('taken')); }"))
        );
        site.Evaluate($"const p = {source}; p.catch(e => console.log(e.name, e.message))");
        Assert.Equal(message, site.Output);
    }

    [Fact]
    public void Import_meta_is_the_modules_own_and_resolves_against_it()
    {
        const string Main = """
            import other from './b.js';
            console.log(import.meta === import.meta, import.meta === other, Object.keys(import.meta).join());
            console.log(import.meta.resolve('../x/y.js?z'));
            try { import.meta.resolve('bare'); } catch (e) { console.log(e.name, e.message); }
            """;
        Assert.Equal(
            "true false url,resolve|https://site.test/x/y.js?z|TypeError Failed to resolve module specifier \"bare\"",
            ModuleSite.Run(("in/main.js", Main), ("main.js", "import './in/main.js'"), ("in/b.js", "export default import.meta;"))
        );
    }

    [Fact]
    public void A_json_module_is_its_value_and_no_script()
    {
        const string Main = """
            import data, { default as same } from './data.json' with { type: 'json' };
            const loaded = await import('./data.json', { with: { type: 'json' } });
            console.log(data.list[1], data === same, data === loaded.default, Object.keys(loaded).join());
            await import('./bad.json', { with: { type: 'json' } }).catch(e => console.log(e.name));
            await import('./data.json').catch(e => console.log(e.name));
            """;
        ModuleSite site = new(new ModuleTexts(("main.js", Main), ("data.json", """{ "list": [1, 2] }"""), ("bad.json", "{")));
        site.Load("main.js");
        Assert.Equal("2 true true default|SyntaxError|SyntaxError", site.Output);
        Assert.Equal(["main.js", "data.json (json)", "bad.json (json)", "data.json"], site.Texts.Asked);
    }

    [Fact]
    public void A_module_is_strict_and_has_no_this_and_its_names_are_no_globals()
    {
        const string Main = """
            var hidden = 1; function alsoHidden() {}
            console.log(this, (() => this)(), typeof globalThis.hidden, typeof globalThis.alsoHidden, typeof arguments);
            try { undeclared = 1; } catch (e) { console.log(e.name); }
            """;
        Assert.Equal("undefined undefined undefined undefined undefined|ReferenceError", ModuleSite.Run(("main.js", Main)));
    }

    [Fact]
    public void Without_a_host_a_module_runs_only_when_it_imports_nothing()
    {
        List<string> lines = [];
        ScriptEngine engine = new(new ScriptEngineOptions { Console = (_, text) => lines.Add(text) });
        Assert.Null(
            engine
                .EvaluateModule("export const a = await 1; console.log(import.meta.url)", "file:///a.html", null, _ => { })
                .Error
        );
        engine.RunMicrotasks();
        ScriptError refused = engine.EvaluateModule("\n import a from './a.js'", "file:///a.html", null, _ => { }).Error!;
        Assert.Equal(["file:///a.html"], lines);
        Assert.Equal(
            (true, "Modules are not imported, so the module script does not run.", 2, 2),
            (refused.IsImport, refused.Message, refused.Line, refused.Column)
        );
    }
}
