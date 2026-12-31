using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting.BuiltIns;

[Trait("Category", "Webview")]
public sealed class TypedArrayTests
{
    [Theory]
    // Construction.
    [InlineData("new Uint8Array(3)", "0,0,0")]
    [InlineData("new Uint8Array([1, 256, -1, '7', 2.9])", "1,0,255,7,2")]
    [InlineData("new Uint8ClampedArray([1.5, 2.5, 300, -4, NaN])", "2,2,255,0,0")]
    [InlineData("new Int8Array([127, 128, 255])", "127,-128,-1")]
    [InlineData("new Uint16Array(new Set([65535, 65536]))", "65535,0")]
    [InlineData("new Int32Array({ length: 2, 0: 2 ** 31, 1: 5 })", "-2147483648,5")]
    [InlineData("new Uint32Array(new Float64Array([-1, 1.5]))", "4294967295,1")]
    [InlineData("new Float32Array([0.1, Infinity])", "0.10000000149011612,Infinity")]
    [InlineData("Uint8Array.from('123', (c, i) => c * (i + 1))", "1,4,9")]
    [InlineData("Int16Array.of(1, 2)", "1,2")]
    [InlineData("new Uint16Array(new Uint8Array([1, 2, 3, 4]).buffer, 2)", "1027")]
    [InlineData("new Uint8Array(new Uint32Array([0x01020304]).buffer)", "4,3,2,1")]
    [InlineData("Uint8Array.BYTES_PER_ELEMENT + Float64Array.prototype.BYTES_PER_ELEMENT", "9")]
    [InlineData("Object.getPrototypeOf(Uint8Array).name", "TypedArray")]
    // Elements as properties.
    [InlineData(
        "(() => { const a = new Uint8Array(2); a[0] = 300; a[5] = 1; a['1'] = 9; a[-1] = 1; a.x = 2; return [a, a[5], a[-1], a.x, Object.keys(a)]; })()",
        "44,9,,,2,0,1,x"
    )]
    [InlineData("(() => { 'use strict'; const a = new Uint8Array(1); a[1] = 1; a['1.5'] = 1; return Object.keys(a); })()", "0")]
    [InlineData("(0 in new Uint8Array(1) && !(1 in new Uint8Array(1)) && !('-0' in new Uint8Array(1)))", "true")]
    [InlineData("JSON.stringify(new Uint8Array([1, 2]))", "{\"0\":1,\"1\":2}")]
    [InlineData(
        "(() => { let sum = 0; for (const x of new Uint8Array([1, 2, 3])) sum += x; for (const i in new Uint8Array(2)) sum += i; return sum; })()",
        "601"
    )]
    [InlineData("[...new Uint8Array([4, 5]).entries()].join('|')", "0,4|1,5")]
    // Methods.
    [InlineData("new Uint8Array([3, 1, 2]).sort()", "1,2,3")]
    [InlineData("new Float64Array([3, NaN, -0, 0, -Infinity, 10]).sort().join()", "-Infinity,0,0,3,10,NaN")]
    [InlineData("Object.is(new Float64Array([0, -0]).sort()[0], -0)", "true")]
    [InlineData("new Uint8Array([1, 2, 3]).sort((a, b) => b - a)", "3,2,1")]
    [InlineData("new Uint8Array([1, 2, 3]).map((x) => x * 100)", "100,200,44")]
    [InlineData("new Uint8Array([1, 2, 3]).filter((x) => x > 1)", "2,3")]
    [InlineData("new Uint8Array([1, 2, 3]).subarray(1).length", "2")]
    [InlineData("(() => { const a = new Uint8Array([1, 2, 3]); a.subarray(1)[0] = 9; a.slice(1)[1] = 8; return a; })()", "1,9,3")]
    [InlineData(
        "(() => { const a = new Uint8Array(4); a.set([1, 2], 1); a.set(new Float32Array([3.7]), 3); return a; })()",
        "0,1,2,3"
    )]
    [InlineData(
        "(() => { const a = new Uint8Array([1, 2, 3, 4]); a.set(new Uint16Array(a.buffer, 0, 1), 2); return a; })()",
        "1,2,1,4"
    )]
    [InlineData("new Uint8Array([1, 2, 3, 4]).copyWithin(0, 2)", "3,4,3,4")]
    [InlineData("new Uint8Array(4).fill(7, 1, -1)", "0,7,7,0")]
    [InlineData("new Uint8Array([1, 2]).reverse().concat", "")]
    [InlineData(
        "[new Uint8Array([1, 2]).indexOf(2), new Float32Array([NaN]).includes(NaN), new Uint8Array([5]).at(-1)]",
        "1,true,5"
    )]
    [InlineData(
        "new Uint8Array([1, 2]).with(0, 9) + '|' + new Uint8Array([2, 1]).toSorted() + '|' + new Uint8Array([2, 1]).toReversed()",
        "9,2|1,2|1,2"
    )]
    [InlineData("new Uint8Array([1, 2, 3]).reduce((a, b) => a + b)", "6")]
    [InlineData(
        "Object.prototype.toString.call(new Int8Array(1)) + Object.prototype.toString.call(new ArrayBuffer(1))",
        "[object Int8Array][object ArrayBuffer]"
    )]
    [InlineData(
        "(() => { class B extends Uint8Array {} const b = new B([1, 2, 3]); return [b.map((x) => x) instanceof B, b.slice(1) instanceof B, b.subarray(1) instanceof B, b.slice(1), b.toReversed() instanceof B]; })()",
        "true,true,true,2,3,false"
    )]
    [InlineData(
        "(() => { const a = new Uint8Array([1, 2]); a.constructor = { [Symbol.species]: Uint16Array }; const b = a.slice(); return [b.BYTES_PER_ELEMENT, b]; })()",
        "2,1,2"
    )]
    // Buffers and views.
    [InlineData("new ArrayBuffer(8).slice(2, -1).byteLength", "5")]
    [InlineData("[ArrayBuffer.isView(new DataView(new ArrayBuffer(1))), ArrayBuffer.isView([])]", "true,false")]
    [InlineData(
        "(() => { const v = new DataView(new ArrayBuffer(8), 1); v.setInt16(0, -2); v.setFloat32(2, 1.5, true); return [v.getUint8(0), v.getInt16(0), v.getUint16(0, true), v.getFloat32(2, true), v.byteOffset, v.byteLength]; })()",
        "255,-2,65279,1.5,1,7"
    )]
    [InlineData(
        "(() => { const a = new Uint8Array([1, 2, 3]).subarray(1); const b = structuredClone({ a, again: a.buffer }); a[0] = 9; return [b.a, b.a.buffer === b.again, b.a.byteOffset]; })()",
        "2,3,true,1"
    )]
    public void Bytes_are_read_and_written_as_numbers(string source, string expected)
    {
        ScriptResult result = new ScriptEngine().Evaluate($"String({source} ?? '')");

        Assert.Null(result.Error);
        Assert.Equal(expected, result.Value.ToString());
    }

