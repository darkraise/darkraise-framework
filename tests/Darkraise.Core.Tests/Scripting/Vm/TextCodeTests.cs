using Darkraise.Scripting;
using Darkraise.Scripting.Parsing;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Tests.Scripting.Vm;

// Code that scripts make from text: eval, and the constructors of functions. The expected values are Chrome's.
[Trait("Category", "Webview")]
public sealed class TextCodeTests
{
    [Theory]
    [InlineData("var a=1;return eval('a+1')", "2")]
    [InlineData("var a=1;eval('a=5');return a", "5")]
    [InlineData("return (function(a,b){eval('a=5');return arguments[0]+a}.bind(null,1,2))()", "10")]
    [InlineData("eval('var z=3');return z", "3")]
    [InlineData("eval('var z=3');return (function(){return z})()", "3")]
    [InlineData("'use strict';eval('var z=3');return typeof z", "undefined")]
    [InlineData("""eval('"use strict";var z=3');return typeof z""", "undefined")]
    [InlineData("var z=1;eval('var z=3');return z", "3")]
    [InlineData("let z=1;eval('var z=3');return z", "SyntaxError: Identifier 'z' has already been declared")]
    [InlineData("let z=1;{eval('var z=3')}return z", "SyntaxError: Identifier 'z' has already been declared")]
    [InlineData("eval('let q=1;function f(){return ++q}');return f()+f()", "5")]
    [InlineData("eval('function g(){return 7}');return g()", "7")]
    [InlineData("return (function(){return eval('this')===this}.bind({x:1}))()", "true")]
    [InlineData("return (function(){return (()=>eval('this.x'))()}.bind({x:4}))()", "4")]
    [InlineData("return (function(){return (()=>eval('arguments[0]'))()}.bind(null,9))()", "9")]
    [InlineData("return (function(){return eval('arguments.length')}.bind(null,9,8))()", "2")]
    [InlineData("return eval('1;2;if(false){3}')", "undefined")]
    [InlineData("return eval('1;{}')", "1")]
    [InlineData("return eval('5;var x=2')", "5")]
    [InlineData("return eval('do{2;break}while(0)')", "2")]
    [InlineData("return eval('try{1}finally{2}')", "1")]
    [InlineData("return eval('2;function x(){}')", "2")]
    [InlineData("return eval('switch(1){case 1:6;case 2:}')", "6")]
    [InlineData("return eval('1;switch(1){}')", "undefined")]
    [InlineData("return eval('')", "undefined")]
    [InlineData("return eval('7;;;')", "7")]
    [InlineData("return eval('a:{4;break a}')", "4")]
    [InlineData("return eval('for(var i=0;i<3;i++)i')", "2")]
    [InlineData("return eval('1;for(;false;);')", "undefined")]
    [InlineData("return eval('3;with({x:8})x')", "8")]
    [InlineData("return eval('3;with({x:8});')", "undefined")]
    [InlineData("return eval('1;try{throw 2}catch(e){}')", "undefined")]
    [InlineData("return eval('1;while(true){2;try{3;break}finally{4}}')", "3")]
    [InlineData("return (function(){return eval('new.target')})()", "undefined")]
    [InlineData("return (function(){return new (function(){this.r=eval('new.target')===this.constructor})().r})()", "true")]
    [InlineData("class A{m(){return 'A'}}class B extends A{m(){return eval('super.m()')+'B'}}return new B().m()", "AB")]
    [InlineData(
        "return (function(){class A{constructor(){this.k=3}}class B extends A{constructor(){eval('super()');this.j=this.k+1}}return new B().j})()",
        "4"
    )]
    [InlineData(
        "return (function(){class A{constructor(){this.k=3}}class B extends A{f=5;constructor(){(()=>eval('super()'))();}}return new B().f})()",
        "5"
    )]
    [InlineData("return (function(){class A{#p=4;m(){return eval('this.#p')}}return new A().m()})()", "4")]
    [InlineData("return (function(){class A{#p=4;m(){return eval('#p in this')}}return new A().m()})()", "true")]
    [InlineData(
        "return (function(){return eval('this.#q')})()",
        "SyntaxError: Private field '#q' must be declared in an enclosing class"
    )]
    [InlineData(
        "return (function(){class A{x=eval('arguments')}return new A().x})()",
        "SyntaxError: 'arguments' is not allowed in class field initializer or static initialization block"
    )]
    [InlineData("return (function(){class A{x=eval('1;new.target')}return String(new A().x)})()", "undefined")]
    [InlineData("return eval('return 1')", "SyntaxError: Illegal return statement")]
    [InlineData("return eval('super.x')", "SyntaxError: 'super' keyword unexpected here")]
    [InlineData(
        "return (function(){return eval('await 1')})()",
        "SyntaxError: await is only valid in async functions and the top level bodies of modules"
    )]
    [InlineData("for(;;){eval('break')}", "SyntaxError: Illegal break statement")]
    [InlineData("""return eval('eval("var deep=1");deep')+deep""", "2")]
    [InlineData("eval('var z=3');return delete z&&typeof z", "undefined")]
    [InlineData("var z=1;return eval('delete z')+z", "1")]
    [InlineData("eval('var z=1');z=2;z++;z+=3;return z", "6")]
    [InlineData(
        "var fs=[];for(let i=0;i<3;i++){fs.push(eval('(function(){return i++})'))}return [fs[0](),fs[0](),fs[1](),fs[2]()]",
        "[0,1,1,2]"
    )]
    [InlineData("return eval('x');let x=1", "ReferenceError: Cannot access 'x' before initialization")]
    [InlineData("const c=1;eval('c=2')", "TypeError: Assignment to constant variable.")]
    [InlineData("var f=function n(){eval('n=1');return typeof n};return f()", "function")]
    [InlineData("var f=function n(){eval('var n=1');return typeof n+n};return f()", "number1")]
    [InlineData("return (function(a=eval('var p=1;2'),b=()=>p){var p=5;return a+b()+p})()", "8")]
    [InlineData("return (function(a=1){eval('var a=2');return a})()", "2")]
    [InlineData("return (function(a=eval('var a=2')){return a})()", "SyntaxError: Identifier 'a' has already been declared")]
    [InlineData("return (function(a=1,g=()=>a){eval('var a=2');return a+g()})()", "3")]
    [InlineData("try{throw 1}catch(e){eval('var e=5');return e}", "5")]
    [InlineData("try{throw [1]}catch([e]){eval('var e=5');return e}", "SyntaxError: Identifier 'e' has already been declared")]
    [InlineData("{function q(){return 1}}return eval('q()')", "1")]
    [InlineData("eval('{function q(){return 1}}');return q()", "1")]
    [InlineData("let q=0;{eval('{function q(){return 1}}')}return q", "0")]
    [InlineData("eval('if(1){function w(){return 2}}');return w()", "2")]
    [InlineData("""return [eval(1),eval(),eval({a:1}).a,eval('({"a":[1,2]})').a[1]]""", "[1,null,1,2]")]
    [InlineData("return eval(...['1+1','2'])", "2")]
    [InlineData("var eval=function(x){return x+'!'};return eval('hi')", "hi!")]
    [InlineData("return (function(){return (eval)('typeof arguments')})()", "object")]
    [InlineData("function* g(){var a=1;eval('var b=2');yield eval('a+b');yield b}return [...g()]", "[3,2]")]
    [InlineData("eval('function dup(){return 1}var dup;function dup(){return 2}');return dup()", "2")]
    [InlineData("eval('var vv;');return vv===undefined", "true")]
    [InlineData("function vv(){};eval('var vv;');return typeof vv", "function")]
    [InlineData("return (0,eval)('function NaN(){}')", "TypeError: Identifier 'NaN' has already been declared")]
    [InlineData("return (0,eval)('var NaN;1')", "1")]
    [InlineData("return eval('with({q:3})(function(){return q})')()", "3")]
    [InlineData("var s='';for(var x of [1,2])with({y:x})s+=y;return s", "12")]
    [InlineData("""return eval("'use strict';with({}){}")""", "SyntaxError: Strict mode code may not include a with statement")]
    [InlineData(
        """return eval("(function(){'use strict';with({}){}})")""",
        "SyntaxError: Strict mode code may not include a with statement"
    )]
    [InlineData(
        "return eval('with({}) function f(){}')",
        "SyntaxError: In non-strict mode code, functions can only be declared at top level, inside a block, or as the body of an if statement."
    )]
    [InlineData("return eval('with({}) let x')", "SyntaxError: Lexical declaration cannot appear in a single-statement context")]
    [InlineData("""return eval('a\n b c')""", "SyntaxError: Unexpected identifier 'c'")]
    [InlineData("""return JSON.stringify(eval('('+'{"a":{"b":[1,null,"x"]}}'+')'))""", """{"a":{"b":[1,null,"x"]}}""")]
    public void An_eval_reads_and_writes_what_is_around_it(string body, string expected)
    {
        Assert.Equal(expected, TextCode.Result(body));
    }

