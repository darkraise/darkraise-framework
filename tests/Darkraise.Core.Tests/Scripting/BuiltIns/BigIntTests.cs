using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting.BuiltIns;

// Expected values are Node 24's.
[Trait("Category", "Webview")]
public sealed class BigIntTests
{
    [Theory]
    [InlineData(
        "[1n, 0xFFn, 0b101n, 0o17n, 1_000n, -5n, 123456789012345678901234567890n].join()",
        "1,255,5,15,1000,-5,123456789012345678901234567890"
    )]
    [InlineData("typeof 1n + typeof Object(1n) + Object.prototype.toString.call(1n)", "bigintobject[object BigInt]")]
    [InlineData(
        "[7n / 2n, -7n / 2n, -7n % 3n, 2n ** 100n, 5n - 8n, 3n * -4n].join()",
        "3,-3,-1,1267650600228229401496703205376,-3,-12"
    )]
    [InlineData(
        "[1n << 70n, -5n >> 1n, 1n << -1n, -1n >> 999999999999n, 6n & 3n, 6n | -8n, 5n ^ 1n, ~5n].join()",
        "1180591620717411303424,-3,0,-1,2,-2,4,-6"
    )]
    [InlineData(
        "[1n == 1, 1n === 1, 1n == '1', 2n > 1, 1n < 1.5, 1n < '2', 0n == '', 1n == 'x', 2n ** 64n > 1e19, 1n < NaN, 1n >= NaN].join()",
        "true,false,true,true,true,true,true,false,true,false,false"
    )]
    [InlineData(
        "[1n === 1n, Object.is(0n, -0n), [1n].includes(1n), [2n].indexOf(2n), new Set([1n, 1n, 1]).size, new Map([[9n, 'a']]).get(9n)].join()",
        "true,true,true,0,2,a"
    )]
    [InlineData("[0n ? 1 : 2, 1n ? 1 : 2, !0n, 0n || 'x', 1n && 'y'].join()", "2,1,true,x,y")]
    [InlineData("let a = 5n; const o = { b: 1n }; [a++, a, ++a, a--, -a, o.b++, --o.b, o.b += 2n].join()", "5,6,7,7,-6,1,1,3")]
    [InlineData("'' + 1n + `${2n}` + ({ 3n: 'k' })[3] + ({ [4n]: 'c' })['4']", "12kc")]
    [InlineData(
        "[BigInt(10), BigInt('0x10'), BigInt(' 12 '), BigInt(true), BigInt(''), BigInt(2 ** 60), BigInt('-3')].join()",
        "10,16,12,1,0,1152921504606846976,-3"
    )]
    [InlineData(
        "[BigInt.asIntN(8, 255n), BigInt.asUintN(8, -1n), BigInt.asIntN(64, 2n ** 63n), BigInt.asUintN(64, -1n), BigInt.asIntN(0, 5n), BigInt.asIntN(3, 25n)].join()",
        "-1,255,-9223372036854775808,18446744073709551615,0,1"
    )]
    [InlineData(
        "[(255n).toString(16), (-255n).toString(2), (35n).toString(36), (2n ** 80n).toString(7), (1234567n).toLocaleString(), (-123n).toLocaleString()].join('|')",
        "ff|-11111111|z|24253152245551365624443563564|1,234,567|-123"
    )]
    [InlineData(
        "[Number(2n ** 53n + 1n), Number(2n ** 53n + 3n), Number(-(2n ** 1024n)), parseInt('12n'), Number(5n)].join()",
        "9007199254740992,9007199254740996,-Infinity,12,5"
    )]
    [InlineData("[3n, 1n, 10n, 2].sort((a, b) => a < b ? -1 : a > b ? 1 : 0).join()", "1,2,3,10")]
    [InlineData(
        "function f(n) { let r = 1n; for (let i = 1n; i <= n; i++) r *= i; return r } for (let i = 0; i < 100; i++) f(5n); f(25n).toString()",
        "15511210043330985984000000"
    )]
    [InlineData(
        "function g(x, y) { let t = 0; for (let i = 0; i < 300; i++) t = (x + y) * x - y; return t } g(1, 2); g(2n, 3n).toString() + g(-0, 0)",
        "70"
    )]
    [InlineData("BigInt.prototype.toJSON = function () { return this.toString() }; JSON.stringify({ a: 1n })", "{\"a\":\"1\"}")]
    [InlineData("const m = structuredClone({ a: 7n, b: Object(8n) }); typeof m.a + m.a + typeof m.b + m.b", "bigint7object8")]
    [InlineData("String(1n.toFixed === undefined && 5n.constructor === BigInt)", "true")]
    public void Counts(string script, string expected) =>
        Assert.Equal(expected, new ScriptEngine().Evaluate(script).Value.ToString());

