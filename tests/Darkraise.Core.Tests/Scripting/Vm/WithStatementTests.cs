using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting.Vm;

// The expected values are Chrome's.
[Trait("Category", "Webview")]
public sealed class WithStatementTests
{
    private const string Watched = """
        var log = [];
        function watched(target) {
          return new Proxy(target, new Proxy({}, { get: (_, trap) => (target, key, ...rest) => {
            log.push(`${trap} ${String(key)}`);
            return Reflect[trap](target, key, ...rest);
          } }));
        }
        var target = { x: 1, f() { return this === object ? 'object' : 'other'; } };
        var object = watched(target);
        var y = 5;

        """;

    [Theory]
    [InlineData("var o={x:1};with(o){eval('var x=2')}return [o.x,x]", "[2,null]")]
    [InlineData("var o={x:1};with(o){eval('x=4;y1=5')}return [o.x,y1]", "[4,5]")]
    [InlineData("return (function(){with({f:function(){return this.v},v:3}){return eval('f()')}})()", "3")]
    [InlineData("var r=[];for(var k in {a:1,b:2})with({k:k+k})r.push(k);return r", """["aa","bb"]""")]
    [InlineData("with({a:1})with({b:2})return (function(){return a+b})()", "3")]
    [InlineData("var fs;with({a:1}){fs=()=>a++}return [fs(),fs()]", "[1,2]")]
    [InlineData("with({}){var v=3}return v", "3")]
    [InlineData("with({v:1}){var v=3}return String(v)", "undefined")]
    [InlineData("with([1,2,3])return typeof keys+length+join('-')", "undefined31-2-3")]
    [InlineData("var keys=5;with([1])return keys", "5")]
    [InlineData("a:with({x:1}){break a}return 2", "2")]
    [InlineData("for(var i=0;i<3;i++)with({i:i}){if(i==1)continue}return i", "3")]
    [InlineData("with({x:1}){try{return x}finally{x=2}}", "1")]
    [InlineData("with({x:1}){let x=2;{return x}}", "2")]
    [InlineData("with({x:1}){class x{};return typeof x}", "function")]
    [InlineData("with({y:1}){try{throw 3}catch(y){return y}}", "3")]
    [InlineData("return (function(){with({get a(){return this.b},b:9})return a})()", "9")]
    [InlineData("return (function(){with({set a(v){this.b=v},b:9}){a=1;return b}})()", "1")]
    [InlineData("with({x:'q'}){return `${x}${typeof x}`}", "qstring")]
    [InlineData("with({x:1}){return {x,y:x}}", """{"x":1,"y":1}""")]
    [InlineData("var o={};with(o){[o.a,b2]=[1,2]}return [o.a,b2]", "[1,2]")]
    [InlineData("var o={a:1};with(o){({a}={a:7})}return o", """{"a":7}""")]
    [InlineData("return (function(){with({f:()=>1}){return new (function(){this.z=f()})().z}})()", "1")]
    [InlineData("with({Date2:Date}){return typeof new Date2().getTime()}", "number")]
    [InlineData("var o={n:1};with(o){n++;++n;n**=2;n||=5;n&&=n+1}return o.n", "10")]
    [InlineData("var o={n:1};with(o){return n++ + n}", "3")]
    [InlineData("return (function(){with({arguments:5})return arguments})()", "5")]
    [InlineData("return (function(){with({}){return arguments.length}}.bind(null,1))()", "1")]
    [InlineData("return (function(){with({this2:1})return this===globalThis})()", "true")]
    [InlineData("var o={x:1};with(o){delete x;return typeof x}", "undefined")]
    [InlineData("with({x:1}){var f=function x(){return typeof x};return f()}", "function")]
    [InlineData("with(1)return toFixed(2)", "1.00")]
    public void Names_in_it_are_looked_up_in_the_object_first(string body, string expected)
    {
        Assert.Equal(expected, TextCode.Result(body));
    }

