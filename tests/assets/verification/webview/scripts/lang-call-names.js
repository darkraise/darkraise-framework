// What the error of a failed call names. One line each.
function edge(f) { try { console.log(JSON.stringify(f())); } catch (e) { console.log(e.name + ": " + e.message); } }
const o = { a: { b() { return {} } }, f() { return {} } };
edge(() => o.a.b(1, 2).c());
edge(() => o.f(1)[0]());
edge(() => o["f"](1).zz());
edge(() => o.f(1)());
edge(() => new (o.f(1).q)());
edge(() => [1,2,3].map(v => v + 1).filter(v => v).map(function (a) { return a + 12345678 }).sort((a, b) => a - b).foo());
edge(() => new Object(1).foo());
edge(() => (function () { return {} })().foo());
edge(() => (() => ({}))().foo());
edge(() => o
  .f(1)
  .foo());
edge(() => { const { v } = o.f(1).q; });
