// Symbol's registry and prototype; the Error family's constructors, properties and stack.
"use strict";
const s = Symbol("desc");
console.log(s.description, show(Symbol().description), Symbol("").description === "", s.toString(), String(s), typeof Object(s), Object(s).description, Object(s) == s, show(Object(s).valueOf() === s));
console.log(attempt(() => `${s}`), attempt(() => s + ""), attempt(() => +s), attempt(() => new Symbol()), attempt(() => Symbol.prototype.toString.call("x")), attempt(() => Symbol.prototype.description));
const registered = Symbol.for("app");
console.log(Symbol.for("app") === registered, Symbol.keyFor(registered), show(Symbol.keyFor(s)), attempt(() => Symbol.keyFor("app")), Symbol.for().description, Symbol.for(1) === Symbol.for("1"));
console.log(Object.prototype.toString.call(s), s[Symbol.toPrimitive]("number") === s, Symbol.prototype[Symbol.toStringTag], Symbol.length, Symbol.for.length, typeof Symbol.iterator, Symbol.iterator.description, Symbol.hasInstance.toString());
const keyed = { [s]: 1, [registered]: 2, plain: 3 };
console.log(Object.getOwnPropertySymbols(keyed).map((k) => k.description).join(), JSON.stringify(keyed), Object.keys(keyed).join(), keyed[Symbol.for("app")]);

// Errors.
for (const E of [Error, TypeError, RangeError, SyntaxError, ReferenceError, EvalError, URIError]) {
  const e = new E("message", { cause: "why" });
  console.log(E.name, E.length, e.name, e.message, e.cause, String(e), e instanceof Error, e instanceof E, Object.prototype.toString.call(e), show(Object.getOwnPropertyNames(e)), Object.getPrototypeOf(E) === (E === Error ? Function.prototype : Error));
}
const plain = Error("called");
console.log(plain instanceof Error, plain.message, show(Object.getOwnPropertyNames(Error("x", {}))), show(Object.getOwnPropertyNames(new Error())), show(new Error(undefined).message), new Error(42).message, new Error({ toString: () => "obj" }).message);
console.log(typeof plain.stack, plain.stack.split("\n")[0], plain.stack.split("\n").length > 1, show(Object.getOwnPropertyDescriptor(plain, "stack").enumerable), "stack" in Error.prototype);
plain.stack = "replaced";
console.log(plain.stack, show(Object.keys(plain)), typeof Error.captureStackTrace, Error.stackTraceLimit);
const target = {};
Error.captureStackTrace(target);
console.log(typeof target.stack, Object.keys(target).length, attempt(() => Error.captureStackTrace(1)));
try { null.x; } catch (e) { console.log(e.name, typeof e.stack, e.stack.split("\n")[0], show(Object.getOwnPropertyNames(e))); }
class AppError extends Error {
  constructor(message, code) { super(message); this.name = "AppError"; this.code = code; }
}
const app = new AppError("failed", 7);
console.log(String(app), app.code, app instanceof AppError, app instanceof Error, app.stack.split("\n")[0], show(Object.keys(app)), Object.prototype.toString.call(app));
console.log(Error.prototype.toString.call({ name: "N", message: "M" }), Error.prototype.toString.call({}), Error.prototype.toString.call({ name: "", message: "only" }), Error.prototype.toString.call({ name: "only" }), attempt(() => Error.prototype.toString.call(1)));
console.log(Error.prototype.name, show(Error.prototype.message), TypeError.prototype.name, Object.getPrototypeOf(TypeError.prototype) === Error.prototype, show(Object.getOwnPropertyNames(TypeError.prototype).sort()));
