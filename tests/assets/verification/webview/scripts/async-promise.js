// Promise, its job order, and async functions: what each step prints and in which tick.
const note = (x) => console.log(String(x));

// Order of reactions, awaits and resolutions with promises (each adoption takes two extra ticks).
Promise.resolve().then(() => note("a1")).then(() => note("a2")).then(() => note("a3")).then(() => note("a4"));
(async () => {
  note("b0");
  await undefined;
  note("b1");
  await null;
  note("b2");
})();
new Promise((resolve) => resolve(Promise.resolve("c"))).then(note);
(async () => Promise.resolve("d"))().then(note);
(async () => "e")().then(note);
Promise.resolve({ then(r) { note("thenable called"); r("f"); } }).then(note);
note("sync end");

// The constructor and its resolving functions.
console.log(attempt(() => Promise()));
console.log(attempt(() => new Promise()));
console.log(attempt(() => new Promise(5)));
console.log(typeof Promise, Promise.length, Promise.name, Promise.prototype.then.length);
console.log(Object.prototype.toString.call(Promise.resolve()), String(Promise.prototype[Symbol.toStringTag]));
console.log(Object.getOwnPropertyNames(Promise).sort().join());
console.log(Object.getOwnPropertyNames(Promise.prototype).sort().join());
let captured;
new Promise((res, rej) => { captured = [res, rej]; });
console.log(captured.map((f) => `${typeof f}:${f.length}:"${f.name}"`).join(" "));
const p0 = Promise.resolve(1);
console.log(Promise.resolve(p0) === p0, Promise.reject(1) instanceof Promise);
Promise.reject(1).catch(() => {});

new Promise((res, rej) => { res("first"); rej(new Error("ignored")); res("second"); }).then((v) => note(`once ${v}`));
new Promise(() => { throw new TypeError("in executor"); }).catch((e) => note(`executor ${e.name}`));
new Promise((res) => { res(); throw new Error("after"); }).then(() => note("resolve wins"));

const self = new Promise((res) => setTimeoutLike(() => res(self)));
function setTimeoutLike(f) { Promise.resolve().then(f); }
self.catch((e) => note(`cycle ${e.name}: ${e.message}`));

const badThen = { get then() { throw new RangeError("getter"); } };
Promise.resolve(badThen).catch((e) => note(`then getter ${e.name}`));
Promise.resolve({ then: 5 }).then((v) => note(`then not callable ${typeof v.then}`));

// then, catch and finally.
Promise.resolve(2).then(null, null).then((v) => note(`passed through ${v}`));
Promise.reject(new Error("x")).then((v) => note("never")).catch((e) => note(`caught ${e.message}`));
Promise.resolve(3).finally(() => note("finally ran")).then((v) => note(`finally kept ${v}`));
Promise.reject(4).finally(() => 99).catch((v) => note(`finally kept reason ${v}`));
Promise.resolve(5).finally(() => { throw 6; }).catch((v) => note(`finally threw ${v}`));
Promise.resolve(7).finally(() => Promise.reject(8)).catch((v) => note(`finally rejected ${v}`));
Promise.resolve(9).finally(5).then((v) => note(`finally not callable ${v}`));
Promise.resolve(10).then((v) => { throw v + 1; }).catch((v) => note(`then threw ${v}`));
console.log(attempt(() => Promise.prototype.then.call({}, () => {})));

// Combinators.
Promise.all([1, Promise.resolve(2), { then(r) { r(3); } }]).then((v) => note(`all ${show(v)}`));
Promise.all([]).then((v) => note(`all empty ${show(v)}`));
Promise.all([Promise.reject(new Error("one")), Promise.reject(new Error("two"))]).catch((e) => note(`all first ${e.message}`));
Promise.all(5).catch((e) => note(`all not iterable ${e.name}`));
Promise.allSettled([1, Promise.reject(2)]).then((v) => note(`allSettled ${show(v)}`));
Promise.any([Promise.reject(1), Promise.resolve(2)]).then((v) => note(`any ${v}`));
Promise.any([Promise.reject(1), Promise.reject(2)]).catch((e) => note(`any ${e.name} ${show(e.errors)} ${e.message}`));
Promise.any([]).catch((e) => note(`any empty ${e.name} ${e.errors.length}`));
Promise.race([new Promise(() => {}), Promise.resolve("fast"), Promise.reject("late")]).then((v) => note(`race ${v}`));
Promise.all(new Set(["s1", "s2"])).then((v) => note(`all set ${v}`));
const w = Promise.withResolvers();
w.promise.then((v) => note(`withResolvers ${v}`));
w.resolve("r");
w.resolve("again");
const agg = new AggregateError([1, 2], "msg", { cause: "c" });
console.log(agg.name, agg.message, agg.cause, show(agg.errors), agg instanceof Error, AggregateError.length);
console.log(Object.getOwnPropertyNames(agg).filter((k) => k !== "stack").join());

