// The array methods that call a function: what they pass, what they skip, changes under way, sort, and subclasses.
const seen = [];
[10, , 30].forEach(function (v, i, all) { seen.push([v, i, all.length, this.tag]); }, { tag: "t" });
console.log(show(seen), show([1].forEach((x) => x)));
const list = [5, 6, , 8];
console.log(show(list.map((v, i) => v * i)), show(list.filter((v) => v > 5)), list.some((v) => v === undefined), list.every((v) => v), show([].some(() => true)), [].every(() => false));
console.log(show(list.find((v) => v === undefined)), list.findIndex((v) => v === undefined), list.findLast((v) => v < 8), list.findLastIndex((v) => v > 5), show(list.find(() => false)), list.findIndex(() => 0));
console.log(list.reduce((t, v, i, all) => t + v * i + all.length), list.reduce((t, v) => t + v, ""), list.reduceRight((t, v) => `${t}${v}`), list.reduceRight((t, v) => t - v, 100), attempt(() => [].reduce((x) => x)), [, 4].reduce(() => 0), show([].reduce(() => 0, undefined)));
for (const m of ["forEach", "map", "filter", "some", "every", "find", "findIndex", "findLast", "findLastIndex", "reduce", "reduceRight", "flatMap", "sort", "toSorted"])
  console.log(m, [][m].length, attempt(() => [1, 2][m](null)), attempt(() => [1, 2][m]({})), attempt(() => [2, 1][m](() => { throw new RangeError("callback"); })));

// Changes under way.
const grow = [1, 2, 3];
console.log(show(grow.map((v) => { if (grow.length < 6) grow.push(v * 10); return v; })), show(grow));
const shrink = [1, 2, 3, 4];
console.log(show(shrink.map((v) => { shrink.pop(); return v; })), show(shrink));
const cut = [1, 2, 3, 4]; let visits = "";
cut.forEach((v, i) => { visits += v; if (i === 0) cut.shift(); });
console.log(visits, show([1, 2, 3].filter((v, i, all) => { all[i + 1] = 0; return v; })));

// sort.
console.log(show([3, 20, 100, 1].sort()), show([3, 20, 100, 1].sort((x, y) => x - y)), show(["b", , "a", undefined, "C", "\u00e9", "e"].sort()), show([true, null, "n", 5, [4]].sort()));
const people = [["ann", 3], ["bob", 1], ["cat", 3], ["dan", 2], ["eve", 1]];
console.log(show(people.sort((x, y) => x[1] - y[1]).map((p) => p[0])), show(people.toSorted((x, y) => (x[0] < y[0] ? 1 : -1)).map((p) => p[0])));
const asked = [];
console.log(show([4, 2, 5, 1, 3].sort((x, y) => { asked.push(`${x}${y}`); return x - y; })), asked.join());
console.log(show([5, 1, 4, 2, 3].sort((x, y) => x > y)), show([1, 2, 3, 4, 5].sort((x, y) => x < y)), show([1, 2, 3, 4].sort(() => -1)), show([1, 2, 3].sort(() => NaN)), show([2, 1, 3].sort((x, y) => `${x - y}`)));
const big = Array.from({ length: 1000 }, (_, i) => [(i * 7919) % 101, i]);
big.sort((x, y) => x[0] - y[0]);
console.log(big.every((v, i) => i === 0 || big[i - 1][0] < v[0] || (big[i - 1][0] === v[0] && big[i - 1][1] < v[1])), big[0].join(), big[999].join());
const kept = [3, 1, 2];
console.log(attempt(() => kept.sort(() => { throw new Error("stop"); })), show(kept), show(Array.prototype.sort.call({ length: 3, 0: "b", 2: "a" })), attempt(() => [1].sort("x")));
console.log(show(Array.from({ length: 200 }, (_, i) => `k${(i * 37) % 200}`).sort().slice(95, 105)));

// Subclasses and Symbol.species.
class Stack extends Array { peek() { return this[this.length - 1]; } }
const stack = Stack.from([1, 2, 3]);
console.log(stack instanceof Stack, stack.length, stack.peek(), stack.push(4), stack.peek(), Array.isArray(stack), Stack.of(1, 2) instanceof Stack);
for (const m of ["map", "filter", "slice", "splice", "concat", "flat", "flatMap"]) {
  const r = stack[m](m === "slice" || m === "splice" ? 0 : (x) => x);
  console.log(m, r instanceof Stack, r.length, r.peek && typeof r.peek());
}
console.log(new Stack(1, 2).toReversed() instanceof Stack, new Stack(1, 2).toSorted() instanceof Stack);
class Plain extends Array { static get [Symbol.species]() { return Array; } }
console.log(new Plain(1, 2).map((x) => x) instanceof Plain, new Plain(1, 2) instanceof Plain, Array[Symbol.species] === Array);
const strange = [1, 2]; strange.constructor = { [Symbol.species]: function (n) { this.made = n; } };
console.log(show(strange.map((x) => x * 2)), show(strange.filter(() => true)), attempt(() => { strange.constructor = 5; return strange.map((x) => x); }), attempt(() => { strange.constructor = undefined; return strange.map((x) => x); }));
console.log(show(Array.from.call(function (n) { this.arg = n; }, { length: 2, 0: "a", 1: "b" })), show(Array.of.call(Object, 1)), show(Array.from.call(null, [1])));

// Iterators close when a mapping throws.
let log = "";
const source = { [Symbol.iterator]() { let i = 0; return { next: () => ({ value: i++, done: i > 5 }), return() { log += "closed"; return {}; } }; } };
console.log(show(Array.from(source, (v, i) => v + i)), log === "", attempt(() => Array.from(source, (v) => { if (v === 2) throw new RangeError("map"); })), log);

// Built-ins as callbacks, and nesting.
console.log(["a", "b"].map(Object).length, [[3, 1], [2, 0]].map((r) => r.sort().join("<")).join(), [[1, 2], [3]].map(Array.isArray).join(), [1, 2, 3].map(Array.of).map((r) => r.length).join());
const tree = { v: 1, kids: [{ v: 2, kids: [{ v: 3, kids: [] }] }, { v: 4, kids: [] }] };
const total = (t) => t.v + t.kids.map(total).reduce((x, y) => x + y, 0);
console.log(total(tree), [1, 2, 3].map((x) => [1, 2].filter((y) => y < x).length).join());
