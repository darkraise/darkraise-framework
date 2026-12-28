using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting.Language;

// What test262 found, each expected value as Node 24 gives it.
[Trait("Category", "Webview")]
public sealed class LanguageConformanceTests
{
    [Theory]
    [InlineData("class C { #\\u{6F} = 1; #℘ = 2; get(){ return this.#o + this.#\\u2118 } } String(new C().get())", "3")]
    [InlineData("var a·b = 3, ℮ = 4; String(a·b + ℮)", "7")]
    [InlineData("typeof (class C { static { (() => { let await = 1; }); (function await() {}); } })", "function")]
    [InlineData("class C { get\n*a() { yield 1 } }; [...new C().a()].join() + ('get' in new C())", "1true")]
    [InlineData("[parseFloat('-11.e-1'), parseFloat('5.e2x'), parseFloat('.'), parseFloat('7.')].join()", "-1.1,500,NaN,7")]
    [InlineData(
        "[(9.999999999999999e-22).toPrecision(16), (9.999999999999999e-22).toExponential(15), (999.95).toPrecision(4)].join()",
        "9.999999999999999e-22,9.999999999999999e-22,1000"
    )]
    [InlineData("String('\\u{1D4A2}\\u03A3'.toLowerCase() === '\\u{1D4A2}\\u03C2')", "true")]
    [InlineData("[/(?<\\u{61}b>x)/.exec('x').groups.ab, /(?<\\ud835\\udcd1>y)/u.exec('y').groups['\\u{1d4d1}']].join()", "x,y")]
    [InlineData("var q=/./gu; q.lastIndex=1; [q.exec('\\ud834\\udf06')[0].length, q.lastIndex].join()", "2,2")]
    [InlineData(
        "Object.keys(Array.prototype[Symbol.unscopables]).join() + Object.getPrototypeOf(Array.prototype[Symbol.unscopables])",
        "at,copyWithin,entries,fill,find,findIndex,findLast,findLastIndex,flat,flatMap,includes,keys,toReversed,toSorted,toSpliced,valuesnull"
    )]
    [InlineData(
        "var o={get a(){return 1}}; o.__defineSetter__('b', function(v){this.c=v}); o.b=5; [o.c, "
            + "o.__lookupGetter__('a')===Object.getOwnPropertyDescriptor(o,'a').get, o.__lookupSetter__('a'), "
            + "typeof Object.create(o).__lookupSetter__('b')].join()",
        "5,true,,function"
    )]
    [InlineData(
        "var t=0, n={valueOf(){t++; return 0}}; [[].indexOf(1,n), [].lastIndexOf(1,n), [].includes(1,n), t].join()",
        "-1,-1,false,0"
    )]
    [InlineData("function f(){ return f.caller } String(f()) + f.arguments", "nullnull")]
    [InlineData(
        "(function(){'use strict'; try { return arguments.callee } catch(e) { return e.message }})()",
        "'caller', 'callee', and 'arguments' properties may not be accessed on strict mode functions or the arguments objects for calls to them"
    )]
    [InlineData(
        "var t = g => { try { return typeof g(1).callee } catch (e) { return e.name } }; "
            + "[t(function(a){return arguments}), t(function(a=1){return arguments}), t(function(...a){return arguments})].join()",
        "function,TypeError,TypeError"
    )]
    [InlineData("class S extends Symbol {}; try { new S } catch (e) { e.message }", "Symbol is not a constructor")]
    public void A_script_gives_what_Node_gives(string source, string expected)
    {
        ScriptResult result = new ScriptEngine(new ScriptEngineOptions()).Evaluate(source);

        Assert.Null(result.Error);
        Assert.Equal(expected, result.Value.ToString());
    }
}
