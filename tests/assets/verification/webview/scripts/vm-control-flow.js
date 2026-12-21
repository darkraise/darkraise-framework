// Statements: branches, loops, labels, switch, for-in, short-circuits and optional chains.
var out = "";
for (var i = 0; i < 10; i++) {
  if (i === 2) continue;
  if (i === 6) break;
  out += i;
}
console.log(out, i);
var j = 0;
while (j < 3) j++;
do { j += 10; } while (j < 25);
console.log(j);
outer: for (var a = 0; a < 3; a++) {
  for (var b = 0; b < 3; b++) {
    if (b === 1) continue outer;
    if (a === 2) break outer;
    console.log("pair", a, b);
  }
}
block: {
  console.log("in block");
  if (true) break block;
  console.log("not reached");
}
function grade(n) {
  var r = "";
  switch (n) {
    case 1:
      r += "one ";
    case 2:
      r += "two ";
      break;
    default:
      r += "default ";
    case 3:
      r += "three";
  }
  return r;
}
console.log(grade(1), "|", grade(2), "|", grade(3), "|", grade(9));
switch ("x") {
  case "y":
    console.log("no");
}
var obj = { b: 1, a: 2, 2: "two", 1: "one", "-1": "minus" };
var keys = "";
for (var k in obj) keys += k + ",";
console.log(keys);
var proto = { inherited: 1, shadowed: 1 };
var child = { __proto__: proto, own: 1, shadowed: 2 };
keys = "";
for (var k2 in child) keys += k2 + ",";
console.log(keys);
var deleting = { x: 1, y: 2, z: 3 };
keys = "";
for (var k3 in deleting) {
  keys += k3;
  delete deleting.y;
}
console.log(keys);
keys = "";
for (var k4 in "abc") keys += k4;
for (var k5 in null) keys += "never";
console.log(keys);
var arr = [10, 20, 30];
var sum = 0;
for (var idx in arr) sum += arr[idx];
console.log(sum);
for (let q = 0; q < 2; q++) {
  let inner = q * 2;
  console.log("let", q, inner);
}
var calls = 0;
function side() { calls++; return true; }
false && side();
true || side();
null ?? side();
console.log(calls);
var deep = { a: { b: { c: 42 } }, f: function () { return "called"; } };
console.log(deep?.a?.b?.c, deep.x?.y.z, deep.f?.(), deep.g?.(), deep?.["a"]?.b.c, null?.x);
var counter = 0;
var none = null;
none?.[counter++];
console.log(counter);
console.log(delete deep?.a, deep.a, delete none?.x);
