using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting.Vm;

// What the engine puts off or does in one go where no script can tell: the properties every function has, and the copies of
// plain objects.
[Trait("Category", "Webview")]
public sealed class MadeWhenAskedTests
{
    private const string Keys = "const keys = o => Reflect.ownKeys(o).map(String).join();";

    [Theory]
    [InlineData("function f(a, b) { 'use strict' }; [keys(f), f.length, f.name]", "length,name,prototype,2,f")]
    [InlineData("const f = (a) => a; [keys(f), f.length, f.name, 'prototype' in f]", "length,name,1,f,false")]
    [InlineData("function* f() {}; [keys(f), Object.getPrototypeOf(f()) === f.prototype]", "length,name,prototype,true")]
    [InlineData("class C { static m() {} }; keys(C)", "length,name,prototype,m")]
    [InlineData("const f = () => 1; f.x = 2; [keys(f), Object.keys(f)]", "length,name,x,x")]
    [InlineData("const f = () => 1; delete f.name; [keys(f), f.name === '']", "length,true")]
    [InlineData("const f = () => 1; f.length = 5; f.name = 'g'; [f.length, f.name]", "0,f")]
    [InlineData(
        "function f() {}; const p = f.prototype; [p === f.prototype, p.constructor === f, new f() instanceof f]",
        "true,true,true"
    )]
    [InlineData("const f = () => 1; Object.freeze(f); [Object.isFrozen(f), keys(f), (f.y = 1, f.y)]", "true,length,name,")]
    [InlineData("const f = Math.max; [f.call(null, 1, 2), keys(f), f.length, f.name]", "2,length,name,2,max")]
    [InlineData("Function.prototype.z = 7; const f = () => 1; const z = f.z; delete Function.prototype.z; [z, f.z]", "7,")]
    [InlineData(
        "class A { static s = 3 } class B extends A {} const get = () => B.s; const a = [get(), get()]; B.s = 4; [a, get()]",
        "3,3,4"
    )]
    public void A_function_has_its_own_properties_when_somebody_asks(string source, string expected) =>
        Assert.Equal(expected, Run(source));

    [Theory]
    [InlineData("const a = { x: 1, y: 2 }, b = { ...a }; b.x = 3; b.z = 4; [a.x, keys(a), b.x, keys(b)]", "1,x,y,3,x,y,z")]
    [InlineData("const a = { x: 1, y: 2 }, b = { y: 0, w: 5, ...a }; [keys(b), b.y]", "y,w,x,2")]
    [InlineData("const s = Symbol('s'), a = { [s]: 1, x: 2 }, b = { ...a }; [keys(b), b[s]]", "x,Symbol(s),1")]
    [InlineData("const a = { x: 1, y: 2, z: 3 }, { y, ...b } = a; [y, keys(b), b.z]", "2,x,z,3")]
    [InlineData("const a = { x: 1 }, b = Object.create(null); Object.assign(b, a); [keys(b), Object.getPrototypeOf(b)]", "x,")]
    [InlineData(
        "let log = ''; class C { set y(v) { log += v; } } const b = Object.assign(new C(), { x: 1, y: 2, z: 3 }); [keys(b), log]",
        "x,z,2"
    )]
    [InlineData(
        "const s = Symbol('s'); let log = ''; const b = { set x(v) { log += String(this[s]); } }; Object.assign(b, { [s]: 1, x: 2 }); [log, keys(b)]",
        "undefined,x,Symbol(s)"
    )]
    [InlineData("const a = { x: 1, y: 2 }, b = { set x(v) { delete a.y; } }; Object.assign(b, a); keys(b)", "x")]
    [InlineData(
        "const b = Object.freeze({ x: 0 }); let r; try { Object.assign(b, { x: 1 }) } catch (e) { r = e.name }; r + b.x",
        "TypeError0"
    )]
    [InlineData("const a = { x: 1, y: 2 }; Object.assign(a, a, { x: 3 }); [keys(a), a.x]", "x,y,3")]
    [InlineData("const a = { b: 1, a: 2, [Symbol.iterator]: 0 }; [Object.keys(a), JSON.stringify(a)]", "b,a,{\"b\":1,\"a\":2}")]
    public void A_copy_of_a_plain_object_is_what_its_properties_make_it(string source, string expected) =>
        Assert.Equal(expected, Run(source));

