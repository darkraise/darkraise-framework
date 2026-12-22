// String: the constructor, its functions and the prototype's methods without regular expressions.
"use strict";
console.log(String(), String(1.5), String(null), String(undefined), String(Symbol("s")), String([1, [2, 3]]), String({}), attempt(() => new String(Symbol())));
const boxed = new String("ab");
console.log(typeof boxed, boxed.length, boxed[1], show(Object.keys(boxed)), boxed + "c", boxed.valueOf() === "ab", boxed.toString(), attempt(() => String.prototype.toString.call(1)));
console.log(String.fromCharCode(72, 105, 65601, -1 >>> 0), String.fromCharCode(), String.fromCodePoint(128512, 97).length, attempt(() => String.fromCodePoint(-1)), attempt(() => String.fromCodePoint(1.5)), attempt(() => String.fromCodePoint(0x110000)));
console.log(String.raw({ raw: ["a\\n", "b\\t", ""] }, 1 + 1, "x"), String.raw({ raw: ["x", "y", "z"] }, 1, 2, 3), String.raw({ raw: "abc" }, "-", "+"));

// Access.
const s = "Hello, wörld 😀!";
console.log(s.length, s.at(0), s.at(-1), show(s.at(99)), s.charAt(4), show(s.charAt(-1)), s.charCodeAt(13), s.charCodeAt(99), s.codePointAt(13), s.codePointAt(14), show(s.codePointAt(99)));
console.log(s.indexOf("o"), s.indexOf("o", 5), s.indexOf(""), s.indexOf("", 99), s.lastIndexOf("o"), s.lastIndexOf("o", 5), s.lastIndexOf("o", -5), s.lastIndexOf(""), s.indexOf(), "undefined".indexOf());
console.log(s.includes("wör"), s.includes("Hello", 1), s.startsWith("ello", 1), s.startsWith(""), s.endsWith("😀!"), s.endsWith("Hello", 5), s.endsWith("H", -1), "abc".endsWith("abc", Infinity));
console.log(s.slice(7), s.slice(-3), s.slice(3, -3), show(s.slice(5, 2)), s.substring(5, 2), s.substring(-5, 2), s.substring(NaN, 3), s.substr(-3, 2), s.substr(2), show(s.substr(1, -1)));
console.log(show([..."a😀b"]), show(Array.from("x\ud800y").map((c) => c.charCodeAt(0))), "abc"[Symbol.iterator]().next().value, "ab".concat(1, null, [2]), "".concat());

// Changing.
console.log("  pad ".trim() + "|", "\t\n x \u00a0\ufeff".trimStart() + "|", "| x  ".trimEnd() + "|", String.prototype.trimLeft === String.prototype.trimStart, String.prototype.trimRight.name);
console.log("5".padStart(3, "0"), "5".padEnd(4, "ab"), "abc".padStart(2), "abc".padStart(6), "x".padStart(5, ""), "x".padEnd(3, undefined) + "|", "abc".repeat(3), show("x".repeat(0)), attempt(() => "x".repeat(-1)), attempt(() => "x".repeat(Infinity)), show("".repeat(5)));
console.log("a-b-c".split("-"), show("a-b-c".split("-", 2)), show("abc".split("")), show("abc".split()), show("abc".split(undefined, 0)), show("".split("")), show("".split("x")), show("a,b,".split(",")), show("aXXbXX".split("XX")));
console.log("a.b.c".replace(".", "!"), "a.b.c".replaceAll(".", "!"), "aaa".replaceAll("a", "$&$&"), "abc".replace("b", "[$`|$'|$$|$1|$<n>]"), "abc".replace("x", "y"), "abc".replaceAll("", "-"));
console.log("abcb".replace("b", (m, i, all) => `<${m}${i}${all}>`), "abcb".replaceAll("b", (m, i) => i), "a".replace("a", () => undefined), "aa".replace(undefined, "x"), "undefined".replace(undefined, "x"));

