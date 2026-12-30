// Date in UTC (Node runs with TZ=UTC): construction, parsing, fields, arithmetic and the en-US formats.
const d = new Date(2024, 2, 5, 14, 7, 9, 45);
console.log(d.getTime(), d.valueOf(), +d, d.getFullYear(), d.getMonth(), d.getDate(), d.getDay(), d.getHours());
console.log(d.getMinutes(), d.getSeconds(), d.getMilliseconds(), d.getTimezoneOffset(), d.getYear(), d.getUTCHours());
console.log(d.toString());
console.log(d.toDateString(), "|", d.toTimeString(), "|", d.toUTCString(), "|", d.toISOString(), "|", d.toJSON());
console.log(String(d) === d.toString(), `${d}` === d.toString(), d + 1, d - 1, d * 1, JSON.stringify({ d }));
console.log(Date.length, Date.name, typeof Date(), typeof Date.now(), Date.now() > 1.7e12, new Date() instanceof Date);
console.log(Object.prototype.toString.call(d), typeof d[Symbol.toPrimitive], d[Symbol.toPrimitive]("number"));
console.log(attempt(() => d[Symbol.toPrimitive]("x")), attempt(() => Date.prototype.getTime.call({})));

// Construction.
for (const args of [[0], [-1], [8.64e15], [8.64e15 + 1], [NaN], [true], [null], [2024, 0], [99, 0], [100, 0], [2024, 13, 40], [2024, -1, 0, -1]])
  console.log(show(args), new Date(...args).getTime());
console.log(new Date(new Date(5)).getTime(), new Date({ valueOf: () => 7 }).getTime(), new Date({ toString: () => "2020-01-01" }).getTime());
console.log(Date.UTC(2024), Date.UTC(2024, 1, 29, 23, 59, 59, 999), Date.UTC(), Date.UTC(5, 0), Date.UTC(2024, NaN));

// Parsing: the ISO format and the common legacy forms.
const parse = [
  "2024-03-05", "2024-03", "2024", "2024-03-05T14:07", "2024-03-05T14:07:09", "2024-03-05T14:07:09.045Z",
  "2024-03-05T14:07:09.1+02:30", "2024-03-05T14:07:09-05:00", "+002024-03-05", "-000001-01-01T00:00:00Z",
  "2024-02-30", "2024-13-01", "2024-03-05T25:00", "2024-03-05T24:00", "2024-03-05T14:07:09.123456Z",
  "Tue Mar 05 2024 14:07:09 GMT+0000 (Coordinated Universal Time)", "Tue, 05 Mar 2024 14:07:09 GMT",
  "March 5, 2024", "Mar 5 2024 10:00", "5 March 2024", "2024/03/05", "3/5/2024", "3/5/24", "March 5, 2024 2:30 PM",
  "Mar 5, 2024 12:00 AM", "Dec 25, 1995 13:30 UTC", "Dec 25, 1995 13:30 +0430", "Dec 25, 1995 13:30 GMT-0800",
  "2024-03-05 14:07", "nonsense", "", "Mar 32 2024", "13/1/2024",
];
for (const s of parse) console.log(JSON.stringify(s), Date.parse(s), new Date(s).getTime() === Date.parse(s) || "differs");
for (const t of [0, 1e12, -1e12, 951782400000, 8.64e15, -8.64e15]) {
  const x = new Date(t);
  console.log(Date.parse(x.toString()) === t - (t % 1000), Date.parse(x.toUTCString()) === t - (t % 1000), Date.parse(x.toISOString()) === t);
}

// Setters: fields overflow into the next, NaN stays NaN but for setFullYear.
const s = new Date(Date.UTC(2024, 0, 31));
console.log(s.setMonth(1), s.toISOString(), s.setDate(0), s.toISOString(), s.setHours(25, 61, 61, 1001), s.toISOString());
console.log(s.setMinutes(-1), s.setSeconds(30, 500), s.setMilliseconds(-1), s.toISOString(), s.setFullYear(2000, 1, 29), s.toISOString());
console.log(s.setUTCFullYear(2001), s.toISOString(), s.setUTCMonth(11, 31), s.setUTCDate(32), s.setUTCHours(0), s.toISOString());
console.log(s.setUTCMinutes(5, 6, 7), s.setUTCSeconds(8), s.setUTCMilliseconds(9), s.toISOString(), s.setTime(86400000), s.toISOString());
const bad = new Date(NaN);
console.log(bad.setDate(1), bad.getTime(), bad.setFullYear(2020), bad.toISOString(), s.setDate(), s.getTime(), s.setTime("x"));
console.log(new Date(NaN).toString(), String(new Date(NaN)), new Date(NaN).toUTCString(), new Date(NaN).toJSON(), attempt(() => new Date(NaN).toISOString()));
console.log(new Date(NaN).getFullYear(), new Date(NaN).getTimezoneOffset(), new Date(NaN).toLocaleString(), JSON.stringify(new Date(NaN)));

// Range ends and far years.
console.log(new Date(8.64e15).toISOString(), new Date(-8.64e15).toISOString(), new Date(Date.UTC(-1, 0)).toISOString(), new Date(Date.UTC(10000, 0)).toISOString());
console.log(new Date(Date.UTC(1, 0)).getUTCFullYear(), new Date(-62198755200000).toISOString(), new Date(Date.UTC(1969, 11, 31, 23, 59, 59, 999)).getUTCDay());
for (let y = 1896; y <= 2104; y += 13) console.log(y, new Date(Date.UTC(y, 1, 28)).getUTCDay(), new Date(Date.UTC(y, 1, 29)).getUTCDate());

