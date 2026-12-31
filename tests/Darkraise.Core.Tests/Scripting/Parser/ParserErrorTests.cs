using Darkraise.Scripting;
using Darkraise.Scripting.Parsing;

namespace Darkraise.Tests.Scripting.Parser;

// The first error stops the parse, with V8's wording and the position where it was found.
[Trait("Category", "Webview")]
public sealed class ParserErrorTests
{
    private static void AssertError(string source, string message, int line, int column)
    {
        ScriptError error = ScriptDump.Error(source);
        Assert.Equal(ScriptErrorKind.Syntax, error.Kind);
        Assert.Equal("SyntaxError", error.Name);
        Assert.Equal(message, error.Message);
        Assert.Equal((line, column), (error.Line, error.Column));
    }

    [Theory]
    [InlineData("a +", "Unexpected end of input", 1, 4)]
    [InlineData("a b", "Unexpected identifier 'b'", 1, 3)]
    [InlineData("let x = ;", "Unexpected token ';'", 1, 9)]
    [InlineData("f(a b)", "missing ) after argument list", 1, 5)]
    [InlineData("{\n  x 1\n}", "Unexpected number", 2, 5)]
    [InlineData("a = 'x' 'y'", "Unexpected string", 1, 9)]
    [InlineData("if (a) }", "Unexpected token '}'", 1, 8)]
    [InlineData("var if = 1", "Unexpected token 'if'", 1, 5)]
    [InlineData("enum = 1", "Unexpected reserved word", 1, 1)]
    [InlineData("x\n=>\n1", "Unexpected token '=>'", 2, 1)]
    [InlineData("() => {} + 1", "Unexpected token '+'", 1, 10)]
    [InlineData("(a, b) = 1", "Invalid left-hand side in assignment", 1, 2)]
    [InlineData("(a, ) + 1", "Unexpected token ')'", 1, 5)]
    [InlineData("()", "Unexpected token ')'", 1, 2)]
    [InlineData("a ?? b || c", "Unexpected token '??'", 1, 11)]
    [InlineData("a && b ?? c", "Unexpected token '??'", 1, 11)]
    [InlineData(
        "-a ** 2",
        "Unary operator used immediately before exponentiation expression. Parenthesis must be used to disambiguate operator precedence",
        1,
        4
    )]
    [InlineData("1 = 2", "Invalid left-hand side in assignment", 1, 1)]
    [InlineData("a() = 1", "Invalid left-hand side in assignment", 1, 1)]
    [InlineData("a?.b = 1", "Invalid left-hand side in assignment", 1, 1)]
    [InlineData("[a + 1] = b", "Invalid destructuring assignment target", 1, 2)]
    [InlineData("({a: 1} = b)", "Invalid destructuring assignment target", 1, 6)]
    [InlineData("([a]) = b", "Invalid left-hand side in assignment", 1, 2)]
    [InlineData("[...a, b] = c", "Rest element must be last element", 1, 2)]
    [InlineData("[...a,] = c", "Rest element must be last element", 1, 2)]
    [InlineData("a + 1 += 2", "Invalid left-hand side in assignment", 1, 1)]
    [InlineData("++a()", "Invalid left-hand side expression in prefix operation", 1, 3)]
    [InlineData("a()++", "Invalid left-hand side expression in postfix operation", 1, 1)]
    [InlineData("({a = 1})", "Invalid shorthand property initializer", 1, 5)]
    [InlineData("x = {a = 1}", "Invalid shorthand property initializer", 1, 8)]
    [InlineData("f({a = 1})", "Invalid shorthand property initializer", 1, 6)]
    [InlineData("for (a + b of c);", "Invalid left-hand side in for-loop", 1, 6)]
    [InlineData("for (let a, b of c);", "Invalid left-hand side in for-of loop: Must have a single binding.", 1, 6)]
    [InlineData("for (let.x of [])", "The left-hand side of a for-of loop may not start with 'let'.", 1, 6)]
    [InlineData("a || b => c", "Malformed arrow function parameter list", 1, 3)]
    [InlineData("1 + x => 1", "Malformed arrow function parameter list", 1, 3)]
    [InlineData("typeof x => 1", "Malformed arrow function parameter list", 1, 1)]
    [InlineData("new x => 1", "Malformed arrow function parameter list", 1, 1)]
    [InlineData("({__proto__: 1, __proto__: 2})", "Duplicate __proto__ fields are not allowed in object literals", 1, 17)]
    [InlineData("({...a,} = {})", "Rest element must be last element", 1, 3)]
    [InlineData("async (...a,) => 1", "Rest parameter must be last formal parameter", 1, 8)]
    [InlineData("v\\u0061r x", "Keyword must not contain escaped characters", 1, 1)]
    [InlineData("({\\u0069f})", "Keyword must not contain escaped characters", 1, 3)]
    [InlineData("var x = await y", "await is only valid in async functions and the top level bodies of modules", 1, 9)]
    [InlineData(
        "[1].forEach(x => { const r = await x; })",
        "await is only valid in async functions and the top level bodies of modules",
        1,
        30
    )]
    [InlineData("await 1", "await is only valid in async functions and the top level bodies of modules", 1, 1)]
    [InlineData("async function f(a = await 1) {}", "Illegal await-expression in formal parameters of async function", 1, 22)]
    [InlineData("async () => { (a = await 1) => 1 }", "Illegal await-expression in formal parameters of async function", 1, 20)]
    [InlineData("class A extends B { constructor() { new super() } }", "'super' keyword unexpected here", 1, 41)]
    [InlineData("for (let a = 1 of c);", "for-of loop variable declaration may not have an initializer.", 1, 6)]
    [InlineData("for (const a;;);", "Missing initializer in const declaration", 1, 12)]
    [InlineData("const a;", "Missing initializer in const declaration", 1, 8)]
    [InlineData("let [a];", "Missing initializer in destructuring declaration", 1, 8)]
    [InlineData("new.target", "new.target expression is not allowed here", 1, 1)]
    [InlineData("super.x", "'super' keyword unexpected here", 1, 1)]
    [InlineData("({ m() { super(); } })", "'super' keyword unexpected here", 1, 10)]
    [InlineData("class A { constructor() { super(); } }", "'super' keyword unexpected here", 1, 27)]
    [InlineData("new a?.b", "Invalid optional chain from new expression", 1, 6)]
    [InlineData("throw\na", "Illegal newline after throw", 2, 1)]
    [InlineData("try {}", "Missing catch or finally after try", 1, 7)]
    [InlineData("switch (a) { default: default: }", "More than one default clause in switch statement", 1, 23)]
    [InlineData("`abc${d", "Unterminated template literal", 1, 1)]
    [InlineData("a = /abc", "Invalid regular expression: missing /", 1, 5)]
    [InlineData("a = /x/gg", "Invalid regular expression flags", 1, 5)]
    [InlineData("a = /x/q", "Invalid regular expression flags", 1, 5)]
    public void Malformed_scripts_fail_at_the_offending_token(string source, string message, int line, int column)
    {
        AssertError(source, message, line, column);
    }