    [Theory]
    [InlineData("Uint8Array(1)", "TypeError: Constructor Uint8Array requires 'new'")]
    [InlineData("new Uint8Array(-1)", "RangeError: Invalid typed array length: -1")]
    [InlineData("new ArrayBuffer(-1)", "RangeError: Array buffer allocation failed")]
    [InlineData("new Uint16Array(new ArrayBuffer(4), 1)", "RangeError: start offset of Uint16Array should be a multiple of 2")]
    [InlineData("new Uint16Array(new ArrayBuffer(3))", "RangeError: byte length of Uint16Array should be a multiple of 2")]
    [InlineData("new Uint8Array(new ArrayBuffer(1), 2)", "RangeError: Start offset 2 is outside the bounds of the buffer")]
    [InlineData("new Uint8Array(new ArrayBuffer(1), 0, 2)", "RangeError: Invalid typed array length: 2")]
    [InlineData("new Uint8Array(1).set([1, 2])", "RangeError: offset is out of bounds")]
    [InlineData("new DataView(new ArrayBuffer(2)).getInt32(0)", "RangeError: Offset is outside the bounds of the DataView")]
    [InlineData("new DataView({})", "TypeError: First argument to DataView constructor must be an ArrayBuffer")]
    [InlineData("Uint8Array.prototype.fill.call([])", "TypeError: fill: this is not a typed array.")]
    [InlineData("Object.freeze(new Uint8Array(1))", "TypeError: Cannot freeze array buffer views with elements")]
    [InlineData("new Uint8Array([Symbol()])", "TypeError: Cannot convert a Symbol value to a number")]
    public void What_does_not_fit_is_refused(string source, string expected)
    {
        ScriptError? error = new ScriptEngine().Evaluate(source).Error;

        Assert.Equal(expected, $"{error?.Name}: {error?.Message}");
    }

    [Theory]
    [InlineData("new ArrayBuffer(2 ** 30)")]
    [InlineData("const a = []; for (;;) a.push(new Uint8Array(1e6));")]
    [InlineData("const a = new Uint8Array(1e6); for (;;) a.slice();")]
    public void Bytes_count_as_the_scripts_memory(string source)
    {
        // Memory is to end it, also where a busy machine takes longer than a task may.
        var limits = new ScriptLimits { TaskTimeout = TimeSpan.FromMinutes(1) };
        var engine = new ScriptEngine(new ScriptEngineOptions { Limits = limits });

        Assert.Equal(ScriptErrorKind.Limit, engine.Evaluate(source).Error?.Kind);
    }
}
