// Object: its functions, its prototype and property attributes.
"use strict";
const base = { inherited: 1 };
const sample = Object.create(base, { hidden: { value: "h" }, shown: { value: "s", enumerable: true } });
sample.b = 1; sample[2] = "two"; sample.a = 2; sample[1] = "one"; sample[Symbol("s")] = "sym";
console.log(show(Object.keys(sample)), show(Object.values(sample)), show(Object.entries(sample)));
console.log(show(Object.getOwnPropertyNames(sample)), Object.getOwnPropertySymbols(sample).length);
console.log(show(Object.keys("ab")), show(Object.entries([7, , 8])), show(Object.keys(5)), show(Object.getOwnPropertyNames("ab")));
for (const f of [Object.keys, Object.values, Object.entries, Object.getOwnPropertyNames, Object.getPrototypeOf, Object.assign, Object.fromEntries])
  console.log(f.name, f.length, attempt(() => f(null)), attempt(() => f()));

// Attributes.
const o = {};
Object.defineProperty(o, "x", { value: 1 });
console.log(show(Object.getOwnPropertyDescriptor(o, "x")), attempt(() => { o.x = 2; }), attempt(() => delete o.x));
console.log(attempt(() => Object.defineProperty(o, "x", { value: 1 }) === o), attempt(() => Object.defineProperty(o, "x", { value: 2 })));
console.log(attempt(() => Object.defineProperty(o, "x", { enumerable: true })), attempt(() => Object.defineProperty(o, "x", { get() {} })));
Object.defineProperty(o, "y", { value: 1, writable: true });
console.log(attempt(() => { o.y = 5; return o.y; }), attempt(() => Object.defineProperty(o, "y", { value: 6 }).y));
console.log(attempt(() => Object.defineProperty(o, "y", { writable: false }).y), attempt(() => { o.y = 7; }));
Object.defineProperty(o, "z", { get() { return this.y; }, set(v) { this.log = v; }, configurable: true });
o.z = "set";
console.log(o.z, o.log, show(Object.getOwnPropertyDescriptor(o, "z")));
Object.defineProperty(o, "z", { get: undefined });
console.log(show(Object.getOwnPropertyDescriptor(o, "z")), show(o.z));
Object.defineProperty(o, "z", { value: 3 });
console.log(show(Object.getOwnPropertyDescriptor(o, "z")), show(Object.getOwnPropertyDescriptor(o, "none")));
console.log(attempt(() => Object.defineProperty({}, "a", { get() {}, value: 1 })), attempt(() => Object.defineProperty({}, "a", { get: 1 })));
console.log(attempt(() => Object.defineProperty({}, "a", 1)), attempt(() => Object.defineProperty(1, "a", {})), attempt(() => Object.defineProperty({}, "a", Object.create({ value: 4, enumerable: 1 }))));
const many = Object.defineProperties({}, { p: { value: 1, enumerable: true }, q: { get: () => 2, enumerable: true } });
console.log(show(many), show(Object.getOwnPropertyDescriptors(many)));
const text = Object("ab");
console.log(attempt(() => Object.defineProperty(text, 0, { value: "a" }) === text), attempt(() => Object.defineProperty(text, 0, { value: "b" })), attempt(() => Object.defineProperty(text, "length", { writable: false }).length), attempt(() => Object.defineProperty(text, 2, { value: "c" })[2]), attempt(() => delete text[0]), show(Object.getOwnPropertyNames(text)));
const untouched = {};
console.log(attempt(() => Object.defineProperties(untouched, { a: { value: 1 }, b: 2 })), show(Object.getOwnPropertyNames(untouched)));

// Integrity levels.
const list = [];
for (const make of [Object.preventExtensions, Object.seal, Object.freeze]) {
  const t = make({ a: 1, get g() { return 2; }, set g(v) { list[list.length] = v; } });
  console.log(make.name, Object.isExtensible(t), Object.isSealed(t), Object.isFrozen(t));
  console.log(attempt(() => { t.a = 2; return t.a; }), attempt(() => { t.n = 1; }), attempt(() => { t.g = 3; return t.g; }), attempt(() => delete t.a), show(t));
  console.log(attempt(() => Object.setPrototypeOf(t, {})), attempt(() => Object.setPrototypeOf(t, Object.prototype) === t));
}
console.log(show(list), Object.isFrozen(1), Object.isSealed("a"), Object.isExtensible(1), Object.freeze(5), show(Object.seal()));
console.log(Object.isFrozen({}), Object.isFrozen(Object.preventExtensions({})), Object.isSealed(Object.preventExtensions({ a: 1 })));

