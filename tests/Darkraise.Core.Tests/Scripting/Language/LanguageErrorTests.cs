using Darkraise.Scripting;
using Darkraise.Tests.Scripting.Vm;

namespace Darkraise.Tests.Scripting.Language;

[Trait("Category", "Webview")]
public sealed class LanguageErrorTests
{
    // Message and place as V8 (Node 24) reports them.
    [Theory]
    [InlineData("const obj={}; for (const x of obj) ;", 31, "TypeError: obj is not iterable")]
    [InlineData("for (const x of 5) ;", 17, "TypeError: 5 is not iterable")]
    [InlineData("const obj={}; [...obj]", 19, "TypeError: obj is not iterable")]
    [InlineData("const obj={}; const [a] = obj;", 27, "TypeError: obj is not iterable")]
    [InlineData(
        "function f([a]){} f()",
        12,
        "TypeError: undefined is not iterable (cannot read property Symbol(Symbol.iterator))"
    )]
    [InlineData(
        "const obj={}; const {a} = obj.x;",
        22,
        "TypeError: Cannot destructure property 'a' of 'obj.x' as it is undefined."
    )]
    [InlineData("const obj={}; const {} = obj.x;", 21, "TypeError: Cannot destructure 'obj.x' as it is undefined.")]
    [InlineData("const {a:{b}} = {};", 11, "TypeError: Cannot read properties of undefined (reading 'b')")]
    [InlineData("let a; ({a} = null);", 10, "TypeError: Cannot destructure property 'a' of 'null' as it is null.")]
    [InlineData("function f({a}){} f()", 13, "TypeError: Cannot destructure property 'a' of 'undefined' as it is undefined.")]
    [InlineData("class A {} A()", 12, "TypeError: Class constructor A cannot be invoked without 'new'")]
    [InlineData(
        "const obj = {}; class A extends obj {}",
        33,
        "TypeError: Class extends value #<Object> is not a constructor or null"
    )]
    [InlineData("class A extends A {}", 17, "ReferenceError: Cannot access 'A' before initialization")]
    [InlineData(
        "class A extends Object { constructor(){ this.x = 1 } } new A",
        41,
        "ReferenceError: Must call super constructor in derived class before accessing 'this' or returning from derived constructor"
    )]
    [InlineData(
        "class A extends Object { constructor(){ super(); super() } } new A",
        50,
        "ReferenceError: Super constructor may only be called once"
    )]
    [InlineData(
        "'use strict'; const o = { get a(){ return 1 } }; o.a = 2;",
        52,
        "TypeError: Cannot set property a of #<Object> which has only a getter"
    )]
    [InlineData("const o = { m(){} }; new o.m()", 22, "TypeError: o.m is not a constructor")]
    [InlineData("const o = { get a(){ throw new Error('x') } }; o.a", 28, "Error: x")]
    public void Uncaught_errors_read_as_in_v8(string source, int column, string expected)
    {
        ScriptError error = Js.Error(source);
        Assert.Equal((expected, 1, column), ($"{error.Name}: {error.Message}", error.Line, error.Column));
    }

    [Fact]
    public void A_long_value_is_cut_in_a_message()
    {
        ScriptError error = Js.Error("var key = 'k'; for (let i = 0; i < 12; i++) key += key; null[key]");
        Assert.InRange(error.Message.Length, 200, 300);
        Assert.StartsWith("Cannot read properties of null (reading 'kkkk", error.Message);
    }

    [Theory]
    [InlineData("new Intl.NumberFormat('en', { style: key })", "Value kkkk")]
    [InlineData("new Intl.NumberFormat('en', { useGrouping: key })", "Value kkkk")]
    [InlineData("new Intl.NumberFormat('en', { style: 'currency', currency: key })", "Invalid currency code : kkkk")]
    [InlineData("new Intl.DateTimeFormat('en', { timeZone: key })", "Invalid time zone specified: kkkk")]
    [InlineData("new Intl.PluralRules('en', { type: key })", "Value kkkk")]
    public void A_long_option_is_cut_in_a_message(string call, string start)
    {
        ScriptError error = Js.Error($"const key = 'k'.repeat(4096); {call}");
        Assert.InRange(error.Message.Length, 200, 300);
        Assert.StartsWith(start, error.Message);
    }
}
