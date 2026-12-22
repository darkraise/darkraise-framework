// Function.prototype: call, apply, bind, toString, and what instanceof makes of them.
function sum(...n) { let t = this === undefined || this === globalThis ? 0 : this.start; for (const v of n) t += v; return t; }
console.log(sum.call({ start: 10 }, 1, 2), sum.apply({ start: 20 }, [1, 2, 3]), sum.call(), sum.apply(null), sum.apply({ start: 1 }, undefined));
console.log(sum.apply({ start: 0 }, { length: 3, 0: 1, 2: 5 }), attempt(() => sum.apply(null, 5)), attempt(() => sum.apply(null, "ab")), attempt(() => sum.apply(null, { length: 2 ** 40 })));
function kind() { return typeof this; }
function strictKind() { "use strict"; return this === null ? "null" : typeof this; }
console.log(kind.call(1), kind.call(null), strictKind.call(1), strictKind.call(null), strictKind.call(undefined), strictKind.apply("s", []));
console.log(Object.prototype.hasOwnProperty.call({ a: 1 }, "a"), Array.prototype.slice.call({ length: 2, 0: "x", 1: "y" }).join("+"));
console.log((() => this === globalThis).call(5), sum.call.call(sum, { start: 3 }, 4), sum.call.apply(sum, [{ start: 5 }, 6]), sum.apply.call(sum, { start: 7 }, [8]));
console.log(attempt(() => sum.call.call(1)), attempt(() => Function.prototype.apply.call({}, null, [])), attempt(() => (class { }).call({})));

// Recursion through call and apply runs as deep as a plain call.
function down(n) { return n ? down.call(this, n - 1) + 1 : 0; }
function over(n) { return n ? over.apply(null, [n - 1]) + 1 : 0; }
const tied = (n) => (n ? bound(n - 1) + 1 : 0), bound = tied.bind(null);
console.log(down(300), over(300), bound(150));

// bind.
const add = sum.bind({ start: 100 }, 1, 2);
console.log(add(), add(3), add.call({ start: 5 }, 4), add.name, add.length, sum.length, sum.bind().name);
function three(a, b, c) { return show([this.n, a, b, c]); }
const twice = three.bind({ n: 1 }, "a").bind({ n: 2 }, "b");
console.log(twice("c"), twice.name, twice.length, three.bind({ n: 3 }, 1, 2, 3, 4).length, (() => 1).bind().name, show(Object.getOwnPropertyNames(add)));
function Point(x, y) { this.x = x; this.y = y; this.made = new.target === Point; }
const PointAt5 = Point.bind({ ignored: true }, 5);
const p = new PointAt5(6);
console.log(show(p), p instanceof PointAt5, p instanceof Point, PointAt5.prototype, "prototype" in PointAt5, attempt(() => new (three.bind({}, 1))()), attempt(() => new ((() => 1).bind())()));
class Base { constructor(v) { this.v = v; } static make() { return new this(1); } }
class FromBound extends Object.assign(Base.bind(null, 9), { prototype: Base.prototype }) {}
const fb = new FromBound();
console.log(fb.v, fb instanceof FromBound, fb instanceof Base, Base.make.call(Base).v, attempt(() => { class X extends Base.bind() {} }));
Object.defineProperty(three, "name", { value: 5 });
Object.defineProperty(three, "length", { value: 2.9 });
console.log(show(three.bind().name), three.bind(null, 1).length, attempt(() => Function.prototype.bind.call({})), Object.getPrototypeOf(Base.bind()) === Function.prototype, Object.getPrototypeOf(FromBound.bind()) === Object.getPrototypeOf(FromBound));
const spread = [1, 2, 3];
console.log(add(...spread), sum.call({ start: 1 }, ...spread), sum.call(...[{ start: 2 }, 5]), new PointAt5(...[8]).y);

// toString gives the source text.
console.log(sum.toString());
console.log(((a , b)=>a+b).toString(), (class A { m( ) {} }).toString(), (function  (){ }).toString());
const holder = { method( a ) { return a }, get acc() { return 1 }, set acc(v) {}, "quoted key"() {}, [`com${"puted"}`]() {}, fn: function () {}, arrow: () => 0 };
for (const k of ["method", "quoted key", "computed", "fn", "arrow"]) console.log(holder[k].toString());
const acc = Object.getOwnPropertyDescriptor(holder, "acc");
console.log(acc.get.toString(), acc.set.toString(), acc.get.name, acc.set.name);
class WithStatics { static make() { return 1 } static get g() { return 2 } constructor() { this.a = 1 } }
console.log(WithStatics.make.toString(), Object.getOwnPropertyDescriptor(WithStatics, "g").get.toString(), WithStatics.toString());
console.log(Array.prototype.push.toString(), add.toString(), Function.prototype.toString(), `${Object}`, attempt(() => Function.prototype.toString.call({})));

// instanceof.
console.log(Function.prototype[Symbol.hasInstance].call(Point, p), Function.prototype[Symbol.hasInstance].call({}, p), Function instanceof Object, Object instanceof Function);
console.log(attempt(() => ({}) instanceof 1), attempt(() => 1 instanceof {}), 1 instanceof (() => 1), attempt(() => ({}) instanceof (() => 1)), p instanceof { [Symbol.hasInstance]: (v) => v === p });
console.log(typeof Function.prototype, Function.prototype(), Function.prototype.name === "", Function.prototype.length);

// Async functions have a prototype of their own, whose constructor is reached only through them.
(() => {
  const arrow = async () => 1;
  const tag = (value) => Object.prototype.toString.call(value);
  class A { async m() {} static async s() {} }
  for (const f of [arrow, async function () {}, new A().m, A.s, arrow.bind(null), () => 1])
    console.log(tag(f), f.constructor.name, f instanceof Function, "prototype" in f);
  const AsyncFunction = arrow.constructor;
  const prototype = Object.getPrototypeOf(arrow);
  console.log(AsyncFunction === Function, AsyncFunction.prototype === prototype, AsyncFunction.length, typeof globalThis.AsyncFunction);
  console.log(Object.getPrototypeOf(prototype) === Function.prototype, Object.getPrototypeOf(AsyncFunction) === Function);
  for (const [object, key] of [[prototype, "constructor"], [prototype, Symbol.toStringTag], [AsyncFunction, "prototype"]]) {
    const { writable, enumerable, configurable } = Object.getOwnPropertyDescriptor(object, key);
    console.log(writable, enumerable, configurable);
  }
})();
