const day = new Date(Date.UTC(2024, 2, 5, 15, 7, 9, 45));
const midnight = new Date(Date.UTC(2024, 2, 5, 0, 7));
const utc = (o) => new Intl.DateTimeFormat("en-US", { timeZone: "UTC", ...o });
const spaces = (text) => text.replace(/\u202f/g, "~").replace(/\u2009/g, "_");
const parts = (list) => list.map((p) => (p.source ? p.source[0] + "." : "") + p.type + "=" + spaces(p.value)).join("|");

const options = [
  {}, { dateStyle: "full" }, { dateStyle: "long" }, { dateStyle: "medium" }, { dateStyle: "short" },
  { timeStyle: "full" }, { timeStyle: "long" }, { timeStyle: "medium" }, { timeStyle: "short" },
  { dateStyle: "long", timeStyle: "short" }, { dateStyle: "medium", timeStyle: "medium" }, { dateStyle: "short", timeStyle: "short", hour12: false },
  { weekday: "long" }, { weekday: "short", month: "short", day: "numeric" }, { weekday: "long", year: "numeric", month: "long", day: "numeric" },
  { weekday: "narrow", month: "numeric", day: "numeric" }, { weekday: "short", day: "2-digit" }, { month: "long", weekday: "narrow" },
  { month: "long", year: "numeric" }, { month: "short", day: "2-digit", year: "2-digit" }, { month: "2-digit", day: "2-digit", year: "numeric" },
  { month: "narrow" }, { year: "numeric" }, { day: "numeric" }, { year: "numeric", day: "numeric" }, { month: "2-digit", year: "2-digit" },
  { hour: "numeric" }, { hour: "2-digit", minute: "2-digit" }, { hour: "numeric", minute: "numeric", second: "numeric" }, { hour: "numeric", hour12: false },
  { hour: "2-digit", minute: "2-digit", hour12: false }, { minute: "numeric" }, { minute: "2-digit", second: "2-digit" }, { second: "numeric", fractionalSecondDigits: 3 },
  { hour: "numeric", minute: "2-digit", timeZoneName: "short" }, { hour: "numeric", minute: "2-digit", second: "2-digit", fractionalSecondDigits: 2 },
  { month: "long", day: "numeric", hour: "numeric", minute: "2-digit" }, { month: "short", day: "numeric", hour: "numeric", minute: "2-digit" },
  { weekday: "short", hour: "numeric" }, { timeZoneName: "short" }, { hour: "numeric", second: "numeric" },
];
for (const o of options) {
  const format = utc(o);
  console.log(show(o), "=>", format.format(day), "|", format.format(midnight), "|", parts(format.formatToParts(day)));
}
for (const hourCycle of ["h11", "h12", "h23", "h24"])
  for (const hour12 of [undefined, true, false]) {
    const format = utc({ hourCycle, hour12, hour: "numeric", minute: "2-digit" });
    const { hourCycle: cycle, hour12: twelve } = format.resolvedOptions();
    console.log(hourCycle, hour12, format.format(midnight), format.format(day), cycle, twelve, midnight.toLocaleTimeString("en-US", { timeZone: "UTC", timeStyle: "short", hourCycle, hour12 }));
  }

console.log(new Intl.DateTimeFormat("en-US").resolvedOptions().timeZone, Intl.DateTimeFormat().resolvedOptions().locale);
for (const o of [{}, { hour: "numeric" }, { hour: "2-digit", minute: "2-digit" }, { hour: "numeric", minute: "numeric", hour12: false }, { minute: "numeric" }, { minute: "numeric", second: "numeric" }, { dateStyle: "full", timeStyle: "short" }, { dateStyle: "short" }, { weekday: "short", month: "long", day: "2-digit", year: "2-digit" }, { hour: "numeric", timeZoneName: "short", fractionalSecondDigits: 2, second: "numeric", minute: "numeric" }])
  console.log(show(o), JSON.stringify(new Intl.DateTimeFormat("en-US", o).resolvedOptions()));
for (const timeZone of ["America/New_York", "asia/tokyo", "Etc/UTC", "gmt", "+05:30", "-0800", "+09"])
  console.log(timeZone, new Intl.DateTimeFormat("en-US", { timeZone }).resolvedOptions().timeZone, new Intl.DateTimeFormat("en-US", { timeZone, dateStyle: "short", timeStyle: "long" }).format(day));

