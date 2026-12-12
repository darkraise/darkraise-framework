# SQL Server driver — design

**Written 2026-12-12** for data epic 22 (programme spec `docs/dforge/specs/2026-11-28-data-module-design.md`, R35) on
`feat/data-sqlserver-driver`, cut from `master` at `e07d37d4e` in `../darkraise-framework-ef`.
Register: `docs/dforge/registers/2026-12-12-data-sqlserver-driver.md`.

**Execution strategy:** sequential — inline execution: one plan, executed inline on `feat/data-sqlserver-driver` in
`../darkraise-framework-ef`; each task verified by a filtered `tools/test.sh --project core` run (and, for server
tests, the database containers of `tools/data/servers.py`) on the dev host under the memory cap; a server task starts
only the services it needs (`servers.py up sqlserver-2022 sqlserver-2025`), since two SQL Server containers at 2,560 MiB
beside the four other servers do not fit beside a capped build; the branch is pushed once early for one `windows=true`
dispatch when the Express step and the integrated login exist (decision 10), and for CI at the end of the epic.

**Depth:** full — risk,new-subsystem

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-12).

1. **Process.** The full dforge flow, as for every data epic (owner rule 2026-11-29); fast mode was not offered.
2. **Server versions.** Asked which servers the driver supports and CI tests, given that SQL Server 2025 has been
   generally available since 2025-11-18 and 2019 left mainstream support on 2025-02-28. Answer: **"2022 and 2025
   (Recommended)"** — R35 and the D5 stage exit of the programme spec are amended to read "SQL Server 2022 and 2025" in
   this epic's first change; a `sqlserver-2025` container joins `sqlserver-2022`. 2019 is neither tested nor refused.
3. **Integrated authentication.** Answer: **"Windows dispatch test (Recommended)"** — implemented through the BCL's
   `NegotiateAuthentication`; SQL Server Express is installed on the `windows-latest` dispatch with TCP on and a
   Windows login is tested there; scripted-server tests cover the token exchange on Linux. Kerberos against a domain
   stays untested and the README says so. This also brings SQL Server to the Windows dispatch (data-ci-services
   register row 4, data-aot-test-app register row 5) for the driver's tests.
4. **Connection strings.** Answer: **"SqlClient keywords (Recommended)"** — Microsoft.Data.SqlClient's keywords and
   aliases for every option the driver has; a SqlClient keyword the driver does not support throws naming it.
5. **Execution, batches, transactions, reset and cancellation.** **Approach:** advisor — load-bearing (the ORM's saving
   consumes the batch and transaction semantics; the execution model sets the benchmark ratio; TDS has no pipelining,
   unlike both earlier drivers). Report: `.dforge/approaches-sqlserver-execution-advisor-report.md`. Chosen:
   `sp_executesql` per command with no prepared-handle cache, one RPC request per batch, a driver transaction with
   implicit transactions on around a batch outside a transaction, the `RESETCONNECTION` bit on the next request, and
   `ATTENTION` on the same connection. Verdict **wrong** as drafted, two failures fixed: the begin request set implicit
   transactions on before `BEGIN TRANSACTION`, which takes `@@TRANCOUNT` to 2 so every commit rolled back (§3.4 now
   begins first); and the batch flag was the TDS 7.1 value `0x80` (§3.4 uses `0xFF`). Its other findings are taken:
   commit safety from the transaction `ENVCHANGE`s, not a `@@TRANCOUNT` guard (§3.4); the two statement scopes written
   down (§3.4); a parameter's declaration from its kind diverges from `datetime`, `varchar` and narrow `decimal`
   columns, so `decimal` is declared `decimal(29, s)` and epic 23's dialect casts a parameter whose column type differs,
   as the PostgreSQL dialect does (§3.6, §3.11); no isolation statement for `Unspecified`; a session check for
   `user options` and the reset acknowledgement (§3.5); the 2,098-parameter limit and the missing `RELEASE SAVEPOINT`
   (§3.4, §3.11); the `IGNORE` bit before an attention during a write (§3.4). Its cached declaration string was replaced by review
   ruling S15: the declaration is encoded straight into the request with no string and no cache (§3.4).
6. **Default encryption** (not asked: the repository answers it, PostgreSQL driver decision 2, MySQL driver decision
   6). `Encrypt=Mandatory` with full certificate and host-name validation when the caller names nothing (SqlClient's
   own default since 4.0); `TrustServerCertificate=true` is the documented way back.
7. **Parameter names** (not asked: the contract and both drivers answer it). The contract's `ParameterWriter` is
   positional and SQL text is never rewritten, so commands name their parameters `@p0`, `@p1`, … in the writer's order
   (EF Core's SQL Server naming).
8. **Server `user options` that turn `IMPLICIT_TRANSACTIONS` on** (A23, asked at the spec review). Answer: **"Refuse
   the server (Recommended)"** — the session check of §3.5 fails the connection naming `user options`; no pin and no
   extra round trip. The first server task's `user options` probes (§3.5) go to the owner and may reopen this.
9. **`ExecuteScriptAsync` outside a transaction** (Fable U1, asked at the spec review). Answer: **"Wrap like a batch
   (Recommended)"** — a script outside a transaction runs in the wrap, so it is all-or-nothing on all three servers and
   the behaviour suite written once (R11) holds; three round trips; statements SQL Server refuses inside a transaction
   fail with 226 through that call, documented (§3.4 Scripts).
10. **Early Windows dispatch** (Fable U2, asked at the spec review). Answer: **"Early Windows run (Recommended)"** —
    one `windows=true` dispatch of `ci.yml` on the pushed branch once the Express step and the integrated login (A8)
    exist, consented 2026-12-12; that answer is the consent for the push (`ALLOW_PUSH=1`) and the dispatch. Asked
    separately whether CI otherwise runs early (Windows and macOS are not covered on the dev host): **"No early run
    (Recommended)"**.

Finish and worktree follow the owner's standing rules and were not asked: a green data branch is merged into local
`master` in the primary checkout with no push (owner, 2026-11-29), and data work runs only in
`../darkraise-framework-ef`, on a branch in place (`CLAUDE.md`, owner rule 2026-11-29).

Finish: merge

Worktree: in-place

Early CI: none

## 1. Goal

`Darkraise.Data.Drivers.SqlServer`: a BCL-only, NativeAOT-clean, asynchronous SQL Server client speaking TDS under the
driver contract of architecture §3.2, usable without the ORM, that the SQL Server provider (epic 23, R36) builds on,
fast enough that its R8 driver rows can be gated later (R42).

## 2. Scope

In: R35 for SQL Server 2022 and 2025 (decision 2): pre-login, TLS (TDS 7.4 with TLS inside pre-login packets, and TDS
8.0 strict encryption), SQL login and integrated authentication (decision 3), parameterized RPC execution, batches,
transactions, cancellation, pooling; the contract amendments of §3.1; the Darkraise side of
`data.sqlserver.driver.bykey`, `.list` and `.insert` (data-benchmark-rows register row 10); fuzz targets for every
parser (R4); SQL Server behaviour tests in `Darkraise.Data.Testing`; both versions in the Linux CI job with TLS from the
test CA; SQL Server Express on the Windows dispatch; the one-provider proof extended to "selected one of three".

Out, each a candidate row: MARS; named pipes, shared memory and LocalDB; an instance name without a port (SQL Browser,
UDP 1434); Azure SQL, routing (`ENVCHANGE` type 20), read-only application intent, failover partners and
`MultiSubnetFailover`; Microsoft Entra authentication and federated authentication; Always Encrypted; idle connection
resiliency (`ConnectRetryCount`, the session-recovery feature); `System.Transactions` enlistment; client certificates;
channel binding (Extended Protection); the native `json` and `vector` types of SQL Server 2025 on the wire (the driver
does not announce them, so the server sends `json` as `nvarchar(max)`); table-valued parameters and arrays as
parameters (SQL Server has no array type, §3.6); reading or writing values of `text`, `ntext`, `image`, `sql_variant`,
`xml`, `hierarchyid`, spatial and CLR types (the reader frames and skips them, §3.6); streaming a large value in parts; bulk copy. Anything the ORM needs (dialect, provider,
`UseSqlServer`, the `orm` benchmark rows) is epic 23's.

## 3. Design

### 3.1 Files, layering and contract amendments

`src/Darkraise/Data/Drivers/SqlServer/` holds the driver: `SqlServerSource`, `SqlServerSourceOptions`,
`SqlServerEncrypt`, `ConnectionStrings/` (keyword table and parser), `Protocol/` (packet framing, the pre-login
message, the TLS-in-pre-login stream, `LOGIN7` and its feature extensions, the token reader, column metadata,
`ENVCHANGE`, `ERROR`/`INFO`, `DONE` tokens, RPC and SQL batch writers), `Authentication/` (the SQL password
obfuscation and the `NegotiateAuthentication` exchange), `Types/` (one codec per `ScalarKind` and per server type,
collations and code pages), and the internal connection, command, batch, reader, parameter writer, transaction,
attention and pool driver. Every public type carries `[Experimental("DRDATA001")]` and XML documentation (CS1591 an
error in the folder). The guard scanner of architecture §3.10 binds from the first type: the driver references only
`Drivers`, `Darkraise.Logging` and the BCL, and nothing in `Drivers.Postgres` or `Drivers.MySql`. It reuses what the
MySQL epic extracted into `Drivers` (`CertificateValidation` for validation and trust roots), and `LogText` and
`DatabaseBuffers`; it does not use `BoundedSend` (no pipelining, §3.4).

The contract keeps its shape; this epic amends it as follows, written back into architecture §3.2 in the same change:

- `ParameterWriter`'s documentation states each driver's placeholder: PostgreSQL `$1`…, MySQL `?`, SQL Server `@p0`,
  `@p1`, … in the order the values were added (decision 7).
- `DatabaseServerException`: for SQL Server, `ErrorNumber` is the error number, `SqlState` comes from the short table
  of §3.3 (`HY000` for any other number; TDS carries no SQLSTATE), `Severity` is `FATAL` for class 20 and above and
  `ERROR` otherwise, and `Detail`, `Hint`,
  `Position`, `SchemaName`, `TableName`, `ColumnName` and `ConstraintName` are null. `MessageText`'s documentation adds
  the SQL Server redaction rule (§3.3).
- `RowReader.LastInsertId` returns 0 for SQL Server (generated keys come back through `OUTPUT`, epic 23).
- `DatabaseConnection.BeginTransactionAsync`'s documentation lists `Snapshot` as supported by SQL Server.
- `SqlServerSource`'s default `DatabaseLimits` sets `MaxColumns` to 4,096 (SQL Server's limit for a `SELECT` list);
  limits a caller passes are used as given. `MaxScramIterations`, `MaxArrayLength` and `MaxMessageBytes` do not apply
  (a TDS response is a token stream, not a length-prefixed message; §3.7 maps each limit).
