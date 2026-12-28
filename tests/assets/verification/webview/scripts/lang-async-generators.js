// Async generators and for await: the order of promise jobs, queued requests, closing, and sync iterables.
const out = (...args) => console.log(args.join(" "));
const res = (r) => `${String(r.value)}/${r.done}`;
const wait = async (n) => { for (let i = 0; i < n; i++) await null; };
const fails = async (f) => { try { return String(await f()); } catch (e) { return e instanceof Error ? `${e.name}: ${e.message}` : `thrown ${e}`; } };

async function* numbers(n) { for (let i = 1; i <= n; i++) yield i; return "end"; }

// Ticks: each source of values against a counter of jobs.
async function ticks(name, f) {
  let tick = 0, going = true;
  const marks = [];
  const counter = (async () => { while (going && tick < 60) { await null; tick++; } })();
  await f((x) => marks.push(`${x}@${tick}`));
  going = false;
  await counter;
  out(name, marks.join(" "));
}

async function main() {
  const g = numbers(2);
  out(res(await g.next()), res(await g.next()), res(await g.next()), res(await g.next()));
  await ticks("async generator", async (mark) => { for await (const x of numbers(3)) mark(x); mark("end"); });
  await ticks("array", async (mark) => { for await (const x of [1, 2, 3]) mark(x); mark("end"); });
  await ticks("array of promises", async (mark) => { for await (const x of [Promise.resolve(1), 2, Promise.resolve(3)]) mark(x); mark("end"); });
  await ticks("sync generator", async (mark) => { for await (const x of (function* () { yield 1; yield 2; })()) mark(x); mark("end"); });
  await ticks("yield promise", async (mark) => { for await (const x of (async function* () { yield Promise.resolve(1); mark("between"); yield 2; })()) mark(x); mark("end"); });
  await ticks("yield*", async (mark) => { for await (const x of (async function* () { mark(yield* numbers(2)); yield* [7, 8]; })()) mark(x); mark("end"); });
  await ticks("return promise", async (mark) => { const it = (async function* () { return Promise.resolve(5); })(); mark(res(await it.next())); mark(res(await it.next())); });
  await ticks("await inside", async (mark) => { for await (const x of (async function* () { await wait(2); yield 1; await null; yield 2; })()) mark(x); mark("end"); });
  await ticks("return()", async (mark) => { const it = numbers(3); await it.next(); mark("n"); mark(res(await it.return(Promise.resolve(9)))); mark(res(await it.return(1))); mark(res(await it.next())); });
  await ticks("break", async (mark) => { for await (const x of (async function* () { try { yield 1; } finally { await null; mark("cleanup"); } })()) { mark(x); break; } mark("end"); });
  await ticks("break sync", async (mark) => { for await (const x of [1, 2]) { mark(x); break; } mark("end"); });

  // Requests made at once are answered in order.
  const order = [];
  const q = (async function* () { order.push("start"); const a = yield 1; order.push(`a=${a}`); const b = yield 2; order.push(`b=${b}`); return 3; })();
  const all = [q.next("x"), q.next("y"), q.next("z"), q.next(), q.return("late"), q.next()];
  order.push("asked");
  all.forEach((p, i) => p.then((r) => order.push(`${i}:${res(r)}`)));
  await Promise.all(all);
  out(order.join(" "));
  const q2 = numbers(5);
  const mixed = [q2.next(), q2.throw("boom"), q2.next(), q2.return(4), q2.throw("again")];
  out((await Promise.allSettled(mixed)).map((r) => (r.status === "fulfilled" ? res(r.value) : `rejected ${r.reason}`)).join(" "));
  const never = numbers(5);
  out(await fails(() => never.throw("before start")), res(await never.next()));
  const early = numbers(5);
  out(res(await early.return("early")), res(await early.next()));
  out(await fails(() => numbers(1).return(Promise.reject("bad return"))));

  // return() and throw() at a yield.
  const log = [];
  async function* watched(name, n) {
    try { for (let i = 0; i < n; i++) { try { yield i; } catch (e) { log.push(`${name} caught ${e}`); yield "recovered"; } } } finally { log.push(`${name} closed`); }
  }
  const w = watched("w", 3);
  await w.next();
  out(res(await w.throw("oops")), res(await w.next()), res(await w.return("bye")), res(await w.next()), log.join("; "));
  const rejecting = watched("rejecting", 3);
  await rejecting.next();
  log.length = 0;
  out(res(await rejecting.return(Promise.reject("why"))), log.join("; "));
  log.length = 0;
  for await (const x of watched("break", 3)) break;
  await fails(async () => { for await (const x of watched("throw", 3)) throw 1; });
  await (async () => { for await (const x of watched("return", 3)) return x; })();
  outer: for (const i of [1, 2]) for await (const x of watched(`continue${i}`, 3)) continue outer;
  for await (const x of watched("whole", 1));
  out(log.join("; "));

  // Delegation.
  log.length = 0;
  async function* outerG(inner) { try { const r = yield* inner; log.push(`result ${r}`); yield "after"; } finally { log.push("outer closed"); } }
  const d = outerG(watched("inner", 3));
  out(res(await d.next()), res(await d.throw("t")), res(await d.return("r")), res(await d.next()), log.join("; "));
  log.length = 0;
  const custom = {
    [Symbol.asyncIterator]() { return this; },
    next(v) { log.push(`next ${v} ${arguments.length}`); return { value: Promise.resolve("p"), done: false }; },
    return(v) { log.push(`return ${v}`); return Promise.resolve({ value: "closed", done: true }); },
    throw(v) { log.push(`throw ${v}`); return { value: "thrown", done: true }; },
  };
  const dc = outerG(custom);
  const raw = await dc.next("a");
  out(typeof raw.value, raw.done, res(await dc.throw("b")), log.join("; "));
  log.length = 0;
  const dr = outerG(custom);
  await dr.next();
  out(res(await dr.return("c")), log.join("; "));
  log.length = 0;
  const noThrow = { [Symbol.asyncIterator]: () => ({ next: async () => ({ value: 1, done: false }), return() { log.push("closed"); return {}; } }) };
  const dn = outerG(noThrow);
  await dn.next();
  out(await fails(() => dn.throw("x")), log.join("; "));
  const noReturn = { [Symbol.asyncIterator]: () => ({ next: async () => ({ value: 1, done: false }) }) };
  const dm = outerG(noReturn);
  await dm.next();
  out(res(await dm.return(Promise.resolve("awaited"))));
  const ds = outerG([1, 2]);
  await ds.next();
  out(await fails(() => ds.throw("sync")), res(await outerG((function* () { return "sync result"; })()).next()));

  // Sync iterables: rejected values close the iterator.
  log.length = 0;
  const syncSource = (values) => ({
    [Symbol.iterator]() { let i = 0; return { next: () => ({ value: values[i], done: i++ >= values.length }), return() { log.push("sync closed"); return {}; } }; },
  });
  const got = [];
  out(await fails(async () => { for await (const x of syncSource([1, Promise.reject("no"), 3])) got.push(x); }), got.join(), log.join());
  log.length = 0;
  for await (const x of syncSource([1, 2])) break;
  for await (const x of syncSource([1, 2]));
  out(log.join());

  // Errors.
  out(await fails(async () => { for await (const x of 1); }));
  out(await fails(async () => { const o = { a: {} }; for await (const x of o.a); }));
  out(await fails(async () => { for await (const x of { [Symbol.asyncIterator]: 1 }); }));
  out(await fails(async () => { for await (const x of { [Symbol.asyncIterator]: () => 1 }); }));
  out(await fails(async () => { for await (const x of { [Symbol.asyncIterator]: () => ({ next: () => 1 }) }); }));
  out(await fails(async () => { for await (const x of { [Symbol.asyncIterator]: () => ({ next: () => ({}), return: () => 1 }) }) break; }));
  out(await fails(async () => { for await (const x of { [Symbol.asyncIterator]: () => ({ next: () => ({}), return: () => 1 }) }) throw "mine"; }));
  out(await fails(async () => { for await (const x of { [Symbol.asyncIterator]: () => ({ next: () => ({}), return: () => { throw 1; } }) }) throw "mine"; }));
  out(await fails(async () => { for await (const x of { [Symbol.iterator]: () => ({ next: () => 1 }) }); }));
  out(await fails(async () => { for await (const x of (async function* () { yield 1; throw new RangeError("inside"); })()); }));
  out(await fails(() => numbers.prototype.next.call({})));
  out(await fails(() => (async function* () { yield Promise.reject("rejected yield"); })().next()));
  out(await fails(() => (async function* () { try { yield Promise.reject("r"); } catch (e) { yield `caught ${e}`; } })().next().then(res)));
  out(await fails(() => (async function* () { try { return Promise.reject("r"); } catch (e) { yield `caught ${e}`; } })().next().then(res)));

  // Depth: nested loops over async generators.
  async function* deep(n) { if (n > 0) for await (const x of deep(n - 1)) yield x; yield n; }
  async function* deepDelegate(n) { if (n > 0) yield* deepDelegate(n - 1); yield n; }
  let sum = 0;
  for await (const x of deep(40)) sum += x;
  for await (const x of deepDelegate(90)) sum += x;
  out(sum);

  // What they are.
  const o = { async *m() { yield this === o; }, async *[Symbol.asyncIterator]() { yield* [1, 2]; } };
  class K { static async *s() { yield this.name; } async *#p() { yield "private"; } async *q() { yield* this.#p(); } }
  const list = [];
  for await (const x of o.m()) list.push(x);
  for await (const x of o) list.push(x);
  for await (const x of K.s()) list.push(x);
  for await (const [k, v = "d"] of new Map([[1, 2], [3]])) list.push(k, v);
  for await (list[list.length] of new K().q());
  out(list.join());
  const F = Object.getPrototypeOf(numbers), P = Object.getPrototypeOf(numbers.prototype);
  out(F.constructor.name, F[Symbol.toStringTag], Object.prototype.toString.call(numbers(1)), Object.getOwnPropertyNames(P).join(), Object.getOwnPropertyNames(numbers).join());
  out(Object.getOwnPropertySymbols(Object.getPrototypeOf(P)).map(String)[0], numbers.hasOwnProperty("prototype"), "constructor" in numbers.prototype);
}
// yield* and for await over sync iterables: what a generator is sent and returns, and which failures close an iterator.
async function delegation() {
  function* inner() { out("sent", yield 1, yield 2); return "end"; }
  const g = (async function* () { return yield* inner(); })();
  out(show([await g.next("x"), await g.next("y"), await g.next("z"), await g.next()]));
  const fails = { value: () => ({ get value() { throw new RangeError(); } }), done: () => ({ get done() { throw new RangeError(); } }), thrown() { throw new RangeError(); }, number: () => 5 };
  for (const name in fails)
    for (const method of ["next", "return", "throw"]) {
      const log = [];
      let step = () => ({ value: 1 });
      const source = { next: () => step(), return: () => (log.push("return"), step()), throw: () => (log.push("throw"), step()) };
      const g = (async function* () { yield* { [Symbol.iterator]: () => source }; })();
      await g.next();
      step = fails[name];
      out(name, method, await g[method]("v").then(show, (e) => e.name), log.join());
    }
}
main().then(delegation).then(() => out("done"), (e) => out("failed", e));
