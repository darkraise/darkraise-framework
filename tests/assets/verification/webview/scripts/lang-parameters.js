// Parameters with defaults: their own scope, the arguments object and the dead zone. One line each: the value, or the
// message of what it throws.
function edge(f) { try { console.log(JSON.stringify(f())); } catch (e) { console.log(e.name + ": " + e.message); } }
const items = [1, 2, 3], canvas = "outer", root = "R", g = () => "outer g", x = "o";
edge(() => { const f = (list = items) => { let items = list.filter(v => v > 1); return items }; return f(); });
edge(() => { function f(c = canvas) { const canvas = "inner"; return [c, canvas] } return f(); });
edge(() => { function f(h = g) { function g() { return "inner" } return [h(), g()] } return f(); });
edge(() => { function f({ a = root } = {}) { const root = a + "!"; return root } return f(); });
edge(() => { function f(a, r = () => x) { var x = 2; class y { } return [a, r(), x, typeof y] } return f(1); });
edge(() => { function f(a, r = () => a) { a = 2; return r() } return f(1); });
edge(() => { function f(a, r = () => a) { var a; a = 2; return [a, r()] } return f(1); });
edge(() => { function f(a, r = () => a) { var a, b = a; return [a, b] } return f(1); });
edge(() => { function f(a = 1, r = () => a) { if (a) { var a = 5 } return [a, r()] } return f(); });
edge(() => { function f(a = 1) { function a() { } return typeof a } return f(); });
edge(() => { function f(a = 1, b = () => a) { { function a() { } } return [typeof a, b()] } return f(); });
edge(() => { function f({ [canvas]: v }, w = v) { let canvas = 3; return [v, w, canvas] } return f({ outer: 7 }); });
edge(() => { const r = []; for (const p of [1, 2]) r.push(((a = p, s = () => a + p) => { let p = 9; return s() + p })()); return r; });
edge(() => { const f = function self(a = self) { var self = 1; return [a === f, self] }; return f(); });
edge(() => { const f = async (a = x) => { const x = await a; return x }; return f() instanceof Promise; });
edge(() => { class A { m(a = this.k, b = super.toString) { let k = a; return [k, typeof b] } } A.prototype.k = 4; return new A().m(); });
edge(() => { class A { constructor(a = 1) { let b = a; this.b = b } } class B extends A { constructor(q = super(5)) { let w = this.b; this.w = w } } return new B().w; });
edge(() => { function f(...[a, b = a]) { let c = b; return c } return f(3); });

// arguments
edge(() => { function f(a = arguments.length, b = arguments[1]) { return [a, b] } return f(undefined, undefined, 3); });
edge(() => { function f() { var arguments; return typeof arguments } return f(1); });
edge(() => { function f() { var arguments = 4; return arguments } return f(1); });
edge(() => { function f(a = 1) { var arguments; return arguments.length } return f(1, 2); });
edge(() => { function f(a = arguments) { var arguments = 2; return [a.length, arguments] } return f(undefined, 2); });
edge(() => { function f(a = () => arguments) { let arguments = 2; return [a().length, arguments] } return f(undefined, 2); });
edge(() => { function f(a = 1) { let arguments; return typeof arguments } return f(1); });
edge(() => { function f(a = 1) { function arguments() { } return typeof arguments } return f(1); });
edge(() => { function f(arguments = 3) { return arguments } return f(); });
edge(() => { function f(arguments) { var arguments; return arguments } return f(6); });
edge(() => { function f() { if (0) { var arguments } return (() => arguments[0])() } return f(8); });
edge(() => { function f() { const h = () => { var arguments; return typeof arguments }; return h() } return f(8); });

// The dead zone: each parameter exists once those before it are bound.
edge(() => { function f(a = b, b = 1) { return [a, b] } return f(); });
edge(() => { function f(a = b, b = 1) { return [a, b] } return f(2); });
edge(() => { function f(a = a) { return a } return f(); });
edge(() => { function f(a = b, b) { return a } return f(undefined, 2); });
edge(() => { function f(a = typeof b, b = 1) { return a } return f(); });
edge(() => { function f(a = (b = 3), b = 1) { return [a, b] } return f(); });
edge(() => { function f(a = () => b, b = 1) { return a() } return f(); });
edge(() => { function f(a = (() => b)(), b = 1) { return a } return f(); });
edge(() => { function f([a = b], b = 1) { return a } return f([]); });
edge(() => { function f({ a, b = a, c = d, d }) { return [a, b, c, d] } return [f({ a: 1, c: 2 }), f({})]; });
edge(() => { function f(a = r, ...r) { return a } return f(undefined, 1); });
edge(() => { function f(a, b = a, c = a + b) { return [a, b, c] } return f(1); });
edge(() => { function f(a = a1(), b = 2) { function a1() { return 1 } return a } return f(); });