- `ParameterWriter.AddNull()`'s documentation says SQL Server cannot infer a type from a null, declares
  `nvarchar(4000)`, and fails with error 257 against `binary`, `varbinary` and `rowversion` columns; `AddArray`'s
  documentation names SQL Server among the drivers that throw `NotSupportedException` (§3.6).
- `DatabaseBatch`'s remarks gain the SQL Server paragraph: later calls run after one fails; outside a transaction the
  wrap makes the batch all-or-nothing; inside a transaction the caller undoes them (§3.4).
- `RowReader.RecordsAffected` documents -1 for a result without a count (§3.4 Reading).
- `DatabaseException.IsTransient`'s documentation gains the 1222 sentence beside MySQL's 1205 (§3.3).
- The internal members the driver implements, with their rule: `DatabaseConnection.IsBroken` (true after any break of
  §3.4, §3.5 and §3.7, and for a connection older than `Connection Lifetime`, §3.5); `DatabaseTransaction.IsLost` (the
  lost and interrupted states of §3.4); `ExecuteScriptAsync` (a SQL batch at session scope returning the sum of its
  counts, a count-less statement adding 0; outside a transaction it runs in the wrap, §3.4 Scripts, decision 9).

Project plumbing: `Darkraise.Data.Testing.csproj`'s `DataDrivers` property becomes `postgres,mysql,sqlserver` by
default and defines `DATA_DRIVER_SQLSERVER` when it contains `sqlserver`; SQL Server behaviour tests live in
`tests/Darkraise.Data.Testing/Behaviour/SqlServer/` under that symbol.

### 3.2 Connecting

**Transport.** TCP only (`Socket` plus `NetworkStream`); a host name is resolved and each address tried in order inside
`Connect Timeout` (default 15 s). `Server` takes `host`, `host,port` (default port 1433), an optional `tcp:` prefix, and
`host\instance,port`, whose instance name is sent in the pre-login `INSTOPT` option and must be acknowledged; an IPv6
address is accepted bare or in brackets before `,port`; `.` and `(local)` mean the local host; an instance without a port, `np:`, `lpc:`, `admin:` and `(localdb)` throw
`ArgumentException` naming the form (§2). TDS packets: an 8-byte header (type, status, length, SPID, packet id,
window); a message spans packets until the `EOM` status bit. The packet size is the `Packet Size` keyword (8,000 by
default, 512 to 32,768, as SqlClient) as acknowledged by the server's packet-size `ENVCHANGE`; a header whose length is below 8 or
above the negotiated size is a `DatabaseProtocolException` that breaks the connection.

**Pre-login and encryption** (`SqlServerEncrypt`, SqlClient's `Encrypt` values):

- `Mandatory` (the default; `true`, `yes` accepted): pre-login announces `ENCRYPT_ON`; the TLS handshake runs inside
  pre-login packets (type 0x12) through a framing stream under `SslStream`, after which all traffic is TLS. Any answer
  other than `ENCRYPT_ON` or `ENCRYPT_REQ`, `ENCRYPT_OFF` included (pre-login is unauthenticated plaintext, so an
  attacker on the path can write it), fails with `DatabaseConnectionException` naming `Encrypt` before `LOGIN7` is
  sent.
- `Optional` (`false`, `no`): pre-login announces `ENCRYPT_OFF`. When the server answers `ENCRYPT_ON` or `ENCRYPT_REQ`
  the whole session is encrypted; when it answers `ENCRYPT_OFF` only the `LOGIN7` message is (TDS login-only
  encryption, as SqlClient), and the rest of the session is plaintext; when it answers `ENCRYPT_NOT_SUP` the
  connection fails naming `Encrypt`: unlike SqlClient, the driver never sends a login, and so a password, without TLS.
- `Strict` (TDS 8.0): TLS first, with ALPN `tds/8.0`, then the pre-login and login messages under TLS; the pre-login
  request carries the `ENCRYPTION` option as SqlClient sends it and the answer's value is ignored, since encryption is
  not negotiated there; the certificate is always validated, so `TrustServerCertificate=true` with `Strict` throws
  `ArgumentException` (SqlClient ignores it silently).

An encryption byte outside the four defined values is malformed (§3.7) under every mode.

Validation, under every mode and whenever TLS is used: chain and host name, against the system trust store or the PEM
file of the driver's own keyword `Root Certificate` (which replaces the store, through the shared
`CertificateValidation`). `HostNameInCertificate` names the host the certificate must carry when it differs from
`Server`. `ServerCertificate` (SqlClient's) names a certificate file the server's certificate must equal byte for
byte, in place of chain and name validation. The only ways to weaken validation are `TrustServerCertificate=true`
(none at all) and `ServerCertificate`. A failed validation names the `SslPolicyErrors`, `Root Certificate` and
`TrustServerCertificate`, and says that SqlClient's `Encrypt=Optional` does not validate while this driver does (the
self-signed certificate of a stock server fails here). Under 7.4 framing the driver offers TLS 1.2 only (TLS 1.3's
post-handshake records would land in the plaintext stream of login-only encryption), unless the first server task's
probe shows an image negotiating 1.3 there cleanly; under `Strict` it offers 1.2 and 1.3, and 1.3 is tested there.
Revocation is not checked (README).

The pre-login request carries `VERSION`, `ENCRYPTION`, `INSTOPT` (the instance name or empty), `THREADID`, `MARS`
(off) and `TRACEID`; under 7.4 framing the answer must carry `VERSION` and `ENCRYPTION`; `FEDAUTHREQUIRED` is ignored (federated
authentication is out, §2). An answer that does not parse, repeats an option, or points outside its payload is a
`DatabaseProtocolException`.

**Login.** `LOGIN7` with TDS version 7.4 (0x74000004) under 7.4 framing and 8.0 under `Strict`; option flags as
SqlClient sends them (`fODBC` on, so `ANSI_NULLS`, `ANSI_PADDING`, `ANSI_WARNINGS`, `CONCAT_NULL_YIELDS_NULL` and
`QUOTED_IDENTIFIER` are on; a failure to switch to `Initial Catalog` or `Current Language` fails the login; read-only
intent off); host name from `Workstation
ID` (default the machine name), application name from `Application Name` (default `Darkraise.Data`), server name,
library name `Darkraise.Data`, language from `Current Language`, database from `Initial Catalog`. Feature extensions:
`UTF8_SUPPORT` only; no session recovery, federated authentication, column encryption, data classification, JSON or
vector support. The server must answer with `LOGINACK` naming the TDS version `LOGIN7` asked for (7.4, or 8.0 under
`Strict`); the first server task records the pre-login answer and the `LOGINACK` bytes of a `Strict` login on
SQL Server 2025 (the 2022 Linux image refuses TDS 8.0). A server answering an older TDS version, or a product major version below 13 (SQL Server 2016), fails naming the version, before any query.
2022 (16) and 2025 (17) are tested; 2016 and 2019 are allowed and untested, and the README says so. A routing
`ENVCHANGE` (type 20) fails naming routing (§2).

**Authentication.**

- **SQL login** (`User ID`, `Password`): the password travels in `LOGIN7` in TDS's reversible obfuscation (nibble
  swap and XOR 0xA5), which is why §3.2's encryption rules never let a login leave without TLS.
- **Integrated** (`Integrated Security=true` or `SSPI`, decision 3), behind an internal authenticator seam (first
  token, next token, status) whose production form is `NegotiateAuthentication` and which the scripted server's tests
  replace with a scripted authenticator: `NegotiateAuthentication` with package
  `Negotiate` and target name `Server SPN`, default `MSSQLSvc/<fully qualified host>:<port>`, the host being the
  canonical name `Dns.GetHostEntry` returns for the `Data Source` host, and the machine's name for `.`, `(local)` and
  `localhost`; `LOGIN7` carries `fIntSecurity` and the first token; each server `SSPI` token (0xED) is answered with an
  SSPI message (packet type 0x11) until `LOGINACK` or an error. A Negotiate failure (`NegotiateAuthenticationStatusCode`
  other than `Completed` or `ContinueNeeded`) fails the connection with `DatabaseConnectionException` naming the status
  code and `Integrated Security`; no token is logged. `User ID` and `Password` together with `Integrated Security=true`
  throw `ArgumentException`. On Linux Kerberos needs `libgssapi_krb5` and a ticket, NTLM the `gss-ntlmssp` package; the
  README says so.

