using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting.Language;

// What the standard's Annex B and mapped arguments mean for code without "use strict". Expected values are Node 24's.
[Trait("Category", "Webview")]
public sealed class SloppyCodeTests
{
    [Theory]
    [InlineData("function f() { if (true) { function g() { return 1 } } return g() } f()", "1")]
    [InlineData("typeof h + (() => { { function h() { return 2 } } return typeof h })(); ", "undefinedfunction")]
    [InlineData("if (true) { function top() { return 3 } } top() + typeof globalThis.top", "3function")]
    [InlineData(
        "function f() { const before = typeof g; { function g() {} } return before + typeof g } f()",
        "undefinedfunction"
    )]
    [InlineData("function f(g) { { function g() {} } return g } f(5)", "5")]
    [InlineData("function f() { let g = 1; { function g() {} } return g } f()", "1")]
    [InlineData("function f() { { let g = 1; { function g() {} } } return typeof g } f()", "undefined")]
    [InlineData("function f() { try { throw 1 } catch (g) { { function g() { return 7 } } } return g() } f()", "7")]
    [InlineData("function f() { 'use strict'; { function g() {} } return typeof g } f()", "undefined")]
    [InlineData("function f() { { async function g() {} } return typeof g } f()", "undefined")]
    [InlineData(
        "function f(x) { switch (x) { case 1: function g() { return 'one' } break; default: function k() {} } return typeof g + typeof k } f(1) + f(2)",
        "functionundefinedundefinedfunction"
    )]
    [InlineData("function f() { { function g() { return 1 } g = 2; } return typeof g } f()", "function")]
    [InlineData("function f() { if (1) function g() { return 4 } return g() } f()", "4")]
    [InlineData(
        "function f() { var r = []; for (var i = 0; i < 2; i++) { function g() { return i } r.push(g) } return (r[0] === r[1]) + ',' + (g === r[1]) } f()",
        "false,true"
    )]
    [InlineData("function f() { { function g() { return 1 } } { function g() { return 2 } } return g() } f()", "2")]
    [InlineData("const f = (a = 1) => { { function g() { return a } } return g() }; f()", "1")]
    public void A_function_in_a_block_is_known_around_it(string script, string expected) =>
        Assert.Equal(expected, new ScriptEngine().Evaluate(script).Value.ToString());

    [Fact]
    public void A_constant_of_an_earlier_script_stays()
    {
        var engine = new ScriptEngine();
        engine.Evaluate("const g = 1; let h = 2;");
        ScriptResult result = engine.Evaluate("{ function g() {} function h() {} } g + h");
        Assert.Null(result.Error);
        Assert.Equal("3", result.Value.ToString());
    }

    [Theory]
    [InlineData("function f(a, b) { a = 5; return arguments[0] + ',' + arguments.length } f(1)", "5,1")]
    [InlineData("function f(a) { arguments[0] = 7; return a } f(1)", "7")]
    [InlineData(
        "function f(a, b) { b = 5; arguments[1] = 6; return [a, b, arguments[1], 1 in arguments].join() } f(1)",
        "1,5,6,true"
    )]
    [InlineData("function f(a) { 'use strict'; a = 5; return arguments[0] } f(1)", "1")]
    [InlineData("function f(a, b = 1) { a = 5; return arguments[0] } f(1)", "1")]
    [InlineData("function f(a) { delete arguments[0]; a = 5; arguments[0] = 6; return a + ',' + arguments[0] } f(1)", "5,6")]
    [InlineData("function f(a) { a = 2; Object.freeze(arguments); a = 3; return arguments[0] } f(1)", "2")]
    [InlineData(
        "function f(a) { Object.defineProperty(arguments, '0', { writable: false }); a = 3; return arguments[0] } f(1)",
        "1"
    )]
    [InlineData("function f(a, a) { a = 9; return arguments[0] + ',' + arguments[1] } f(1, 2)", "1,9")]
    [InlineData(
        "function g() { return [].join.call(arguments) } function f(a, b) { a = a || 'x'; [b] = ['y']; return g.apply(null, arguments) } f(0, 0)",
        "x,y"
    )]
    [InlineData("function f(a) { (() => { a++ })(); return arguments[0] } f(1)", "2")]
    [InlineData(
        "function f(a) { a = 4; return JSON.stringify(arguments) + Object.keys(arguments) + [...arguments] } f(1, 2)",
        "{\"0\":4,\"1\":2}0,14,2"
    )]
    [InlineData("function f(a) { function a() {} return typeof arguments[0] + arguments.length } f(1)", "function1")]
    [InlineData("function* f(a) { a = 3; yield arguments[0]; arguments[0] = 4; yield a } [...f(1)].join()", "3,4")]
    public void An_argument_and_its_parameter_are_one_variable(string script, string expected) =>
        Assert.Equal(expected, new ScriptEngine().Evaluate(script).Value.ToString());
}
