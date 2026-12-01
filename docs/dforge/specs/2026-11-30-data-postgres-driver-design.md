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

Asked at the spec review (2026-11-30), with the owner's answers:

6. **A27, a recorded benchmark ratio above 1.2x.** Answer: **"Accept, stop above 2x (Recommended)"** — accepted for
   this epic, since gating is epic 29's (R42); the early measurement of the Riskiest assumption is reported to the
   owner before the remaining codecs are built, and a ratio above 2x at that point stops the plan for a ruling.
7. **A28, pool counter names.** Answer: **"OpenTelemetry names (Recommended)"** — the four `db.client.connection.*`
   instruments as designed.
8. **R16's "state reset on return".** Answer: **"Reset before next use (Recommended)"** — the reset stays pipelined
   with the next command (§3.4), and R16 in the programme spec now reads "state reset before the next use".
9. **Early CI** (CI has an uncovered platform: Windows has no data servers). Answer: **"No early run"** — the CI task
   is proved on the dev host; the branch is pushed once, at the end of the epic.

Early CI: none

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

In: R13 to R16; the ten register rows the architecture, AOT app and gates specs handed to this epic (register rows 5
to 14: the AOT app register's rows 7, 8 and 10 and the gates register's row 6 among them); the Darkraise side of the `data.postgres.driver.*` benchmark rows (data-benchmark-rows register row 9); fuzz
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
  result is read), which the batch result stepping of §3.2 needs. `DatabaseBatch.ExecuteAsync` returns the sum of
  its statements' counts.
- `DatabaseException.IsTransient` (bool) and `DatabaseException.OutcomeUnknown` (bool). `IsTransient` is true only
  when the driver knows the server did not apply the work and the cause can clear by itself, because epic 12's
  retry reads it: a socket-level connect failure (refused, unreachable, DNS, the connect `Timeout`), a pool timeout,
  a write that failed before the command was fully sent, SQLSTATE 40001 and 40P01, and at connect 53300, 57P01 and
  57P03. It is false for a certificate validation failure, a server that refuses TLS, an authentication failure
  (class 28), an unsupported authentication method, `MaxScramIterations` and 3D000. Inside an explicit transaction
  `IsTransient` means the transaction is lost: a retry replays the whole transaction, not the statement.
  `OutcomeUnknown` is true when the connection broke after the command was written (a lost `COMMIT` among them),
  and when a `FATAL` or `PANIC` error is read after the command was written: the work may have run, and a retry is
  the caller's decision (architecture §3.15, epic 12).
- `DatabaseServerException` exposes `SqlState`, `Severity`, `MessageText`, `Detail`, `Hint`, `Position`,
  `SchemaName`, `TableName`, `ColumnName`, `ConstraintName` and, for a batch, `StatementIndex`.

Project plumbing: `Darkraise.csproj` grants internals to `Darkraise.Data.Testing` (the write hook of A11 runs under
NativeAOT too), and every project that uses the public types (`Darkraise.Tests`, `Darkraise.Data.Testing`,
`Darkraise.Data.AotTests`, `Darkraise.Benchmarks`, `Darkraise.Imaging.Testing`) adds `DRDATA001` to `NoWarn`, which
the AOT app's project guard allows.

### 3.2 Connecting (R13)