    [Theory]
    [InlineData("return 1", "Illegal return statement", 1, 1)]
    [InlineData("break", "Illegal break statement", 1, 1)]
    [InlineData("continue", "Illegal continue statement: no surrounding iteration statement", 1, 1)]
    [InlineData("while (a) { function f() { break } }", "Illegal break statement", 1, 28)]
    [InlineData("a: { continue a; }", "Illegal continue statement: 'a' does not denote an iteration statement", 1, 6)]
    [InlineData("for (;;) break b", "Undefined label 'b'", 1, 16)]
    [InlineData("a: a: ;", "Label 'a' has already been declared", 1, 4)]
    [InlineData("let a; let a;", "Identifier 'a' has already been declared", 1, 12)]
    [InlineData("let a; var a;", "Identifier 'a' has already been declared", 1, 12)]
    [InlineData("var a; let a;", "Identifier 'a' has already been declared", 1, 12)]
    [InlineData("{ var a; } let a;", "Identifier 'a' has already been declared", 1, 16)]
    [InlineData("let a; { var a; }", "Identifier 'a' has already been declared", 1, 14)]
    [InlineData("{ function f() {} async function f() {} }", "Identifier 'f' has already been declared", 1, 34)]
    [InlineData(
        "class C { m(...a) { 'use strict' } }",
        "Illegal 'use strict' directive in function with non-simple parameter list",
        1,
        21
    )]
    [InlineData("async (a = (await) => {}) => {}", "'await' is not a valid identifier name in an async function", 1, 13)]
    [InlineData(
        "class C extends class { x = this.#f } { #f }",
        "Private field '#f' must be declared in an enclosing class",
        1,
        33
    )]
    [InlineData("const a = 1; function a() {}", "Identifier 'a' has already been declared", 1, 23)]
    [InlineData("class A {} class A {}", "Identifier 'A' has already been declared", 1, 18)]
    [InlineData("function f(a) { let a; }", "Identifier 'a' has already been declared", 1, 21)]
    [InlineData("try {} catch (e) { let e; }", "Identifier 'e' has already been declared", 1, 24)]
    [InlineData("try {} catch ([e]) { var e; }", "Identifier 'e' has already been declared", 1, 26)]
    [InlineData("try {} catch ([e, e]) {}", "Identifier 'e' has already been declared", 1, 19)]
    [InlineData("let let = 1", "let is disallowed as a lexically bound name", 1, 5)]
    [InlineData("let [a, a] = b", "Identifier 'a' has already been declared", 1, 9)]
    [InlineData("((a, a) => 1)", "Duplicate parameter name not allowed in this context", 1, 6)]
    [InlineData("function f(a, [a]) {}", "Duplicate parameter name not allowed in this context", 1, 16)]
    [InlineData("({ m(a, a) {} })", "Duplicate parameter name not allowed in this context", 1, 9)]
    [InlineData("if (a) let b = 1", "Lexical declaration cannot appear in a single-statement context", 1, 8)]
    [InlineData("while (a) const b = 1", "Lexical declaration cannot appear in a single-statement context", 1, 11)]
    [InlineData("if (a) async function f() {}", "Async functions can only be declared at the top level or inside a block.", 1, 8)]
    [InlineData("({ get a(b) {} })", "Getter must not have any formal parameters.", 1, 9)]
    [InlineData("({ set a() {} })", "Setter must have exactly one formal parameter.", 1, 9)]
    [InlineData("({ set a(...b) {} })", "Setter function argument must not be a rest parameter", 1, 9)]
    [InlineData("class A { constructor() {} constructor() {} }", "A class may only have one constructor", 1, 28)]
    [InlineData("class A { get constructor() {} }", "Class constructor may not be an accessor", 1, 15)]
    [InlineData("class A { async constructor() {} }", "Class constructor may not be an async method", 1, 17)]
    [InlineData("class A { static prototype() {} }", "Classes may not have a static property named 'prototype'", 1, 18)]
    [InlineData("function f(...a, b) {}", "Rest parameter must be last formal parameter", 1, 16)]
    [InlineData("function f(...a = 1) {}", "Rest parameter may not have a default initializer", 1, 17)]
    [InlineData("async function f() { var await; }", "Unexpected reserved word", 1, 26)]
    [InlineData("async function f() { await => 1 }", "Unexpected token '=>'", 1, 28)]
    public void Early_errors_are_found_before_anything_runs(string source, string message, int line, int column)
    {
        AssertError(source, message, line, column);
    }