    [Theory]
    [InlineData("return [...Object.getPrototypeOf(function*(){}).constructor('a','yield a;yield a*2')(3)]", "[3,6]")]
    [InlineData("return (function(){return Function('return this')()===globalThis})()", "true")]
    [InlineData("return Function('a','b','return a*b')(3,4)", "12")]
    [InlineData("return new Function('return anonymous')()", "ReferenceError: anonymous is not defined")]
    [InlineData("return new Function('x','return ()=>x')(6)()", "6")]
    [InlineData("""return (function(){return Function('"use strict";return this')()})()""", "undefined")]
    [InlineData(
        "return (function(){class F extends Function{k(){return this()}}var f=new F('return 8');return [f.k(),f instanceof F,f.name]})()",
        """[8,true,"anonymous"]"""
    )]
    [InlineData("return Function('/*a*/','//b')+''", "function anonymous(/*a*/\n) {\n//b\n}")]
    [InlineData("return Function('a = function(b, c) { return b }, d','return a(d)')(undefined,2)", "2")]
    [InlineData("return Function('{a,b}','[c]=[3]','return a+b+c')({a:1,b:2})", "6")]
    [InlineData("return Function('a','...r','return r.length')(1,2,3)", "2")]
    [InlineData("return Function('async','return async')(1)", "1")]
    [InlineData("return Function(Symbol())", "TypeError: Cannot convert a Symbol value to a string")]
    [InlineData(
        "return new Function('with(obj||{}){return a+b}').toString()",
        "function anonymous(\n) {\nwith(obj||{}){return a+b}\n}"
    )]
    public void A_function_is_made_of_text(string body, string expected)
    {
        Assert.Equal(expected, TextCode.Result(body));
    }

