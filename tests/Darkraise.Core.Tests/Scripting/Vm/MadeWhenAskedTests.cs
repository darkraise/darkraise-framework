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

    // What the last expression gives, as a string.
    private static string Run(string source)
    {
        int last = source.LastIndexOf("; ", StringComparison.Ordinal) + 2;
        ScriptResult result = new ScriptEngine().Evaluate($"{Keys} {source[..last]} String({source[last..]})");
        Assert.Null(result.Error);
        return result.Value.ToString();
    }
}
