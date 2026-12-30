// JSON: parse with and without a reviver, stringify with replacers, indentation, toJSON, cycles and depth.
"use strict";
const texts = ['{"a":1,"b":[true,false,null],"c":{"d":"e\\u00e9\\n"}}', "[]", "{}", ' \t\n\r 42 ', '"x"', "-0", "1e3", "-1.5E-2", "0.1", '{"__proto__":1,"a":1,"a":2}', '[1,[2,[3,[4]]]]', '"\\ud83d\\ude00\\/\\b\\f\\r\\t\\"\\\\"', '{"":""}'];
// Printed through JSON.stringify: a raw carriage return would split the line when the expected text is read.
for (const t of texts) console.log(attempt(() => JSON.stringify(JSON.parse(t))));
const bad = ["", " ", "{", "[1,]", "{a:1}", "{'a':1}", "01", "1.", ".5", "+1", "-", "1e", "NaN", "undefined", "tru", '"\t"', '"\\x"', '"\\u12"', '"abc', "[1 2]", '{"a" 1}', '{"a":1 "b":2}', "1 2", "[", "nul"];
for (const t of bad) console.log(JSON.stringify(t), attempt(() => JSON.parse(t)));
console.log(JSON.parse("null"), JSON.parse(" true "), JSON.parse(1), JSON.parse({ toString: () => "[7]" })[0], Object.keys(JSON.parse('{"b":1,"a":2,"1":3}')).join(), Object.getPrototypeOf(JSON.parse('{"__proto__":[]}')) === Object.prototype);

// Revivers.
const log = [];
const revived = JSON.parse('{"a":[1,{"b":2}],"c":3,"d":{"e":null}}', function (key, value) {
  log.push(`${key}=${typeof value === "object" && value !== null ? (Array.isArray(value) ? "array" : "object") : value}@${Array.isArray(this) ? "array" : typeof this}`);
  if (key === "c") return undefined;
  if (typeof value === "number") return value * 10;
  return value;
});
console.log(show(revived), log.join(" "));
console.log(show(JSON.parse("[1,2,3]", (k, v) => (k === "1" ? undefined : v))), show(JSON.parse('{"a":1}', function (k, v) { if (k === "a") this.extra = 9; return v; })), JSON.parse("5", (k, v) => [k, v]).join("|"));

// Stringify.
const sample = { s: "text \"quoted\" \\ \n\t\u0001\u001f\u007f\ud800\ud83d\ude00", n: [0, -0, 1.5, NaN, Infinity, -1e21], b: [true, false], z: null, u: undefined, f() {}, sym: Symbol("x"), [Symbol("k")]: 1, nested: { arr: [undefined, () => 1, Symbol()], empty: {}, list: [] } };
console.log(JSON.stringify(sample));
console.log(JSON.stringify(sample, null, 2));
console.log(JSON.stringify(sample, null, "--"), JSON.stringify([1, [2]], null, 20) === JSON.stringify([1, [2]], null, 10), JSON.stringify({ a: [] }, null, "abcdefghijklmnop"));
console.log(JSON.stringify(undefined), JSON.stringify(() => 1), JSON.stringify(Symbol()), JSON.stringify(null), JSON.stringify("x"), JSON.stringify(new String("s")), JSON.stringify(new Number(3)), JSON.stringify(new Boolean(false)), JSON.stringify(Object("t")), JSON.stringify([new Number(1)], null, new Number(1)));
console.log(JSON.stringify({ b: 1, a: { b: 2, c: 3 }, c: [{ b: 4, d: 5 }] }, ["b", "c", "b", 1, new String("a"), {}]), JSON.stringify({ 1: "one", 2: "two" }, [1]));
console.log(JSON.stringify({ a: 1, b: "x", c: { d: 2 } }, function (k, v) { return typeof v === "number" ? v + 100 : k === "b" ? undefined : v; }), JSON.stringify(5, (k, v) => (k === "" ? { wrapped: v } : v)));
const dated = { toJSON(key) { return `toJSON(${key})`; } };
console.log(JSON.stringify({ x: dated, y: [dated] }), JSON.stringify(dated), JSON.stringify({ toJSON: 5 }), JSON.stringify({ a: { toJSON() { return undefined; } }, b: 1 }));
const arrayLike = [1, 2];
arrayLike.extra = 3;
console.log(JSON.stringify(arrayLike), JSON.stringify(Object.create({ inherited: 1 }, { own: { value: 2, enumerable: true }, hidden: { value: 3 } })), JSON.stringify([, 1]), JSON.stringify({ get g() { return "got"; } }));
console.log(JSON.stringify({ k: new Map([[1, 2]]), s: new Set([1]) }), JSON.stringify(Object.assign([1, 2], { length: 3 })), JSON.stringify("\u2028\u2029"));

// Cycles and depth.
const cyclic = { a: { b: [1, {}] } };
cyclic.a.b[1].back = cyclic;
try { JSON.stringify(cyclic); } catch (e) { console.log(e.name, e.message); }
const self = [];
self.push(self);
try { JSON.stringify(self); } catch (e) { console.log(e.name, e.message); }
const shared = { x: 1 };
console.log(JSON.stringify({ a: shared, b: shared, c: [shared, shared] }));
let deep = [];
for (let i = 0; i < 100000; i++) deep = [deep];
const deepText = "[".repeat(100000) + "]".repeat(100000);
console.log(JSON.parse(deepText).length, attempt(() => JSON.stringify(deep)).slice(0, 12), attempt(() => JSON.parse(deepText, (k, v) => v)).slice(0, 5));
let ok = [];
for (let i = 0; i < 200; i++) ok = [ok];
console.log(JSON.stringify(ok).length, JSON.parse(JSON.stringify({ a: [{ b: "c" }] })).a[0].b, String(JSON), JSON.parse.length, JSON.stringify.length);
// What is wrong with a text, in V8's words.
for (const text of ['{"a":1,}', '{', '{"a"', '{"a":', '{"a":1', '{"a":1 "b"', "[1,2", "[1,", "[1 2]", "tru", "nulx", "undefined", "NaN", "[object Object]", "01", "-", "-a", "1.", "1e+", "n1", '"a\\', '"a\\x"', '"a\\u12"', '"a\nb"', "1 2",
  '{"abcdefghijkl":1,"abc":xbcdefghijklmnop}', "<html><head><title>Error page</title>", '{\n  "a": 1,\n  b: 2\n}'])
  try { console.log(show(text), show(JSON.parse(text))); } catch (e) { console.log(show(text), e.name, e.message); }
