# PostgreSQL driver — design

**Written 2026-11-30** for data epic 10 (programme spec `docs/dforge/specs/2026-11-28-data-module-design.md`,
R13 to R16) on `feat/data-postgres-driver`, cut from `master` at `6d78a5f66` in `../darkraise-framework-ef`.
Register: `docs/dforge/registers/2026-11-30-data-postgres-driver.md`.

**Execution strategy:** one plan, executed inline on `feat/data-postgres-driver` in `../darkraise-framework-ef`;
each task verified by a filtered `tools/test.sh --project core` run (and, for server tests, the database containers
of `tools/data/servers.py`) on the dev host under the memory cap; the branch is pushed for one pool run at the end.

**Depth:** full — risk,new-subsystem

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-11-30).

1. **Process.** The full dforge flow, as for every data epic (owner rule 2026-11-29).
2. **Default TLS mode.** Asked what the driver does when the caller names no TLS mode. Answer: **"Require + verify
   (Recommended)"** — TLS with full certificate and host-name validation; a server without TLS fails to connect with
   a message naming `SSL Mode=Disable` as the fix.
3. **Server versions in CI.** R13 says PostgreSQL 14 to 18; CI started only 18. Answer: **"14 and 18
   (Recommended)"** — every push runs the behaviour suite against PostgreSQL 14 and 18.
