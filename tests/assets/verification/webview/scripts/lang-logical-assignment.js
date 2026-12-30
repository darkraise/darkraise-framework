// Logical assignment and numeric separators.
let a = null, b = 0, c = 1;
console.log(a ??= 5, b ||= 6, c &&= 7, a, b, c);
console.log(a ??= 8, b ||= 9, a, b);
b = 0;
console.log(b ??= 1, b &&= 2, b);

const log = [];
const tracked = {
  _v: undefined,
  get v() { log.push('get'); return this._v; },
  set v(x) { log.push('set ' + x); this._v = x; },
};
const value = (x) => { log.push('value ' + x); return x; };
const target = () => { log.push('target'); return tracked; };
const key = () => { log.push('key'); return 'v'; };
console.log(target()[key()] ??= value(1), log.splice(0).join());
console.log(target()[key()] ??= value(2), log.splice(0).join());
console.log(target()[key()] &&= value(0), log.splice(0).join());
console.log(target().v ||= value(3), log.splice(0).join());
console.log(target().v ||= value(4), log.splice(0).join());
target().v &&= value(5);
target()[key()] ||= value(6);
console.log(log.splice(0).join());

// A constant is only refused when the assignment happens.
const fixed = 1;
console.log(fixed ||= 2, fixed ??= 3);
try { fixed &&= 4; } catch (e) { console.log(e.name, e.message); }
const frozen = Object.freeze({ x: 1, y: null });
(function () {
  'use strict';
  console.log(frozen.x ??= 2);
  try { frozen.y ??= 2; } catch (e) { console.log(e.name, e.message); }
  try { missing ??= 1; } catch (e) { console.log(e.name, e.message); }
})();

// Anonymous functions take the target's name.
let f, g = null, h = 1;
f ??= function () {};
g ||= () => {};
h &&= class {};
const o = {};
o.k ??= function () {};
console.log(f.name, g.name, h.name, JSON.stringify(o.k.name));

class Base { get p() { return this.q; } set p(x) { this.q = x * 2; } }
class Derived extends Base { m() { super.p ??= 4; super['p'] ??= 5; return [this.q, super.p ||= 9]; } }
console.log(...new Derived().m());

let chain1, chain2 = 0;
chain1 ??= chain2 ||= 3;
console.log(chain1, chain2);
let captured;
const fill = () => (captured ??= []).push(1);
fill(); fill();
console.log(captured.length);
let i = 0;
while ((i ||= 1) < 5) i++;
console.log(i);

console.log(1_000, 1_000.000_1, 1e1_0, .1_2, 0xff_ff, 0b1010_1010, 0o7_7, 0XA_b, 9_007_199_254_740_993, 1_2.5);
console.log(Number('1_000'), parseInt('1_000'), { 1_0: 'ten' }[10]);

// A name in parentheses gives an anonymous function no name.
let named, unnamed, plain;
named ??= () => {};
(unnamed) ??= () => {};
(plain) = class { static seen = this.name; };
console.log(show([named.name, unnamed.name, plain.name, plain.seen]));