    [Theory]
    [InlineData("x", "has x, get Symbol(Symbol.unscopables), get x")]
    [InlineData("y", "has y")]
    [InlineData("typeof x", "has x, get Symbol(Symbol.unscopables), get x")]
    [InlineData("typeof missing", "has missing")]
    [InlineData("f()", "has f, get Symbol(Symbol.unscopables), get f")]
    [InlineData("f?.()", "has f, get Symbol(Symbol.unscopables), get f")]
    [InlineData("f`a`", "has f, get Symbol(Symbol.unscopables), get f")]
    [InlineData("x = 2", "has x, get Symbol(Symbol.unscopables), set x, getOwnPropertyDescriptor x, defineProperty x")]
    [InlineData("var x = 2", "has x, get Symbol(Symbol.unscopables), set x, getOwnPropertyDescriptor x, defineProperty x")]
    [InlineData(
        "x += 2",
        "has x, get Symbol(Symbol.unscopables), get x, has x, get Symbol(Symbol.unscopables), set x, getOwnPropertyDescriptor x, defineProperty x"
    )]
    [InlineData(
        "x++",
        "has x, get Symbol(Symbol.unscopables), get x, has x, get Symbol(Symbol.unscopables), set x, getOwnPropertyDescriptor x, defineProperty x"
    )]
    [InlineData("x ??= 2", "has x, get Symbol(Symbol.unscopables), get x")]
    [InlineData("undefined", "has undefined")]
    [InlineData("delete x", "has x, get Symbol(Symbol.unscopables), deleteProperty x")]
    [InlineData("delete missing", "has missing")]
    [InlineData(
        "for (x in { a: 1 });",
        "has x, get Symbol(Symbol.unscopables), set x, getOwnPropertyDescriptor x, defineProperty x"
    )]
    [InlineData("[x] = [3]", "has x, get Symbol(Symbol.unscopables), set x, getOwnPropertyDescriptor x, defineProperty x")]
    [InlineData("function f() {}", "")]
    public void A_proxy_is_asked_as_Chrome_asks_it(string statement, string expected)
    {
        Assert.Equal(expected, Js.Value($"{Watched}with (object) {{ {statement} }}\nlog.join(', ')"));
    }

    [Theory]
    [InlineData("f()")]
    [InlineData("f?.()")]
    [InlineData("f`a`")]
    public void The_object_is_this_of_the_functions_called_by_their_name(string call)
    {
        Assert.Equal("object", Js.Value($"{Watched}with (object) {call}"));
    }

    [Theory]
    [InlineData("(() => { 'use strict'; zz = 1 })()", "ReferenceError: zz is not defined")]
    [InlineData(
        "Object.freeze(target); (function () { 'use strict'; x = 2 })()",
        "TypeError: 'set' on proxy: trap returned falsish for property 'x'"
    )]
    public void Strict_functions_in_it_find_out_what_they_cannot_assign(string statement, string expected)
    {
        Assert.Equal(expected, Js.Value($"{Watched}with (object) {{ try {{ {statement} }} catch (e) {{ String(e) }} }}"));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("undefined")]
    public void Nothing_is_no_object_of_it(string value)
    {
        Assert.Equal("Cannot convert undefined or null to object", Js.Error($"with ({value}) ;").Message);
    }

    [Theory]
    [InlineData("'use strict'; with (a) {}", 1, 15)]
    [InlineData("class A { m() { with (a) {} } }", 1, 17)]
    public void Strict_code_has_none(string source, int line, int column)
    {
        ScriptError error = Js.Error(source);

        Assert.Equal("Strict mode code may not include a with statement", error.Message);
        Assert.Equal((line, column), (error.Line, error.Column));
    }

    [Fact]
    public void Generators_and_async_functions_go_on_in_it()
    {
        var lines = new List<string>();
        ScriptEngine engine = Js.Engine(lines);

        Assert.Null(
            engine
                .Evaluate(
                    """
                    function* numbers(o) { with (o) { yield a; a++; yield a; yield* rest } }
                    var o = { a: 1, rest: [7, 8] };
                    console.log(...numbers(o), o.a);
                    (async o => { with (o) { a = await b; console.log(a, o.a) } })({ a: 0, b: Promise.resolve(3) });
                    """
                )
                .Error
        );
        engine.RunMicrotasks();

        Assert.Equal(["1 2 7 8 2", "3 3"], lines);
    }

    [Fact]
    public void A_proxy_that_answers_without_end_is_stopped_at_the_deadline()
    {
        TimeSpan now = TimeSpan.Zero;
        ScriptError error = Js.Error(
            "with (new Proxy({}, { has: () => true, get: (_, key) => typeof key === 'symbol' ? undefined : 1 })) for (;;) a = b",
            new ScriptEngineOptions { Clock = () => now += TimeSpan.FromMilliseconds(1) }
        );

        Assert.Equal(ScriptErrorKind.Timeout, error.Kind);
    }

    [Fact]
    public void They_nest_as_deep_as_other_statements_do()
    {
        Assert.Equal(ScriptErrorKind.Limit, Js.Error(string.Concat(Enumerable.Repeat("with({})", 100_000)) + ";").Kind);
    }
}
