// RegExp and the string methods that take patterns.
const ex = (re, s) => show(re.exec(s));
// Surrogates printed as escapes: a lone one would not survive the expected file.
const esc = (v) => show(v).replace(/[\uD800-\uDFFF]/g, (c) => "\\u" + c.charCodeAt(0).toString(16));

// Literals, the constructor and their properties.
const re = /a(b+)c/gi;
console.log(re.source, re.flags, re.global, re.ignoreCase, re.multiline, re.sticky, re.unicode, re.dotAll, re.lastIndex);
console.log(String(re), String(new RegExp("a/b", "m")), String(new RegExp("")), String(RegExp("\n")), new RegExp("[/]").source);
console.log(RegExp.length, RegExp.name, typeof RegExp.prototype.exec, Object.prototype.toString.call(re));
console.log(RegExp(re) === re, new RegExp(re) === re, new RegExp(re, "y").flags, RegExp(re, undefined).source);
console.log(RegExp.prototype.source, RegExp.prototype.global, RegExp.prototype.flags, String(RegExp.prototype));
for (const bad of ["(", ")", "[", "a**", "*", "a{2,1}", "\\", "(?<n>a)(?<n>b)", "(?x)", "[b-a]", "\\k<nope>(?<x>)"])
  console.log(bad, attempt(() => new RegExp(bad)));
for (const bad of ["gg", "x", "uu"]) console.log(bad, attempt(() => new RegExp("a", bad)));
for (const bad of ["\\u{110000}", "\\-", "{", "]", "\\c", "\\q", "[\\d-z]"]) console.log(bad, attempt(() => new RegExp(bad, "u")));
console.log(show(/a{/.exec("xa{")), show(/x]/.exec("x]")), show(/\c/.exec("\\c")), show(/[\d-z]/.exec("-")), show(/\q/.exec("q")));
console.log(show(/\101\8\x41\u0041\0/.exec("AA8AA\0")), show(/[\b]/.exec("\b")), show(/\cJ/.exec("\n")));

// exec: the match array, groups, and lastIndex.
console.log(ex(/(\d+)-(\d+)?/, "x 12- y"));
const m = /(?<year>\d{4})-(?<month>\d\d)/.exec("on 2024-05-17");
console.log(m.index, m.input, m.length, show(m.groups), Object.getPrototypeOf(m.groups), show(Object.keys(m)));
const g = /o/g;
console.log(g.exec("foo boo").index, g.lastIndex, g.exec("foo boo").index, g.lastIndex, g.test("foo boo"), g.lastIndex);
g.lastIndex = 99;
console.log(g.exec("foo"), g.lastIndex);
const y = /o/y;
console.log(y.test("foo"), y.lastIndex, (y.lastIndex = 1, y.test("foo")), y.lastIndex, y.test("foo"), y.test("foo"), y.lastIndex);
const notGlobal = /o/;
notGlobal.lastIndex = 5;
console.log(notGlobal.exec("foo").index, notGlobal.lastIndex);
console.log(ex(/(a)|(b)/, "b"), ex(/(?:(a)|b)\1c/, "bc"), ex(/(a)\1/i, "aA"), ex(/\1(a)/, "aa"));

// What the pieces match: dot, anchors, boundaries and classes, with and without flags.
console.log(show("a\nb\rc\u2028d".match(/./g)), show("a\nb".match(/a.b/s)), show("a\nb".match(/a.b/)));
console.log(show("one\ntwo\r\nthree".match(/^\w+$/gm)), show("x\n".match(/x$/)), show("ab\ncd".match(/^c/)));
console.log(show("é a_b 9".match(/\w+/g)), show("é".match(/\bé\b/)), show("a1 b2".match(/\b\w/g)), show("ab".match(/\B./g)));
console.log(show("\u00a0\ufeff\u0085 \t".match(/\s/g).map((c) => c.charCodeAt(0))), show("٣3".match(/\d/g)));
console.log(show("aBc".match(/[a-z]+/gi)), show("ÀÉ".match(/[à-é]+/i)), show("K".match(/k/i)), show("ſ".match(/s/i)));
console.log(show("a-b]c^".match(/[\]^-]/g)), show("abc".match(/[^]/g)), "x".match(/[]/), show("a1_".match(/[\W\d]/g)));
console.log(show("abc".match(/(?<=a)b/)), show("abc".match(/(?<!a)c/)), show("price: $42".match(/(?<=\$)\d+/)));
console.log(show("aaa".match(/a*?/)), show("aaa".match(/a{2}/)), show("aaaa".match(/a{1,3}?/g)), show("xyz".match(/(?=y)/)));

