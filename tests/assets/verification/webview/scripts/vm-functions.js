// Functions: closures, hoisting, the dead zone, arguments, rest and default parameters, this, new and prototypes.
console.log(hoisted(), typeof later);
function hoisted() { return "hoisted"; }
var later = function () {};
function makeCounter() {
  var count = 0;
  return { inc: function () { return ++count; }, get: function () { return count; } };
}
var c1 = makeCounter(), c2 = makeCounter();
c1.inc(); c1.inc(); c2.inc();
console.log(c1.get(), c2.get());
var fns = [];
for (var i = 0; i < 3; i++) fns[i] = function () { return i; };
var lets = [];
for (let j = 0; j < 3; j++) lets[j] = function () { return j; };
console.log(fns[0](), fns[2](), lets[0](), lets[2]());
try {
  console.log(tdz);
  let tdz = 1;
} catch (e) {
  console.log(e.name, e.message);
}
var fact = function f(n) { return n <= 1 ? 1 : n * f(n - 1); };
console.log(fact(10), typeof f);
function args() { return arguments.length + ":" + arguments[0] + ":" + arguments[2]; }
console.log(args(1, 2, 3), args(), args("x"));
function rest(first, ...others) { return first + "/" + others.length + "/" + others[1]; }
console.log(rest(1, 2, 3), rest(1));
function defaults(a, b = a * 2, c = b + 1) { return a + "," + b + "," + c; }
console.log(defaults(1), defaults(1, 5), defaults(1, undefined, 0), defaults.length, rest.length, args.length);
console.log(hoisted.name, later.name, fact.name, (function () {}).name, (() => 1).name);
var named = { method: function () {}, arrow: () => 2, short() { return this.value; }, value: "v" };
console.log(named.method.name, named.arrow.name, named.short.name, named.short());
function sloppyThis() { return typeof this; }
function strictThis() { "use strict"; return typeof this; }
console.log(sloppyThis(), strictThis());
var holder = {
  name: "holder",
  regular: function () { return this.name; },
  later: function () { var self = this; var arrow = () => this.name + "/" + self.name; return arrow(); },
};
console.log(holder.regular(), holder.later(), this === globalThis);
var detached = holder.regular;
var name = "global name";
console.log(detached());
function Point(x, y) { this.x = x; this.y = y; }
Point.prototype.sum = function () { return this.x + this.y; };
var p = new Point(2, 3);
console.log(p.sum(), p instanceof Point, p instanceof Object, p.constructor === Point, Point.prototype.constructor === Point);
function Returns() { this.a = 1; return { b: 2 }; }
function ReturnsPrimitive() { this.a = 1; return 5; }
console.log(new Returns().a, new Returns().b, new ReturnsPrimitive().a);
function Target() { return new.target === Target; }
console.log(new Target() instanceof Target, Target());
var adder = function (x) { return function (y) { return function (z) { return x + y + z; }; }; };
console.log(adder(1)(2)(3));
function countDown(n) { return n === 0 ? "done" : countDown(n - 1); }
console.log(countDown(300));
function outer() {
  var v = "outer";
  function inner() { return v; }
  { let v = "block"; return inner() + "," + v; }
}
console.log(outer());
var shadow = "global";
function shadowing(shadow) { return shadow; }
console.log(shadowing("param"), shadowing(), shadow);