    [Theory]
    [InlineData("1n + 1", "TypeError: Cannot mix BigInt and other types, use explicit conversions")]
    [InlineData("2 * 2n", "TypeError: Cannot mix BigInt and other types, use explicit conversions")]
    [InlineData("+1n", "TypeError: Cannot convert a BigInt value to a number")]
    [InlineData("Math.max(1n)", "TypeError: Cannot convert a BigInt value to a number")]
    [InlineData("1n / 0n", "RangeError: Division by zero")]
    [InlineData("1n % 0n", "RangeError: Division by zero")]
    [InlineData("2n ** -1n", "RangeError: Exponent must be non-negative")]
    [InlineData("1n >>> 0n", "TypeError: BigInts have no unsigned right shift, use >> instead")]
    [InlineData("BigInt(1.5)", "RangeError: The number 1.5 cannot be converted to a BigInt because it is not an integer")]
    [InlineData("BigInt('1x')", "SyntaxError: Cannot convert 1x to a BigInt")]
    [InlineData("BigInt(undefined)", "TypeError: Cannot convert undefined to a BigInt")]
    [InlineData("BigInt(Symbol('s'))", "TypeError: Cannot convert Symbol(s) to a BigInt")]
    [InlineData("BigInt.asIntN(8, 1)", "TypeError: Cannot convert 1 to a BigInt")]
    [InlineData("new BigInt(1)", "TypeError: BigInt is not a constructor")]
    [InlineData("JSON.stringify(1n)", "TypeError: Do not know how to serialize a BigInt")]
    [InlineData("new BigInt64Array(1)[0] = 1", "TypeError: Cannot convert 1 to a BigInt")]
    [InlineData("new BigInt64Array(new Uint8Array(1))", "TypeError: Cannot mix BigInt and other types, use explicit conversions")]
    public void Refuses(string script, string expected) =>
        Assert.Equal(
            expected,
            new ScriptEngine().Evaluate($"let e = ''; try {{ {script} }} catch (x) {{ e = String(x) }} e").Value.ToString()
        );

    [Theory]
    [InlineData("const a = new BigInt64Array(2); a[0] = -1n; a[1] = 2n ** 63n; a.join()", "-1,-9223372036854775808")]
    [InlineData(
        "const b = BigUint64Array.of(-1n, 3n, 2n); [b.length, b.toSorted().join(), b.with(0, 1n).join(), b.BYTES_PER_ELEMENT].join('|')",
        "3|2,3,18446744073709551615|1,3,2|8"
    )]
    [InlineData(
        "const c = new BigInt64Array([3n, -1n, 2n]); [c.sort().join(), c.reverse().join(), c.map(x => x * 2n).join(), c.filter(x => x > 0n).join(), c.fill(9n, 1).join(), c.includes(9n), c.indexOf(3n)].join('|')",
        "-1,2,3|3,2,-1|6,4,-2|3,2|3,9,9|true|0"
    )]
    [InlineData("new BigUint64Array(new BigInt64Array([-1n])).join()", "18446744073709551615")]
    [InlineData(
        "const v = new DataView(new ArrayBuffer(8)); v.setBigInt64(0, -2n); [v.getUint8(7), v.getBigUint64(0), v.getBigInt64(0), v.getBigInt64(0, true)].join()",
        "254,18446744073709551614,-2,-72057594037927937"
    )]
    public void Has_arrays_of_64_bits(string script, string expected) =>
        Assert.Equal(expected, new ScriptEngine().Evaluate(script).Value.ToString());

    // Node's limit is a thousand times larger.
    [Theory]
    [InlineData("1n << 1048576n")]
    [InlineData("2n ** 99999999999n")]
    [InlineData("let x = 3n; while (true) x *= x;")]
    [InlineData("BigInt('9'.repeat(400000))")]
    [InlineData("BigInt('0x' + 'f'.repeat(400000))")]
    [InlineData("BigInt.asUintN(2000000, -1n)")]
    public void Has_a_largest_number(string script) =>
        Assert.Equal(
            "RangeError: Maximum BigInt size exceeded",
            new ScriptEngine().Evaluate($"let e = ''; try {{ {script} }} catch (x) {{ e = String(x) }} e").Value.ToString()
        );

    [Theory]
    [InlineData("1.5n")]
    [InlineData("1e3n")]
    [InlineData("010n")]
    [InlineData("1nx")]
    public void Refuses_a_literal(string script) => Assert.NotNull(new ScriptEngine().Evaluate(script).Error);

    [Fact]
    public void The_memory_of_large_numbers_is_counted()
    {
        var engine = new ScriptEngine(new ScriptEngineOptions { Limits = new ScriptLimits { MaxLiveBytes = 8 * 1024 * 1024 } });
        ScriptResult result = engine.Evaluate("const all = []; for (let i = 0n; ; i++) all.push((1n << 1000000n) + i);");
        Assert.Contains("hold more than", result.Error!.Message, StringComparison.OrdinalIgnoreCase);
    }
}
