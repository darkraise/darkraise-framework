using Darkraise.Scripting;
using Darkraise.Tests.Scripting.Modules;

namespace Darkraise.Tests.Scripting.BuiltIns;

// What a script threw or rejected is described for the report without asking it: no description runs a script or throws.
[Trait("Category", "Webview")]
public sealed class HostileErrorTests
{
    private const string Revoked =
        "function revoked(target) { const { proxy, revoke } = Proxy.revocable(target, {}); revoke(); return proxy; }";

    // Every operation of it says so.
    private const string Trapped =
        "function trapped(target) { return new Proxy(target, new Proxy({}, { get(_, trap) { asked = trap; throw 'asked ' + trap; } })); }";

    private const string Setup = "var asked = 'none';" + Revoked + Trapped;

    public static TheoryData<string, string> Values =>
        new()
        {
            { "revoked({})", ": #<Object>" },
            { "revoked([])", ": #<Object>" },
            { "revoked(() => {})", ": #<Function>" },
            { "trapped({ message: 'm' })", ": #<Object>" },
            { "trapped([])", ": #<Object>" },
            { "trapped(class A {})", ": #<Function>" },
            { "Object.create(trapped({}))", ": #<Object>" },
            { "Object.create(revoked({}))", ": #<Object>" },
            { "Object.setPrototypeOf(new Error(), revoked({}))", ": " },
            { "({ get name() { asked = 'name' }, get message() { throw asked = 'message' } })", ": #<Object>" },
            { "({ name: trapped({}), message: revoked({}) })", ": #<Object>" },
            { "({ toString() { throw asked = 'text' }, [Symbol.toPrimitive]: 1, message: Symbol('s') })", ": #<Object>" },
            { "Object.create(null)", ": #<Object>" },
            { "Symbol('s')", ": Symbol(s)" },
            { "Symbol()", ": Symbol()" },
            { "12n", ": 12" },
            { "2n ** 20000n", ": (a BigInt)" },
            { "'ab'.repeat(100000) + 'c'.repeat(300)", ": (a string of 200300 characters)" },
            { "let o = {}; for (let i = 0; i < 5000; i++) o = { __proto__: o }; o", ": #<Object>" },
        };

    [Theory]
    [MemberData(nameof(Values))]
    public void A_value_is_described_without_being_asked(string value, string description)
    {
        // The last statement of the text gives the value.
        int last = value.LastIndexOf("; ", StringComparison.Ordinal) is var at && at > 0 && value[0] == 'l' ? at + 2 : 0;
        string made = value[..last] + "var value = " + value[last..] + ";";
        var rejected = new List<ScriptError>();
        var lines = new List<string>();
        var engine = new ScriptEngine(
            new ScriptEngineOptions { UnhandledRejection = rejected.Add, Console = (_, text) => lines.Add(text) }
        );
        Assert.Null(engine.Evaluate(Setup + made).Error);

        Assert.Equal(description, Described(engine.Evaluate("throw value").Error!));
        Assert.Null(engine.Evaluate("Promise.reject(value); (async () => { throw value })();").Error);
        Assert.Null(engine.RunMicrotasks());
        Assert.Equal([description, description], rejected.Select(Described));

        Assert.Null(engine.Evaluate("Promise.resolve().then(() => { throw value })").Error);
        Assert.Null(engine.RunMicrotasks());
        Assert.Equal(description, Described(rejected[^1]));

        ScriptResult shown = engine.Evaluate("asked = 'none'; console.log(value); [value].map(String); asked");
        Assert.True(lines.Count == 1);
        Assert.Null(engine.StoppedBy);
        Assert.True(shown.Error is null or { Kind: ScriptErrorKind.Exception });
    }

    [Theory]
    [InlineData("throw revoked({})", "uncaught: : #<Object>")]
    [InlineData("await 0; throw revoked({})", "late: : #<Object>")]
    [InlineData("await 0; throw trapped([])", "late: : #<Object>")]
    [InlineData("import * as self from './main.js'; throw self; export let message = 1", "uncaught: : #<Module>")]
    public void A_module_that_ends_with_one_is_described_too(string text, string description) =>
        Assert.Equal(description, ModuleSite.Run(("main.js", Setup + text)));

    [Fact]
    public void An_error_text_of_a_built_in_asks_nothing()
    {
        const string Tries = """
            const texts = [];
            const o = Object.create(trapped({}));
            function A() {}
            const named = { constructor: new Proxy(A, { getOwnPropertyDescriptor(t, k) { asked = k; } }) };
            for (const make of [() => new Set(revoked([])), () => new Map([trapped({})]), () => new Map([named][Symbol.iterator]().next()), () => named(), () => o()])
                try { make(); texts.push('none'); } catch (e) { texts.push(typeof e === 'string' ? e : e.name); }
            texts.join() + '|' + asked
            """;
        Assert.Equal(
            "TypeError,asked get,TypeError,TypeError,TypeError|get",
            new ScriptEngine().Evaluate(Setup + Tries).Value.ToString()
        );
    }

    [Fact]
    public void No_more_than_a_thousand_rejections_of_one_checkpoint_are_told()
    {
        int told = 0;
        var engine = new ScriptEngine(new ScriptEngineOptions { UnhandledRejection = _ => told++ });
        engine.Evaluate("for (let i = 0; i < 1500; i++) Promise.reject(i)");
        engine.RunMicrotasks();
        Assert.Equal(1000, told);
        engine.RunMicrotasks();
        Assert.Equal(1000, told);
    }

    private static string Described(ScriptError error) => $"{error.Name}: {error.Message}";
}
