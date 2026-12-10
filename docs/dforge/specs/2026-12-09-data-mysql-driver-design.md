# MySQL driver — design

**Written 2026-12-09** for data epic 20 (programme spec `docs/dforge/specs/2026-11-28-data-module-design.md`, R33) on
`feat/data-mysql-driver`, cut from `master` at `d6493844d` in `../darkraise-framework-ef`.
Register: `docs/dforge/registers/2026-12-09-data-mysql-driver.md`.

**Execution strategy:** sequential — inline execution: one plan, executed inline on `feat/data-mysql-driver` in
`../darkraise-framework-ef`; each task verified by a filtered `tools/test.sh --project core` run (and, for server
tests, the database containers of `tools/data/servers.py`) on the dev host under the memory cap; the branch is pushed
for CI at the end of the epic.

**Depth:** full — risk,new-subsystem

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-09).

1. **Process.** The full dforge flow, as for every data epic (owner rule 2026-11-29); fast mode was not offered.
2. **Server versions.** Asked which servers the driver supports and CI tests, given that MySQL 8.0 reached end of
   life in April 2026 and 9.7 has been the LTS line since 21 April 2026. Answer: **"8.4 and 9.7 (Recommended)"** —
   both LTS lines; R33 and the D4 stage exit of the programme spec are amended to read "MySQL 8.4 and 9.7" in this
   epic's first change; 8.0 is neither tested nor refused. `mysql_native_password` exists in 8.4 only (off by
   default, switched on in CI) and is tested there.
3. **Connection strings.** Answer: **"MySqlConnector keywords (Recommended)"** — MySqlConnector's keywords and
   aliases for every option the driver has; no URI form. An unknown or unsupported keyword throws naming it.