const bound = utc({}).format;
console.log([0, 864e5 * 40].map(bound).join(" "), bound === bound, bound("2024"), bound.name === "", bound.length, utc({}).format(day) === utc({}).format(day.getTime()));
const f = Intl.DateTimeFormat();
console.log(f.format === f.format, Object.prototype.toString.call(f), Intl.DateTimeFormat.length, Intl.DateTimeFormat.name, f instanceof Intl.DateTimeFormat, typeof f.format());
class Mine extends Intl.DateTimeFormat {}
console.log(new Mine() instanceof Mine, new Mine("en-US", { month: "long", timeZone: "UTC" }).format(day), Intl.DateTimeFormat.supportedLocalesOf(["en-US"]).join());
for (const bad of [{ dateStyle: "short", hour: "numeric" }, { dateStyle: "x" }, { month: "x" }, { timeZone: "Nowhere/Land" }, { fractionalSecondDigits: 4 }, null])
  console.log(show(bad), attempt(() => new Intl.DateTimeFormat("en-US", bad)));
console.log(attempt(() => f.format(NaN)), attempt(() => f.format(9e15)), attempt(() => f.formatToParts("x")), attempt(() => new Intl.DateTimeFormat("no_locale")));
console.log(attempt(() => Intl.DateTimeFormat.prototype.formatToParts.call({})), attempt(() => Intl.DateTimeFormat.prototype.resolvedOptions.call(5)));

const start = new Date(Date.UTC(2024, 2, 5, 9, 7, 9, 45));
const ends = [Date.UTC(2024, 2, 5, 9, 7, 40), Date.UTC(2024, 2, 5, 9, 30), Date.UTC(2024, 2, 5, 11, 30), Date.UTC(2024, 2, 5, 15, 30), Date.UTC(2024, 2, 9, 15, 30), Date.UTC(2024, 4, 9, 15, 30), Date.UTC(2025, 4, 9, 15, 30)];
const ranges = [
  {}, { month: "short", day: "numeric" }, { month: "short", day: "numeric", year: "numeric" }, { month: "long", day: "numeric" }, { month: "long", year: "numeric" },
  { month: "short" }, { year: "numeric" }, { day: "numeric" }, { weekday: "short", month: "short", day: "numeric" }, { weekday: "long", month: "long", day: "numeric", year: "numeric" },
  { month: "numeric", day: "numeric" }, { month: "2-digit", day: "2-digit", year: "numeric" }, { month: "2-digit", year: "2-digit" }, { month: "2-digit" }, { month: "long", weekday: "long" },
  { weekday: "short" }, { weekday: "short", day: "numeric" }, { hour: "numeric" }, { hour: "2-digit", minute: "2-digit" }, { hour: "numeric", minute: "2-digit", second: "2-digit" },
  { hour: "numeric", minute: "2-digit", hour12: false }, { hour: "numeric", minute: "2-digit", timeZoneName: "short" }, { minute: "numeric" },
  { month: "short", day: "numeric", hour: "numeric", minute: "2-digit" }, { month: "long", day: "numeric", hour: "numeric", minute: "2-digit" }, { month: "short", day: "numeric", hour: "numeric", minute: "2-digit", second: "2-digit" },
  { dateStyle: "full" }, { dateStyle: "medium" }, { dateStyle: "short" }, { timeStyle: "short" }, { timeStyle: "long" }, { dateStyle: "long", timeStyle: "short" }, { dateStyle: "short", timeStyle: "long" },
];
for (const o of ranges) {
  console.log(show(o));
  for (const end of ends) console.log(" ", spaces(utc(o).formatRange(start, end)), "|", parts(utc(o).formatRangeToParts(start, end)));
}
console.log(attempt(() => f.formatRange(1)), attempt(() => f.formatRange(NaN, 1)), utc({}).formatRange(864e8, 0) === "9/27/1972\u2009\u2013\u20091/1/1970");
for (const o of [{ weekday: "short", hour: "numeric", hour12: false }, { weekday: "long", hour: "2-digit", hourCycle: "h23" }, { weekday: "short", hour: "numeric", minute: "numeric", hour12: false }, { weekday: "short", hour: "numeric" }])
  console.log(show(o), utc(o).format(0));
console.log(utc({ dateStyle: "short" }).format(-8.64e15), utc({ year: "2-digit" }).format(Date.UTC(-43, 2, 15)));
for (const o of [{ minute: "2-digit" }, { second: "2-digit" }, { minute: "numeric", second: "numeric" }, { hour: "numeric", minute: "numeric" }])
  console.log(show(o), JSON.stringify(utc(o).resolvedOptions()));
// Links of the time zone database, which V8 gives one name.
for (const timeZone of ["US/Eastern", "us/pacific", "Asia/Kolkata", "Asia/Calcutta", "Europe/Kyiv", "Asia/Kathmandu", "Japan", "GB", "EST5EDT", "Asia/Yangon", "America/Argentina/Buenos_Aires"]) {
  const zoned = new Intl.DateTimeFormat("en-US", { timeZone, dateStyle: "short", timeStyle: "full" });
  console.log(timeZone, zoned.resolvedOptions().timeZone, spaces(zoned.format(1719837296789)));
}
