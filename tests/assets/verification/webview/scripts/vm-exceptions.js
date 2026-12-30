// Exceptions: try, catch and finally in every order, errors the engine throws, and an uncaught error at the end.
function order() {
  var log = "";
  try {
    log += "t";
    throw new Error("x");
  } catch (e) {
    log += "c";
  } finally {
    log += "f";
  }
  return log;
}
console.log(order());
function finallyWins() {
  try { return "try"; } finally { console.log("finally runs"); }
}
console.log(finallyWins());
function finallyOverrides() {
  try { return "try"; } finally { return "finally"; }
}
console.log(finallyOverrides());
function breakOut() {
  var n = 0;
  while (true) {
    try { n++; if (n > 2) break; continue; } finally { n += 10; }
  }
  return n;
}
console.log(breakOut());
function nested() {
  var log = [];
  var i = 0;
  try {
    try { throw new TypeError("inner"); } finally { log[i++] = "inner finally"; }
  } catch (e) {
    log[i++] = "outer catch " + e.name + " " + e.message;
  }
  return log[0] + "; " + log[1];
}
console.log(nested());
function swallow() {
  try { throw 1; } finally { return "swallowed"; }
}
console.log(swallow());
try { throw { code: 7 }; } catch (thrown) { console.log(thrown.code); }
try { throw "text"; } catch (thrown) { console.log(typeof thrown, thrown); }
try { null.x; } catch (e) { console.log(e.name, e.message); }
try { undefined.x = 1; } catch (e) { console.log(e.name, e.message); }
try { notDefined; } catch (e) { console.log(e.name, e.message); }
try { var o = {}; o.f(); } catch (e) { console.log(e.name, e.message); }
try { (void 0)(); } catch (e) { console.log(e.name, e.message); }
try { new (function () {}.x)(); } catch (e) { console.log(e.name); }
try { const k = 1; k = 2; } catch (e) { console.log(e.name, e.message); }
try { "use strict"; undeclaredStrict = 1; console.log("sloppy creates", undeclaredStrict); } catch (e) { console.log(e.name); }
(function () { "use strict"; try { alsoUndeclared = 1; } catch (e) { console.log(e.name, e.message); } })();
try { 1 in 2; } catch (e) { console.log(e.name); }
try { ({}) instanceof 3; } catch (e) { console.log(e.name); }
var e1 = new RangeError("range"), e2 = TypeError("called");
console.log(e1.name, e1.message, e1 instanceof RangeError, e1 instanceof Error, e2 instanceof TypeError, e2.message);
console.log(new Error().message === "", e1.toString(), new Error("m").toString(), new Error().toString());
var err = new Error("with cause", { cause: "root" });
console.log(err.cause, "message" in err, err.hasOwnProperty("message"), new Error().hasOwnProperty("message"));
function deepThrow(n) { if (n === 0) throw new SyntaxError("deep"); deepThrow(n - 1); }
try { deepThrow(50); } catch (e) { console.log(e.name, e.message); }
var caught = 0;
for (var i = 0; i < 3; i++) {
  try { if (i % 2) throw i; } catch (x) { caught += x; } finally { caught += 100; }
}
console.log(caught);
throw new RangeError("left uncaught");