The password is held in the options only, sent as UTF-16 (SQL Server's form), and never logged, put in a message or
returned by `ToString` (R5).

Every failure before `LOGINACK` and the login's `DONE` is a `DatabaseConnectionException`; when the server reported it
(18456 login failed, 4060 cannot open database, 18452 untrusted domain), the `DatabaseServerException` is its inner
exception. SQL Server sends 18456 with state 1 to the client whatever the cause, so the message cannot say which part
was wrong; the README says to read the server's log.

**Session state after login.** The driver changes no session setting: login defaults (above) are the session's state,
checked once by §3.5's session check, and the pool's reset restores them. The `ENVCHANGE`s of the login (database, language, collation, packet
size) are kept on the connection, and later database, language and collation `ENVCHANGE`s update the connection's
copy; the collation is the one sent in the type information of `nvarchar` parameters.

**Options and connection strings.** `SqlServerSourceOptions` is a plain options class; `SqlServerSource` is built from
it or from a string, and `SqlServerSourceOptions.Parse(string)` returns the options. SqlClient's keywords and aliases
(keywords match ignoring case and spaces, a superset of SqlClient's synonyms, so `DataSource` equals `Data Source`)
for `Data Source` (aliases `Server`, `Address`, `Addr`,
`Network Address`), `Initial Catalog` (`Database`), `User ID` (`UID`, `User`), `Password` (`PWD`), `Integrated Security`
(`Trusted_Connection`), `Encrypt`, `TrustServerCertificate` (`Trust Server Certificate`), `HostNameInCertificate`,
`ServerCertificate`, `Server SPN` (`ServerSPN`), `Connect Timeout` (`Connection Timeout`, `Timeout`; 15 s), `Command
Timeout` (30 s), `Application Name` (`App`), `Workstation ID` (`WSID`), `Current Language` (`Language`), `Packet Size`,
`Pooling`, `Min Pool Size`, `Max Pool Size` (100), `Connection Lifetime` (`Load Balance Timeout`; 0, no limit),
`Persist Security Info` (accepted and ignored: the options never return the password), and, accepted only at their
harmless values, `MultipleActiveResultSets=false`, `MultiSubnetFailover=false`, `Enlist=false`, `ConnectRetryCount=0`,
`Application Intent=ReadWrite`, `Authentication=SqlPassword`, `Column Encryption Setting=Disabled`; any other value of
these throws naming the keyword and value kind. The driver's own keywords, listed as such in the README: `Root
Certificate`, `Cancellation Timeout` (2 s), `Connection Idle Timeout` (300 s), `Connection Pruning Interval` (10 s),
`Include Error Detail`, `Log Parameters`. A keyword SqlClient has that the driver does not support (`Failover Partner`,
`AttachDBFilename`, `User Instance`, `Network Library`, `Transparent Network IP Resolution`, `Pool Blocking Period`,
`IP Address Preference`, …) or one nobody has throws `ArgumentException` naming it. A failure to parse names the keyword
only, never the string or a value; `Data Source` is required, and so is `User ID` unless `Integrated Security=true`;
`ToString` prints `Password=***`. Values follow SqlClient's grammar: single or double quotes, a doubled quote inside
a quoted value, surrounding whitespace trimmed, and the last occurrence of a keyword wins. `Connect Timeout=0` and
`Command Timeout=0` mean no limit. The driver reads no environment variable and no file other than the ones its
keywords name.

### 3.3 Server errors

An `ERROR` token becomes `DatabaseServerException` with `ErrorNumber` and `SqlState` from this table: 2627, 2601
(unique), 547 (foreign key or check) and 515 (null) give `23000`; 1205 (deadlock) and 3960 (snapshot isolation update
conflict) `40001`; 2628 and 8152 (truncation)
`22001`; 8115 (overflow) `22003`; 245 (conversion) `22018`; 8134 (division by zero) `22012`; any other number `HY000`.
A statement that fails often sends several `ERROR` tokens (2627 then 3621 "the statement has been terminated"); the
exception carries the first and the README says so. `INFO` tokens (class 10 and below, `PRINT` output) are not
errors: they are dropped, and logged at debug level only with `Include Error Detail=true`.

SQL Server's messages quote values in many errors (2627's duplicate key value, 2628's truncated value, 245's
conversion source, 547's constraint and column are identifiers but 8114's value is not), so with `Include Error
Detail=false`, the default, `Exception.Message` holds the error number, class, state, SQLSTATE, line number and
procedure name (neither is a value), and `MessageText` is null, except for an allowlist of errors whose message
arguments are identifiers only (207 invalid column, 208 invalid object, 2714 object exists, 3701 cannot drop, 4902
cannot find object, 1913 index exists, 547 and 515, whose arguments are constraint, database, table and column names,
and the plan's additions
checked against `sys.messages` of 2022 and 2025), whose text both carry; a syntax error (102, 156) quotes SQL text and is
not on the list. With `Include Error Detail=true` every error carries the server's text.

`IsTransient` (true only when the server did not apply the work and the cause can clear by itself): a socket-level
connect failure, a pool timeout, a write that failed before the request was fully sent, 1205 (deadlock), 3960
(snapshot update conflict; the server rolled the transaction back), 1222 (lock request timeout), and at login 17142 (server paused) and 18401 (script upgrade). It is false for 18456, 4060, a TLS
failure and a failed validation. Inside an explicit transaction `IsTransient` after 1205 means the transaction is lost;
after 1222 the transaction survives unless `XACT_ABORT` is on, and the caller rolls back before a replay (§3.4).
`OutcomeUnknown`: the connection broke after the request was written, or an error of class 20 or above (the server
closes the connection) arrived after the write; outside a transaction, an error from a command during which another
statement finished with a count (§3.4 Commands); and the committed-by-the-caller and ended-by-the-server transaction
states (§3.4). In each of these `IsTransient` is false.

### 3.4 Executing

**No pipelining.** TDS without MARS allows one outstanding request; only `ATTENTION` may be sent while a response is
being read. Every request is therefore one round trip, and the shared `BoundedSend` is not used: a request is written
whole, then its response read whole. Every write is bounded by the command's deadline and token; a write abandoned
before its message ended breaks the connection, unless the `IGNORE` rule below applies.

**Commands.** A command with parameters is one RPC request to `sp_executesql` (procedure id 10): the SQL text, a
declaration built from the parameter kinds (§3.6), then the values, named `@p0`, `@p1`, … (decision 7). The
declaration is encoded straight into the request buffer from the kinds, lengths and decimal scales, with no string and
no cache, so a warm execute allocates nothing for it. A command without parameters is one SQL batch request. SQL text is never rewritten, and no value is ever spliced into it (R5).
SQL Server runs every statement of a text, so a command is not limited to one statement; the README says so, and that
outside a transaction a multi-statement command is not atomic: SQL Server keeps running a text after a statement-level
error and commits each statement by itself. Outside a transaction, an error from a command during which another
statement finished with a count therefore carries `OutcomeUnknown` true and `IsTransient` false, whatever its number. More
caller parameters than an RPC takes (2,098 under `sp_executesql`, confirmed by the first server task) throw
`ArgumentException` naming the limit before any I/O. No prepared-handle cache: the server's plan cache reuses plans by
text and declaration, as for the reference stack, which runs every parameterized command through `sp_executesql`
(advisor finding 7). `sp_prepexec` with a cached handle is a candidate row if the benchmark misses.

**Scope** (advisor finding 5, written into the README). A parameterless command runs at session scope: its `SET`s,
`#temp` tables and `USE` persist until the pool's reset. A parameterized command, and every statement of a batch
(parameterless ones go as `sp_executesql` with no parameters), runs in `sp_executesql`'s inner scope: its `SET`s revert
and its `#temp` tables are dropped when it ends, and a `BEGIN TRANSACTION` or `COMMIT` in it raises error 266. EF Core
on SqlClient behaves the same. `SAVE TRANSACTION` and `ROLLBACK TRANSACTION <name>` do not change `@@TRANCOUNT` and
work in either scope.

**Batches.** A batch is one RPC request holding one `sp_executesql` call per statement, separated by the TDS 7.2+ batch
flag `0xFF` (never `0x80`, the TDS 7.1 value, and never `0xFE`, which means no-execute; advisor finding 3): one round
trip. The response is read to its end before an error surfaces, so the connection comes back idle; the error carries
`StatementIndex`, the zero-based index of the first failing statement (each call ends in its own `DONEPROC`), and the
results after it are discarded. SQL Server runs every later call of a request after one fails (advisor finding 4), so:

- Outside an explicit transaction, a batch of two or more statements runs in a driver transaction (the wrap): the begin
  request, the batch request, then the commit request when no statement failed and the rollback request otherwise.
  Three round trips, as EF Core's `SaveChanges` on SqlClient spends (begin, command, commit). The wrap applies only
  while the tracked transaction descriptor is 0: a batch sent while a caller's raw `BEGIN TRANSACTION` is open runs as
  inside an explicit transaction. In the wrap's lost states: rolled back by the server, the causing error is thrown
  after the rollback request; committed by a caller's statement, the rollback request is sent and the batch throws
  `DatabaseException` naming the statement index with `OutcomeUnknown` true and `IsTransient` false.
- Under a reader (`ExecuteReaderAsync` on a batch), the wrap's commit or rollback request is sent when the reader
  reaches the end of the last result, or at `DisposeAsync`; a reader disposed early drains the response under the idle
  rule's bounds (§3.5), then commits when no statement failed and rolls back otherwise, an abandoned statement's error
  not thrown; a drain past the bounds sends `ATTENTION` and, if that fails, breaks the connection, nothing committed.
  A failed wrap commit surfaces from the call that read the last result's end, or from `DisposeAsync` when every result
  had been read, as `DatabaseException` with `OutcomeUnknown` false after the rollback request. The wrap's locks are
  held until the caller has read the results (README).
- Inside an explicit transaction there is no wrap: calls after a failed one still run, and the caller's savepoint or
  rollback undoes them (the ORM saves under its own savepoint). The README says so.

**Scripts** (decision 9). The internal `ExecuteScriptAsync` sends its text as one SQL batch request at session scope.
Outside a transaction (the tracked descriptor 0) every script gets the batch's wrap, whatever its statement count: the
begin request, the script, then the commit request when no statement failed and the rollback request otherwise, so a
script's DML is all-or-nothing as on PostgreSQL and MySQL, at three round trips. The wrap's lost-state outcomes are
the batch's. Statements SQL Server refuses inside a transaction (`CREATE`, `ALTER` and `DROP DATABASE`, `BACKUP`,
`RECONFIGURE`) fail with error 226 through this call, and the README and the porting guide say so; the ORM's own schema
code is unaffected, since `SchemaManager` sends each DDL statement as a lone command. Inside an explicit transaction a
script runs unwrapped in one round trip.

**Transactions.** A driver transaction (an explicit one, or the wrap) begins with one SQL batch request:
`SET TRANSACTION ISOLATION LEVEL <level>` (omitted for `Unspecified`), `BEGIN TRANSACTION`, then
`SET IMPLICIT_TRANSACTIONS ON`, in that order (advisor finding 1: with implicit transactions on before it, `BEGIN
TRANSACTION` would take `@@TRANCOUNT` to 2 and no `COMMIT` would commit). Implicit transactions are on so that, after
the server rolls the transaction back mid-request (a deadlock, or any error under `XACT_ABORT ON`), the calls that run
behind it open a new implicit transaction instead of committing one by one, and the driver's rollback discards them.
`ReadUncommitted`, `ReadCommitted`, `RepeatableRead`, `Serializable` and `Snapshot` are supported; `Chaos` throws
`NotSupportedException` before any I/O. `BeginTransactionAsync` while the tracked descriptor is not 0 (a caller's raw
`BEGIN TRANSACTION` is open) throws `InvalidOperationException` before any I/O (the contract's "already open"). SQL Server's isolation level is session-scoped, so
the commit and rollback requests of a transaction that set one restore `SET TRANSACTION ISOLATION LEVEL READ
COMMITTED`.

Every end request is ordered `SET IMPLICIT_TRANSACTIONS OFF`, the isolation restore when needed, then the `COMMIT
TRANSACTION` or `IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION` last, so a descriptor of 0 afterwards proves the `SET`s ran
(an attention landing between a `COMMIT` and a later `SET` would leave implicit transactions on for the rest of the
rent). An end request after which the descriptor is not 0, and a begin request that did not run to its last statement
(an error, or `DONE_ATTN`), are followed by one rollback request, and the connection breaks if the descriptor is still
not 0.

The driver tracks the 8-byte transaction descriptor from every `ENVCHANGE` (begin 8, commit 9, rollback 10) and sends
the current one in the `ALL_HEADERS` of every request. A transaction's fate is read from those changes, never from a
`@@TRANCOUNT` guard (advisor finding 2):

- **Commit.** The commit request is sent only while the transaction is alive: the descriptor equals the begin request's and no rollback or
  commit `ENVCHANGE` arrived since. Success is a commit `ENVCHANGE` for that descriptor in its response. A response
  without one (a caller's nested `BEGIN TRANSACTION` left `@@TRANCOUNT` above 1, or the `COMMIT` failed) is followed
  by the rollback request, and `CommitAsync` throws `DatabaseException` saying nothing was committed and why,
  `OutcomeUnknown` false. A `CommitAsync` whose response carries the commit `ENVCHANGE` returns normally even when a
  timeout or the token raced it; otherwise it sends the rollback request and throws the `DatabaseTimeoutException` or
  `OperationCanceledException` with `OutcomeUnknown` false.
- **Rollback.** Disposing an uncommitted transaction sends the rollback request.
- **Lost.** A rollback `ENVCHANGE` the driver did not ask for marks the transaction **rolled back by the server**
  (with the error that caused it: 1205 and 3960 set `IsTransient`), a commit `ENVCHANGE` it did not ask for marks it
  **committed by the caller** (a raw `COMMIT`), with the statement's index, and a transaction-ended `ENVCHANGE` (type
  17) marks it **ended by the server**. SQL Server's DDL is transactional and commits nothing by itself, so only a
  caller's own statement can commit part of the work. Every lost state refuses every command with
  `InvalidOperationException` naming the state and the statement index, and writes nothing until `RollbackAsync`;
  `CommitAsync` throws `DatabaseException` saying the transaction was rolled back, ended, or that statement N committed
  it. `OutcomeUnknown` is false for rolled back by the server and true for committed by the caller (the work before
  statement N is committed and the rest rolled back, so a replay would apply the first part twice, as the MySQL
  driver's ended-by-the-caller state) and for ended by the server; `IsTransient` is false for both of those. The lost
  and interrupted states set the internal `DatabaseTransaction.IsLost` the ORM reads, as the MySQL driver's lost states
  do.

Other `ENVCHANGE` types: 11, 12, 15 and 16 (distributed transactions, out of scope) break the connection naming the
type; any other unknown type is skipped by its length, while an unknown token type stays malformed (§3.7).

What the server does with a request whose descriptor is stale after a mid-request rollback, and whether an implicit
transaction opened inside `sp_executesql` raises 266, are probed by the first server task (Riskiest assumption); the
driver sends the descriptor of the latest `ENVCHANGE`, 0 after a rollback.

**Reading.** The connection owns one read buffer (one packet, grown up to `MaxRowBytes` for a larger row, shrunk on
return to the pool); the reader decodes fields in place; `ReadAsync` completes synchronously while whole rows remain in
the buffer. Results follow one rule for a call (an `sp_executesql` RPC, whether a lone parameterized command or a
batch entry, or the SQL batch of a parameterless command), so the same statement has the same shape whether
`SaveExecutor.RunAloneAsync` or `RunBatchAsync` sends it (architecture §3.2's one result per caller statement, which
`SaveExecutor` relies on): each `COLMETADATA` starts a result; a call that sends none is one result with `FieldCount`
0 (a `SAVE TRANSACTION`, an `UPDATE` without `OUTPUT`); a result's `RecordsAffected` is the sum of the `DONE` and
`DONEINPROC` counts carrying `DONE_COUNT` whose current command is not `SELECT` (SqlClient's rule) that arrive in its
span, counts before a call's first `COLMETADATA` belonging to that first result, and -1 when none arrived (the
caller's own `SET NOCOUNT ON`; the README says the ORM needs counts). `DatabaseCommand.ExecuteAsync` and
`DatabaseBatch.ExecuteAsync` count -1 as 0 (PORTING.md "Row counts", as `PostgresBatch` does). `NextResultAsync` steps
results within and across calls.
`RETURNSTATUS` and `RETURNVALUE` tokens (from `sp_executesql` itself) are consumed and not surfaced.

**Timeout and cancellation.** `DatabaseCommand.Timeout` overrides `Command Timeout`; zero means none; it bounds each
wait for the server. A timeout or the caller's token sends `ATTENTION` on the same connection and waits `Cancellation
Timeout` for the `DONE` that carries `DONE_ATTN`, reading and discarding everything before it. A cancel that arrives
while a multi-packet request is still being written first ends the message with the `IGNORE` status bit (advisor
finding 10). What the server answers to a message ended with `EOM|IGNORE`, and whether an `ATTENTION` behind it is
acknowledged separately, is probed by the first server task; if the answer cannot be pinned on both versions, a cancel
during a multi-packet write breaks the connection instead, and A25's clause is rewritten to that. Outcomes:

- The attention is acknowledged: a timeout throws `DatabaseTimeoutException` (`IsTransient` and `OutcomeUnknown`
  false), a token `OperationCanceledException`; the connection stays usable. `ATTENTION` cancels the whole request, so
  no later call of a batch runs. With `XACT_ABORT` off an attention does not roll back an open transaction: the wrap
  rolls back, and an explicit transaction is marked **interrupted**: it refuses commands until `RollbackAsync`, and
  `CommitAsync` throws `DatabaseException` saying a timeout or cancellation interrupted it.
- The request completed before the attention reached the server: the response's final `DONE` still carries
  `DONE_ATTN` (TDS always acknowledges), and the command's result is discarded and the cancellation reported, since the
  caller asked for it. The tokens before `DONE_ATTN` show which statements finished: when a caller statement finished
  outside any transaction (autocommitted), the timeout or the cancellation carries `OutcomeUnknown` true (on the
  `OperationCanceledException`, through a `DatabaseConnectionException` inner exception that leaves the connection
  usable), since a replay would apply it twice; it stays false when nothing finished or the wrap or a transaction will
  roll the work back.
- No acknowledgement within `Cancellation Timeout`: the connection breaks; a timeout's `DatabaseTimeoutException`
  carries `OutcomeUnknown`, and a token's `OperationCanceledException` has a `DatabaseConnectionException` with
  `OutcomeUnknown` as inner exception.

A command ends only after its timer and token registration are disposed; an attention is only ever sent for the request
in flight.

### 3.5 Pooling and the reset

The pool is `Drivers/Pooling`, its code unchanged; the SQL Server pool driver supplies open, reset, test and close.
Defaults: minimum 0, maximum 100, idle lifetime 300 s, pruning 10 s, `Connection Lifetime` (0, none) closing a
connection older than it (the pool driver's `IsBroken` reports such a connection with the reason `connection lifetime`,
and `ConnectionPool.Return` and the rent check both call it, so it closes at return and at rent), FIFO waiters bounded by `Connect Timeout` with `DatabaseTimeoutException` naming
host, database, maximum size, connections in use and waiters. Counters and logging as PostgreSQL §3.4 (meter
`Darkraise.Data` per source, pool name `host:port/database`).

**The session check.** After login, one SQL batch reads `@@OPTIONS`. A server whose `user options` turn
`IMPLICIT_TRANSACTIONS` on is refused with `DatabaseConnectionException` naming `user options` and
`IMPLICIT_TRANSACTIONS` (a lone write would otherwise stay uncommitted and be rolled back at return), and so is one
whose `user options` turn `NOCOUNT` on (no row counts, so the ORM's affected-row checks would fail); `XACT_ABORT` on is
allowed, and the lost-state rules of §3.4 cover it. This is one round trip per physical connection, not per rent. The
check is not repeated after a reset on the condition that the first server task's probe shows a `RESETCONNECTION`
restoring the login's options and not adopting a `user options` value changed since the login; whether `user options`
reaches a session logged in with `fODBC` at all is probed too (`@@OPTIONS` after login and after a reset with `user
options` at 2, 512 and 16384, and after changing it under a pooled session). Both results go to the owner with A23's
question, since they decide whether refusing is enough.

**The reset.** The first request after a rent of a connection that ran anything carries the `RESETCONNECTION` status
bit (0x08) on its first packet: zero round trips, the reset pipelined with the next command (R16). The response must
carry the reset acknowledgement (`ENVCHANGE` 18) before the first token of the request's own answer (pending the first
server task's probe of its position); one without it breaks the connection, and the command fails with
`DatabaseConnectionException`, `OutcomeUnknown` true. There is no dirty tracking: with no prepared-handle cache there
is nothing to preserve, so a used connection is always reset. The reset restores the login's database, language and
`SET` options, drops `#temp` tables, releases session application locks, and closes cursors; it keeps an isolation
level a caller set with a raw `SET TRANSACTION ISOLATION LEVEL` at session scope (SQL Server's `RESETCONNECTION` does
not restore it, observed on 2022 and 2025, ruling reset-isolation, 2026-12-12), while a driver transaction's end
request restores `READ COMMITTED` itself (§3.4); the README lists it beside what it keeps, and says that, as with both
earlier drivers, the reset runs on the next use, so an idle pooled connection keeps a session application lock and its
`#temp` tables until then.

**The idle rule** is architecture §3.9's: an unread result is drained up to `MaxDrainBytes` and `Cancellation Timeout`;
past either the driver sends `ATTENTION` and waits `Cancellation Timeout`, otherwise the connection breaks; an open
driver transaction, or a transaction the caller opened with a raw `BEGIN TRANSACTION` (the tracked descriptor is not
0), is then rolled back with the rollback request, at return and not on the next use, and a connection whose rollback
request fails is closed. Starting a command while a reader is open throws `InvalidOperationException`.
At rent a connection readable while idle (`Socket.Poll`: end of stream, or an unsolicited token) is discarded and its
eviction logged with its reason.

### 3.6 Values

| `ScalarKind` | Parameter declared as | Getter reads |
|---|---|---|
| `Boolean` | `bit` | `bit` |
| `Int16` | `smallint` | `smallint`, `tinyint` |
| `Int32` | `int` | `int`, `smallint`, `tinyint` |
| `Int64` | `bigint` | `bigint`, `int`, `smallint`, `tinyint` |
| `Single` | `real` | `real` |
| `Double` | `float` | `float`, `real` |
| `Decimal` | `decimal(29, s)`, `s` the value's scale (29 digits is the most `System.Decimal` holds) | `decimal`, `numeric`, `money`, `smallmoney` |
| `String` | `nvarchar(4000)`, or `nvarchar(max)` above 4,000 characters | `nvarchar`, `nchar`, `varchar`, `char` |
| `Bytes` | `varbinary(8000)`, or `varbinary(max)` above 8,000 bytes | `varbinary`, `binary`, `timestamp`/`rowversion` |
| `Guid` | `uniqueidentifier` | `uniqueidentifier` |
| `DateOnly` | `date` | `date` |
| `TimeOnly` | `time(7)` | `time` |
| `DateTime` | `datetime2(7)` | `datetime2`, `datetime`, `smalldatetime`, `date` |
| `DateTimeOffset` | `datetimeoffset(7)` | `datetimeoffset` |
| `TimeSpan` | `time(7)` | `time` |

Rules: integer getters widen and never narrow; a getter on a type its row does not list throws `InvalidCastException`
naming the column and the server type, and so does a typed getter on NULL. A `decimal` value with more significant
digits than `System.Decimal` holds throws `InvalidCastException` naming the column: trailing zeros past scale 28 are
dropped, and a value needing more precision or scale throws, never rounded. A `TimeSpan` parameter outside
`[0, 1 day)` throws `ArgumentException` before any I/O (it maps to `time`, EF Core's mapping). A `DateTime` parameter
of `DateTimeKind.Local` throws `ArgumentException` naming the kind; `Utc` and `Unspecified` values are written as their
wall clock, and `GetDateTime` returns `Unspecified`. `GetDateTimeOffset` reads the stored offset. `AddNull(kind)`
declares the kind's type; `AddNull()` declares `nvarchar(4000)` (no single type converts implicitly to more column
types, and SqlClient infers the same), which fails with error 257 against `binary`, `varbinary` and `rowversion`
columns (§3.1); the ORM's null raw-SQL hole calls it (`ValueSlots.Write`), handed to epic 23 (§3.11). A declaration follows the value's kind, not the
column's type, and the raw driver's README says what that costs (advisor finding 6): a `DateTime` declared
`datetime2(7)` compared with a `datetime` column can miss rows under compatibility level 130 or later, a string sent as
`nvarchar` compared with an indexed `varchar` column converts the column and can defeat the index, and a `decimal(29,
s)` in arithmetic can round differently from a narrower column type; the cure is a `CAST(@pN AS <column type>)` in the
SQL, which epic 23's dialect writes (§3.11). `varchar`
and `char` results decode through their collation's code page: a UTF-8 collation as UTF-8; otherwise the code page
comes from the collation's sort id when it is not 0 (a SQL collation such as `SQL_Latin1_General_CP437_CI_AS` has LCID
1033 and code page 437) and from the LCID otherwise, decoded through
`CodePagesEncodingProvider.Instance.GetEncoding(int)` called directly (never `Encoding.RegisterProvider`, which would
change the host process). An unknown code page, and bytes invalid in the column's code page, throw
`InvalidCastException` naming the column and the collation. JSON is
text: `GetString` reads `nvarchar(max)`, and SQL Server 2025's `json` column arrives as `nvarchar(max)` because the
driver does not announce JSON support. `(max)` values arrive as partially length-prefixed chunks, reassembled up to
`MaxFieldBytes`. Arrays have no SQL Server type: the array overloads of `ParameterWriter` throw `NotSupportedException`
naming table-valued parameters as the candidate row. `GetGuid` reads `uniqueidentifier` in SQL Server's byte order,
which is `Guid`'s own (`new Guid(bytes)`).

Framing is implemented for every data type a TDS 7.4 server can send, so the reader steps and drains any row: a value
of a type the table does not list (`text`, `ntext`, `image`, `xml`, `sql_variant`, `hierarchyid`, spatial and other
CLR types) is skipped, and every getter on it throws `InvalidCastException` naming the column and the server type.

### 3.7 Untrusted input and fuzzing

Every packet length, token length, `COLMETADATA` column count, `PLP` chunk and total length, collation, `ENVCHANGE`
value, pre-login option offset and length, and `SSPI` token is checked against `DatabaseLimits` before the allocation or
work it sizes (a 64 KiB fixed cap for an `SSPI` token); a violation or malformed bytes throw
`DatabaseProtocolException` (before `LOGINACK`, `DatabaseConnectionException`) and break the connection, the message
naming the limit property, its value, the declared size and the token. An unknown token type is malformed. The limits
map to TDS as follows:

| Checked | Against | Message names |
|---|---|---|
| A packet's length | the negotiated packet size | `Packet Size` |
| A row's fields, summed as the row accumulates | `MaxRowBytes` | `MaxRowBytes` |
| A field, and a `PLP` total, declared or summed over chunks of unknown total | `MaxFieldBytes` | `MaxFieldBytes` |
| A `COLMETADATA` column count | `MaxColumns` | `MaxColumns` |
| `FEATUREEXTACK` data and an `SSPI` token | a fixed 64 KiB | the token |

`MaxMessageBytes` does not apply (§3.1). Buffers come
from `DatabaseBuffers`. Each read loop checks the token and the deadline once per packet.

Three fuzz targets (`tests/Darkraise.Imaging.Testing/Fuzzing/`, entries of `FuzzTargets.All`, registered as `fuzz.`
assets in `tests/assets/verification/register.json`), each driving the asynchronous reader over an in-memory stream:
`data-sqlserver-tokens` (packet framing, the pre-login answer, `LOGINACK`, `ENVCHANGE`, `ERROR`/`INFO`, `SSPI`,
`FEATUREEXTACK`, `COLMETADATA`, `ROW`, `NBCROW`, `RETURNSTATUS`, `RETURNVALUE`, `ORDER`, the `DONE` family, and the
column and row layouts of the types the driver frames but does not read, §3.6),
`data-sqlserver-values` (every type decoder, `PLP` reassembly and collations; `InvalidCastException` allowed as for the
other drivers) and `data-sqlserver-connstring`. Gate 4 needs a clean hour per target before merge.

### 3.8 Benchmarks

The Darkraise side of `data.sqlserver.driver.bykey`, `.list` and `.insert`: runners in `BenchCommand` over
`SqlServerSource`, connecting as the reference does (`tools/benchmarks/efcore/BenchContext.cs`) with
`Encrypt=Optional;TrustServerCertificate=true`, which against the containers' `forceencryption=0` gives the same
login-only encryption and plaintext session the reference gets, the rows' `managed`
keys removed from `rows.json` (contract C-10). Recorded, not gated (R42 is epic 29's). The first reader task measures
`bykey` and `list` locally against `sqlserver-2022` before the rest is built (Riskiest assumption); a ratio above 2x
there stops the plan for a ruling, as in PostgreSQL decision 6.

### 3.9 One provider of three

The Linux job's single-driver publishes of the NativeAOT data test app gain a third, `DataDrivers=sqlserver`, before
the servers start. `tools/data/map_check.py` fails unless the default build's map holds `PostgresSource`, `MySqlSource`
and `SqlServerSource`, each single-driver build's map holds nothing of the other two drivers' namespaces (nor
`Darkraise.Data.Providers.Postgres` or `.MySql` outside their builds), and the default binary is larger than each
(R1). The files that change: `tools/data/map_check.py`, `tools/tests/test_map_check.py`, `tools/tests/test_workflows.py`
and the workflow; the tools tests are run by hand.

### 3.10 Tests and CI

- **Unit tests** (`tests/Darkraise.Tests/Data/Drivers/SqlServer/`): connection strings, packet and token reader,
  pre-login and login framing, codecs, errors and redaction, the transaction state machine, attention, the pool driver
  and the fuzz seeds, over `SqlServerScriptedServer`, a scripted in-memory TDS peer with a write hook that counts
  requests.
- **Behaviour tests** (`tests/Darkraise.Data.Testing/Behaviour/SqlServer/`, under `DATA_DRIVER_SQLSERVER`): every
  server statement of the acceptance list against the announced `sqlserver` servers, run by `BehaviourSuiteTests` and
  by the NativeAOT app `darkraise-data-tests`.
- **Containers** (`tools/data/compose.yml`, `tools/data/servers.py`): `sqlserver-2025` joins `sqlserver-2022`, its
  image pinned by digest; both get a server certificate from the test CA (`mssql-conf` `network.tlscert`,
  `network.tlskey`, `network.forceencryption=0`, so `Optional` and plaintext-after-login stay testable), and
  `servers.py connection` learns the `sqlserver` provider. The certificate is the shared server certificate
  `tools/data/servers.py` already issues for the other servers (CN and `subjectAltName` `IP:127.0.0.1` only), so A2's
  default case connects by `127.0.0.1` and its mismatch case by `localhost`; the CA and the server certificate files
  are what `Root Certificate` and `ServerCertificate` name in the tests. The servers file's `sqlserver` entries are
  what the tests read. Memory: each container stays at its 2,560 MiB cap. The `servers.py` changes: `TLS_PROVIDERS`
  gains `sqlserver`, `SQLSERVER_MAJOR_VERSIONS` gains `"2025": 17`, a prepare step copies the certificate and key
  readable by the `mssql` user and writes the `mssql.conf` settings, each `sqlserver` entry gains its `ca`, an `admin`
  role (for A23) and `ALLOW_SNAPSHOT_ISOLATION` on the test database (for A20).
- **Linux CI**: the data steps already start `sqlserver-2022`; they start `sqlserver-2025` too, and the `data` and
  `data-aot` suites include the SQL Server rows; `Data runs agree` compares their counts as today.
- **Windows dispatch**: a step installs SQL Server 2022 Express from the full offline media `SQLEXPR_x64_ENU.exe`, not
  the download bootstrapper (pinned by SHA-256, cached by `actions/cache`, TCP on port 1433, mixed authentication, the
  runner's account a login). Its entry carries no `ca` and is reached with `TrustServerCertificate=true`, so the
  statements needing the test CA (A2, A3, A5) skip for it in both hosts alike; `servers.py` writes its entry
  with `"integrated": true`, and the `data` and `data-aot` suites run the SQL Server behaviour tests there, the
  integrated login among them (`DARKRAISE_DATA_REQUIRE` gains its id).
- **Origins** (gate 9): Microsoft.Data.SqlClient (MIT), the release tag current when the first porting task runs,
  named in each header. Adapted, with the three-line header: the keyword and alias table, the collation LCID and
  sort-id to code-page table, and any `LOGIN7` flag constants copied. Behavioural reference only, no header: packet,
  token and type layouts (MS-TDS, with its one stable URL in `THIRD-PARTY-NOTICES.md`, architecture §3.13).
  `THIRD-PARTY-NOTICES.md` gains SqlClient's notice in the first change that adapts.
- **Registers and documents**: R35 and the D5 stage exit amended (decision 2); architecture §3.2 (§3.1's amendments)
  and §3.13 notes; the data-benchmark-rows register row 10 note; data-ci-services row 4 and data-aot-test-app row 5
  updated for the SQL Server half; the programme register's row 23 note (§3.11), in the same change as R35's
  amendment; the README section; `CLAUDE.md` (namespace, CI paragraph, suite counts); both `DARKRAISE_DATA_REQUIRE`
  lists; `--minimum-expected-tests`; and the Linux job's time budget for one more NativeAOT publish and one more
  container.

### 3.11 Handed to epic 23

- Parameter declarations follow the kind (§3.6): the dialect casts a parameter whose column's store type is not the
  kind's declared type (`CAST(@pN AS datetime)`, `varchar(n)`, `decimal(p, s)`), as the PostgreSQL dialect writes
  `$n::<store type>`; whether a store-type hint in the contract would be cheaper than the cast is epic 23's to measure.
- SQL Server has no `RELEASE SAVEPOINT`: the dialect's release produces nothing, and the save path skips an empty
  prefix rather than counting it in `StatementIndex`.
- The 2,098-parameter limit of §3.4: a statement stays below it (each batch entry is its own RPC), and padded
  `collection.Contains` lists meet it per statement.
- Trigger statements' counts join a result's `RecordsAffected` unless the trigger sets `NOCOUNT`, so the save path's
  "exactly one" check needs the dialect's answer.
- `SCOPE_IDENTITY()` is `numeric(38, 0)`, which `GetInt64` refuses.
- Savepoint names are at most 32 characters.
- `Snapshot` needs `ALLOW_SNAPSHOT_ISOLATION` on the database.
- The null raw-SQL hole (`AddNull()`, §3.6) declares `nvarchar(4000)` and fails against binary columns: a porting-guide
  row.
- Generated keys and defaults come back through `OUTPUT INSERTED.…` (`LastInsertId` is 0); a table with triggers needs
  `OUTPUT … INTO` a table variable, as EF Core does.
- Savepoints are `SAVE TRANSACTION`/`ROLLBACK TRANSACTION <name>`, with no release statement.
- The job storage contract rows for this provider's servers (programme register row 23).

This list is written into the programme register's row 23 note in the same change as R35's amendment.

## Acceptance

A1. [test, high] `SqlServerSource` built from an options object and from a SqlClient-style string naming the same server opens a connection to SQL Server 2022 and to SQL Server 2025 in CI, and `SELECT 1` returns 1 on each.
A2. [test, neg, high] With no `Encrypt` given, connecting to a CI server whose certificate the trust store does not accept fails with `DatabaseConnectionException` whose message names `RemoteCertificateChainErrors`; with `Root Certificate` set to the CI CA it connects by `127.0.0.1`; with `Data Source=localhost`, which the certificate does not carry, it fails naming `RemoteCertificateNameMismatch`, and connects again with `HostNameInCertificate=127.0.0.1`; `TrustServerCertificate=true` connects without `Root Certificate`.
A3. [test, high] `Encrypt=Strict` connects to SQL Server 2025 with the CI CA (TLS before pre-login, ALPN `tds/8.0`); against the SQL Server 2022 Linux image, which refuses TDS 8.0 (errorlog 17821, microsoft/mssql-docker#878), it fails with `DatabaseConnectionException` within `Connect Timeout`; and `Encrypt=Strict;TrustServerCertificate=true` throws `ArgumentException` before any I/O.
A4. [test, neg, high] Over the scripted server: under `Encrypt=Optional` a server answering `ENCRYPT_OFF` receives the `LOGIN7` message inside TLS and later requests in plaintext; a server answering `ENCRYPT_NOT_SUP` makes the connection fail naming `Encrypt` under `Mandatory` and `Optional`, and so does a server answering `ENCRYPT_OFF` under `Mandatory`, the write hook showing no `LOGIN7` sent in each case; an encryption byte outside the four values fails with `DatabaseConnectionException` under every mode.
A5. [test, high] `ServerCertificate` naming the server's certificate file connects without the CA; naming another certificate fails naming `ServerCertificate`.
A6. [test, neg, high] No log line, exception message or `ToString` result produced while connecting, failing to connect, parsing a connection string, executing or failing a command contains the password, and none contains a parameter value unless `Log Parameters=true` or `Include Error Detail=true`.
A7. [test, high] A wrong password raises `DatabaseConnectionException` with an inner `DatabaseServerException` of `ErrorNumber` 18456 and `IsTransient` false; an unknown `Initial Catalog` raises it with 4060.
A8. [test, high] On the Windows dispatch, `Integrated Security=true` with no `User ID` connects to the installed SQL Server Express as the runner's account (`SELECT SUSER_SNAME()` returns it), through the xUnit host and the NativeAOT app.
A9. [test, neg, high] Over the scripted server on Linux, with a scripted authenticator in the seam of §3.2, an integrated login sends `LOGIN7` with `fIntSecurity` and the authenticator's first token, relays each server `SSPI` token to it and its answers back until `LOGINACK`, and an authenticator status other than `Completed` or `ContinueNeeded` fails the connection with `DatabaseConnectionException` naming the status code and `Integrated Security`, with no token in any log line; `Integrated Security=true` together with `User ID` throws `ArgumentException`.
A10. [test, neg, high] A scripted server answering TDS 7.3, or a product major version of 12, fails with `DatabaseConnectionException` naming the version before any query; a routing `ENVCHANGE` fails naming routing; `host\instance,port` sends the instance in `INSTOPT`, and a scripted answer that does not acknowledge it fails naming the instance.
A11. [test, high] A server error carries `ErrorNumber` and the `SqlState` of §3.3 (a duplicate key reads 2627 and `23000`, a deadlock 1205 and `40001`); 1205 from a real deadlock between two sessions sets `IsTransient`; 3960 from a snapshot update conflict on A20's snapshot database reads `40001`, sets `IsTransient` and marks the transaction rolled back by the server; a statement answering 2627 then 3621 raises the 2627.
A12. [test, neg, high] With `Include Error Detail=false`, the default, a duplicate-key error (2627) has `MessageText` null and an `Exception.Message` holding only the number, class, state and SQLSTATE, with no part of the key value; an invalid object name (208) carries its text; with `Include Error Detail=true` the 2627 carries the server's text.
A13. [test, high] Each kind of §3.6, and NULL for each, round-trips through a parameter and a result column of its declared type, read back by a parameterless command and by a parameterized one; each "getter reads" type of the table reads through its getter; `AddNull()` writes NULL into `int`, `datetime2`, `uniqueidentifier` and `nvarchar` columns.
A14. [test, neg, high] A getter whose kind does not read the column's type, a typed getter on NULL, a `decimal(38, 0)` value above `System.Decimal`'s range and, over the scripted server, a `varchar` column of an unknown code page each throw `InvalidCastException` naming the column and the server type; `AddNull()` into a `varbinary` column fails with a `DatabaseServerException` of `ErrorNumber` 257; a `DateTimeKind.Local` parameter and a `TimeSpan` of one day or more throw `ArgumentException` before any I/O; an array parameter throws `NotSupportedException`.
A15. [test, high] A 10 MiB `nvarchar(max)` and a 10 MiB `varbinary(max)` round-trip whole; a `varchar` column under a UTF-8 collation, one under `Latin1_General_CI_AS` (code page 1252), one under `SQL_Latin1_General_CP437_CI_AS` (437, from the sort id) and one under `Japanese_CI_AS` (932, multi-byte) read back equal to what was written; a SQL Server 2025 `json` column reads through `GetString`.
A16. [test, high] Counted by the write hook, a parameterized command is one request to `sp_executesql` and a parameterless one is one SQL batch; a batch of three parameterized `INSERT`s is one request inside an explicit transaction and three (begin, batch, commit) outside one; the batch request separates its calls with `0xFF`.
A17. [test, neg, high] When a batch's second statement fails (a duplicate key), outside a transaction no row of the batch is committed and the error carries `StatementIndex` 1; inside an explicit transaction the third statement's row is present until the caller rolls back.
A18. [test, neg, high] When a batch's statement is the victim of a real deadlock, outside a transaction no row of the batch is committed (the calls behind the deadlock ran inside an implicit transaction the wrap rolled back); inside an explicit transaction the next command throws `InvalidOperationException` naming the rolled-back state, `CommitAsync` throws `DatabaseException` with `OutcomeUnknown` false, and no row of the transaction is committed.
A19. [test, neg, high] Inside a driver transaction, a caller's raw `COMMIT` marks it committed by the caller (the next command throws `InvalidOperationException` naming the statement index, and `CommitAsync` throws `DatabaseException` with `OutcomeUnknown` true and `IsTransient` false); a caller's `BEGIN TRANSACTION` that leaves `@@TRANCOUNT` at 2 makes `CommitAsync` throw `DatabaseException` saying nothing was committed, and no row of the transaction is committed; with a caller's raw `BEGIN TRANSACTION` open, `BeginTransactionAsync` throws `InvalidOperationException` before any I/O and a two-statement batch is sent with no wrap (write hook: one request).
A20. [test, high] Each supported isolation level begins a transaction whose level, read from `sys.dm_exec_sessions` for the session, matches (`Snapshot` on a database with snapshot isolation allowed); after the transaction ends, and on the next rent, the session's level is `READ COMMITTED`; `Unspecified` sends no isolation statement (write hook); `Chaos` throws `NotSupportedException` before any I/O.
A21. [test, high] A parameterless command that creates `#t` and sets `SET LANGUAGE`, followed by a second parameterless command on the same connection, sees `#t` and the language; after the connection returns to the pool and is rented again, `#t` is gone, the language, the database and `@@OPTIONS` are the login's, the isolation level a raw `SET TRANSACTION ISOLATION LEVEL SERIALIZABLE` set is still serializable (the reset keeps it, §3.5), and a session application lock (`sp_getapplock` with `@LockOwner='Session'`) is free.
A22. [test, high] The first request after a rent of a used connection carries the `RESETCONNECTION` bit and costs no extra round trip (write hook); a scripted response to it without `ENVCHANGE` 18 breaks the connection.
A23. [test, neg, high] With the server's `user options` turning `IMPLICIT_TRANSACTIONS` on (a non-parallel test that restores it in `finally`), opening a connection fails with `DatabaseConnectionException` naming `user options`, and so does it with `user options` turning `NOCOUNT` on; with `XACT_ABORT` on through `user options`, A17 and A18 still hold. (Decision 8: refuse.)
A24. [test, high] A `WAITFOR DELAY '00:00:10'` with a 1-second command timeout throws `DatabaseTimeoutException` within 5 seconds and with a cancelled token `OperationCanceledException`; in both cases the connection runs `SELECT 1` next; inside an explicit transaction the transaction is then marked interrupted, and `CommitAsync` throws `DatabaseException` saying so.
A25. [test, high] A batch whose first call waits 4 seconds and whose second and third insert rows, with a 2-second timeout, throws `DatabaseTimeoutException` and neither row exists; over the scripted server an attention with no acknowledgement within `Cancellation Timeout` breaks the connection with `OutcomeUnknown` true; a cancel during a multi-packet write ends the message with the `IGNORE` bit before the `ATTENTION` (write hook).
A26. [test, high] Each idle-rule case of architecture §3.9 (a cancellation and a timeout in the middle of a result, a disposal with an unread reader, a disposal inside a transaction, a reader disposed early followed by a command on the same connection inside a transaction) and a caller's raw `BEGIN TRANSACTION` left open at return, with an unread result both under and over `MaxDrainBytes`, ends with the connection idle and reusable, or closed, as that section and §3.5 say.
A27. [test, high] Sixteen tasks renting, using and returning connections from a pool of maximum size 4 for 2,000 operations end with every operation correct, no more than 4 connections open at once, the pool idle, and the four `db.client.connection.*` counters reporting zero used, zero pending and at most 4 idle.
A28. [test, high] A rent that waits longer than the timeout throws `DatabaseTimeoutException` naming host, database, maximum size, connections in use and waiters; idle connections past the idle lifetime close down to the minimum size; a connection older than `Connection Lifetime` is closed at return, and one that ages past it while idle is closed at rent and not handed out.
A29. [test, neg, high] Each fuzz target runs its committed seeds with no exception other than a `DatabaseException` subclass (and, for the values target only, `InvalidCastException`), no hang beyond the oracle's bound, and no `DatabaseBuffers` request above the target's cap.
A30. [test, neg, high] A packet length (`Packet Size`), a row's summed fields (`MaxRowBytes`), a field or `PLP` total (`MaxFieldBytes`), a column count (`MaxColumns`) or an `SSPI` token (the fixed 64 KiB) one above its cap fails with `DatabaseProtocolException` naming that limit, its value and the declared size before a buffer of that size is requested; a packet header with a length below 8 and an unknown token type each fail the same way.
A31. [test, high] Over a scripted in-memory stream holding 1,000 rows of three `int` columns, reading them allocates nothing per row after the first beyond the values returned, and a warm parameterized execute allocates nothing for its declaration string.
A32. [test, neg, high] The guard tests of architecture §3.10 pass over `Darkraise.dll` with the driver in it, the SQL Server driver references nothing in `Darkraise.Data.Drivers.Postgres` or `.MySql`, and the core build adds no warning.
A33. [test, high] The NativeAOT data test app passes its sqlserver behaviour tests on linux-x64 in CI against 2022 and 2025 with the same total and skipped counts as `BehaviourSuiteTests`, and on the Windows dispatch against SQL Server Express.
A34. [test, neg, high] The app published with `DataDrivers=sqlserver` holds no type of `Darkraise.Data.Drivers.Postgres` or `.MySql` in its map file, each of the other two single-driver builds none of `Darkraise.Data.Drivers.SqlServer`, the default build's map holds all three sources, and the default binary is larger than each single-driver one.
A35. [test, high] An unknown keyword, an unsupported SqlClient keyword (`Failover Partner`, `AttachDBFilename`), `MultipleActiveResultSets=true`, `Authentication=ActiveDirectoryIntegrated`, an instance name without a port and an `np:` server each throw `ArgumentException` naming the keyword or form; a string with a password and an unknown keyword produces a message without the password; a quoted password holding `;` and `'` parses whole; `DataSource` parses as `Data Source`; SqlClient's aliases (`Server`, `Database`, `UID`, `PWD`, `Trusted_Connection`) parse to the same options as the canonical keywords.
A36. [test, high] `src/Darkraise/Data/README.md` has a SQL Server driver section whose sample equals the test body between `// README:sqlserver-driver` and `// README:end` (gate 8), and every public type in `Darkraise.Data.Drivers.SqlServer` is XML-documented (CS1591 an error in the folder).
A37. [test, high] The three SQL Server driver benchmark rows run their Darkraise side in a `bench=true` dispatch and report ratio and allocations; a ratio above 1.2x is recorded, not failed.
A38. [test, neg, high] A socket broken after a request's bytes were written yields `DatabaseConnectionException` with `OutcomeUnknown` true and `IsTransient` false; one broken before the write completed yields `IsTransient` true.
A39. [test, high] A statement with 2,099 caller parameters throws `ArgumentException` naming the limit before any I/O, and one with 2,098 executes.
A40. [test, high] A parameterized `CREATE TABLE #t` is gone in the next command (inner scope), and a parameterized `BEGIN TRANSACTION` fails with error 266 surfaced as a `DatabaseServerException`, as §3.4 documents.
A41. [test, high] Run twice in succession against the same servers (the xUnit host, then the NativeAOT app, as CI does), the sqlserver behaviour tests pass both times.
A42. [test, high] A batch of `SAVE TRANSACTION s`, an `UPDATE` without `OUTPUT` matching two rows and a `SELECT` yields exactly three results through `NextResultAsync`: the first two with `FieldCount` 0, the `SAVE TRANSACTION` result's `RecordsAffected` whatever the first server task records (-1 expected) and the `UPDATE`'s 2, the third with its rows; a single command `SET NOCOUNT OFF; UPDATE …` yields one result; `DECLARE @t …; INSERT … OUTPUT … INTO @t; SELECT … FROM @t` as one entry yields one result holding the row with `RecordsAffected` 1, sent alone and in a batch; `SELECT 1; SELECT 2` yields two results.
A43. [test, neg, high] Over the scripted server, a timeout whose response shows a caller statement finished (a `DONE` with `DONE_COUNT` and no `DONE_ERROR`) before the `DONE_ATTN`, outside a transaction, throws `DatabaseTimeoutException` with `OutcomeUnknown` true; the same inside the wrap throws it with `OutcomeUnknown` false and the wrap rolls back; outside a transaction, a lone two-statement command whose first statement finished with a count and whose second failed with 1205 throws with `OutcomeUnknown` true and `IsTransient` false.

A44. [test, neg, high] Over the scripted server: an end request (commit and rollback) interrupted by a timeout before its last statement is followed by one rollback request and ends with the connection's `@@OPTIONS` clean, or the connection broken when the descriptor stays not 0; a begin request ended by an error or `DONE_ATTN` before its last statement is followed by one rollback request the same way; a `CommitAsync` whose response carries the commit `ENVCHANGE` while a timeout races it returns normally.
A45. [test, neg, high] A row holding an `int` beside an `xml`, a `sql_variant`, a `geography` and a `text` column reads the `int`, every getter on the others throws `InvalidCastException` naming the column and the server type, and the connection runs `SELECT 1` next.
A46. [test, neg, high] Against a scripted server that never reads, a request larger than the socket buffers fails with `DatabaseTimeoutException` at the command timeout and the connection is closed.
A47. [test, high] A wrapped two-statement batch read through `ExecuteReaderAsync` and disposed after the first row commits both statements when neither failed, and rolls both back, throwing nothing from `DisposeAsync`, when the second failed.
A48. [test, high] An idle pooled connection whose session took a session-owned `sp_getapplock` holds it until the connection's next use, after which it is free (the documented difference of §3.5).

A49. [test, neg, high] Outside a transaction, `ExecuteScriptAsync` of a three-statement script whose second statement fails (a duplicate key) commits no row, costs three requests (write hook) and throws the 2627; a script holding `CREATE DATABASE` fails with a `DatabaseServerException` of `ErrorNumber` 226; inside an explicit transaction a script is one request.

## Riskiest assumption

**That the wrap of §3.4 makes a batch all-or-nothing on SQL Server: after a mid-request rollback the later calls run
inside a new implicit transaction that the driver's rollback discards, the driver sees the rollback and the new
transaction in the `ENVCHANGE` stream, and the server accepts the next request with the descriptor the driver
sends.** If any part is wrong, the ORM's saves can commit half a batch after a deadlock while reporting nothing written.
Evidence: the advisor's reading of Microsoft's `SET IMPLICIT_TRANSACTIONS` documentation (the `@@TRANCOUNT` of 2 that
fixed the begin order) and of MS-TDS (the `0xFF` separator); no server has been probed. unverified — the plan's first task verifies it (its first
server task, on 2022 and 2025, before the transaction code is built on it, probing: `SET
IMPLICIT_TRANSACTIONS ON; BEGIN TRANSACTION; SELECT @@TRANCOUNT` (2) against the §3.4 order (1); a forced rollback (an
error under `XACT_ABORT ON`, and a real deadlock) inside a three-call batch, recording the `ENVCHANGE` sequence (rollback
10, then begin 8 for the implicit transaction) and the rows left after the driver's rollback; the next request with the
old descriptor and with 0; a parameterized `INSERT` through `sp_executesql` opening an implicit transaction (no 266);
the caller-parameter limit; `sp_prepare` across a `RESETCONNECTION` (for the candidate row); the token stream of
`SAVE TRANSACTION`, of an `UPDATE` and of an `INSERT … OUTPUT` inside `sp_executesql` (which token carries the count);
whether the calls behind a batch-aborting error (245, 1205) run; the position of `ENVCHANGE` 18 in a reset response;
the pre-login answer and `LOGINACK` bytes of a `Strict` login; the `user options` cases of §3.5 (after login, after a
reset, and changed under a pooled session); the server's answer to a message ended with `EOM|IGNORE` and to an
`ATTENTION` behind it; which TLS version each image negotiates under 7.4 framing; and the isolation restore from
`Snapshot` inside a transaction before its `COMMIT` (§3.4's end-request order). A probe that contradicts §3.4 stops
the plan for a ruling; the `user options` results go to the owner with A23.)

The second risk is speed: the first reader task measures `bykey` and `list` against `sqlserver-2022` (§3.8), and a
ratio above 2x stops the plan for a ruling.

The third risk is the images, checked first, with `servers.py up` on the dev host before any server test: each pinned
`mssql` image starts with the copied certificate and key readable by the `mssql` user and the `mssql.conf` settings,
accepts a `Strict` handshake (2025 only: the 2022 Linux image refuses TDS 8.0, a server limit ruled on 2026-12-12) and a
`Mandatory` login validated against the test CA, and 2025 stays healthy under the
2,560 MiB cap. A failure stops the plan for a ruling.

## Critic findings

Critic round (`dforge:judge-opus`, report `.dforge/critic-2026-12-12-data-sqlserver-driver-design-report.md`):

- [Blocker] "A statement that returns no rows yields no result" broke the contract's one result per statement, which
  `SaveExecutor` relies on — fixed: §3.4 Reading, A42.
- [High] A cancel after an autocommitted statement finished reported `OutcomeUnknown` false — fixed: §3.4 outcomes,
  A43.
- [High] A9's Linux integrated-login test had no first token without a credential — fixed: the internal authenticator
  seam of §3.2; A9 restated against it.
- [Medium] Lost and interrupted states not mapped to the internal `DatabaseTransaction.IsLost` — fixed in §3.4.
- [Medium] `NOCOUNT` and an absent `DONE_COUNT` — fixed: the session check refuses `NOCOUNT` in `user options`, and
  `RecordsAffected` is -1 without a count (§3.4, §3.5).
- [Medium] A23 carries an open question — kept on purpose: it is asked at the spec review.
- [Medium] The idle rule covered only driver transactions — fixed: a caller's raw transaction is rolled back at return
  (§3.5).
- [Medium] `Optional`'s login-only encryption has no user — kept: ported SqlClient strings carry `Encrypt=false`, and a
  server configured without forced encryption answers `ENCRYPT_OFF` to them; refusing would break those ports.
- [Medium] `AddNull()` declared `nvarchar(4000)` fails against binary columns — kept: `sp_executesql` needs a declared
  type and no single type converts implicitly to more column types (SqlClient infers the same); the ORM's null raw-SQL
  hole does call it (`ValueSlots.Write`), so the documentation names error 257 (§3.1) and epic 23 gets a porting-guide
  row (§3.11). (Review ruling S10 corrected the earlier reason, "the ORM always calls `AddNull(kind)`".)
- [Medium] Container and dispatch facts for A2, A3 and A8 — fixed in §3.10 (the shared `127.0.0.1` certificate, the
  `servers.py` changes, the Express offline media) and the third risk (the image check).
- [Medium] `decimal(29, s)` gives one plan per scale — kept: SqlClient does the same, and epic 23's cast (§3.11) fixes
  the declared type where a column is known.
- [Nit] Failed wrap commit under a reader — fixed (§3.4, S20); message fields — fixed (§3.3, S32); `LOGINACK` under
  `Strict` — fixed (§3.2, S3); internal members — fixed (§3.1, S23).

## Review rulings

Fable round 1 (`dforge:judge-fable`, report `.dforge/spec-review-2026-12-12-data-sqlserver-driver-design-1-report.md`):
37 rulings applied; its two undecided items were answered at the spec review: U1 as decision 9 (A49), U2 as decision
10. No Blocker or High is left open, so no second round runs.

- S1 [High] One result rule for a call (each `COLMETADATA` starts a result, counts summed per span, -1 counted as 0 by `ExecuteAsync`) — §3.4 Reading, A42.
- S2 [High] Under `Mandatory`, any pre-login answer but `ENCRYPT_ON`/`ENCRYPT_REQ` fails before `LOGIN7`; an unknown encryption byte is malformed — §3.2, A4.
- S3 [High] Under `Strict` the pre-login `ENCRYPTION` answer is ignored and `LOGINACK` names 8.0; the bytes are probed — §3.2, A4, Riskiest assumption.
- S4 [High] End requests put `COMMIT`/`ROLLBACK` last; an incomplete begin or end is followed by a rollback request or a break; a raced commit — §3.4 Transactions, A44.
- S5 [High] Framing for every TDS 7.4 type; unsupported values skipped, getters throw; fuzzed — §2, §3.6, §3.7, A45.
- S6 [High] Committed by the caller carries `OutcomeUnknown` true, `IsTransient` false — §3.3, §3.4 Lost, A19.
- S7 [High] Origins bullet and the registers and documents list — §3.10.
- S8 [Medium] The wrap only at descriptor 0; `BeginTransactionAsync` refuses with a raw transaction open; the wrap's lost-state outcomes — §3.4, A19.
- S9 [Medium] A multi-statement command's error after a counted statement, outside a transaction, carries `OutcomeUnknown` true — §3.3, §3.4 Commands, A43.
- S10 [Medium] The `AddNull()` reason corrected; error 257 documented; the null raw-SQL hole handed to epic 23 — §3.1, §3.6, §3.11, A13, A14, Critic findings.
- S11 [Medium] The shared `127.0.0.1` certificate reused; A2's cases by address and by `localhost` — §3.10, A2.
- S12 [Medium] The image check as the third risk; the `servers.py` changes; Express from the offline media, no `ca`, CA statements skipped — §3.10, Riskiest assumption.
- S13 [Medium] A23's `NOCOUNT` case; the `user options` probes; the no-repeat claim made conditional — §3.5, A23, Riskiest assumption.
- S14 [Medium] 3960 maps to `40001`, transient, rolled back by the server — §3.3, §3.4, A11.
- S15 [Medium] The declaration encoded into the request with no string and no cache — §3.4, decision 5.
- S16 [Medium] The limits table for TDS; `MaxMessageBytes` does not apply — §3.1, §3.7, A30.
- S17 [Medium] Writes bounded by the deadline and token; an abandoned write breaks — §3.4, A46.
- S18 [Medium] The `IGNORE` answer probed, with the break-the-connection fallback — §3.4, Riskiest assumption.
- S19 [Medium] Code page from the sort id, else the LCID; `GetEncoding` direct, never `RegisterProvider`; invalid bytes throw — §3.6, A14, A15.
- S20 [Medium] Where a failed wrap commit under a reader surfaces; locks held until read — §3.4, A47.
- S21 [Medium] The benchmark connects with `Encrypt=Optional;TrustServerCertificate=true` — §3.8.
- S22 [Medium] Keyword matching, value grammar, `Packet Size` to 32,768, timeouts of 0 — §3.2, A35.
- S23 [Medium] The missing contract amendments and internal members — §3.1.
- S24 [Medium] Epic 23's hand-over list extended and written into register row 23 — §3.11, §3.10.
- S25 [Medium] `ENVCHANGE` 17 ends the transaction (`OutcomeUnknown` true); 11, 12, 15, 16 break; others skipped — §3.4.
- S26 [Medium] The probe list collected — Riskiest assumption.
- S27 [Nit] Reset acknowledgement before the request's own answer; its failure — §3.5.
- S28 [Nit] `Connection Lifetime` through the pool driver's `IsBroken`, at return and at rent — §3.5, A28.
- S29 [Nit] Session collation sentence replaced; later `ENVCHANGE`s update it — §3.2.
- S30 [Nit] A6, A13, A26 and A10 restated — Acceptance.
- S31 [Nit] `decimal` reads past scale 28: trailing zeros dropped, otherwise throw — §3.6.
- S32 [Nit] Redacted message carries line and procedure; 547 and 515 allowlisted; `Severity` by class — §3.1, §3.3.
- S33 [Nit] TLS 1.2 only under 7.4 framing unless probed clean; 1.3 tested under `Strict` — §3.2.
- S34 [Nit] An idle pooled connection keeps session locks and `#temp` tables until its next use — §3.5, A48.
- S35 [Nit] The default SPN's host and IPv6 server forms — §3.2.
- S36 [Nit] The critic's nits given their handling — Critic findings.
- S37 [Nit] Server tasks start only the services they need — Execution strategy.
