# PostgreSQL driver — requirements

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 10, R13 to R16; architecture spec (docs/dforge/specs/2026-11-29-data-architecture-design.md) §3.9, §3.11 and §3.15; data AOT test app spec decision 6
**Covers:** docs/dforge/specs/2026-11-30-data-postgres-driver-design.md, docs/dforge/specs/2026-12-01-data-postgres-sweep-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R13 Connects to PostgreSQL 14 to 18 over TCP: startup, TLS (off, required, verified), SCRAM-SHA-256, MD5 and cleartext-over-TLS authentication, options from a connection string or an options object, and server errors as typed exceptions carrying SQLSTATE. | docs/dforge/plans/2026-11-30-data-postgres-driver.md | A1, A2, A3, A4, A5, A7, A25 | done | - |
| 2 | R14 Executes through the extended query protocol with binary parameters and results: a prepared-statement cache per connection, several statements in one round trip, transactions with isolation levels, command timeout and cancellation. Reading a row allocates nothing beyond the values returned (shown by R8's allocation column). | docs/dforge/plans/2026-11-30-data-postgres-driver.md | A11, A12, A13, A14, A21 | done | - |
| 3 | R15 Round-trips, including NULL: bool, short, int, long, float, double, decimal, string, byte[], Guid, DateOnly, TimeOnly, DateTime, DateTimeOffset, TimeSpan, JSON as text, enums as integer or text, and arrays of those scalars as parameters. | docs/dforge/plans/2026-11-30-data-postgres-driver.md | A8, A9, A10, A31 | done | - |
| 4 | R16 A connection pool behind a data-source object: minimum and maximum size, idle lifetime, state reset on return, eviction of broken connections, correct under concurrent rent and return (stress test). | docs/dforge/plans/2026-11-30-data-postgres-driver.md | A16, A17, A18, A32 | done | - |
| 5 | Architecture §3.9: the idle-connection rule and its five stress cases (cancellation and timeout mid-result, disposal with an unread reader, disposal inside a transaction, early-disposed reader then a command in the same transaction) | docs/dforge/plans/2026-11-30-data-postgres-driver.md | A15 | done | - |
| 6 | Architecture §3.9: what the driver and pool log, without credentials, and the pool-wait timeout message (host, database, maximum size, connections in use, callers waiting) | docs/dforge/plans/2026-11-30-data-postgres-driver.md | A6, A17 | done | - |
| 7 | Architecture §3.11: the fuzz hook that counts a driver's buffer requests against DatabaseLimits | docs/dforge/plans/2026-11-30-data-postgres-driver.md | A19, A20 | done | - |
| 8 | Architecture §3.9 and §3.15: pool counters (System.Diagnostics.Metrics) | docs/dforge/plans/2026-11-30-data-postgres-driver.md | A28 | done | - |
| 9 | Architecture §3.15: how a parameter is typed on the wire when its column's store type is not the kind's default (ParameterWriter has no store-type argument) | docs/dforge/plans/2026-11-30-data-postgres-driver.md | A10 | done | - |
| 10 | Architecture §3.15 and data gates: the driver's default TLS mode, with certificate validation on whenever TLS is used | docs/dforge/plans/2026-11-30-data-postgres-driver.md | A2, A3 | done | - |
| 11 | Data AOT test app decision 6: R1's one-provider proof — the per-provider build switch and the size and symbol-map check of the NativeAOT test app | docs/dforge/plans/2026-11-30-data-postgres-driver.md | A24 | done | - |
| 12 | AOT app register row 8: a behaviour test passes when the suite has already run once against the same server in the same job (the NativeAOT run always follows the xUnit run) | docs/dforge/plans/2026-11-30-data-postgres-driver.md | A33 | done | - |
| 13 | AOT app register row 10: a way to run one behaviour test, as a filter the row source applies so that the xUnit host and the NativeAOT app share it | docs/dforge/plans/2026-11-30-data-postgres-driver.md | A34 | done | - |
| 14 | Gates register row 6: machine checks of R4 and R5 for the first driver: every driver namespace has a registered fuzz target, TLS validation is on by default, no log call carries a credential or parameter value without the opt-in | docs/dforge/plans/2026-11-30-data-postgres-driver.md | A35, A2, A6 | done | - |
| 15 | A20: ci.yml dispatch windows=true macos=true at e249b35b9 (run 46413782140) — the windows and portable / macos jobs were never started: GitHub refused hosted runners (account payments failed or spending limit); Windows SChannel with the PKCS#12-reloaded ECDsa certificate (TlsTests, Task 9 ruling) and the macOS core suite are unverified | - | - | deferred | owner: fix GitHub billing, then tools/ci-dispatch.sh windows=true macos=true on feat/data-postgres-driver |
| 16 | Fail-open pooled reset (spec §3.4): when the pipelined reset errors, the renter's next command still runs under the previous renter's role and settings, reported as OutcomeUnknown; a fail-closed reset (own round trip) is the alternative | - | - | deferred | Fable ruling final-reset-fail-open 2026-11-30, option (a); owner to accept or reopen |
| 17 | Task 2 minor: MessageWriter's class comment says a refused message leaves the buffer as it was, which is false for Bind (src/Darkraise/Data/Drivers/Postgres/Protocol/MessageWriter.cs) | - | - | open | - |
| 18 | Task 2 minor: MessageWriter growth is not clamped to what the current message needs, unlike the reader's grow/shrink rule | - | - | open | - |
| 19 | Task 3 minor: PostgresSourceOptions.ToString does not quote a value starting with `=`, so its output does not parse again | - | - | open | - |
| 20 | Task 3 minor: ConnectionStringTests.A_uri_password_holding_a_delimiter_is_not_echoed accepts either outcome for every row | - | - | open | - |
| 21 | Task 3 minor: PostgresSourceOptions.ToString truncates timeouts to whole seconds | - | - | open | - |
| 22 | Task 4 minor: ScramSha256's "it is empty" branch for the server-final message cannot be reached | - | - | open | - |
| 23 | Task 4 minor: the SCRAM normalisation test fails instead of skipping on a runtime that cannot normalise (AuthenticationTests) | - | - | open | - |
| 24 | Task 4 minor: MessageWriter.TextBytes attaches the EncoderFallbackException, whose message names one character of the refused SQL text or startup value (never a parameter value or the password) | - | - | open | - |
| 25 | Task 9 minor: a PostgresConnection comment promises behaviour that does not exist | - | - | open | - |
| 26 | Task 9 minor: TlsNegotiation's unreadable and empty Root Certificate branches are untested | - | - | open | - |
| 27 | Task 9 minor: the Connecting behaviour test's URI form still connects with sslmode=disable | - | - | open | - |
| 28 | Task 10 minor: 19 PsdCodecTests fail when the class runs alone (they depend on another test's codec registry setup); they pass in the full suite | - | - | open | - |
| 29 | Task 10 minor: Behaviour/Postgres/Tls.cs keeps ::text casts on pg_stat_ssl.ssl, current_user and the md5 check that bool and name reads make unnecessary | - | - | open | - |
| 30 | Task 12 minor: ErrorCodes' condition table lacks codes current PostgreSQL emits, so they render as "unknown condition" | - | - | open | - |
| 31 | Task 12 minor: a NoticeResponse is parsed only when debug logging is on, so a malformed notice fails the connection only under debug logging (DriverLog) | - | - | open | - |
| 32 | Task 13 minor: a pipeline of at most 64 KiB gets no read-ahead (WritePump) | - | - | open | - |
| 33 | Task 13 discovered: darkraise-bench reports aot=true under the JIT (PublishAot turns IsDynamicCodeSupported off); pre-existing | - | - | open | - |
| 34 | Task 16 minor: CancellationTests.No_cancel_after_the_command_ended asserts a weaker property than its brief | - | - | open | - |
| 35 | Task 16 minor: the caller's token is not checked on reads served from the buffer (PostgresConnection) | - | - | open | - |
| 36 | Task 16 minor: a 57014 answering the pipelined BEGIN skips AnsweredAsync, so it surfaces as DatabaseServerException instead of a cancel or timeout and closes the connection | - | - | open | - |
| 37 | Task 17 minor: an eviction after a reset failure logs "could not be brought to idle" and discards the exception that caused it (ConnectionPool) | - | - | open | - |
| 38 | Task 17 minor: ConnectionPool.DisposeAsync does not await evictions, resets or prune closes still in progress | - | - | open | - |
| 39 | Task 17 minor: ConnectionPool.Read(Func<int>) allocates a closure on every call | - | - | open | - |
| 40 | Task 18 minor: the bench postgres containers' 128 MiB tmpfs can fill during the insert row (DELETE plus warm-up; did not recur in run 46415814871) — TRUNCATE in both setups or a larger tmpfs | - | - | open | - |
| 41 | Task 18 minor: PostgresRowReader allocates a CancellationTokenSource on every dispose, fully read results included | - | - | open | - |
| 42 | Task 18 minor: the reader drain's time bound (CancelAfter(Cancellation Timeout)) has no test of its own | - | - | open | - |
| 43 | Task 18 minor: Behaviour/Postgres/Pooling.cs never awaits its watch task when a worker fails | - | - | open | - |
| 44 | Task 23 minor: tools/warnings.sh calls cygpath, which Linux lacks; with an empty root every warning from a referenced project that names a path is dropped | - | - | open | - |
| 45 | final review residual: Connection Idle Lifetime is refused above 49.7 days by TimerBound though the pool only compares it with elapsed time and never hands it to a timer | - | - | open | - |
| 46 | final review residual: ReturnToIdleAsync disposing a fully read but undisposed reader swallows the rethrown commit-time server error and breaks a connection that is idle (safe, loses the error) | - | - | open | - |
| 47 | final review residual: a DisposeAsync rethrow inside await using replaces an exception already in flight from the body; RowReader's contract note does not say so | - | - | open | - |
| 48 | final review residual (lens silent-failures): a DARKRAISE_DATA_TESTS filter that matches no test yields zero rows and no failure (BehaviourRows) | - | - | open | - |
| 49 | final review residual (lens silent-failures): ScriptedServer.DisposeAsync swallows every script failure | - | - | open | - |
| 50 | final review residual (lens silent-failures): a SCRAM normalisation failure falls back to the raw password with no log or diagnostic | - | - | open | - |
| 51 | final review residual (lens test-quality): Timeout_sends_cancel_to_the_same_endpoint cannot tell a reused address from a fresh DNS answer | - | - | open | - |
| 52 | final review residual (lens test-quality): MessageReader's buffer shrink back to 8 KiB (Reset) has no test | - | - | open | - |
| 53 | final review residual (lens test-quality): Every_resolved_address_is_tried_in_order does not check the order | - | - | open | - |
| 54 | final review residual (lens test-quality): the NULL-getter test asserts the throw but not that the message names the column and server type | - | - | open | - |
| 55 | final review residual (lens test-quality): BehaviourIsolationTests' "no permanent objects" scan knows only tables, roles, ALTER SYSTEM and CREATE DATABASE | - | - | open | - |
| 56 | final review residual (lens test-quality): PostgresDriverRowsTests repeats three exact-list assertions in its "listed" half | - | - | open | - |
| 57 | final review residual (lens test-quality): a few driver tests are pinned to internal names and members (PreparedStatementTests and others) | - | - | open | - |
| 58 | final review residual (lens test-quality): the NFKC assertion is skipped when the host cannot normalise (AuthenticationTests) | - | - | open | - |
| 59 | final review residual (lens code-quality): a stale timer callback in Cancellation.OnTimer can cancel the next wait before its deadline | - | - | open | - |
| 60 | final review residual (lens code-quality): CLAUDE.md's CI paragraph still names the old database server set | - | - | open | - |
| 61 | final review residual (lens code-quality): DatabaseLimits values have no range check anywhere | - | - | open | - |
| 62 | final review residual (lens code-quality): Authenticator's header says every failure is a DatabaseConnectionException, but it also throws DatabaseProtocolException | - | - | open | - |
| 63 | final review residual (lens code-quality): a second servers.py up with a different --out issues a CA the already-running server does not use | - | - | open | - |
| 64 | final review residual (lens security): the server chooses the password method, and the driver sends the credential to any server that asks when TLS is off or unvalidated | - | - | open | - |
| 65 | final review residual (lens security): the server's SQLSTATE and severity text go unvalidated into exception messages and warning log lines (ErrorFields) | - | - | open | - |
| 66 | final review residual (lens security): with Log Parameters, text values and SQL are logged unescaped and unbounded, so a value with CR/LF can forge log lines | - | - | open | - |
| 67 | final review residual (lens security): server-controlled sizes before authentication and in the retained ParameterStatus table are capped only by the 65 MiB message limit | - | - | open | - |
| 68 | Task 12 parked (preflight-20): Task 12 says DriverLog is used by Tasks 16-18, but the pool in Drivers/Pooling may not reference the Postgres namespace | - | - | deferred | ruling: loose plan wording; nothing downstream builds on it; final review: no action |
| 69 | Task 17 parked (preflight-24): Task 17's Depends on omits Task 2 (DatabaseLimits) | - | - | deferred | ruling: harmless under sequential execution; final review: no action |
| 70 | Task 19 parked (preflight-46): fuzz ids are data-postgres-* where spec §3.6/A35 say fuzz.data.postgres.* | - | - | deferred | ruling: forced by the ^[a-z0-9-]+$ id pattern, recorded in the plan's Assumptions, A35's guard keeps the intent; final review: no action |
| 71 | Task 3 parked (cv-1): PostgresSslMode.Require validates chain and host name like VerifyFull, unlike libpq and Npgsql | - | - | deferred | ruling: intended by spec decision 4; documented in the README's TLS paragraph |
| 72 | Task 3 parked (cv-3): `;;` is skipped as an empty pair, not an escape | - | - | deferred | ruling: DbConnectionStringBuilder's grammar has no `;;` escape; the wording was corrected by A19 |
| 73 | finish: ReaderTests.Reading_rows_allocates_nothing_per_row and acceptance a21 fail in a Debug build (unoptimized async state machines are classes: 312 bytes per 4 KiB buffer refill), so tools/test.sh --project core, which runs core in Debug, reports both red; they pass only in Release | - | - | open | - |
| 74 | A failed pipelined BEGIN lets the transaction's first command run and commit in autocommit, while the caller is told it failed (found triaging #36) | - | - | open | - |
| 75 | SASLprep: ScramSha256 applies NFKC only; table B.1 and C.1.2 mapping, prohibited output and the bidirectional rule are missing, so a password holding e.g. U+00AD fails to authenticate | - | - | deferred | D8 security review (programme register row 28); data-postgres-sweep spec Decisions 4 and 12 |
| 76 | Require Auth (Npgsql keyword, libpq require_auth): a client-side list of allowed password methods | - | - | deferred | D8 security review (programme register row 28); data-postgres-sweep spec Decisions 4 and 12 |
| 77 | Channel Binding: SCRAM-SHA-256-PLUS over tls-server-end-point | - | - | deferred | D8 security review (programme register row 28); data-postgres-sweep spec Decisions 4 and 12 |
| 78 | A minimum SCRAM iteration count (a fake server can declare i=1) | - | - | deferred | D8 security review (programme register row 28); data-postgres-sweep spec Decisions 4 and 12 |
| 79 | Check the strict SQLSTATE rule (five characters of 0-9A-Z) against pgbouncer and Pgpool-II error responses | - | - | deferred | D8 security review (programme register row 28); data-postgres-sweep spec #65 |