    [Theory]
    [InlineData("class A { get #a() {} static set #a(v) {} }")]
    [InlineData("class A { get #a() {} get #a() {} }")]
    [InlineData("class A { static #a; static #a() {} }")]
    [InlineData("class A { #a() {} set #a(v) {} }")]
    public void A_private_name_is_declared_once_or_by_an_accessor_pair(string source)
    {
        Assert.Equal("Identifier '#a' has already been declared", ScriptDump.Error(source).Message);
    }

    // Message and place as V8 (Node 24) reports them.
    [Theory]
    [InlineData("class A{constructor=1}", "Classes may not have a field named 'constructor'", 1, 9)]
    [InlineData("class A{'constructor'}", "Classes may not have a field named 'constructor'", 1, 9)]
    [InlineData("class A{static constructor}", "Classes may not have a field named 'constructor'", 1, 16)]
    [InlineData("class A{static prototype}", "Classes may not have a static property named 'prototype'", 1, 16)]
    [InlineData("class A{#constructor}", "Classes may not have a field named 'constructor'", 1, 9)]
    [InlineData("class A{#constructor(){}}", "Class constructor may not be a private method", 1, 9)]
    [InlineData("class A{#a;#a}", "Identifier '#a' has already been declared", 1, 12)]
    [InlineData("class A{get #a(){} set #a(v){} #a}", "Identifier '#a' has already been declared", 1, 32)]
    [InlineData("class A{m(){this.#b}}", "Private field '#b' must be declared in an enclosing class", 1, 17)]
    [InlineData("x.#b", "Private field '#b' must be declared in an enclosing class", 1, 2)]
    [InlineData("#b in x", "Private field '#b' must be declared in an enclosing class", 1, 1)]
    [InlineData("class A{#a;m(){delete this.#a}}", "Private fields can not be deleted", 1, 28)]
    [InlineData("class A{#a;m(){delete this?.#a}}", "Private fields can not be deleted", 1, 29)]
    [InlineData("class A extends B{#a;m(){super.#a}}", "Unexpected private field", 1, 32)]
    [InlineData(
        "class A{x=arguments}",
        "'arguments' is not allowed in class field initializer or static initialization block",
        1,
        11
    )]
    [InlineData(
        "class A{x=()=>arguments}",
        "'arguments' is not allowed in class field initializer or static initialization block",
        1,
        15
    )]
    [InlineData(
        "class A{x={arguments}}",
        "'arguments' is not allowed in class field initializer or static initialization block",
        1,
        12
    )]
    [InlineData(
        "class A{static{arguments}}",
        "'arguments' is not allowed in class field initializer or static initialization block",
        1,
        16
    )]
    [InlineData("class A{static{await}}", "Unexpected reserved word", 1, 16)]
    [InlineData("class A{static{return}}", "Illegal return statement", 1, 16)]
    [InlineData("class A{static{super()}}", "'super' keyword unexpected here", 1, 16)]
    [InlineData("class A extends B{x=super()}", "'super' keyword unexpected here", 1, 21)]
    [InlineData("class A{a b}", "Unexpected identifier 'b'", 1, 11)]
    [InlineData("class A{a=1 b=2}", "Unexpected identifier 'b'", 1, 13)]
    [InlineData("class A{a=1,b=2}", "Unexpected token ','", 1, 12)]
    [InlineData("class A{a", "Unexpected end of input", 1, 10)]
    [InlineData("class A{#a;m(){#a}}", "Unexpected identifier '#a'", 1, 16)]
    [InlineData("class A{#a;m(){1+#a in x}}", "Unexpected identifier '#a'", 1, 18)]
    [InlineData("class A{#a;m(){#a in #a in x}}", "Unexpected identifier '#a'", 1, 22)]
    [InlineData("({#a:1})", "Unexpected identifier '#a'", 1, 3)]
    [InlineData("class A{static{var a;let a}}", "Identifier 'a' has already been declared", 1, 26)]
    [InlineData("class A{static{break}}", "Illegal break statement", 1, 16)]
    [InlineData("async()=>{class A{x=await 1}}", "Unexpected number", 1, 27)]
    [InlineData("class A{static{class await{}}}", "Unexpected reserved word", 1, 22)]
    public void Class_members_are_checked_before_anything_runs(string source, string message, int line, int column)
    {
        AssertError(source, message, line, column);
    }

