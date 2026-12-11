# MySQL dialect and provider — design

**Written 2026-12-10** for data epic 21 (programme spec `docs/dforge/specs/2026-11-28-data-module-design.md`, R34) on
`feat/data-mysql-provider`, cut from `master` at `03df0f177` in `../darkraise-framework-ef`.
Register: `docs/dforge/registers/2026-12-10-data-mysql-provider.md`.

**Execution strategy:** sequential — inline execution: one plan, executed inline on `feat/data-mysql-provider` in
`../darkraise-framework-ef`; each task verified by a filtered `tools/test.sh --project core` run (and, for server
rows, the database containers of `tools/data/servers.py`) on the dev host under the memory cap; the branch is pushed
for CI at the end of the epic, and the Windows dispatch (`windows=true`) runs once before the merge gates.

**Depth:** full — risk,new-subsystem

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-10).

1. **Process.** The full dforge flow, as for every data epic (owner rule 2026-11-29); fast mode was not offered.
2. **Suite scope.** Asked how the ORM's server rows (written with PostgreSQL DDL, a schema per test and PostgreSQL
   types) run on MySQL. Answer: **"Provider-neutral rows (Recommended)"** — the ORM rows move to a provider-neutral
   folder over a per-provider server scope, each neutral row registered for `postgres` and `mysql`; PostgreSQL-only
   rows (driver, `xmin`, `citext`, `jsonb`, chain probes) stay PostgreSQL's with a recorded reason; MySQL-only rows
   are added (§3.12).
3. **Collation.** Asked which collation the columns `EnsureCreatedAsync` creates get, given that MySQL's default
   `utf8mb4_0900_ai_ci` compares case- and accent-insensitively. Answer: **"Server default (Recommended)"** — no
   collation is written unless the model asks; `UseCollation` on `PropertyBuilder<TProperty>` and `ModelBuilder` is
   added for both providers; the neutral rows that compare with LINQ to Objects pin the binary collation (§3.3,
   §3.12).
4. **Row version.** Asked what `IsRowVersion()` is on MySQL, which has no `xmin`. Answer: **"Counter the ORM bumps
   (Recommended)"** — a `uint` maps to `int unsigned NOT NULL DEFAULT 0`; every ORM update and `ExecuteUpdateAsync`
   writes the next value; writes outside the ORM do not bump it (§3.6).
5. **Contains.** Asked how `ids.Contains(x.Id)` is written without array parameters. Answer: **"Padded IN list
   (Recommended)"** — `IN (?, …)` padded to a bucket size by repeating the last value (§3.5).
6. **DateTime.** Asked what the default `datetime(6)` mapping requires. Answer: **"UTC, as PostgreSQL
   (Recommended)"** — `Kind` `Utc` is required before any I/O and values read back as `Utc` (§3.3).
7. **Extra scope.** Asked which optional items the epic takes. Answer: **"Sample app on MySQL"** and **"MySQL on
   Windows dispatch"** — the sample gains `--provider mysql` and runs against both MySQL servers in the Linux job; the
   Windows dispatch starts throwaway MySQL servers and runs the data suite, the NativeAOT app and the sample against
   them (§3.13), closing the MySQL half of data-ci-services register row 4 and data-aot-test-app register row 5.
8. **Generator structure** (approach). Asked how MySQL's forms enter the shared SQL generator. Answer: **"More
   dialect hooks (Recommended)"** — each PostgreSQL form in `SqlDialect`'s writer becomes a dialect member, the
   PostgreSQL dialect keeping today's output byte for byte; one writer, two dialects (§3.4).

Rulings taken without a question, because the repository or the answers above settle them:

9. **A schema is a MySQL database qualifier.** `ToTable(name, schema)` writes `` `schema`.`name` ``;
   `EnsureCreatedAsync` runs `CREATE SCHEMA IF NOT EXISTS` (MySQL's synonym of `CREATE DATABASE`) and
   `EnsureDeletedAsync` never drops one, as on PostgreSQL. `DatabaseJobStorageOptions.Schema` follows the same rule.
10. **No chained saves on MySQL.** It has no `RETURNING` and no data-modifying CTE; a save takes a round trip per
    dependency level, each level one batch (§3.6). `MySqlContextOptionsBuilder` has no `UseChainedSaves`.
11. **The neutral MySQL scope's database is created with `DEFAULT COLLATE utf8mb4_0900_bin`**, so the neutral rows'
    tables, whether created by hand-written DDL or by `EnsureCreatedAsync` without a collation, compare like C# — the
    "pin the binary collation" of decision 3, with no per-row option. Dedicated rows cover `UseCollation` and the
    server default (A8, A9).
12. **The MySQL driver's `Boolean` getter reads any integer type** (0 false, any other value true): MySQL types a
    comparison and `<=>` as `INT` (probe 10 below), so a projected predicate could not otherwise be
    read. This amends the driver spec's §3.6 table (§3.10).
13. **Origins.** Pomelo.EntityFrameworkCore.MySql (MIT) is a behavioural reference only (store-type defaults, the
    `varchar(255)` key rule); nothing is adapted, so no file carries an origin header and `THIRD-PARTY-NOTICES.md`
    does not change (gate 9).
14. **The job store's error-code checks change** (critic High 2). Programme register row 21's note, written by the
    job-storage epic, says the store "is not changed"; but the store matches PostgreSQL's SQLSTATEs for a missing
    table, a missing column and a unique violation, so on MySQL its refusal of foreign tables and its recurring-job
    race handling would not work. The change is confined to those checks and the README (§3.11); its statements and
    tables stay as they are.
15. **The provider refuses a non-strict `sql_mode`** (critic High 1) rather than setting it: the driver changes no
    session setting (driver spec §3.2), and a refusal naming the setting is visible where a pinned mode would hide a
    server misconfiguration from other clients of the same database.

16. **Windows MySQL versions** (A35, asked at the spec review). Answer: **"MySQL 8.4 only (Recommended)"** — the
    Windows dispatch starts one MySQL 8.4 server from one pinned zip; 9.7 stays covered by the Linux job, since the
    Windows-specific risks do not depend on the version.

Early CI: none

Finish and worktree follow the owner's standing rules and were not asked: a green data branch is merged into local
`master` in the primary checkout with no push (owner, 2026-11-29), and data work runs only in
`../darkraise-framework-ef`, on a branch in place (`CLAUDE.md`, owner rule 2026-11-29).

Finish: merge

Worktree: in-place

## 1. Goal

`Darkraise.Data.Providers.MySql` and `UseMySql`: the data module's second provider, over the MySQL driver of epic 20,
for MySQL 8.4 and 9.7, passing the provider behaviour suite (R34; D4 stage exit "the behaviour suite passes on MySQL
8.4 and 9.7"). An application ports between PostgreSQL and MySQL by changing its `Use<Provider>` call, with the
differences the porting guide names.

## 2. Scope

In: the MySQL dialect, store-type mapping, schema part and provider; `UseMySql`, `MySqlContextOptionsBuilder`,
`UseCollation`; the dialect hooks of §3.4 with PostgreSQL's output unchanged; the per-occurrence placeholders and
padded `IN` lists; saving without `RETURNING`; the row-version counter; non-transactional schema creation; raw SQL;
bulk statements; the job store's contract rows on MySQL; the neutral ORM suite (decision 2); the driver's `Boolean`
amendment; the `data.mysql.orm.*` benchmark rows; the sample on MySQL; MySQL in the Windows dispatch; the map
check's MySQL provider matcher; the README section, the porting guide's MySQL rows and `CLAUDE.md`; every item of the
epic's register (rows 2-15).

Out, each a candidate row: MariaDB; MySQL 8.0; `UseChainedSaves` on MySQL; JSON columns as anything but text (no
`JSON_EXTRACT` translation); full-text search; spatial types; `ENUM` and `SET` as mapped store types beyond reading
them as text; per-statement optimizer hints; a server-side row version (triggers or `ON UPDATE CURRENT_TIMESTAMP`);
`READ COMMITTED` forced by the provider; SQL Server and SQLite (epics 22-26); migrations (epic 27); a
provider-neutral server-error classification on `DatabaseServerException` (needed before epic 23, since SQLite has no
SQLSTATE); a provider-neutral ordinal collation for the job store's ids; InnoDB's 3,072-byte key limit checked at
model building (the provider cannot know a column's character set or row format without I/O).

## 3. Design

### 3.1 Files and layering

New, under `src/Darkraise/Data/` (namespace by folder, every public type `[Experimental("DRDATA001")]`):

- `Providers/MySql/`: `MySqlProvider` (`DatabaseProvider`), `MySqlSqlDialect` (`SqlDialect`),
  `MySqlStoreTypeMapping` (`StoreTypeMapping`), `MySqlSchema` (`DatabaseSchema`), `MySqlSources` (the process-wide
  source per connection string, as `PostgresSources`), `MySqlTypeNames` (store-type normalisation and cast targets).
- Root: `MySqlDbContextOptionsExtensions` (`UseMySql`), `MySqlContextOptionsBuilder`.

Changed: `Sql/SqlDialect.cs` (the hooks of §3.4, §3.5), `Sql/StoreTypeMapping.cs` (the key flag of §3.3, the
identifier rule and the row-version flavour), `Providers/DatabaseSchema.cs` (§3.8), `SchemaManager.cs`,
`SaveCommandBuilder.cs`, `SaveExecutor.cs` (§3.6), `Query/ExpressionTranslator.cs` and the query executor (§3.5),
`Metadata/Builders/PropertyBuilder.cs` and `ModelBuilder.cs` (`UseCollation`), the messages that name only
`UsePostgres` (`ContextConnection.cs`, `SaveCommandBuilder.cs`, `ModelTable.cs`, `DbContextOptionsBuilder.cs`), the
provider-neutral messages that name PostgreSQL (`ContextTransaction.cs`, `DbContext.cs`, `SchemaManager.cs`,
`SchemaOperations.cs`, `Query/ExpressionTranslator.cs`, and `Query/RawBinder.cs`, whose advice to write `AS "name"` is
wrong on MySQL: each takes its provider's wording from the provider or names none), `ContextLog.cs` (whether a session
may be broken comes from the driver's own connection state, not from a `Severity` other than `ERROR`, since the MySQL
driver reports `ERROR` for every server error, including one that ends the session), the PostgreSQL provider files
only where a hook moves PostgreSQL text into them, and the job store's error-code checks and README (§3.11). A guard
test fails when a string literal in a provider-neutral file of `src/Darkraise/Data` names a database product; the job
store's log line "characters that PostgreSQL text cannot store" stays, since its README pins the text. The data
module's guards G1-G8
(`tests/Darkraise.Tests/Data/Guards`) hold for the new folder; `Providers/MySql` references `Drivers/MySql` and
nothing of `Providers/Postgres` or `Drivers/Postgres`, and the reverse.

### 3.2 Public API

```csharp
options.UseMySql(connectionString, mysql => mysql.ManageDatabase().UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery));
options.UseMySql(mySqlSource);                       // the application's own source, never disposed by the context
modelBuilder.UseCollation("utf8mb4_0900_bin");       // every string column without its own
modelBuilder.Entity<User>().Property(u => u.Name).UseCollation("utf8mb4_0900_as_cs");
```

- `UseMySql(string connectionString, Action<MySqlContextOptionsBuilder>? configure = null)` and
  `UseMySql(MySqlSource source, Action<…>? configure = null)` on `DbContextOptionsBuilder<TContext>`, with
  `UsePostgres`'s generic constraint and null checks. The string takes MySqlConnector's keywords (driver decision 3);
  every call with the same string shares one `MySqlSource`.
- `MySqlContextOptionsBuilder.ManageDatabase()`: lets `EnsureCreatedAsync` create the connection string's database and
  `EnsureDeletedAsync` drop it, through a connection from the same options with no database named (MySQL needs no
  maintenance database; since `SchemaManager.ManagedDatabase` reads a null `MaintenanceDatabase` as "not managed",
  the provider reports the opt-in through its own member). `UseQuerySplittingBehavior` as PostgreSQL's.
- Both `UseMySql` overloads refuse `Use Affected Rows=true`, in the connection string or in the source's
  `MySqlSourceOptions.UseAffectedRows`, naming the keyword, before any I/O (register row 7).
- `UseCollation(string)` on `ModelBuilder` and `PropertyBuilder<TProperty>` (EF Core's names): `EnsureCreatedAsync`
  writes `COLLATE <name>` after a string column's type on both providers (PostgreSQL quotes the name as an
  identifier, MySQL writes it bare after checking it is letters, digits and underscores); a property's collation wins
  over the model's; a non-string property with a collation fails model building naming it. Queries are unchanged:
  the collation is the column's.
- `ModelKey` is `(typeof(MySqlProvider), GuidFormat)`, since the source's `GuidFormat` changes a `Guid` column's
  store type (§3.3).
- **Server settings** (critic High 1 and 4). On the first connection a context rents from a source, the provider
  reads `@@SESSION.sql_mode` and `@@lower_case_table_names` once and caches them per source. A `sql_mode` without
  `STRICT_TRANS_TABLES` or `STRICT_ALL_TABLES` makes every operation of every context on that source throw
  `InvalidOperationException` naming `sql_mode` and the missing flag, before any statement of the operation: without
  strict mode MySQL truncates an over-long string, clips an out-of-range `TIME` and stores an invalid date as zero
  with only a warning, so a save would report success over changed data. Only a passing check is cached: a refused
  source is read again on its next operation, so a corrected server needs no process restart.
  `lower_case_table_names` decides how §3.8 matches table names. The driver's session settings are unchanged; the
  provider sets nothing. The README states what a per-source check cannot see: a global `sql_mode` changed after the
  check (`COM_RESET_CONNECTION` re-reads globals), and a session mode the application changed itself on a source with
  `Connection Reset=false`.

### 3.3 Store types and the model

| Kind | Default store type | Notes |
|---|---|---|
| `Boolean` | `tinyint(1)` | |
| `Int16`, `Int32`, `Int64` | `smallint`, `int`, `bigint` | identity: `AUTO_INCREMENT` |
| `Single`, `Double` | `float`, `double` | |
| `Decimal` | `decimal(65,28)` | holds every `decimal`; also its written type, read type and cast target, since the driver refuses a scale above 28 |
| `String` | `longtext`; `varchar(n)` with `HasMaxLength(n)` up to 16,383 | `varchar(255)` when unbounded and in a key, index or foreign key; `longtext` above 16,383 characters |
| `Bytes` | `longblob`; `varbinary(n)` with `HasMaxLength(n)` up to 65,535 | `varbinary(255)` when unbounded and in a key, index or foreign key; `longblob` above 65,535 bytes |
| `Guid` | `char(36)`; `binary(16)` when the source's `GuidFormat` is `Binary16` | |
| `DateOnly` | `date` | |
| `TimeOnly`, `TimeSpan` | `time(6)` | `TimeSpan` within ±838:59:59 (driver §3.6) |
| `DateTime` | `datetime(6)` | `Kind` `Utc` (decision 6) |
| `DateTimeOffset` | `datetime(6)` | the UTC instant, read with offset zero |

- `StoreTypeMapping.StoreType` gains whether the column is part of a key, index or foreign key; PostgreSQL ignores
  it. MySQL cannot index a `TEXT` or `BLOB` column without a prefix length, hence the `255` rule (Pomelo's).
  MySQL refuses a `varchar` above 16,383 characters in `utf8mb4` (error 1074) and a row whose `varchar` columns pass
  65,535 bytes together (error 1118), hence the `longtext` and `longblob` thresholds; the porting guide says the server
  then does not enforce the length and names the row limit.
- `DateTimeKindOf("datetime…")` is `Utc` on MySQL: a `Local` or `Unspecified` value is refused before any I/O with
  the exception PostgreSQL's `timestamptz` rule throws, and the column binder gives every read value `Kind` `Utc`.
  `timestamp` columns (mapped by `HasColumnType`) are refused at model building on MySQL, since their values pass
  through the session `time_zone` (driver §3.6).
- Identity is `AUTO_INCREMENT` on an integer key column; an identity on a non-integer property, on a column that is
  not the primary key's only column, or on two properties of one entity fails model building on MySQL naming the
  property.
- A foreign key's string column with no collation of its own takes its principal key column's collation in the DDL;
  model building on MySQL fails, naming the properties, only when both columns have a collation and they differ
  (MySQL refuses the constraint, error 3780). InnoDB's 3,072-byte key limit is not checked: the server's error 1071
  goes through §3.8's cleanup, and the porting guide names the limit beside the `varchar(255)` rule.
- Unsigned store types: an integer property mapped by `HasColumnType` to an unsigned type is accepted and read through
  the signed getter, which range-checks (driver §3.6), so a `bigint unsigned` value above `long.MaxValue` fails the
  read naming the column. An unsigned type is not the kind's written type, so arithmetic over the column is cast to
  `SIGNED` by the existing `ArithmeticOperand` rule and a negative difference does not raise error 1690.
- A database-generated value other than an identity key (`HasDefaultValueSql`, a computed default) is read back after
  the insert (§3.6). A database-generated key that is not `AUTO_INCREMENT` fails model building on MySQL: nothing
  could read the key back.
- Identifiers: MySQL's limit is 64 characters. `StoreTypeMapping` names its limit and unit (`MaxIdentifierLength`,
  `IdentifierUnit`), so the shortening of convention names and the failure of explicit names (raw-sql-schema
  rows K15) name the provider's own limit: "over PostgreSQL's 63 bytes", "over MySQL's 64 characters" (register row
  13).
- `ComparesForEquality("json")` is false with alternative `longtext`, as PostgreSQL's `json`: an equality, grouping
  or `DISTINCT` on a `json` column fails translation naming the column.
- Row version (decision 4): `TryRowVersion(typeof(uint))` gives a client-bumped column named after the property,
  `int unsigned NOT NULL DEFAULT 0`, read as `Int64`; PostgreSQL's stays the server's `xmin`. `RowVersionColumn` gains
  the flavour (server or client), and `EnsureCreatedAsync` creates the column only for the client flavour. On MySQL
  `HasColumnName` and `[Column]` are accepted on a row version, since the column is a real one; the other calls
  `ModelConventions.RowVersionFailures` refuses stay refused, with MySQL's requirement in the message.

### 3.4 Dialect hooks

The writer's PostgreSQL forms become dialect members; `PostgresSqlDialect` returns today's text for each, and every
expected SQL text in the existing unit tests stays as it is (A4). The plan lands this refactor before any MySQL
dialect code and before the suite moves, and captures the distinct command texts one `postgres-18` behaviour-suite
run sends (through the context log) before the first dialect change and after the last, so the two captures differ by
the refactor alone and must be equal as sets.

| Hook | PostgreSQL | MySQL |
|---|---|---|
| `Quote` | `"x"` | `` `x` `` (a backtick doubled) |
| placeholder mode | numbered `$n`, shared by equal parameters | `?`, one parameter per occurrence (§3.5) |
| null-safe equality | `IS NOT DISTINCT FROM` | `<=>` |
| concatenation | `a \|\| b` | `CONCAT(a, b)` |
| null ordering | `NULLS FIRST` / `NULLS LAST` on a nullable key | nothing: MySQL already orders NULL first ascending and last descending (probe 09) |
| integer division | `/` | `DIV` for integer kinds, `/` otherwise |
| precedence | PostgreSQL's table | MySQL 8.4 manual's operator precedence table: comparison, `IS`, `LIKE` and `IN` are one non-associative level, so `a = b LIKE c`, which PostgreSQL's table leaves bare, is parenthesised; a unit test per pair |
| cast | `x::t` | `CAST(x AS <target>)`: `SIGNED` for every integer kind, `DOUBLE`, `FLOAT`, `DECIMAL(65,28)`, `CHAR`, `BINARY`, `DATE`, `DATETIME(6)`, `TIME(6)` |
| read-back | `RETURNING …` | none: §3.6 |
| identity DDL | `GENERATED BY DEFAULT AS IDENTITY` | `AUTO_INCREMENT` |
| empty insert | `DEFAULT VALUES` | `() VALUES ()` |
| column default | `DEFAULT <sql>` | `DEFAULT (<sql>)` on a `TEXT`, `BLOB` or `JSON` column (MySQL refuses a bare literal there, error 1101), `DEFAULT <sql>` otherwise |
| column collation | `COLLATE "name"` | `COLLATE name` |
| paging | `LIMIT a OFFSET b` | `LIMIT a OFFSET b`; an offset alone `LIMIT 18446744073709551615 OFFSET b` |
| keyed update | `UPDATE t AS a SET … FROM (source) AS s WHERE keys` | `UPDATE t AS a INNER JOIN (source) AS s ON keys SET a.c = …` (every target qualified; setter order §3.7) |
| keyed delete | `DELETE FROM t AS a USING (source) AS s WHERE keys` | `DELETE a FROM t AS a INNER JOIN (source) AS s ON keys` |
| string methods | today's | `LOCATE(b, a) > 0`, `LEFT(a, CHAR_LENGTH(b)) = b`, `RIGHT(a, CHAR_LENGTH(b)) = b`, `CHAR_LENGTH`, `LOWER`, `UPPER`; the parameterless `Trim()` (the only overload the translator takes, on every provider) is `REGEXP_REPLACE(a, ?, '')` whose module parameter is the pattern `^[set]+\|[set]+\z` built from the character set C#'s `Trim()` removes, the set PostgreSQL's form already passes (MySQL's `TRIM(a)` removes U+0020 only) |
| `LIKE` | today's | `LIKE` with an `ESCAPE` clause whose character does not depend on `sql_mode` (`NO_BACKSLASH_ESCAPES`) |
| date parts | today's | `YEAR`, `MONTH`, `DAY`, `DAYOFYEAR`, `DAYOFWEEK(x) - 1`, `HOUR`, `MINUTE`, `SECOND` (which drops the fraction, as C#'s `Second`) |
| date truncation | `date_trunc` | `CAST(DATE(x) AS DATETIME(6))` |
| at UTC | `x AT TIME ZONE 'UTC'` | `x` (a `datetime(6)` value is already UTC) |
| set operations | today's | `UNION`, `UNION ALL`, `INTERSECT`, `EXCEPT`, each operand parenthesised |
| `SUM`, `AVG` | today's casts | `CAST(COALESCE(SUM(x), 0) AS SIGNED)` for integer kinds, `AVG(CAST(x AS DOUBLE))` for an integer operand, `CAST(… AS DECIMAL(65,28))` for decimal |

