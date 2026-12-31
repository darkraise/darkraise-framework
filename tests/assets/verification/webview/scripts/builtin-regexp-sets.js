// Property escapes, the flags d and v, modifiers and names that alternatives share.

const all = (pattern, text) => (text.match(new RegExp(pattern.source, pattern.flags + "g")) ?? []).join(" ");
const text = "Aéß Ωж かナ漢 ٣ 5½ _-! \t€ 😀☎ 🇫🇷 𝒜 \u0301 \uD800";
const esc = (value) => JSON.stringify(value);

for (const name of [
  "L", "Lu", "LC", "Cased_Letter", "C", "Cn", "Cs", "Cc", "Other", "punct", "digit", "cntrl", "Combining_Mark", "gc=Nd", "General_Category=S",
  "Script=Latin", "sc=Grek", "Script=Cyrillic", "Script=Han", "sc=Hira", "sc=Kana", "Script=Common", "scx=Han", "Script_Extensions=Hira",
  "Script=Zinh", "sc=Qaai", "Script=Zzzz", "Any", "ASCII", "Assigned", "Alphabetic", "Alpha", "ID_Start", "IDC", "XIDS", "Uppercase",
  "Lowercase", "Lower", "White_Space", "space", "Emoji", "Emoji_Presentation", "EPres", "Extended_Pictographic", "Regional_Indicator",
  "Emoji_Modifier_Base", "Emoji_Component", "Ideographic", "Unified_Ideograph", "Hex_Digit", "ASCII_Hex_Digit", "Math", "Dash",
  "Quotation_Mark", "Diacritic", "Cased", "Case_Ignorable", "Changes_When_Lowercased", "CWU", "Bidi_Mirrored", "Default_Ignorable_Code_Point",
  "Grapheme_Extend", "Noncharacter_Code_Point", "Pattern_Syntax", "Variation_Selector", "Join_Control",
]) {
  const inside = new RegExp(`\\p{${name}}`, "u");
  const outside = new RegExp(`\\P{${name}}`, "u");
  const pair = [...text].map((c) => (inside.test(c) ? 1 : 0) + (outside.test(c) ? 2 : 0)).join("");
  console.log(name, pair, new RegExp(`^[^\\p{${name}}]$`, "u").test("A"), new RegExp(`^[x\\p{${name}}]$`, "iu").test("a"));
}

for (const name of ["Latin", "Script", "Script=Klingon", "sc=latin", "Script=", "gc=Alphabetic", "Alpha=Y", "alphabetic", "Hyphen", "Other_Alphabetic",
  "InBasicLatin", "Block=Han", "Katakana_Or_Hiragana", "sc=Hrkt", "", " L", "__proto__", "constructor", "RGI_Emoji"]) {
  try {
    new RegExp(`\\p{${name}}`, "u");
    console.log(name, "taken");
  } catch (error) {
    console.log(name, error.name);
  }
}