    [Theory]
    [InlineData("'a /*', '*/ ){'", "Unexpected end of arg string")]
    [InlineData("'a = function(){', '}'", "Unexpected token ')'")]
    [InlineData("'){', ''", "Arg string terminates parameters early")]
    [InlineData("'a){}, function(b', 'return 1'", "Arg string terminates parameters early")]
    [InlineData("'', '}; {'", "Unexpected token ';'")]
    [InlineData("'', '}//'", "Unexpected token '}'")]
    [InlineData("'', 'return )'", "Unexpected token ')'")]
    [InlineData("'/*', '*/){'", "Unexpected end of arg string")]
    [InlineData("'-->', ''", "Unexpected token '--'")]
    [InlineData("'a b', ''", "Arg string terminates parameters early")]
    [InlineData("'...a', `'use strict'`", "Illegal 'use strict' directive in function with non-simple parameter list")]
    [InlineData("'a=super.x', ''", "'super' keyword unexpected here")]
    [InlineData("'', 'super.x'", "'super' keyword unexpected here")]
    [InlineData("'', 'yield 1'", "Unexpected number")]
    [InlineData("'', 'await 1'", "await is only valid in async functions and the top level bodies of modules")]
    [InlineData("'', 'import.meta'", "Cannot use 'import.meta' outside a module")]
    [InlineData("'a,a', `'use strict'`", "Duplicate parameter name not allowed in this context")]
    public void The_parameters_and_the_body_are_each_whole(string texts, string message)
    {
        Assert.Equal("SyntaxError: " + message, TextCode.Result($"new Function({texts})"));
    }