// en-US locale formats.
const e = new Date(Date.UTC(2024, 2, 5, 9, 5, 3));
const midnight = new Date(Date.UTC(2024, 11, 25, 0, 0, 0));
console.log(e.toLocaleString(), "|", e.toLocaleDateString(), "|", e.toLocaleTimeString(), "|", midnight.toLocaleString("en-US"));
console.log(new Date(Date.UTC(2024, 6, 4, 12, 30)).toLocaleTimeString(), "|", new Date(Date.UTC(2024, 6, 4, 23, 59, 59)).toLocaleTimeString());
const option = [
  { year: "numeric", month: "short", day: "numeric" }, { month: "long", day: "numeric", year: "numeric" },
  { weekday: "long", year: "numeric", month: "long", day: "numeric" }, { weekday: "short", month: "short", day: "numeric" },
  { month: "long" }, { month: "short", year: "numeric" }, { year: "numeric" }, { day: "numeric" }, { weekday: "long" },
  { year: "numeric", month: "2-digit", day: "2-digit" }, { month: "numeric", day: "numeric" }, { year: "2-digit", month: "2-digit" },
  { hour: "2-digit", minute: "2-digit" }, { hour: "numeric", minute: "2-digit" }, { hour: "numeric" }, { hour: "2-digit", minute: "2-digit", hour12: false },
  { hour: "numeric", minute: "2-digit", second: "2-digit", hour12: false }, { minute: "2-digit", second: "2-digit" },
  { dateStyle: "full" }, { dateStyle: "long" }, { dateStyle: "medium" }, { dateStyle: "short" }, { timeStyle: "medium" }, { timeStyle: "short" },
  { dateStyle: "medium", timeStyle: "short" }, { dateStyle: "long", timeStyle: "short" }, { dateStyle: "short", timeStyle: "medium" },
  { month: "short", day: "numeric", hour: "numeric", minute: "2-digit" }, { year: "numeric", month: "long", day: "numeric", hour: "numeric", minute: "2-digit" },
  { timeZone: "UTC", hour: "numeric" }, { hourCycle: "h23", hour: "numeric", minute: "numeric" },
];
for (const o of option) console.log(show(o), "=>", e.toLocaleString("en-US", o), "|", midnight.toLocaleString("en-US", o));
console.log(e.toLocaleDateString("en-US", { month: "short", day: "numeric" }), "|", e.toLocaleTimeString("en-US", { hour: "2-digit", minute: "2-digit" }));
console.log(attempt(() => e.toLocaleString("en-US", { month: "huge" })), attempt(() => e.toLocaleString("en-US", { dateStyle: "short", year: "numeric" })));
const zones = ["America/New_York", "america/los_angeles", "Asia/Tokyo", "Europe/London", "Asia/Kolkata", "GMT", "Etc/UTC", "+05:30", "-0800"];
for (const timeZone of zones)
  console.log(timeZone, e.toLocaleString("en-US", { timeZone }), "|", new Date(Date.UTC(2024, 6, 5, 3)).toLocaleString("en-US", { timeZone, timeZoneName: "short" }), "|", e.toLocaleTimeString("en-US", { timeZone, timeZoneName: "longOffset", hour: "numeric" }));
for (const timeZone of ["", "Foo/Bar", "../UTC", "+5", "+24:00", "posixrules", null]) console.log(show(timeZone), attempt(() => e.toLocaleString("en-US", { timeZone })));
for (const o of [
  { hour: "numeric", minute: "numeric", timeZoneName: "short" }, { timeZoneName: "short" }, { timeStyle: "long" }, { dateStyle: "full", timeStyle: "full" }, { timeStyle: "long", timeZone: "America/Chicago" },
  { timeZoneName: "long", timeZone: "America/New_York" }, { timeZoneName: "shortGeneric", timeZone: "America/Denver" }, { hour: "numeric", timeZoneName: "short", timeZone: "America/Phoenix" },
  { minute: "2-digit", second: "2-digit", fractionalSecondDigits: 3 }, { fractionalSecondDigits: 2 }, { fractionalSecondDigits: 4 }, { weekday: "short", hour: "numeric" }, { weekday: "long", hour: "numeric" },
  { weekday: "short", day: "numeric" }, { second: "2-digit" }, { minute: "2-digit" }, { dateStyle: "medium", timeStyle: "short" }, { month: "long", weekday: "long", hour: "numeric" },
])
  console.log(show(o), "=>", attempt(() => e.toLocaleString("en-US", o)), "|", attempt(() => e.toLocaleDateString("en-US", o)), "|", attempt(() => e.toLocaleTimeString("en-US", o)));
console.log(new Date(-1, 0, 1).toString(), "|", new Date(-1, 0, 1).toUTCString(), "|", attempt(() => e.toLocaleString("no_locale")));
for (const zone of ["EST", "EDT", "CST", "CDT", "MST", "MDT", "PST", "pdt"]) console.log(zone, Date.parse(`Sat, 1 Jan 2000 08:00:00 ${zone}`), Date.parse(`2024-06-01 10:00 ${zone}`));
console.log(Date.parse("1 2 3 4"), Date.parse("1 ".repeat(50)));
console.log(new Date(2000, 1, 29, 5).setYear(99), new Date(NaN).setYear(2001), new Date(0).setYear("x"), Date.prototype.setYear.length);

// Whole seconds before 1970 have no negative zero among their parts.
for (const t of [-86400000, -1e12, -1001, -1, 0]) {
  const time = { hour: "numeric", minute: "2-digit", second: "2-digit" };
  console.log(new Date(t).toLocaleTimeString("en-US", { ...time, fractionalSecondDigits: 3 }));
  console.log(new Date(t).toLocaleTimeString("en-US", { ...time, fractionalSecondDigits: 1 }), Object.is(new Date(t).getMilliseconds(), -0));
}