// \p under i: the set's letters match their other cases, and \P is every other one's.
console.log(all(/\p{Lu}/iu, "aB1"), all(/\P{Lu}/iu, "aB1"), all(/[^\P{Lu}]/iu, "aB1"), all(/[^\P{Lu}]/iv, "aB1"), all(/\P{Lu}/iv, "aB1"));
console.log(all(/^\p{Script=Latin}+$/u, "straße"), /^[\p{L}\p{M}\p{Nd}'-]+$/u.test("O'Brien-Müller3"), "a b".replace(/\P{Alpha}/gu, "_"));

// d
const dated = /(?<year>\d+)-(\d+)?(x)?/d.exec("on 2024-07");
console.log(dated.indices.map((place) => (place ? place.join() : "none")).join(" "), dated.indices.groups.year.join(), Object.keys(dated).join());
console.log(/a(b)?/dg.flags, /a/d.hasIndices, /a/.hasIndices, /a/.exec("a").indices, Object.getPrototypeOf(dated.indices.groups));
console.log([..."abab".matchAll(/a(b)/dg)].map((m) => m.indices[1].join()).join(" "), /a/d.exec("a").indices.groups);

// v
const sets = [
  /[\p{L}--[a-z]]/v, /[\p{L}&&\p{ASCII}]/v, /[[a-z]--[aeiou]--[xyz]]/v, /[\w--\d]/v, /[^\w--\d]/v, /[[a-c][x-z]]/v, /[a-c\q{de|f|}]/v,
  /[\q{ab|a|abc}]/v, /[\q{ab|cd}--\q{ab}]/v, /[\q{ab|c}&&[a-z]]/v, /[\p{Emoji}--\p{ASCII}]/v, /[\p{sc=Greek}\p{sc=Cyrl}]/v, /[\-\&\!]/v,
  /[]/v, /[^]/v, /[\d\s]/v, /[a\]b]/v, /[^\p{L}]/v, /[\W]/v, /[[a-z]&&\w&&[^aeiou]]/v,
];
for (const set of sets) console.log(String(set), esc(all(set, "abcde fxyz 5É& жπ-!😀]")), set.unicodeSets, set.unicode);
console.log(all(/[\q{ab}--\q{AB}]/iv, "ab AB"), all(/[\q{AB}]/iv, "ab Ab"), all(/[[a-z]--b]/iv, "aAbB"), all(/[^b]/iv, "aAbB"), all(/[[a-z]--[^\P{Lu}]]/v, "aAbB"));
console.log("😀x".match(/^.$/v), "😀".match(/^.$/v)?.length, "a😀b".split(/[\p{Emoji_Presentation}]/v).join(), "\u212A".match(/[k]/iv)?.length);
for (const source of ["[a--b&&c]", "[a&&b--c]", "[(]", "[a-]", "[-a]", "[a-z--]", "[&&]", "[a&&&b]", "[!!]", "[^\\q{ab}]", "[a|b]", "[{}]", "[[a]", "\\p{RGI_Emoji", "[b-a]",
  "[\\d-z]", "[a--b-c]", "]", "[\\q{a]", "[a/]", "[\\-]", "[^\\q{a}]", "[_^^]", "[a^b]"]) {
  try {
    new RegExp(source, "v");
    console.log(source, "taken");
  } catch (error) {
    console.log(source, error.name);
  }
}
for (const flags of ["uv", "dd", "vv", "dgimsvy", "dgimsuy", "x", "gd"]) {
  try {
    console.log(flags, new RegExp("a", flags).flags);
  } catch (error) {
    console.log(flags, error.message);
  }
}

// Modifiers
console.log(all(/a(?i:b)c/, "abc aBc aBC"), all(/(?i:a(?-i:b))c/, "abc Abc aBc AbC"), all(/(?-i:a)b/i, "ab aB Ab"), esc(all(/(?s:.)./, "a\nb\n\n")));
console.log(esc(all(/(?m:^a$)|b$/, "a\na\nb\nb")), all(/(?ims-:^a.b$)/, "x\nA\nB"), all(/(?i:[a-c]\w\b)/, "Bx cY dz"), all(/(a)(?i:\1)/, "aA aa AA"));
console.log(all(/(?i:\p{Lu})x/u, "ax Ax aX"), all(/(?i:é|k)\1?/, "É K \u212A".normalize()), /(?i:a)b/.flags);
for (const source of ["(?-:a)", "(?i-:a)", "(?-i:a)", "(?ii:a)", "(?i-i:a)", "(?g:a)", "(?i)", "(?i", "(?i-s-m:a)", "(?I:a)", "(?:a)"]) {
  try {
    new RegExp(source);
    console.log(source, "taken");
  } catch (error) {
    console.log(source, error.name);
  }
}

// The same name in alternatives
const day = /(?<year>\d{4})-(?<month>\d\d)|(?<month>\d\d)\/(?<year>\d{4})/;
console.log(esc(day.exec("2024-07").groups), esc(day.exec("07/2024").groups), "07/2024".replace(day, "$<year>.$<month>"));
console.log(all(/(?:(?<q>')|(?<q>")).*?\k<q>/, `'a"' "b'"`), all(/(?:(?:(?<a>x)|(?<a>y))\k<a>)+/, "xxyy xy yyx"), all(/\k<a>(?:(?<a>x)|(?<a>y)|z)/, "xz"));
for (const source of ["(?<a>x)(?<a>y)", "(?:(?<a>x)|(?<b>y))(?<a>z)", "(?<a>x)|(?<a>y)", "(?<a>(?<a>x))", "(?<a>x)(?:(?<a>y)|z)", "(?:(?<a>x)|(?<a>y))|(?<a>z)", "(?<a>x)|y|(?<b>x)(?<a>y)"]) {
  try {
    new RegExp(source);
    console.log(source, "taken");
  } catch (error) {
    console.log(source, error.name);
  }
}

// The two meanings of a dot in one pattern
console.log(esc(all(/a.(?s:.)+/iu, "a b\nA")), esc(all(/(?s:.).(?s:.)/iu, "\na\n")), esc(all(/(?-s:.)(?:.)/isu, "a\nb\n\n")));
// A negated class whose form could have strings
for (const source of ["[^[\\q{ab}--\\q{ab}]]", "[^\\q{ab}&&\\q{cd}]", "[^\\q{ab}&&a]", "[^a--\\q{ab}]", "[^\\q{a|b}]", "[^\\q{}]"]) {
  try {
    new RegExp(source, "v");
    console.log(source, "taken");
  } catch (error) {
    console.log(source, error.name);
  }
}