    [Theory]
    [InlineData("async () => {}", "async function anonymous(a\n) {\nawait 1\n}")]
    [InlineData("function* () {}", "function* anonymous(a\n) {\nawait: 1\n}")]
    [InlineData("async function* () {}", "async function* anonymous(a\n) {\nyield await 1\n}")]
    public void Each_kind_of_function_has_its_constructor(string function, string text)
    {
        string body = text.Split('\n')[2];

        Assert.Equal(text, TextCode.Result($"return String((0, {function}).constructor('a', '{body}'))"));
    }

    [Fact]
    public void An_indirect_eval_is_a_script_of_the_global_scope()
    {
        Assert.Equal(
            """[1,"undefined",2,true,"undefined",3]""",
            TextCode.Result(
                """
                var local = 1;
                var typeofLocal = (0, eval)('var made = 1; let hidden = 2; function madeToo() { return 2 } typeof local');
                var r = [made, typeofLocal, madeToo(), Object.getOwnPropertyDescriptor(globalThis, 'made').configurable, typeof hidden];
                var e = eval;
                e('made = 3');
                return [...r, made]
                """
            )
        );
    }

    [Theory]
    [InlineData("function NaN() {}", "TypeError: Identifier 'NaN' has already been declared")]
    [InlineData("var NaN; 1", "1")]
    [InlineData("var lexical", "SyntaxError: Identifier 'lexical' has already been declared")]
    [InlineData("lexical", "4")]
    public void An_indirect_eval_declares_only_what_the_global_scope_takes(string source, string expected)
    {
        ScriptEngine engine = TextCode.Engine();
        engine.Evaluate("let lexical = 4");

        ScriptResult result = engine.Evaluate($"try {{ (0, eval)('{source}') }} catch (e) {{ String(e) }}");

        Assert.Equal(expected, result.Value.ToString());
    }

    [Fact]
    public void A_direct_eval_of_a_script_declares_for_the_scripts_after_it()
    {
        ScriptEngine engine = TextCode.Engine();
        engine.Evaluate("let block = 1; { eval('var made = block + 1; let gone = 3; function madeToo() { return gone }') }");

        Assert.Equal("2 3 undefined", engine.Evaluate("`${made} ${madeToo()} ${typeof gone}`").Value.ToString());
    }

    [Theory]
    [InlineData("(function () { return eval('this') })() === globalThis", "true")]
    [InlineData("eval.name + eval.length", "eval1")]
    [InlineData("Object.keys(globalThis).includes('eval')", "false")]
    [InlineData("eval({ a: 1 }).a", "1")]
    [InlineData("Function.prototype.constructor === Function", "true")]
    public void Eval_is_a_function_as_others(string source, string expected)
    {
        Assert.Equal(expected, TextCode.Engine().Evaluate($"String({source})").Value.ToString());
    }

    [Fact]
    public void Without_leave_no_text_becomes_code()
    {
        ScriptEngine engine = Js.Engine();

        Assert.Equal("undefined", engine.Evaluate("typeof eval").Value.ToString());
        ScriptError error = engine.Evaluate("new Function('return 1')").Error!;
        Assert.Equal(("TypeError", "Code generation from strings disallowed for this context"), (error.Name, error.Message));
    }

