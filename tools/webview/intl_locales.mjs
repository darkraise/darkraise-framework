#!/usr/bin/env node
// The shapes of dates, times and numbers in the languages of LOCALES, from Node's ICU (Unicode CLDR):
// src/Darkraise/Scripting/Runtime/IntlLocaleData.g.cs, which IntlLocale.cs reads. A record has a line for each of
// FIELDS; a line that is "=" is that of the parent's record. Regions whose record is their parent's own are listed with it.
//
//   node tools/webview/intl_locales.mjs [--check]

import { readFileSync, writeFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { setFlagsFromString } from "node:v8";
import { runInNewContext } from "node:vm";
import { deflateRawSync } from "node:zlib";

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), "..", "..");
const OUT = join(ROOT, "src", "Darkraise", "Scripting", "Runtime", "IntlLocaleData.g.cs");

// Each with its parent, whose record it is told from.
const LOCALES = [
  ["en-GB"], ["en-AU", "en-GB"], ["en-CA", "en-GB"], ["en-IN", "en-GB"], ["en-NZ", "en-GB"], ["en-IE", "en-GB"], ["en-ZA", "en-GB"],
  ["de"], ["de-AT", "de"], ["de-CH", "de"], ["fr"], ["fr-CA", "fr"], ["fr-CH", "fr"], ["fr-BE", "fr"],
  ["es"], ["es-419", "es"], ["es-MX", "es"], ["es-AR", "es"], ["es-US", "es"], ["it"], ["it-CH", "it"], ["pt"], ["pt-PT", "pt"],
  ["nl"], ["nl-BE", "nl"], ["pl"], ["ru"], ["uk"], ["cs"], ["sk"], ["hu"], ["ro"], ["bg"], ["hr"], ["el"], ["tr"],
  ["sv"], ["da"], ["nb"], ["fi"], ["ja"], ["zh"], ["zh-TW", "zh"], ["zh-HK", "zh-TW"], ["ko"], ["vi"], ["id"], ["hi"], ["he"],
];
const FIELDS = "months|days|date patterns|time patterns|cycle and periods|joins|styles|numbers|money|symbols";
const CURRENCIES = "USD EUR GBP JPY CNY INR CAD AUD KRW VND CHF BRL MXN TWD HKD NZD ILS PHP PLN RUB TRY SEK DKK NOK CZK HUF UAH RON IDR SGD ZAR".split(" ");

// The fields of a pattern: as they were asked for, or in a form of the pattern's own.
const T = {
  weekday: "\u000e", year: "\u0010", yearFull: "\u0011", yearShort: "\u0012",
  month: "\u0013", monthName: "\u0014", month1: "\u0015", month2: "\u0016", day: "\u0017", day1: "\u0018", day2: "\u0019",
  hour: "\u001a", hour1: "\u001b", hour2: "\u001c", minute1: "\u0001", minute2: "\u0002", second1: "\u0003", second2: "\u0004",
  period: "\u0005", partOfDay: "\u0006", money: "\u0007", digits: "\u0008",
};
const WIDTHS = ["long", "short", "narrow"];
const WEEKDAYS = [undefined, "long", "short", "narrow"];
const NUMERIC = [undefined, "numeric", "2-digit"];
const MONTHS = [undefined, "numeric", "2-digit", "long", "short", "narrow"];
const index = (list, texts) => String.fromCharCode(...texts.map((text) => 0x100 + (list.includes(text) ? list.indexOf(text) : list.push(text) - 1)));
const at = (month, day, hour = 3, minute = 4, second = 7) => Date.UTC(2007, month, day, hour, minute, second);
const problems = [];

// A formatter holds megabytes that the collector does not see.
setFlagsFromString("--expose-gc");
const collect = runInNewContext("gc");
let formats = new Map();
function parts(locale, options, t) {
  const key = JSON.stringify(options);
  let format = formats.get(key);
  if (!format) formats.set(key, (format = new Intl.DateTimeFormat(locale, { timeZone: "UTC", ...options })));
  return format.formatToParts(t);
}

const valueOf = (list, type) => list.find((p) => p.type === type)?.value ?? "";