// Prototypes.
class Shape {}
const shape = new Shape();
console.log(Object.getPrototypeOf(shape) === Shape.prototype, Shape.prototype.isPrototypeOf(shape), Object.prototype.isPrototypeOf(shape), Object.prototype.isPrototypeOf(1));
console.log(shape.__proto__ === Shape.prototype, "__proto__" in shape, shape.hasOwnProperty("__proto__"), ({ __proto__: null }).__proto__);
shape.__proto__ = base;
console.log(shape.inherited, shape instanceof Shape, attempt(() => { base.__proto__ = shape; }), attempt(() => { shape.__proto__ = 5; return shape.inherited; }));
shape.__proto__ = null;
console.log(Object.getPrototypeOf(shape), attempt(() => shape.toString()), attempt(() => `${shape}`));
console.log(attempt(() => Object.create()), attempt(() => Object.create(1)), Object.getPrototypeOf(Object.create(null)), attempt(() => Object.setPrototypeOf({}, 1)), attempt(() => Object.setPrototypeOf(undefined, {})), Object.setPrototypeOf(1, null));
console.log(attempt(() => Object.setPrototypeOf(Object.prototype, {})), attempt(() => Object.setPrototypeOf(Object.prototype, null) === Object.prototype));

// Copies and groups.
const target = { a: 1 };
console.log(show(Object.assign(target, null, { b: 2 }, "xy", 7, { get c() { return this.b; }, b: 3 })), Object.assign(target) === target);
console.log(attempt(() => Object.assign(Object.freeze({ a: 1 }), { a: 2 })), attempt(() => Object.assign({ get a() { return 1; } }, { a: 2 })), show(Object.assign([1, 2, 3], [4, , 5])));
console.log(show(Object.fromEntries([["a", 1], ["b", [2]], { 0: "c", 1: 3 }])), show(Object.fromEntries(Object.entries({ x: 1, y: 2 }))), attempt(() => Object.fromEntries([1])), attempt(() => Object.fromEntries(5)));
const groups = Object.groupBy(["pear", "apple", "fig", "kiwi"], (word, i) => word.length > 4 ? "long" : i);
console.log(show(groups), Object.getPrototypeOf(groups), attempt(() => Object.groupBy([1], 1)), attempt(() => Object.groupBy(null, (x) => x)));
let closed = 0;
const endless = { [Symbol.iterator]: () => ({ next: () => ({ value: 1 }), return() { closed++; return {}; } }) };
console.log(attempt(() => Object.fromEntries(endless)), attempt(() => Object.groupBy(endless, () => { throw new RangeError("group"); })), closed);

// Equality and own properties.
console.log(Object.is(NaN, NaN), Object.is(0, -0), Object.is(-0, -0), Object.is("a", "a"), Object.is({}, {}), Object.is());
console.log(Object.hasOwn({ a: 1 }, "a"), Object.hasOwn(sample, "inherited"), Object.hasOwn("abc", 1), Object.hasOwn([1], "length"), sample.propertyIsEnumerable("hidden"), sample.propertyIsEnumerable("shown"));
console.log(Object.prototype.toString.call([]), Object.prototype.toString.call(null), Object.prototype.toString.call(() => 1), Object.prototype.toString.call(new TypeError("t")), Object.prototype.toString.call({ get [Symbol.toStringTag]() { return "Tag"; } }));
console.log(Object.prototype.toString.call(1), Object.prototype.toString.call(true), Object.prototype.toString.call("s"), ({}).toLocaleString(), ({ toString: () => "mine" }).toLocaleString(), attempt(() => Object.prototype.valueOf.call(null)));
console.log(typeof Object(1), Object(shape) === shape, show(Object()), show(new Object(null)), Object("ab").length, Object.name, Object.length);