    [Theory]
    [InlineData("eval('\\n  missing')", 2, 3)]
    [InlineData("new Function('\\n\\n    missing')()", 5, 5)]
    [InlineData("eval('a b')", 1, 3)]
    [InlineData("(0, eval)('1;\\n a b')", 2, 4)]
    public void An_error_is_placed_in_the_text(string source, int line, int column)
    {
        ScriptError error = TextCode.Engine().EvaluateScript(source, "page").Error!;

        Assert.Equal((line, column), (error.Line, error.Column));
        Assert.Equal("page", error.Origin);
        Assert.True(error.IsInMadeCode);
    }

    [Fact]
    public void The_stack_of_an_error_says_where_its_code_was_made()
    {
        Assert.Equal(
            "Error: x\n    at eval (eval at <anonymous> (<anonymous>:2:2), <anonymous>:3:7)",
            TextCode.Engine().Evaluate("\n eval('\\n\\n      new Error(\"x\")').stack").Value.ToString()
        );
    }

    [Theory]
    [InlineData("for (;;) eval('for (;;);')")]
    [InlineData("for (;;) new Function('return 1')")]
    [InlineData("function again() { eval('again()') } for (;;) try { again() } catch {}")]
    [InlineData("for (;;) eval('('.repeat(100) + '1' + ')'.repeat(100))")]
    public void Making_code_without_end_ends_at_a_limit(string source)
    {
        TimeSpan now = TimeSpan.Zero;
        ScriptResult result = TextCode
            .Engine(
                limits: new ScriptLimits { TaskTimeout = TimeSpan.FromSeconds(1), MaxTaskAllocation = 50_000_000 },
                clock: () => now += TimeSpan.FromMilliseconds(1)
            )
            .Evaluate(source);

        Assert.True(result.Error is { Kind: ScriptErrorKind.Timeout or ScriptErrorKind.Limit }, $"{result.Error}");
    }

    [Theory]
    [InlineData("eval('('.repeat(100000))", "RangeError", "nests deeper")]
    [InlineData("eval('[' + '1,'.repeat(3000000) + ']')", "RangeError", "in one task")]
    [InlineData("var f = 'x'; for (var i = 0; i < 40; i++) f = `new Function(${JSON.stringify(f)})`; eval(f)", "RangeError", "")]
    [InlineData("eval(' '.repeat(20000000) + '1')", "RangeError", "The script is longer than")]
    public void A_huge_text_is_refused(string source, string name, string message)
    {
        ScriptEngine engine = TextCode.Engine(
            limits: new ScriptLimits { MaxTaskAllocation = 100_000_000, TaskTimeout = TimeSpan.FromMinutes(1) }
        );

        ScriptError error = engine.Evaluate(source).Error!;

        Assert.Equal(name, error.Name);
        Assert.Contains(message, error.Message, StringComparison.Ordinal);
        Assert.Equal("2", engine.Evaluate("eval('1+1')").Value.ToString());
    }

    [Theory]
    [InlineData("for (let i = 0; i < 200; i++) new Function('return ' + JSON.stringify('x'.repeat(5000) + i))()")]
    [InlineData("for (let i = 0; i < 200; i++) eval(JSON.stringify('x'.repeat(5000) + i))")]
    public void Code_that_nothing_reaches_is_let_go(string source)
    {
        ScriptEngine engine = TextCode.Engine(
            limits: new ScriptLimits { MaxLiveBytes = 8_000_000, TaskTimeout = TimeSpan.FromMinutes(1) }
        );

        for (int i = 0; i < 40; i++)
            Assert.Null(engine.Evaluate(source).Error);
    }

