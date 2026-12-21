// Classes: constructors, inheritance, super, statics, accessors, computed names, new.target, extending built-ins.
class Point {
  constructor(x, y) { this.x = x; this.y = y; }
  get sum() { return this.x + this.y; }
  set sum(v) { this.x = v; this.y = 0; }
  plus(o) { return new Point(this.x + o.x, this.y + o.y); }
  toString() { return "(" + this.x + "," + this.y + ")"; }
  static origin() { return new this(0, 0); }
  static get label() { return "point"; }
  ["comp" + "uted"]() { return "computed " + this.x; }
  5() { return "five"; }
}
var p = new Point(1, 2);
console.log(`${p.plus(p)}`, p.sum, Point.origin().sum, Point.label, p.computed(), p[5](), typeof Point);
p.sum = 9;
console.log(p.x, p.y, p.hasOwnProperty("sum"), "sum" in p);
class Point3 extends Point {
  constructor(x, y, z) { super(x, y); this.z = z; }
  get sum() { return super.sum + this.z; }
  toString() { return "3" + super.toString(); }
  static origin() { var o = super.origin(); o.z = "made"; return o; }
}
var q = new Point3(1, 2, 3);
console.log(`${q}`, q.sum, q instanceof Point, q instanceof Point3, Point3.origin().z, Point3.label);
var keys = "";
for (var k in q) keys += k + "|";
for (var k2 in Point) keys += "static " + k2;
console.log(keys, Point.name, Point3.name, Point.length, Point3.length, q.constructor === Point3);

// Default constructors pass every argument on.
class Q extends Point3 {}
class Empty {}
console.log(new Q(4, 5, 6).sum, new Q(4, 5, 6).constructor.name, typeof new Empty(), Q.length);

// Names: from the declaration, the binding, the property or the key.
const Named = class {}, Inner = class Own { static who() { return Own.name; } };
const holder = { Prop: class {}, ["key" + 1]: class {}, short: () => 1, ["arrow" + 1]: () => 1 };
console.log(Named.name, Inner.name, Inner.who(), holder.Prop.name, holder.key1.name, holder.short.name, holder.arrow1.name);
const picked = true ? () => 1 : 0;
console.log("[" + picked.name + "]", (class {}).name === "");
console.log(new (class { m() {} })().constructor.name === "");

// Rules of the constructor.
function attempt(label, f) { try { console.log(label, f()); } catch (e) { console.log(label, e.name + ": " + e.message); } }
attempt("call", () => Point(1, 2));
attempt("not a constructor", () => { class A extends 5 {} });
attempt("own name", () => { class A extends A {} });
attempt("this first", () => { class A extends Point { constructor() { this.x = 1; } } return new A(); });
attempt("no super", () => { class A extends Point { constructor() {} } return new A(); });
attempt("super twice", () => { class A extends Point { constructor() { super(1, 2); super(3, 4); } } return new A(); });
attempt("return 1", () => { class A extends Point { constructor() { super(1, 2); return 1; } } return new A(); });
attempt("return object", () => { class A extends Point { constructor() { return { sum: "other" }; } } return new A().sum; });
attempt("base return 1", () => { class A { constructor() { this.a = "kept"; return 1; } } return new A().a; });
attempt("method", () => new p.plus());
attempt("getter only", () => { "use strict"; try { q.sum = 3; } catch (e) { return e.name; } });
attempt("strict", () => { class A { m() { return this; } } var m = new A().m; return m(); });
attempt("const name", () => { class A { m() { A = 1; } } new A().m(); });
attempt("prototype", () => { "use strict"; try { Point.prototype = 1; } catch (e) { return e.name; } });

// `this`, super and new.target through arrow functions, and super() inside one.
class Late extends Point {
  constructor() {
    const init = (a) => super(a, a);
    const read = () => this.x;
    init(7);
    this.seen = read();
    this.target = (() => new.target.name)();
  }
  viaArrow() { return (() => () => super.toString() + this.seen)()(); }
}
console.log(new Late().seen, new Late().target, new Late().viaArrow());
class Kid extends Late {}
console.log(new Kid().target, new Kid().viaArrow());
class Finally extends Point { constructor() { try { return; } finally { super(8, 8); } } }
console.log(new Finally().sum);
class FinallyArrow extends Point { constructor() { for (let i of [1, 2]) { let f = () => i; try { return; } finally { (() => super(i, f()))(); } } } }
console.log(new FinallyArrow().sum);

// super on objects: reads start above the method's object, writes go to `this`.
var base = { greet() { return "hi " + this.n; }, set both(v) { this.set = v; }, n: "base" };
var child = {
  __proto__: base,
  n: "child",
  greet() { return super.greet() + "!"; },
  write() { super.n = "written"; super.both = 4; super["n"] += "+"; return [this.n, this.set, super.n].length + this.n + this.set + super.n; },
  bump() { super.count = 1; this.count++; return this.count; },
};
console.log(child.greet(), child.write(), child.bump(), base.n);
var borrower = { n: "borrower", greet: child.greet };
console.log(borrower.greet());
attempt("delete super", () => ({ m() { delete super.x; } }).m());

// Extending built-ins.
class Fault extends Error { constructor(m) { super(m + "!"); this.name = "Fault"; } get loud() { return this.message + "!"; } }
try { throw new Fault("oops"); } catch (e) {
  console.log(e instanceof Fault, e instanceof Error, e.name, e.message, e.loud, `${e}`);
}
class List extends Array { get last() { return this[this.length - 1]; } }
var list = new List(1, 2, 3);
list[3] = 4;
console.log(list.length, list.last, list instanceof List, list instanceof Array);
class Plain extends Object { constructor() { super(1); this.ok = "ok"; } }
console.log(new Plain().ok, typeof new Plain(), new Plain() instanceof Plain);
class Nothing extends null { static s() { return "static"; } }
console.log(Nothing.s());
attempt("extends null", () => new Nothing());
throw new Fault("last");
