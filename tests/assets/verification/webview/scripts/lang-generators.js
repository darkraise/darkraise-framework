// Generators: stepping, delegation, closing on every way out, and what their functions and objects are.
function* count(from, to) {
  for (let i = from; i <= to; i++) yield i;
  return "end";
}
const res = (r) => `${String(r.value)}/${r.done}`;
const trap = (f) => { try { return String(f()); } catch (e) { return `${e.name}: ${e.message}`; } };

// Stepping and values passed in.
const c = count(1, 2);
console.log(res(c.next()), res(c.next()), res(c.next()), res(c.next()));
function* echo() {
  const log = [];
  log.push(yield "a");
  log.push(yield log.join());
  try { log.push(yield* echoInner()); } catch (e) { log.push(`caught ${e}`); }
  return log.join("|");
}
function* echoInner() {
  const got = yield "inner";
  if (got === "bad") throw "inner error";
  return `inner got ${got}`;
}
const e1 = echo();
console.log(res(e1.next("ignored")), res(e1.next(1)), res(e1.next(2)), res(e1.next(3)), res(e1.next()));
const e2 = echo();
e2.next(); e2.next(1); e2.next(2);
console.log(res(e2.next("bad")));

// Spread, destructuring, Array.from, Map, Object.fromEntries.
console.log([...count(1, 5)].join(), Math.max(...count(3, 7)), Array.from(count(1, 3), (x) => x * 2).join());
const [first, , third = "none", ...rest] = count(1, 6);
console.log(first, third, rest.join());
const [p, q = "default"] = count(1, 1);
console.log(p, q);
console.log(JSON.stringify(Object.fromEntries((function* () { yield ["x", 1]; yield ["y", 2]; })())));
console.log([...new Set(count(1, 3))].length, new Map((function* () { yield [1, 2]; })()).get(1));

// Closing: break, return, throw, a labelled continue, a pattern that stops early.
const log = [];
function* watched(name, n) {
  try {
    for (let i = 0; i < n; i++) yield i;
    log.push(`${name} ran out`);
  } finally {
    log.push(`${name} closed`);
  }
}
for (const x of watched("break", 3)) if (x === 1) break;
(function () { for (const x of watched("return", 3)) return x; })();
trap(() => { for (const x of watched("throw", 3)) throw new Error("t"); });
outer: for (const x of [1, 2]) for (const y of watched(`continue${x}`, 3)) continue outer;
const [one] = watched("pattern", 3);
for (const x of watched("whole", 1)) log.push(x);
console.log(log.join("; "));
log.length = 0;

// return() and throw() from outside.
const r1 = watched("early", 3);
console.log(res(r1.return(7)), res(r1.next()));
const r2 = watched("late", 3);
r2.next();
console.log(res(r2.return(8)), res(r2.next()), res(r2.return(9)));
const r3 = watched("thrown", 3);
r3.next();
console.log(trap(() => r3.throw(new Error("outside"))), res(r3.next()), trap(() => r3.throw(new TypeError("over"))));
console.log(log.join("; "));
function* stubborn() {
  try { yield 1; } finally { yield "still here"; console.log("leaving"); }
  yield "not reached";
}
const st = stubborn();
st.next();
console.log(res(st.return("r")), res(st.next()), res(st.next()));
function* overriding() { try { yield 1; } finally { return "mine"; } }
const ov = overriding();
ov.next();
console.log(res(ov.return("yours")));
function* swallowing() { while (true) try { yield 1; } catch (e) { yield `got ${e}`; } }
const sw = swallowing();
sw.next();
console.log(res(sw.throw("x")), res(sw.next()), res(sw.return("z")));
function* nestedFinally() {
  for (const a of watched("outer loop", 3)) {
    try { for (const b of watched("inner loop", 3)) yield [a, b]; } finally { log.push("between"); }
  }
}
log.length = 0;
for (const pair of nestedFinally()) { log.push(String(pair)); break; }
console.log(log.join("; "));