    [Theory]
    [InlineData("new Function('/*' + 'x'.repeat(100000) + i + '*/')")]
    [InlineData("eval('(function () { return ' + 'i;'.repeat(3000) + ' })')")]
    [InlineData("(() => { try { eval('/*' + 'x'.repeat(100000) + i + '*/ throw new Error') } catch (e) { return e } })()")]
    public void Code_that_is_kept_counts_as_memory(string source)
    {
        ScriptEngine engine = TextCode.Engine(
            limits: new ScriptLimits { MaxLiveBytes = 8_000_000, TaskTimeout = TimeSpan.FromMinutes(1) }
        );
        engine.Evaluate("var kept = [], i = 0");

        for (int i = 0; i < 400 && engine.StoppedBy is null; i++)
            engine.Evaluate($"i++; kept.push({source})");

        Assert.Equal(ScriptErrorKind.Limit, engine.StoppedBy?.Kind);
    }

    // The text is one string whatever is made of it, and what the code cuts out of it is not.
    [Theory]
    [InlineData("'(function () { return \"' + long + '\" })'")]
    [InlineData("'(function () { return `' + long + '` })'")]
    [InlineData("'(function (o) { return o.' + long + ' })'")]
    [InlineData(
        "'(function () { return [' + Array.from({ length: 100 }, (_, i) => '/' + i + long.slice(0, 1000) + '/,').join('') + '] })'"
    )]
    [InlineData("'(class { get ' + long.slice(0, 90000) + '() {} })'")]
    public void What_kept_code_cuts_out_of_a_shared_text_counts(string text)
    {
        ScriptEngine engine = TextCode.Engine(
            limits: new ScriptLimits { MaxLiveBytes = 20_000_000, TaskTimeout = TimeSpan.FromMinutes(1) }
        );
        engine.Evaluate($"var kept = [], long = 'x'.repeat(100000), text = {text}");

        Assert.Null(engine.Evaluate("kept.push(eval(text))").Error);
        int made = 1;
        while (made < 300 && engine.Evaluate("kept.push(eval(text))").Error is null)
            made++;

        Assert.InRange(made, 1, 130);
        Assert.Equal(ScriptErrorKind.Limit, engine.StoppedBy?.Kind);
    }

    // Each name inside keeps the objects that it asks before its binding.
    [Fact]
    public void The_objects_that_a_name_inside_nested_withs_asks_count()
    {
        const int Depth = 40;
        const int Names = 20_000;
        string source =
            "(function (o) { return; "
            + string.Concat(Enumerable.Repeat("with (o) ", Depth))
            + "{ "
            + string.Concat(Enumerable.Repeat("a;", Names))
            + " } })";
        var meter = new ReadingMeter(new ScriptLimits(), TimeSpan.FromMinutes(1), CancellationToken.None);

        long outside = Read(source.Replace("with (o) ", "if (o) ", StringComparison.Ordinal));
        long inside = Read(source);

        // Before they are compiled, which counts by itself and comes too late for a text that is all names.
        Assert.InRange(inside - outside, 8L * Depth * Names, long.MaxValue);

        long Read(string text)
        {
            long before = meter.Bytes;
            ReadingMeter? outer = Heap.EnterReading(meter);
            try
            {
                Assert.Null(ScriptParser.Parse(text).Error);
            }
            finally
            {
                Heap.LeaveReading(outer);
            }
            return meter.Bytes - before;
        }
    }

    [Fact]
    public void What_the_code_of_a_timer_s_text_cuts_out_of_it_counts()
    {
        ScriptEngine engine = TextCode.Engine(
            limits: new ScriptLimits { MaxLiveBytes = 20_000_000, TaskTimeout = TimeSpan.FromMinutes(1) }
        );
        engine.Evaluate("var kept = []");
        JsValue text = $"kept.push(function () {{ return '{new string('x', 100_000)}' }})";

        int made = 0;
        while (made < 300 && engine.EvaluateText(text, null).Error is null)
            made++;

        Assert.InRange(made, 1, 130);
    }

    [Fact]
    public void The_names_of_accessors_count_beside_those_of_their_properties()
    {
        ScriptEngine engine = TextCode.Engine();
        long Taken(string text)
        {
            long before = 0;
            engine.RunTask(() =>
            {
                engine.Realm.CompileEval(text, null, null);
                before = engine.Realm.Heap.TaskBytes;
                return JsValue.Undefined;
            });
            return before;
        }
        string name = new('x', 100_000);

        Assert.InRange(Taken($"(class {{ get {name}() {{}} }})") - Taken($"(class {{ {name}() {{}} }})"), 200_000, 201_000);
    }

