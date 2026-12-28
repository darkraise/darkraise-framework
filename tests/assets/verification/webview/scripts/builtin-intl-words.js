const plural = new Intl.PluralRules("en-US");
const ordinal = new Intl.PluralRules("en-US", { type: "ordinal" });
const suffix = { one: "st", two: "nd", few: "rd", other: "th" };
console.log([0, 1, 2, 1.5, -1, NaN, Infinity, "1", 1e21].map((n) => plural.select(n)).join());
console.log([0, 1, 2, 3, 4, 10, 11, 12, 13, 14, 21, 22, 23, 101, 111, 112, 113, 1001, 1.5, -1, -2, 1e21].map((n) => n + suffix[ordinal.select(n)]).join(" "));
console.log([1, 1.2, 0.6].map((n) => new Intl.PluralRules("en-US", { maximumFractionDigits: 0 }).select(n) + new Intl.PluralRules("en-US", { minimumFractionDigits: 1 }).select(n)).join());
console.log(JSON.stringify(plural.resolvedOptions()));
console.log(JSON.stringify(new Intl.PluralRules("en-US", { type: "ordinal", maximumSignificantDigits: 3 }).resolvedOptions()));
console.log(plural.selectRange(0, 1), plural.selectRange(1, 2), ordinal.selectRange(1, 3), attempt(() => plural.selectRange(1)));
console.log(attempt(() => Intl.PluralRules()), attempt(() => new Intl.PluralRules("en", { type: "x" })), attempt(() => new Intl.PluralRules("en", null)));

const units = ["second", "minute", "hour", "day", "week", "month", "quarter", "year"];
for (const numeric of ["always", "auto"])
  for (const style of ["long", "short", "narrow"]) {
    const format = new Intl.RelativeTimeFormat("en-US", { numeric, style });
    for (const unit of units) console.log(numeric, style, [-1234.567, -2, -1, -0, 0, 1, 1.5, 2].map((n) => format.format(n, unit)).join(" | "));
  }
const relative = new Intl.RelativeTimeFormat("en-US", { numeric: "auto" });
console.log(JSON.stringify([relative.formatToParts(-1234.5, "days"), relative.formatToParts(1, "day"), relative.formatToParts(3, "hours")]));
console.log(JSON.stringify(relative.resolvedOptions()), units.map((unit) => relative.format("3", unit + "s")).join());
console.log(attempt(() => relative.format(1, "foo")), attempt(() => relative.format(Infinity, "day")), attempt(() => relative.format(1)), attempt(() => relative.formatToParts(1, "dayss")));
console.log(attempt(() => new Intl.RelativeTimeFormat("en", { style: "x" })), attempt(() => new Intl.RelativeTimeFormat("en", { numeric: "x" })), attempt(() => Intl.RelativeTimeFormat()));

for (const type of ["conjunction", "disjunction", "unit"])
  for (const style of ["long", "short", "narrow"]) {
    const format = new Intl.ListFormat("en-US", { type, style });
    console.log(type, style, [[], ["a"], ["a", "b"], ["a", "b", "c"], ["a", "b", "c", "d"]].map((list) => format.format(list)).join(" | "));
  }
const list = new Intl.ListFormat("en-US");
console.log(JSON.stringify([list.formatToParts(["a", "b", "c"]), list.formatToParts([])]), JSON.stringify(list.resolvedOptions()));
console.log(list.format(new Set(["x", "y"])), list.format("abc"), "[" + list.format() + "]");
console.log(attempt(() => list.format([1])), attempt(() => list.format(5)), attempt(() => new Intl.ListFormat("en", { type: "x" })), attempt(() => new Intl.ListFormat("en", 5)), attempt(() => Intl.ListFormat()));

const names = ["item 10", "Item 9", "item 9", "résumé", "resume", "Zebra", "apple", "éclair", "item 1"];
for (const o of [{}, { numeric: true }, { sensitivity: "base" }, { numeric: true, caseFirst: "upper" }])
  console.log(show(o), [...names].sort(new Intl.Collator("en-US", o).compare).join());
for (const sensitivity of ["base", "accent", "case", "variant"]) {
  const { compare } = new Intl.Collator("en-US", { sensitivity });
  console.log(sensitivity, compare("a", "á"), compare("a", "A"), compare("a", "b"), compare("a", "a"));
}
const collator = Intl.Collator();
console.log(collator.compare === collator.compare, collator.compare.length, collator.compare.name === "", collator.compare(), collator.compare(undefined, "undefined"), Object.prototype.toString.call(collator));
console.log(JSON.stringify(collator.resolvedOptions()), JSON.stringify(new Intl.Collator("en-US", { numeric: true, sensitivity: "base", caseFirst: "upper", usage: "search" }).resolvedOptions()));
console.log(attempt(() => new Intl.Collator("en", { sensitivity: "x" })), attempt(() => new Intl.Collator("en", null)), attempt(() => "a".localeCompare("b", "en", { usage: "x" })));
for (const name of ["PluralRules", "RelativeTimeFormat", "ListFormat", "Collator"])
  console.log(name, Intl[name].length, Intl[name].name, Object.prototype.toString.call(new Intl[name]()), Object.getOwnPropertyNames(Intl[name].prototype).sort().join());
const near = new Intl.RelativeTimeFormat("en", { numeric: "auto" });
console.log([0.004, -0.004, 0.996, -1.004, 1.005, 0.99].map((v) => near.format(v, "day")).join(" | "));
