using Darkraise.Scripting.Parsing;

namespace Darkraise.Tests.Scripting.Parser;

[Trait("Category", "Webview")]
public sealed class ParserTests
{
    [Theory]
    [InlineData("a + b * c - d", "(- (+ a (* b c)) d)")]
    [InlineData("a ** b ** c", "(** a (** b c))")]
    [InlineData("(-a) ** 2", "(** (-u a) 2)")]
    [InlineData("a || b && c | d ^ e & f", "(|| a (&& b (| c (^ d (& e f)))))")]
    [InlineData("a == b != c === d !== e", "(!== (=== (!= (== a b) c) d) e)")]
    [InlineData("a < b in c instanceof d", "(instanceof (in (< a b) c) d)")]
    [InlineData("a << b >> c >>> d", "(>>> (>> (<< a b) c) d)")]
    [InlineData("a ?? b ?? c", "(?? (?? a b) c)")]
    [InlineData("(a || b) ?? c", "(?? (|| a b) c)")]
    [InlineData("!typeof void -+~a", "(! (typeof (void (-u (+u (~ a))))))")]
    [InlineData("delete a.b, ++a, a--", "(, (delete (. a b)) (pre++ a) (post-- a))")]
    [InlineData("a ? b : c ? d : e", "(? a b (? c d e))")]
    [InlineData("a = b += c **= d", "(= a (+= b (**= c d)))")]
    [InlineData("x >>>= 1", "(>>>= x 1)")]
    public void Operators_bind_by_precedence_and_associativity(string source, string tree)
    {
        Assert.Equal(tree, ScriptDump.Parse(source));
    }

    [Theory]
    [InlineData("a.b[c](d, ...e).f", "(. (call ([] (. a b) c) d (... e)) f)")]
    [InlineData("new A", "(new A)")]
    [InlineData("new A.B(1).c", "(. (new (. A B) 1) c)")]
    [InlineData("new new A()()", "(new (new A))")]
    [InlineData("new A()()", "(call (new A))")]
    [InlineData("a?.b.c", "(chain (. (?. a b) c))")]
    [InlineData("a?.[0]?.(1)", "(chain (call?. (?.[] a 0) 1))")]
    [InlineData("(a?.b).c", "(. (chain (?. a b)) c)")]
    [InlineData("a.if.class", "(. (. a if) class)")]
    [InlineData("a\n++b", "a; (pre++ b)")]
    public void Member_calls_new_and_optional_chains(string source, string tree)
    {
        Assert.Equal(tree, ScriptDump.Parse(source));
    }

    [Theory]
    [InlineData("[1, , ...a, ]", "(array 1 _ (... a))")]
    [InlineData(
        "({a, b: 1, 'c': 2, 3: 4, [d]: 5, ...e})",
        "(object (shorthand \"a\" a) (init \"b\" 1) (init \"c\" 2) (init 3 4) (init [d] 5) (... e))"
    )]
    [InlineData(
        "({get a() {}, set a(v) {}, m() {}, async n() {}, get() {}, set: 1})",
        "(object (get \"a\" (function () (block))) (set \"a\" (function (v) (block))) (method \"m\" (function () (block))) (method \"n\" (async function () (block))) (method \"get\" (function () (block))) (init \"set\" 1))"
    )]
    [InlineData("`a${b}c${d}`", "(template \"a\" b \"c\" d \"\")")]
    [InlineData("`${`${x}`}`", "(template \"\" (template \"\" x \"\") \"\")")]
    [InlineData("x = /a\\/[/]/g.test(y)", "(= x (call (. /a\\/[/]/g test) y))")]
    [InlineData("a / b / c", "(/ (/ a b) c)")]
    [InlineData("a\n/b/g", "(/ (/ a b) g)")]
    [InlineData("if (x) /re/.test(y)", "(if x (call (. /re/ test) y) _)")]
    [InlineData("this, null, true, false", "(, this null true false)")]
    public void Literals_templates_and_regular_expressions(string source, string tree)
    {
        Assert.Equal(tree, ScriptDump.Parse(source));
    }