// yield*: results, return and throw passed on, custom iterators.
function* delegating() { const v = yield* count(1, 2); yield `value ${v}`; yield* [10, 20]; yield* "ab"; return yield* count(5, 5); }
console.log([...delegating()].join(), res((function* () { return yield* delegating(); })().next()));
log.length = 0;
function* outerG() { try { yield* watched("delegate", 5); } finally { log.push("outer closed"); } }
const og = outerG();
og.next();
console.log(res(og.return(3)), log.join("; "));
const custom = {
  [Symbol.iterator]() { return this; },
  n: 0,
  next(v) { log.push(`next ${v} ${arguments.length}`); return { get done() { log.push("done?"); return custom.n > 2; }, get value() { log.push("value?"); return custom.n++; } }; },
  return(v) { log.push(`return ${v}`); return { done: true, value: `closed ${v}` }; },
  throw(v) { log.push(`throw ${v}`); return { done: true, value: `thrown ${v}` }; },
};
log.length = 0;
const cg = (function* () { const v = yield* custom; yield `after ${v}`; })();
const raw = cg.next("first");
console.log(log.join("; "), Object.keys(raw).join());
log.length = 0;
cg.next("second");
console.log(log.join("; "));
log.length = 0;
console.log(res(cg.throw("t")), log.join("; "));
custom.n = 0;
const cg2 = (function* () { try { yield* custom; } finally { log.push("fin"); } })();
cg2.next();
log.length = 0;
console.log(res(cg2.return("r")), log.join("; "));
custom.n = 0;
log.length = 0;
for (const x of (function* () { yield* (function* () { yield* custom; })(); })()) log.push(`got ${x}`);
console.log(log.join("; "));
console.log(trap(() => { const g = (function* () { yield* [1, 2]; })(); g.next(); g.throw(new Error("x")); }));
console.log(trap(() => { const g = (function* () { yield* { [Symbol.iterator]: () => ({ next: () => ({ done: false }) }) }; })(); g.next(); return res(g.return(4)); }));
console.log(trap(() => [...(function* () { yield* 5; })()]));
console.log(trap(() => { const o = { a: {} }; return [...(function* () { yield* o.a; })()]; }));
console.log(trap(() => { const g = (function* () { yield* { [Symbol.iterator]: () => ({ next: () => 1 }) }; })(); g.next(); }));
console.log(trap(() => { const g = (function* () { yield* { [Symbol.iterator]: () => ({ next: () => ({ done: false }), return: 3 }) }; })(); g.next(); g.return(); }));

// Recursion and depth: a tree walk, and a chain longer than the native stack of nested loops takes.
const tree = { v: 1, kids: [{ v: 2, kids: [{ v: 3, kids: [] }] }, { v: 4, kids: [] }] };
function* walk(node) { yield node.v; for (const k of node.kids) yield* walk(k); }
function* walkLoops(node) { yield node.v; for (const k of node.kids) for (const v of walkLoops(k)) yield v; }
console.log([...walk(tree)].join(), [...walkLoops(tree)].join());
function* deep(n) { if (n > 0) yield* deep(n - 1); yield n; }
function* deepLoops(n) { if (n > 0) for (const x of deepLoops(n - 1)) yield x; yield n; }
let sum = 0;
for (const x of deep(150)) sum += x;
for (const x of deepLoops(150)) sum += x;
console.log(sum);
let closedCount = 0;
function* deepClosing(n) { try { if (n > 0) for (const x of deepClosing(n - 1)) yield x; else yield 0; } finally { closedCount++; } }
for (const x of deepClosing(150)) break;
console.log(closedCount);

// Errors of a generator that runs, ended, or is no generator.
const self = (function* () { yield trap(() => self.next()); yield trap(() => [...self]); yield trap(() => self.return()); })();
console.log([...self].join("; "));
console.log(trap(() => count.prototype.next.call({})), trap(() => count.prototype.return.call(1)), trap(() => new count()));
const failing = (function* () { yield 1; throw new RangeError("inside"); })();
console.log(res(failing.next()), trap(() => failing.next()), res(failing.next()));
console.log(trap(() => (function* (a = nothing) {})()));

