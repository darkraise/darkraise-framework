// Intl.NumberFormat and Number.prototype.toLocaleString in en-US.
const values = [0, -0, 1, -1, 0.5, 1.005, 2.5, -2.5, 1234.5678, -1234.5678, 999.9995, 1e21, 123456789.123, 0.000123, 5e-324, 1.7976931348623157e308, NaN, Infinity, -Infinity];
const fmt2 = (o) => values.map((v) => new Intl.NumberFormat("en-US", o).format(v)).join(" | ");
console.log(fmt2(undefined));
console.log(values.map((v) => v.toLocaleString()).join(" | "));
const options = [
  { maximumFractionDigits: 0 }, { minimumFractionDigits: 2 }, { minimumFractionDigits: 2, maximumFractionDigits: 2 },
  { maximumFractionDigits: 1 }, { minimumIntegerDigits: 3 }, { maximumSignificantDigits: 3 }, { minimumSignificantDigits: 5 },
  { minimumSignificantDigits: 2, maximumSignificantDigits: 4 }, { useGrouping: false }, { useGrouping: "min2" },
  { style: "percent" }, { style: "percent", maximumFractionDigits: 1 }, { style: "currency", currency: "USD" },
  { style: "currency", currency: "EUR" }, { style: "currency", currency: "JPY" }, { style: "currency", currency: "GBP", currencyDisplay: "code" },
  { style: "currency", currency: "USD", currencySign: "accounting" }, { style: "currency", currency: "usd", currencyDisplay: "name" },
  { style: "currency", currency: "CAD", currencyDisplay: "narrowSymbol" }, { style: "currency", currency: "USD", maximumFractionDigits: 0 },
  { notation: "compact" }, { notation: "compact", compactDisplay: "long" }, { notation: "compact", maximumFractionDigits: 2 },
  { notation: "scientific" }, { notation: "engineering" }, { notation: "scientific", maximumFractionDigits: 1 },
  { signDisplay: "always" }, { signDisplay: "exceptZero" }, { signDisplay: "never" }, { signDisplay: "negative" },
  { style: "percent", signDisplay: "exceptZero" }, { style: "currency", currency: "USD", signDisplay: "always" },
];
for (const o of options) console.log(show(o), "=>", fmt2(o));
const compact = [0, 999, 1000, 1234, 9999, 12345, 99999, 123456, 999499, 999999, 1234567, 1.5e9, 2.5e12, 3e15, 0.5, 12.34, -1500];
console.log(compact.map((v) => new Intl.NumberFormat("en", { notation: "compact" }).format(v)).join(" | "));
console.log(compact.map((v) => v.toLocaleString("en-US", { notation: "compact", compactDisplay: "long" })).join(" | "));
console.log([1, 12, 123, 1234, 0.001234, 999999].map((v) => v.toLocaleString(undefined, { notation: "engineering" })).join(" | "));

// The object itself.
const nf = new Intl.NumberFormat("en-US", { style: "currency", currency: "USD" });
const ro = nf.resolvedOptions();
console.log(ro.locale, ro.style, ro.currency, ro.minimumFractionDigits, ro.maximumFractionDigits, ro.useGrouping, ro.notation, ro.signDisplay);
console.log(typeof nf.format, nf.format === nf.format, ["1", 2, "3.5"].map(nf.format).join(" "), nf.format("12"), nf.format());
console.log(Intl.NumberFormat("en").format(1234), Object.prototype.toString.call(nf), Object.prototype.toString.call(Intl), typeof Intl);
console.log(Intl.NumberFormat.supportedLocalesOf(["en-US", "en"]).join(), Intl.NumberFormat.length);
console.log(new Intl.NumberFormat().resolvedOptions().maximumFractionDigits, new Intl.NumberFormat(undefined, { style: "percent" }).resolvedOptions().maximumFractionDigits);
for (const bad of [{ style: "currency" }, { currency: "US" }, { maximumFractionDigits: 101 }, { minimumFractionDigits: 3, maximumFractionDigits: 1 }, { style: "x" }, { maximumSignificantDigits: 0 }])
  console.log(show(bad), attempt(() => new Intl.NumberFormat("en-US", bad)));
console.log(attempt(() => new Intl.NumberFormat("not a locale!")), attempt(() => Intl.NumberFormat.prototype.format));
console.log((1234.5).toLocaleString("en-US", { style: "currency", currency: "USD" }), (0.256).toLocaleString("en-US", { style: "percent", minimumFractionDigits: 1 }));
console.log((12.5).toLocaleString(["en-US"], { maximumFractionDigits: 0 }), (13.5).toLocaleString("en-US", { maximumFractionDigits: 0 }), [1234.5, 2].toLocaleString());
for (const roundingMode of ["ceil", "floor", "expand", "trunc", "halfCeil", "halfFloor", "halfExpand", "halfTrunc", "halfEven"])
  console.log(roundingMode, [2.5, -2.5, 1.21, -1.29, 3.5].map((x) => x.toLocaleString("en-US", { maximumFractionDigits: x === 1.21 || x === -1.29 ? 1 : 0, roundingMode })).join(" "));
for (const o of [{ trailingZeroDisplay: "stripIfInteger", minimumFractionDigits: 2 }, { roundingPriority: "morePrecision", maximumFractionDigits: 1, maximumSignificantDigits: 3 }, { roundingPriority: "lessPrecision", maximumFractionDigits: 1, maximumSignificantDigits: 3 }, { notation: "compact", minimumFractionDigits: 1 }, { notation: "compact" }, { notation: "scientific", style: "currency", currency: "USD" }])
  console.log(show(o), [5, 1234.5678, 0.0512].map((x) => x.toLocaleString("en-US", o)).join(" "));
console.log(JSON.stringify(new Intl.NumberFormat("en-US", { notation: "compact" }).resolvedOptions()));
console.log(attempt(() => new Intl.NumberFormat("en-US", { roundingMode: "up" })), attempt(() => new Intl.NumberFormat("en-US-US")));

// The exponent and the unit come from the digits the value has, not from the zeros written before them.
for (const minimumIntegerDigits of [2, 4])
  for (const x of [0, 1.5, 12.345, 999.96, -1234.5678, 1500, 999999, 1e15, 0.00012]) {
    const text = (options) => x.toLocaleString("en-US", { minimumIntegerDigits, ...options });
    console.log(text({ notation: "scientific" }), text({ notation: "engineering" }), text({ notation: "compact" }));
    console.log(text({ notation: "compact", minimumSignificantDigits: 4 }), text({ notation: "compact", useGrouping: "auto" }));
  }
