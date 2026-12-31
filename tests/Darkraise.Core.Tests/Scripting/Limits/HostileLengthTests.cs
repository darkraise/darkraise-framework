using Darkraise.Scripting;
using Darkraise.Tests.Scripting.Modules;

namespace Darkraise.Tests.Scripting.Limits;

// What a proxy or a long list makes a built-in keep counts to the task's memory, and its work to the task's time.
[Trait("Category", "Webview")]
public sealed class HostileLengthTests
{
    private const string Endless = "const p = new Proxy([], { get: (t, k) => k === 'length' ? 2 ** 50 : ";

    [Theory]
    [InlineData(Endless + "+k }); JSON.stringify({}, p)")]
    [InlineData(Endless + "'en' }); new Intl.NumberFormat(p)")]
    [InlineData(
        "const p = new Proxy([], { get: (t, k) => k === 'length' ? 1 : p }); JSON.parse('[0, 1]', function (k, v) { if (k === '0') this[1] = p; return v; })"
    )]
    [InlineData(
        Endless
            + "undefined, ownKeys: t => p2 }); const p2 = new Proxy([], { get: (t, k) => k === 'length' ? 2 ** 50 : k }); Reflect.ownKeys(p)"
    )]
    [InlineData(Endless + "undefined }); Reflect.apply(() => 1, null, p)")]
    [InlineData("const p = { length: 2 ** 50 }; new Uint8Array(p)")]
    public void A_list_without_an_end_ends_with_the_memory(string source)
    {
        TimeSpan now = TimeSpan.Zero;
        ScriptError error = Vm.Js.Error(
            source,
            new ScriptEngineOptions
            {
                Clock = () => now += TimeSpan.FromMilliseconds(1),
                Limits = new ScriptLimits { MaxTaskAllocation = 1 << 20 },
            }
        );
        Assert.True(error.Kind == ScriptErrorKind.Limit || error.Message == "Invalid array length", error.ToString());
    }

    [Theory]
    [InlineData("Float64Array", "1.5, NaN, 0, -0, -2, Infinity", "-2,-0,0,1.5,Infinity,NaN")]
    [InlineData("Int32Array", "3, -1, 2, 0, 7, 5", "-1,0,2,3,5,7")]
    [InlineData("BigInt64Array", "3n, -1n, 2n, 0n, 7n, 5n", "-1,0,2,3,5,7")]
    [InlineData("BigUint64Array", "3n, 2n ** 64n - 1n, 2n, 0n, 7n, 5n", "0,2,3,5,7,18446744073709551615")]
    public void A_long_typed_array_is_sorted_by_the_clock(string type, string values, string expected)
    {
        TimeSpan now = TimeSpan.Zero;
        var engine = new ScriptEngine(
            new ScriptEngineOptions
            {
                Clock = () => now += TimeSpan.FromMilliseconds(1),
                Limits = new ScriptLimits { TaskTimeout = TimeSpan.FromMinutes(1) },
            }
        );
        Assert.Null(
            engine
                .Evaluate(
                    $"const v = [{values}]; const a = new {type}(300000); for (let i = 0; i < a.length; i++) a[i] = v[i % 6]"
                )
                .Error
        );
        TimeSpan start = now;
        Assert.Null(engine.Evaluate("a.sort()").Error);
        Assert.InRange((now - start).TotalMilliseconds, 100, 100_000);
        Assert.Equal(
            $"{expected}|true",
            engine
                .Evaluate(
                    "const at = [0, 1, 2, 3, 4, 5].map(i => a[i * 50000]);"
                        + "at.map(x => Object.is(x, -0) ? '-0' : String(x)).join() + '|' + a.every((x, i) => Object.is(x, at[i / 50000 | 0]))"
                )
                .Value.ToString()
        );
    }

    // Each function is looked for among the parameters by its name.
    [Fact]
    public void Many_parameters_and_functions_of_sloppy_code_are_matched_at_once()
    {
        const int Count = 20_000;
        string parameters = string.Join(",", Enumerable.Range(0, Count).Select(i => "p" + i));
        string functions = string.Concat(Enumerable.Range(0, Count).Select(i => $"function f{i}(){{}}"));
        Assert.Equal(
            "9,function",
            Vm.Js.Value(
                $"function f({parameters}) {{ arguments[0]; {functions} function p1() {{}} p0 = 9; return arguments[0] + ',' + typeof arguments[1]; }} f(1, 2)"
            )
        );
    }

    [Fact]
    public void A_module_that_hands_on_many_modules_is_linked_by_the_clock()
    {
        TimeSpan now = TimeSpan.Zero;
        const int Count = 1500;
        string names = string.Join(",", Enumerable.Range(0, Count).Select(i => "n" + i));
        var texts = new ModuleTexts(
            ("main.js", $"import {{ {names} }} from './all.js'; console.log(n7)"),
            ("all.js", string.Concat(Enumerable.Repeat("export * from './one.js';", Count))),
            ("one.js", $"export const {string.Join(",", Enumerable.Range(0, Count).Select(i => $"n{i}={i}"))};")
        );
        var lines = new List<string>();
        var engine = new ScriptEngine(
            new ScriptEngineOptions
            {
                Clock = () => now += TimeSpan.FromMilliseconds(1),
                Console = (_, line) => lines.Add(line),
                ModuleHost = texts,
                Limits = new ScriptLimits { TaskTimeout = TimeSpan.FromMinutes(1) },
            }
        );
        engine.LoadModule(ModuleTexts.AddressOf("main.js"), null, (module, _) => engine.RunModule(module!, static _ => { }));
        Assert.Equal(["7"], lines);
        Assert.InRange(now.TotalMilliseconds, 500, 50_000);
    }

    // Reading the digits back gives the number.
    [Theory]
    [InlineData("10n ** 512n")]
    [InlineData("10n ** 512n - 1n")]
    [InlineData("-(10n ** 1024n)")]
    [InlineData("10n ** 1024n - 1n")]
    [InlineData("10n ** 2048n + 7n")]
    [InlineData("2n ** 20000n")]
    [InlineData("-(3n ** 40000n)")]
    [InlineData("1n << 1700n")]
    [InlineData("(1n << 1048575n) - 1n")]
    public void A_long_big_int_has_its_decimal_digits(string value) =>
        Assert.Equal(
            "true",
            Vm.Js.Value(
                $"const v = {value}; const s = String(v); const digits = s.replace('-', ''); BigInt(s) === v && digits[0] !== '0'"
            )
        );

    [Fact]
    public void The_longest_big_int_is_written_by_the_clock()
    {
        int readings = 0;
        var engine = new ScriptEngine(
            new ScriptEngineOptions
            {
                Clock = () =>
                {
                    readings++;
                    return TimeSpan.Zero;
                },
            }
        );
        Assert.Null(engine.Evaluate("const b = (1n << 1048575n) - 1n").Error);
        readings = 0;
        Assert.Equal("315653", engine.Evaluate("String(b).length").Value.ToString());
        Assert.InRange(readings, 20, 1000);
    }
}