    // What node prints, for the arguments of a call, the names a loop visits and objects of many shapes.
    [Theory]
    [InlineData(
        "(function (a, b) { b = 9; return [arguments.length, arguments[1], arguments[2], arguments['0'], Object.keys(arguments)]; })(1, 2)",
        "2,9,,1,0,1"
    )]
    [InlineData(
        "(function (a) { Object.prototype[3] = 'far'; try { return [arguments[3], 3 in arguments, arguments[1]]; } finally { delete Object.prototype[3]; } })(1, 2)",
        "far,true,2"
    )]
    [InlineData(
        "(function (a) { const s = Array.prototype.slice.call(arguments, 1); a = 7; return [s, arguments[0], Math.max.apply(null, arguments), [...arguments]]; })(1, 2, 3)",
        "2,3,7,7,7,2,3"
    )]
    [InlineData(
        "(function () { 'use strict'; arguments.length = 1; arguments[2] = 'x'; return [[...arguments], Object.getOwnPropertyNames(arguments).join(' '), delete arguments[0], arguments[0]]; })('a', 'b')",
        "a,0 1 2 length callee,true,"
    )]
    [InlineData(
        "(function () { const a = arguments; return [Object.getOwnPropertyNames(a).join(' '), typeof a.callee, a.propertyIsEnumerable('length'), a[Symbol.iterator] === Array.prototype.values, String(a)]; })(5)",
        "0 length callee,function,false,true,[object Arguments]"
    )]
    [InlineData(
        "(function (a) { Object.freeze(arguments); a = 2; return [arguments[0], Object.isFrozen(arguments)]; })(1)",
        "1,true"
    )]
    [InlineData(
        "(function () { let r = ''; for (const k in arguments) r += k; arguments.extra = 1; for (const k in arguments) r += k; return [r, JSON.stringify(arguments)]; })('p', 'q')",
        "0101extra,{\"0\":\"p\",\"1\":\"q\",\"extra\":1}"
    )]
    [InlineData(
        "(() => { const p = { b: 1, c: 2 }; const o = Object.create(p, { b: { value: 0, enumerable: false }, a: { value: 1, enumerable: true } }); let r = ''; for (const k in o) r += k; return r; })()",
        "ac"
    )]
    [InlineData(
        "(() => { const o = { x: 1, y: 2, 3: 3 }; let r = ''; for (const k in o) { r += k; delete o.y; o.z = 1; } return r; })()",
        "3x"
    )]
    [InlineData(
        "(() => { const o = {}; for (let i = 0; i < 40; i++) o['k' + i] = i; const { k0, ...rest } = o; delete o.k5; return [Object.keys(o).length, o.k39, o.k31, o.k32, Object.keys(rest).length, Object.keys({ ...o }).at(-1), 'k5' in o]; })()",
        "39,39,31,32,39,k39,false"
    )]
    [InlineData(
        "(() => { const made = []; for (let i = 0; i < 6000; i++) made.push({ ['p' + i]: i, q: i }); let n = 0; for (let i = 0; i < 6000; i++) n += made[i]['p' + i] - made[i].q; return [n, Object.keys(made[5999])]; })()",
        "0,p5999,q"
    )]
    [InlineData(
        "(() => { const a = { a: 1, b: 2, a: 3, c: 4 }; a.d = 5; return JSON.stringify([a, { x: 1, __proto__: null, y: 2 }.y, { get g() { return 1; }, h: 2 }]); })()",
        "[{\"a\":3,\"b\":2,\"c\":4,\"d\":5},2,{\"g\":1,\"h\":2}]"
    )]
    public void Objects_that_the_engine_makes_short_are_whole_to_a_script(string source, string expected)
    {
        ScriptResult result = new ScriptEngine().Evaluate($"String({source})");
        Assert.Null(result.Error);
        Assert.Equal(expected, result.Value.ToString());
    }

    // What the last expression gives, as a string.
    private static string Run(string source)
    {
        int last = source.LastIndexOf("; ", StringComparison.Ordinal) + 2;
        ScriptResult result = new ScriptEngine().Evaluate($"{Keys} {source[..last]} String({source[last..]})");
        Assert.Null(result.Error);
        return result.Value.ToString();
    }
}
