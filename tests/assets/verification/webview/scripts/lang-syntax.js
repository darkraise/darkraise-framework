// Spellings and statements a page may use. One line each: the value, or the message of what it throws.
function edge(f) { try { console.log(JSON.stringify(f())); } catch (e) { console.log(e.name + ": " + e.message); } }
edge(() => { const o = { \u0069f: 1, get \u0069n() { return 2 }, \u0064o() { return 3 } }; return [o.if, o.\u0069f, o.in, o.do()]; });
edge(() => { const { \u0069f: a } = { if: 4 }; class A { static \u0069f() { return 5 } } return [a, A.if()]; });
edge(() => { const { __proto__: a, __proto__: b } = { ["__proto__"]: 1 }; return [a, b]; });
edge(() => Object.keys({ __proto__: null, ["__proto__"]: 1, __proto__() { } }));

// A labelled function belongs to the block around it.
edge(() => { const r = [typeof q, q()]; a: b: function q() { return 1 } return r; });
