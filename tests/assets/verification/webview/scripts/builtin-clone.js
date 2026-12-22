// structuredClone: plain data copied, shared values kept shared, everything else refused as V8 refuses it.
"use strict";
const shared = { n: 1 };
const source = { a: [1, "two", null, undefined, -0, NaN, , true], o: { deep: { deeper: [shared] } }, s1: shared, s2: shared, map: new Map([[shared, [1]], ["k", shared]]), set: new Set([shared, 1]), num: new Number(4), str: new String("x"), bool: new Boolean(false), err: new RangeError("bad", { cause: shared }) };
const copy = structuredClone(source);
console.log(copy !== source, show(copy.a), copy.a.length, Object.is(copy.a[4], -0), 6 in copy.a, copy.o.deep.deeper[0] !== shared, copy.s1 === copy.s2, copy.s1 !== shared);
console.log(copy.map.get(copy.s1)[0], copy.map.get("k") === copy.s1, [...copy.set][0] === copy.s1, copy.set.has(1), typeof copy.num, copy.num + 1, copy.str + "", copy.bool.valueOf());
console.log(copy.err.constructor.name, copy.err.message, copy.err.cause === copy.s1, copy.err.name, typeof copy.err.stack, show(Object.getOwnPropertyNames(copy.err).sort()));
class Point { constructor() { this.x = 1; } get sum() { return 3; } }
const point = structuredClone(new Point());
console.log(point instanceof Point, Object.getPrototypeOf(Object.getPrototypeOf(point)) === null, point.constructor.name, show(point), "sum" in point);
const accessor = { get g() { return "read"; }, [Symbol("s")]: 1, hiddenNot: 2 };
Object.defineProperty(accessor, "hidden", { value: 3 });
console.log(show(structuredClone(accessor)), show(structuredClone([1, 2, 3].map((x) => x * 2))), structuredClone("text"), structuredClone(5), structuredClone(null), show(structuredClone(undefined)));
const arr = [1, 2];
arr.extra = "kept";
console.log(show(structuredClone(arr)), show(structuredClone(Object.assign(Object.create(null), { a: 1 }))), show(structuredClone(new Array(3))));
for (const value of [() => 1, Symbol("s"), { f() {} }, [Symbol()], new WeakMap(), Object(Symbol()), Math, [1].values()])
  console.log(attempt(() => structuredClone(value)));
try { structuredClone(function named() {}); } catch (e) { console.log(e.name, e.code, Object.prototype.toString.call(e), e.message.length > 0); }
console.log(attempt(() => structuredClone()), structuredClone.name);
let nested = {};
for (let i = 0; i < 200; i++) nested = { nested };
console.log(JSON.stringify(structuredClone(nested)).length);
const pattern = /a(b)?/gi;
pattern.lastIndex = 2;
const [date, same, invalid, regexp] = structuredClone([new Date(5), new Date(5), new Date(NaN), pattern]);
console.log(Object.prototype.toString.call(date), date.getTime(), date === same, invalid.getTime(), Object.prototype.toString.call(regexp), String(regexp), regexp.lastIndex, regexp.test("xAB"));
