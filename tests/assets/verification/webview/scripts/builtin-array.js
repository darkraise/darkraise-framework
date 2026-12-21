// Array: making arrays, changing them in place, copies, searches, holes and text.
console.log(show(Array(3)), show(new Array(2, 3)), show(new Array("3")), show(Array.of(7)), show(Array.of()), attempt(() => new Array(-1)), attempt(() => Array(1.5)));
console.log(show(Array.from("a\u{1F600}b")), show(Array.from({ length: 3 }, (_, i) => i * i)), show(Array.from([1, , 3])), show(Array.from({ length: "2", 0: "x" })), show(Array.from(5)));
console.log(show(Array.from([1, 2], function (v) { return v * this.by; }, { by: 3 })), attempt(() => Array.from(null)), attempt(() => Array.from([1], 5)), attempt(() => Array.from({ length: Infinity })));
console.log(Array.isArray([]), Array.isArray({ length: 0 }), Array.isArray(Array.prototype), Array.isArray(), Array.from.length, Array.name, Array.length);

// Ends.
const a = [1, 2, 3];
console.log(a.push(4, 5), a.push(), a.pop(), a.shift(), a.unshift("x", "y"), a.unshift(), show(a), show([].pop()), show([].shift()));
const queue = [];
for (let i = 0; i < 50; i++) { queue.push(i, -i); if (i % 3) queue.shift(); }
console.log(queue.length, queue[0], queue[queue.length - 1]);

// splice, fill, copyWithin, reverse.
const s = [0, 1, 2, 3, 4, 5];
console.log(show(s.splice(1, 2)), show(s), show(s.splice(-2, 1, "a", "b", "c")), show(s), show(s.splice(2)), show(s), show(s.splice()), show(s.splice(0, 0, 9)), show(s));
console.log(show(s.splice(undefined)), show(s), show([1, 2, 3].splice(0, undefined)), show([1, 2, 3].splice(1, "1")), show([1, 2, 3].splice(-Infinity, Infinity)));
console.log(show(Array(4).fill(0)), show([1, 2, 3, 4].fill("f", 1, -1)), show([1, 2, 3].fill(0, 5)), show([1, 2, 3, 4, 5].copyWithin(0, 3)), show([1, 2, 3, 4, 5].copyWithin(1, 0, 3)), show([1, , 3, 4].copyWithin(2, 0)));
console.log(show([1, 2, 3].reverse()), show([1, , 3, 4].reverse()), show([].reverse()), show([, 1].reverse()));

// Copies.
const c = [1, [2], , 4];
console.log(show(c.slice()), show(c.slice(1, 3)), show(c.slice(-1)), show(c.slice(2, 1)), c.slice()[1] === c[1], show(c.slice(NaN, null)));
console.log(show([1].concat(2, [3, [4]], [, 5], "six", { length: 1, 0: "seven" })), show([, 1].concat()), show([].concat([], [])));
console.log(show([1, [2, [3, [4, , 5]]]].flat()), show([1, [2, [3, [4, , 5]]]].flat(Infinity)), show([[1], [2]].flat(0)), show([[1], 2].flat("1")), show([1, 2].flatMap((x, i) => [x, [i]])));
const orig = [3, 1, , 2];
console.log(show(orig.toSorted()), show(orig.toReversed()), show(orig.toSpliced(1, 1, "a", "b")), show(orig.with(-1, 9)), attempt(() => orig.with(4, 0)), attempt(() => orig.with(-5, 0)), show(orig));

// Searches.
const n = [1, NaN, -0, "1", , undefined, 1];
console.log(n.indexOf(1), n.indexOf("1"), n.indexOf(NaN), n.indexOf(undefined), n.indexOf(0), n.indexOf(1, 1), n.indexOf(1, -1), n.indexOf(1, 99));
console.log(n.includes(NaN), n.includes(undefined), n.includes(0), n.includes("2"), n.includes(1, -1), [, 1].includes(undefined), n.lastIndexOf(1), n.lastIndexOf(1, -2), n.lastIndexOf(1, undefined), n.lastIndexOf(1, -99));
console.log(n.at(0), n.at(-1), n.at(-7), n.at(-8), n.at(7), n.at("3"), show(n.at(2)), n.at());