    [Theory]
    [InlineData("'use strict'; var x = 010", "Octal literals are not allowed in strict mode.", 1, 23)]
    [InlineData("'use strict'; var x = 09", "Decimals with leading zeros are not allowed in strict mode.", 1, 23)]
    [InlineData("'use strict'; '\\1'", "Octal escape sequences are not allowed in strict mode.", 1, 15)]
    [InlineData("'\\1'; 'use strict';", "Octal escape sequences are not allowed in strict mode.", 1, 1)]
    [InlineData("'use strict'; delete x", "Delete of an unqualified identifier in strict mode.", 1, 22)]
    [InlineData("'use strict'; eval = 1", "Unexpected eval or arguments in strict mode", 1, 15)]
    [InlineData("'use strict'; arguments++", "Unexpected eval or arguments in strict mode", 1, 15)]
    [InlineData("'use strict'; var eval", "Unexpected eval or arguments in strict mode", 1, 19)]
    [InlineData("'use strict'; ({ eval = 0 } = {})", "Unexpected eval or arguments in strict mode", 1, 18)]
    [InlineData("'use strict'; var interface", "Unexpected strict mode reserved word", 1, 19)]
    [InlineData("'use strict'; let = 1", "Unexpected strict mode reserved word", 1, 15)]
    [InlineData("'use strict'; with (a) {}", "Strict mode code may not include a with statement", 1, 15)]
    [InlineData(
        "'use strict'; if (a) function f() {}",
        "In strict mode code, functions can only be declared at top level or inside a block.",
        1,
        22
    )]
    [InlineData("function f(a, a) { 'use strict' }", "Duplicate parameter name not allowed in this context", 1, 15)]
    [InlineData("function eval() { 'use strict' }", "Unexpected eval or arguments in strict mode", 1, 10)]
    [InlineData(
        "function f(a = 1) { 'use strict' }",
        "Illegal 'use strict' directive in function with non-simple parameter list",
        1,
        21
    )]
    [InlineData("class A { m() { var x = 010 } }", "Octal literals are not allowed in strict mode.", 1, 25)]
    [InlineData("class yield {}", "Unexpected strict mode reserved word", 1, 7)]
    public void Strict_code_refuses_what_sloppy_code_allows(string source, string message, int line, int column)
    {
        AssertError(source, message, line, column);
    }

