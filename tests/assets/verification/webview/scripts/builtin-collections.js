// Map, Set and WeakMap: keys, order, iteration while changing, receivers and subclasses.
"use strict";
const key = {};
const map = new Map([[1, "one"], ["1", "string one"], [key, "object"], [NaN, "nan"], [-0, "zero"]]);
console.log(map.size, map.get(1), map.get("1"), map.get(key), map.get({}), map.get(NaN), map.get(0), map.has(-0), Object.is([...map.keys()][4], -0));
console.log(map.set(true, "t") === map, map.delete("1"), map.delete("1"), map.size, show([...map.keys()].map(String)), show([...map.values()]), show([...map.entries()].map(([k, v]) => `${String(k)}:${v}`)));
map.set(1, "uno");
console.log(show([...map].map(([k, v]) => `${String(k)}:${v}`)), map[Symbol.iterator] === map.entries, Map.prototype.entries.name, String(map), Object.prototype.toString.call(map.keys()), String(map.values()));
const seen = [];
map.forEach(function (value, k, m) { seen.push(`${String(k)}=${value}:${m === map}:${this.tag}`); }, { tag: "T" });
console.log(seen.join(" "), map.forEach.length, show(map.forEach(() => {})));

// Changes while iterating: deletions are skipped, additions are visited, a cleared table ends or restarts.
const live = new Map([["a", 1], ["b", 2], ["c", 3]]);
const order = [];
for (const [k] of live) {
  order.push(k);
  if (k === "a") { live.delete("b"); live.set("d", 4); }
  if (k === "c") { live.delete("a"); live.set("a", 5); }
}
console.log(order.join(""), show([...live.keys()]));
const growing = new Set([0]);
let visits = 0;
for (const v of growing) { if (v < 50) growing.add(v + 1); if (v % 3 === 0) growing.delete(v); visits++; }
console.log(visits, growing.size, [...growing].slice(0, 5).join());
const iterator = live.keys();
live.clear();
live.set("x", 1);
console.log(show(iterator.next()), show(iterator.next()), live.size);
const churn = new Map();
for (let i = 0; i < 1000; i++) { churn.set(i, i); if (i % 2) churn.delete(i - 1); }
const it = churn.values();
it.next();
for (let i = 0; i < 1000; i++) churn.delete(i * 2 + 1 < 990 ? i * 2 + 1 : -1);
console.log(churn.size, show(it.next()), [...churn.keys()].join());
const done = new Set([1]).values();
done.next(); done.next();
console.log(show(done.next()));

// Set.
const set = new Set("hello");
console.log(set.size, show([...set]), set.has("l"), set.add("l") === set, set.add(-0).has(0), show([...set.keys()]), set.keys === set.values, Set.prototype[Symbol.iterator] === Set.prototype.values, show([...set.entries()][0]));
set.forEach((a, b, s) => { if (a !== b || s !== set) console.log("bad"); });
console.log(set.delete("h"), set.delete("h"), set.size, String(set), show(new Set([[1], [1]]).size), new Set().size, new Set(null).size, new Set(undefined).size);

// Constructors and receivers.
console.log(attempt(() => Map()), attempt(() => new Map(1)), attempt(() => new Map([1])), attempt(() => new Map([[1, 2], 3])), attempt(() => new Set(5)), attempt(() => Set()));
console.log(attempt(() => Map.prototype.get.call(new Set(), 1)), attempt(() => Set.prototype.add.call(new Map(), 1)), attempt(() => Map.prototype.set.call({}, 1, 1)), attempt(() => Object.getOwnPropertyDescriptor(Map.prototype, "size").get.call([])));
console.log(Map.length, Set.length, Map.prototype.set.length, Set.prototype.add.length, Map[Symbol.species] === Map, Object.getOwnPropertyNames(Map.prototype).length, Object.getOwnPropertyNames(Set.prototype).length);
const added = [];
class LoggedMap extends Map { set(k, v) { added.push(k); return super.set(k, v * 2); } }
const logged = new LoggedMap([["a", 1], ["b", 2]]);
console.log(added.join(), logged.get("b"), logged instanceof Map, Object.prototype.toString.call(logged), logged.constructor.name);
class CountedSet extends Set { constructor(items) { super(items); this.made = true; } }
console.log(new CountedSet([1, 2, 2]).size, new CountedSet().made);
const closed = [];
const source = { [Symbol.iterator]() { let i = 0; return { next: () => ({ value: i++ < 3 ? [i, i] : 7, done: i > 4 }), return() { closed.push("closed"); return {}; } }; } };
console.log(attempt(() => new Map(source)), closed.join());
const grouped = Map.groupBy([1, 2, 3, 4, 5], (n) => (n % 2 ? "odd" : "even"));
console.log(show([...grouped.keys()]), show(grouped.get("odd")), Map.groupBy([], (x) => x).size, attempt(() => Map.groupBy([1], 5)));

// WeakMap.
const weak = new WeakMap([[key, 1]]);
const sym = Symbol("local");
console.log(weak.get(key), weak.has(key), weak.has({}), weak.set(sym, 2).get(sym), weak.delete(key), weak.has(key), weak.delete(key), weak.get(1), weak.has("x"), weak.delete(null));
console.log(attempt(() => weak.set(1, 1)), attempt(() => weak.set("s", 1)), attempt(() => weak.set(Symbol.for("registered"), 1)), attempt(() => weak.set(null, 1)), attempt(() => WeakMap()), attempt(() => new WeakMap([[1, 2]])));
console.log(String(weak), WeakMap.length, Object.getOwnPropertyNames(WeakMap.prototype).sort().join(), attempt(() => WeakMap.prototype.get.call(new Map(), key)), "size" in weak, typeof weak[Symbol.iterator]);

// The set methods.
const odd = new Set([1, 3, 5, 7]), small = new Set([3, 5, 9]);
for (const name of ["union", "intersection", "difference", "symmetricDifference", "isSubsetOf", "isSupersetOf", "isDisjointFrom"]) {
  const r = odd[name](small), s2 = small[name](odd), m = odd[name](new Map([[5, 1], [11, 2]]));
  console.log(name, odd[name].length, show(r instanceof Set ? [...r] : r), show(s2 instanceof Set ? [...s2] : s2), show(m instanceof Set ? [...m] : m));
}
const setLike = { size: 2, has: (v) => v === 1 || v === 20, keys: () => [20, 1][Symbol.iterator]() };
console.log(show([...odd.union(setLike)]), show([...odd.intersection(setLike)]), odd.isSupersetOf(setLike), new Set([1]).isSubsetOf(setLike), show([...new Set([-0]).union(new Set([0]))]));
console.log(attempt(() => odd.union([1])), attempt(() => odd.union({ size: NaN, has() {}, keys() {} })), attempt(() => odd.union({ size: -1, has() {}, keys() {} })), attempt(() => odd.union({ size: 1, has: 1, keys() {} })), attempt(() => odd.union(1)));