`Reads` and `ReadType` follow the driver's §3.6 table (amended by §3.10): a select-list value the driver cannot read
in its derived type is cast to the kind's read type, and a computed decimal in the outermost select list (a division,
an `AVG`, which MySQL gives 30 fractional digits over a scale-30 operand) is cast to `DECIMAL(65,28)`. `ParameterCast` is empty on MySQL: the binary protocol carries
each parameter's type, and the server converts it to the column's. The translator writes no `IN (subquery)` today, so
MySQL's refusal of `LIMIT` in an `IN` subquery (error 1235, probe 05) cannot arise; a guard test pins that the
writer never emits that form.

### 3.5 Placeholders and padded `IN` lists

- In MySQL's mode the writer appends a parameter to the statement's list at each occurrence, so a captured value used
  twice is bound twice; the driver's placeholder-count check holds. Raw SQL holes follow the same rule.
- `collection.Contains(x)` over a parameter becomes, on MySQL, an `IN` list whose length is the bucket size of the
  list at execution: the next power of two up to 1,024, then the next multiple of 1,024; the extra places repeat the
  last value. An empty list is `FALSE`. Nulls in the list and a nullable item give what LINQ to Objects gives (the
  neutral `a24` row), as `= ANY` does on PostgreSQL. When padding alone would pass 65,535 placeholders (the server's
  limit), the list's exact length is written instead (this refines decision 5); a statement whose unpadded
  placeholders still pass 65,535 throws `NotSupportedException` before any I/O naming the limit. The same rule holds
  for a `Contains` inside `ExecuteDeleteAsync`, the form the job store's purge sends.
- Per-occurrence placeholders change what MySQL can prove equal: PostgreSQL sees `GROUP BY x / $1` and
  `SELECT x / $1` as one expression, while MySQL sees two different `?` and may refuse the select item under
  `ONLY_FULL_GROUP_BY` (1055), and likewise an `ORDER BY` expression against `DISTINCT` (3065). The first server task
  probes it (Riskiest assumption); if MySQL refuses, such a key is projected in a derived table and grouped by its
  column.
- The shape cache keeps one translation; the MySQL text is finished at execution for the bucket sizes the arguments
  need and cached on the shape, keyed by its bucket sizes, so a query over one list of length 1 to 1,024 produces at
  most 11 statement texts (register row 6). The per-shape text cache holds at most 16 texts and evicts the least
  recently used; a query with several lists multiplies its sizes (two lists, up to 121), and a list above 1,024 adds
  multiples of 1,024, both past the driver's 64-entry prepared-statement cache, which the README says.

### 3.6 Saving

- **Generated keys.** An insert into an `AUTO_INCREMENT` table reads the key from `RowReader.LastInsertId` of its own
  statement (register row 4). Dependents at a later level take it as a parameter.
- **Other generated values.** An insert or update whose entity has database-generated values to read back is
  followed, in the same batch, by `SELECT <columns> FROM t WHERE <key> = ?` (the key from the written values or
  `LAST_INSERT_ID()` of the same session), whose row the save reads as PostgreSQL's `RETURNING` row. Such a pair
  never takes the single-statement path (`RunAloneAsync`): it runs as one batch inside the save's own transaction, so
  a failed `SELECT` rolls the insert back.
- **Batches.** Each dependency level is one `DatabaseBatch`: one round trip per level, whatever the number of rows
  (decision 10). The row-count checks read the driver's found rows (`Use Affected Rows` stays false; both `UseMySql`
  overloads refuse it, §3.2, register row 7).
- **Row version.** An insert writes the property's own value (0 unless the application set one), so it is not
  database-generated and has no read-back. An update of an entity with a client-bumped row version writes
  `Version = ?` (the original value plus one, wrapping from `uint.MaxValue` to 0) and adds `AND Version = ?` (the
  original); a delete adds only the condition, with no `SET`. The bumped value is
  carried as a read-back value is and applied to the tracker only after the commit, so a save that fails or is
  replayed by the retrying strategy writes the same original value again. A zero row count is a
  `DbUpdateConcurrencyException`, as for every token.