    // As Node reports them.
    [Theory]
    [InlineData("function* g(a = yield) {}", "Yield expression not allowed in formal parameter", 1, 17)]
    [InlineData("function* g() { var yield }", "Unexpected identifier 'yield'", 1, 21)]
    [InlineData("'use strict'; function* g() { var yield }", "Unexpected strict mode reserved word", 1, 35)]
    [InlineData("function* g() { yield = 1 }", "Unexpected token '='", 1, 23)]
    [InlineData("function* g() { (x = yield) => {} }", "Yield expression not allowed in formal parameter", 1, 22)]
    [InlineData("function* g() { (yield) => {} }", "Invalid destructuring assignment target", 1, 18)]
    [InlineData("(function* yield() {})", "Unexpected identifier 'yield'", 1, 12)]
    [InlineData("function* g() { function yield() {} }", "Unexpected identifier 'yield'", 1, 26)]
    [InlineData("function* g() { yield\n* 2 }", "Unexpected token '*'", 2, 1)]
    [InlineData("function* g() { 1 + yield 2 }", "Unexpected identifier 'yield'", 1, 21)]
    [InlineData("function* g() { void yield }", "Unexpected identifier 'yield'", 1, 22)]
    [InlineData("function f() { yield 1 }", "Unexpected number", 1, 22)]
    [InlineData("({ get *a() {} })", "Unexpected token '*'", 1, 8)]
    [InlineData("class A { *constructor() {} }", "Class constructor may not be a generator", 1, 12)]
    [InlineData("class A { get *a() {} }", "Unexpected token '*'", 1, 15)]
    [InlineData("class A { *a }", "Unexpected token '}'", 1, 14)]
    [InlineData("({ *a })", "Unexpected token '}'", 1, 7)]
    [InlineData("({ *a: 1 })", "Unexpected token ':'", 1, 6)]
    [InlineData("if (1) function* g() {}", "Generators can only be declared at the top level or inside a block.", 1, 16)]
    [InlineData("label: function* g() {}", "Generators can only be declared at the top level or inside a block.", 1, 16)]
    [InlineData(
        "while(1) function* g(){}",
        "In non-strict mode code, functions can only be declared at top level, inside a block, or as the body of an if statement.",
        1,
        10
    )]
    [InlineData("async function* g(a = yield) {}", "Yield expression not allowed in formal parameter", 1, 23)]
    [InlineData("async function* g(a = await 1) {}", "Illegal await-expression in formal parameters of async function", 1, 23)]
    [InlineData("function* g() { ({ yield }) }", "Unexpected identifier 'yield'", 1, 20)]
    [InlineData("function* g() { yield ? 1 : 2 }", "Unexpected token '?'", 1, 23)]
    [InlineData("function* g() { yield* }", "Unexpected token '}'", 1, 24)]
    [InlineData("function f() { for await (x of y); }", "Unexpected reserved word", 1, 20)]
    [InlineData("async function f() { for await (x in y); }", "Unexpected token 'in'", 1, 35)]
    [InlineData("async function f() { for await (;;); }", "Unexpected token ';'", 1, 33)]
    [InlineData(
        "async function f() { for await (let x = 1 of y); }",
        "for-await-of loop variable declaration may not have an initializer.",
        1,
        33
    )]
    [InlineData(
        "async function f() { for await (let x, z of y); }",
        "Invalid left-hand side in for-await-of loop: Must have a single binding.",
        1,
        33
    )]
    [InlineData("async function f() { for await x }", "Unexpected identifier 'x'", 1, 32)]
    [InlineData("function* g() { yi\\u0065ld 1 }", "Keyword must not contain escaped characters", 1, 17)]
    [InlineData("async function* g() { yield await 1; await yield 2; yield\n1 }", "Unexpected identifier 'yield'", 1, 44)]
    [InlineData("function* g() { try {} catch (yield) {} }", "Unexpected identifier 'yield'", 1, 31)]
    [InlineData("function* g() { let yield }", "Unexpected identifier 'yield'", 1, 21)]
    [InlineData("function* g(yield) {}", "Unexpected identifier 'yield'", 1, 13)]
    [InlineData("function* g() { (yield, a) => 1 }", "Invalid destructuring assignment target", 1, 18)]
    [InlineData("function* g() { yield: 1 }", "Unexpected token ':'", 1, 22)]
    [InlineData("function* g() { (a, b = 1 + (yield)) => 1 }", "Yield expression not allowed in formal parameter", 1, 30)]
    [InlineData("function* g(){ async (x = yield) => 1 }", "Yield expression not allowed in formal parameter", 1, 27)]
    [InlineData("for await (x of y);", "Unexpected reserved word", 1, 5)]
    [InlineData("function* g() { ({a: yield} = 1) }", "Invalid destructuring assignment target", 1, 22)]
    [InlineData("class A { x = yield }", "Unexpected strict mode reserved word", 1, 15)]
    [InlineData("function* g() { class A { x = yield } }", "Unexpected strict mode reserved word", 1, 31)]
    [InlineData("function* g() { yield in {} }", "Unexpected token 'in'", 1, 23)]
    public void Generators_and_async_iteration_have_early_errors(string source, string message, int line, int column)
    {
        AssertError(source, message, line, column);
    }