Startup over TCP (`Socket` plus `NetworkStream`; Unix-domain sockets are a candidate row): an `SSLRequest` unless
the mode is `Disable`, then `SslStream` over the same stream, then `StartupMessage` with `user`, `database`,
`client_encoding=UTF8`, `DateStyle=ISO, MDY`, `application_name` and `search_path` when set. The driver changes no
other session setting (no `TimeZone` override: values follow Npgsql's semantics, §3.5). A host name is resolved and
each address it resolves to is tried in order inside the connect `Timeout` (`localhost` can resolve to `::1` first,
where a published container port may not listen).

Protocol details: startup requests protocol 3.0 (PostgreSQL 18 then sends a four-byte cancel key), and a
`NegotiateProtocolVersion` is a protocol error. The answer to `SSLRequest` is read as exactly one unbuffered byte;
anything but `S` or `N` fails the connection without its bytes being shown. `ParameterStatus`, `NoticeResponse` and
`NotificationResponse` are accepted between any two messages. A server error's severity is read from the unlocalised
`V` field.

Every failure before the first `ReadyForQuery` is a `DatabaseConnectionException`; when the server reported it (a
wrong password, 53300, 3D000), the `DatabaseServerException`, under the redaction rules below, is its inner
exception.

**TLS** (`PostgresSslMode`): `Disable`, `Prefer` (TLS when the server accepts it, plaintext when it refuses, the
certificate validated whenever TLS is used), `Require` (the default; TLS or fail), `VerifyCA`, `VerifyFull`.
`Require` and `VerifyFull` validate chain and host name; `VerifyCA` the chain only. Validation uses the system
trust store, or the CA file of `Root Certificate` (PEM) when given, which replaces the store. The only ways to
weaken validation are `Trust Server Certificate=true` (no validation at all) and choosing `VerifyCA`, `Prefer` or
`Disable`; libpq's `allow` throws naming `Prefer`. A server that refuses TLS under `Require` fails with
`DatabaseConnectionException` whose message names `SSL Mode=Disable`; a failed validation names the
`SslPolicyErrors` and `Root Certificate`/`Trust Server Certificate`. TLS 1.2 and 1.3 only (the BCL default).
`Trust Server Certificate=true` together with `VerifyCA` or `VerifyFull` throws `ArgumentException` (as Npgsql), so
a string cannot silently undo `VerifyFull`. Revocation is not checked; the README says so.

**Authentication:** `AuthenticationOk` (trust), SCRAM-SHA-256 (RFC 5802/7677; `Rfc2898DeriveBytes.Pbkdf2`,
`HMACSHA256`, `SHA256`; the server's iteration count is checked against `DatabaseLimits.MaxScramIterations` before
the derivation, which nothing can cancel; a server-first nonce that does not begin with the client nonce fails the
connection; the server signature is verified, a mismatch fails the connection), MD5, and cleartext,
which the driver sends only over TLS and refuses otherwise. GSS, SSPI, SCRAM-SHA-256-PLUS-only servers and any other
method fail with `DatabaseConnectionException` naming the method. The password is held in the options only and
never logged, put in an exception message or returned by `ToString` (R5); the SCRAM nonce comes from
`RandomNumberGenerator`. SCRAM password normalisation (RFC 7677 asks SASLprep; the NativeAOT app runs with
`InvariantGlobalization`): an ASCII password is sent as it is; a non-ASCII one is normalised to NFKC when the runtime
can, and sent unchanged when it cannot, as the server falls back; the README says so. The README's limits table says
a server whose `scram_iterations` exceeds 100,000 needs `MaxScramIterations` raised.

**Options and connection strings.** `PostgresSourceOptions` is a plain options class. `PostgresSource` is built from
it or from a string: Npgsql's keywords and aliases (case-insensitive, spaces ignored, as Npgsql parses them) for
`Host`, `Port`, `Database`, `Username`, `Password`, `SSL Mode`, `Trust Server Certificate`, `Root Certificate`,
`Timeout` (connect), `Command Timeout`, `Cancellation Timeout`, `Application Name`, `Search Path`, `Pooling`,
`Minimum Pool Size`, `Maximum Pool Size`, `Connection Idle Lifetime`, `Connection Pruning Interval`,
`Max Auto Prepare`, `Auto Prepare Min Usages`, `No Reset On Close`, `Include Error Detail`, `Log Parameters`
(`PostgresSourceOptions.Parse(string)` returns the options, so a string-configured source can still be given a
`Logger`); and
libpq URIs (`postgresql://user:password@host:port/database?sslmode=…&application_name=…`, percent-decoded, the query
keys mapped to the same options). A keyword Npgsql has that the driver does not support (`Multiplexing`,
`Load Balance Hosts`, a host list, `Kerberos Service Name`, …) or a keyword nobody has throws `ArgumentException`
naming it, and so does a `Host` starting with `/` or `@` (Unix-domain sockets are a candidate row); the parsed
options' `ToString` prints `Password=***`. A string or URI that fails to parse names the keyword only: the message
never contains the string, the URI or a value. `Username` is required, and a string or URI without a host throws,
each naming the keyword. The driver reads no environment variable and no password file. A keyword of this list that
Npgsql 10.0 turns out not to have is kept as the driver's own and listed as such in the README.

**Server errors** become `DatabaseServerException` with the fields of §3.1. A server's primary message can quote
a parameter or row value (`invalid input value for enum mood: "…"`, the class 22 errors, `Detail`), so with
`Include Error Detail=false`, the default, `Exception.Message` holds only the SQLSTATE, its condition name, the
severity and the schema, table, column and constraint names; `MessageText` holds the server's text except for
SQLSTATE class 22, where it is null; `Detail` and `Hint` are null (R5). With `Include Error Detail=true` all are
filled. The condition name comes from a SQLSTATE-to-name table adapted from Npgsql's `PostgresErrorCodes` (§3.9,
Origins). A cost the README states, with a sample showing `MessageText`: by default an exception's message holds no
server text, so "relation does not exist" reads as a code and a condition name. A `FATAL` error closes the
connection. `NoticeResponse` is logged at debug level as severity and SQLSTATE only.

### 3.3 Executing (R14)

Extended query protocol only. A command is `Parse` (unnamed, or named when prepared), `Bind` (every parameter in
binary, every result column requested in binary), `Describe` (portal), `Execute`, `Sync`, written into one buffer:
one round trip. A batch writes `Parse`/`Bind`/`Describe`/`Execute` per statement and one `Sync`; PostgreSQL runs
them in one implicit transaction outside an explicit one, and a failure in statement *i* skips the rest and raises
`DatabaseServerException` with `StatementIndex = i`. Results are stepped with `NextResultAsync`.

**Writing.** A command or batch that fits the write buffer is one write. A larger one is flushed in parts while
responses are read concurrently, so a server that fills its send buffer while the driver is still writing cannot
deadlock it (epic 12 sends every save as one batch). The command deadline and the token bound every write as well as
every read, and an abandoned write breaks the connection. The write buffer follows the read buffer's grow-and-shrink
rule (§3.3 Reading). Before any I/O, a statement with more than 65,535 parameters, a message longer than
`Int32.MaxValue`, and a C-string the driver writes (startup values, SQL text, statement names) that contains U+0000
each throw `ArgumentException` naming the limit; the 16-bit and 32-bit count fields would otherwise wrap. On
`CopyInResponse` the driver sends `CopyFail` and throws `NotSupportedException`; on `CopyOutResponse` or
`CopyBothResponse` it breaks the connection, so a raw `COPY` never waits for the timeout.

**Prepared statements** (per connection, kept across pool returns): a statement executed `Auto Prepare Min Usages`
times (default 2) is prepared under a generated name with `Parse` and `Describe` (statement), and its
`RowDescription`, column names included, is cached with it; later executions send only `Bind`, `Execute` and `Sync`.
Up to `Max Auto Prepare` (default 64) are kept, least recently used evicted with `Close`. The cache key is the SQL
text plus the parameter type OIDs (advisor finding 5). An entry counts as prepared only once its `ParseComplete` is
read: a `Parse` the server skipped after an earlier error leaves none, and generated names are never reused. The
`Close` for an evicted statement is the first message of the next pipeline, so a later error cannot skip it. A
server error `26000` (statement unknown, e.g. after a server-side `DEALLOCATE`) or `0A000` "cached plan must not
change result type" (after an `ALTER TABLE`; recognised by SQLSTATE and the error's routine field
`RevalidateCachedQuery`, never by message text, which `lc_messages` translates) drops the entry; outside an explicit
transaction, and only when no row or result of the command has reached the caller, the command (or the whole batch)
is re-run once unprepared; otherwise the error surfaces (inside a transaction it is already aborted). The defaults
(64 and 2) differ from Npgsql's (0 and 5), and `Max Auto Prepare=0` turns the cache off, as a transaction-pooling
proxy needs; §3.3 and the README say both.

