// The iteration protocol: for...of, spread, custom iterators, closing, and what ends them.
var out = "";
for (const v of [1, 2, 3]) out += v;
for (const ch of "a\u{1F600}b") out += "[" + ch.length + "]";
for (var v2 of [, 1]) out += v2;
console.log(out, v2);
const fns = [];
for (const v of ["x", "y"]) fns[fns.length] = () => v;
console.log(fns[0]() + fns[1]());
var grow = [1, 2], seen = 0;
for (const g of grow) { if (seen++ < 3) grow[grow.length] = g; }
console.log(seen, grow.length);

// An iterator that logs what is asked of it.
function range(n, log, extra) {
  return { [Symbol.iterator]() { let i = 0; return { next() { log.t += "n"; return i < n ? { value: i++, done: false } : { value: "end", done: true }; }, return() { log.t += "r"; return {}; }, ...extra }; } };
}
var l = { t: "" };
for (const v of range(2, l)) l.t += v;
console.log("whole", l.t);
l.t = "";
for (const v of range(9, l)) { if (v == 1) continue; if (v == 3) break; l.t += v; }
console.log("break", l.t);
l.t = "";
(function () { for (const v of range(9, l)) if (v == 1) return; })();
console.log("return", l.t);
l.t = "";
try { for (const v of range(9, l)) throw new Error("body"); } catch (e) { l.t += e.message; }
console.log("throw", l.t);
l.t = "";
outer: for (const a of range(3, l)) { for (const b of range(3, l)) { l.t += a + "" + b; if (b == 1) continue outer; if (a == 1) break outer; } }
console.log("labels", l.t);
l.t = "";
(function () { for (const v of range(9, l)) { try { return; } finally { l.t += "f"; } } })();
console.log("finally", l.t);
l.t = "";
var [d1, d2] = range(9, l);
console.log("pattern", d1, d2, l.t);
l.t = "";
var [e1, e2, e3] = range(2, l);
console.log("exhausted", e1, e2, e3, l.t);
l.t = "";
var [...all] = range(3, l);
console.log("rest", all.length, l.t);
l.t = "";
var [] = range(3, l);
console.log("empty", l.t);
l.t = "";
try { var [f1 = (() => { throw new Error("default"); })()] = range(0, l); } catch (e) { l.t += e.message; }
try { var [{ bad }] = { [Symbol.iterator]: () => ({ next: () => ({ value: null }), return() { l.t += "R"; return {}; } }) }; } catch (e) { l.t += e.name; }
console.log("pattern throws", l.t);
l.t = "";
try { for (const v of range(9, l, { return() { l.t += "r"; throw new Error("return"); } })) throw new Error("body wins"); } catch (e) { l.t += e.message; }
try { for (const v of range(9, l, { return() { l.t += "r"; throw new Error("return"); } })) break; } catch (e) { l.t += e.message; }
try { for (const v of range(9, l, { return() { return 1; } })) break; } catch (e) { l.t += e.name; }
try { for (const v of range(9, l, { next() { throw new Error("next"); } })) ; } catch (e) { l.t += e.message; }
try { for (const v of range(9, l, { next() { return 5; } })) ; } catch (e) { l.t += e.name; }
console.log("errors", l.t);

// Spread.
function show(...args) { return args.length + ":" + args[0] + args[args.length - 1]; }
var arr = [1, 2, 3];
console.log([0, ...arr, ...range(2, l), , ..."hi"].length, show(...arr), show("a", ...arr, "z"), show(...[]), show(...arr, ...arr));
class P { constructor(...a) { this.n = a.length; } }
class Q extends P { constructor(...a) { super(...a, ...a); } }
console.log(new P(...arr).n, new Q(...arr).n, new Array(...arr).length, arr.values === arr[Symbol.iterator]);
var holes = [...[, 1]];
console.log(0 in holes, holes[0], holes.length);
(function () { console.log(show(...arguments), [...arguments].length, arguments[Symbol.iterator] === arr.values); })("p", "q");
var merged = { a: 1, b: 1, ...{ b: 2, c: 3 }, c: 4, ...null, ...undefined, ...[9], ..."s", ...7 };
var keys = "";
for (var k in merged) keys += k + merged[k] + "|";
console.log(keys);
var obj = { m(...a) { return this.tag + a.length; }, tag: "T" };
console.log(obj.m(...arr), obj["m"](...arr, 4), obj?.m(...arr), obj.none?.(...arr));

// Built-in iterators as objects.
var it = arr[Symbol.iterator](), step = it.next();
console.log(step.value, step.done, it[Symbol.iterator]() === it, `${it}`, it.next().value, it.next().value, it.next().done, it.next().value);
for (const rest of (it = arr.values(), it.next(), it)) out = rest;
console.log(out, `${""[Symbol.iterator]()}`);
var s1 = Symbol("d"), s2 = Symbol("d"), bag = { [s1]: 1, [s2]: 2 };
console.log(bag[s1] + bag[s2], s1 === s2, typeof s1, typeof Symbol.iterator);
function attempt(label, f) { try { console.log(label, f()); } catch (e) { console.log(label, e.name); } }
attempt("object", () => { for (const v of {}) ; });
attempt("number", () => [...5]);
attempt("undefined", () => show(...undefined));
attempt("null", () => { for (const v of null) ; });
attempt("no object", () => { for (const v of { [Symbol.iterator]: () => 1 }) ; });
attempt("no next", () => { for (const v of { [Symbol.iterator]: () => ({}) }) ; });
attempt("new Symbol", () => new Symbol());
Array.prototype[Symbol.iterator] = function () { return { next: () => ({ done: true }) }; };
console.log([...[1, 2]].length);
