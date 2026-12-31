// Dates, times, numbers and plural forms in the languages the engine knows.
const day = new Date(Date.UTC(2007, 2, 5, 15, 4, 7, 89));
const later = new Date(Date.UTC(2026, 11, 31, 0, 30));
const at = (options) => ({ timeZone: "UTC", ...options });
const dates = [
  {},
  { month: "long", day: "numeric" },
  { month: "long", year: "numeric" },
  { month: "short", day: "2-digit", year: "numeric" },
  { month: "2-digit", day: "2-digit", year: "numeric" },
  { weekday: "long" },
  { weekday: "short", month: "short", day: "numeric" },
  { month: "long" },
  { hour: "numeric" },
  { hour: "numeric", minute: "2-digit" },
  { hour: "2-digit", minute: "2-digit", second: "2-digit" },
  { hour: "numeric", minute: "2-digit", hour12: true },
  { hour: "numeric", minute: "2-digit", hour12: false },
  { year: "numeric", month: "short", day: "numeric", hour: "2-digit", minute: "2-digit" },
  { dateStyle: "short" },
  { dateStyle: "medium", timeStyle: "short" },
  { dateStyle: "long" },
  { dateStyle: "full", timeStyle: "medium" },
];
const numbers = [
  [1234567.891, {}],
  [-1234.5, {}],
  [1234, { useGrouping: "always" }],
  [0.256, { style: "percent", maximumFractionDigits: 1 }],
  [-1234.5, { style: "currency", currency: "EUR" }],
  [1234.5, { style: "currency", currency: "USD" }],
  [99, { style: "currency", currency: "JPY" }],
  [12, { style: "currency", currency: "CHF", currencyDisplay: "code" }],
  [-5, { style: "currency", currency: "GBP", currencySign: "accounting" }],
  [5, { signDisplay: "always" }],
];
for (const locale of (
  "en-GB en-AU en-CA en-IN en-NZ en-IE en-ZA de de-AT de-CH fr fr-CA fr-CH fr-BE es es-419 es-MX es-AR es-US it it-CH pt pt-PT nl nl-BE "
  + "pl ru uk cs sk hu ro bg hr el tr sv da nb fi ja zh zh-TW zh-HK ko vi id hi he en-US"
).split(" ")) {
  console.log("#", locale, new Intl.DateTimeFormat(locale).resolvedOptions().locale, new Intl.NumberFormat(locale).resolvedOptions().locale);
  console.log(dates.map((options) => new Intl.DateTimeFormat(locale, at(options)).format(day)).join(" | "));
  console.log(dates.slice(0, 8).map((options) => later.toLocaleDateString(locale, at(options))).join(" | "));
  console.log(later.toLocaleString(locale, at()), "|", later.toLocaleTimeString(locale, at()));
  console.log(numbers.map(([value, options]) => value.toLocaleString(locale, options)).join(" | "));
}
const parts = (list) => list.map(({ type, value }) => `${type}:${value}`).join();
for (const locale of ["de", "ja", "sv-SE", "ko"])
  console.log(parts(new Intl.DateTimeFormat(locale, at({ dateStyle: "full", timeStyle: "short" })).formatToParts(day)));
for (const [locale, value, options] of [
  ["de", -1234567.5, {}],
  ["en-IN", 1234567.5, {}],
  ["fr", 1234.5, { style: "currency", currency: "EUR" }],
  ["en-US", -1234.5, { style: "currency", currency: "USD" }],
  ["en-US", 0.5, { style: "percent" }],
  ["en-US", 12345, { notation: "compact" }],
  ["en-US", NaN, {}],
])
  console.log(parts(new Intl.NumberFormat(locale, options).formatToParts(value)));

const samples = [0, 1, 2, 3, 4, 5, 6, 8, 11, 12, 13, 14, 19, 20, 21, 22, 25, 80, 100, 101, 102, 111, 112, 121, 800, 1000, 1000000, 2000000, 0.1, 0.5, 1.1, 1.5, 2.3, 5.21];
for (const locale of "en de nl sv fi da nb it es pt pt-PT fr pl ru uk cs sk hu ro bg hr el tr ja zh ko vi id hi he".split(" "))
  for (const type of ["cardinal", "ordinal"]) {
    const rules = new Intl.PluralRules(locale, { type });
    console.log(locale, type, rules.resolvedOptions().locale, rules.resolvedOptions().pluralCategories.join(), samples.map((n) => rules.select(n)[0]).join(""));
  }

console.log(Intl.getCanonicalLocales(["EN-us", "zh-hant-tw", "en-US", "de-de-u-CO-phonebk", "iw"]).join());
for (const [tag, options] of [["en-Latn-us-u-hc-h23"], ["sr-cyrl"], ["ja", { calendar: "japanese", numeric: true }], ["en", { region: "gb", hourCycle: "h12" }]]) {
  const locale = new Intl.Locale(tag, options);
  console.log(String(locale), locale.baseName, locale.language, locale.script, locale.region, locale.hourCycle, locale.numeric, locale.calendar);
}
console.log(new Intl.NumberFormat(new Intl.Locale("de")).format(1.5), Intl.DateTimeFormat.supportedLocalesOf(["de-DE", "xx", "ja"]).join());
console.log(new Intl.DateTimeFormat(["xx", "de"], at({ month: "long" })).format(day));
for (const bad of [() => new Intl.Locale(), () => new Intl.Locale("a_b"), () => Intl.Locale("de"), () => Intl.getCanonicalLocales("x")])
  try {
    bad();
  } catch (e) {
    console.log(e.name);
  }
for (const [locale, options, value] of [["en-US", { style: "currency", currency: "CHF" }, -5], ["de-CH", { style: "currency", currency: "JPY", currencyDisplay: "code" }, 5], ["en-US", { style: "currency", currency: "USD", notation: "compact" }, 12345], ["ja", { style: "currency", currency: "PLN" }, NaN]])
  console.log(new Intl.NumberFormat(locale, options).formatToParts(value).map((part) => `${part.type}:${escape(part.value)}`).join());
console.log(new Intl.NumberFormat("tr-TR").resolvedOptions().locale, new Intl.DateTimeFormat("tr-TR").resolvedOptions().locale, (1234.5).toLocaleString("tr-TR"));
console.log(escape([["ja", "PLN"], ["en-GB", "CHF"], ["de", "PLN"], ["nl", "PLN"]].map(([locale, currency]) => [NaN, -Infinity, 5].map((v) => new Intl.NumberFormat(locale, { style: "currency", currency }).format(v))).join()));
