// Math: constants and functions, transcendental results at 12 digits (the prelude's fmt).
"use strict";
console.log(fmt(Math.E), fmt(Math.LN10), fmt(Math.LN2), fmt(Math.LOG10E), fmt(Math.LOG2E), fmt(Math.PI), fmt(Math.SQRT1_2), fmt(Math.SQRT2), String(Math), typeof Math, attempt(() => new Math.abs()));
console.log(show(Object.getOwnPropertyDescriptor(Math, "PI")), Object.getOwnPropertyNames(Math).length, Math.max.length, Math.hypot.length, Math.round.name);
const inputs = [0, -0, 0.5, -0.5, 1.5, -1.5, 2.5, -2.5, 0.49999999999999994, 1e-10, -1e-10, 1, -1, 3.7, -3.7, 100, 1e300, NaN, Infinity, -Infinity, "2", null, undefined, [4]];
for (const name of ["abs", "ceil", "floor", "round", "trunc", "sign", "fround", "clz32"])
  console.log(name, inputs.map((v) => show(Math[name](v))).join(" "));
for (const name of ["sqrt", "cbrt", "exp", "expm1", "log", "log1p", "log10", "log2", "sin", "cos", "tan", "asin", "acos", "atan", "sinh", "cosh", "tanh", "asinh", "acosh", "atanh"])
  console.log(name, inputs.map((v) => { const r = Math[name](v); return Object.is(r, -0) ? "-0" : fmt(r); }).join(" "));
console.log(Math.pow(2, 10), Math.pow(2, 0.5) === Math.SQRT2, show(Math.pow(NaN, 0)), show(Math.pow(1, Infinity)), show(Math.pow(-8, 1 / 3)), show(Math.pow(0, -1)), show(Math.pow(-0, -1)), show(Math.pow(-0, 3)), 2 ** -1074 > 0);
console.log(fmt(Math.atan2(1, 1)), show(Math.atan2(0, -0)), show(Math.atan2(-0, -0)), fmt(Math.atan2(-1, -Infinity)), show(Math.atan2(NaN, 1)), fmt(Math.atan2(Infinity, Infinity)));
console.log(Math.max(), Math.min(), Math.max(1, 3, 2), Math.min(1, -3, 2), show(Math.max(0, -0)), show(Math.min(0, -0)), show(Math.max(-0, 0)), show(Math.min(-0, 0)), Math.max(1, NaN, 3), Math.max("7", [8]), Math.min(...[5, 4, 6]));
let calls = "";
Math.max({ valueOf() { calls += "a"; return NaN; } }, { valueOf() { calls += "b"; return 1; } });
console.log(calls, attempt(() => Math.max(1, Symbol())), Math.hypot(), Math.hypot(3, 4), Math.hypot(3, 4, 12), Math.hypot(NaN, Infinity), Math.hypot(-Infinity, NaN), fmt(Math.hypot(1e200, 1e200)), fmt(Math.hypot(1e-200, 1e-200)), Math.hypot(-0), Math.hypot(1, "x"));
console.log(Math.imul(3, 4), Math.imul(-5, 12), Math.imul(0xffffffff, 5), Math.imul(2 ** 31, 2), Math.imul(1.9, 2.9), Math.imul(), Math.clz32(1), Math.clz32(-1), Math.clz32(2 ** 32), Math.fround(5.5), Math.fround(5.05), Math.fround(2 ** 128), Math.f16round(5.05), Math.f16round(65520), Math.f16round(-1e-8));
const randoms = Array.from({ length: 1000 }, Math.random);
console.log(randoms.every((r) => r >= 0 && r < 1), new Set(randoms).size > 990, Math.random.length);
console.log(Object.prototype.toString.call(Math), Math[Symbol.toStringTag], Math.abs(-"5"), Math.floor(-0.5), Math.ceil(-0.5), Math.round(-0.5000000000000001), Math.round(2 ** 52 + 0.5), Math.round(-(2 ** 52)));
console.log([27, -27, 0.125, 64, 1000, 2, 10, 1e300, 5e-324, 1e-310, -0, NaN, -Infinity].map((x) => show(Math.cbrt(x))).join(" "));