// Iterators.
console.log(show([...["a", "b"].keys()]), show([...["a", , "c"].entries()]), show([...[, 1].values()]), show([...Array.prototype.keys.call({ length: 2 })]), `${[].entries()}`);
const it = ["x"].entries();
console.log(show(it.next()), show(it.next()), show(it.next()), it[Symbol.iterator]() === it, Array.prototype[Symbol.iterator] === Array.prototype.values);
for (const [i, v] of ["p", "q"].entries()) console.log(i, v);

// Text.
console.log([1, [2, [3]], null, undefined, "", true].join(), [1, 2].join(""), [1, 2].join(" and "), [1, 2].join(null), [].join("x"), [null].join() === "", `${[1, [2, 3]]}`, [1, 2] + "!");
const loop = [1]; loop.push(loop, [loop, 2]);
console.log(loop.join("-"), `${loop}`, [{}, { toString: () => "obj" }].join("|"), attempt(() => [Symbol("s")].join()));
console.log(Array.prototype.join.call({ length: 3, 0: "a", 2: "c" }, "/"), Array.prototype.toString.call({ join: () => "joined" }), Array.prototype.toString.call({}), attempt(() => Array(2 ** 27).join("abcdefgh")));
console.log([{ toLocaleString: () => "local" }, undefined, [null, { toString: () => "text" }]].toLocaleString(), [].toLocaleString() === "");

// Length and attributes.
const l = [1, 2, 3, 4];
l.length = 2; console.log(show(l), attempt(() => { l.length = -1; }), attempt(() => { l.length = "1"; return l; }), attempt(() => { l.length = 3; return l; }));
Object.defineProperty(l, 1, { value: "fixed" });
l.length = 0; console.log(l.length, show(l), attempt(() => { "use strict"; l.length = 0; }), attempt(() => { "use strict"; l.pop(); }));
const far = [1]; far[5000] = 2; far[70] = 3;
console.log(far.length, far.indexOf(2), show(far.slice(4998)), show(far.filter(() => true)), show(Object.keys(far)), far.push(4), far.pop(), far.length);
far.length = 71; console.log(show(Object.keys(far)), show(far.splice(1, 69)), show(far), show(far.sort()));
const odd = [1, 2]; odd.name = "n"; odd["01"] = "not an index"; odd[-1] = "neither";
console.log(odd.length, show(odd), show(Object.keys(odd)));

// Frozen and sealed arrays.
const frozen = Object.freeze([3, 1, 2]), sealed = Object.seal([3, 1, 2]);
for (const f of [(x) => x.push(1), (x) => x.pop(), (x) => x.shift(), (x) => x.unshift(0), (x) => x.sort(), (x) => x.reverse(), (x) => x.splice(0, 1), (x) => x.fill(0), (x) => { "use strict"; x[0] = 5; return x[0]; }, (x) => { "use strict"; x[9] = 5; }, (x) => { "use strict"; delete x[0]; }])
  console.log(f, attempt(() => f(frozen)), attempt(() => f(sealed)), show(frozen), show(sealed));
console.log(show(frozen.map((x) => x + 1)), show(frozen.concat(4)), Object.isFrozen(frozen), Object.isFrozen(frozen.slice()), Object.isSealed(sealed), Object.isFrozen(sealed), show(Object.getOwnPropertyDescriptor(frozen, 0)));
console.log(attempt(() => Object.defineProperty(frozen, 0, { value: 3 })), attempt(() => Object.defineProperty(frozen, 0, { value: 4 })), attempt(() => Object.defineProperty(sealed, 0, { writable: false })), attempt(() => { "use strict"; sealed[0] = 1; }));

// Any object with a length.
const like = { length: 2, 0: "a", 1: "b" };
const P = Array.prototype;
console.log(P.push.call(like, "c"), show(like), P.shift.call(like), show(like), show(P.splice.call(like, 0, 1, "x", "y")), show(like), show(P.map.call("abc", (x) => x + x)), show(P.reverse.call(like)));
console.log(show(P.concat.call(1, 2).length), attempt(() => P.push.call("ab", 1)), attempt(() => P.map.call(null, (x) => x)), attempt(() => P.push.call({ length: 2 ** 53 - 1 }, 1)), show(P.unshift.call({ length: 0 })), show(P.pop.call({})));