// The u flag: code points.
console.log(esc("😀a".match(/./g)), esc("😀a".match(/./gu)), esc("😀".match(/^.$/u)), esc("😀".match(/^.$/)));
console.log(esc("a😀b".split(/(?:)/u)), esc("a😀b".split("")), show("\u{1F600}".match(/\u{1F600}/u)), show("x😀".match(/[😀x]/gu)));
console.log(esc("😀".match(/\uD83D/u)), esc("😀".match(/\uD83D/)), show("Ab1".match(/\p{Lu}/u)), show("Ab1".match(/\P{L}/gu)));
console.log(show("𝒜x".match(/\p{L}/gu)), show("€$".match(/\p{Sc}/gu)), show("π".match(/\p{General_Category=Ll}/u)));
console.log(show("\\p{L}".match(/\p{L}/)));
console.log(esc("a😀".replace(/(?:)/gu, "-")), esc("a😀".replace(/(?:)/g, "-")));

// match, matchAll, search.
console.log(show("a1b22c333".match(/\d+/g)), show("abc".match(/x/g)), show("abc".match(/b/)), show("a.c".match(".")));
console.log(show([..."a1b22".matchAll(/(\d)(\d)?/g)].map((r) => [r[0], r[1], r[2], r.index])));
console.log(attempt(() => "a".matchAll(/a/)), show([..."aaa".matchAll("a")].length), Object.prototype.toString.call("".matchAll(/x/g)));
const it = "x1x2".matchAll(/x(\d)/g);
console.log(show(it.next().value[1]), show(it.next().value[1]), show(it.next()), show(it.next()));
console.log("abcabc".search(/c/), "abc".search(/z/), "a.c".search("."), "aXb".search(/x/i));
const sticky = /b/g;
sticky.lastIndex = 2;
console.log("abcb".search(sticky), sticky.lastIndex);