    [Theory]
    [InlineData("x => x", "(arrow (x) x)")]
    [InlineData("() => {}", "(arrow () (block))")]
    [InlineData("(a, b = 1, ...c) => a", "(arrow (a (default b 1) (... c)) a)")]
    [InlineData(
        "([a, b], {c, d: [e]}) => 0",
        "(arrow ((array-pattern a b) (object-pattern (prop \"c\" c) (prop \"d\" (array-pattern e)))) 0)"
    )]
    [InlineData("({a = 1}) => a", "(arrow ((object-pattern (prop \"a\" (default a 1)))) a)")]
    [InlineData("async x => await x", "(async arrow (x) (await x))")]
    [InlineData("async (a, ...b) => 1", "(async arrow (a (... b)) 1)")]
    [InlineData("async () => {}", "(async arrow () (block))")]
    [InlineData("async(a, b)", "(call async a b)")]
    [InlineData("async => async", "(arrow (async) async)")]
    [InlineData("a ? b => c : d => e", "(? a (arrow (b) c) (arrow (d) e))")]
    [InlineData("f(a => a * 2, (b) => {})", "(call f (arrow (a) (* a 2)) (arrow (b) (block)))")]
    [InlineData("(x) => y => x + y", "(arrow (x) (arrow (y) (+ x y)))")]
    [InlineData("a = () => {}\n(b)", "(= a (arrow () (block))); b")]
    public void Arrow_functions_from_their_parameters(string source, string tree)
    {
        Assert.Equal(tree, ScriptDump.Parse(source));
    }

    [Theory]
    [InlineData("[a, , b = 1, ...c] = d", "(= (array-pattern a _ (default b 1) (... c)) d)")]
    [InlineData(
        "({a, b: {c}, d = 2, ...e} = f)",
        "(= (object-pattern (prop \"a\" a) (prop \"b\" (object-pattern (prop \"c\" c))) (prop \"d\" (default d 2)) (... e)) f)"
    )]
    [InlineData("[a.b, c[0]] = d", "(= (array-pattern (. a b) ([] c 0)) d)")]
    [InlineData("[{a = 1}] = b", "(= (array-pattern (object-pattern (prop \"a\" (default a 1)))) b)")]
    [InlineData("(a) = 1", "(= a 1)")]
    [InlineData(
        "var {a, b: [c = 1]} = d, e",
        "(var ((object-pattern (prop \"a\" a) (prop \"b\" (array-pattern (default c 1)))) d) (e))"
    )]
    [InlineData("let [x, ...y] = z", "(let ((array-pattern x (... y)) z))")]
    [InlineData("for ([a, b] of c);", "(for-of (array-pattern a b) c (empty))")]
    [InlineData("for ({a = 1} of b);", "(for-of (object-pattern (prop \"a\" (default a 1))) b (empty))")]
    public void Destructuring_patterns(string source, string tree)
    {
        Assert.Equal(tree, ScriptDump.Parse(source));
    }

    [Theory]
    [InlineData("var a = 1, b; let c; const d = 2", "(var (a 1) (b)); (let (c)); (const (d 2))")]
    [InlineData("if (a) b; else if (c) d; else e", "(if a b (if c d e))")]
    [InlineData("for (var i = 0; i < n; i++) {}", "(for (var (i 0)) (< i n) (post++ i) (block))")]
    [InlineData("for (let i = 0, j; ;) break", "(for (let (i 0) (j)) _ _ (break))")]
    [InlineData("for (;;) {}", "(for _ _ _ (block))")]
    [InlineData("for (x in y) ; for (const k of o) ;", "(for-in x y (empty)); (for-of (const (k)) o (empty))")]
    [InlineData("for (var i = ('a' in b) ? 1 : 2; ;) ;", "(for (var (i (? (in \"a\" b) 1 2))) _ _ (empty))")]
    [InlineData("while (a) continue; do x; while (y) z", "(while a (continue)); (do x y); z")]
    [InlineData(
        "a: for (;;) { b: for (;;) { continue a; break b } }",
        "(label a (for _ _ _ (block (label b (for _ _ _ (block (continue a) (break b)))))))"
    )]
    [InlineData("try {} catch (e) {} finally {}", "(try (block) (catch e (block)) (finally (block)))")]
    [InlineData("try {} catch {}", "(try (block) (catch _ (block)))")]
    [InlineData("try {} catch ({message}) {}", "(try (block) (catch (object-pattern (prop \"message\" message)) (block)))")]
    [InlineData("switch (x) { case 1: a; case 2: default: b; break }", "(switch x (case 1 a) (case 2) (default b (break)))")]
    [InlineData("throw new Error('x')", "(throw (new Error \"x\"))")]
    [InlineData("function f(a, b = a) { return a + b }", "(function f (a (default b a)) (block (return (+ a b))))")]
    [InlineData("async function g() { await h(); return }", "(async function g () (block (await (call h)) (return)))")]
    [InlineData("debugger; ;", "(debugger); (empty)")]
    [InlineData("{ let a; { const b = 1 } }", "(block (let (a)) (block (const (b 1))))")]
    [InlineData("let\nx = 1", "(let (x 1))")]
    [InlineData("var let = 1; let + 1", "(var (let 1)); (+ let 1)")]
    [InlineData("var yield, await, async, of, get, set, static", "(var (yield) (await) (async) (of) (get) (set) (static))")]
    public void Statements_and_declarations(string source, string tree)
    {
        Assert.Equal(tree, ScriptDump.Parse(source));
    }