// A subclass: then makes its kind, and its executor sees the capability.
class Tracked extends Promise {
  constructor(executor) {
    super(executor);
    this.tag = "tracked";
  }
}
const t1 = Tracked.resolve(1);
const t2 = t1.then((v) => v + 1);
console.log(t1 instanceof Tracked, t2 instanceof Tracked, t2.tag, Tracked.all([]) instanceof Tracked);
t2.then((v) => note(`tracked ${v}`));
class Plain extends Promise {
  static get [Symbol.species]() { return Promise; }
}
console.log(Plain.resolve(1).then(() => {}) instanceof Plain);

// Async functions.
async function add(a, b = 10) { return a + b; }
console.log(typeof add, add.length, add.name, Object.prototype.toString.call(add(1)), "prototype" in add);
console.log(attempt(() => new add()));
add(1).then((v) => note(`add ${v}`));
async function thrower() { throw new SyntaxError("inside"); }
thrower().catch((e) => note(`thrower ${e.name}`));
async function badDefault(x = missing) { return x; }
badDefault().catch((e) => note(`default ${e.name}`));
async function guarded() {
  try {
    await Promise.reject(new Error("awaited"));
  } catch (e) {
    note(`guarded catch ${e.message}`);
    return "after catch";
  } finally {
    note("guarded finally");
  }
}
guarded().then(note);
async function finallyOverrides() {
  try {
    return await Promise.resolve("try");
  } finally {
    await null;
    note("finally awaited");
  }
}
finallyOverrides().then((v) => note(`finally result ${v}`));
async function loop() {
  let total = 0;
  for (const x of [1, 2, 3]) total += await x;
  for (let i = 0; i < 3; i++) total += await Promise.resolve(i);
  let j = 0;
  while (j < 2) { await j; j++; }
  return total + j;
}
loop().then((v) => note(`loop ${v}`));
async function nested(n) { return n === 0 ? 0 : 1 + (await nested(n - 1)); }
nested(50).then((v) => note(`nested ${v}`));
const obj = {
  value: 42,
  async method() { await null; return this.value; },
  arrow() { return (async () => { await null; return this.value; })(); },
};
obj.method().then((v) => note(`method ${v}`));
obj.arrow().then((v) => note(`arrow this ${v}`));
class Counter {
  constructor() { this.n = 0; }
  async inc() { await null; return ++this.n; }
  static async make() { const c = new Counter(); await c.inc(); return c; }
}
Counter.make().then((c) => c.inc()).then((v) => note(`class ${v}`));
async function argumentsSeen() { await null; return arguments.length; }
argumentsSeen(1, 2, 3).then((v) => note(`arguments ${v}`));
const results = [1, 2, 3].map(async (x) => { await null; return x * 2; });
Promise.all(results).then((v) => note(`map ${v}`));
async function awaitsThenable() { return await { then(r) { r("thenable value"); } }; }
awaitsThenable().then(note);
async function awaitsRejectingThenable() { await { then(_, j) { j(new URIError("thenable")); } }; }
awaitsRejectingThenable().catch((e) => note(`rejecting thenable ${e.name}`));
async function destructured({ a, b: [c] }) { await null; return a + c; }
destructured({ a: 1, b: [2] }).then((v) => note(`destructured ${v}`));

// A rejection handled in a later tick of the same checkpoint is not reported; one never handled is.
const late = Promise.reject(new EvalError("late"));
Promise.resolve().then(() => late.catch(() => note("late handled")));
(async () => { await null; throw new RangeError("unhandled"); })();