// Some of what a record says, for the regions of a language, of which there are many.
function sample(locale) {
  const date = (options) => new Intl.DateTimeFormat(locale, { timeZone: "UTC", ...options }).format(at(8, 5, 15));
  const number = (options, value) => new Intl.NumberFormat(locale, options).format(value);
  return [
    ...["short", "medium", "long", "full"].map((style) => date({ dateStyle: style, timeStyle: "short" })),
    ...Array.from({ length: 12 }, (_, m) => ["long", "short"].map((month) => new Intl.DateTimeFormat(locale, { timeZone: "UTC", month, day: "numeric" }).format(at(m, 5)))).flat(),
    date({}), date({ month: "short", day: "numeric" }), date({ month: "numeric", day: "numeric" }), date({ year: "numeric", month: "2-digit" }),
    date({ year: "2-digit", month: "2-digit", day: "2-digit" }), date({ weekday: "short", hour: "numeric" }), date({ hour: "numeric", hour12: true }),
    date({ weekday: "short", month: "short", day: "numeric" }), date({ hour: "2-digit", minute: "2-digit" }),
    number({}, -1234567.5), number({}, 1234), number({ style: "percent" }, 0.5), number({ style: "currency", currency: "EUR", currencySign: "accounting" }, -5),
    ...CURRENCIES.map((currency) => number({ style: "currency", currency }, -5)),
  ].join("\n");
}