// Case and normalization.
console.log("Straße ﬁx ǆ ŉ ΐ".toUpperCase(), "İSTANBUL ΟΔΥΣΣΕΥΣ Σ ΑΣ.".toLowerCase(), "ÀÉÎ õü ǅ".toLowerCase(), "àéî ǆ ß".toLocaleUpperCase(), "𐐨𐐩".toUpperCase(), "ABC".toLocaleLowerCase());
const composed = "\u00e9", decomposed = "e\u0301";
console.log(composed === decomposed, composed.normalize("NFD") === decomposed, decomposed.normalize() === composed, "a\u0323\u0302".normalize().length, "\u1e69".normalize("NFD").length, "\u1100\u1161\u11a8".normalize().length, "\uac01".normalize("NFD").length);
console.log(attempt(() => "x".normalize("nfc")), "Å".normalize("NFKD").length, "abc".normalize("NFKC"), "q\u0307\u0323".normalize() === "q\u0323\u0307");
console.log("a\ud800b".isWellFormed(), "a😀".isWellFormed(), show("a\ud800b".toWellFormed()), "\udc00\ud800".toWellFormed().length);

// Comparing.
const names = ["banana", "Apple", "apple", "äpple", "Zebra", "zebra", "_under", "-dash", " space", "10", "9", "a10", "a9", "B", "b", "éclair", "eclair", "Eclair", "ß", "ss", "æ", "ae", "ø", "o", "ñ", "n", "!", "~", "$", "", "Ω", "я", "中", "😀"];
console.log(names.slice().sort((a, b) => a.localeCompare(b)).join(" "));
console.log(names.slice().sort((a, b) => a.localeCompare(b, undefined, { numeric: true })).join(" "));
console.log(names.slice().sort((a, b) => a.localeCompare(b, "en", { sensitivity: "base" }) || (a < b ? -1 : a > b ? 1 : 0)).join(" "));
for (const [a, b] of [["a", "b"], ["a", "A"], ["A", "a"], ["a", "á"], ["résumé", "resume"], ["file10", "file9"], ["", "a"], ["a", "a"], ["ae", "æ"], ["a b", "ab"], ["co-op", "coop"]])
  console.log(a.localeCompare(b), a.localeCompare(b, undefined, { sensitivity: "base" }), a.localeCompare(b, undefined, { sensitivity: "accent" }), a.localeCompare(b, undefined, { sensitivity: "case" }), a.localeCompare(b, undefined, { numeric: true }), a.localeCompare(b, undefined, { ignorePunctuation: true }));
console.log("a".localeCompare("B", undefined, { caseFirst: "upper" }), "a".localeCompare("A", undefined, { caseFirst: "upper" }), attempt(() => "a".localeCompare("b", undefined, { sensitivity: "x" })));

// Receivers and lengths.
for (const name of ["at", "charAt", "concat", "includes", "indexOf", "padStart", "repeat", "replace", "slice", "split", "trim", "toUpperCase", "localeCompare", "normalize"])
  console.log(name, String.prototype[name].length, attempt(() => String.prototype[name].call(null)), attempt(() => String.prototype[name].call(12, 1)));
console.log(String.prototype.toUpperCase.call(true), String.prototype.slice.call({ toString: () => "object" }, 1, 3), String.prototype.at.call(123, -1));
for (const [a, b, ...rest] of [
  ["a10", "a9", "en-u-kn"], ["a10", "a9", "en-u-kn-false"], ["a10", "a9", "en-u-kn-false", { numeric: true }], ["a", "A", "en-u-kf-upper"], ["a", "A", ["en-US-u-kf-upper"], { caseFirst: "false" }], ["a", "b", "en_US"], ["a", "b", [1]],
  ["co-op", "coop"], ["cote\u0301", "cot\u00e9"], ["cote\u0301x", "cot\u00e9y"], ["a\u0301\u0323", "a\u0323\u0301"], ["\u00c6b", "aeb"], ["file010", "file10", undefined, { numeric: true }], ["file2b", "file10a", undefined, { numeric: true }],
  ["x1", "x\u0301"], ["resume", "re\u0301sume\u0301", undefined, { sensitivity: "base" }], ["a.\u0301b", "ab", undefined, { ignorePunctuation: true }], ["a", "b", undefined, { sensitivity: "x" }],
])
  console.log(show([a, b, ...rest]), attempt(() => a.localeCompare(b, ...rest)));
console.log("\u00aa\u03a3".toLowerCase(), "\u1e69\u0323".normalize("NFD").length, ("a" + "\u0301\u0316".repeat(40)).normalize("NFC").lastIndexOf("\u0316"), "\u1112\u1161\u11ab".normalize("NFC").length, "\u{1d15e}".normalize("NFC").length);