// replace with templates and functions.
console.log("John Smith".replace(/(\w+)\s(\w+)/, "$2, $1"), "aaa".replace(/a/g, "b"), "aaa".replace(/a/, "b"));
console.log("x".replace(/x/, "$$ $& $` $' $0 $1 $10 $<n>"), "abc".replace(/(b)/, "[$1$2$01]"), "abc".replace(/b/, "$"));
console.log("2024-05".replace(/(?<y>\d+)-(?<m>\d+)/, "$<m>/$<y> $<none>|"), "ab".replace(/(?<x>a)/, "$<x"));
const twelve = /(a)(b)(c)(d)(e)(f)(g)(h)(i)(j)(k)(l)/;
console.log("abcdefghijkl".replace(twelve, "$12$11$10$1$13"), "a".replace(/(a)/, "$10"));
console.log("a1b2".replace(/\d/g, (d, i, s) => `[${d}@${i}/${s.length}]`), "ab".replace(/(?<k>a)|(z)/, (...args) => show(args)));
console.log("aaa".replace(/a*/g, "-"), "abc".replace(/(?:)/g, "-"), "abc".replace(/$/, "!"), "abc".replace(/^/g, "!"));
console.log("x-y-z".replaceAll(/-/g, "+"), attempt(() => "x".replaceAll(/x/, "y")), "a.b".replaceAll(".", "!"));
console.log("  lines  \n  two ".trim().replace(/\s*\n\s*/g, " / "), "a\n\n\nb".replace(/\n+/g, " / "));
console.log("say \"hi\", ok".replace(/"/g, '""'), /[",\r\n]/.test("a,b"), /[",\r\n]/.test("ab"), /^[0-5]$/.test("3"), /^[0-5]$/.test("33"));

// split.
console.log(show("a1b2c3".split(/\d/)), show("a1b2c3".split(/(\d)/)), show("a1b2c3".split(/\d/, 2)), show("abc".split(/(?:)/)));
console.log(show("".split(/x/)), show("".split(/(?:)/)), show("abc".split(/b*/)), show("a,b,,c".split(/,/)), show(" a  b ".split(/\s+/)));
console.log(show("aXbxc".split(/x/i)), show("abc".split(/(b)|(z)/)), show("test".split(/(?=s)/)), show("abc".split(/$/)));

// The symbols: a pattern-like object, an exec of its own, a subclass.
const fake = { [Symbol.match]: (s) => `matched ${s}`, [Symbol.replace]: (s, r) => `${s}->${r}`, [Symbol.split]: (s) => [s, s] };
fake[Symbol.search] = () => 7;
console.log("x".match(fake), "x".replace(fake, "y"), show("x".split(fake)), "x".search(fake));
console.log(attempt(() => "abc".includes(/b/)), attempt(() => "abc".startsWith(/a/)), "a/b/".endsWith("/"));
const notPattern = /b/;
notPattern[Symbol.match] = false;
console.log("a/b/".includes(notPattern), "a/b/".startsWith(notPattern));
const custom = /x/g;
let calls = 0;
custom.exec = function (s) { calls++; return calls > 2 ? null : { 0: "x", length: 1, index: calls - 1 }; };
console.log(show("xxxx".match(custom)), calls, custom.test("abc"), calls);
class Loud extends RegExp {
  exec(s) { const r = super.exec(s); if (r) r[0] = r[0].toUpperCase(); return r; }
}
console.log("a-b".replace(new Loud("[ab]", "g"), "<$&>"), new Loud("a") instanceof RegExp, show("a1a".split(new Loud("1"))));
console.log(Symbol.match.toString(), typeof Symbol.split, show(Object.getOwnPropertyNames(RegExp.prototype).filter((k) => k !== "compile").sort()));
console.log(show(/(a)(?<b>b)?/.exec("a").groups), show([..."ab".matchAll(/(?<l>[a-z])/g)].map((x) => x.groups.l)));

// A repetition of what can match nothing: the captures of a repetition that matched nothing are dropped.
for (const [pattern, flags, text] of [
  ["^(https?:\\/\\/)?([\\da-z\\.-]+)\\.([a-z\\.]{2,6})([\\/\\w \\.-]*)*\\/?$", "", "http://example.com/docs/a.html"],
  ["^(\\w+):(.*)?$", "", "a:"], ["^(\\w+)(\\s*\\w*)*$", "", "ab cd ef"], ["((?:\\w+)?,?)*", "", "a,b,c"], ["(a*)*", "", "b"], ["(a*)+", "", "b"],
  ["a(b??b*?|.+)+", "", "ab1a"], ["^((?:\\w*|\\s??b*)+?.)+\\s?", "", "1 ab"], ["(z)((a+)?(b+)?(c))*", "", "zaacbbbcac"], ["(?:(a)|b)+", "", "ab"],
  ["(?:x(a)?)*", "", "xax"], ["(?:(?=(.)+).)*", "", "abc"], ["(?=(a*))a*b\\1", "", "baaabac"], ["(a\\1b?)+", "", "aab"],
  ["b?(?:(?:a.*?|.??)+?(a)|(?:\\d*.)+.*?\\d?)", "", "a"], ["(?=.{2,}($(?:\\b|[^a]){0,2})+?(?<!(?!\\b1)[ab]|[^\\d\\s]))[a-c1]", "y", "bba\u00e9 1"],
  ["(?<=(\\d+)(\\d+))$", "", "1053"], ["(?<=\\1(.))b", "", "aab"],
])
  console.log(pattern, show(new RegExp(pattern, flags).exec(text)));
// The case table is Unicode's simple one, which i alone keeps from mapping a letter past ASCII to one in it.
for (const [pattern, text] of [["\u212a", "k"], ["k", "\u212a"], ["\u017f", "s"], ["[a-z]", "\u0130"], ["\u0130", "i"], ["\u00df", "\u1e9e"], ["\u03c3", "\u03c2"], ["\u03b8", "\u03f4"], ["\u01c4", "\u01c5"], ["\u{10400}", "\u{10428}"], ["\\W", "\u017f"], ["[^x]", "X"], ["(\u00e9)\\1", "\u00e9\u00c9"]])
  console.log(show(pattern), show(text), new RegExp(pattern, "i").test(text), new RegExp(pattern, "iu").test(text));

// Under u, no part of a pattern matches half of a surrogate pair, wherever the match comes back to; a lone half is a
// character of its own.
(() => {
  const e = "\u{1F600}";
  const twice = [".", "\\W", "\\S", "\\D", "\\P{L}", "[^a]", "[^\\s]", "[^]", "[\\s\\S]", "[^\\x00-\\x7F]", "[\\x80-\\u{10ffff}]"];
  console.log(twice.map((atom) => [new RegExp(`^${atom}{2}$`, "u").test(e), new RegExp(`^${atom}{2}$`, "u").test(e + e)].join()));
  console.log(/^.{4,}$/u.test(e + "ab"), `${e.match(/^(.)(.)$/u)}`, /[^\x00-\x7F]{2}/u.test(`a${e}b`), /^(?:.|(?<=.)\W)+$/u.exec(e)[0].length);
  console.log(/[\ud83d]/u.test(e), /[^\ud83d]/u.test(e), /[\ude00]$/u.test(e), /[\u{d000}-\u{e000}]/u.test(e), /[\ud83d]/.test(e));
  for (const text of ["\ud83d", "\ude00", "\ude00\ud83d", "\ud83d\ud83d\ude00"])
    console.log(text.match(/./gu).length, text.match(/[^a]/gu).length, text.match(/[\ud800-\udfff]/gu)?.length, /(?<=^.)$/u.test(text));
})();