function record(locale) {
  formats = new Map();
  collect();
  // The lists of names that its patterns take from.
  const months = [], days = [];
  function nameToken(type, options, position) {
    const isMonth = type === "month";
    const shown = Array.from({ length: isMonth ? 12 : 7 }, (_, i) => parts(locale, options, isMonth ? at(i, 5) : at(6, 1 + i))[position].value);
    return (isMonth ? T.monthName : T.weekday) + index(isMonth ? months : days, [shown.join(",")]);
  }

  // What stands for a value in a pattern.
  function dateToken(type, options, value, position) {
    if (type === "weekday" || WIDTHS.includes(options[type])) return nameToken(type, options, position);
    if (type === "month") {
      const asked = options.month === "2-digit" ? "03" : "3";
      return value === asked ? T.month : value === "3" ? T.month1 : value === "03" ? T.month2 : problems.push(`${locale}: month ${value}`) && "";
    }
    if (type === "day") {
      const asked = options.day === "2-digit" ? "05" : "5";
      return value === asked ? T.day : value === "5" ? T.day1 : value === "05" ? T.day2 : problems.push(`${locale}: day ${value}`) && "";
    }
    const asked = options.year === "2-digit" ? "07" : "2007";
    return value === asked ? T.year : value === "2007" ? T.yearFull : value === "07" ? T.yearShort : problems.push(`${locale}: ${type} ${value}`) && "";
  }
  const datePattern = (options) =>
    parts(locale, options, at(2, 5)).map((p, i) => (p.type === "literal" ? p.value : dateToken(p.type, options, p.value, i))).join("");

  const dates = [];
  const dateIndex = [];
  for (const weekday of WEEKDAYS)
    for (const year of NUMERIC)
      for (const month of MONTHS)
        for (const day of NUMERIC) dateIndex.push((weekday ?? year ?? month ?? day) ? datePattern({ weekday, year, month, day }) : "");
  const datesLine = index(dates, dateIndex);

  const periods = [3, 15].map((hour) => valueOf(parts(locale, { hour: "numeric", hour12: true }, at(2, 5, hour)), "dayPeriod"));
  const cycle = new Intl.DateTimeFormat(locale, { hour: "numeric" }).resolvedOptions().hourCycle;
  // Chinese as Taiwan writes it names the part of the day in some patterns, not its half.
  const partsOfDay = [];
  function timePattern(options) {
    return parts(locale, options, at(2, 5)).map(({ type, value }) => {
      if (type === "literal") return value;
      if (type === "dayPeriod") {
        if (value === periods[0]) return T.period;
        const day = Array.from({ length: 24 }, (_, hour) => valueOf(parts(locale, options, at(2, 5, hour)), "dayPeriod")).join(",");
        if (partsOfDay.length === 0) partsOfDay.push(day);
        if (partsOfDay[0] !== day) problems.push(`${locale}: periods ${day}`);
        return T.partOfDay;
      }
      if (type === "hour") {
        const asked = options.hour === "2-digit" ? "03" : "3";
        return value === asked ? T.hour : value === "3" ? T.hour1 : T.hour2;
      }
      if (type === "minute") return value === "04" ? T.minute2 : T.minute1;
      if (type === "second") return value === "07" ? T.second2 : T.second1;
      return problems.push(`${locale}: ${type} in a time`) && "";
    }).join("");
  }
  const times = [];
  const timeIndex = [];
  for (const hourCycle of ["h12", "h23"])
    for (const hour of NUMERIC)
      for (const minute of NUMERIC)
        for (const second of NUMERIC) timeIndex.push((hour ?? minute ?? second) ? timePattern({ hourCycle, hour, minute, second }) : "");
  const timesLine = index(times, timeIndex);

  // Between a date and a time.
  const time = { hour: "numeric", minute: "numeric" };
  function joint(options) {
    const text = parts(locale, options, at(2, 5)).map((p) => p.value).join("");
    const { hour, minute, dateStyle, timeStyle, ...date } = options;
    const [first, second] = dateStyle
      ? [{ dateStyle }, { timeStyle }].map((o) => parts(locale, o, at(2, 5)).map((p) => p.value).join(""))
      : [date, time].map((o) => parts(locale, o, at(2, 5)).map((p) => p.value).join(""));
    // Vietnamese pads the hour beside a weekday alone, which is left out.
    const both = text.replace(first, T.money).replace(second.replace(/^0/, ""), T.digits).replace("0" + T.digits, T.digits);
    if (!both.includes(T.money) || !both.includes(T.digits)) problems.push(`${locale}: ${JSON.stringify(options)} is ${text}, not ${first} and ${second}`);
    return both;
  }
  const joins = [
    joint({ year: "numeric", month: "numeric", day: "numeric", ...time }),
    joint({ year: "numeric", month: "short", day: "numeric", ...time }),
    joint({ year: "numeric", month: "long", day: "numeric", ...time }),
    joint({ weekday: "long", year: "numeric", month: "long", day: "numeric", ...time }),
    joint({ weekday: "short", ...time }),
    ...["short", "medium", "long", "full"].map((dateStyle) => joint({ dateStyle, timeStyle: "short" })),
  ];

  // A style with what it shows in the words of the other options: how wide its month is decides how a time follows.
  const styles = ["short", "medium", "long", "full"].map((dateStyle) =>
    parts(locale, { dateStyle }, at(2, 5)).map(({ type, value }, i) => {
      if (type === "literal") return value;
      if (type === "weekday" || (type === "month" && !/^\d+$/.test(value))) return nameToken(type, { dateStyle }, i);
      const forms = { month: { 3: T.month1, "03": T.month2 }, day: { 5: T.day1, "05": T.day2 }, year: { 2007: T.yearFull, "07": T.yearShort } };
      return forms[type]?.[value] ?? (problems.push(`${locale}: ${type} ${value} in dateStyle ${dateStyle}`) && "");
    }).join(""));
  const clock = ["medium", "short"].map((timeStyle) => timePattern({ timeStyle }));

  const number = (options) => new Intl.NumberFormat(locale, options);
  const numberParts = (options, value) => number(options).formatToParts(value);
  const shape = (options, value) =>
    numberParts(options, value).reduce((text, { type, value: v }) => text + (type === "currency" ? T.money : type === "integer" ? (text.endsWith(T.digits) ? "" : T.digits) : ["group", "decimal", "fraction"].includes(type) ? "" : v), "");
  const numbers = [
    valueOf(numberParts({}, 1.5), "decimal"),
    valueOf(numberParts({}, 1234567), "group"),
    valueOf(numberParts({}, 1234), "group") ? "1" : "2",
    numberParts({}, 1234567890).filter((p) => p.type === "integer").map((p) => p.value.length).at(-2) === 2 ? "2" : "3",
    // Hebrew has a mark for the direction before it.
    numberParts({}, -1).filter((p) => p.type !== "integer").map((p) => p.value).join(""),
    shape({ style: "percent" }, 0.5),
    shape({ style: "percent" }, -0.5),
    number({}).format(NaN),
    valueOf(numberParts({ style: "currency", currency: "EUR" }, 1.5), "decimal"),
    valueOf(numberParts({ style: "currency", currency: "EUR" }, 1234567), "group"),
  ];
  // With a sign, and with one of letters.
  const money = ["narrowSymbol", "code"].flatMap((currencyDisplay) =>
    [5, -5].map((v) => shape({ style: "currency", currency: "EUR", currencyDisplay }, v))
      .concat(shape({ style: "currency", currency: "EUR", currencySign: "accounting", currencyDisplay }, -5)),
  );
  const symbols = CURRENCIES.map((currency) =>
    ["symbol", "narrowSymbol"].map((currencyDisplay) => valueOf(numberParts({ style: "currency", currency, currencyDisplay }, 1), "currency")))
    .map(([a, b], i) => (a === CURRENCIES[i] ? "" : a) + (a === b ? "" : `;${b}`)).join("|");
  return [
    months.join("|"), days.join("|"), [datesLine, ...dates].join("|"), [timesLine, ...times].join("|"), [cycle, ...periods, ...partsOfDay].join("|"),
    joins.join("|"), [...styles, ...clock].join("|"), numbers.join("|"), money.join("|"), symbols,
  ];
}

