using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Tests.Scripting.Vm;

[Trait("Category", "Webview")]
public sealed class VmTests
{
    public static TheoryData<double, string> Numbers =>
        new()
        {
            { 0, "0" },
            { -0.0, "0" },
            { 123, "123" },
            { -4.5, "-4.5" },
            { 0.1, "0.1" },
            { 1e21, "1e+21" },
            { 1e20, "100000000000000000000" },
            { 1.5e-7, "1.5e-7" },
            { 0.000001, "0.000001" },
            { 123456.789, "123456.789" },
            { double.NaN, "NaN" },
            { double.NegativeInfinity, "-Infinity" },
            { 5e-324, "5e-324" },
            { 4294967296, "4294967296" },
        };

    [Theory]
    [MemberData(nameof(Numbers))]
    public void Numbers_print_as_ecmascript_says(double value, string expected) =>
        Assert.Equal(expected, NumberFormatter.ToString(value));

    [Theory]
    [InlineData("  12.5\n", 12.5)]
    [InlineData("0x1F", 31)]
    [InlineData("-0x1F", double.NaN)]
    [InlineData(".5e1", 5)]
    [InlineData("5.", 5)]
    [InlineData("1e", double.NaN)]
    [InlineData("+Infinity", double.PositiveInfinity)]
    [InlineData("", 0)]
    [InlineData("1_000", double.NaN)]
    public void Strings_convert_to_numbers_as_ecmascript_says(string text, double expected) =>
        Assert.Equal(expected, NumberFormatter.Parse(text));

    [Fact]
    public void The_completion_value_is_the_last_expression_statement_run()
    {
        Assert.Equal("3", Js.Value("var a = 1; a + 2;"));
        Assert.Equal("done", Js.Value("for (var i = 0; i < 3; i++) 'loop'; 'done'"));
        Assert.Equal("undefined", Js.Value("var x = 5;"));
        Assert.Equal(JsValueKind.Object, new ScriptEngine().Evaluate("({})").Value.Kind);
    }

    [Fact]
    public void Scripts_share_their_globals()
    {
        var lines = new List<string>();
        var engine = new ScriptEngine(new ScriptEngineOptions { Console = (_, text) => lines.Add(text) });
        Assert.True(engine.Evaluate("var shared = 1; let lexical = 2; function hello() { return 'hi'; }").Succeeded);
        Assert.True(engine.Evaluate("console.log(shared, lexical, hello(), globalThis.shared, globalThis.lexical)").Succeeded);
        Assert.Equal("1 2 hi 1 undefined", lines[0]);

        ScriptError redeclared = engine.Evaluate("let shared = 3;").Error!;
        Assert.Equal(("SyntaxError", "Identifier 'shared' has already been declared"), (redeclared.Name, redeclared.Message));
        Assert.Equal("Identifier 'lexical' has already been declared", engine.Evaluate("var lexical;").Error!.Message);
        // A refused script declares nothing.
        Assert.Equal("undefined", engine.Evaluate("typeof neverDeclared").Value.ToString());
    }

    [Fact]
    public void An_uncaught_error_reports_where_it_was_made()
    {
        // The page script-error.html: V8 places a failed read at the property name.
        ScriptError error = Js.Error(
            "const assets = [{ owner: { name: 'Mara' } }, {}];\nfor (var i = 0; i < 2; i++) {\n  const by = assets[i].owner.name;\n}"
        );
        Assert.Equal(ScriptErrorKind.Exception, error.Kind);
        Assert.Equal("TypeError", error.Name);
        Assert.Equal("Cannot read properties of undefined (reading 'name')", error.Message);
        Assert.Equal((3, 30), (error.Line, error.Column));

        ScriptError thrown = Js.Error("function f() {\n  throw new RangeError('far');\n}\nf();");
        Assert.Equal(("RangeError", "far", 2, 9), (thrown.Name, thrown.Message, thrown.Line, thrown.Column));

        ScriptError primitive = Js.Error("\n  throw 'plain';");
        Assert.Equal(("", "plain", 2, 3), (primitive.Name, primitive.Message, primitive.Line, primitive.Column));

        ScriptError undefinedName = Js.Error("var a = 1;\na + missing;");
        Assert.Equal(
            ("ReferenceError", "missing is not defined", 2, 5),
            (undefinedName.Name, undefinedName.Message, undefinedName.Line, undefinedName.Column)
        );
    }