    [Theory]
    [InlineData("function* yield() {}")]
    [InlineData("function* g() { class A extends (yield) {} }")]
    [InlineData("new (function* g(){})")]
    [InlineData("function* g() { ({ yield: 1 }).yield }")]
    [InlineData("class A { static async *#a() {} async *[1]() {} }")]
    [InlineData("function* g() { `${yield}`; f(yield, yield 1); [yield]; ({a: yield}); a[yield] }")]
    [InlineData("function* g() { class A { [yield] = 1 } }")]
    [InlineData("async function f() { for await (var [a] of b) ; for await (a.b of c); for await (let of of x); }")]
    [InlineData("function* g() { yield\n\n[1] }")]
    [InlineData("function* g() { (function yield() {}) }")]
    [InlineData("function* g() { yield yield yield 1 }")]
    [InlineData("function* g() { yield /re/g }")]
    public void Generators_and_async_iteration_are_read(string source)
    {
        Assert.Null(ScriptParser.Parse(source).Error);
    }

    [Theory]
    [InlineData("with (a) {}", "with statements are not supported", 1, 1)]
    [InlineData("a?.b`x`", "Invalid tagged template on optional chain", 1, 5)]
    [InlineData("`\\01`", "Octal escape sequences are not allowed in template strings", 1, 2)]
    [InlineData("tag`a${`\\xg`}`", "Invalid hexadecimal escape sequence", 1, 9)]
    [InlineData("import x from 'y'", "Cannot use import statement outside a module", 1, 1)]
    [InlineData("import()", "import() requires a specifier", 1, 8)]
    [InlineData("import.meta", "Cannot use 'import.meta' outside a module", 1, 8)]
    [InlineData("export const a = 1", "Unexpected token 'export'", 1, 1)]
    public void Syntax_outside_the_supported_subset_is_a_syntax_error(string source, string message, int line, int column)
    {
        AssertError(source, message, line, column);
    }

