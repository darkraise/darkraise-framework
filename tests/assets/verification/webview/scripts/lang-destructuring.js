// Destructuring: declarations, assignment, parameters, catch and loops; defaults, rest, nesting, order of evaluation.
const { a, b: renamed, c = "default", ["d" + 1]: computed, "e f": quoted, 3: three } = { a: 1, b: 2, d1: "d", "e f": "q", 3: "t" };
console.log(a, renamed, c, computed, quoted, three);
const [x, , y = "dy", [z, w = z + 1] = [5], ...rest] = [1, 2, undefined, undefined, 6, 7, 8];
console.log(x, y, z, w, rest.length, rest[0], rest[2]);
let { deep: { list: [first, { inner }], missing: { gone } = { gone: "fallback" } }, ...others } = {
  deep: { list: ["f", { inner: "i" }] }, k1: 1, k2: 2,
};
console.log(first, inner, gone, others.k1 + others.k2, "deep" in others);
var { length, 0: head, [1]: second } = "text";
console.log(length, head, second);

// Swaps, members as targets, the value of the expression.
var s = 1, t = 2;
[s, t] = [t, s];
console.log(s, t);
var target = { arr: [0, 0, 0] }, i = 0;
[target.first, target["sec" + "ond"], target.arr[i++], ...target.others] = [10, 20, 30, 40, 50];
({ a: target.a, b: target.arr[i], ...target.more } = { a: "A", b: "B", c: "C" });
console.log(target.first, target.second, target.arr[0], target.arr[1], target.others.length, target.a, target.more.c, i);
var source = { a: 1 }, result = ({ a: s } = source);
console.log(result === source, s, ([t] = "xy"), t);

// Parameters.
function area({ w = 2, h = w * 2, unit: { name } = { name: "px" } } = {}, [k1, k2 = k1] = [3], ...{ length: extra }) {
  return w * h + name + k1 + k2 + extra;
}
console.log(area(), area({ w: 3 }), area({ h: 1, unit: { name: "em" } }, [1, 2], "x", "y"), area.length);
const pick = ({ v }) => v, tail = ([, ...r]) => r.length, both = (p, { q }, [r2]) => p + q + r2;
console.log(pick({ v: "pv" }), tail([1, 2, 3]), both(1, { q: 2 }, [3]), both.length);
function captured({ n }, [m]) { return { up: () => ++n, read: () => n + m }; }
var c1 = captured({ n: 1 }, [10]), c2 = captured({ n: 5 }, [50]);
c1.up(); c1.up();
console.log(c1.read(), c2.read());

// Loops and catch.
var out = "";
for (const [key, { v: val = "none" }] of [["k", { v: 1 }], ["l", {}]]) out += key + val + ";";
for (let { length: len } of ["a", "bb"]) out += len;
for (var [ch0, ch1] in { ab: 1, cd: 2 }) out += ch1 + ch0;
var box = {};
for (box.item of [7, 8]) out += box.item;
for ([box.p, box["q"]] of [[1, 2]]) out += box.p + box.q;
try { throw { code: 5, info: ["i0"] }; } catch ({ code, info: [i0], none = "n" }) { out += code + i0 + none; }
console.log(out);

// Names and evaluation order.
const { fn = () => 1, kl = class {} } = {};
console.log(fn.name, kl.name);
var order = "";
function note(l, v) { order += l; return v; }
({ [note("k", "p")]: note("t", target)[note("m", "x")] = note("d", 1) } = { get p() { order += "g"; } });
[note("T", target)[note("M", "y")] = note("D", 2)] = [];
console.log(order, target.x, target.y);

// Failures.
function attempt(label, f) { try { console.log(label, f()); } catch (e) { console.log(label, e.name + ": " + e.message); } }
var undef, obj = {};
attempt("undefined", () => { const { a } = undef; });
attempt("member", () => { const { a } = obj.nothing; });
attempt("empty", () => { const {} = null; });
attempt("nested", () => { const { a: { b } } = {}; });
attempt("parameter", () => (({ a }) => a)());
attempt("array", () => { const [a] = obj; });
attempt("array undefined", () => { const [a] = undef; });
attempt("number", () => { const { a = "from default" } = 5; return a; });
attempt("dead zone", () => { const { a = b, b } = {}; });
attempt("constant", () => { const k = 1; [k] = [2]; });
attempt("default throws", () => { const { a = (() => { throw new RangeError("d"); })() } = {}; });
