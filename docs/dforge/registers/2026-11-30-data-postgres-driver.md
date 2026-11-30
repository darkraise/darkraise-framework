# PostgreSQL driver — requirements

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 10, R13 to R16; architecture spec (docs/dforge/specs/2026-11-29-data-architecture-design.md) §3.9, §3.11 and §3.15; data AOT test app spec decision 6
**Covers:** docs/dforge/specs/2026-11-30-data-postgres-driver-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R13 Connects to PostgreSQL 14 to 18 over TCP: startup, TLS (off, required, verified), SCRAM-SHA-256, MD5 and cleartext-over-TLS authentication, options from a connection string or an options object, and server errors as typed exceptions carrying SQLSTATE. | - | - | open | - |
| 2 | R14 Executes through the extended query protocol with binary parameters and results: a prepared-statement cache per connection, several statements in one round trip, transactions with isolation levels, command timeout and cancellation. Reading a row allocates nothing beyond the values returned (shown by R8's allocation column). | - | - | open | - |
| 3 | R15 Round-trips, including NULL: bool, short, int, long, float, double, decimal, string, byte[], Guid, DateOnly, TimeOnly, DateTime, DateTimeOffset, TimeSpan, JSON as text, enums as integer or text, and arrays of those scalars as parameters. | - | - | open | - |
| 4 | R16 A connection pool behind a data-source object: minimum and maximum size, idle lifetime, state reset on return, eviction of broken connections, correct under concurrent rent and return (stress test). | - | - | open | - |
| 5 | Architecture §3.9: the idle-connection rule and its five stress cases (cancellation and timeout mid-result, disposal with an unread reader, disposal inside a transaction, early-disposed reader then a command in the same transaction) | - | - | open | - |
| 6 | Architecture §3.9: what the driver and pool log, without credentials, and the pool-wait timeout message (host, database, maximum size, connections in use, callers waiting) | - | - | open | - |
| 7 | Architecture §3.11: the fuzz hook that counts a driver's buffer requests against DatabaseLimits | - | - | open | - |
| 8 | Architecture §3.9 and §3.15: pool counters (System.Diagnostics.Metrics) | - | - | open | - |
| 9 | Architecture §3.15: how a parameter is typed on the wire when its column's store type is not the kind's default (ParameterWriter has no store-type argument) | - | - | open | - |
| 10 | Architecture §3.15 and data gates: the driver's default TLS mode, with certificate validation on whenever TLS is used | - | - | open | - |
| 11 | Data AOT test app decision 6: R1's one-provider proof — the per-provider build switch and the size and symbol-map check of the NativeAOT test app | - | - | open | - |
| 12 | AOT app register row 8: a behaviour test passes when the suite has already run once against the same server in the same job (the NativeAOT run always follows the xUnit run) | - | - | open | - |
| 13 | AOT app register row 10: a way to run one behaviour test, as a filter the row source applies so that the xUnit host and the NativeAOT app share it | - | - | open | - |
| 14 | Gates register row 6: machine checks of R4 and R5 for the first driver: every driver namespace has a registered fuzz target, TLS validation is on by default, no log call carries a credential or parameter value without the opt-in | - | - | open | - |