- **Transactions.** A save outside a user transaction opens one and rolls it back whole on any failure, so no row of a
  failed save is committed (driver A12's `SaveChangesAsync` case, register row 11). Inside a user transaction the save
  takes its savepoint as on PostgreSQL; a statement failure rolls back to it and the transaction stays usable; when
  the driver reports the transaction lost (a deadlock, 1213, or any error that ended it), the save throws
  `DbUpdateException` saying the transaction was rolled back, and every later command on it throws the driver's
  `InvalidOperationException` until `RollbackAsync` (register row 3).
- **Retries.** The retrying strategy replays a save that failed with `IsTransient` (1213, 1205) outside a user
  transaction, as on PostgreSQL. MySQL's default isolation is `REPEATABLE READ`; the provider does not change it, and
  the porting guide says so. Inside a user transaction at that level `GetDatabaseValuesAsync` and `ReloadAsync` read
  the transaction's snapshot, so the documented conflict loop (catch, reload, save again) never converges inside a
  default-level transaction on MySQL; the porting guide says so and names the two remedies (roll back and repeat the
  transaction, or begin it at `READ COMMITTED`), and a MySQL-only row proves the stale reload and the remedy.
- **Driver row 20.** `Transactions.Deadlock_and_lost` (MySQL driver register row 20) runs its deadlock through a
  MySQL context's `SaveChangesAsync` instead of reproducing the save's statements (register row 15).

### 3.7 Bulk statements

`ExecuteUpdateAsync` and `ExecuteDeleteAsync` use the direct forms (`UPDATE t AS a SET … WHERE …`,
`DELETE FROM t AS a WHERE …`, both accepted by 8.4 and 9.7, probe 11) and the keyed forms of §3.4 for a source with
paging, ordering or joins. A keyed source over the target table itself runs without error 1093 on both versions
(probes 03 and 13, no optimizer hint needed). `ExecuteUpdateAsync` on an entity with a client-bumped row version adds
the setter `Version = IF(Version = 4294967295, 0, Version + 1)` (probe 18). Counts are found rows.

**Setter order.** MySQL evaluates a single-table `UPDATE`'s assignments left to right, each seeing the columns the
earlier ones already assigned, and gives no order for a multi-table `UPDATE`; PostgreSQL gives every right-hand side
the old row. So `SetProperty(x => x.A, x => x.B).SetProperty(x => x.B, x => x.A)` swaps on PostgreSQL and would write
the old `B` into both columns on MySQL, with no error. On MySQL:

- **What a read is.** The rule is computed on the SQL tree after `KeyedUpdate`'s rebinding. A read is a column
  reference on the target's alias (the table's alias in the direct form, `u` in the keyed form) anywhere in a
  setter's value, including an outer reference inside a correlated subquery (`a.Entries.Sum(…)` reads the target's
  key). A reference to the derived table (`s.k<n>`, `s.v<n>`) is not a read, even when the carried column is the target
  table's own, because the derived table is evaluated before any row changes. A dependency holds only between two
  different setters: a setter that reads the column it assigns (`x.A = x.A + 1`, the job store's `HeartbeatAt`) reads
  the value before its own assignment under any order, and is never a dependency in either form. The translator
  already guarantees one assigner per column (`QueryTranslator.Bulk.cs` refuses a property set twice).
- **Direct form.** The setters are written in an order in which every setter that reads column X comes before the
  setter that assigns X. The next setter written is the earliest in the caller's order whose column no other unwritten
  setter reads, so a caller's order that already satisfies the rule keeps its text and its prepared-statement cache
  entry. When none qualifies (a cycle: the swap above, a three-column rotation), the statement is refused before any
  I/O with `NotSupportedException`.
- **Keyed form.** It is refused before any I/O with the same exception whenever a setter reads a column another setter
  assigns, since MySQL gives a multi-table `UPDATE` no order to rely on. Carrying the old value through `s` is not an
  option: the bulk design's decision 8 refuses a value read from the derived table, which writes a stale column back
  over a concurrent commit.
- **Row version.** The bump setter takes part in the rule as an ordinary setter. In the direct form a user setter that
  reads the row version is written before the bump and reads the old value, and the bump, which reads only its own
  column, comes last. In the keyed form a user setter that reads the row version is refused, naming the row-version
  property, and the bump is written `u.Version = IF(u.Version = …)`, qualified like every other target. A user setter
  that assigns the row version stays refused; its message ("which the database writes") takes the provider's wording,
  since on MySQL the ORM writes it.
- **Message.** The exception names the property the reading setter assigns and the property it reads, as
  `Type.Property` like the translator's other bulk messages; for a cycle longer than two it names one such pair. The
  refusal is thrown on every execution of the shape and never stored as a cached text (§3.5).
- **Site.** The ordering and the refusals are one dialect hook over `UpdateExpression.Setters`, applied in
  `BulkExecutor.Prepare` before `RawSqlExecutor.RunAsync`; PostgreSQL's hook is the identity, so its texts stay
  unchanged (A4).
- **Reads of other rows of the target.** A setter value or a filter whose subquery reads the target table itself
  (`SetProperty(a => a.Version, a => a.Branch!.Accounts.Count())`) is refused by MySQL with error 1093 in both forms; it
  is a server error, not a silent wrong value. The first server task probes it and the porting guide names it.
- The first server task confirms the left-to-right rule on 8.4 and 9.7 with a chain, a chain whose reader reads
  through a correlated subquery, and a self-read; if any disagrees, the direct form refuses every cross-read as the
  keyed form does. `PORTING.md` names both refusals and their remedies: a keyed cross-read runs as two statements in
  one transaction, the reader's first, or over a plain filter so it takes the direct form; a swap has no
  single-statement form on MySQL and goes through tracked entities or raw SQL.

### 3.8 Schema creation

- `DatabaseSchema` gains whether DDL is transactional and the lock's acquire and release statements. PostgreSQL keeps
  its transaction and `pg_advisory_xact_lock`.
- MySQL: `EnsureCreatedAsync` and `EnsureDeletedAsync` take the same locks as `SchemaManager.AttemptAsync` does on
  PostgreSQL, in the same order (one per named schema, then the tables' lock), each a `GET_LOCK('<name>', <seconds>)`
  on the rented connection, run their statements without a transaction (DDL commits implicitly, register row 8), and
  release them with `RELEASE_ALL_LOCKS()` in `finally`. A lock's name is `darkraise_schema_` plus a hash, within
  MySQL's 64 characters, of the lock key and the database the unqualified tables resolve to (the connection's
  `DATABASE()`): `GET_LOCK` names are server-wide, where PostgreSQL's advisory locks are per database, so without the
  database every database holding the same model (each tenant's, each test's) would wait on one lock. The wait is the
  command timeout less one second (at least one second), and `-1` (no limit) when the command timeout is zero; a
  result of 0 or NULL throws `DatabaseTimeoutException` naming the lock and runs no DDL. The existing tables come from
  one `information_schema.TABLES` query over the model's schemas (`DATABASE()` for unqualified tables), matched with
  the model's names ordinally when `lower_case_table_names` is 0 and with `StringComparison.OrdinalIgnoreCase`
  otherwise (§3.2); the matching function has a unit test for the values 0, 1 and 2.
- A failure after the first DDL statement is classified as a lone statement written (never as a rolled-back
  transaction): it makes `EnsureCreatedAsync` drop the tables it created in that call (one `DROP TABLE IF EXISTS`
  statement, which MySQL accepts for a parent and its child together, probe 14) before it rethrows; tables that
  existed before the call are untouched, and a schema created by the same call is not dropped (a schema is never
  dropped). The cleanup runs with no cancellation token, bounded by the command timeout. When that cleanup fails too
  (the usual case after a broken connection), the original exception is rethrown and a Warning on the context's log
  names the tables left. Under the retrying strategy, a failure whose cleanup succeeded is replayed from an empty set;
  one whose cleanup failed is not replayed, since the replay would only meet the refusal below, and its original
  exception is thrown.
  A partial set (from that case or a process that died midway) is refused by the next call as PostgreSQL's is, with no
  DDL; on MySQL the refusal's message also gives the exact `DROP TABLE IF EXISTS …` text of the model's tables present,
  to run when they were left by an interrupted `EnsureCreatedAsync`. The provider does not resume a partial set: it
  cannot tell an interrupted creation from same-named tables of another application.
- `ManageDatabase()`: the missing database is created, and dropped by `EnsureDeletedAsync`, from a connection naming
  no database. MySQL's `DROP DATABASE` does not refuse a database other sessions use (it waits for their metadata
  locks); the porting guide says so, and the provider adds no check. `EnsureDeletedAsync` keeps calling `ClearIdle()`
  on the source before the drop.

### 3.9 Raw SQL