**Transactions:** `BEGIN ISOLATION LEVEL …` for `ReadUncommitted`, `ReadCommitted`, `RepeatableRead`, `Serializable`
(`Unspecified` uses the server default); `Snapshot` and `Chaos` throw `NotSupportedException` before any I/O.
`BeginTransactionAsync` is not its own round trip: the `BEGIN` goes in the write of the transaction's first command,
which holds, in order, the state reset `Query` (when pending), the `Close`s, the `BEGIN` as an unnamed `Parse`,
`Bind` and `Execute`, the statements and one `Sync`. An error the `BEGIN` raises surfaces on that command, and the
server skips the statements up to the `Sync`. `COMMIT` of a failed transaction
returns the tag `ROLLBACK` and no error: `CommitAsync` reads the tag and then throws `DatabaseException` saying the
transaction was rolled back. Disposing an uncommitted transaction rolls it back.

**Timeout and cancellation:** `DatabaseCommand.Timeout` overrides the source's `Command Timeout` (default 30 s);
zero means none. It bounds each wait for the server (as Npgsql's does), not the time a caller spends between
`ReadAsync` calls. A timeout or the caller's token sends a `CancelRequest` on a new socket to the connection's
remote address (not a new DNS answer), with TLS and the same validation exactly when the connection uses TLS, with
the backend key, then waits up to `Cancellation Timeout` (default 2 s) for `ReadyForQuery`; the driver reads the
cancel socket to its end within the same bound before treating the connection as idle. Outcomes:

- 57014 after the driver's cancel: a timeout throws `DatabaseTimeoutException` with `IsTransient` and
  `OutcomeUnknown` false, a token `OperationCanceledException`; the connection stays usable.
- The command completes despite the cancel: it returns its result, and its connection is closed behind it, since
  the cancel may still arrive and hit the next command.
- No `ReadyForQuery` within `Cancellation Timeout`: the connection breaks; a timeout's `DatabaseTimeoutException`
  carries `OutcomeUnknown`, and a token's `OperationCanceledException` has as inner exception a
  `DatabaseConnectionException` with `OutcomeUnknown`.

A command ends only after its timer and token registration are disposed, which waits for a cancel callback already
running. The guarantee is about where a cancel lands, not whether one is sent: a cancel fired for a command reaches
that command, which answers 57014 and keeps its connection, or reaches a connection already closed behind a command
that completed despite it; it never reaches a later command.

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
The driver supplies open, reset, test and close. `Pooling=false` opens and closes a connection per rent. Disposing a
source closes its idle connections, fails its waiters with `ObjectDisposedException` and closes rented connections
as they return.

**State reset on return** is pipelined, not a round trip: a connection that ran anything since its last reset
prefixes its next command with `SET SESSION AUTHORIZATION DEFAULT; RESET ALL; CLOSE ALL; UNLISTEN *; SELECT
pg_advisory_unlock_all(); DISCARD SEQUENCES; DISCARD TEMP` (a simple `Query` in the same write); prepared
statements survive it. `No Reset On Close=true` skips it. R16 reads "state reset before the next use" (amended at
the spec review, decision 8); as in Npgsql, an idle connection still holds what its last session left (session advisory locks, temporary tables, a changed role) until
its next use or its close; the README says so, and a behaviour test pins it. The reset and the command travel in
one write, so the command has run by the time a reset error is read: any error in the reset prefix (a cancel
landing on it included) breaks the connection, and the command fails with `DatabaseConnectionException`,
`OutcomeUnknown` true.

**The idle rule:** a connection returns idle, or its driver brings it to idle, or it is closed; it is never handed
out otherwise. The sequence: an unread result is drained up to `DatabaseLimits.MaxDrainBytes` and
`Cancellation Timeout`; past either, a `CancelRequest` is sent and the driver waits `Cancellation Timeout` for
`ReadyForQuery`; otherwise the connection breaks. An open transaction is then rolled back. Inside an explicit
transaction a cancel that lands aborts the transaction, so the next command in it fails with 25P02; a transaction
whose `BEGIN` failed or was cancelled, or which a statement ended, refuses every command with
`InvalidOperationException` and writes nothing until `RollbackAsync`; the README says so. Starting a command while a
reader is open on the connection throws `InvalidOperationException`. A connection whose socket broke, or that failed a
protocol check, is evicted.

The pool hands out an idle connection without a round trip, but checks it first: a connection whose socket is
readable while idle (`Socket.Poll(0, SelectRead)`: end of stream, a reset, or an unsolicited message such as the
server's `FATAL` on shutdown) is discarded, the eviction is logged with its reason, and the next is taken. A
connection that still fails its first command (closed after the check) fails with `DatabaseConnectionException`
and is discarded; `IsTransient` is set only when the write itself failed, `OutcomeUnknown` when the write went out
and the read failed (as with Npgsql).

**Counters** (`System.Diagnostics.Metrics`, meter `Darkraise.Data`, OpenTelemetry's database client names):
`db.client.connection.count` (observable, tag `db.client.connection.state` = `idle`|`used`), `db.client.connection.pending_requests`
(observable), `db.client.connection.timeouts` (counter), `db.client.connection.wait_time` (histogram, seconds),
each tagged `db.client.connection.pool.name` = host:port/database. Each source owns its own `Meter` named
`Darkraise.Data` and disposes it with the source, so no static list of pools exists (architecture §3.9: no
registry).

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

±infinity dates and timestamps throw `InvalidCastException`, and so does every finite well-formed value the CLR type
cannot hold (a year past 9999, `time` 24:00:00, an interval beyond `TimeSpan`, a `numeric` beyond `decimal` in
magnitude or scale): never `ArgumentOutOfRangeException` or `OverflowException`. Its message names the column and
the types, never the value. Ticks below a microsecond are truncated on write; `numeric` scale beyond `decimal`'s
follows the adapted Npgsql codec. `AddNull(ScalarKind.DateTime)` writes `timestamptz`.

Arrays (`AddArray<T>`) write the element type's array OID in binary (`int4[]`, `text[]`, …), one dimension, nulls
allowed. `T` is each kind's CLR type, or its `Nullable<T>` for a value type; any other `T` throws
`NotSupportedException`. `AddArray<DateTime>` writes `timestamptz[]` when every element is `Utc` (and when it is
empty), `timestamp[]` when every element is `Unspecified`, and throws `ArgumentException` for mixed kinds or any
`Local`. An array longer than `DatabaseLimits.MaxArrayLength` throws `ArgumentException` naming the limit before any
I/O and leaves the connection usable (the driver reads no array). Enums are the ORM's conversion to an integer or a
string (architecture §3.3); JSON is `String`. Strings are encoded strictly both ways: a lone surrogate in a
parameter throws `ArgumentException` before any I/O (never written as U+FFFD), and invalid UTF-8 from the server
throws `DatabaseProtocolException`. Every decoder checks the field length against what the type allows before
reading (R4).

A column of another store type takes a cast in the SQL (decision 5): the PostgreSQL dialect of epic 13 emits
`$n::<store type>` whenever a parameter's column has a store type other than its kind's written type, with unsized
type names (`varchar`, never `varchar(50)`, which would truncate; advisor finding 6), and orders comparisons before
`IS NULL` where it generates both. `DateTime` is the one kind whose written type depends on the value, so the
dialect never casts a `DateTime` parameter; instead the ORM rejects, before any I/O, a `Kind` that does not match
the column (`Utc` for `timestamptz`, `Unspecified` for `timestamp`), as Npgsql 6+ does, so no value is converted
through the session `TimeZone`. Getters are strict, so the dialect also casts on the way out: a selected column whose
store type the kind's codec does not read (an enum, `citext`, `numeric` for an integer or floating-point property,
`date` for `DateTime`) is cast to the kind's written type. This epic writes these rules as obligations of epic 13,
and `IsTransient`/`OutcomeUnknown` (§3.1) as epic 12's, into the programme register and as dated notes on rows 12
and 13 of architecture §3.15 (§3.9).

### 3.6 Untrusted input (R4) and fuzzing

`DatabaseLimits` (on the source, settable): `MaxFieldBytes` (default 64 MiB), `MaxRowBytes` and `MaxMessageBytes`
(65 MiB, so a field at its cap fits), `MaxArrayLength` (10,000,000), `MaxDrainBytes` (16 MiB), `MaxColumns` (1,664,
the server's own limit), `MaxScramIterations` (100,000; PostgreSQL uses 4,096). Every message length, row length,
field length, column count and SCRAM iteration count is checked against them before the allocation or work it
sizes (`MaxArrayLength` bounds what the driver writes, §3.5); a violation or malformed bytes throw `DatabaseProtocolException` (an iteration count,
`DatabaseConnectionException`) and break the connection. A limit's message names the property, its value, the
declared size and the message type, and the pool logs the eviction as "limit exceeded". The README states the
worst-case read-buffer memory: maximum pool size times `MaxRowBytes`. Each read loop checks the token and the command deadline once per message.

Four fuzz targets in `tests/Darkraise.Fuzzing` (gate 4's one-hour floor is per target): `fuzz.data.postgres.messages`
(the backend message reader over a scripted stream: startup, authentication, row description, data rows, errors),
`fuzz.data.postgres.values` (every value decoder, the first input byte selecting the `ScalarKind`),
`fuzz.data.postgres.scram` (the server-first and server-final parser) and `fuzz.data.postgres.connstring` (the
connection-string and URI parser). The buffer hook (architecture §3.11): the driver takes its buffers
through an internal `DatabaseBuffers` class whose request count and largest request the fuzz oracle reads, as
`CodecBuffers` does for codecs, and the targets assert no request beyond the configured limits. Because
`FuzzOracle` today classes every error that is not a `FileFormatException` as a crash, its hook is thread-static, and
`Darkraise.Data.Drivers` may not reference `Darkraise.IO` (where `AllocationHook` lives): `DatabaseBuffers` carries
its own internal thread-static hook; a `FuzzTarget` names the exception family it may throw (`DatabaseException` for
the four data targets, plus §3.5's `InvalidCastException` for the values target); the oracle installs both hooks;
the targets are entries of `FuzzTargets.All`, which the campaign host, the replay rows and gate 4 read; and each
drives the asynchronous reader over an in-memory stream, so every await completes on the oracle's thread. The
messages target covers every message type of §3.2 and §3.3 (`ParameterStatus`, `NoticeResponse`,
`NotificationResponse`, `NegotiateProtocolVersion`, the copy responses).

### 3.7 Benchmarks

The Darkraise side of `data.postgres.driver.bykey`, `data.postgres.driver.list` and `data.postgres.driver.insert`:
runners in `BenchCommand` over `PostgresSource` with `SSL Mode=Disable`, as the reference connects
(`tools/benchmarks/efcore/BenchContext.cs`), the rows' `managed` keys removed from `rows.json` (benchmark README,
"Adding the Darkraise side"). They are recorded, not gated (gating is R42, epic 29); the miss is reported to the
owner, as programme risk "Driver speed" asks.

### 3.8 One-provider proof (AOT app decision 6)

The postgres behaviour tests live in `tests/Darkraise.Data.Testing/Postgres/`, which `Darkraise.Data.Testing.csproj`
compiles only when the MSBuild property `DataDrivers` (default `postgres`) contains `postgres`, defining
`DATA_DRIVER_POSTGRES`; `BehaviourSuite.All` adds their rows under `#if DATA_DRIVER_POSTGRES`. Both
`Darkraise.Data.AotTests` and `Darkraise.Tests` pass the property through, so the JIT suite and the default AOT
build carry every driver; it is passed on the command line (`-p:DataDrivers=none`), since only a global property
reaches the referenced library. The Linux CI job publishes the AOT app a second time with `DataDrivers=none`, into
its own output directory, before the servers start, and nothing later in the job rebuilds. Both publishes write a
map file (`IlcGenerateMapFile`), and a new step fails unless the same matcher, over the ILC map's mangled names,
finds `PostgresSource` in the default build's map and nothing of `Darkraise.Data.Drivers.Postgres` in the `none`
build's (the positive control keeps the check from passing vacuously), and the default binary is larger. The `Data runs agree` count check compares the default build only. When a second
driver lands, its epic extends the check to "selected one of two".

### 3.9 Tests and CI

- **Unit tests** (`tests/Darkraise.Tests/Data/Drivers`, no server): every codec both ways against byte vectors taken
  from the protocol documentation and from the servers' own `<type>send()` output (no file under `tests/` adapts
  Npgsql; if the plan finds it needs one, it asks the owner for the header form first, gates register row 7); the
  message reader against scripted streams, malformed and over-cap ones included; SCRAM against RFC 7677's vector;
  the parser on every keyword, alias and URI form; the pool against a fake driver (sizes, idle lifetime, FIFO,
  timeout message, eviction, concurrent rent and return, rents whose timeout or token fires as a connection is
  handed over, after which the connection is back in the pool, in-use is zero and every slot is rentable, and an
  open that fails for a waiter releasing its slot).
- **Behaviour tests** (`Darkraise.Data.Testing`, tagged `postgres`, run by `BehaviourSuiteTests` under the JIT and
  by `darkraise-data-tests` under NativeAOT): connect under each TLS mode and each password method, server errors,
  every R15 kind and NULL round-tripped, arrays, batches, transactions at each level, prepared statements, timeout
  and cancellation, and the five idle-rule cases of architecture §3.9 plus a 16-task concurrent rent/return stress,
  each asserting that the next command sees only its own results. The NativeAOT run always follows the xUnit run
  on the same servers (AOT app register row 8), so a behaviour test uses temporary tables, or a schema it creates
  under a random name and drops in `finally`; roles come only from the init script; a test that changes a
  server-wide state restores it. `BehaviourRows.For` keeps only the tests whose name contains one of the
  comma-separated values of `DARKRAISE_DATA_TESTS` (unset: all), so both hosts share the filter (AOT app register
  row 10), and a workflow test asserts no workflow sets it. A guard fails when `Darkraise.dll` holds a
  `Darkraise.Data.Drivers.<Name>` namespace with no `fuzz.data.<name>.*` asset registered (gates register row 6;
  its other two checks are A2 and A6).
- **CI:** `tools/data/compose.yml` gains `postgres-14` beside `postgres-18`, still with tmpfs volumes only (the
  compose check of `servers.py` stays as it is; `postgres-14` mounts its tmpfs at `/var/lib/postgresql/data`, CI
  services spec §3.1). `tools/data/servers.py up` creates a throwaway CA and a server certificate (subject
  alternative name IP `127.0.0.1` only, so `localhost` is the mismatching name of A3) with `openssl` in a
  certificate directory beside the servers file (reused when the project's servers are already running, removed by
  `down`), then `docker compose create`, and copies the certificate, key and `pg_hba.conf` to `/etc/darkraise/` and
  the init script to `/docker-entrypoint-initdb.d/` of each created container with `docker compose cp` (fallback:
  `docker cp` with the id from `docker compose ps -a -q`), outside the data mount: the data directory is a fresh
  tmpfs that `initdb` needs empty, and a file copied under a tmpfs mount point of a created container is hidden
  when the mount appears. Then it starts each container. The service's pinned `command` is one shell line that, as
  root, installs the key in `/etc/darkraise/` owned by `postgres` with mode 0600 and then `exec`s
  `docker-entrypoint.sh postgres -c ssl=on -c ssl_cert_file=/etc/darkraise/server.crt -c
  ssl_key_file=/etc/darkraise/server.key -c hba_file=/etc/darkraise/pg_hba.conf` with the existing WAL settings.
  The plan's CI task proves both images on the dev host, `docker compose cp` into a created container included,
  before any push. The `pg_hba.conf` keeps the `local all all trust` line (the entrypoint's init phase connects over
  the Unix socket with the same settings), the image's loopback `trust` lines (the healthcheck and the version query
  use them) and the `darkraise` role's plain `host` line (the bench reference connects without TLS), and adds
  `hostssl` lines for a `scram` role and a `password` role and a `host` line for an `md5` role, which the init
  script creates under `SET password_encryption = 'md5'` (the test asserts `rolpassword LIKE 'md5%'`, so SCRAM cannot
  stand in for it), and a `scram` role whose non-ASCII password is already in NFKC (A4). The servers file announces
  the CA path and the roles; `DatabaseServer` gains those fields. Both `DARKRAISE_DATA_REQUIRE` lists gain
  `postgres-14` (the workflow test holds them equal to the compose file); the two data steps'
  `--minimum-expected-tests` and their 600 s and 10 min timeouts are set for the grown suite; every step that calls
  `servers.py up` (the bench job's too) runs `tools/ci-tool-check.sh` for `openssl` first.
- **Scripted-server tests** (unit, no container) cover what the real servers cannot show: a server that answers `N`
  to `SSLRequest` (A2), a server that asks for a cleartext password over plaintext (A4), a SCRAM server with a wrong
  signature or a foreign nonce (A5) or an iteration count of 2,147,483,647 (A30), a socket broken after the command
  was written (A29), 40001 and 40P01 (A7), a 0A000 with a non-English message (A12), a server that closes an idle
  connection (A17), a server with small socket buffers or one that never reads (A36), and a cancel held until the
  command's `ReadyForQuery` was read (A15); the write-counting hook of A11 shows what the driver sent.
- **Origins** (gate 9): Npgsql 10.0 (PostgreSQL licence), the release tag current when the first porting task runs,
  written into each header. Adapted, with the three-line header: the SCRAM exchange, the `numeric` codec, the
  keyword and alias table, and the SQLSTATE-to-condition-name table (`PostgresErrorCodes`). Behavioural reference only, no header: the message layouts (from the PostgreSQL
  protocol documentation), the other codecs and the pool. `THIRD-PARTY-NOTICES.md` gains Npgsql's notice in the
  first change that adapts.
- **Registers:** the epic-13 obligations of §3.5 are added to the programme register's row 13 note and the epic-12
  ones to its row 12 note, with dated notes on rows 12 and 13 of architecture §3.15; the data-benchmark-rows
  register's row 9, which also holds the ORM rows, stays deferred with a note that the driver rows are done.

## Acceptance

A1. [test, high] `PostgresSource` built from an options object, from an Npgsql-style string and from a libpq URI naming the same server opens a connection to PostgreSQL 14 and to PostgreSQL 18 in CI, and `SELECT 1` returns 1 on each.
A2. [test, neg, high] With no SSL Mode given, connecting to a CI server whose certificate the trust store does not accept fails with `DatabaseConnectionException` whose message names `RemoteCertificateChainErrors`, and connecting to a scripted server that refuses TLS fails with a message containing `SSL Mode=Disable`; neither sends the password.
A3. [test, high] `SSL Mode=VerifyFull` with `Root Certificate` set to the CI CA connects; the same with a host name the certificate does not carry fails with a message naming `RemoteCertificateNameMismatch`; `VerifyCA` with that host name connects; `Trust Server Certificate=true` connects without the CA, and together with `VerifyFull` throws `ArgumentException`.
A4. [test, high] The `scram` and `password` roles, and a `scram` role with a non-ASCII password already in NFKC (under the JIT host and the NativeAOT app), authenticate over TLS, and the `md5` role, whose stored password starts with `md5`, authenticates through MD5; a scripted server asking for a cleartext password over plaintext gets no `PasswordMessage`, and the driver's exception names the refusal.
A5. [test, neg, high] A SCRAM server-final message with a wrong server signature, and a server-first nonce that does not begin with the client nonce, each fail the connection with `DatabaseConnectionException`.
A6. [test, neg, high] No log line, exception message or `ToString` result produced while connecting, failing to connect, parsing a connection string, executing or failing a command contains the password, and none contains a parameter value unless `Log Parameters=true` or `Include Error Detail=true`, including a command whose `$1::jsonb` cast fails on an invalid value and the `InvalidCastException` and `ArgumentException` messages of §3.3 and §3.5 (a range failure names the column and types, not the number).
A7. [test, high] A server error carries its SQLSTATE in `DatabaseServerException.SqlState` (a unique violation reads `23505`), `Detail` is null unless `Include Error Detail=true`, and 40001 and 40P01 (from the scripted server) set `IsTransient`; a wrong password and a failed certificate validation raise `DatabaseConnectionException` with `IsTransient` false, the wrong password's server error as inner exception.
A8. [test, high] Each R15 kind, and NULL for each, round-trips through a parameter and a result column of its written type; `String` also reads from `varchar`, `bpchar`, `json` and `jsonb`; `Int64` reads from `int2` and `int4`.
A9. [test, neg, high] A getter whose kind does not accept the column's type, or a typed getter on NULL, throws `InvalidCastException` naming the column and the server type; a `DateTime` of `Kind` `Local` as a parameter, and an `AddArray<DateTime>` mixing `Utc` and `Unspecified` elements, throw `ArgumentException` before any I/O.
A10. [test, high] For every kind, an `AddArray` parameter with at least two elements (and a null where the element type allows one) returns its elements through `SELECT unnest($1)`; an `int[]` and a `string[]` parameter (with a null element) also work in `col = ANY($1)`; a `string` parameter inserted into a `jsonb` column with `$1::jsonb` reads back equal.
A11. [test, high] A batch of three statements is one round trip (counted by a test hook on the connection's writes) and reports each statement's `RecordsAffected`; when its second statement fails, the exception's `StatementIndex` is 1 and the first statement's effect is rolled back outside an explicit transaction.
A12. [test, high] A command executed twice on one connection is prepared on the second execution and executes without `Parse` or `Describe` from then on; more than `Max Auto Prepare` distinct statements keep the cache at that size; after a server-side `DEALLOCATE ALL`, and after an `ALTER TABLE` that changes a prepared query's result type, the next execution outside a transaction succeeds and inside one throws `DatabaseServerException`, and the one after that succeeds; a scripted 0A000 with a non-English message is recognised the same way.
A13. [test, high] Each isolation level of §3.3 begins a transaction whose `current_setting('transaction_isolation')` matches; `Snapshot` throws `NotSupportedException` with no I/O; disposing an uncommitted transaction rolls it back; `CommitAsync` on a transaction whose statement failed throws `DatabaseException` saying it was rolled back.
A14. [test, high] `SELECT pg_sleep(10)` with a 1-second command timeout throws `DatabaseTimeoutException` within 8 seconds, and a cancelled token throws `OperationCanceledException`; in both cases the next command on a connection from the same pool succeeds and sees only its own result.
A15. [test, high] The five idle-rule cases of architecture §3.9 (the fifth with a result under `MaxDrainBytes`, plus an over-cap variant that sees 25P02 or a broken connection, never another command's rows), and a sixth where a test hook holds the timeout's `CancelRequest` until the command's `ReadyForQuery` was read and the connection is then closed, each leave the next command, on whatever connection the pool hands out, seeing only its own results and no 57014.
A16. [test, high] Sixteen tasks renting, using and returning connections from a pool of maximum size 4 for 2,000 operations end with every operation correct, no connection beyond 4 ever open, and the pool idle.
A17. [test, high] A rent that waits longer than the timeout throws `DatabaseTimeoutException` whose message names host, database, maximum size, connections in use and waiters; idle connections past the idle lifetime close down to the minimum size; over the scripted server, after the server closes an idle connection, the next rent succeeds with no exception reaching the caller, and the eviction is logged with its reason.
A18. [test, high] After a session changes a setting (`SET search_path`) and returns its connection, the next renter sees the default setting, and the connection's prepared statements are still prepared.
A19. [test, neg, high] Each fuzz target runs its committed seeds with no exception other than a `DatabaseException` subclass (and, for the values target only, the `InvalidCastException` of §3.5), no hang beyond the oracle's bound, and no `DatabaseBuffers` request above the limits it set.
A20. [test, neg, high] A message, row, field or column count one above its `DatabaseLimits` cap fails with `DatabaseProtocolException`, whose message names the limit property, its value and the declared size, before a buffer of that size is requested; an `AddArray` one above `MaxArrayLength` throws `ArgumentException` naming the limit before any I/O, and the connection stays usable.
A21. [test, high] Over a scripted in-memory stream holding all 1,000 rows (buffer refills included), reading 1,000 rows of three `int4` columns allocates no more per row after the first than the values returned (measured with `GC.GetAllocatedBytesForCurrentThread`: zero bytes for the three `int4` getters), and repeated executions of a prepared one-row query allocate the same bytes whether it returns one column or ten, beyond the values read; the socket figure is the bench rows' `allocBytesPerOp` reported under A27.
A22. [test, neg, high] The guard tests of architecture §3.10 pass over `Darkraise.dll` with the driver in it, and the core build adds no warning.
A23. [test, high] The NativeAOT data test app passes its postgres behaviour tests on linux-x64 in CI with the same total and skipped counts as `BehaviourSuiteTests`.
A24. [test, neg, high] The app published with `DataDrivers=none` holds no type of `Darkraise.Data.Drivers.Postgres` in its map file, the same matcher finds `PostgresSource` in the default build's map, and the default build is larger.
A25. [test, high] An unknown keyword, an unsupported Npgsql keyword and `sslmode=allow` each throw `ArgumentException` naming it; a string with a password and an unknown keyword throws a message that does not contain the password; the parsed options' `ToString` shows `Password=***`.
A26. [test, high] `src/Darkraise/Data/README.md` has a driver section whose sample equals the test body between `// README:postgres-driver` and `// README:end` (gate 8), and every public type in `Darkraise.Data.Drivers*` is XML-documented (CS1591 an error).
A27. [test, high] The three driver benchmark rows run their Darkraise side in a `bench=true` dispatch and report ratio and allocations; a ratio above 1.2x is recorded, not failed (decision 6).
A28. [test, high] The pool's four `db.client.connection.*` counters report the values the stress test of A16 implies at its end (zero used, zero pending, at most 4 idle).
A29. [test, neg, high] A socket broken after a command's bytes were written yields `DatabaseConnectionException` with `OutcomeUnknown` true and `IsTransient` false; one broken before the write completed yields `IsTransient` true.
A30. [test, neg, high] A scripted SCRAM server sending `i=2147483647` fails the connection with `DatabaseConnectionException` naming `MaxScramIterations`, within 1 second.
A31. [test, high] A `DateTime` of `Kind` `Utc` into `timestamptz` and of `Kind` `Unspecified` into `timestamp` read back equal under `SET TIME ZONE 'America/New_York'`.
A32. [test, high] An idle pooled connection whose last session took `pg_advisory_lock(1)` still holds it until its next use, after which the lock is free (the documented difference of §3.4).
A33. [test, high] Run twice in succession against the same servers (the xUnit host, then the NativeAOT app, as CI does), the postgres behaviour tests pass both times.
A34. [test, high] With `DARKRAISE_DATA_TESTS` naming one test, the row source yields only that test's rows, and all rows when it is unset.
A35. [test, neg, high] A guard fails when `Darkraise.dll` holds a `Darkraise.Data.Drivers.<Name>` namespace with no `fuzz.data.<name>.*` asset registered.
A36. [test, neg, high] Over a loopback scripted server with small socket buffers, a batch whose requests and responses each exceed 1 MiB completes, and against a server that never reads it fails with `DatabaseTimeoutException` at the command timeout.

## Riskiest assumption

That a BCL-only driver reaches the speed bar's neighbourhood: the R8 driver rows within 1.2x of Npgsql at steady
state with zero allocation per row (programme risk "Driver speed"). Evidence: none yet; unverified — the plan's
first task that reads rows (the reader and the `int4`, `int8` and `text` codecs) runs the `data.postgres.driver.bykey`
and `.list` rows locally against `postgres-18` before the remaining codecs, the pool and TLS are built, so a miss
reaches the owner while the design can still change; a ratio above 2x there stops the plan for a ruling
(decision 6).

Second, cheap and checked: `openssl` exists for the CI certificate (`/usr/bin/openssl`, OpenSSL 3.5.6, dev host,
2026-11-30; the pool hosts run the same image family, unverified until the end-of-epic push, since there is no early
CI run, decision 9; `tools/ci-tool-check.sh` makes a missing `openssl` fail by name).

## Critic findings

Architecture critic, 2026-11-30 (`.dforge/critic-2026-11-30-data-postgres-driver-design-report.md`): 0 Blocker,
7 High, 9 Medium, 5 Nit; every finding is fixed in the spec.

- High, `IsTransient` lets the ORM replay a write: split into `IsTransient` and `OutcomeUnknown` (§3.1, §3.4, A29).
- High, `DataDrivers=none` cannot remove the driver: the postgres behaviour tests compile under
  `DATA_DRIVER_POSTGRES` in `Darkraise.Data.Testing` (§3.8).
- High, certificates and `pg_hba.conf` against the tmpfs-only compose check and key ownership: `docker compose cp`
  into created containers, the key installed 0600 by the service's command, loopback trust kept (§3.9). Fable
  rejected the key's place in part (Review rulings, C3): the files now live in `/etc/darkraise/`, outside the
  data mount.
- High, A4 exercised neither MD5 nor the cleartext refusal: an `md5` role created under
  `password_encryption = 'md5'`, the refusal proven against a scripted server (§3.9, A4).
- High, uncapped SCRAM iterations: `DatabaseLimits.MaxScramIterations` (§3.2, §3.6, A30).
- High, the primary server message quotes values after a cast: `Exception.Message` carries codes and object names
  only unless `Include Error Detail=true` (§3.2, A6).
- High, `DateTime`'s value-dependent type: the dialect never casts it and the ORM rejects a mismatched `Kind`,
  an obligation of epic 13 (§3.5, A31).
- Medium: reset on next use documented as a difference with a test (§3.4, A32); a late cancel breaks the connection
  (§3.3, A15); 26000 and 0A000 retried outside a transaction only (§3.3, A12); `Describe` once per prepared
  statement (§3.3, A21); bench runners use `SSL Mode=Disable` (§3.7); a scripted no-TLS server and the certificate's
  SAN (§3.9, A2, A3); four fuzz targets named (§3.6); Npgsql 10.0 and the adapted files named (§3.9); limit
  messages name the limit (§3.6, A20).
- Nit: `db.client.connection.state`; Unix-socket hosts refused; `PostgresSourceOptions.Parse`; timeout precedence,
  zero and the cancel socket's TLS; the field cap inside the message cap, worst-case memory in the README.

## Review rulings

Fable spec review, round 1, 2026-11-30 (`.dforge/spec-review-2026-11-30-data-postgres-driver-design-1-report.md`):
38 rulings, 4 undecided (asked at the spec review), 0 Blocker and 0 High left open, so no second round. Each ruling
is applied in the section named.

- C1, critic High 1 accepted with gaps — `IsTransient` also needs a cause that clears by itself (not a wrong password or a failed certificate), `FATAL`/`PANIC` after the write sets `OutcomeUnknown`, connect failures are `DatabaseConnectionException` with the server error inner (§3.1, §3.2, A7).
- C2, critic High 2 accepted with a gap — the map check gets a positive control (`PostgresSource` in the default map), `-p:DataDrivers=none` on the command line, its own output directory (§3.8, A24).
- C3, critic High 3 rejected in part — certificate, key and `pg_hba.conf` in `/etc/darkraise/` named by `-c ssl_cert_file`/`ssl_key_file`/`hba_file`, init script in `/docker-entrypoint-initdb.d/`, `local all all trust` kept, proved on the dev host before any push (§3.9).
- C4, critic High 4 accepted as written (§3.9, A4).
- C5, critic High 5 accepted — a foreign server-first nonce fails the connection; the README tells a server above 100,000 iterations to raise `MaxScramIterations` (§3.2, A5).
- C6, critic High 6 accepted with a gap — the condition-name table is adapted from Npgsql's `PostgresErrorCodes`; cast and argument messages carry no value (§3.2, §3.9, A6).
- C7, critic High 7 accepted with a gap — `AddNull(DateTime)` writes `timestamptz`; `AddArray<DateTime>` picks its type from uniform kinds and throws on mixed ones (§3.5, A9).
- F1, High — register rows 12 to 14 (second-run rule, one-test filter, R4/R5 machine checks), test isolation rules, `DARKRAISE_DATA_TESTS`, A33 to A35 (§2, §3.9).
- F2 — arrays tested for every kind through `unnest`; which `T` `AddArray<T>` accepts (§3.5, A10).
- F3 — unit-test vectors from the protocol documentation and the servers' `send()` output, no test file adapts Npgsql (§3.9).
- F4, High — large writes flushed in parts while reading; deadline and token bound writes too; A36 (§3.3).
- F5 — 65,535 parameters, `Int32.MaxValue` messages and U+0000 in C-strings rejected before I/O (§3.3).
- F6 — timeout and cancel outcomes defined; registration disposed before a command ends; cancel socket read to its end, sent to the same address under the same TLS; A15's sixth case made deterministic (§3.3, A15).
- F7 — `Command Timeout` bounds each wait for the server (§3.3).
- F8 — the idle rule's drain, cancel, break order; 25P02 inside a transaction documented; A15's fifth case split (§3.4, A15).
- F9 — prepared entries count after `ParseComplete`, `Close` leads the next pipeline, 0A000 recognised by routine, re-run only before any result reached the caller, defaults' difference from Npgsql documented (§3.3, A12).
- F10 — an error in the reset prefix breaks the connection with `OutcomeUnknown` (§3.4).
- F11 — an idle connection readable at rent (`Socket.Poll`) is discarded and logged; A17's last clause over the scripted server (§3.4, A17).
- F12 — `CommitAsync` throws when the tag is `ROLLBACK` (§3.3, A13).
- F13 — protocol 3.0, one unbuffered `SSLRequest` byte, asynchronous messages anywhere, `COPY` responses handled, severity from `V` (§3.2, §3.3, §3.6).
- F14 — SCRAM password normalisation to NFKC when the runtime can; a non-ASCII `scram` role (§3.2, §3.9, A4).
- F15 — `Trust Server Certificate` with `VerifyCA`/`VerifyFull` throws; no environment or password file; `Username` and host required; revocation not checked (§3.2, A3).
- F16 — a parse failure never echoes its input (§3.2, A6, A25).
- F17 — A2 and A3 assert the `SslPolicyErrors` name; every resolved address is tried (§3.2, A2, A3).
- F18 — every unrepresentable finite value throws `InvalidCastException`; A19 allows it for the values target (§3.5, A19).
- F19 — `DatabaseBuffers`' own hook, per-target exception family, `FuzzTargets.All`, in-memory async driving (§3.6).
- F20 — `MaxArrayLength` is a write cap with `ArgumentException` (§3.5, §3.6, A20).
- F21 — strict UTF-8 both ways (§3.5).
- F22 — the dialect also casts selected columns the codec does not read; obligations noted on architecture §3.15 rows 12 and 13 (§3.5, §3.9).
- F23, Nit — sub-microsecond ticks truncated; `numeric` scale follows the adapted codec (§3.5).
- F24 — A21 measured over an in-memory stream; the socket figure comes from the bench rows (A21).
- F25 — pool hand-off races and a failed open for a waiter tested against the fake driver (§3.9).
- F26, Nit — A7 scripted 40001/40P01, A11 `RecordsAffected` and the batch's sum, A14 within 8 seconds, A17 eviction logged (§3.1, A7, A11, A14, A17).
- F27, Nit — `postgres-14` in both `DARKRAISE_DATA_REQUIRE` lists, suite counts and timeouts, certificate directory lifecycle, `openssl` tool check (§3.9).
- F28, Nit — internals to `Darkraise.Data.Testing`, `DRDATA001` in `NoWarn` (§3.1).
- F29, Nit — a `Meter` per source, source disposal, write buffer shrinks, `BEGIN` pipelined with the first command (§3.3, §3.4).
- F30, Nit — benchmark register row 9 stays deferred with a note (§3.9).
- F31, Nit — Execution strategy and Riskiest assumption aligned with the Early CI answer (header, Riskiest assumption).