    [Theory]
    [InlineData("while (0) function f() {}", 11)]
    [InlineData("for (;;) a: function f() {}", 13)]
    [InlineData("if (1) a: b: function f() {}", 14)]
    public void A_function_is_no_statement_of_a_loop_nor_a_labelled_one_of_an_if(string source, int column)
    {
        AssertError(
            source,
            "In non-strict mode code, functions can only be declared at top level, inside a block, or as the body of an if statement.",
            1,
            column
        );
    }

    [Theory]
    [InlineData("var a; var a; function a() {}")]
    [InlineData("#!/usr/bin/env node\nvar a;")]
    [InlineData("a: b: function f() {}")]
    [InlineData("({__proto__: a, __proto__: b}) => 1")]
    [InlineData("a ? b => 1 : c => 1")]
    [InlineData("for (let.x in {});")]
    [InlineData("var await; await\n(1); (a = await) => 1")]
    [InlineData("function f(a, a) {}")]
    [InlineData("try {} catch (e) { var e; }")]
    [InlineData("{ function f() {} function f() {} }")]
    [InlineData("let a; { let a; }")]
    [InlineData("var x = 010 + 09 + '\\1'")]
    [InlineData("delete x; eval = 1; var arguments, interface")]
    [InlineData("function f(a) { var a; }")]
    [InlineData("var await = 1; async function f() { await await1; } var g = async => async")]
    [InlineData("a: { break a; } b: while (1) { continue b; }")]
    [InlineData("for (let i = 0;;) { let i; }")]
    [InlineData("switch (a) { case 1: let b; }")]
    [InlineData("label: function f() {}")]
    [InlineData("if (a) function f() {}")]
    public void Sloppy_code_allows_what_annex_b_and_es2020_allow(string source)
    {
        ScriptDump.Program(source);
    }

    [Theory]
    [InlineData("return 1", "Illegal return statement")]
    [InlineData("function f() { await 1 }", "Unexpected reserved word")]
    [InlineData("let await = 1", "Unexpected reserved word")]
    [InlineData("({await})", "Unexpected reserved word")]
    [InlineData("new.target", "new.target expression is not allowed here")]
    [InlineData("export { nope }", "Export 'nope' is not defined in module")]
    [InlineData("export { nope as x }; let y", "Export 'nope' is not defined in module")]
    [InlineData("with (a) {}", "Strict mode code may not include a with statement")]
    [InlineData("export 1", "Unexpected token 'export'")]
    [InlineData("let a; export let a", "Identifier 'a' has already been declared")]
    [InlineData("{ export let b = 1 }", "Unexpected token 'export'")]
    [InlineData("var x = 010", "Octal literals are not allowed in strict mode.")]
    [InlineData("export default 1 2", "Unexpected number")]
    [InlineData("import.meta = 1", "Invalid left-hand side in assignment")]
    [InlineData("import.meta ??= 1", "Invalid left-hand side in assignment")]
    [InlineData("import.meta++", "Invalid left-hand side expression in postfix operation")]
    [InlineData("[import.meta] = [1]", "Invalid destructuring assignment target")]
    [InlineData("for (import.meta of []);", "Invalid left-hand side in for-loop")]
    [InlineData("new import('x')", "Cannot use new with import")]
    [InlineData("function a() {} function a() {}", "Identifier 'a' has already been declared")]
    [InlineData("function a() {} { var a; }", "Identifier 'a' has already been declared")]
    [InlineData("var a; function a() {}", "Identifier 'a' has already been declared")]
    [InlineData("let q; export { q, q }", "Duplicate export of 'q'")]
    [InlineData("let q, r; export { q as s, r as s }", "Duplicate export of 's'")]
    [InlineData("export let q = 1; export { q }", "Duplicate export of 'q'")]
    [InlineData("let q; export default q; export { q as default }", "Duplicate export of 'default'")]
    [InlineData("let q; export { if }", "Unexpected reserved word")]
    [InlineData("let q; export { 'q' }", "String literal module export names must be followed by a 'from' clause")]
    public void A_module_is_checked_as_strict_code_with_await_reserved(string source, string message)
    {
        ScriptSyntaxException error = Assert.Throws<ScriptSyntaxException>(() =>
            ScriptParser.ParseModule(source, ScriptLimits.Default, CancellationToken.None)
        );
        Assert.Equal(message, error.Message);
    }
}
