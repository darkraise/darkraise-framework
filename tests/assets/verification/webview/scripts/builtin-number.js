// Number, Boolean and the global functions over numbers and URIs.
"use strict";
const values = [0, -0, 1, -1, 0.5, 1.5, 2.5, -2.5, 1.005, 1.45, 123.456, 0.000001234, 1e-7, 1e21, 1.7976931348623157e308, 5e-324, NaN, Infinity, -Infinity, 255, 4294967295, 2 ** 53, 0.1, 1 / 3];
for (const v of values)
  console.log(String(v), v.toFixed(), v.toFixed(2), attempt(() => v.toFixed(20)), v.toExponential(), v.toExponential(3), v.toPrecision(), v.toPrecision(1), v.toPrecision(4), v.toPrecision(21));
for (const v of [255, -255, 0.5, 0.1, 1 / 3, Math.PI, 1e21, 2 ** 60 + 2 ** 10, -0.000123, 123.456e-10, NaN, -Infinity])
  console.log(v.toString(2), v.toString(8), v.toString(16), v.toString(36), v.toString(7));
console.log(attempt(() => (1).toFixed(101)), attempt(() => (1).toFixed(-1)), attempt(() => (1).toPrecision(0)), attempt(() => (1).toExponential(-1)), attempt(() => (1).toString(1)), attempt(() => (1).toString(37)));
console.log(attempt(() => Infinity.toExponential(-5)), attempt(() => NaN.toPrecision(500)), (25).toFixed(1.9), (25).toString(16.9), (1.25).toFixed(1), (1.35).toFixed(1));
console.log(attempt(() => Number.prototype.toFixed.call("1", 2)), Number.prototype.toFixed.call(new Number(3), 1), attempt(() => Number.prototype.valueOf.call({})));
for (const v of [0, -0, 1234567.891, -1234.5678, 0.0001234, 1.0005, 999.9995, 1e21, 123456789012345680000, NaN, Infinity, -Infinity, 0.5, 2.0005, 1e-7])
  console.log(v.toLocaleString());

// Conversion.
for (const v of ["", " 12 ", "0x1F", "0b101", "0o17", "1e3", ".5", "5.", "+.5e-2", "-0", "Infinity", "-Infinity", "infinity", "1_000", "12px", "\n\t 3 \u00a0", null, undefined, true, false, [], [5], [1, 2], {}, { valueOf: () => 7 }])
  console.log(show(Number(v)), show(+v), show(parseInt(v)), show(parseFloat(v)), isNaN(v), isFinite(v));
console.log(Number(), show(new Number(5)), typeof new Number(5), new Number(5) + 1, Number("  "), attempt(() => Number(Symbol())));
for (const [s, r] of [["ff", 16], ["0xff", 16], ["0xff", 0], ["0xff", 10], ["  -42abc", undefined], ["z", 36], ["12", 2], ["101", 2], ["9", 8], ["  ", 10], ["-0", 10], ["1e3", 10], ["123456789012345678901234567890", 10], ["7", 37], ["7", 1], ["7", -1], ["11", 4294967298]])
  console.log(show(parseInt(s, r)));
for (const s of ["3.14abc", "-.5", "1e", "1e+", "1e5x", "-Infinityx", "+-1", "..5", "0x10", "  \n 7", "1.7976931348623159e308", "4.9e-324", "2.4e-324"])
  console.log(show(parseFloat(s)));

// Number's own functions and constants.
console.log(Number.EPSILON === 2 ** -52, Number.MAX_SAFE_INTEGER, Number.MIN_SAFE_INTEGER, Number.MAX_VALUE, Number.MIN_VALUE, Number.NaN, Number.POSITIVE_INFINITY, Number.NEGATIVE_INFINITY);
for (const v of [1, 1.5, -0, NaN, Infinity, "1", 2 ** 53, 2 ** 53 - 1, -(2 ** 53 - 1), 1e300, null])
  console.log(show(v), Number.isFinite(v), Number.isInteger(v), Number.isNaN(v), Number.isSafeInteger(v));
console.log(Number.parseInt === parseInt, Number.parseFloat === parseFloat, Number.isNaN.length, parseInt.length, Number.length, Number.name);
console.log(Object.getOwnPropertyNames(Number).length, show(Object.getOwnPropertyDescriptor(Number, "EPSILON")), show(Object.getOwnPropertyDescriptor(globalThis, "parseInt")));
class Money extends Number { twice() { return this * 2; } }
const money = new Money(21);
console.log(money.twice(), money instanceof Number, Object.prototype.toString.call(money), money.toFixed(1), JSON === undefined);

// Boolean.
for (const v of [0, -0, NaN, "", "0", "false", null, undefined, [], {}, Symbol()])
  console.log(Boolean(v), show(new Boolean(v).valueOf()), String(new Boolean(v)));
console.log(true.toString(), false.valueOf(), attempt(() => Boolean.prototype.toString.call(1)), Boolean.prototype.valueOf(), typeof new Boolean(false), !!new Boolean(false));

// URIs.
const uri = "https://example.com/a b?x=1&y=é#frag/ü 😀";
console.log(encodeURI(uri));
console.log(encodeURIComponent(uri));
console.log(decodeURI(encodeURI(uri)) === uri, decodeURIComponent(encodeURIComponent(uri)) === uri, decodeURI("%3B%2F%3f%41%C3%A9"), decodeURIComponent("%3B%2F%3f%41%C3%A9"));
for (const bad of ["%", "%4", "%zz", "%C3", "%C3%28", "%FF", "%E0%A4%A", "%ED%A0%80"])
  console.log(attempt(() => decodeURIComponent(bad)), attempt(() => decodeURI(bad)));
console.log(attempt(() => encodeURIComponent("\ud800")), attempt(() => encodeURI("a\udc00b")), encodeURIComponent("\ud83d\ude00"), encodeURIComponent("-_.!~*'()"), encodeURI(";,/?:@&=+$#"));
try { (5).toString(1); } catch (e) { console.log(e.name, e.message); }
console.log(escape("aZ09@*_+-./ \u00e9\u0416\u{1f600}%"), unescape("%41%u0416%zz%u00%E9%"), show(unescape(escape("caf\u00e9 \u4e2d"))), escape.length, unescape.name);