`FromSql`, `FromSqlRaw`, `SqlQuery`, `SqlQueryRaw`, `ExecuteSql` and `ExecuteSqlRaw` work as on PostgreSQL, each hole a
`?` parameter in text order (§3.5); the caller's own text is not rewritten, so a quoted identifier is the caller's
(backticks on MySQL). A composed raw root is a derived table. `ExecuteSqlRawAsync` with no argument runs the text as a
script (the driver's `COM_QUERY` path), with holes as one prepared statement. An array-valued hole is refused on
MySQL before any I/O with the driver's message naming `IN (?, …)`.

A raw read of a `DATETIME` column into a `DateTime` (`SqlQuery<T>`, a keyless `FromSql`, an unmapped class) gives
`Kind` `Utc`, as a model read does. A `TIMESTAMP` column read into a `DateTime` keeps the driver's `Unspecified` when
the reader exposes the column's server type; otherwise the porting guide says that a `TIMESTAMP` read by raw SQL
carries the session time zone's wall clock. The plan settles which applies from the driver's `RowReader` and A29 tests
it.

### 3.10 Driver amendment

The MySQL driver's `Boolean` getter reads every integer type (0 false, any other value true) as well as `TINYINT`
and `BIT(1)`, in both protocols (decision 12). The driver spec's §3.6 row and the driver README's value table are
amended by this epic's first change that needs it, and the driver's value tests and `data-mysql-values` fuzz target
cover the new reads. A `bool` property over an integer column holding 2 then reads `true`, as MySqlConnector does.

### 3.11 Job storage

`JobStorageContract.Cases` and the store's own server rows (foreign tables, concurrent fetchers, sweeps, purge; today
`postgres` only in `BehaviourSuite.All`) are listed for `mysql-8.4` and `mysql-9.7`, over
`UseDatabaseStorage(db => db.UseMySql(connectionString))` (register row 2). The store is changed only where it reads
PostgreSQL's error codes (critic High 2): a missing table is SQLSTATE `42P01` or `42S02`, a missing column `42703` or
`42S22`, a unique violation `23505` or `SqlState == "23000" && ErrorNumber == 1062` (through
`DatabaseServerException.ErrorNumber`, so another server's error 1062 can never match once SQL Server exists); its
explicit transactions already ask for READ COMMITTED (`DatabaseJobStorage.Purge.cs`, `.Writes.cs`).

- **Isolation.** Every conditional write of the store is a direct-form statement by primary key (`JobStatements.cs`),
  which InnoDB runs as a locking read of the newest row version, so a lost race is a row count of zero at
  REPEATABLE READ too. The README names MySQL beside PostgreSQL 14 and 18 and states the rule: the store's own
  transactions are READ COMMITTED, and its single statements run at the server's default (REPEATABLE READ by default).
  Its sentence that a lost race under a raised default is "the server's serialization failure" is stated for
  PostgreSQL only; for MySQL it says a deadlock (1213) is transient and is sent again when retries are on. The proof is
  `Jobs_sixteen_fetchers_claim_each_job_once`, `Jobs_two_sweeps_return_each_abandoned_job_once` and
  `Jobs_of_two_advances_with_one_expectation_one_wins` on both MySQL versions.
- **Ids and collation** (owner decision 3). `RecurringJobs.Id` is a host-chosen string of up to 200 characters; under
  MySQL's default `utf8mb4_0900_ai_ci` two ids that differ only in case or accents are one row, so the second upsert
  replaces the first job's schedule. The store's model writes no collation; its README says ids compare under the
  database's collation on MySQL and that a host needing ordinal ids creates the store's database with a binary default
  collation; a MySQL-only store row pins both behaviours. The README also says the MySQL table shape is frozen from
  this epic.
- **Rows.** Every store row in `BehaviourSuite.All` is listed for MySQL except four that stay PostgreSQL-only with their
  reasons: `Jobs_statements_change_the_rows_their_predicates_name`, `Jobs_bounded_reads_use_their_indexes` and
  `Jobs_transactions_take_at_most_two_savepoints` (`JobStatementProbes`: they probe PostgreSQL statements and plans),
  and `Jobs_a_purge_batch_is_one_read_committed_transaction` (it reads PostgreSQL's isolation setting). MySQL adds a
  golden DDL row of the store's three tables and one row that proves, through `EXPLAIN`, that the bounded reads
  (`OldestEnqueued`, `DueScheduled`, `ReadyForRetry`, `Abandoned`, the purge candidates) use their indexes.

A store row that fails on MySQL for any other reason stops the plan for the owner's ruling rather than changing the
store's statements.

### 3.12 The neutral behaviour suite

- `tests/Darkraise.Data.Testing/Behaviour/Orm/` holds every ORM row that does not depend on a PostgreSQL feature,
  compiled when either driver is built in. A `ServerScope` (abstract, taken with `await using`) gives a row its
  provider, its context options (`Options<TContext>()`), its `DatabaseSource`, a way to build a second source with
  stated options (a logger, sensitive logging, retries, a pool size), a read helper over a raw connection,
  `ExecuteAsync(sql)` for hand-written seeds, and `Ddl` texts per provider where a seed is written by hand.
  PostgreSQL's is today's `SchemaScope` (a schema and its search path); MySQL's creates a database named `drt_` plus 16
  lower-case hexadecimal digits with `DEFAULT COLLATE utf8mb4_0900_bin` (ruling 11) and drops it in `finally`; a
  schema a row names follows the same prefix. A row that asserts SQL text either holds one expected text per provider
  through the scope, or is split into a PostgreSQL-only and a MySQL-only row. A neutral model's provider texts
  (default SQL such as `now()` against `CURRENT_TIMESTAMP(6)`, column types) reach it through the context's
  constructor; no public provider-name API is added.
- **Grants.** The suite's user today holds privileges on `darkraise_test` only (`tools/data/mysql/init-8.4.sql`,
  `MYSQL_DATABASE` in `compose.yml`). Both init scripts and the Windows `native-up` grant all privileges on databases
  named `drt_` plus 16 hexadecimal digits and on `darkraise_sample`, through a wildcard database grant where both
  versions accept it (wildcard grants are deprecated since 8.2) and otherwise through global privileges on these
  throwaway servers.
- **Connection collation.** The driver pins the connection collation to `utf8mb4_0900_ai_ci` (driver spec §3.2), and
  a comparison with no column operand (two captured strings, a function of a parameter) or a `CAST(x AS CHAR)` takes
  it, so ruling 11's binary scope does not by itself make every comparison compare like C#. The first server task
  probes a parameter-to-parameter comparison and a `CAST … AS CHAR` compared with a column, on the binary scope and on
  a `utf8mb4_general_ci` database; the README and the porting guide state the result; the dialect is not changed
  unless a neutral row fails, and then the comparison is written with `COLLATE utf8mb4_0900_bin`.
- **Isolation guard.** `BehaviourIsolationTests` scans `Behaviour/Orm` and `Behaviour/MySql` as well as
  `Behaviour/Postgres`, accepts a `ServerScope` taken with `await using`, and convicts `SET GLOBAL`, `SET PERSIST`,
  `CREATE USER` and a `CREATE DATABASE` outside the scope in MySQL rows; a leftover check for `drt_` databases runs
  beside the schema one.
- A seed table's PostgreSQL-only types get a MySQL counterpart in its MySQL DDL: `jsonb` → `json`, `citext` →
  `varchar(…) COLLATE utf8mb4_0900_as_ci` (case-insensitive and accent-sensitive, as `citext` is), an enum type →
  `ENUM(…)`. A row that tests a PostgreSQL-only behaviour
  (`xmin`, `citext` reads, the chain probes, PostgreSQL's raw SQL and DDL probes, the driver) stays in
  `Behaviour/Postgres` and is listed in `PostgresOnlyRows` with its reason; MySQL's own probes and differences
  (default collation, `DROP DATABASE`, the counter's raw-SQL blind spot, padding) go in `Behaviour/MySql`.
- Each neutral row is registered in `BehaviourSuite.All` through one helper that expands to the providers compiled in
  (`DATA_DRIVER_POSTGRES`, `DATA_DRIVER_MYSQL`), so a single-provider build lists no row of the other provider and a
  neutral row cannot be given one provider by hand; an inventory guard fails when a neutral row lacks either, or when
  an ORM row under `Behaviour/Postgres` is not in `PostgresOnlyRows` (A3). `BehaviourRegistration` keeps refusing a
  shared name (`BehaviourRows.Resolve` finds a row by name alone), and new MySQL-only rows keep the `Mysql_` prefix.
- The rows keep their names, so the xUnit and NativeAOT runs' results stay comparable (`Data runs agree`, which needs
  no change: both hosts build their rows from `BehaviourSuite.All`). The four `--minimum-expected-tests` values of the
  data steps (two in `portable-tests.yml`, two in `ci.yml`) stay exact counts, raised to the grown suite; the `13` of
  `data-aot-no-server` is raised if the epic adds server-less checks; timeouts are raised; `CLAUDE.md`'s suite counts
  follow.

### 3.13 Sample, benchmarks, CI and the map check

- **Sample.** `darkraise-data-sample --provider postgres|mysql` (default `postgres`); `DARKRAISE_SAMPLE_PROVIDER`
  alongside `DARKRAISE_SAMPLE_CONNECTION`. Its two raw SQL scenarios take the provider's text (identifiers quoted per
  provider). The Linux job's `Data sample (linux-x64)` step runs it against `mysql-8.4` and `mysql-9.7` after
  PostgreSQL; each run must end on `11 scenarios passed` and leave no `darkraise_sample` database, which `servers.py`
  checks on MySQL (the runner may have no `mysql` client).
  `SampleUsageTests` keeps holding its uses to the porting guide.
- **Benchmarks.** The Darkraise side of `data.mysql.orm.coldstart`, `.bykey`, `.list`, `.list-tracked`, `.page`,
  `.projection` and `.insert` (data-benchmark-rows register row 10): runners in `BenchCommand` over `UseMySql`, as the
  PostgreSQL ORM rows, against `efcore-bench`'s MySQL reference; the rows' `managed: pending` keys are removed and the
  tools tests that pin them updated. A `bench=true` dispatch records them in `tests/Darkraise.Benchmarks/results.jsonl`;
  recorded, not gated (R42 is epic 29's), but a ratio above 2x on any row stops the plan for the owner's ruling. The
  dispatch can run only after the branch is pushed, so such a stop arrives at the end of the epic.
- **Map check.** `tools/data/map_check.py` gains the matcher for `Darkraise.Data.Providers.MySql`: the `postgres`
  build holds nothing of it nor of `Darkraise.Data.Drivers.MySql`; the `mysql` build nothing of
  `Darkraise.Data.Providers.Postgres` or `Darkraise.Data.Drivers.Postgres`; the default build holds both providers
  (register row 12). `tools/tests/test_map_check.py` follows; tools tests run by hand.
- **Windows dispatch** (decision 7). `tools/data/servers.py native-up --provider mysql --version 8.4 --zip FILE`
  starts a throwaway `mysqld` from a MySQL noinstall zip: `--initialize-insecure` into a fresh data directory beside
  the servers file, TLS from the test CA, the init script's users, a free port, and `lower_case_table_names` left at
  Windows' default of 1, so the Windows rows exercise §3.8's case-insensitive matching. `mysqld` starts with
  `--no-defaults` (the runner image has its own MySQL and option files) and `--mysqlx=OFF` (the X protocol's port 33060 is not
  needed and may be taken), as a process whose PID is recorded, never as a service; `native-down` ends its process tree and
  deletes the directory. The zip's patch version equals the Linux image's; each pin holds the download URL and the
  archive URL, and the SHA-256 decides. `ci.yml`'s Windows job downloads the 8.4 zip (pinned in `tools/data/`, checked
  before use, kept in the Actions cache), starts it beside the PostgreSQL cluster (decision 16), adds its id to
  `DARKRAISE_DATA_REQUIRE`, runs `Category=Database`, `data-aot` and the sample against it, and stops it; the
  `Installed server state` and `Installed server unchanged` steps also record any installed MySQL service and its
  configuration file. A dispatch run is recorded at the end of the epic.

### 3.14 Documents and registers

- `src/Darkraise/Data/README.md`: a MySQL provider section (a sample held by a `// README:` test body, gate 8), its
  store types, and the differences of §3.3-§3.9; `PORTING.md`: MySQL rows (collation, `DateTime` UTC, the counter's
  blind spot for writes outside the ORM, a schema as a database, non-transactional DDL, `DROP DATABASE` and other
  sessions, `REPEATABLE READ`, the strict `sql_mode` the provider requires,
  `varchar(255)` for an unbounded string in a key, index or foreign key, ordering and grouping of `TEXT` by the first `max_sort_length` bytes, `Max Auto
  Prepare` against `max_prepared_stmt_count`, register row 10, and `DateTimeOffset` and fractional seconds, row 9;
  and the differences this design creates: `TimeSpan` limited to ±838:59:59 where PostgreSQL's `interval` is not; an
  identity only on a sole integer primary key; a database-generated key that is not `AUTO_INCREMENT` refused, so a
  server-generated `Guid` key must be generated by the application; the row version not bumped by the server's own
  `ON DELETE SET NULL` or cascade; the bulk-update setter order rule of §3.7, its two refusals and their remedies; a
  bulk setter or filter whose subquery reads the target table refused by the server (1093); 65,535 placeholders per statement, so a
  `Contains` list above that is split by the application; an integer division by zero returning NULL; `char(n)`
  losing trailing spaces; `DROP DATABASE` leaving other sessions without a default database (1046) until they
  reconnect; `Trim()` running a regular expression; strings above 16,383 characters and byte arrays above 65,535
  bytes stored unbounded, with the row-size limit; InnoDB's 3,072-byte key limit; the stale reload inside a
  `REPEATABLE READ` transaction and its remedies (§3.6); the connection collation's effect on comparisons without a
  column (§3.12); the `sql_mode` check's blind spots (§3.2)).
- `CLAUDE.md`: the provider in the Data module entry and the namespace list, `UseMySql` in the jobs sample comment,
  the sample's MySQL runs and the Windows MySQL servers in the CI paragraph, the new suite counts.
- Registers: this epic's register rows; programme register row 21; data-benchmark-rows row 10's MySQL ORM half;
  raw-sql-schema row 19; data-ci-services row 4 and data-aot-test-app row 5 (their MySQL half; SQL Server stays);
  MySQL driver register row 20; the driver spec's §3.6 row (§3.10); the job store's README (§3.11).

## Acceptance

A1. [test, high] `UseMySql(connectionString)` and `UseMySql(source)` give a context that saves and queries on MySQL; every `UseMySql` call with one connection string shares one `MySqlSource`, and a context never disposes a source the application passed.
A2. [test, high] Every row under `Behaviour/Orm` passes against `postgres-14`, `postgres-18`, `mysql-8.4` and `mysql-9.7`, under xUnit (`BehaviourSuiteTests`) and under the NativeAOT app `darkraise-data-tests`, and the two runs report the same totals (`Data runs agree`); the set of row names per PostgreSQL server after the move equals the set before it plus the rows the epic adds, by name.
A3. [test, neg, high] The inventory guard fails when a neutral row is not registered for both `postgres` and `mysql`, or when an ORM row left under `Behaviour/Postgres` is not in `PostgresOnlyRows` with a reason.
A4. [test, neg, high] Every existing PostgreSQL unit test passes, and the distinct command texts one `postgres-18` behaviour-suite run sends, captured through the context log before the first dialect change and after the last, are equal as sets (both lists kept as the task's evidence); that no expected text was edited is a diff check at that task's review.
A5. [test, high] `EnsureCreatedAsync` on MySQL writes each column type of §3.3's table, `AUTO_INCREMENT` identities, keys, indexes and foreign keys (a golden DDL row, as PostgreSQL's a18).
A6. [test, high] An unbounded string or byte-array property that is in a key, an index or a foreign key gets `varchar(255)` or `varbinary(255)` on MySQL, any other unbounded one `longtext` or `longblob`, and `HasMaxLength(n)` gives `varchar(n)` up to 16,383 characters and `varbinary(n)` up to 65,535 bytes, `longtext` and `longblob` above them.
A7. [test, neg, high] On MySQL, an identity on a non-integer property, on a column that is not the primary key's only column, or on two properties of one entity, a non-`AUTO_INCREMENT` database-generated key, a `timestamp` column type, a collation on a non-string property, a foreign key whose string column and principal column both have a collation and they differ, and a row version with a refused configuration each fail model building naming the properties, before any statement; a row version with `HasColumnName` is accepted.
A8. [test, high] `UseCollation` on a property writes `COLLATE` for that column on both providers, `ModelBuilder.UseCollation` for every string column without its own, and a model with neither writes no `COLLATE`; on MySQL a foreign-key string column with no collation under a principal column with one takes the principal's collation in the DDL.
A9. [test, high] On a MySQL database with the server's default collation, `Where(p => p.Name == "bob")` returns a row whose name is `"Bob"`; on a column with `UseCollation("utf8mb4_0900_bin")` it does not.
A10. [test, high] A `DateTime` of `Kind` `Local` or `Unspecified` saved to a default `datetime(6)` column on MySQL is refused before any I/O, and every `DateTime` read back through the model has `Kind` `Utc`.
A11. [test, high] Every scalar kind round-trips through save, `FindAsync` and a query on MySQL, `Guid` under both `GuidFormat` values (store type `char(36)` or `binary(16)`), `decimal` at 28 significant digits, `DateTimeOffset` as its UTC instant with offset zero; an integer property over an unsigned column reads its value, arithmetic over it with a negative difference returns C#'s value, and a `bigint unsigned` value above `long.MaxValue` fails the read naming the column.
A12. [test, high] A `uint` row version on MySQL is `int unsigned NOT NULL DEFAULT 0`; each save of a change writes the next value (wrapping from `uint.MaxValue` to 0) with no extra round trip; a concurrent change makes the second save throw `DbUpdateConcurrencyException`; `ExecuteUpdateAsync` bumps it; an insert writes the property's own value with no read-back, and a delete writes no `SET`.
A13. [test, neg, high] A raw SQL update that leaves the MySQL counter unchanged is not detected by the next save (the documented blind spot), and the porting guide names it.
A14. [test, high] A save of a graph whose principals have `AUTO_INCREMENT` keys and whose dependents reference them succeeds on MySQL with one round trip per dependency level, the dependents holding the generated keys, and a column with a database default not written holds the database's value afterwards, a `longtext` column with `HasDefaultValueSql` among them; a lone insert with a read-back whose `SELECT` fails commits no row.
A15. [test, neg, high] A `SaveChangesAsync` on MySQL that fails on its last statement outside a user transaction commits none of its rows, and a row-versioned entity in it keeps its original version in the tracker.
A16. [test, high] Inside a user transaction on MySQL, a save that fails on a constraint leaves the transaction usable and the next save commits; a save ended by a deadlock throws `DbUpdateException`, and the transaction then refuses every command with `InvalidOperationException` until `RollbackAsync`.
A17. [test, high] Under the retrying strategy, a MySQL save outside a user transaction that hits a deadlock is replayed and succeeds, also when it updates a row-versioned entity, which ends one version above its original.
A18. [test, high] `Contains` over lists of lengths 0 to 1,024, with and without nulls, over nullable and non-nullable columns, returns what LINQ to Objects returns on MySQL, and the lengths 1 to 1,024 produce at most 11 distinct statement texts; a query with two lists returns the LINQ to Objects rows; a list whose padding alone would pass 65,535 placeholders is written at its exact length; a `Contains` inside `ExecuteDeleteAsync` deletes the LINQ to Objects rows.
A19. [test, neg, high] A MySQL query whose padded lists would need more than 65,535 placeholders throws `NotSupportedException` naming the limit before any I/O.
A20. [test, high] A captured value used twice in one MySQL query is bound at each occurrence and the query returns the LINQ to Objects rows.
A21. [test, high] On MySQL an integer division returns C#'s truncated value, `Sum` and `Average` over integer columns return C#'s values and types, a projected comparison (`Select(p => p.Age > 30)`) reads as `bool`, and a decimal division and a decimal `Average` with a non-terminating result return C#'s values to 28 digits without an `InvalidCastException`.
A22. [test, high] The MySQL driver reads an `INT` or `BIGINT` column through its `Boolean` getter in both protocols (0 false, any other value true), and the `data-mysql-values` fuzz target covers the new reads.
A23. [test, high] `ExecuteUpdateAsync` and `ExecuteDeleteAsync` in their direct and keyed forms (a source with `OrderBy` and `Take` over the target table) change the rows and return the counts PostgreSQL returns for the same seed; on MySQL a neutral row run on both providers against the oracle covers a direct update whose setters are written assigner first (`SetProperty(x => x.A, x => x.A + 1).SetProperty(x => x.B, x => x.A)`, `B` holding the old `A`), a direct update with a self-reading setter beside other setters, and a keyed update with `x.A = x.A + 1` and a setter reading a joined table's column; offline unit tests on the MySQL dialect (`BankOf<T>.Offline()`, as `BulkKeyedGoldenTests`) pin the reordered text of a three-setter chain and refuse, with `NotSupportedException` naming the assigned and the read property, a swap, a three-column rotation, a keyed cross-read and a keyed read of the row version.
A24. [test, high] `EnsureCreatedAsync` on MySQL creates every model table, index and foreign key, a second call runs no DDL and returns false, and two concurrent calls both complete, one true and one false; while another session holds the schema lock past the command timeout, the call throws `DatabaseTimeoutException` naming the lock and runs no DDL.
A25. [test, neg, high] When a MySQL `CREATE` fails midway (a bad default in the second table), `EnsureCreatedAsync` drops the tables it created in that call before rethrowing and leaves every table that existed before the call; for a user that holds `CREATE` and not `DROP` on the scope's database, the cleanup is denied, the original exception is thrown, a Warning names the tables left, and the next call refuses the partial set with no DDL and a message holding the `DROP TABLE IF EXISTS` text of the tables present; a partial set made by hand-written DDL is refused the same way.
A26. [test, high] With `ManageDatabase()` a missing MySQL database is created with its tables and dropped by `EnsureDeletedAsync`; without it neither call creates or drops a database.
A27. [test, high] A table mapped with a schema on MySQL is created in that database, created if missing, and `EnsureDeletedAsync` never drops the database.
A28. [test, high] A convention name over 64 characters is shortened on MySQL, an explicit one fails before any statement with a message naming MySQL's 64 characters, and PostgreSQL's message names its 63 bytes.
A29. [test, high] `FromSql`, `FromSqlRaw`, `SqlQuery`, `ExecuteSqlAsync` and `ExecuteSqlRawAsync` send each hole as a `?` parameter in text order on MySQL; a composed raw root returns what LINQ to Objects returns; `ExecuteSqlRawAsync` with no argument runs a two-statement script; an array-valued hole is refused before any I/O naming `IN (?, …)`; a raw read of a `DATETIME` column gives `Kind` `Utc`, and a `TIMESTAMP` column read raw behaves as §3.9 settles.
A30. [test, neg, high] An equality, grouping or `DISTINCT` on a MySQL `json` column fails translation before any I/O naming the column; `Trim()` on MySQL removes the characters C#'s `Trim()` removes (the seed's tab, line feed and U+3000 among them).
A31. [test, high] `JobStorageContract.Cases` and the store's own server rows pass against `mysql-8.4` and `mysql-9.7` through `UseDatabaseStorage(db => db.UseMySql(…))`; over tables of the same names without the claim columns the store throws its documented `InvalidOperationException` on MySQL as on PostgreSQL; the store's changes are confined to its error-code checks and README; a golden DDL row of the store's three tables and an `EXPLAIN` row of its bounded reads pass on MySQL; two recurring ids that differ only in case are one row under the default collation and two under a binary one; the four rows §3.11 names stay PostgreSQL-only with their reasons.
A32. [test, high] The map check passes only when the `postgres` NativeAOT build holds nothing of `Darkraise.Data.Providers.MySql` or `Darkraise.Data.Drivers.MySql`, the `mysql` build nothing of `Darkraise.Data.Providers.Postgres` or `Darkraise.Data.Drivers.Postgres`, and the default build holds both providers.
A33. [test, high] In the Linux job `darkraise-data-sample --provider mysql` ends on `11 scenarios passed` against `mysql-8.4` and `mysql-9.7` and leaves no `darkraise_sample` database.
A34. [test, high] A `bench=true` dispatch runs the seven `data.mysql.orm.*` rows against `efcore-bench`'s MySQL reference and records them in `results.jsonl`, the rows carry no `managed` key, and the tools tests pass.
A35. [test, high] A `windows=true` dispatch starts MySQL 8.4 from a pinned zip (decision 16), runs `Category=Database` and `darkraise-data-tests` against it with equal counts, runs the sample against it, and fails if an installed MySQL service or its configuration changed.
A36. [test, high] `src/Darkraise/Data/README.md` has a MySQL provider section whose sample equals a `// README:` test body that passes against `mysql-8.4`.
A37. [demo, high] `PORTING.md` names each MySQL difference listed in §3.14 (the `varchar(255)` rule, strict `sql_mode`, the setter order and the stale reload among them), and `CLAUDE.md` names the provider, its namespace and the MySQL CI runs.
A38. [test, neg, high] With sensitive logging off, a failed MySQL save's exception and log carry no parameter value; with it on, they carry the value (as PostgreSQL's a21); when the server ends the session inside a context transaction with logging on, disposal does not throw and the log shows no `ROLLBACK` that was not sent.
A39. [test, high] `Transactions.Deadlock_and_lost` runs its deadlock through a MySQL context's `SaveChangesAsync`.
A40. [test, neg, high] `Use Affected Rows=true` is refused naming the keyword, before any I/O, by `UseMySql(string)` in a connection string and by `UseMySql(MySqlSource)` in the source's options.
A41. [test, neg, high] On a source built with `Maximum Pool Size=1;Connection Reset=false` whose one connection ran `SET SESSION sql_mode=''`, a context through `UseMySql(source)` throws `InvalidOperationException` naming `sql_mode` before its first save writes anything, and no row is stored; no global setting changes. A unit test of the flag check passes `STRICT_ALL_TABLES` alone and fails a mode with neither flag; a refused source is checked again on its next operation.
A42. [test, high] Listed for every MySQL server and asserting only where the server reports `lower_case_table_names` other than 0 (the Windows dispatch's and the dev host's probe container): a second `EnsureCreatedAsync` returns false and runs no DDL for a model whose table names hold capitals.
A43. [test, high] On MySQL, inside a user transaction at the default `REPEATABLE READ`, `ReloadAsync` after a concurrency conflict returns the transaction's snapshot and the next save fails again; begun at `READ COMMITTED`, the reload sees the other session's row and the save succeeds.
A44. [test, neg, high] A guard fails when a string literal in a provider-neutral file of `src/Darkraise/Data` names a database product (the job store's pinned log line excepted).
A45. [test, neg, high] `BehaviourIsolationTests` fails on a row under `Behaviour/Orm` or `Behaviour/MySql` that runs `SET GLOBAL`, `SET PERSIST`, `CREATE USER` or a `CREATE DATABASE` outside its scope, and on a `drt_` database left after a run.
A46. [test, high] Two concurrent `EnsureCreatedAsync` calls for one model in two different MySQL databases do not wait on each other's schema lock.

## Riskiest assumption

Every SQL shape the translator and the save path produce has a form MySQL 8.4 and 9.7 accept with C#'s results, so
the neutral suite can pass on MySQL without a per-row exception.

Evidence (2026-12-10, `tools/data/servers.py up --project drprobe mysql-8.4 mysql-9.7`, servers 8.4.13 and 9.7.4,
hand-written SQL through the `mysql` client as root in a throwaway database; the script was not kept, its results
were):

- 01 `INSERT INTO e () VALUES ()` inserts a default row and `LAST_INSERT_ID()` returns its key.
- 02, 03, 04 a keyed `UPDATE t AS a INNER JOIN (SELECT … FROM t …) AS s ON … SET a.V = …` over the target table
  itself succeeds with and without `LIMIT` in the source and with and without `NO_MERGE`: no error 1093.
- 05 `IN (SELECT … LIMIT 2)` fails with 1235; 06 the same subquery inside a derived table works. The translator emits
  no `IN (subquery)` (`src/Darkraise/Data/Query/QueryTranslator.Subqueries.cs`: sequences reduce to `EXISTS` or a
  scalar subquery).
- 07 `INTERSECT` and `EXCEPT` over parenthesised operands with `ORDER BY … LIMIT` succeed.
- 08 a prepared `… IN (?, ?, ?, ?) ORDER BY Id LIMIT ? OFFSET ?` with a repeated value succeeds.
- 09 `ORDER BY V` puts NULL first and `ORDER BY V DESC` last, C#'s order.
- 10 result types: a comparison and `<=>` are `int`; `COALESCE(SUM(int), 0)` is `decimal(32,0)` and its
  `CAST(… AS SIGNED)` `bigint`; `AVG(CAST(x AS DOUBLE))` `double`; `7 DIV 2` `int`; `7/2` `decimal(5,4)`;
  `CAST(… AS DECIMAL(65,30))`, `CAST(… AS DATETIME(6))` and `CAST(DATE(…) AS DATETIME(6))` as named.
- 11-13 single-table `UPDATE t AS a` and `DELETE FROM t AS a`, and the keyed `DELETE a FROM t AS a INNER JOIN (…)`
  with and without a hint, succeed.
- 14 `DROP TABLE IF EXISTS parent, child` with a foreign key between them succeeds.
- 15 `GET_LOCK`, `IS_USED_LOCK`, `RELEASE_LOCK` behave as §3.8 needs.
- 16 `ROW_NUMBER() OVER (ORDER BY …)` in a derived table and a correlated scalar subquery with `LIMIT 1` succeed.
- 17 the database default is `utf8mb4_0900_ai_ci` (`'bob' = 'BOB'` and `'bob' = 'böb'` true, `COLLATE
  utf8mb4_0900_bin` false), the isolation `REPEATABLE-READ`, and `sql_mode` includes `ONLY_FULL_GROUP_BY` (8.4).
- 18 `IF(Ver = 4294967295, 0, Ver + 1)` wraps an `int unsigned` to 0.

Still unverified — the plan's first server task verifies it: grouped selects with `HAVING`, grouped subqueries and
per-group elements under `ONLY_FULL_GROUP_BY`, collection projections and split-query includes, and the date-part
forms, each as a MySQL probe row (as PostgreSQL's `GroupingProbes`) on both versions, before the neutral suite is
moved. The same task also probes, each with its fallback if MySQL refuses:

- a group key, a `DISTINCT` ordering and a `HAVING` that hold a captured value (per-occurrence placeholders, §3.5;
  fallback: project the key in a derived table and group by its column);
- a derived table whose select list holds two columns of one name (MySQL error 1060; PostgreSQL accepts it;
  fallback: the writer aliases duplicate names in a derived table);
- every paging form the translator writes, since MySQL's `LIMIT` takes only a literal or a placeholder and refuses a
  negative value (`Querying.Negative_paging` is a candidate neutral row; fallback: refuse before any I/O);
- `DateTime.MinValue`, `DateOnly.MinValue` and their maxima, outside MySQL's documented range of year 1000 to 9999
  (fallback: the porting guide names the range and the binder refuses a value outside it before any I/O);
- an integer division by zero, which returns NULL where PostgreSQL fails (the porting guide names it);
- the left-to-right `UPDATE` assignment rule of §3.7, on both versions: a chain, a chain whose reader reads through a
  correlated subquery, and a self-read (fallback: the direct form refuses every cross-read, as the keyed form does);
- a bulk setter or filter whose subquery reads the target table (error 1093 expected; the porting guide names it);
- `REGEXP_REPLACE` for `Trim()` on the seed's tab, line feed and U+3000, under `utf8mb4_0900_bin` (§3.4);
- the result scale of a decimal division and a decimal `AVG` over `decimal(65,28)` (§3.3);
- a parameter-to-parameter string comparison and a `CAST … AS CHAR` compared with a column, on the binary scope and on
  a `utf8mb4_general_ci` database (§3.12).

The task also starts, by hand on the dev host, one MySQL 8.4 container initialised with `--lower-case-table-names=1`
(the value is accepted on Linux and fixed at initialisation) and runs the probe rows against it, and the neutral suite
runs against it once after the move, so a case failure is not first seen in the Windows dispatch. A form MySQL refuses
with no fallback stated here stops the plan for a ruling.

## Critic findings

Architecture critic (`dforge:judge-opus`, 2026-12-10): 0 Blocker, 4 High, 7 Medium, 2 Nit; report
`.dforge/critic-2026-12-10-data-mysql-provider-design-report.md`.

- [High] `sql_mode` never checked: fixed — §3.2 Server settings, ruling 15, A41.
- [High] Job store on MySQL rests on the contract rows alone, with PostgreSQL SQLSTATEs and READ COMMITTED: fixed —
  §3.11 lists the store's own rows for MySQL and changes its error-code checks and README, ruling 14, A31.
- [High] Non-transactional `EnsureCreatedAsync` stuck after a broken connection: answered — the design keeps
  PostgreSQL's refusal of a partial set (resuming cannot tell an interrupted creation from another application's
  tables), and makes it recoverable: a failed cleanup rethrows the original error and logs the tables left, and the
  refusal's message holds the exact `DROP TABLE IF EXISTS` text (§3.8, A25).
- [High] `lower_case_table_names` ignored: fixed — §3.2 reads it, §3.8 matches by it, §3.13 initialises Windows at
  1, A42.
- [Medium] `GET_LOCK` outcomes and timeout mapping: fixed — §3.8, A24.
- [Medium] Foreign-key collation mismatch and index byte limit reach DDL: fixed — §3.3, A7.
- [Medium] `varchar(255)` not in the porting list: fixed — §3.14, A37.
- [Medium] Padding bound only for one list: fixed — §3.5 states the per-shape cache bound and the multi-list case,
  A18.
- [Medium] Row-version insert and post-commit application unstated: fixed — §3.6, A15, A17.
- [Medium] Default SQL needs parentheses on `TEXT`/`BLOB`/`JSON`: fixed — §3.4's column-default hook, A14.
- [Medium] Lone insert with read-back is two statements: fixed — §3.6 runs the pair as one batch in the save's
  transaction, A14.
- [Nit] Widening the driver's `Boolean` getter hides `bool`-over-`int` mismatches: kept — a provider-only read path
  would need a cast MySQL lacks (no `CAST … AS TINYINT`); §3.10 names the effect in the driver README.
- [Nit] A35 carries an open question: settled at the spec review (decision 16, MySQL 8.4 only).

## Review rulings

Fable spec review round 1 (`dforge:judge-fable`, 2026-12-10): 48 rulings, 2 undecided, open 1 Blocker and 0 High;
report `.dforge/spec-review-2026-12-10-data-mysql-provider-design-1-report.md`. Every ruling is applied in the
sections named.

- [Blocker] Bulk-update setter order: MySQL assigns left to right (multi-table: no order) — the direct form orders
  setters so a read of X precedes the assignment of X, a cycle and a keyed cross-read are refused before any I/O
  naming both columns, the row version is last; §3.7, A23, porting guide.
- Critic High 1 (`sql_mode`) holds — only a passing check is cached; the README names the check's blind spots; §3.2.
- [Medium] A41 changed no global: a one-connection source with a session `sql_mode=''`, plus a unit test of the flags.
- [Medium] `Use Affected Rows` is refused by both `UseMySql` overloads; §3.2, A40.
- Critic High 2 (job store) holds — single-statement writes by key are safe at REPEATABLE READ; the README's
  serialization-failure sentence is PostgreSQL's, MySQL's names deadlock 1213 as transient; §3.11.
- [Medium] The unique-violation check is SQLSTATE `23000` and error 1062 together; a neutral classification is out of
  scope (§2).
- [Medium] Job ids compare under the database collation on MySQL; README and a MySQL row pin it; shape frozen; §3.11.
- [Medium] Four store rows stay PostgreSQL-only with reasons; MySQL adds a golden DDL row and an `EXPLAIN` row; §3.11,
  A31.
- Critic High 3 (non-transactional DDL) holds — cleanup has no cancellation token, a created schema is not dropped, a
  failed cleanup is not replayed; §3.8.
- [Medium] A25 tests the failed cleanup with a user lacking `DROP`, and the partial set with hand-written DDL.
- Critic High 4 (`lower_case_table_names`) holds — `OrdinalIgnoreCase`, a unit test for 0, 1, 2; A42 listed on every
  MySQL server; §3.8.
- [Medium] A dev-host MySQL 8.4 container at `lower_case_table_names=1` runs the probes and the moved suite once;
  Riskiest assumption.
- [Medium] `Decimal` is `decimal(65,28)` as store, written, read and cast type; computed decimals are cast; §3.3, §3.4,
  A21.
- [Medium] `Trim()` is `REGEXP_REPLACE` with C#'s set; the "two or more characters" clause is removed; §3.4, A30.
- [Medium] Per-occurrence placeholders and `ONLY_FULL_GROUP_BY`: probed, with a derived-table fallback; §3.5.
- [Medium] Probes added: duplicate column names in a derived table, paging forms, `DateTime` and `DateOnly` extremes,
  integer division by zero; Riskiest assumption (the fallbacks are this session's, stated there).
- [Medium] Connection collation `utf8mb4_0900_ai_ci` affects column-less comparisons: probed and documented, the
  dialect changed only if a neutral row fails; §3.12.
- [Medium] Grants on `drt_` databases and `darkraise_sample` in both init scripts and `native-up`; §3.12.
- [Medium] `BehaviourIsolationTests` covers the new folders and MySQL's server-wide statements; §3.12, A45.
- [Medium] `ServerScope` exposes a source, a second source, a read helper; SQL-text rows hold per-provider texts or
  split; no provider-name API; §3.12.
- [Medium] Neutral rows register through one helper over the compiled providers; names stay unique; A2 compares name
  sets; §3.12.
- [Medium] A4 is proven by equal command-text captures around the hook refactor, which lands first; §3.4.
- [Medium] Provider-neutral messages naming PostgreSQL are listed and guarded; §3.1, A44.
- [Medium] `ContextLog.cs` reads the driver's connection state for a broken session; §3.1, A38.
- [Medium] A foreign-key column without a collation takes its principal's; only two differing collations fail; §3.3,
  A7, A8.
- [Medium] The 3,072-byte key check is removed (out of scope, §2); the porting guide names the limit; §3.3, A7.
- [Medium] `HasMaxLength` above 16,383 characters or 65,535 bytes maps to `longtext` or `longblob`; §3.3, A6.
- [Medium] Unsigned store types accepted through the signed getter, arithmetic cast to `SIGNED`; §3.3, A11.
- [Medium] Raw `DATETIME` reads are `Utc`; a raw `TIMESTAMP` read is settled by the plan from `RowReader`; §3.9, A29.
- [Medium] REPEATABLE READ reload inside a user transaction is stale: porting guide and a MySQL row; §3.6, A43.
- [Medium] The porting list gains the differences this design creates; §3.14, A37.
- [Medium] The schema lock's name includes `DATABASE()`; §3.8, A46.
- [Nit] Locks per schema then tables, `RELEASE_ALL_LOCKS()`, a post-DDL failure classified as a lone statement; §3.8.
- [Nit] `ManageDatabase` reported through the provider's own member; `ClearIdle()` before the drop; §3.2, §3.8.
- [Nit] Padding that alone passes 65,535 writes the exact length; `Contains` in `ExecuteDeleteAsync`; §3.5, A18.
- [Nit] Row version: insert writes the property's value, delete has no `SET`, `HasColumnName` accepted; §3.3, §3.6,
  A12, A7.
- [Nit] An array-valued raw SQL hole is refused naming `IN (?, …)`; §3.9, A29.
- [Nit] `citext`'s counterpart is `utf8mb4_0900_as_ci`; §3.12.
- [Nit] Windows `mysqld`: `--no-defaults`, `--mysqlx=OFF`, a recorded PID, the Linux image's patch version, the
  SHA-256 deciding; §3.13.
- [Nit] The sample's leftover-database check on MySQL is `servers.py`'s; §3.13.
- [Nit] The four `--minimum-expected-tests` values stay exact counts, `13` raised only with new server-less checks;
  §3.12.
- Stands: §3.11's isolation claim, proven by the three named concurrency rows on both MySQL versions.
- Stands: decision 12 (the `Boolean` getter reads any integer).
- Stands: decisions 9, 10 and 13.
- Stands: §3.4's precedence hook, required (`a = b LIKE c`); one level for comparison, `IS`, `LIKE`, `IN`; a unit
  test per pair.
- Stands: §3.13's map check and NativeAOT proof, as long as no provider-neutral type names a provider type.
- Stands: §3.13's benchmarks, recorded and not gated; the dispatch runs after the push, so a stop arrives at the end.
- Acceptance ratings: A35 is the only row below `high`, asked at the spec review; A37 stays `[demo]`.

Fable spec review round 2 (2026-12-10), on the Blocker alone: 12 rulings, 0 undecided, open 0 Blocker and 0 High;
report `.dforge/spec-review-2026-12-10-data-mysql-provider-design-2-report.md`. All applied in §3.7, A23, the
Riskiest assumption and §3.14.

- Blocker closed: the order's direction and the cycle refusal stand; one assigner per column is already guaranteed.
- [Medium] A self-read is never a dependency, in either form (`JobStatements`' `HeartbeatAt` would otherwise be refused).
- Stands: refusing the keyed cross-read is necessary (no multi-table order) and sufficient; carrying old values
  through `s` is ruled out by the bulk design's decision 8.
- [Medium] A read is defined on the SQL tree after rebinding, outer references in subqueries included, `s` columns
  excluded.
- [Medium] The bump setter takes part in the rule; a keyed read of the row version is refused; the "database writes"
  message takes the provider's wording.
- Stands: no existing caller is refused; round 1's claim that no row cross-reads was wrong
  (`BulkStatements.Direct_forms` reads `Region` before assigning it, reader first, so its text is unchanged).
- [Medium] A23 writes the chain assigner first, runs as one neutral row, adds accepted self-reads, and proves the
  refusals with offline dialect tests.
- [Nit] Deterministic order: the earliest setter whose column no unwritten setter reads.
- [Nit] The left-to-right probe covers a chain, a subquery reader and a self-read, with a refuse-all fallback.
- [Nit] The message names the assigned and the read property; the porting guide gives each refusal's remedy; a refusal
  is never cached.
- [Medium] A subquery over the target table is MySQL error 1093: probed and named in the porting guide.
- Stands: implementable as one dialect hook over `UpdateExpression.Setters` in `BulkExecutor.Prepare`, identity on
  PostgreSQL.