4. **Guid on the wire.** MySQL has no UUID type. Answer: **"CHAR(36) default, Binary16 option (Recommended)"** —
   `GuidFormat` (MySqlConnector's keyword) is `Char36` (default) or `Binary16`; reading accepts both forms.
5. **The pool's state reset, batch semantics and parameterless commands.** **Approach:** advisor — load-bearing (the
   pool reset decides whether the per-connection prepared-statement cache survives a rent, which decides the
   `bykey` ratio; the batch semantics are consumed by the ORM's saving). Report:
   `.dforge/approaches-mysql-reset-batch-advisor-report.md`. Verdicts: the tracked reset (§3.5) sound with two
   additions (the driver ignores the session-state data on its own statements; a wider probe), parameterless commands
   through the text protocol (§3.4) sound with two additions (`CLIENT_MULTI_RESULTS` and `CLIENT_PS_MULTI_RESULTS`;
   the two codec sets tested against each other), and the batch design **wrong** as drafted: after a deadlock InnoDB
   rolls back the whole transaction, so statements pipelined behind the failed one would autocommit. Fixed in §3.4:
   every transaction the driver opens runs with `autocommit=0`, and a transaction a statement ended refuses work
   until it is rolled back. Its adjacent finding 15 is taken: `RowReader.LastInsertId` (§3.1).
6. **Default TLS mode** (not asked: the repository answers it, PostgreSQL driver decision 2). TLS with full
   certificate and host-name validation when the caller names no mode; `SslMode=Required` validates here
   (MySqlConnector's does not), and the driver's own keyword `Trust Server Certificate=true` is the documented way
   back.

7. **Spec review answers** (2026-12-09, after both Fable rounds). A39: **"Prepare all (Recommended)"** — every
   caller statement the server accepts is prepared, `COM_QUERY` only for the driver's own statements, scripts and
   statements the server refuses to prepare (§3.4); this supersedes decision 5's text protocol for parameterless
   commands. A37: **"Allowlist (Recommended)"** — the identifier-only allowlist of §3.3. A38: **"UTC in DATETIME
   (Recommended)"** — §3.6 as written. Early CI: **"No early run (Recommended)"**.

Early CI: none

Finish and worktree follow the owner's standing rules and were not asked: a green data branch is merged into local
`master` in the primary checkout with no push (owner, 2026-11-29), and data work runs only in
`../darkraise-framework-ef`, on a branch in place (`CLAUDE.md`, owner rule 2026-11-29).

Finish: merge

Worktree: in-place

## 1. Goal

`Darkraise.Data.Drivers.MySql`: a BCL-only, NativeAOT-clean, asynchronous MySQL client under the driver contract of
architecture §3.2, usable without the ORM, that the MySQL provider (epic 21, R34) builds on, fast enough that its R8
driver rows can be gated later (R42).

## 2. Scope

In: R33 for MySQL 8.4 and 9.7 (decision 2); the contract amendments of §3.1; the Darkraise side of
`data.mysql.driver.bykey`, `.list` and `.insert` (data-benchmark-rows register row 10); fuzz targets for every parser
(R4); MySQL behaviour tests in `Darkraise.Data.Testing`; MySQL 8.4 and 9.7 in CI with TLS and both password
methods; the one-provider proof extended to "selected one of two" (PostgreSQL driver spec §3.8).

Out, each a candidate row: MariaDB (refused at connect, §3.2), MySQL 8.0 and older, Unix-domain sockets and named
pipes, several hosts in one string, compression (`CLIENT_COMPRESS`, zstd), `LOAD DATA LOCAL INFILE` (refused, §3.2),
the X Protocol, `sha256_password`, `mysql_clear_password`, LDAP, Kerberos and other enterprise plugins, client
certificates, a caller certificate-validation callback, `COM_STMT_SEND_LONG_DATA` (a parameter is bounded by the
server's `max_allowed_packet`), query attributes, `resultset_metadata=NONE`, and arrays as parameters (MySQL has no
array type; §3.6). MySQL on the Windows dispatch stays deferred (data-ci-services register row 4, data-aot-test-app
register row 5). Anything the ORM needs (dialect, provider, `UseMySql`, the `orm` benchmark rows) is epic 21's.

## 3. Design

### 3.1 Files, layering and contract amendments

`src/Darkraise/Data/Drivers/MySql/` holds the driver: `MySqlSource`, `MySqlSourceOptions`, `MySqlSslMode`,
`MySqlGuidFormat`, `ConnectionStrings/` (keyword table and parser), `Protocol/` (packet framing, packet reader and
writer, column definitions, OK/ERR/EOF and session-track parsing), `Authentication/` (`caching_sha2_password`,
`mysql_native_password`, the RSA exchange, auth switch), `Types/` (one binary and one text codec per `ScalarKind`),
and the internal connection, command, batch, reader, parameter writer, transaction, cancellation and pool driver.
Every public type carries `[Experimental("DRDATA001")]` and XML documentation (CS1591 an error in the folder). The
guard scanner of architecture §3.10 binds from the first type: the driver references only `Drivers`,
`Darkraise.Logging` and the BCL, and nothing in `Drivers.Postgres`. `LogText` is already in `Drivers` and is used as
it is. Two PostgreSQL pieces are extracted into `Drivers`, which edits the merged driver (Fable F18):

- From `TlsNegotiation`: the certificate validation and the trust-root loading (system store or a PEM file). The TLS
  request (PostgreSQL's `SSLRequest` and its one-byte answer, MySQL's `CLIENT_SSL` handshake), the switch over each
  driver's own SSL-mode enum and the keyword names in messages stay per driver.
- From `WritePump`: the bounded send that flushes a large write in parts while answers are read, over a small
  read-ahead abstraction. Each driver keeps its own rule for where a pipeline's answers end: PostgreSQL counts
  `ReadyForQuery` messages; MySQL, which has no such message, counts one final answer per command it wrote (an OK,
  ERR or end-of-rows packet without `SERVER_MORE_RESULTS_EXISTS`; a `COM_STMT_CLOSE` has none). The abstraction adds
  no interface call and no allocation per send.

The PostgreSQL suite stays as it is and passes after the extraction, and the PostgreSQL driver's three benchmark rows
are re-measured beside it, the change reported if a ratio moves by more than its run-to-run noise.

The contract keeps its shape; this epic amends it as follows, written back into architecture §3.2 in the same change
(the contract is each driver epic's to amend while the module is experimental):

- `DatabaseServerException.ErrorNumber` (`int?`): the server's error number (MySQL's error code; null for
  PostgreSQL). For MySQL, `SqlState` is the ERR packet's SQLSTATE, `Severity` is `ERROR`, and `Detail`, `Hint`,
  `Position`, `SchemaName`, `TableName`, `ColumnName` and `ConstraintName` are null (MySQL sends none of them).
- `RowReader.LastInsertId` (`long`): the `last_insert_id` of the current statement's OK packet, 0 when it reported
  none; the PostgreSQL reader returns 0. MySQL has no `RETURNING`, so the MySQL provider reads generated keys here
  (advisor finding 15). For a multi-row `INSERT` it is the first generated value, and 0 when the statement supplied
  every key; a value above `long.MaxValue` (an unsigned `BIGINT` key) makes the getter throw `InvalidCastException`
  naming `LastInsertId`. Before the current statement's result has been read to its end it returns 0.
- `DatabaseBatch`'s documentation and `DatabaseConnection.CreateBatch`'s summary read "as few round trips as the
  protocol allows" instead of "one round trip" and state each driver's semantics after a failed statement (§3.4);
  `StatementIndex` counts only the caller's statements.
- `DatabaseServerException.MessageText`'s documentation states each driver's redaction rule (PostgreSQL: SQLSTATE
  class 22; MySQL: §3.3), and the `IsTransient` sentence "inside an explicit transaction it means the transaction is
  lost" gains the MySQL exception: after 1205 with `innodb_rollback_on_timeout` off the transaction survives and the
  caller rolls back before a replay.
- `MySqlSource`'s default `DatabaseLimits` sets `MaxColumns` to 4,096 (MySQL's per-table column limit); limits a
  caller passes are used as given. `MaxScramIterations` and `MaxArrayLength` do not apply to MySQL.

Project plumbing: `Darkraise.Data.Testing.csproj`'s `DataDrivers` property (default `postgres`) becomes
`postgres,mysql` by default and defines `DATA_DRIVER_MYSQL` when it contains `mysql`; MySQL behaviour tests live in
`tests/Darkraise.Data.Testing/Behaviour/MySql/` under that symbol.

### 3.2 Connecting

**Transport.** TCP only (`Socket` plus `NetworkStream`); a host name is resolved and each address tried in order
inside the connect `Connect Timeout` (default 15 s). Packets: a 3-byte length and a 1-byte sequence id; a logical
packet of 16 MiB − 1 or more continues in the next physical packet and is reassembled; the sequence id is checked on
every packet, and a mismatch is a `DatabaseProtocolException` that breaks the connection.

**Handshake.** The server's first packet must be `HandshakeV10` (protocol 10) or an ERR packet, which at this stage
carries no SQLSTATE marker (1040 too many connections, 1129 host blocked, 1130 host not allowed); it becomes the
`DatabaseServerException` inner to the `DatabaseConnectionException`, its `SqlState` reported as `HY000`, and the
packets fuzz target covers this form. A version string containing
`MariaDB`, or a major version below 8, fails with `DatabaseConnectionException` naming the version (MariaDB is a
candidate row); 8.4 and 9.7 are tested, other 8.x and later versions are allowed and untested, and the README says
so. The server must offer `CLIENT_PROTOCOL_41`, `CLIENT_PLUGIN_AUTH`, `CLIENT_DEPRECATE_EOF` and
`CLIENT_SESSION_TRACK`; a server without one fails naming it. `CLIENT_SECURE_CONNECTION` (renamed
`CLIENT_RESERVED2` and deprecated in MySQL 8) is set by the client but not required of the server. The client sets
those five plus `CLIENT_LONG_PASSWORD`, `CLIENT_LONG_FLAG`, `CLIENT_TRANSACTIONS`, `CLIENT_MULTI_RESULTS`,
`CLIENT_PS_MULTI_RESULTS` (a `CALL` returning rows needs both, advisor finding 12),
`CLIENT_PLUGIN_AUTH_LENENC_CLIENT_DATA`, `CLIENT_CONNECT_ATTRS`, `CLIENT_CONNECT_WITH_DB` when a database is named,
`CLIENT_FOUND_ROWS` unless `Use Affected Rows=true` (MySqlConnector's default: an `UPDATE` reports the rows it
matched, which the ORM's affected-row checks need), and `CLIENT_SSL` when TLS is used. It never sets
`CLIENT_MULTI_STATEMENTS` at the handshake (§3.4), `CLIENT_LOCAL_FILES`, `CLIENT_COMPRESS` or
`CLIENT_ZSTD_COMPRESSION_ALGORITHM`. The character set is `utf8mb4` with collation 255 (`utf8mb4_0900_ai_ci`).
Connect attributes: `_client_name=Darkraise.Data`, `_client_version`, and `program_name` from `Application Name`.

A `LOCAL INFILE` request (a `0xFB` result header) from a server is answered by breaking the connection with
`DatabaseProtocolException`; the driver never opens a file a server names.

**TLS** (`MySqlSslMode`, MySqlConnector's names): `None`, `Preferred` (TLS when the server offers `CLIENT_SSL`,
plaintext when it does not, the certificate validated whenever TLS is used), `Required` (the default; TLS or fail;
chain and host name validated), `VerifyCA` (chain only), `VerifyFull` (chain and host name). The client sends the
short `SSLRequest` packet, then `SslStream` over the same stream, then the full handshake response under TLS.
Validation uses the system trust store, or the PEM file of `SslCa`, which replaces it. The only ways to weaken
validation are `Trust Server Certificate=true` (none at all; together with `VerifyCA` or `VerifyFull` it throws
`ArgumentException`) and choosing `VerifyCA`, `Preferred` or `None`. A server without `CLIENT_SSL` under `Required`
fails with `DatabaseConnectionException` whose message names `SslMode=None`; a failed validation names the
`SslPolicyErrors` and `SslCa`/`Trust Server Certificate`, and says that MySqlConnector's `Required` and `Preferred`
do not validate while this driver's do (a stock server's self-signed certificate fails here). TLS 1.2 and 1.3 only; revocation not checked (README).

**Authentication.** The plugin the server names in the handshake, or in an auth switch request, is one of:

- `caching_sha2_password`: the scramble response (SHA-256 of the password XORed with SHA-256 of the double hash and
  the 20-byte nonce). The server answers fast-auth success (`0x03`) or full authentication (`0x04`). Full
  authentication over TLS sends the password NUL-terminated; over plaintext it uses RSA-OAEP (SHA-1) with the
  server's public key, taken from `Server RSA Public Key File` when given, else requested from the server only when
  `Allow Public Key Retrieval=true` (default false, as in MySqlConnector, since a key fetched over plaintext can be
  substituted); with neither, the connection fails naming both options and sends nothing further.
  The password is XORed with the nonce before encryption. A PEM that does not parse or a modulus above 16,384 bits
  fails the connection.
- `mysql_native_password`: SHA-1 scramble (8.4 with the plugin switched on).
- Anything else (`sha256_password`, `mysql_clear_password`, `auth_socket`, LDAP, Kerberos, an unknown name) fails
  with `DatabaseConnectionException` naming the plugin, and no password or scramble is sent for it.

An empty password sends an empty response. The nonce must be 20 bytes; another length is a protocol error. The
password is held in the options only, sent as UTF-8 (MySQL does no normalisation), and never logged, put in a message
or returned by `ToString` (R5).

**Session setup.** After authentication the driver sends, in one write, `SET NAMES utf8mb4 COLLATE
utf8mb4_0900_ai_ci`, `SET SESSION session_track_state_change=ON, session_track_schema=ON,
session_track_transaction_info=STATE, autocommit=1, completion_type=NO_CHAIN` and `SELECT
@@innodb_rollback_on_timeout, @@max_allowed_packet, @@activate_all_roles_on_login` (one round trip), keeping the
three values for §3.4 and §3.5 (the first and third are global; the driver caches what the server reported). The
same setup runs after every `COM_RESET_CONNECTION` (§3.5), which reinitialises session variables, the character set
the handshake's collation byte chose included, from the global values. `autocommit` and `completion_type` are pinned
because the whole transaction design assumes them: a server whose configuration or `init_connect` turns autocommit
off would otherwise leave a lone write uncommitted, report it as done and roll it back at the pool's idle rule
(critic Blocker), and `completion_type=RELEASE` would disconnect at every `COMMIT`. Every statement outside a driver
transaction runs with autocommit on. The driver changes no other session setting: `time_zone`, `sql_mode` and the
isolation default stay the server's (§3.6).

Every failure before the session setup completes is a `DatabaseConnectionException`; when the server reported it
(1045 access denied, 1049 unknown database, 1040 too many connections), the `DatabaseServerException` is its inner
exception.

**Options and connection strings.** `MySqlSourceOptions` is a plain options class; `MySqlSource` is built from it or
from a string, and `MySqlSourceOptions.Parse(string)` returns the options. MySqlConnector's keywords and aliases
(case-insensitive, spaces ignored, as MySqlConnector parses them) for `Server` (aliases `Host`, `Data Source`,
`Address`, …), `Port` (3306), `User ID`, `Password`, `Database`, `SslMode`, `SslCa`, `Connect Timeout`,
`Default Command Timeout` (30 s), `Cancellation Timeout` (2 s), `Application Name`, `Pooling`, `Minimum Pool Size`,
`Maximum Pool Size` (100), `Connection Idle Timeout` (180 s, MySqlConnector's), `Connection Reset` (true),
`Allow Public Key Retrieval`, `Server RSA Public Key File`, `GuidFormat` (`Char36` or `Binary16`; MySqlConnector's
other values throw naming the keyword) and `Use Affected Rows`; and the driver's own keywords, listed as such in the
README: `Trust Server Certificate`, `Max Auto Prepare` (64), `Include Error Detail`, `Log Parameters`,
`Connection Pruning Interval` (10 s). A keyword MySqlConnector has that the driver does not support (`Load Balance`,
`Compress`, `Allow Load Local Infile`, `Connection Protocol`, `Pipe`, `Server SPN`, a server list, …) or one nobody has
throws `ArgumentException` naming it; so do a `Server` holding a comma or starting with `/`. A failure to parse names
the keyword only, never the string or a value; `User ID` and `Server` are required; the options' `ToString` prints
`Password=***`. The driver reads no environment variable and no option file. The README lists the MySqlConnector
keywords ported strings commonly carry that the driver refuses, and why (`CharSet`: the driver always uses
`utf8mb4`; `Allow User Variables`: commands are never rewritten, so `@v` needs no permission; `Convert Zero
DateTime`: zero dates always throw; `Treat Tiny As Boolean`: `GetBoolean` and `GetInt16` both read `TINYINT`).

### 3.3 Server errors

An ERR packet becomes `DatabaseServerException` with `ErrorNumber`, `SqlState` and the redaction below. MySQL's
messages quote values in many errors that are not SQLSTATE class 22 (1062 duplicate entry, 1366 incorrect value,
1292 truncated value, 3819 check constraint), so with `Include Error Detail=false`, the default, `Exception.Message`
holds the error number, its symbol (`ER_DUP_ENTRY`, from a table adapted from MySqlConnector's `MySqlErrorCode`) and
the SQLSTATE, and `MessageText` is null, except for an allowlist of errors whose message arguments are identifiers
only (1046, 1049, 1050, 1051, 1054, 1060, 1061, 1091, 1146, 1305 and the plan's additions checked against the 8.4 and
9.7 message templates), whose text both carry; a syntax error (1064) quotes SQL text near the error and is not on the
list. With `Include Error Detail=true` every error carries the server's text (A37).

`IsTransient` (true only when the server did not apply the work and the cause can clear by itself): a socket-level
connect failure, a pool timeout, a write that failed before the command was fully sent, 1213 (deadlock), 1205 (lock
wait timeout), and at connect 1040 and 1053. It is false for 1045, 1049, an unsupported plugin, a TLS failure and a
failed validation. Inside an explicit transaction `IsTransient` means the transaction is lost (§3.4: after 1213, and
after 1205 when `innodb_rollback_on_timeout` is on, the driver marks it so; after 1205 otherwise the caller still
rolls back before a replay). `OutcomeUnknown`: the connection broke after the command was written, or the server
closed it with an ERR after the write (1053 server shutdown, 4031 inactivity disconnect).

### 3.4 Executing

**Placeholders and protocols.** Commands take MySQL's own SQL with positional `?` placeholders and are never
rewritten. Every caller command and batch statement, with or without parameters, runs through the binary prepared
protocol (`COM_STMT_PREPARE`, `COM_STMT_EXECUTE` with every parameter's type and value in binary, binary result
rows), so a value reads the same whether or not its command had a parameter (decision 7, A39). Only three kinds of
statement run through `COM_QUERY`, their rows decoded by the text codecs: the driver's own statements (session setup,
resets, the transaction and wrap statements); `ExecuteScriptAsync`'s scripts; and a parameterless statement the
server refused to prepare (1295: `SAVEPOINT`, `START TRANSACTION`, `LOCK TABLES` and others), which the connection
remembers by SQL text as an entry of the statement cache (counted against `Max Auto Prepare`, evicted like any
other) and sends through `COM_QUERY` from then on, the first refusal costing one round trip. A parameterized
statement the server refuses surfaces its 1295. No value is ever spliced into SQL text (R5). With
`CLIENT_MULTI_STATEMENTS` off, a command never runs more than one statement. The internal `ExecuteScriptAsync` turns
multi-statements on with `COM_SET_OPTION` pipelined before its `COM_QUERY` and off after it: one round trip inside an
explicit transaction, two outside one, where the wrap below adds its closing write (so every `ExecuteSqlRawAsync`
without parameters outside a transaction costs two). MySQL stops a multi-statement query at its first error, so the
ORM's prepended `RELEASE SAVEPOINT` still guards its script. Outside an explicit transaction a script gets the
batch's wrap (below), so its DML is all-or-nothing as on PostgreSQL.

**Implicit commits under the wrap.** When a statement of a wrapped script or a wrapped batch committed implicitly
(its OK packet lacks `SERVER_STATUS_IN_TRANS`: DDL, a raw `COMMIT`) before a later one failed, the error carries
`OutcomeUnknown` true and `IsTransient` false, so a retrying strategy never replays partly committed work (critic
High 2, Fable C2).

**Sizes.** Before any I/O, a statement with more than 65,535 parameters, or a packet the driver would write above the
server's `max_allowed_packet` (read at session setup, §3.2), throws `ArgumentException` naming the limit and its
value. An error 1153 that still arrives (the server closes the connection after it, dropping the commands pipelined
behind it) marks the connection broken.

**Prepared statements** (per connection, kept across pool returns while the session stays clean, §3.5): every
parameterized statement is prepared and cached under its SQL text, up to `Max Auto Prepare` (default 64), least
recently used evicted with `COM_STMT_CLOSE` (no answer; it leads the next write). `Max Auto Prepare=0` prepares,
executes and closes each time. A cached statement executes in one round trip. The driver does not negotiate
`CLIENT_OPTIONAL_RESULTSET_METADATA`, so every `COM_STMT_EXECUTE` answer carries its column definitions and the
driver always reads them; the cache holds their parsed form (names, types) and re-parses only when the bytes differ
from the cached ones, which keeps a warm execute free of a per-execute name allocation. An error 1243 (unknown
statement handler) or 1615 (statement needs re-prepare) drops the entry; outside an explicit transaction, and only
when no row or result of the command has reached the caller, the command is re-run once after a fresh prepare (for a
batch, the whole batch); otherwise the error surfaces. The server re-prepares a statement whose tables changed by
itself. A parameterized statement the server refuses to prepare surfaces its error (1295 for a statement kind the
prepared protocol does not take). A parameter count that differs from the prepare answer's throws
`ArgumentException` before the statement executes. A batch's statements beyond the cache are closed after the batch
(the `COM_STMT_CLOSE`s lead the next write). MySQL caps prepared statements server-wide
(`max_prepared_stmt_count`, 16,382 by default): on error 1461 the driver evicts the cache's least recently used half
and retries the prepare once under the 1243 rule; the README gives the sizing rule (pool size × `Max Auto Prepare` ×
application instances below the server's cap).

**Batches.** The statements of a batch not yet in the cache are prepared in one write (one round trip), then every
statement is sent in one write (one more round trip): a `COM_STMT_EXECUTE` per prepared statement and a `COM_QUERY`
per statement the cache marks as refused (a parameterless statement refused with 1295 during the batch's prepare
write is marked so and sent that way in the same batch). Any other statement that fails to prepare in a cold batch
fails the batch before anything executes, with the `StatementIndex` of the first such statement. Responses are read in order to the end before an
error surfaces, so the connection comes back idle; the error carries `StatementIndex`, the zero-based index of the
first failing statement among the caller's statements (the driver's own statements are never counted, advisor
finding 9), and the results after it are discarded. MySQL runs every pipelined statement even after one fails, so:

- Outside an explicit transaction, a batch of two or more statements runs in a transaction of the driver's own (the
  wrap): `SET autocommit=0` and `START TRANSACTION` lead the execute write (never the prepare write), and after every
  answer is read the driver sends, in one write, `COMMIT`, `ROLLBACK`, `SET autocommit=1` when every statement
  succeeded (the guarded sequence of `CommitAsync`) and `ROLLBACK`, `SET autocommit=1` otherwise. A warm batch is two round trips, a cold one three. With
  `autocommit=0`, statements that run after a deadlock rolled the transaction back open a new implicit transaction,
  which the `ROLLBACK` discards, so the batch is all-or-nothing for DML (DDL commits implicitly in MySQL; the README
  says so).
- The wrap under a reader (`ExecuteReaderAsync` on a batch or a script): the closing write is sent when the reader
  reaches the end of the last result, or at `DisposeAsync`. A reader disposed early drains the remaining answers
  under the idle rule's bounds (§3.5), then commits when no statement failed and rolls back otherwise, an abandoned
  statement's error not thrown (the `RowReader.DisposeAsync` contract); a drain past the bounds breaks the connection
  with nothing committed. A failed `COMMIT` surfaces from the call that read the last result's end, or from
  `DisposeAsync` when every result had been read, as a `DatabaseServerException` with `OutcomeUnknown` false (the
  server reported the failure, so nothing was committed). The wrap's locks are held until the caller has read the
  results, unlike PostgreSQL's implicit transaction; the README says so.
- Inside an explicit transaction there is no wrap: statements after a failed one still run, and the caller's
  savepoint or rollback undoes them (the ORM saves under its own savepoint). This differs from PostgreSQL, where the
  whole transaction is aborted; the README says so, and that a failed pending `RELEASE SAVEPOINT` no longer skips the
  statements behind it in a batch.

**Transactions.** `BeginTransactionAsync` is not its own round trip: `SET autocommit=0`, `SET TRANSACTION ISOLATION
LEVEL …` (not for `Unspecified`, which keeps the server's default) and `START TRANSACTION` lead the write of the
transaction's first command. The isolation statement is deliberately the one-shot form without `SESSION`: it sets
the next transaction's level only, and the driver never changes the session's `transaction_isolation`, which a later
transaction or renter would otherwise inherit. An error on any statement of this prefix, or of the wrap's prefix,
breaks the connection, and the command fails with `DatabaseConnectionException`, `OutcomeUnknown` true (MySQL runs
the caller's statements behind a failed prefix statement, so their effect is unknown). `ReadUncommitted`, `ReadCommitted`, `RepeatableRead` and `Serializable` are supported;
`Snapshot` and `Chaos` throw `NotSupportedException` before any I/O. `CommitAsync` sends `COMMIT`, `ROLLBACK` and
`SET autocommit=1` in one write (the `ROLLBACK` is a no-op after a successful commit and discards the transaction
after a failed one, so restoring autocommit never commits anything); `RollbackAsync` sends `ROLLBACK` and
`SET autocommit=1`. Disposing an uncommitted transaction rolls it back. A transaction is **lost** in one of three
states, and the first one detected in a transaction is kept: a later signal never reclassifies it (in one pipelined
batch a caller's DDL is followed by statements that run in a new implicit transaction; that must not turn "ended by
the caller" into another state).

- **Rolled back by the server:** only after an error number the driver knows rolls the whole transaction back: 1213,
  1205 when the server's `innodb_rollback_on_timeout` (cached at session setup) is on, and any the plan adds from
  MySQL's documented list (such as 1206), each checked on a real server where one can produce it.
- **Ended by the caller:** with no caller ERR since the last answer that showed the transaction alive, the OK packet
  of a caller's statement lacks `SERVER_STATUS_IN_TRANS` (a raw `COMMIT`, `ROLLBACK` or DDL, which commits implicitly
  in MySQL). The statement's index is known.
- **Ended, outcome unknown:** after any other ERR of a caller's statement, the driver transaction is found gone or
  replaced on the next OK packet: no `SERVER_STATUS_IN_TRANS`, or the transaction-state tracker
  (`session_track_transaction_info=STATE`) showing an implicit transaction or none rather than the driver's
  `START TRANSACTION`. The driver cannot tell a rollback from a commit here: a DDL statement commits the work before
  it and may then fail (a `CREATE TABLE` of an existing table answers 1050 after the implicit commit), leaving the
  same signature as an error that rolled everything back (critic Medium, Fable X2). The message says the transaction
  ended at or before statement N.

Each state refuses every command with `InvalidOperationException` naming the state (and the statement index where
one is known) and writes nothing until `RollbackAsync`. `CommitAsync` throws `DatabaseException`: for the first state
saying the transaction was rolled back (as PostgreSQL A13), `OutcomeUnknown` false; for the second and third with
`OutcomeUnknown` true, saying the work before it may have been committed (critic High 3). A caller's own
`START TRANSACTION` or `BEGIN` inside a driver transaction commits the work before it and leaves both signals as they
were; it is on the probe list (Riskiest assumption), and if the probe finds no signal the README names it as
unsupported inside a driver transaction. This is the fix of advisor finding 8: without `autocommit=0`, the tail of a
save would autocommit after a deadlock while the ORM reports that nothing was written.

**Writing and reading.** As in PostgreSQL §3.3: a write that does not fit the buffer is flushed in parts while
answers are read concurrently (the shared write pump), the command deadline and token bound every write and read,
and an abandoned write breaks the connection. The connection owns one read buffer (8 KiB, grown up to
`MaxRowBytes` for a larger row, shrunk on return to the pool); the reader decodes fields in place; `ReadAsync`
completes synchronously while whole rows remain in the buffer. Multi-result answers (a `CALL`, `SERVER_MORE_RESULTS_EXISTS`)
are stepped with `NextResultAsync`. A `CALL` ends with an OK packet of its own after its result sets: that packet is
not a result (it supplies the statement's `RecordsAffected`; in a batch the reader moves on to the next statement).
Through the binary protocol a procedure with `OUT` or `INOUT` parameters sends one more result set, flagged
`SERVER_PS_OUT_PARAMS`, which is surfaced as an ordinary last result. `RecordsAffected` and `LastInsertId` come from
each statement's OK packet.

**Timeout and cancellation.** `DatabaseCommand.Timeout` overrides `Default Command Timeout`; zero means none; it
bounds each wait for the server. A timeout or the caller's token opens a second connection to the connection's
remote address (not a new DNS answer) with the same options, TLS and validation, sends `KILL QUERY <connection id>`
(the id from the handshake; a user may kill its own threads) and closes it, all within `Cancellation Timeout`; the
cancel connection is not pooled. Outcomes, as PostgreSQL §3.3:

- 1317 (query interrupted) after the driver's kill: a timeout throws `DatabaseTimeoutException` (`IsTransient` and
  `OutcomeUnknown` false), a token `OperationCanceledException`; the connection stays usable.
- The command completes despite the kill: it returns its result, and its connection is closed behind it, since the
  kill may still land on the next command. A query in which `SLEEP()` is the only thing invoked takes this branch
  on a real server: a killed `SLEEP` returns 1 and the query no error. Tests of the 1317 branch use a query in which
  `SLEEP` is one part (a `SELECT` over a one-row table with `SLEEP` in its `WHERE` clause), which the first server
  task confirms ends in 1317 on both versions.
- No answer within `Cancellation Timeout`, or the cancel connection cannot open: the connection breaks; a timeout's
  `DatabaseTimeoutException` carries `OutcomeUnknown`, and a token's `OperationCanceledException` has a
  `DatabaseConnectionException` with `OutcomeUnknown` as inner exception.

`KILL QUERY` stops one statement and a batch's later statements still run, so after a 1317 in a batch the driver
reads the remaining answers within `Cancellation Timeout`. When they arrive in time, the wrap rolls back, and inside
an explicit transaction the transaction is marked interrupted: it refuses commands until `RollbackAsync`, and
`CommitAsync` throws `DatabaseException` saying a timeout interrupted it (critic Medium). When they do not, the
connection breaks and the outcome is the third one above: a timeout throws `DatabaseTimeoutException` with
`OutcomeUnknown` true and `IsTransient` false, a token `OperationCanceledException` with that inner exception; nothing
of a wrapped batch is committed, and an explicit transaction is lost with its connection. When the connection is
broken with statements still pipelined, those statements run to their end on the server, uncommitted (the wrap's
`COMMIT` was never sent, and the server rolls back at disconnect); the driver does not wait for them. A command ends
only after its timer and token registration are disposed. A kill fired for a command reaches that
command, or a connection already closed behind it; never a later command.

### 3.5 Pooling and the state reset

The pool is `Drivers/Pooling`, its code unchanged; the MySQL pool driver supplies open, reset, test and close, and
creates the reset counter below on the pool's `PoolMetrics.Meter` (the PostgreSQL driver reports no resets under it). Defaults:
minimum 0, maximum 100, idle lifetime 180 s, pruning 10 s, FIFO waiters bounded by `Connect Timeout` with
`DatabaseTimeoutException` naming host, database, maximum size, connections in use and waiters. Counters and logging
as PostgreSQL §3.4 (meter `Darkraise.Data` per source, pool name `host:port/database`).

**The idle rule** is architecture §3.9's: an unread result is drained up to `MaxDrainBytes` and `Cancellation
Timeout`; past either the driver kills the query (§3.4) and waits `Cancellation Timeout`, otherwise the connection
breaks; an open transaction is then rolled back and `autocommit` restored, at return and not on the next use. A
`ROLLBACK` that fails there closes the connection (an `XA START` left open makes a plain `ROLLBACK` fail with
`XAER_RMFAIL`, 1399; the server rolls back an active XA branch at disconnect, while an XA branch the caller
prepared outlives the connection by MySQL's design, which the README says). Starting a command while a reader is open
throws `InvalidOperationException`. At rent a connection readable while idle (`Socket.Poll`: end of stream, or the
server's 4031 or 1053 ERR) is discarded and its eviction logged with its reason.

**The state reset** (decision 5) is pipelined with the next command when the connection ran anything since its last
reset. `COM_RESET_CONNECTION` closes every prepared statement, so it runs only when the session is **dirty**.

**Dirty** means one of:

- the session-state data of the OK packet answering a caller's statement holds an entry of type
  `SESSION_TRACK_STATE_CHANGE` with value 1, or a `SESSION_TRACK_SCHEMA` entry. The status flag
  `SERVER_SESSION_STATE_CHANGED` is never the test: it is set whenever any tracker has data, the transaction-state
  entries the driver turns on included (Fable F9). Each statement of a multi-statement script answers with its own OK
  packet, so a script is judged by its statements, not marked dirty as a whole;
- a caller's statement ended in an ERR packet, which carries no status flags and no session-state data, so a
  statement that changed session state before it failed (a procedure that sets `@v`, creates a temporary table and
  signals) would otherwise go unseen (Fable F3). The probe may relax this rule only by showing where the server
  reports such a change and that the driver reads it there;
- if the probe of the Riskiest assumption finds a case the tracker misses and no clean-reset statement clears, every
  session counts as dirty (the fallback below).

The session-state data on the answers to the driver's own statements (session setup, the reset's statements,
`SET autocommit`, `SET TRANSACTION`, `START TRANSACTION`, `COMMIT`, `ROLLBACK`, `DO 0` below) is ignored (advisor
finding 4). Prepares and closes have no OK packet of their own, so a state-change mark they leave would surface on
the caller's next execute and mark every session dirty after any cold statement. When the probe shows that mark, the
driver pipelines one statement of its own, `DO 0`, behind the prepares and closes of a write and before any caller
statement, so the mark lands on an answer it ignores; this costs no round trip, since an execute never shares its
prepare's write. A `COM_STMT_CLOSE` therefore never trails a caller statement in a write (with `Max Auto Prepare=0`
the close leads the next write, as an eviction's does), so no close's mark reaches a caller's command
without a `DO 0` in front of it. A mark of the driver's other statements that carries over to a caller's answer is
absorbed by `DO 0` the same way. Only if that fails does the reset fall back to `COM_RESET_CONNECTION` on every next use, the
statement cache living for one rent, reported to the owner with the measured `bykey` ratio (Fable F4).

A **dirty reset** sends `COM_RESET_CONNECTION`, then the session setup of §3.2 (which restores the character set and
the pinned variables the reset took from the globals), then `COM_INIT_DB` with the options' database, since the reset
keeps the default database a renter selected, and ends its write with the clean reset's role statement and
`UNLOCK INSTANCE` (under the same privilege condition), at no extra round trip, because `COM_RESET_CONNECTION` is not
documented to re-run login's role activation or to release the backup lock; the probe may drop them only by showing
it does both (Fable X3). When the options name no database no `COM_INIT_DB` is sent; if a schema change was tracked
in that case, the connection is closed at return instead of reset, its reason in the eviction log: nothing short of
`COM_CHANGE_USER` unselects a database. A dirty reset empties the statement cache.

A **clean reset** sends, as `COM_QUERY`s in one write, `UNLOCK TABLES`, `DO RELEASE_ALL_LOCKS()`, `UNLOCK INSTANCE`
and `SET ROLE ALL` when the cached `activate_all_roles_on_login` is on or `SET ROLE DEFAULT` when it is off, which is
what login does in each case (Fable F1). Table locks, `GET_LOCK` locks, a backup lock and an activated role are cleared
whether or not the tracker saw them (critic High 4); each statement is a no-op when nothing is held. If the probe shows
that `UNLOCK INSTANCE` needs a privilege an ordinary account lacks, it leaves the clean reset and the README names a
`LOCK INSTANCE FOR BACKUP` left on a returned connection as the caller's to release, as it does for an XA branch. The
clean reset keeps the cache, so a warm `bykey` rent is one round trip.

Why a session went dirty (the statement index and the tracker entry, or the ERR) is logged at debug level once per
reset, and the counter `darkraise.data.connection.resets` is tagged with the pool name and `kind` = `clean`|`full`.
The design writes several commands in one write throughout, so the README says the driver needs a direct server
connection and that proxies are untested. `Connection Reset=false` skips both resets. Any error in the reset prefix
breaks the connection, and the command fails with `DatabaseConnectionException`, `OutcomeUnknown` true. As with
PostgreSQL, an idle connection keeps what its last session left until its next use, and `LAST_INSERT_ID()` survives a
clean reset (advisor finding 6); the README says both, naming `LOCK TABLES` beside `GET_LOCK` (a table lock blocks
every other session's statements on that table, not only code that asks for a named lock), and A20 pins them.

### 3.6 Values

One binary and one text codec per `ScalarKind`. Parameters are always binary; the text codecs read only the rows of
the `COM_QUERY` statements of §3.4 (scripts and statements the server refuses to prepare), and both read the same
server types:

| Kind | Writes | Reads |
|---|---|---|
| `Boolean` | `TINYINT` 1 or 0 | any integer type but `YEAR` (0 false, any other value true; amended by the provider spec §3.10), `BIT(1)` |
| `Int16`, `Int32`, `Int64` | `SMALLINT`, `INT`, `BIGINT` | any integer type, signed or unsigned, and `YEAR`, range-checked |
| `Single`, `Double` | `FLOAT`, `DOUBLE` | `FLOAT`, `DOUBLE` (widening only) |
| `Decimal` | `DECIMAL` (its invariant text) | `DECIMAL`; trailing zeros past scale 28 dropped; a value needing more precision or scale than `decimal` throws `InvalidCastException`, never rounded |
| `String` | `VARCHAR` (UTF-8) | `CHAR`, `VARCHAR`, the `TEXT` types (a non-binary collation), `JSON`, `ENUM`, `SET` |
| `Bytes` | `BLOB` | `BINARY`, `VARBINARY`, the `BLOB` types (collation 63) |
| `Guid` | 36-character text, or 16 bytes in RFC 4122 order with `GuidFormat=Binary16` | judged by the value: a string column whose value is 36 characters in `D` form, a binary column whose value is 16 bytes; anything else throws `InvalidCastException` without the value |
| `DateOnly` | `DATE` | `DATE` |
| `TimeOnly` | `TIME` | `TIME` within 00:00:00 to 23:59:59.999999 |
| `TimeSpan` | `TIME` | `TIME` (−838:59:59 to 838:59:59) |
| `DateTime` | `DATETIME` (wall clock; `Kind` `Utc` or `Unspecified`; `Local` throws `ArgumentException` naming `ToUniversalTime`) | `DATETIME`, `TIMESTAMP`, as `Unspecified` |
| `DateTimeOffset` | `DATETIME` holding the UTC instant | `DATETIME` only, with offset zero (A38) |

The two protocols read every kind equal except `Single`: the text protocol writes a `FLOAT` column with at most six
significant digits, while the binary protocol sends its four bytes (a `FLOAT` holding 1234567 reads 1234570 as
text; the first server task confirms the server's formatting on both versions). Since every caller statement the
server can prepare is prepared (§3.4, decision 7), only a `FLOAT` read from a script's rows or from a statement the
server refuses to prepare is rounded; the README says so (Fable F8).

MySQL has no type for an offset: a `DateTimeOffset` is stored as its UTC wall clock in `DATETIME`, the convention of
the usual EF Core MySQL stack. `TIMESTAMP` values pass through the session `time_zone`, which the driver does not
change, so `GetDateTimeOffset` refuses a `TIMESTAMP` column with `InvalidCastException` naming `time_zone` (a session
zone other than UTC would otherwise shift the instant silently; critic Medium), and the README says a
`DateTimeOffset` belongs in a `DATETIME` column. Zero and partial dates (`0000-00-00`, `2026-00-10`), a value the CLR type cannot hold (an unsigned
`BIGINT` above `long.MaxValue` read as `Int64`, a `TIME` beyond 24 h read as `TimeOnly`) and every other failed read
throw `InvalidCastException` naming the column and the types, never the value. A `TimeSpan` beyond the `TIME` range
and a `Local` `DateTime` throw `ArgumentException` before any I/O. Sub-microsecond ticks are truncated.
`AddArray<T>` throws `NotSupportedException` before any I/O, naming `IN (?, …)` as MySQL's form. Strings are encoded
strictly both ways: a lone surrogate throws `ArgumentException` before any I/O, and invalid UTF-8 from the server
throws `DatabaseProtocolException`. Every decoder checks the length against what the type allows before reading
(R4). A getter on a column whose type its kind does not read throws `InvalidCastException` naming the column, the
server type and the getter; a typed getter on NULL throws `InvalidCastException`.

### 3.7 Untrusted input and fuzzing

Every logical packet length, length-encoded integer, field length, column count, row length and the RSA key is
checked against `DatabaseLimits` (or the fixed 16,384-bit modulus bound) before the allocation or work it sizes; a
violation or malformed bytes throw `DatabaseProtocolException` (during authentication, `DatabaseConnectionException`)
and break the connection, the message naming the limit property, its value, the declared size and the packet kind.
Buffers come from `DatabaseBuffers`. Each read loop checks the token and the deadline once per packet.

Four fuzz targets (`tests/Darkraise.Imaging.Testing/Fuzzing/`, entries of `FuzzTargets.All`, registered as `fuzz.`
assets in `tests/assets/verification/register.json`), each driving the asynchronous reader over an in-memory stream:
`data-mysql-packets` (framing, handshake, auth switch and auth-more-data, OK/ERR/EOF with session-track data, column
definitions, binary and text rows, prepare answers, the `LOCAL INFILE` header), `data-mysql-values` (every binary and
text decoder, the first bytes selecting the kind and the protocol; `InvalidCastException` allowed as for
PostgreSQL), `data-mysql-auth` (the `caching_sha2_password` exchanges and the RSA PEM parser) and
`data-mysql-connstring`. Gate 4 needs a clean hour per target before merge.

### 3.8 Benchmarks

The Darkraise side of `data.mysql.driver.bykey`, `.list` and `.insert`: runners in `BenchCommand` over `MySqlSource`
with `SslMode=None` and `Allow Public Key Retrieval=true`, as the reference connects
(`tools/benchmarks/efcore/BenchContext.cs`), the rows' `managed` keys removed from `rows.json`. Recorded, not gated
(R42 is epic 29's). The first reader task measures `bykey` and `list` locally against `mysql-8.4` before the rest is
built (Riskiest assumption); a ratio above 2x there stops the plan for a ruling, as in PostgreSQL decision 6. The
report records `bykey` with and without the clean reset's four statements, so a reading above 1.2x can be explained.

### 3.9 One provider of two

The Linux job's `DataDrivers=none` publish of the NativeAOT data test app (`.github/workflows/portable-tests.yml`)
becomes two publishes, `DataDrivers=postgres` and `DataDrivers=mysql`, each into its own directory before the servers
start, both writing map files. The map check fails unless the default build's map holds `PostgresSource`,
`PostgresProvider` and `MySqlSource`, the `postgres` build's holds nothing of `Darkraise.Data.Drivers.MySql`, the
`mysql` build's nothing of `Darkraise.Data.Drivers.Postgres` or `Darkraise.Data.Providers.Postgres` (the second
matcher `tools/data/map_check.py` has today, which keeps the proof the `none` build gave for the provider), and the
default binary is larger than each (R1). The `none` build is dropped on purpose (no app ships without a driver, and
the one-of-two check subsumes it); the Linux job gains one NativeAOT publish, and its time budget is raised by the
plan accordingly. The files that change: `tools/data/map_check.py` (its `--none` arguments become per-build
exclusions), `tools/tests/test_map_check.py`, `tools/tests/test_workflows.py` (which pins the `none` publish line) and
the workflow; the tools tests are run by hand, since `tools/test.sh` does not run them.

### 3.10 Tests and CI

- **Unit tests** (`tests/Darkraise.Tests/Data/Drivers/MySql`, no server): each codec both ways against byte vectors
  from the MySQL protocol documentation and captured server answers (no test file adapts MySqlConnector); the packet
  reader against scripted streams, malformed and over-cap ones included; the scrambles against vectors computed from
  their definitions; the parser on every keyword and alias; a scripted server (as `Postgres/ScriptedServer.cs`) for
  what the real servers cannot show: no `CLIENT_SSL` (A2), plugin switches to refused plugins and an RSA key over the
  bound (A5), a `LOCAL INFILE` request (A5), 1213 and 1205 inside a batch (A12), 1243 (A13), a socket broken after the
  write (A31), an unsolicited 4031 on an idle connection (A18), a held kill (A16), small socket buffers (A36), a
  MariaDB handshake (A40).
- **Behaviour tests** (`Darkraise.Data.Testing/Behaviour/MySql`, tagged `mysql`, run by `BehaviourSuiteTests` under
  the JIT and by `darkraise-data-tests` under NativeAOT, against `mysql-8.4` and `mysql-9.7`): connecting under each
  TLS mode and plugin, errors, every kind through both protocols, batches, transactions, the deadlock case,
  prepared statements, timeout and cancellation, the idle-rule cases, the reset, the stress test. The isolation rules
  of PostgreSQL §3.9 hold: temporary tables or a database created under a random name and dropped in `finally`;
  users only from the init script; the second run (NativeAOT after xUnit, same servers) passes.
- **CI** (`tools/data/compose.yml`, `tools/data/servers.py`, `.github/workflows/portable-tests.yml`): `mysql-9.7`
  beside `mysql-8.4`, each image pinned by digest, tmpfs data, the same memory limit. `servers.py up` reuses the
  throwaway CA and server certificate it makes for PostgreSQL, copies the certificate, key and an init script into
  each created MySQL container under `/etc/darkraise/` and `/docker-entrypoint-initdb.d/` (as for PostgreSQL), and the
  service's command installs the key readable by the `mysql` user and starts `mysqld` with `--ssl-ca`, `--ssl-cert`,
  `--ssl-key` and, for 8.4, `--mysql-native-password=ON`; both commands keep the existing `--disable-log-bin` (the
  data directory is a 512 MiB tmpfs). The init script, one per version (`CREATE USER … IDENTIFIED WITH
  mysql_native_password` fails on 9.7, and a failed init script leaves the container unhealthy), creates a `sha2` user
  (REQUIRE SSL), a `sha2_plain` user (no TLS requirement, for the RSA path), a `native` user on 8.4 only, a
  `sha2_utf8` user with a non-ASCII password, a role granted to a test user but not set as its default (A19's
  `SET ROLE`), `SELECT` on `performance_schema.events_transactions_current` for the test users (A14), and an `admin`
  login holding `SYSTEM_VARIABLES_ADMIN` and `RELOAD` but not `CONNECTION_ADMIN`, so that `init_connect` still runs
  for it, which the global-variable tests (A41, A19's character set and role cases) use to set a global and restore
  it in `finally`, and A4 uses for `FLUSH PRIVILEGES`. Those tests run in one non-parallel group (they change
  server-wide state, and the flush empties the server-wide authentication cache); the existing `darkraise` user stays
  plaintext-capable for the bench reference. The servers file announces the CA path and the users for MySQL as it does
  for PostgreSQL. Both `DARKRAISE_DATA_REQUIRE` lists gain
  `mysql-9.7`; the data steps' `--minimum-expected-tests` and timeouts are set for the grown suite.
- **Origins** (gate 9): MySqlConnector (MIT), the release tag current when the first porting task runs, named in each
  header. Adapted, with the three-line header: the `caching_sha2_password` and `mysql_native_password` scrambles and
  RSA exchange, the keyword and alias table, and the error-number-to-symbol table. Behavioural reference only, no
  header: the packet layouts (from the MySQL protocol documentation), the codecs and the reset. `THIRD-PARTY-NOTICES.md`
  gains MySqlConnector's notice in the first change that adapts.
- **Registers and documents:** R33 and the D4 exit amended (decision 2); architecture §3.2 gets the amendments of
  §3.1; the data-benchmark-rows register's row 10 gets a note that the MySQL driver rows are done; the MySQL rows of
  the data-ci-services and data-aot-test-app registers stay deferred; `src/Darkraise/Data/README.md` gains a MySQL
  driver section with its sample, limits table and the differences from PostgreSQL named in §3.4 to §3.6;
  `CLAUDE.md` gains the driver's namespace in the Data module entry and the namespace list, the MySQL servers and the
  second publish in the CI paragraph, and the new suite counts; the list of §3.11 is written into the programme
  register's row 21 note in the same change as R33's amendment.

### 3.11 Handed to epic 21

What the MySQL provider inherits from this driver, each to be designed or tested there:

- Inside an explicit transaction, statements after a failed one still run; a lost transaction refuses the ORM's
  `ROLLBACK TO SAVEPOINT` with `InvalidOperationException` until `RollbackAsync`, so the provider's save path rolls
  the whole transaction back.
- Generated keys come from `RowReader.LastInsertId` (no `RETURNING`).
- `SUM` and `AVG` over integer columns return `DECIMAL`, which `GetInt64` refuses.
- `collection.Contains` becomes `IN (?, …)`, whose varying length churns the 64-entry statement cache.
- `Use Affected Rows=true` breaks the ORM's row-count checks.
- DDL commits implicitly, so schema creation is not transactional.
- `DateTimeOffset` belongs in a `DATETIME` column, and the server rounds fractional seconds on a narrower column.
- Every parameterless query the ORM sends takes a statement-cache slot (§3.4), so a model with many distinct
  queries sizes `Max Auto Prepare` against `max_prepared_stmt_count`.
- A12's `SaveChangesAsync` case (no row of a failed save committed), which needs the provider.
- The map check's provider matcher for `Darkraise.Data.Providers.MySql` (§3.9).
- Raw-sql-schema register row 19, which names "epics 20 to 25".

## Acceptance

A1. [test, high] `MySqlSource` built from an options object and from a MySqlConnector-style string naming the same server opens a connection to MySQL 8.4 and to MySQL 9.7 in CI, and `SELECT 1` returns 1 on each.
A2. [test, neg, high] With no SslMode given, connecting to a CI server whose certificate the trust store does not accept fails with `DatabaseConnectionException` whose message names `RemoteCertificateChainErrors`, and connecting to a scripted server without `CLIENT_SSL` fails with a message containing `SslMode=None`; neither sends the password or a scramble.
A3. [test, high] `SslMode=VerifyFull` with `SslCa` set to the CI CA connects; the same with a host name the certificate does not carry fails naming `RemoteCertificateNameMismatch`; `VerifyCA` with that host name connects; `Trust Server Certificate=true` connects without the CA, and together with `VerifyFull` throws `ArgumentException`.
A4. [test, high] On 8.4 and 9.7, each full-authentication case runs directly after `FLUSH PRIVILEGES` emptied the server's cache, in one test, and the write hook shows the full path ran (the cleartext password under TLS, the public-key request, or an encrypted block of the key's length), not success alone: the `sha2` user over TLS; the `sha2_plain` user over plaintext with `Allow Public Key Retrieval=true` and again with `Server RSA Public Key File`; the `sha2_plain` user without either, which fails with a message naming both options; and the `sha2_utf8` user (non-ASCII password) under the JIT host and the NativeAOT app. The `sha2` user's next connection authenticates by fast authentication; the `native` user authenticates on 8.4.
A5. [test, neg, high] Over the scripted server: an auth switch to `mysql_clear_password`, `sha256_password` or an unknown plugin fails naming the plugin with no password or scramble sent for it; a malformed RSA PEM or a modulus above 16,384 bits fails the connection; a `LOCAL INFILE` request breaks the connection with `DatabaseProtocolException` and the driver opens no file.
A6. [test, neg, high] No log line, exception message or `ToString` result produced while connecting, failing to connect, parsing a connection string, executing or failing a command contains the password, and none contains a parameter value unless `Log Parameters=true` or `Include Error Detail=true`, including a duplicate-key error whose server text quotes the value and the `InvalidCastException` and `ArgumentException` messages of §3.6.
A7. [test, high] A server error carries `ErrorNumber` and `SqlState` (a duplicate key reads 1062 and `23000`); 1213 from a real deadlock and 1205 set `IsTransient`; a wrong password and a failed certificate validation raise `DatabaseConnectionException` with `IsTransient` false, the wrong password's server error (1045) as inner exception.
A8. [test, high] Each kind of §3.6, and NULL for each, round-trips through a parameter and a result column of its written type, reads the same through a parameterless command and a parameterized one (both prepared, binary rows), and reads equal through the binary codecs and the text codecs (the latter reached through an internal test seam that sends the statement through `COM_QUERY`, as a statement the server refuses to prepare would be), including `TINYINT(1)`, `BIT(1)`, `YEAR`, `DATETIME(6)`, `TIME` beyond 24 h as `TimeSpan`, `JSON`, `ENUM` and an unsigned `INT` as `Int64`; except `Single`, where a `FLOAT` value needing more than six significant digits reads rounded through the text codecs and exact through the binary ones, both readings pinned (§3.6); and `DECIMAL(65,30)` with one value that fits `decimal` after its trailing zeros are dropped, read equal, and one that needs more scale, which throws `InvalidCastException`.
A9. [test, neg, high] A getter whose kind does not read the column's type, a typed getter on NULL, a zero date and an unsigned `BIGINT` above `long.MaxValue` read as `Int64` each throw `InvalidCastException` naming the column and the server type; a `Local` `DateTime`, a `TimeSpan` beyond 838:59:59 and a string with a lone surrogate each throw `ArgumentException`, and `AddArray` throws `NotSupportedException`, before any I/O.
A10. [test, high] With the default `GuidFormat` a `Guid` inserted into `CHAR(36)` equals its `D` text; with `GuidFormat=Binary16` one inserted into `BINARY(16)` equals `UUID_TO_BIN` of its text; `GetGuid` reads both columns back equal.
A11. [test, high] Counted by the connection's write hook, a batch of three parameterized `INSERT`s is one round trip inside an explicit transaction once its statements are cached and two when cold, and outside one two when cached and three when cold; it reports each statement's `RecordsAffected`; when its second statement fails, `StatementIndex` is 1, and outside an explicit transaction none of the three rows remain.
A12. [test, neg, high] When a batch's statement fails with 1213 (a real deadlock between two sessions, checked on the victim, and a scripted 1213), or with 1205 on a scripted server reporting `innodb_rollback_on_timeout=ON`, no row of the batch is committed outside an explicit transaction, or inside a driver transaction used as `SaveExecutor.RunInTransactionAsync` uses one (begin, batch, rollback on failure); the lost transaction then refuses commands with `InvalidOperationException`, `CommitAsync` throws `DatabaseException` saying it was rolled back, and after `RollbackAsync` the connection's `@@autocommit` is 1.
A13. [test, high] A parameterized command executed twice on one connection sends only `COM_STMT_EXECUTE` the second time; more distinct statements than `Max Auto Prepare` keep the cache at that size, each eviction sending `COM_STMT_CLOSE`; `Max Auto Prepare=0` closes each statement; a scripted 1243 outside a transaction is re-run once and succeeds, and inside one surfaces.
A14. [test, high] Each isolation level of §3.4 begins a transaction whose level, read from `performance_schema.events_transactions_current` for the session, matches; after the transaction, and on the next rent, `@@session.transaction_isolation` is the server's default; `Snapshot` throws `NotSupportedException` with no I/O; disposing an uncommitted transaction rolls it back; after `CommitAsync` and after `RollbackAsync` the session's `@@autocommit` is 1 and a later autocommit `INSERT` is visible from another session.
A15. [test, high] A query with `SLEEP(10)` in the `WHERE` clause of a `SELECT` over a one-row table (§3.4), with a 1-second command timeout, throws `DatabaseTimeoutException` within 8 seconds, and with a cancelled token throws `OperationCanceledException`; in both cases the next command on a connection from the same pool succeeds and sees only its own result. A bare `SELECT SLEEP(10)` with a 1-second timeout returns its row (1), and its connection is closed behind it.
A16. [test, high] The five idle-rule cases of architecture §3.9 (the fifth with a result under `MaxDrainBytes`, plus an over-cap variant; a running query is one of §3.4's killable form), and a sixth where a test hook holds the `KILL QUERY` until the command's result was read and the connection is then closed, each leave the next command, on whatever connection the pool hands out, seeing only its own results and no 1317.
A17. [test, high] Sixteen tasks renting, using and returning connections from a pool of maximum size 4 for 2,000 operations end with every operation correct, no more than 4 connections open at once, and the pool idle.
A18. [test, high] A rent that waits longer than the timeout throws `DatabaseTimeoutException` naming host, database, maximum size, connections in use and waiters; idle connections past the idle lifetime close down to the minimum size; over the scripted server, after the server sends 4031 to an idle connection, the next rent succeeds with no exception reaching the caller and the eviction is logged with its reason.
A19. [test, high] After a session sets a session variable, sets a user variable, creates a temporary table, changes the default database, holds a `GET_LOCK` and a `LOCK TABLES`, activates a non-default role with `SET ROLE`, and returns its connection, the next renter sees the defaults, the options' database, no temporary table, both locks free and only its default roles active; the same holds after a session whose only statement was a procedure that sets `@v`, creates a temporary table and signals an error. With the server's global `activate_all_roles_on_login` on (set by the admin login and restored), a reused connection has the same active roles as a fresh one. With the server's global `character_set_client`, `character_set_connection` and `character_set_results` set to `latin1` (set and restored likewise), a non-ASCII string round-trips on the rent after a dirty reset. A session that set a role and then failed a statement (dirty) leaves the next renter with only its default roles active. Whichever outcome §3.5 states for `LOCK INSTANCE FOR BACKUP` holds (released by the clean reset, or documented), and a connection returned with an `XA START` open is closed at return and the next renter's command succeeds on another. After a session that only executed cached parameterized DML, after one that ran a committed driver transaction, and after one that ran a wrapped batch, the next rent's execution of a cached statement is one round trip with no `COM_RESET_CONNECTION` and no `COM_STMT_PREPARE` (write hook), and so is the second rent after a dirty one; a session whose first statements were prepared cold is not dirty on its next rent.
A20. [test, high] An idle pooled connection whose last session took `GET_LOCK('a', 0)` holds it until the connection's next use, after which it is free, and after a clean reset `LAST_INSERT_ID()` returns the previous session's value (the documented differences of §3.5).
A21. [test, neg, high] Each fuzz target runs its committed seeds with no exception other than a `DatabaseException` subclass (and, for the values target only, `InvalidCastException`), no hang beyond the oracle's bound, and no `DatabaseBuffers` request above the limits it set.
A22. [test, neg, high] A logical packet, row, field or column count one above its `DatabaseLimits` cap fails with `DatabaseProtocolException` naming the limit property, its value and the declared size before a buffer of that size is requested; a packet with a wrong sequence id fails the same way.
A23. [test, high] Over a scripted in-memory stream holding 1,000 rows of three `INT` columns, reading them allocates nothing per row after the first beyond the values returned (zero bytes for the three `GetInt32` calls), through the binary protocol and through the text protocol.
A24. [test, neg, high] The guard tests of architecture §3.10 pass over `Darkraise.dll` with the driver in it, the MySQL driver references nothing in `Darkraise.Data.Drivers.Postgres`, and the core build adds no warning.
A25. [test, high] The NativeAOT data test app passes its mysql behaviour tests on linux-x64 in CI against 8.4 and 9.7 with the same total and skipped counts as `BehaviourSuiteTests`.
A26. [test, neg, high] The app published with `DataDrivers=postgres` holds no type of `Darkraise.Data.Drivers.MySql` in its map file, the one published with `DataDrivers=mysql` none of `Darkraise.Data.Drivers.Postgres`, the default build's map holds `PostgresSource` and `MySqlSource`, and the default binary is larger than each.
A27. [test, high] An unknown keyword, an unsupported MySqlConnector keyword (`Compress`, `Allow Load Local Infile`), a server list and `GuidFormat=LittleEndianBinary16` each throw `ArgumentException` naming the keyword; a string with a password and an unknown keyword throws a message without the password; the parsed options' `ToString` shows `Password=***`.
A28. [test, high] `src/Darkraise/Data/README.md` has a MySQL driver section whose sample equals the test body between `// README:mysql-driver` and `// README:end` (gate 8), and every public type in `Darkraise.Data.Drivers.MySql` is XML-documented (CS1591 an error).
A29. [test, high] The three MySQL driver benchmark rows run their Darkraise side in a `bench=true` dispatch and report ratio and allocations; a ratio above 1.2x is recorded, not failed.
A30. [test, high] The pool's four `db.client.connection.*` counters report the values the stress test of A17 implies at its end (zero used, zero pending, at most 4 idle).
A31. [test, neg, high] A socket broken after a command's bytes were written yields `DatabaseConnectionException` with `OutcomeUnknown` true and `IsTransient` false; one broken before the write completed yields `IsTransient` true.
A32. [test, high] Run twice in succession against the same servers (the xUnit host, then the NativeAOT app, as CI does), the mysql behaviour tests pass both times.
A33. [test, high] A `CALL` of a procedure returning two result sets reads both through `NextResultAsync`, with no parameter and with one (both prepared), and `NextResultAsync` then returns false (the trailing OK is not a result); a procedure with an `OUT` parameter called through the binary protocol surfaces the out-parameter set as its last result; a parameterless command holding two statements (`SELECT 1; SELECT 2`) fails with a server syntax error, and `ExecuteScriptAsync` runs a three-statement script and returns the sum of its counts.
A34. [test, high] An `INSERT` into a table with an `AUTO_INCREMENT` key reports `LastInsertId` equal to the generated key, for a command and for each statement of a batch; the PostgreSQL reader reports 0.
A35. [test, high] By default an `UPDATE` that sets a column to the value it already holds reports `RecordsAffected` 1 (rows matched); with `Use Affected Rows=true` it reports 0.
A36. [test, neg, high] Over a loopback scripted server with small socket buffers, a batch whose requests and answers each exceed 1 MiB completes, and against a server that never reads it fails with `DatabaseTimeoutException` at the command timeout.
A37. [test, neg, high] With `Include Error Detail=false`, the default, a MySQL server error outside the identifier-only allowlist of §3.3 (a duplicate key, 1062) has `MessageText` null and an `Exception.Message` holding only the error number, its symbol and the SQLSTATE, while an allowlisted one (1146, missing table) carries the server's text naming the table; with `Include Error Detail=true` every error carries its text.
A38. [test, high] A `DateTimeOffset` parameter is stored as its UTC wall clock in `DATETIME`, and `GetDateTimeOffset` reads `DATETIME` with offset zero (`2026-12-09T10:00+07:00` reads back as `2026-12-09T03:00+00:00`) and refuses a `TIMESTAMP` column with `InvalidCastException` naming `time_zone`.
A39. [test, high] A command without parameters and a command with parameters both run through `COM_STMT_PREPARE`/`COM_STMT_EXECUTE` with binary results, the second execution of each sending only `COM_STMT_EXECUTE` (write hook); a parameterless `SAVEPOINT` (refused with 1295) is sent through `COM_QUERY` after one refused prepare and through `COM_QUERY` alone on its next execution on that connection, and the same in a cold batch; a parameterized statement the server refuses surfaces 1295.
A40. [test, neg, high] A scripted MariaDB handshake (`5.5.5-10.11.6-MariaDB`) and a 5.7 handshake each fail with `DatabaseConnectionException` naming the server version, before any credential is sent.
A41. [test, neg, high] With the server's global `init_connect` set to `SET autocommit=0` (a non-parallel test that restores it in `finally`), a lone `INSERT` through a pooled connection is visible from another session after the connection returns to the pool, and `@@completion_type` reads `NO_CHAIN` in a driver session; with the server's global `autocommit` set to 0 by the admin login (restored in `finally`), a lone `INSERT` on the rent after a dirty reset is visible from another session.
A42. [test, neg, high] Outside a transaction, a two-statement script whose second statement fails leaves no row of the first; a script whose first statement is DDL and whose second fails reports `OutcomeUnknown` true and `IsTransient` false, and so does a batch whose first statement is DDL and whose second fails.
A43. [test, neg, high] Inside a driver transaction, a caller's `ALTER TABLE` ends it: the next command throws `InvalidOperationException` naming the statement index, and `CommitAsync` throws `DatabaseException` with `OutcomeUnknown` true; the same holds when the `ALTER TABLE` is followed in one batch by `INSERT`s that run in a new implicit transaction (the first state detected is kept); a `CREATE TABLE` of an existing table between two `INSERT`s in a driver transaction makes `CommitAsync` throw with `OutcomeUnknown` true, and the first row is visible from another session; a transaction rolled back by a deadlock instead throws from `CommitAsync` with `OutcomeUnknown` false.
A44. [test, high] A batch whose first statement is of §3.4's killable form sleeping 4 seconds and whose second and third return at once, with a 2-second command timeout and the default `Cancellation Timeout`, throws `DatabaseTimeoutException`; the remaining answers are read, the wrap is rolled back, and the next command on a connection from the same pool sees only its own result; inside an explicit transaction the transaction then refuses commands until rolled back. A batch of three such statements, each sleeping 4 seconds, with the same timeout, throws `DatabaseTimeoutException` with `OutcomeUnknown` true: its connection is broken, no row of the batch is committed, and the next command, on another connection, sees only its own result.
A45. [test, high] Over the scripted server, a prepare answered with 1461 evicts half of the cache and succeeds on its retry; statements of a batch beyond `Max Auto Prepare` are closed after the batch (write hook shows the `COM_STMT_CLOSE`s leading the next write).
A46. [test, high] A wrapped two-statement batch read through `ExecuteReaderAsync` and disposed after the first row commits both statements when neither failed, and rolls both back, throwing nothing from `DisposeAsync`, when the second failed.
A47. [test, neg, high] A parameter that would make a packet larger than the server's `max_allowed_packet` throws `ArgumentException` naming `max_allowed_packet` and its value before any I/O, and the connection stays usable.

## Riskiest assumption

**First, the reset.** That the session-state tracker reports every session change a renter can leave behind, except
what the clean reset clears unconditionally (table, `GET_LOCK` and backup locks, the active role), and that the
driver's own statements either leave no state-change mark or leave it where the driver ignores it (§3.5), on 8.4 and
9.7: the warm-rent path of one round trip and with it the `bykey` ratio rest on it. Evidence: none yet; unverified.
The plan's first server task runs a probe on both servers. Each case below states what the design does when the
tracker does not report it; any case it does not name, not reported and with no clean-reset statement that clears
it, sends the design to the fallback of §3.5, reported to the owner:

- The driver's own `COM_STMT_PREPARE`, the first `COM_STMT_EXECUTE` after it, and `COM_STMT_CLOSE`: a mark surfaces
  on the next OK packet. If one does, `DO 0` is pipelined behind them (§3.5); if that does not absorb it, the
  fallback of §3.5 applies and is reported to the owner.
- The driver's own `SET` statements, `SET NAMES`, `START TRANSACTION`, `COMMIT`, `ROLLBACK` and `COM_SET_OPTION`:
  their marks land on answers the driver ignores; the probe confirms none carries over to the next answer, and one
  that does is absorbed by `DO 0` as for the prepares (§3.5).
- Advisor finding 5: a renter turning `session_track_state_change` off or changing `session_track_system_variables`,
  `CREATE TEMPORARY TABLE`, `USE`, `SET @v`, `SELECT @v := 1`, a `CALL` doing any of these, a one-shot
  `SET TRANSACTION ISOLATION LEVEL`, `HANDLER … OPEN`. A case not reported, with no clean-reset statement that
  clears it, sends the design to the fallback of §3.5.
- The critic's five: `SET ROLE` (cleared by the clean reset either way), `LOCK INSTANCE FOR BACKUP` and whether
  `UNLOCK INSTANCE` needs a privilege (§3.5 states both outcomes), `XA START` (the return-time `ROLLBACK` fails and
  the connection is closed, §3.5; the probe confirms `SERVER_STATUS_IN_TRANS` is set after it, which is expected;
  if it is not, the clean reset's failure would break the connection on the next renter's command, so A19's XA
  clause is rewritten and the owner told), SQL `PREPARE` (a dirty case, or the fallback), `SET NAMES`
  and `character_set_results` (dirty cases; the dirty reset's session setup restores them).
- From the spec review: a statement that changes session state and then fails (dirty by the ERR rule, §3.5; the
  probe may relax the rule only as §3.5 says); a caller's `START TRANSACTION` inside a driver transaction (§3.4: a
  signal if the probe finds one, otherwise documented as unsupported); the transaction tracker's strings after a real
  1213 under `autocommit=0` and after a failed DDL statement (the second and third states of §3.4); what
  `COM_RESET_CONNECTION` does to the character set, the default database, `autocommit`, the active roles and the
  backup lock (§3.5's dirty reset assumes it reinitialises the first and third from the globals and keeps the
  second, and sends the role statement and `UNLOCK INSTANCE` itself); and that a query with `SLEEP` in a `WHERE`
  clause ends in 1317 when killed while a bare `SELECT SLEEP` returns 1 (§3.4).
- Test preconditions, confirmed on both images: the `admin` login can set every global the tests change
  (`activate_all_roles_on_login` may need `ROLE_ADMIN` beside `SYSTEM_VARIABLES_ADMIN`; the init script gains the
  grant if so); the performance schema's `transaction` instrument and `events_transactions_current` consumer are on
  and a session finds its row with `PS_CURRENT_THREAD_ID()` (the service command turns them on if not); and the RSA
  public key for `Server RSA Public Key File` is read from the status variable `Caching_sha2_password_rsa_public_key`
  over TLS and written to a temporary file by the test.

**Second, speed** (the programme risk "Driver speed"): that a BCL-only driver reaches 1.2x of the reference on the
driver rows with zero allocation per row. The reference (`tools/benchmarks/efcore`) is Oracle's `MySql.Data` with
`MySqlSslMode.Disabled` and `AllowPublicKeyRetrieval = true`; it calls no `Prepare` and resets nothing on rent, so a
reference rent is one `COM_QUERY`, while a warm Darkraise rent is the clean reset's four statements and a
`COM_STMT_EXECUTE` in one write. Evidence: none yet. The plan's first task that reads rows measures `bykey` and `list`
locally against `mysql-8.4`, before the remaining codecs, the pool and TLS are built; `bykey` is recorded with and
without the clean reset's statements (prepended to each execute's write by hand, since the pool is not built yet), and a ratio above 2x stops the plan for a ruling (as PostgreSQL decision 6).

**Third, the images** (cheap, checked first): that the pinned `mysql:8.4` image starts with the copied TLS files, its
init script and `--mysql-native-password=ON`, and the pinned `mysql:9.7` image with the copied TLS files and its own
init script, both under `--disable-log-bin` on the tmpfs data directory, proven with `tools/data/servers.py up` on the
dev host before any push.

## Critic findings

Architecture critic, 2026-12-09 (`.dforge/critic-2026-12-09-data-mysql-driver-design-report.md`): 1 Blocker, 3 High,
7 Medium, 6 Nit; every Blocker and High finding is fixed in the spec.

- Blocker, autocommit inherited from the server: the session setup pins `autocommit=1` and `completion_type=NO_CHAIN`
  (§3.2, A41).
- High, a failed script partly committed yet transient: scripts outside a transaction get the batch's wrap; an
  implicit commit before the failure sets `OutcomeUnknown` (§3.4, A42).
- High, a transaction ended by the caller's `COMMIT` or DDL reported as rolled back: two lost states, the second
  with `OutcomeUnknown` (§3.4, A43).
- High, the reset probe misses `SET ROLE`, `LOCK INSTANCE`, `XA`, SQL `PREPARE`, character sets: added to the probe,
  the role statement and `UNLOCK INSTANCE` join the clean reset (§3.5, Riskiest assumption, A19; the section itself
  was lost when this list was first written and restored at Fable's review, C4).
- Medium, taken: the transaction-state tracker detects a driver transaction gone after another error, reported as
  "ended, outcome unknown" since a failed DDL statement leaves the same signature (§3.2, §3.4, Fable X2); a timeout in
  the middle of a batch (§3.4, A44); `max_prepared_stmt_count` and 1461 (§3.4, A45); a script no longer marks the
  session dirty as a whole (§3.5); the reset's reason logged and counted (§3.5); `TIMESTAMP` refused by
  `GetDateTimeOffset` (§3.6, A38); the identifier-only allowlist offered as A37's recommended answer (§3.3).
- Nit, taken: `LastInsertId` for multi-row inserts and unsigned keys (§3.1); the prepare-everything alternative named
  in A39; direct server connection stated in the README (§3.5); A4's `FLUSH PRIVILEGES` in a non-parallel group with
  `RELOAD` and a distinct `sha2_utf8` user (§3.10); the dropped `none` build stated (§3.9); the validation message
  names MySqlConnector's non-validating modes (§3.2).

## Review rulings

Fable spec review round 1, 2026-12-09 (`.dforge/spec-review-2026-12-09-data-mysql-driver-design-1-report.md`): 38
rulings, every one applied; its four undecided items (A39, A37, A38, the early CI run) are asked at the spec review.

- C1 — after a dirty reset the session takes the global `autocommit`: A41 gains the global-`autocommit=0` case.
- C2 — an implicit commit before a failure carries `OutcomeUnknown` for a wrapped batch as for a script (§3.4, A42).
- C3 — the first lost state detected is kept; a third state "ended, outcome unknown"; a caller's `START TRANSACTION` joins the probe (§3.4, A43).
- C4 — the `## Riskiest assumption` section restored, with the full probe list, the speed assumption against the stated reference, and the image check.
- F1 — the clean reset sends `SET ROLE ALL` or `SET ROLE DEFAULT` by the cached `activate_all_roles_on_login` (§3.5, A19).
- F2 — the session setup sends `SET NAMES` and tracks the schema; the dirty reset re-runs it and sends `COM_INIT_DB`, or closes a connection with no options database (§3.2, §3.5, A19).
- F3 — a caller's statement that ends in ERR marks the session dirty (§3.5, A19).
- F4 — the driver pipelines `DO 0` behind its prepares and closes when the probe shows their mark; the per-rent reset is the second fallback (§3.5).
- F5 — the isolation statement is the deliberate one-shot form; A14 reads `performance_schema` and checks the session default after.
- F6 — timeout tests use a killable `SLEEP` form; a bare `SELECT SLEEP` pins the completes-despite-the-kill branch (§3.4, A15, A16, A44).
- F7 — every full-authentication case of A4 runs right after the cache flush and proves the full path through the write hook.
- F8 — the text protocol's `FLOAT` rounding is stated and pinned in A8; after the owner's A39 answer (decision 7) it reaches only script rows and refused statements (§3.6).
- F9 — dirty means a `SESSION_TRACK_STATE_CHANGE` or schema entry on a caller statement's OK packet, never the status flag (§3.5, A19).
- F10 — the wrap under a reader: when the closing write is sent, early disposal, where a failed `COMMIT` surfaces, the guarded sequence, the README note (§3.4, A46).
- F11 — an error on the transaction or wrap prefix breaks the connection with `OutcomeUnknown` (§3.4).
- F12 — `max_allowed_packet` is read at session setup and enforced before I/O; a 1153 breaks the connection (§3.2, §3.4, A47).
- F13 — every execute answer's column definitions are read; the cache re-parses only changed bytes (§3.4).
- F14 — a `CALL`'s trailing OK is not a result; the out-parameter set is the last result (§3.4, A33).
- F15 — A44 uses durations clear of the bound; statements left pipelined on a broken connection run uncommitted (§3.4).
- F16 — A12 tests a driver transaction used as `SaveExecutor.RunInTransactionAsync` uses one; the `SaveChangesAsync` case goes to epic 21.
- F17 — §3.11 lists what epic 21 inherits, written into the programme register's row 21 note (§3.10).
- F18 — `LogText` is already shared; the TLS validation and the bounded send are extracted, the rest stays per driver, the PostgreSQL rows re-measured (§3.1).
- F19 — the `mysql` build must also hold nothing of `Darkraise.Data.Providers.Postgres`; the changed tools files are named (§3.9).
- F20 — one init script per version, a non-default role, the `performance_schema` grant, an `admin` login without `CONNECTION_ADMIN`, `--disable-log-bin` kept (§3.10).
- F21 — `DECIMAL` drops trailing zeros past scale 28 and otherwise throws, never rounds (§3.6, A8).
- N1 — the bench records `bykey` with and without the clean reset's four statements (§3.8).
- N2 — the reset counter is created by the MySQL pool driver on `PoolMetrics.Meter`; the pool code is unchanged (§3.5).
- N3 — `innodb_rollback_on_timeout` is global; the driver caches it (§3.2, §3.4).
- N4 — without a key the driver "sends nothing further" (§3.2).
- N5 — an ERR packet as the first packet is accepted, reported with `HY000`, and fuzzed (§3.2).
- N6 — `CLIENT_SECURE_CONNECTION` is not required of the server (§3.2).
- N7 — a script costs one round trip inside a transaction and two outside (§3.4).
- N8 — 1615, a batch's 1243, a cold batch's failed prepare, the wrap's prefix placement, a parameter-count mismatch and 1295 are stated (§3.4).
- N9 — the contract amendments also cover `CreateBatch`'s summary, `MessageText`'s documentation, the `IsTransient` sentence and `LastInsertId` before the end (§3.1).
- N10 — A29 keeps the bench dispatch; the early measurement and its stop rule live in the Riskiest assumption.
- N11 — a `Guid` read is judged by the value's length and form (§3.6).
- N12 — `CLAUDE.md` is among the documents this epic updates (§3.10).
- N13 — the README lists the commonly ported MySqlConnector keywords the driver refuses, and names `LOCK TABLES` beside `GET_LOCK` (§3.2, §3.5).

Fable spec review round 2, 2026-12-09 (`.dforge/spec-review-2026-12-09-data-mysql-driver-design-2-report.md`): C4 and
F1 to F8 closed; 13 rulings, every one applied:

- X1 — A44 splits into a read-the-rest case (one long statement, two instant) and a break case; §3.4 states the break's exception and flags.
- X2 — "rolled back by the server" holds only after known error numbers; any other ERR followed by a gone or replaced transaction is "ended, outcome unknown" (corrects round 1's C3); A43 gains the failed `CREATE TABLE` case.
- X3 — the dirty reset's write ends with the role statement and `UNLOCK INSTANCE` unless the probe shows `COM_RESET_CONNECTION` covers both (§3.5, A19).
- X4 — the XA probe-negative branch rewrites A19's XA clause and tells the owner (Riskiest assumption).
- Nits under C4, F1, F2, F4, F5 and F7 — the probe's catch-all outcome, the hand-prepended bench statements, the third dirty bullet reworded, no `COM_INIT_DB` without a database and the close at return, A19's named globals, no `COM_STMT_CLOSE` trailing a caller statement, the admin grants, the performance-schema instruments and the RSA key file source.