    [Theory]
    [InlineData("class A {}", "(class A)")]
    [InlineData(
        "class B extends A { constructor() { super(); } m() { return super.m() } static s() {} get x() {} set x(v) {} async a() {} static get [k]() {} }",
        "(class B (extends A) (constructor \"constructor\" (function () (block (call super)))) (method \"m\" (function () (block (return (call (. super m)))))) (static method \"s\" (function () (block))) (get \"x\" (function () (block))) (set \"x\" (function (v) (block))) (method \"a\" (async function () (block))) (static get [k] (function () (block))))"
    )]
    [InlineData(
        "x = class { static() {} 'constructor'() {} };",
        "(= x (class (method \"static\" (function () (block))) (constructor \"constructor\" (function () (block)))))"
    )]
    [InlineData(
        "class C { static static() {} get get() {} ; }",
        "(class C (static method \"static\" (function () (block))) (get \"get\" (function () (block))))"
    )]
    [InlineData("function f() { return new.target }", "(function f () (block (return new.target)))")]
    public void Classes_and_new_target(string source, string tree)
    {
        Assert.Equal(tree, ScriptDump.Parse(source));
    }

    [Theory]
    [InlineData("a\nb", "a; b")]
    [InlineData("a = b\n(c)", "(= a (call b c))")]
    [InlineData("x\n++\ny", "x; (pre++ y)")]
    [InlineData("{ a } b", "(block a); b")]
    [InlineData("do x; while (y) z", "(do x y); z")]
    [InlineData("var a = 1\nvar b = 2", "(var (a 1)); (var (b 2))")]
    public void Automatic_semicolon_insertion(string source, string tree)
    {
        Assert.Equal(tree, ScriptDump.Parse(source));
    }

    [Fact]
    public void Return_then_a_new_line_returns_nothing()
    {
        Assert.Equal("(function f () (block (return) a))", ScriptDump.Parse("function f() { return\na }"));
        Assert.Equal("(function f () (block (throw a)))", ScriptDump.Parse("function f() { throw a\n}"));
    }

    [Fact]
    public void Directives_make_code_strict()
    {
        ScriptProgram program = ScriptDump.Program("'use strict'; function f() {} ");
        Assert.True(program.Strict);
        Assert.True(((FunctionDeclaration)program.Body[1]).Function.Strict);

        ScriptProgram sloppy = ScriptDump.Program("'use\\x20strict'; ('use strict'); function f() { 'a'; \"use strict\"; }");
        Assert.False(sloppy.Strict);
        Assert.True(((FunctionDeclaration)sloppy.Body[2]).Function.Strict);

        ScriptProgram classes = ScriptDump.Program("class A { m() {} }");
        Assert.True(((ClassMethod)((ClassDeclaration)classes.Body[0]).Class.Members[0]).Function.Strict);
    }

    [Fact]
    public void Nodes_carry_their_source_positions()
    {
        ScriptProgram program = ScriptDump.Program("let a = 1;\n  f(a,\n    b.c)");
        var call = (CallExpression)((ExpressionStatement)program.Body[1]).Expression;
        Assert.Equal((2, 3), (call.Line, call.Column));
        Node member = call.Arguments[1];
        Assert.Equal((3, 5), (member.Line, member.Column));
        Assert.Equal("b.c", "let a = 1;\n  f(a,\n    b.c)"[member.Start..member.End]);
        Assert.Equal(program.Body.Max(s => s.Height) + 1, program.Height);
    }
}