4. **Connection-string keywords.** Answer: **"Npgsql + libpq URIs"** — Npgsql's keywords and aliases for every option
   the driver has, plus `postgresql://` and `postgres://` URIs; an unknown or unsupported keyword throws naming it.
   `SSL Mode=Require` validates the certificate here (Npgsql's does not); `Trust Server Certificate=true` is the
   documented way back.
5. **How a parameter is typed on the wire** (architecture §3.15). **Approach:** advisor — load-bearing (the public
   `ParameterWriter` contract and the wire format of every parameter). Asked with the advisor's findings
   (`.dforge/approaches-pg-parameter-typing-advisor-report.md`: untyped strings break `($1 IS NULL OR col = $1)` and
   one parameter compared with two column types, SQLSTATE 42P08). Answer: **"Typed + dialect casts
   (Recommended)"** — every kind is sent in binary with one fixed type (§3.5); where a column's store type is not the
   kind's type, the SQL the ORM generates casts the parameter (`$1::jsonb`), from the model. `ParameterWriter` gets
   no store-type argument; raw SQL into a `jsonb` or enum column writes the cast itself, as with Npgsql.

Early CI: to be asked at the spec review.

Finish and worktree follow the owner's standing rules and were not asked: a green data branch is merged into local
`master` in the primary checkout with no push (owner, 2026-11-29, "Claude merges locally"), and data work runs only
in `../darkraise-framework-ef`, on a branch in place (`CLAUDE.md`, owner rule 2026-11-29).

Finish: merge

Worktree: in-place

## 1. Goal

`Darkraise.Data.Drivers` compiled for the first time (the contract of architecture §3.2, the exception family of
§3.8, the pool of §3.9, `DatabaseLimits`) and `Darkraise.Data.Drivers.Postgres`: a BCL-only, NativeAOT-clean,
asynchronous PostgreSQL client an application can use without the ORM (architecture decision 6), fast enough that
the R8 driver rows can be gated later (R42).

## 2. Scope

In: R13 to R16; the seven register rows the architecture and AOT app specs handed to this epic (register rows 5 to
11); the Darkraise side of the `data.postgres.driver.*` benchmark rows (data-benchmark-rows register row 9); fuzz
targets for every parser (R4); behaviour tests in `Darkraise.Data.Testing`; PostgreSQL 14 beside 18 in CI, both
with TLS and the three password methods.

Out, each a candidate row: SCRAM-SHA-256-PLUS (channel binding), GSSAPI/SSPI/Kerberos, several hosts in one string
(failover, load balancing), `COPY`, `LISTEN`/`NOTIFY`, multiplexing, PostgreSQL enum, range, composite and other
extension types as values (they read and write as text with a cast in the SQL), a `System.Data.Common` facade, a
caller certificate-validation callback, client certificates. Anything the ORM needs (dialect, provider, `Use…`) is
epic 13's.

## 3. Design

### 3.1 Files and layering

`src/Darkraise/Data/Drivers/` holds the contract types of architecture §3.2 (`DatabaseSource`,
`DatabaseConnection`, `DatabaseCommand`, `DatabaseBatch`, `ParameterWriter`, `RowReader`, `DatabaseTransaction`),
`ScalarKind`, `DatabaseLimits`, the exceptions of §3.8 that the driver layer owns, and `Pooling/` (the one pool).
`src/Darkraise/Data/Drivers/Postgres/` holds the driver: `PostgresSource`, `PostgresSourceOptions`,
`PostgresSslMode`, the connection-string and URI parser, `Protocol/` (message writer and reader), `Authentication/`
(SCRAM, MD5, cleartext), `Types/` (one codec per `ScalarKind`), and the internal connection, command, batch, reader
and parameter writer. Every public type carries `[Experimental("DRDATA001")]` (G6) and XML documentation; the
folder's `.editorconfig` makes CS1591 an error (gate 8). The guard scanner of architecture §3.10 binds from the first
type: the driver references only `Drivers`, `Darkraise.Logging` and the BCL.

The contract keeps architecture §3.2's shape; this epic, as the first driver, amends it only as follows, and the
amendments are written back into architecture §3.2 in the same change:

- `RowReader` gains `GetFieldName(int)`, `GetOrdinal(string)` and `RecordsAffected` (a statement's count after its
  result is read), which the batch result stepping of §3.2 needs.
- `DatabaseException.IsTransient` (bool): true for a broken connection, a pool timeout and the server's
  serialization and deadlock failures (SQLSTATE 40001, 40P01), so the ORM's retry logic needs no driver knowledge.
- `DatabaseServerException` exposes `SqlState`, `Severity`, `MessageText`, `Detail`, `Hint`, `Position`,
  `SchemaName`, `TableName`, `ColumnName`, `ConstraintName` and, for a batch, `StatementIndex`.

### 3.2 Connecting (R13)

Startup over TCP (`Socket` plus `NetworkStream`; Unix-domain sockets are a candidate row): an `SSLRequest` unless
the mode is `Disable`, then `SslStream` over the same stream, then `StartupMessage` with `user`, `database`,
`client_encoding=UTF8`, `DateStyle=ISO, MDY`, `application_name` and `search_path` when set. The driver changes no
other session setting (no `TimeZone` override: values follow Npgsql's semantics, §3.5).

**TLS** (`PostgresSslMode`): `Disable`, `Prefer` (TLS when the server accepts it, plaintext when it refuses, the
certificate validated whenever TLS is used), `Require` (the default; TLS or fail), `VerifyCA`, `VerifyFull`.
`Require` and `VerifyFull` validate chain and host name; `VerifyCA` the chain only. Validation uses the system
trust store, or the CA file of `Root Certificate` (PEM) when given, which replaces the store. The only ways to
weaken validation are `Trust Server Certificate=true` (no validation at all) and choosing `VerifyCA`, `Prefer` or
`Disable`; libpq's `allow` throws naming `Prefer`. A server that refuses TLS under `Require` fails with
`DatabaseConnectionException` whose message names `SSL Mode=Disable`; a failed validation names the
`SslPolicyErrors` and `Root Certificate`/`Trust Server Certificate`. TLS 1.2 and 1.3 only (the BCL default).

**Authentication:** `AuthenticationOk` (trust), SCRAM-SHA-256 (RFC 5802/7677; `Rfc2898DeriveBytes.Pbkdf2`,
`HMACSHA256`, `SHA256`; the server signature is verified, a mismatch fails the connection), MD5, and cleartext,
which the driver sends only over TLS and refuses otherwise. GSS, SSPI, SCRAM-SHA-256-PLUS-only servers and any other
method fail with `DatabaseConnectionException` naming the method. The password is held in the options only and
never logged, put in an exception message or returned by `ToString` (R5); the SCRAM nonce comes from
`RandomNumberGenerator`.

**Options and connection strings.** `PostgresSourceOptions` is a plain options class. `PostgresSource` is built from
it or from a string: Npgsql's keywords and aliases (case-insensitive, spaces ignored, as Npgsql parses them) for
`Host`, `Port`, `Database`, `Username`, `Password`, `SSL Mode`, `Trust Server Certificate`, `Root Certificate`,
`Timeout` (connect), `Command Timeout`, `Cancellation Timeout`, `Application Name`, `Search Path`, `Pooling`,
`Minimum Pool Size`, `Maximum Pool Size`, `Connection Idle Lifetime`, `Connection Pruning Interval`,
`Max Auto Prepare`, `Auto Prepare Min Usages`, `No Reset On Close`, `Include Error Detail`, `Log Parameters`; and
libpq URIs (`postgresql://user:password@host:port/database?sslmode=…&application_name=…`, percent-decoded, the query
keys mapped to the same options). A keyword Npgsql has that the driver does not support (`Multiplexing`,
`Load Balance Hosts`, a host list, `Kerberos Service Name`, …) or a keyword nobody has throws `ArgumentException`
naming it; the parsed options' `ToString` prints `Password=***`.

**Server errors** become `DatabaseServerException` with the fields of §3.1; `Detail` and `Hint` are filled only
with `Include Error Detail=true`, because they can quote row values (R5). A `FATAL` error closes the connection.
`NoticeResponse` is logged at debug level without its detail.

### 3.3 Executing (R14)

Extended query protocol only. A command is `Parse` (unnamed, or named when prepared), `Bind` (every parameter in
binary, every result column requested in binary), `Describe` (portal), `Execute`, `Sync`, written into one buffer
and sent in one write: one round trip. A batch writes `Parse`/`Bind`/`Describe`/`Execute` per statement and one
`Sync`; PostgreSQL runs them in one implicit transaction outside an explicit one, and a failure in statement *i*
skips the rest and raises `DatabaseServerException` with `StatementIndex = i`. Results are stepped with
`NextResultAsync`.

**Prepared statements** (per connection, kept across pool returns): a statement executed `Auto Prepare Min Usages`
times (default 2) is prepared under a generated name, and up to `Max Auto Prepare` (default 64) are kept, least
recently used evicted with `Close`. The cache key is the SQL text plus the parameter type OIDs (advisor finding 5).
A server error `26000` (statement unknown, e.g. after a server-side `DISCARD`) drops the cache entry and re-runs the
command once unprepared.

**Transactions:** `BEGIN ISOLATION LEVEL …` for `ReadUncommitted`, `ReadCommitted`, `RepeatableRead`, `Serializable`
(`Unspecified` uses the server default); `Snapshot` and `Chaos` throw `NotSupportedException` before any I/O.
Disposing an uncommitted transaction rolls it back.

**Timeout and cancellation:** `Command Timeout` (default 30 s) and the caller's token both send a `CancelRequest`
on a new socket with the backend key, then wait up to `Cancellation Timeout` (default 2 s) for `ReadyForQuery`; past
that the connection breaks. A timeout throws `DatabaseTimeoutException`, a token `OperationCanceledException`.

**Reading** (no allocation per row beyond returned values): the connection owns one read buffer (8 KiB, grown up to
`DatabaseLimits.MaxRowBytes` for a larger row and shrunk back on return to the pool), and the reader decodes
fields straight from it through the codecs of §3.5. `ReadAsync` completes synchronously while whole rows remain in
the buffer. A getter on a column whose type its kind does not accept throws `InvalidCastException` naming the
column, the server type and the getter; `IsNull` is checked by the caller as in `DbDataReader`, and a typed getter
on NULL throws `InvalidCastException`.

### 3.4 Pooling (R16, architecture §3.9)

`Drivers/Pooling` holds one pool per `DatabaseSource`: minimum and maximum size (defaults 0 and 100, Npgsql's),
idle lifetime (default 300 s), pruning interval (10 s), FIFO waiters bounded by the connect `Timeout` (default 15 s)
with `DatabaseTimeoutException` whose message names host, database, maximum size, connections in use and waiters.
The driver supplies open, reset, test and close. `Pooling=false` opens and closes a connection per rent.

**State reset on return** is pipelined, not a round trip: a connection that ran anything since its last reset
prefixes its next command with `SET SESSION AUTHORIZATION DEFAULT; RESET ALL; CLOSE ALL; UNLISTEN *; SELECT
pg_advisory_unlock_all(); DISCARD SEQUENCES; DISCARD TEMP` (a simple `Query` in the same write); prepared
statements survive it. `No Reset On Close=true` skips it.

**The idle rule:** a connection returns idle, or its driver brings it to idle within `Cancellation Timeout` and
`DatabaseLimits.MaxDrainBytes` (an unread result discarded, a running command cancelled, an open transaction
rolled back), or it is closed; it is never handed out otherwise. Starting a command while a reader is open on the
connection throws `InvalidOperationException`. A connection whose socket broke, or that failed a protocol check, is
evicted. The pool hands out an idle connection without pinging it first (no extra round trip per rent): one the
server closed while it sat idle fails its first command with `DatabaseConnectionException`, `IsTransient = true`
(as with Npgsql), and the pool discards it.

**Counters** (`System.Diagnostics.Metrics`, meter `Darkraise.Data`, OpenTelemetry's database client names):
`db.client.connection.count` (observable, tag `state` = `idle`|`used`), `db.client.connection.pending_requests`
(observable), `db.client.connection.timeouts` (counter), `db.client.connection.wait_time` (histogram, seconds),
each tagged `db.client.connection.pool.name` = host:port/database.

**Logging** (`PostgresSourceOptions.Logger`, an `ISimpleLogger`; none by default): connection opened, closed,
evicted (with reason), TLS and authentication failures, pool timeouts — host, port, database and user, never the
password; SQL text at debug level; parameter values only with `Log Parameters=true` (R5).

### 3.5 Values (R15)

One codec per `ScalarKind`, each writing one fixed type OID and reading a fixed set of server types:

| Kind | Writes | Reads |
|---|---|---|
| `Boolean` | `bool` | `bool` |
| `Int16`, `Int32`, `Int64` | `int2`, `int4`, `int8` | any of the three, range-checked (`OverflowException` → `InvalidCastException`) |
| `Single`, `Double` | `float4`, `float8` | `float4`, `float8` (widening only) |
| `Decimal` | `numeric` | `numeric`; NaN, ±Infinity or a value outside `decimal` throw `InvalidCastException` |
| `String` | `text` | `text`, `varchar`, `bpchar`, `name`, `json`, `jsonb` (version byte checked), `xml`, `unknown` |
| `Bytes` | `bytea` | `bytea` |
| `Guid` | `uuid` | `uuid` |
| `DateOnly` | `date` | `date` |
| `TimeOnly` | `time` | `time` |
| `TimeSpan` | `interval` | `interval` (months or years throw `InvalidCastException`), `time` |
| `DateTime` | `timestamptz` when `Kind` is `Utc`, `timestamp` when `Unspecified`; `Local` throws `ArgumentException` naming `ToUniversalTime` | `timestamptz` as `Utc`, `timestamp` as `Unspecified` |
| `DateTimeOffset` | `timestamptz` (offset converted to UTC) | `timestamptz` (offset zero) |

±infinity dates and timestamps throw `InvalidCastException`. Arrays (`AddArray<T>`) write the element type's array
OID in binary (`int4[]`, `text[]`, …), one dimension, nulls allowed, length capped by `DatabaseLimits.MaxArrayLength`.
Enums are the ORM's conversion to an integer or a string (architecture §3.3); JSON is `String`. Every decoder checks
the field length against what the type allows before reading (R4).

A column of another store type takes a cast in the SQL (decision 5): the PostgreSQL dialect of epic 13 emits
`$n::<store type>` whenever a parameter's column has a store type other than its kind's written type, with unsized
type names (`varchar`, never `varchar(50)`, which would truncate; advisor finding 6), and orders comparisons before
`IS NULL` where it generates both. This epic writes that rule into the programme register as an obligation of
epic 13 (§3.9).

### 3.6 Untrusted input (R4) and fuzzing

`DatabaseLimits` (on the source, settable): `MaxMessageBytes` (default 64 MiB), `MaxRowBytes` (64 MiB),
`MaxFieldBytes` (64 MiB), `MaxArrayLength` (10,000,000), `MaxDrainBytes` (16 MiB), `MaxColumns` (1,664, the
server's own limit). Every message length, row length, field length, column count and array dimension is checked
against them before the allocation it sizes; a violation or malformed bytes throw `DatabaseProtocolException` and
break the connection. Each read loop checks the token and the command deadline once per message.

Fuzz targets in `tests/Darkraise.Fuzzing`: the backend message reader over a scripted stream (startup,
authentication, row description, data rows, errors), each value decoder, the SCRAM server-first and server-final
parser, the connection-string and URI parser. The buffer hook (architecture §3.11): the driver takes its buffers
through an internal `DatabaseBuffers` class whose request count and largest request the fuzz oracle reads, as
`CodecBuffers` does for codecs, and the targets assert no request beyond the configured limits.

### 3.7 Benchmarks

The Darkraise side of `data.postgres.driver.bykey`, `data.postgres.driver.list` and `data.postgres.driver.insert`:
runners in `BenchCommand` over `PostgresSource`, the rows' `managed` keys removed from `rows.json` (benchmark README,
"Adding the Darkraise side"). They are recorded, not gated (gating is R42, epic 29); the miss is reported to the
owner, as programme risk "Driver speed" asks.

### 3.8 One-provider proof (AOT app decision 6)

`Darkraise.Data.AotTests` gains the MSBuild property `DataDrivers` (`postgres` or `none`); `none` compiles out the
app's references to `Darkraise.Data.Drivers.Postgres`. The Linux CI job publishes both with `IlcGenerateMapFile`,
and a new step fails unless the `none` map holds no type of `Darkraise.Data.Drivers.Postgres` and the `postgres`
binary is larger. When a second driver lands, its epic extends the check to "selected one of two".

### 3.9 Tests and CI

- **Unit tests** (`tests/Darkraise.Tests/Data/Drivers`, no server): every codec both ways against byte vectors taken
  from the protocol documentation and Npgsql's tests; the message reader against scripted streams, malformed and
  over-cap ones included; SCRAM against RFC 7677's vector; the parser on every keyword, alias and URI form; the pool
  against a fake driver (sizes, idle lifetime, FIFO, timeout message, eviction, concurrent rent and return).
- **Behaviour tests** (`Darkraise.Data.Testing`, tagged `postgres`, run by `BehaviourSuiteTests` under the JIT and
  by `darkraise-data-tests` under NativeAOT): connect under each TLS mode and each password method, server errors,
  every R15 kind and NULL round-tripped, arrays, batches, transactions at each level, prepared statements, timeout
  and cancellation, and the five idle-rule cases of architecture §3.9 plus a 16-task concurrent rent/return stress,
  each asserting that the next command sees only its own results.
- **CI:** `tools/data/compose.yml` gains `postgres-14` beside `postgres-18`; `tools/data/servers.py up` creates a
  throwaway CA and server certificate with `openssl` in the run's directory, starts both servers with `ssl=on`, a
  `pg_hba.conf` and an init script that create one role per method (`scram`, `md5`, `password`, the last `hostssl`
  only), and announces the CA path and the roles in the servers file. `DatabaseServer` gains those fields.
- **Registers:** the epic-13 obligations of §3.5 are added to the programme register's row 13 note; the
  data-benchmark-rows register's row 9 is set to done for the driver rows.

## Acceptance

A1. [test, high] `PostgresSource` built from an options object, from an Npgsql-style string and from a libpq URI naming the same server opens a connection to PostgreSQL 14 and to PostgreSQL 18 in CI, and `SELECT 1` returns 1 on each.
A2. [test, neg, high] With no SSL Mode given, connecting to a server whose certificate the trust store does not accept fails with `DatabaseConnectionException`, and connecting to a server without TLS fails with a message containing `SSL Mode=Disable`; neither sends the password.
A3. [test, high] `SSL Mode=VerifyFull` with `Root Certificate` set to the CI CA connects; the same with a host name the certificate does not carry fails; `VerifyCA` with that host name connects; `Trust Server Certificate=true` connects without the CA.
A4. [test, high] The `scram`, `md5` and `password` roles each authenticate over TLS; the `password` role over a plaintext connection is refused by the driver before the password is sent.
A5. [test, neg, high] A SCRAM server-final message with a wrong server signature fails the connection with `DatabaseConnectionException`.
A6. [test, neg, high] No log line, exception message or `ToString` result produced while connecting, failing to connect, executing or failing a command contains the password, and none contains a parameter value unless `Log Parameters=true`.
A7. [test, high] A server error carries its SQLSTATE in `DatabaseServerException.SqlState` (a unique violation reads `23505`), `Detail` is null unless `Include Error Detail=true`, and 40001 and 40P01 set `IsTransient`.
A8. [test, high] Each R15 kind, and NULL for each, round-trips through a parameter and a result column of its written type; `String` also reads from `varchar`, `bpchar`, `json` and `jsonb`; `Int64` reads from `int2` and `int4`.
A9. [test, neg, high] A getter whose kind does not accept the column's type, or a typed getter on NULL, throws `InvalidCastException` naming the column and the server type; a `DateTime` of `Kind` `Local` as a parameter throws `ArgumentException` before any I/O.
A10. [test, high] An `int[]` and a `string[]` parameter (with a null element) work in `col = ANY($1)`; a `string` parameter inserted into a `jsonb` column with `$1::jsonb` reads back equal.
A11. [test, high] A batch of three statements is one round trip (counted by a test hook on the connection's writes); when its second statement fails, the exception's `StatementIndex` is 1 and the first statement's effect is rolled back outside an explicit transaction.
A12. [test, high] A command executed twice on one connection is prepared on the second execution and executes without `Parse` from then on; more than `Max Auto Prepare` distinct statements keep the cache at that size; after a server-side `DEALLOCATE ALL` the next execution succeeds.
A13. [test, high] Each isolation level of §3.3 begins a transaction whose `current_setting('transaction_isolation')` matches; `Snapshot` throws `NotSupportedException` with no I/O; disposing an uncommitted transaction rolls it back.
A14. [test, high] `SELECT pg_sleep(10)` with a 1-second command timeout throws `DatabaseTimeoutException` within 4 seconds, and a cancelled token throws `OperationCanceledException`; in both cases the next command on a connection from the same pool succeeds and sees only its own result.
A15. [test, high] The five idle-rule cases of architecture §3.9 each leave the next command, on whatever connection the pool hands out, seeing only its own results.
A16. [test, high] Sixteen tasks renting, using and returning connections from a pool of maximum size 4 for 2,000 operations end with every operation correct, no connection beyond 4 ever open, and the pool idle.
A17. [test, high] A rent that waits longer than the timeout throws `DatabaseTimeoutException` whose message names host, database, maximum size, connections in use and waiters; idle connections past the idle lifetime close down to the minimum size; a connection whose socket was closed by the server is evicted and the next rent succeeds.
A18. [test, high] After a session changes a setting (`SET search_path`) and returns its connection, the next renter sees the default setting, and the connection's prepared statements are still prepared.
A19. [test, neg, high] Each fuzz target runs its committed seeds with no exception other than a `DatabaseException` subclass, no hang beyond the oracle's bound, and no `DatabaseBuffers` request above the limits it set.
A20. [test, neg, high] A message, row, field, column count or array length one above its `DatabaseLimits` cap fails with `DatabaseProtocolException` before a buffer of that size is requested.
A21. [test, high] Reading 1,000 rows of three `int4` columns allocates no more per row after the first than the values returned (measured with `GC.GetAllocatedBytesForCurrentThread`: zero bytes for the three `int4` getters).
A22. [test, neg, high] The guard tests of architecture §3.10 pass over `Darkraise.dll` with the driver in it, and the core build adds no warning.
A23. [test, high] The NativeAOT data test app passes its postgres behaviour tests on linux-x64 in CI with the same total and skipped counts as `BehaviourSuiteTests`.
A24. [test, neg, high] The app published with `DataDrivers=none` holds no type of `Darkraise.Data.Drivers.Postgres` in its map file, and the `postgres` build is larger.
A25. [test, high] An unknown keyword, an unsupported Npgsql keyword and `sslmode=allow` each throw `ArgumentException` naming it; the parsed options' `ToString` shows `Password=***`.
A26. [test, high] `src/Darkraise/Data/README.md` has a driver section whose sample equals the test body between `// README:postgres-driver` and `// README:end` (gate 8), and every public type in `Darkraise.Data.Drivers*` is XML-documented (CS1591 an error).
A27. [test, medium] The three driver benchmark rows run their Darkraise side in a `bench=true` dispatch and report ratio and allocations. Q: is a recorded ratio above 1.2x acceptable for this epic, given gating is epic 29's (R42)?
A28. [test, medium] The pool's four counters report the values the stress test of A16 implies at its end (zero used, zero pending, at most 4 idle). Q: are OpenTelemetry's `db.client.connection.*` names the ones wanted, or none until a consumer asks?

## Riskiest assumption

That a BCL-only driver reaches the speed bar's neighbourhood: the R8 driver rows within 1.2x of Npgsql at steady
state with zero allocation per row (programme risk "Driver speed"). Evidence: none yet; unverified — the plan's
first task that reads rows (the reader and the `int4`, `int8` and `text` codecs) runs the `data.postgres.driver.bykey`
and `.list` rows locally against `postgres-18` before the remaining codecs, the pool and TLS are built, so a miss
reaches the owner while the design can still change.

Second, cheap and checked: `openssl` exists for the CI certificate (`/usr/bin/openssl`, OpenSSL 3.5.6, dev host,
2026-11-30; the pool hosts run the same image family, to be confirmed by the first push of the CI task).