// What they are.
console.log(typeof count, Object.prototype.toString.call(count), Object.prototype.toString.call(c), String(c), count.length, count.name);
console.log(count.hasOwnProperty("prototype"), Object.getOwnPropertyNames(count.prototype).length, "constructor" in count.prototype);
console.log(Object.getOwnPropertyNames(count).join(), JSON.stringify(Object.getOwnPropertyDescriptor(count, "prototype")));
const GeneratorFunction = Object.getPrototypeOf(count).constructor;
console.log(GeneratorFunction.name, Object.getPrototypeOf(GeneratorFunction) === Function, c instanceof count, c[Symbol.iterator]() === c);
const Gen = Object.getPrototypeOf(count.prototype);
console.log(Object.getOwnPropertyNames(Gen).join(), Object.getPrototypeOf(Gen) === Object.getPrototypeOf(Object.getPrototypeOf([][Symbol.iterator]())));
count.prototype.extra = function () { return "extra"; };
console.log(count().extra(), String(count).split("\n")[0]);
count.prototype = null;
console.log(Object.getPrototypeOf(count()) === Gen);

// Methods, this, arguments, defaults, super, private names, computed keys, captured variables.
class Base { *items() { yield "base"; } }
class List extends Base {
  #n = 2;
  *[Symbol.iterator]() { for (let i = 0; i < this.#n; i++) yield i; }
  *items(extra = "x") { yield* super.items(); yield extra; yield arguments.length; yield* this.#hidden(); }
  *#hidden() { yield "private"; }
  static *all() { yield this.name; }
}
console.log([...new List()].join(), [...new List().items()].join(), [...new List().items(1, 2)].join(), [...List.all()].join());
const obj = { *gen() { yield this === obj; }, *"quoted name"() { yield 1; }, *[`comp${1}`]() { yield 2; }, *get() { yield 3; }, get: 4, async: 5 };
console.log([...obj.gen()].join(), obj["quoted name"].name, obj.comp1.name, obj.get, obj.async);
const funcs = [];
for (const f of (function* () { for (let i = 0; i < 3; i++) yield () => i; })()) funcs.push(f());
console.log(funcs.join());
function* sloppyThis() { yield this === globalThis; }
console.log(sloppyThis().next().value);
function* order(a = log.push("param")) { log.push("body"); yield a; }
log.length = 0;
const ord = order();
log.push("called");
ord.next();
console.log(log.join());

// The operator in expressions.
function* expressions() {
  const a = [yield 1, yield 2];
  const o = { k: yield 3, [yield 4]: 5 };
  const t = `${yield 6}-${yield 7}`;
  const n = 1 + (yield 8) * (yield 9);
  const cond = (yield 10) ? yield 11 : yield 12;
  f((yield), yield 13);
  function f(...args) { log.push(args.join("&")); }
  switch (yield 14) { case yield 15: return [a, JSON.stringify(o), t, n, cond].join(" "); }
}
log.length = 0;
const ex = expressions();
let step = ex.next(), n = 0;
const seen = [];
while (!step.done) { seen.push(step.value); step = ex.next(step.value >= 14 ? "same" : ++n); }
console.log(seen.join(), step.value, log.join());
var yield_ = 1, o2 = { yield: 2 };
function sloppy() { var yield = 3; return yield + o2.yield; }
console.log(sloppy());
function* fibonacci() { let [a, b] = [0, 1]; for (;;) { yield a; [a, b] = [b, a + b]; } }
function* take(it, n) { for (const x of it) { if (n-- <= 0) return; yield x; } }
console.log([...take(fibonacci(), 15)].join());
// return() at a yield inside an expression: the finally blocks run without the operands it had.
const ran = [];
const returned = (g, n) => {
  for (let i = 0; i < n; i++) g.next(i);
  return `${show(g.return("r"))} ${show(g.next())}`;
};
console.log(returned((function* () {
  try { try { [1, [2, [yield 3, yield 4]], 5]; } finally { ran.push([6, [7, [8, 9]]].length); } } finally { ran.push(Math.max(1, 2, 3)); }
})(), 2), ran.join());
console.log(returned((function* () {
  for (const x of { [Symbol.iterator]: () => ({ next: () => ({ value: 1 }), return: (...a) => ({ closed: ran.push(a.length) }) }) })
    try { Math.max(x, 2, 3, yield* [4, 5]); } finally { ran.push([1, [2, [3, [4]]]].length); }
})(), 1), ran.join());
let turns = 0;
const unleaving = (function* () { for (;;) try { turns += [1, 2, 3, yield turns].length; } finally { continue; } })();
for (let i = 0; i < 100; i++) unleaving.next(), unleaving.return();
console.log(turns, unleaving.next().value);