const REGIONS = [];
for (let a = 65; a < 91; a++) for (let b = 65; b < 91; b++) REGIONS.push(String.fromCharCode(a, b));

const records = new Map(LOCALES.map(([locale]) => [locale, record(locale)]));
const out = [];
for (const [locale, parent] of LOCALES) {
  const own = records.get(locale);
  if (own.some((line) => /\n|"/.test(line))) problems.push(`${locale}: a line or a quote in its texts`);
  const above = parent && records.get(parent);
  const lines = own.map((line, i) => (above && above[i] === line ? "=" : line));
  const same = [];
  if (!locale.includes("-")) {
    const supported = Intl.DateTimeFormat.supportedLocalesOf(REGIONS.map((r) => `${locale}-${r}`)).filter((tag) => !records.has(tag));
    const wanted = sample(locale);
    for (const tag of supported) {
      if (sample(tag) === wanted) same.push(tag.split("-").at(-1));
      collect();
    }
  }
  out.push([locale, parent ?? "", same.join(" "), lines]);
}
if (problems.length > 0) {
  console.error([...new Set(problems)].join("\n"));
  process.exitCode = 1;
}

const text = out.map(([locale, parent, same, lines]) => [locale, parent, same, ...lines].join("\n")).join("\u001e");
const packed = deflateRawSync(Buffer.from(text), { level: 9 });
const source = `// <auto-generated>
// Written by tools/webview/intl_locales.mjs from Node ${process.version}'s ICU ${process.versions.icu}, whose data is that of the
// Unicode CLDR ${process.versions.cldr} (Unicode License v3, THIRD-PARTY-NOTICES.md); do not edit.
// </auto-generated>

namespace Darkraise.Scripting.Runtime;

// The records of ${out.length} locales, with U+001E between them: a locale, its parent, the regions whose record is the
// same, and its lines, "=" for the parent's own: ${FIELDS.split("|").join(", ")}.
internal static class IntlLocaleData
{
    public const int Length = ${Buffer.byteLength(text)};

    public static readonly string[] Currencies = [${CURRENCIES.map((c) => `"${c}"`).join(", ")}];

    // Deflated, in base64.
    public static ReadOnlySpan<byte> Packed =>
        "${packed.toString("base64")}"u8;
}
`;
if (process.argv.includes("--check")) {
  if (readFileSync(OUT, "utf8") !== source) {
    console.error(`${OUT} is not what the generator writes`);
    process.exitCode = 1;
  }
} else writeFileSync(OUT, source);
console.log(`${out.length} locales, ${Buffer.byteLength(text)} bytes, ${packed.length} packed`);