    [Fact]
    public void An_error_in_a_text_of_many_lines_takes_no_memory_for_them()
    {
        ScriptEngine engine = TextCode.Engine();
        Assert.Null(engine.Evaluate("var kept = [], text = '\\x01' + '\\n'.repeat(1000000); 0").Error);
        engine.Evaluate("try { eval(text) } catch {}");

        long before = GC.GetAllocatedBytesForCurrentThread();
        ScriptResult result = engine.Evaluate(
            "for (let i = 0; i < 20; i++) try { eval(text) } catch (e) { kept.push(e) } kept[19].stack"
        );
        long taken = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.EndsWith("<anonymous>:1:1)", result.Value.ToString(), StringComparison.Ordinal);
        Assert.InRange(taken, 0, 2_000_000);
    }

    [Theory]
    [InlineData("'1'.repeat(1000000)")]
    [InlineData("'/*' + 'x'.repeat(1000000) + '*/'")]
    [InlineData("'/*' + '\\n'.repeat(1000000)")]
    [InlineData("'\\n'.repeat(1000000) + ')'")]
    [InlineData("')' + '\\n'.repeat(1000000)")]
    [InlineData("'\"' + 'x'.repeat(1000000) + '\"'")]
    [InlineData("'`' + 'x'.repeat(1000000) + '`'")]
    [InlineData("'/' + 'x'.repeat(1000000) + '/'")]
    public void A_long_text_takes_steps_for_its_length(string text)
    {
        TimeSpan now = TimeSpan.Zero;
        ScriptEngine engine = TextCode.Engine(
            limits: new ScriptLimits { TaskTimeout = TimeSpan.FromMilliseconds(40) },
            clock: () => now += TimeSpan.FromMilliseconds(1)
        );
        Assert.Null(engine.Evaluate($"var turns = 0, text = {text}").Error);

        Assert.Equal(
            ScriptErrorKind.Timeout,
            engine.Evaluate("while (turns < 200) { turns++; try { eval(text) } catch {} }").Error?.Kind
        );
        Assert.InRange(engine.Evaluate("turns").Value.AsNumber(), 1, 40);
    }

    [Fact]
    public void Functions_that_make_each_other_are_let_go()
    {
        ScriptEngine engine = TextCode.Engine();
        engine.Evaluate("var text = 'return function () { return Function(text)() }', made = Function(text)()");
        long After(int turns)
        {
            Assert.Null(engine.Evaluate($"for (let i = 0; i < {turns}; i++) made = made()").Error);
            return engine.Realm.Heap.LiveBytes();
        }
        long few = After(10);

        Assert.InRange(After(1000), 0, few + 10_000);
    }

    [Fact]
    public void Code_is_nobody_s_only_while_no_script_runs()
    {
        var engine = new ScriptEngine(new ScriptEngineOptions { CodeFromText = (_, _) => null, OriginOfUnasked = "nobody" });
        var eval = (JsFunction)engine.Evaluate("eval").Value.ObjectOrNull!;

        Assert.Null(engine.Evaluate("(0, eval)('missing')").Error!.Origin);
        Assert.Equal("page", engine.EvaluateScript("(0, eval)('missing')", "page").Error!.Origin);
        Assert.Equal("nobody", engine.RunTask(() => eval.Call(JsValue.Undefined, ["missing"])).Error!.Origin);
    }

    [Fact]
    public void Only_a_script_whose_value_somebody_reads_keeps_it()
    {
        Assert.Equal(1.0, TextCode.Engine().Evaluate("1").Value.AsNumber());
        Assert.True(TextCode.Engine().EvaluateScript("1", "page").Value.IsUndefined);
    }
}
