// Getters and setters in object literals: pairs, computed names, inheritance, enumeration, spread.
var log = "";
var o = {
  _v: 1,
  get v() { log += "g"; return this._v; },
  set v(x) { log += "s"; this._v = x * 2; },
  get only() { return "only"; },
  set sink(x) { log += "k" + x; },
  get ["dyn" + "amic"]() { return "d"; },
  get 7() { return "seven"; },
  get "with space"() { return "sp"; },
  get: "plain get", set: "plain set",
};
o.v = 5;
o.v += 1;
o.v++;
console.log(o.v, o._v, log, o.dynamic, o[7], o["with space"], o.get, o.set);
o.only = "ignored";
o.sink = 3;
console.log(o.only, o.sink, log);
(function () { "use strict"; try { o.only = 1; } catch (e) { console.log(e.name, e.message); } })();
var keys = "";
for (var k in o) keys += k + "|";
console.log(keys);
var d = { __proto__: o, _v: 100 };
console.log(d.v, (d.v = 3), d._v, o._v, d.hasOwnProperty("v"));
var copy = { ...o };
log = "";
copy.v = "data";
console.log(copy.v, "[" + log + "]", copy.only, copy.sink);
var replaced = { get a() { return 1; }, a: 2, get b() { return 1; }, set b(v) {}, c: 1, get c() { return "getter wins"; } };
console.log(replaced.a, replaced.b, replaced.c);
replaced.a = 3;
console.log(replaced.a);
try { ({ get boom() { throw new RangeError("from getter"); } }).boom; } catch (e) { console.log(e.name, e.message); }
var counter = { n: 0, get next() { return ++this.n; } };
console.log(counter.next + counter.next * 10, counter.n);
var m = { method() { return typeof this; }, async: 1, static: 2, get get() { return "gg"; }, set set(v) { this.z = v; } };
m.set = 5;
console.log(m.method(), m.async, m.static, m.get, m.z, m.method.name);
var convert = { valueOf() { return 42; }, toString() { return "text"; }, [Symbol.toPrimitive]: undefined };
console.log(convert + 1, `${convert}`, convert > 41);
var prim = { [Symbol.toPrimitive](hint) { return hint; }, get [Symbol.toStringTag]() { return "Tagged"; } };
console.log(`${prim}`, prim + "", { __proto__: { get [Symbol.toStringTag]() { return "Tagged"; } } } + "");
