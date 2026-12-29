using Darkraise.Scripting;
using Darkraise.Tests.Scripting.Vm;

namespace Darkraise.Tests.Scripting.BuiltIns;

// What a page's author reads when a built-in refuses: V8's words. The differential scripts compare names only.
[Trait("Category", "Webview")]
public sealed class BuiltInErrorTests
{
    [Theory]
    [InlineData("const a = [1]; a.map('x')", "TypeError: string \"x\" is not a function")]
    [InlineData("[1].forEach()", "TypeError: undefined is not a function")]
    [InlineData("[].reduce((a, b) => a)", "TypeError: Reduce of empty array with no initial value")]
    [InlineData("[2, 1].sort(null)", "TypeError: The comparison function must be either a function or undefined: null")]
    [InlineData("[1].with(3, 0)", "RangeError: Invalid index : 3")]
    [InlineData("Array.prototype.map.call(null, (x) => x)", "TypeError: Array.prototype.map called on null or undefined")]
    [InlineData("Array.from(null)", "TypeError: object null is not iterable (cannot read property Symbol(Symbol.iterator))")]
    [InlineData("Object.fromEntries(5)", "TypeError: number 5 is not iterable (cannot read property Symbol(Symbol.iterator))")]
    [InlineData("Object.fromEntries([1])", "TypeError: Iterator value 1 is not an entry object")]
    [InlineData("Object.keys(null)", "TypeError: Cannot convert undefined or null to object")]
    [InlineData("Object.create(1)", "TypeError: Object prototype may only be an Object or null: 1")]
    [InlineData("Object.setPrototypeOf(Object.freeze({}), {})", "TypeError: #<Object> is not extensible")]
    [InlineData("const a = {}; a.__proto__ = Object.create(a)", "TypeError: Cyclic __proto__ value")]
    [InlineData("Object.defineProperty({}, 'a', { get: 1 })", "TypeError: Getter must be a function: 1")]
    [InlineData("Object.defineProperty(Object.freeze({ a: 1 }), 'a', { value: 2 })", "TypeError: Cannot redefine property: a")]
    [InlineData(
        "Object.defineProperty(Object.freeze({}), 'a', {})",
        "TypeError: Cannot define property a, object is not extensible"
    )]
    [InlineData("Object.freeze([1]).push(2)", "TypeError: Cannot add property 1, object is not extensible")]
    [InlineData("Object.freeze([1]).pop()", "TypeError: Cannot delete property '0' of [object Array]")]
    [InlineData(
        "'use strict'; Object.freeze([1])[0] = 2",
        "TypeError: Cannot assign to read only property '0' of object '[object Array]'"
    )]
    [InlineData("'use strict'; Object.seal([1]).length = 0", "TypeError: Cannot delete property '0' of [object Array]")]
    [InlineData("'use strict'; Object.freeze([]).map = 0", "TypeError: Cannot add property map, object is not extensible")]
    [InlineData("(() => 1).apply(null, 1)", "TypeError: CreateListFromArrayLike called on non-object")]
    [InlineData("Array.prototype.join.bind.call(1)", "TypeError: Bind must be called on a function")]
    [InlineData("1 instanceof 1", "TypeError: Right-hand side of 'instanceof' is not an object")]
    [InlineData("Function('return 1')", "TypeError: Code generation from strings disallowed for this context")]
    public void Refusals_read_as_in_v8(string source, string expected)
    {
        ScriptError error = Js.Error(source);
        Assert.Equal(expected, $"{error.Name}: {error.Message}");
    }

    [Fact]
    public void A_refusal_is_placed_at_the_call()
    {
        ScriptError error = Js.Error("const rows = [1];\n  rows.map('x');");
        Assert.Equal((2, 8), (error.Line, error.Column));
    }

    [Fact]
    public void An_error_inside_a_callback_is_placed_there()
    {
        ScriptError error = Js.Error("const rows = [{ n: 1 }, null];\nrows.map((row) =>\n  row.n);");
        Assert.Equal(("TypeError", 3, 7), (error.Name, error.Line, error.Column));
    }

    [Fact]
    public void An_error_inside_a_callback_called_often_is_placed_there()
    {
        ScriptError error = Js.Error(
            "const rows = Array.from({ length: 200 }, (_, n) => n < 199 ? { n } : null);\nrows.map((row) =>\n  row.n);"
        );
        Assert.Equal(("TypeError", 3, 7), (error.Name, error.Line, error.Column));
    }
}