    [Fact]
    public void A_task_past_its_deadline_ends_without_catch_or_finally()
    {
        var now = TimeSpan.Zero;
        var options = new ScriptEngineOptions
        {
            Limits = new ScriptLimits { TaskTimeout = TimeSpan.FromSeconds(1) },
            // Each read of the clock moves it on by 100 ms: the deadline falls at the tenth check.
            Clock = () => now += TimeSpan.FromMilliseconds(100),
        };
        List<string> lines = Js.Lines(
            "try { while (true) {} } catch (e) { console.log('caught'); } finally { console.log('finally'); }",
            options
        );
        Assert.Equal(["Timeout: TimeoutError: The script ran longer than 1000 ms (1:20)"], lines);

        // The engine runs the next task with a fresh deadline.
        var engine = new ScriptEngine(options);
        Assert.Equal(ScriptErrorKind.Timeout, engine.Evaluate("for (;;) {}").Error!.Kind);
        Assert.Equal(
            ScriptErrorKind.Timeout,
            engine.Evaluate("function spin() { spin2(); } function spin2() { for (;;); } spin();").Error!.Kind
        );
        Assert.True(engine.Evaluate("1 + 1").Succeeded);
    }

    [Fact]
    public void Deep_recursion_is_a_range_error_a_script_can_catch()
    {
        // 5,000 frames: the program's and 4,999 calls.
        Assert.Equal(
            "RangeError Maximum call stack size exceeded 4999",
            Js.Output(
                "var depth = 0; function down() { depth++; down(); } try { down(); } catch (e) { console.log(e.name, e.message, depth); }"
            )
        );
        // A built-in converting through itself, with no script frame between, ends in a RangeError too.
        Assert.Equal(
            "RangeError",
            Js.Output("var e = new Error('x'); e.name = e; try { e.toString(); } catch (x) { console.log(x.name); }")
        );
        // A native conversion calling back into script nests the interpreter: capped at 64 levels.
        Assert.Equal(
            "RangeError",
            Js.Output("var o = { valueOf: function () { return +o; } }; try { +o; } catch (e) { console.log(e.name); }")
        );
    }

    [Fact]
    public void Console_levels_reach_the_host()
    {
        var messages = new List<(ScriptConsoleLevel, string)>();
        var engine = new ScriptEngine(new ScriptEngineOptions { Console = (level, text) => messages.Add((level, text)) });
        engine.Evaluate(
            "console.log(1, 'a'); console.warn({}); console.error(null, undefined); console.info(); console.debug(true)"
        );
        Assert.Equal(
            [
                (ScriptConsoleLevel.Log, "1 a"),
                (ScriptConsoleLevel.Warn, "[object Object]"),
                (ScriptConsoleLevel.Error, "null undefined"),
                (ScriptConsoleLevel.Info, ""),
                (ScriptConsoleLevel.Debug, "true"),
            ],
            messages
        );
    }

    [Fact]
    public void Syntax_errors_come_back_before_anything_runs()
    {
        var lines = new List<string>();
        var engine = new ScriptEngine(new ScriptEngineOptions { Console = (_, text) => lines.Add(text) });
        ScriptError error = engine.Evaluate("console.log('ran'); let = ;").Error!;
        Assert.Equal(ScriptErrorKind.Syntax, error.Kind);
        Assert.Empty(lines);
    }

    [Fact]
    public void Values_compare_as_object_is_does()
    {
        Assert.Equal(JsValue.FromNumber(double.NaN), JsValue.FromNumber(double.NaN));
        Assert.NotEqual(JsValue.FromNumber(0), JsValue.FromNumber(-0.0));
        Assert.Equal(JsValue.FromString("a"), (JsValue)"a");
        Assert.True(default(JsValue).IsUndefined);
        Assert.Equal(JsValueKind.Null, JsValue.Null.Kind);
        Assert.Throws<InvalidOperationException>(() => JsValue.True.AsNumber());
        Assert.Equal("true", JsValue.True.ToString());
    }

    [Fact]
    public void Closures_keep_their_own_bindings_across_calls()
    {
        Assert.Equal(
            "1 2 1 b",
            Js.Output(
                """
                function make(label) {
                  let n = 0;
                  const parts = [];
                  return { next: () => ++n, label: () => label };
                }
                const a = make('a'), b = make('b');
                a.next();
                console.log(a.next() - 1, a.next() - 1, b.next(), b.label());
                """
            )
        );
        // A captured catch parameter and a captured block binding inside a loop body.
        Assert.Equal(
            "e0 e1 x0 x1",
            Js.Output(
                """
                var errors = [], blocks = [];
                for (var i = 0; i < 2; i++) {
                  try { throw 'e' + i; } catch (e) { errors[i] = function () { return e; }; }
                  { let x = 'x' + i; blocks[i] = () => x; }
                }
                console.log(errors[0](), errors[1](), blocks[0](), blocks[1]());
                """
            )
        );
    }
}
