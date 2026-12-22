# Darkraise.Data

The data module: an object-relational mapper with its own database drivers, in the core library, with no package reference and no native import. Today it holds the driver contract (`Darkraise.Data.Drivers`), the PostgreSQL, MySQL and SQL Server drivers (`Darkraise.Data.Drivers.Postgres`, `.MySql`, `.SqlServer`), and the entity model: the context, sets and options (`Darkraise.Data`), the runtime model and its builders (`Darkraise.Data.Metadata`, `.Metadata.Builders`), store-type mapping and the SQL tree (`Darkraise.Data.Sql`), LINQ queries (`Darkraise.Data.Query`, and the asynchronous extensions in `Darkraise.Data`) and the PostgreSQL, MySQL and SQL Server providers (`Darkraise.Data.Providers`, `.Providers.Postgres`, `.MySql`, `.SqlServer`), and an internal storage engine for SQLite files (`Darkraise.Data.Drivers.Sqlite`), which nothing public reaches yet; every public type carries `[Experimental("DRDATA001")]`, so a consumer adds `DRDATA001` to its `NoWarn`.

Porting from EF Core: [`PORTING.md`](PORTING.md) is the guide, with the steps for an EF Core 10 app on Npgsql, the behaviour that differs, and every member of the everyday EF Core types mapped to its counterpart here. [`samples/Darkraise.Data.Sample`](../../../samples/Darkraise.Data.Sample) is a complete NativeAOT app that uses the public API through `AddDbContext` and checks itself against PostgreSQL.

The Jobs module's database store (`DatabaseJobStorage`) is built on this module's public API and documented in [`src/Darkraise/Jobs/Storage/Database/README.md`](../Jobs/Storage/Database/README.md).

## Layers

Everything is under `src/Darkraise/Data`, namespace by folder:

| Namespace | Holds | May reference, besides the BCL |
|---|---|---|
| `Darkraise.Data.Drivers` | the public driver contract (§3.2), `ScalarKind`, limits, the exception family, the connection pool | `Darkraise.Logging` |
| `Darkraise.Data.Drivers.Postgres`, `.MySql`, `.SqlServer`, `.Sqlite` | one driver each: protocol, authentication, TLS, value codecs | `Drivers` |
| `Darkraise.Data.Sql` | the SQL tree (queries, statements and DDL operations), the abstract `SqlDialect` and type mapping, and the generators that turn a tree into SQL and DDL text through a dialect | `Drivers` |
| `Darkraise.Data.Metadata`, `.Metadata.Builders` | the runtime model, the typed accessors, `EntityTypeBuilder<T>`, `PropertyBuilder<T>` | `Drivers` |
| `Darkraise.Data.ChangeTracking` | `EntityEntry`, the identity map, snapshots | `Metadata` |
| `Darkraise.Data.Query` | LINQ translation, parameter extraction, the SQL cache, row shapers | `Metadata`, `Sql`, `Drivers`, `ChangeTracking` |
| `Darkraise.Data.Providers` | the abstract provider the context talks to: it hands out a source, a `SqlDialect` and a type mapping, and implements none of them | `Drivers`, `Sql`, `Metadata`, `Query` |
| `Darkraise.Data.Providers.Postgres`, `.MySql`, `.SqlServer`, `.Sqlite` | one provider each: its `SqlDialect` subclass, its type mapping, its shared sources (§3.14) | `Providers` and what it may reference; its own driver |
| `Darkraise.Data` | `DbContext`, `DbSet<T>`, `DbContextOptions`, `ModelBuilder`, `DatabaseFacade`, `DataRegistration`, the async query extensions | every row above except the four driver and four provider namespaces; `Darkraise.DependencyInjection`, `Darkraise.Logging` |
| `Darkraise.Data.Migrations` | D7 | fixed by its epic |

The section numbers are those of the design named at the end of this file. The rules the table implies:

- A namespace references only what its row lists (and itself), and a row's list includes whatever the namespaces it lists may themselves reference: a driver may log, and `ChangeTracking` may use `ScalarKind`. In particular a driver or provider never references another driver or provider, and nothing below `Darkraise.Data` references it.
- The model is turned into DDL operations in `Darkraise.Data` (`DatabaseFacade`) and in `Migrations`; `Sql` turns operations into text and never sees a model.
- `Darkraise.Data` never references a driver or provider namespace. The one exception is the type that holds a provider's `Use<Provider>(...)` extension: it is declared in namespace `Darkraise.Data` (so ported code needs no extra `using`), lives in the provider's folder, is named `<Provider>DbContextOptionsExtensions`, references no provider or driver namespace but its own, and is the only code that mentions that provider. An application that calls one `Use…` method therefore reaches one provider, and the others are unreachable and trimmed. No type enumerates providers: no provider enum, no connection-string scheme switch.
- The module references nothing else in core: not `Darkraise.DataProvider`, `Darkraise.Entities` or `Darkraise.Business`.
- Type names follow EF Core's (`DbContext`, `DbSet<T>`, `ModelBuilder`, `EntityEntry`, `EntityTypeBuilder<T>`) and so do their namespaces' last segments (`ChangeTracking`, `Metadata.Builders`), so that porting is mostly replacing `Microsoft.EntityFrameworkCore` with `Darkraise.Data`.
- Every public type of the module carries `[Experimental("DRDATA001")]` until the release that removes it.

Two decisions the guard tests add to the table:

- A sub-namespace takes its parent's row: `Darkraise.Data.Metadata.Builders`, and any deeper namespace, is checked as `Metadata`.
- `Migrations` has an empty row until its epic fixes it: it may reference no other row and no namespace outside the module, so that epic has to edit the table.

## How entity types reach the module

Nothing in the module turns a runtime `Type` into generic code: no `MakeGenericType`, no `MakeGenericMethod`, no `Activator.CreateInstance(Type)`. Every entity type arrives through a generic call the application wrote:

- `DbSet<T>`, `DbContext.Set<T>()`, `ModelBuilder.Entity<T>()`, `FromSql<T>` and `SqlQuery<T>` annotate `T` with `DynamicallyAccessedMembers(PublicProperties | PublicParameterlessConstructor)`; that is all the trimmer is told about an entity.
- Application code that passes its own type parameter to one of those calls puts the same annotation on that parameter, or its publish reports IL2091.
- A context receives `DbContextOptions<TContext>`; when its model is built, each public `DbSet<…>` property is read once through `PropertyInfo.GetValue`. The module's only other reflection invokes are the query shapers' calls of the constructor and setters a projection's tree names (`ConstructorInvoker.Invoke`, `MethodInvoker.Invoke`), and the read of a captured variable's closure field (`FieldInfo.GetValue`) each time a query's values are evaluated; the guard scan (G3) does not cover `FieldInfo.GetValue`.
- A set belongs to one context: `Set<T>()` creates it on the first call and returns the same object afterwards, and constructing a context runs no reflection.
- A context built without `DbContextOptions<TContext>` has no property discovery: its entity types are those `OnModelCreating` names.
- The model is built once per context type and provider, from conventions, data annotations and `OnModelCreating`; model reflection runs then and never per context.
- A projected type is reached only through the query's expression tree, and the trimmer keeps only what that tree references.
- `decimal`'s operators are rooted with `[DynamicDependency(PublicMethods, typeof(decimal))]` on the query provider's constructor.
- Suppressions: none. A later epic that needs one adds it to the table below and to the guard test's list in one change.

## Guard rules

| Rule | Requirement | Enforced by |
|---|---|---|
| G1. No reference to `System.Reflection.Emit`, `Type.MakeGenericType`, `MethodInfo.MakeGenericMethod`, `Activator.CreateInstance(Type, …)` or `Type.GetType(string, …)` | R2 | `tests/Darkraise.Tests/Data/Guards` |
| G2. `LambdaExpression.Compile` and `Expression<T>.Compile` only from `Darkraise.Data.Query.ParameterEvaluator` | §3.6 | `tests/Darkraise.Tests/Data/Guards` |
| G3. `PropertyInfo.GetValue`/`SetValue`, `FieldInfo.SetValue`, `MethodBase.Invoke`, `ConstructorInfo.Invoke`, `ConstructorInvoker.Invoke`, `MethodInvoker.Invoke`, `Delegate.DynamicInvoke` and `Type.InvokeMember` only from the types on a list in the test, each with its reason; the list starts empty and a later epic's spec adds to it | R2 | `tests/Darkraise.Tests/Data/Guards` |
| G4. `UnconditionalSuppressMessage` only on the members on a list in the test, which starts empty | R2 | `tests/Darkraise.Tests/Data/Guards` |
| G5. The layer table above, including its one exception, in every position metadata can hold a type: base type, implemented interface, field, property and event type, method signature, local variable, generic argument and constraint, catch clause, the member and type tokens of a method body, and custom attributes (the attribute's type, its `typeof` arguments, and any string argument that starts with `Darkraise.Data.`, which is how `DynamicDependency` names a type) | R1 | `tests/Darkraise.Tests/Data/Guards` |
| G6. Every top-level public type carries `[Experimental("DRDATA001")]`; a public nested type is covered by its declaring type's | §3.1 | `tests/Darkraise.Tests/Data/Guards` |
| G7. `Darkraise.dll` references only assemblies of the .NET shared framework: those whose file is in the directory of `typeof(object).Assembly.Location` in the framework-dependent test process | R1 | `tests/Darkraise.Tests/Data/Guards` |
| G8. Every `.cs` file under `src/Darkraise/Data` declares exactly one file-scoped namespace, `Darkraise.Data` or one that starts with `Darkraise.Data.` | R1, R2 | `tests/Darkraise.Tests/Data/Guards` |

`ModuleGuardTests.DataModule_HasNoViolation` runs rules G1 to G6 over `Darkraise.dll`, and `ModuleGuardTests.Core_ReferencesOnlyTheSharedFramework` runs G7. A reference is attributed to its outermost declaring type, because lambdas, async methods and iterators compile into nested types. `NamespaceGuardTests.DataFolder_DeclaresOnlyDataNamespaces` runs G8 over the source files, so no type in the folder escapes the namespace-selected rules G1 to G6.

The three allow lists are edited in one place, `GuardRules.Production` in `tests/Darkraise.Tests/Data/Guards/GuardRules.cs`, and each entry carries its reason:

- `CompileAllowed` (G2), keyed by a type's full name. It holds `Darkraise.Data.Query.ParameterEvaluator`.
- `InvokeAllowed` (G3), keyed by a type's full name. It holds `Darkraise.Data.SetDiscovery`, which reads each public `DbSet<…>` property of a context once per model built, and the query shapers: `Darkraise.Data.Query.NewShaper`1`, which builds record, constructor, anonymous and initializer projections through the constructor the query tree names (`ConstructorInvoker.Invoke`), and `Darkraise.Data.Query.InvokerBinding`, which sets a nested initializer's properties and a nullable enum property (`MethodInvoker.Invoke`).
- `SuppressAllowed` (G4), keyed by `<type's full name>.<member name>`, or by the type's full name for an attribute on the type. It is empty. An entry excuses every overload of that member name, a type's entry also covers the attribute on its nested types, and an assembly- or module-level suppression that names nothing or something under `Darkraise.Data` is keyed by its `Target` string.

## PostgreSQL driver

`PostgresSource` is built from `PostgresSourceOptions`, from an Npgsql-style keyword string (`Host=db;Username=app;Password=…;SSL Mode=VerifyFull`) or from a libpq URI (`postgresql://app:…@db:5432/shop?sslmode=verify-full`). It pools its connections; disposing the source closes them. Parameters are positional (`$1`, `$2`, …) and binary; `Command.Timeout` overrides `Command Timeout` (30 s), and `TimeSpan.Zero` means none.

```csharp
await using var source = new PostgresSource(options);
DatabaseConnection connection = await source.OpenConnectionAsync(cancellation);
await using (connection)
{
    await connection
        .CreateCommand("CREATE TEMP TABLE drt_notes (id int PRIMARY KEY, body text)")
        .ExecuteAsync(cancellation);

    DatabaseCommand insert = connection.CreateCommand("INSERT INTO drt_notes VALUES ($1, $2), ($3, $4)");
    insert.Parameters.Add(1);
    insert.Parameters.Add("first");
    insert.Parameters.Add(2);
    insert.Parameters.Add("second");
    inserted = await insert.ExecuteAsync(cancellation);

    DatabaseCommand select = connection.CreateCommand("SELECT id, body FROM drt_notes WHERE id = ANY($1) ORDER BY id");
    select.Parameters.AddArray<int>([1, 2]);
    RowReader reader = await select.ExecuteReaderAsync(cancellation);
    await using (reader)
    {
        while (await reader.ReadAsync(cancellation))
            notes.Add($"{reader.GetInt32(0)}: {reader.GetString(1)}");
    }

    try
    {
        await connection.CreateCommand("SELECT * FROM drt_missing").ExecuteAsync(cancellation);
    }
    catch (DatabaseServerException error)
    {
        // error.Message: "The server reported 42P01 (undefined_table), severity ERROR."
        // error.MessageText: the server's own text, "relation \"drt_missing\" does not exist".
        missing = error;
    }
}
```

**TLS.** The default mode is `Require`: TLS or fail, with the chain and the host name validated against the system trust store, or against the PEM file of `Root Certificate`, which then replaces the store. `VerifyFull` validates the same, `VerifyCA` the chain only, `Prefer` uses TLS when the server accepts it (validated) and plaintext when it refuses, `Disable` never asks. `Trust Server Certificate=true` turns validation off, and together with `VerifyCA` or `VerifyFull` it throws `ArgumentException`. Certificate revocation is not checked. A cleartext password is sent only over TLS.

**Who chooses the password method.** With `Disable`, `Prefer` or `Trust Server Certificate=true`, whoever answers the connection chooses how the password is asked for, and the driver answers what it is asked: a cleartext password goes to any TLS endpoint when validation is off, an MD5 digest is sent without TLS, and a SCRAM exchange can be relayed to the real server or its proof guessed offline. `Require` (or `VerifyCA`, `VerifyFull`) with a validated certificate avoids all three. The driver has no `Require Auth` or `Channel Binding` keyword yet to refuse a weaker method or bind the exchange to the TLS channel.

**Limits.** Everything the server declares is checked against `DatabaseLimits` (on `PostgresSourceOptions.Limits`) before the allocation or work it sizes; a violation throws `DatabaseProtocolException` (an iteration count `DatabaseConnectionException`), names the property, and the connection is evicted.

| Limit | Default | Bounds |
|---|---|---|
| `MaxMessageBytes` | 65 MiB | one message from the server |
| `MaxRowBytes` | 65 MiB | one data row; the default leaves room for a field at its cap |
| `MaxFieldBytes` | 64 MiB | one field value |
| `MaxColumns` | 1,664 | the columns of a row description (the server's own limit) |
| `MaxArrayLength` | 10,000,000 | the elements of an array parameter (`ArgumentException` before any I/O) |
| `MaxDrainBytes` | 16 MiB | what returning a connection reads to finish an unread result before it sends a cancel |
| `MaxScramIterations` | 100,000 | the server's SCRAM iteration count (PostgreSQL uses 4,096); a server whose `scram_iterations` is higher needs it raised |

Two bounds are fixed protocol bounds, not `DatabaseLimits` properties: until the first ReadyForQuery every message from the server is held to `MessageReader.MaxStartupMessageBytes`, 64 KiB, and the ParameterStatus names and values a connection keeps to `PostgresConnection.MaxServerParameterBytes`, 256 KiB in UTF-8 (besides the 1,024 distinct names `MaxServerParameters` allows). Either violation throws `DatabaseProtocolException` and fails the open, or breaks the connection after it.

Worst-case read-buffer memory of one source is `Maximum Pool Size` × `MaxRowBytes`: 100 × 65 MiB, about 6.3 GiB, at the defaults. Lower `MaxRowBytes` (and the field and message caps with it) where rows are known to be small. Each cap is checked on its own, so a `MaxRowBytes` below `MaxFieldBytes` bounds a field by the row cap.

**Logging.** The `Executing` Debug line escapes the SQL, and under `Log Parameters` each text parameter value: `\`, CR, LF and TAB are written as `\\`, `\r`, `\n` and `\t`, every other control character, U+2028, U+2029, the bidirectional controls U+061C, U+200E, U+200F, U+202A-U+202E and U+2066-U+2069, and the zero-width U+200B-U+200D, U+2060 and U+FEFF as `\uXXXX`, and a value's `'` is doubled inside its quotes (the SQL's quotes stay as written), so neither can start a forged line or reorder what a reader sees. The SQL is capped at 4,096 characters and a text value at 256, each followed by `…(+N chars)` with the number of characters left out; a cut never splits a surrogate pair.

**Errors.** A server error is a `DatabaseServerException` with `SqlState`, `Severity`, `MessageText`, `Detail`, `Hint`, `Position`, the schema, table, column and constraint names and, in a batch, `StatementIndex`. By default (`Include Error Detail=false`) `Message` holds only the SQLSTATE, its condition name, the severity and those names, because the server's text can quote a parameter or row value: "relation does not exist" reads as `42P01 (undefined_table)`, and `MessageText` holds the server's text, except for SQLSTATE class 22 (data exceptions), where it is null; `Detail` and `Hint` are null. `Include Error Detail=true` fills them all and appends the text to `Message`. `IsTransient` is true only when the work was not applied and the cause can clear by itself (a socket-level connect failure, a pool timeout, a write that failed before the command was sent, 40001, 40P01, and at connect 53300, 57P01, 57P03); `OutcomeUnknown` is true when the connection broke after the command was written, so the work may have run.

**Readers.** Dispose a reader before its connection. Once every result was read to its end, the reader's `DisposeAsync` throws the server error that failed the end of its statements (a deferred constraint, a serialization failure at commit; their writes were rolled back). A reader still open when its connection is disposed or returned to the pool does not throw it: the error is only logged, as the Warning `The statements' implicit transaction was rolled back when the reader was disposed with its connection: <SQLSTATE> (<condition>).`, and a pooled connection is kept (an unpooled one closes after it). Without a `Logger` nothing reports that loss, so dispose the reader first wherever its writes matter. A reader that had not read every result is drained on a return to the pool and abandoned to the `Terminate` of an unpooled connection's dispose, as is any reader there when `Cancellation Timeout` is zero. Inside `await using`, an error the reader's `DisposeAsync` rethrows replaces an exception the block threw; calling `NextResultAsync` until it returns false raises it inside the block instead.

**Pooling and state.** A rented connection is reset before its next use, not when it returns: the next command is preceded, in the same write, by `SET SESSION AUTHORIZATION DEFAULT; RESET ALL; CLOSE ALL; UNLISTEN *; SELECT pg_advisory_unlock_all(); DISCARD SEQUENCES; DISCARD TEMP`. As in Npgsql, an idle connection therefore keeps what its last session left (session advisory locks, temporary tables, a changed role) until its next use or its close. A reset that fails breaks the connection, and the command that travelled with it fails with `DatabaseConnectionException`, `OutcomeUnknown` true: the server may still have run that command, and committed it under autocommit, with the previous renter's role and settings, since the reset is not a separate round trip. `No Reset On Close=true` skips the reset. Prepared statements survive it.

**Cancellation.** A command timeout or a cancelled token sends a `CancelRequest` on a second connection. Inside an explicit transaction a cancel that lands aborts the transaction, so the next command in it fails with SQLSTATE 25P02 (`in_failed_sql_transaction`) until the transaction is rolled back. A transaction whose `BEGIN` failed or was cancelled, or which a statement such as `COMMIT` ended, is no longer open on the server: it refuses every command with `InvalidOperationException`, writing nothing, until `RollbackAsync`.

**Prepared statements.** A statement run `Auto Prepare Min Usages` times (default 2) is prepared on its connection, up to `Max Auto Prepare` (default 64) per connection, least recently used closed first. Npgsql's defaults are 0 and 5: Npgsql prepares nothing automatically unless asked. Set `Max Auto Prepare=0` behind a transaction-pooling proxy such as PgBouncer in transaction mode, where a prepared statement does not follow the client from one server connection to the next.

**Connection strings.** Keywords and their aliases are Npgsql 10.0's, matched case-insensitively with spaces ignored; the driver has no keyword of its own. A keyword Npgsql has that the driver does not support (`Multiplexing`, `Load Balance Hosts`, a host list, `Kerberos Service Name`, …) or one nobody has throws `ArgumentException` naming it; so does a `Host` starting with `/` or `@` (no Unix-domain sockets). A URI's query takes `sslmode`, `sslrootcert`, `application_name` and `connect_timeout`. No message quotes the string, the URI or a value, and `ToString` prints `Password=***`. The driver reads no environment variable and no password file.

**Password normalisation.** SCRAM asks for SASLprep. An ASCII password is sent as it is; a non-ASCII one is normalised to NFKC when the runtime can, and sent unchanged when it cannot (a NativeAOT app with `InvariantGlobalization`), with the Warning `The SCRAM password is not ASCII and this runtime cannot normalise it; it is sent unnormalised, which fails unless it is already in SASLprep form.` An unnormalised password authenticates only when it already equals its SASLprep form. The driver applies NFKC only, not the rest of SASLprep, so a password SASLprep would change in another way (a soft hyphen it removes, a non-ASCII space it maps to U+0020) does not authenticate yet.

## MySQL driver

`MySqlSource` (namespace `Darkraise.Data.Drivers.MySql`) is a client for MySQL 8.4 and 9.7, which are tested; other 8.x and later versions are allowed and untested, and a version below 8 or a MariaDB server is refused at connect. It is built from `MySqlSourceOptions` or from a MySqlConnector-style keyword string (`Server=db;User ID=app;Password=…;SslMode=VerifyFull`), and pools its connections; disposing the source closes them. Parameters are positional (`?`) and binary: every statement the server accepts to prepare is prepared once per connection and executed in the binary protocol; `Default Command Timeout` is 30 s, and `TimeSpan.Zero` means none. MySQL has no `RETURNING`: `RowReader.LastInsertId` reports the id of the first row an `INSERT` added, and `DatabaseServerException.ErrorNumber` carries MySQL's error number.

```csharp
await using var source = new MySqlSource(options);
DatabaseConnection connection = await source.OpenConnectionAsync(cancellation);
await using (connection)
{
    await connection
        .CreateCommand("CREATE TEMPORARY TABLE drt_notes (id INT AUTO_INCREMENT PRIMARY KEY, body TEXT)")
        .ExecuteAsync(cancellation);

    DatabaseCommand insert = connection.CreateCommand("INSERT INTO drt_notes (body) VALUES (?), (?)");
    insert.Parameters.Add("first");
    insert.Parameters.Add("second");
    RowReader inserted = await insert.ExecuteReaderAsync(cancellation);
    await using (inserted)
    {
        // The id of the first row a multi-row INSERT added, as LAST_INSERT_ID() reports it.
        firstId = inserted.LastInsertId;
    }

    DatabaseCommand select = connection.CreateCommand("SELECT id, body FROM drt_notes WHERE id >= ? ORDER BY id");
    select.Parameters.Add(firstId);
    RowReader reader = await select.ExecuteReaderAsync(cancellation);
    await using (reader)
    {
        while (await reader.ReadAsync(cancellation))
            notes.Add($"{reader.GetInt32(0)}: {reader.GetString(1)}");
    }

    try
    {
        await connection.CreateCommand("SELECT * FROM drt_missing").ExecuteAsync(cancellation);
    }
    catch (DatabaseServerException error)
    {
        // error.ErrorNumber: 1146; error.SqlState: "42S02".
        // error.Message: "1146 ER_NO_SUCH_TABLE 42S02: Table '<database>.drt_missing' doesn't exist", the
        // server's text included because 1146 is on the allowlist of texts that quote no value.
        missing = error;
    }
}
```

**TLS.** The default mode is `Required`: TLS or fail, with the chain and the host name validated against the system trust store, or against the PEM file of `SslCa`, which then replaces the store. MySqlConnector's `Required` and `Preferred` do not validate the certificate; this driver's do, so a stock server's self-signed certificate fails here until `SslCa` names its CA. `VerifyFull` validates the same, `VerifyCA` the chain only, `Preferred` uses TLS when the server offers it (validated) and plaintext when it does not, `None` never asks. `Trust Server Certificate=true` turns validation off, and together with `VerifyCA` or `VerifyFull` it throws `ArgumentException`. TLS 1.2 and 1.3 only; certificate revocation is not checked.

**Authentication.** `caching_sha2_password` and `mysql_native_password` are answered; any other plugin fails naming it, and nothing is sent for it. A full `caching_sha2_password` authentication sends the password in clear only over TLS; without TLS it encrypts it with the server's RSA key, read from `Server RSA Public Key File`, or fetched from the server when `Allow Public Key Retrieval=true` (default false, since a key fetched without TLS can be substituted). The password is sent as UTF-8, without normalisation, and is never logged.

**Limits.** Everything the server declares is checked against `DatabaseLimits` (on `MySqlSourceOptions.Limits`) before the allocation or work it sizes; a violation throws `DatabaseProtocolException` (during the login `DatabaseConnectionException`), names the property, and the connection is evicted.

| Limit | Default | Bounds |
|---|---|---|
| `MaxMessageBytes` | 65 MiB | one logical packet, continuation packets included |
| `MaxRowBytes` | 65 MiB | one row |
| `MaxFieldBytes` | 64 MiB | one field value |
| `MaxColumns` | 4,096 | the columns of a result or a prepared statement (MySQL's own limit) |
| `MaxDrainBytes` | 16 MiB | what returning a connection reads to finish an unread result before it kills the query |

The server's RSA key is bounded by two fixed bounds: its PEM text at 64 KiB and its modulus at 16,384 bits.

**Connection strings.** Keywords and their aliases are MySqlConnector's, matched case-insensitively with spaces ignored; the driver adds five of its own: `Trust Server Certificate`, `Max Auto Prepare` (64), `Include Error Detail`, `Log Parameters` and `Connection Pruning Interval` (10 s). A keyword MySqlConnector has that the driver does not support, or one nobody has, throws `ArgumentException` naming it. Ported strings often carry these, which the driver refuses: `CharSet` (the driver always uses `utf8mb4`), `Allow User Variables` (commands are never rewritten, so `@v` needs no permission), `Convert Zero DateTime` (a zero date always throws), `Treat Tiny As Boolean` (`GetBoolean` reads every integer type but `YEAR`, 0 false and any other value true, and `BIT(1)`; `GetInt16` reads `TINYINT`), and `Load Balance`, `Compress`, `Allow Load Local Infile`, `Connection Protocol`, `Pipe`, `Server SPN` and a server list. No message quotes the string or a value, and `ToString` prints `Password=***`. The driver reads no environment variable and no option file.

**Errors.** A server error is a `DatabaseServerException` with `ErrorNumber`, `SqlState` and, in a batch, `StatementIndex`. By default (`Include Error Detail=false`) `Message` holds the number, its symbol and the SQLSTATE (`1062 ER_DUP_ENTRY 23000`), followed by the server's text only for the errors whose text quotes identifiers and never a value; `Include Error Detail=true` adds the text to every message and fills `MessageText`. `IsTransient` is true for a deadlock (1213) and a lock wait timeout (1205); `OutcomeUnknown` is true when the server ended the session (1053, 4031) or the connection broke after the command was written. A server's `LOCAL INFILE` request breaks the connection: the driver never opens a file a server names.

**Values.** `GetBoolean` reads a `BIT(1)` or any integer column but `YEAR`, in both protocols, as false for 0 and true for any other value, so a boolean the server computes (`a > b`, `SUM(flag) > 0`) reads as `bool`. `DateTimeOffset` belongs in a `DATETIME` column: MySQL has no type for an offset, so a `DateTimeOffset` parameter is stored as its UTC wall clock, `GetDateTimeOffset` reads `DATETIME` with offset zero, and it refuses a `TIMESTAMP` column, which the server converts through the session `time_zone`. The text protocol writes a `FLOAT` with at most six significant digits while the binary protocol sends its four bytes, so a `FLOAT` read from a statement the server refuses to prepare (error 1295), which runs through the text protocol, can differ from the same value read through a prepared command. Zero and partial dates throw `InvalidCastException`.

**Statements after a failure.** MySQL runs every statement of a batch or a script even after one fails. Outside an explicit transaction a batch of two or more statements, and every script, runs in a transaction of the driver's own (the wrap), committed when every statement succeeded and rolled back otherwise, so it is all-or-nothing for DML. DDL commits implicitly in MySQL, so a batch or script holding DDL is not all-or-nothing: a later failure reports `OutcomeUnknown` true. The wrap's locks are held until the caller has read the results, unlike PostgreSQL's implicit transaction. Inside an explicit transaction there is no wrap: the statements after a failed one still run, where PostgreSQL aborts the whole transaction, and the caller's savepoint or rollback undoes them.

**Transactions.** A caller's `START TRANSACTION`, `BEGIN` or `COMMIT AND CHAIN` inside a driver transaction ends it ("ended by the caller") once the transaction has read or written; as its first statement it silently replaces the driver's transaction with one at the session's default isolation level, which is unsupported. An XA branch the caller prepared outlives the connection by MySQL's design; one left started makes the return's `ROLLBACK` fail, which closes the connection.

**Prepared statements.** Each connection keeps up to `Max Auto Prepare` (64) prepared statements, least recently used closed first; a parameterless statement the server refuses to prepare runs through the text protocol. Every distinct parameterless query takes a slot too, so size `Max Auto Prepare` times the pool size against the server's `max_prepared_stmt_count` (16,382 by default); on error 1461 the driver closes the older half of its cache and prepares again.

**Pooling and state.** A connection that ran anything is reset with `COM_RESET_CONNECTION` before its next use, in the same write as the next renter's first command, and its session setup runs again. The reset is not narrower because the server does not report four session changes: `SELECT @v := 1`, `HANDLER … OPEN`, the one-shot `SET TRANSACTION ISOLATION LEVEL` and `session_track_state_change=OFF`. Prepared statements therefore last one rent, and `LAST_INSERT_ID()` does not carry over to the next renter. As with PostgreSQL, an idle connection keeps what its last session left until its next use: `GET_LOCK`, `LOCK TABLES` (which blocks every other session's statements on those tables, not only code that asks for a named lock) and `LOCK INSTANCE FOR BACKUP` stay held, so release a backup lock before returning the connection. With no `Database` in the options, a renter that turns `session_track_schema` off and then changes the database leaves that database selected for the next renter. `Connection Reset=false` skips the reset. The design writes several commands in one write throughout, so the driver needs a direct server connection; proxies are untested.

## MySQL provider

`UseMySql` (namespace `Darkraise.Data`) puts a context on MySQL 8.4 or 9.7 through the MySQL driver: a connection string
(one `MySqlSource` per distinct string, shared process-wide) or a `MySqlSource` the application owns and disposes.
`m => m.ManageDatabase()` lets `EnsureCreatedAsync` and `EnsureDeletedAsync` create and drop the database itself, and
`m => m.UseQuerySplittingBehavior(…)` sets the context's default as on PostgreSQL. `Readme.Mysql_readme_provider_sample`
runs this code against every MySQL server of the behaviour suite, with `Tea` and `ShopDb` a plain entity and context
(`Name` has `HasMaxLength(64)`, `Version` is `IsRowVersion()`):

```csharp
DbContextOptions<ShopDb> options = new DbContextOptionsBuilder<ShopDb>().UseMySql(source).Options;
await using (var db = new ShopDb(options))
{
    await db.Database.EnsureCreatedAsync(cancellation); // varchar(64), decimal(65,28), datetime(6), int unsigned
    sencha = new Tea
    {
        Name = "Sencha",
        Price = 4.50m,
        AddedAt = DateTime.UtcNow,
    };
    db.Teas.Add(sencha);
    await db.SaveChangesAsync(cancellation); // Id from AUTO_INCREMENT; Version stays 0

    sencha.Price = 4.75m;
    await db.SaveChangesAsync(cancellation); // UPDATE ... SET Version = 1 WHERE ... AND Version = 0
}

await using (var db = new ShopDb(options))
{
    found = await db.Teas.AsNoTracking().Where(t => t.Price > 4m).ToListAsync(cancellation);
}
```

**Store types.** A property with no `HasColumnType` takes:

| Kind | Store type | Notes |
|---|---|---|
| `Boolean` | `tinyint(1)` | |
| `Int16`, `Int32`, `Int64` | `smallint`, `int`, `bigint` | identity: `AUTO_INCREMENT`, on a primary key's sole integer column only |
| `Single`, `Double` | `float`, `double` | |
| `Decimal` | `decimal(65,28)` | holds every `decimal`; a computed division or average with more digits than `decimal` holds reads rounded, as C#'s decimal arithmetic rounds (the driver alone refuses such a value) |
| `String` | `longtext`; `varchar(n)` with `HasMaxLength(n)` up to 16,383 | `varchar(255)` when unbounded and in a key, index or foreign key; `longtext` above 16,383 characters |
| `Bytes` | `longblob`; `varbinary(n)` with `HasMaxLength(n)` up to 65,535 | `varbinary(255)` when unbounded and in a key, index or foreign key; `longblob` above 65,535 bytes |
| `Guid` | `char(36)`; `binary(16)` when the source's `GuidFormat` is `Binary16` | the application generates a `Guid` key |
| `DateOnly` | `date` | |
| `TimeOnly`, `TimeSpan` | `time(6)` | `TimeSpan` within ±838:59:59 |
| `DateTime` | `datetime(6)` | `Kind` `Utc` only; a `timestamp` column type is refused |
| `DateTimeOffset` | `datetime(6)` | the UTC instant, read with offset zero |
| `uint` row version | `int unsigned NOT NULL DEFAULT 0` | a counter the ORM bumps on each update |

**Server settings.** On the first connection of a source the provider reads `@@SESSION.sql_mode` and
`@@lower_case_table_names` once. A `sql_mode` without `STRICT_TRANS_TABLES` or `STRICT_ALL_TABLES` makes every
operation of every context on that source throw `InvalidOperationException` naming the missing flag, before any
statement; only a passing check is cached, so a corrected server needs no restart. The check cannot see a global
`sql_mode` changed after it ran, or a session mode the application changed on a source with `Connection Reset=false`.
`lower_case_table_names` decides whether `EnsureCreatedAsync` matches existing table names case-insensitively.

**Saving.** A save is one transaction; each dependency level is one batch, and an `AUTO_INCREMENT` key comes from the
statement's own `LAST_INSERT_ID()`. Any other database-generated value is read by a `SELECT` sent in the same batch
right after its statement. The row version is written by the ORM (`Version = ?` plus `AND Version = ?`), so a write
outside the ORM that does not bump it goes undetected. Inside a user transaction a deadlock (1213) ends the
transaction: the save throws `DbUpdateException`, and the transaction refuses every command until `RollbackAsync`.

**Queries.** Every hole is a `?` placeholder in text order, a captured value used twice bound twice. A `Contains` list
is written as `IN (?, …)` padded to the next power of two with copies of its last value, so lists of any length up
to 1,024 share at most 11 statement texts in the driver's prepared-statement cache; a list whose padding would pass
65,535 placeholders is written at its exact length, and a query that still passes it is refused before any I/O.
`ExecuteUpdateAsync` orders its setters for MySQL's left-to-right assignment and refuses the forms MySQL cannot run
(PORTING.md §MySQL, Bulk setter order).

**Schema creation.** DDL is not transactional on MySQL: a failed `EnsureCreatedAsync` drops the tables it created
before rethrowing. A schema is a database, created when missing and never dropped by `EnsureDeletedAsync`. With an
unqualified table and a connection that selects no database, both operations throw `InvalidOperationException` before
any DDL. Names are limited to MySQL's 64 characters.

`src/Darkraise/Data/PORTING.md` §MySQL lists every behaviour that differs from PostgreSQL and from Pomelo.

## SQL Server driver

`SqlServerSource` (namespace `Darkraise.Data.Drivers.SqlServer`) is a TDS client for SQL Server 2022 and 2025, which are tested; 2016 and 2019 are allowed and untested, and an older version is refused at connect. It is built from `SqlServerSourceOptions` or from a SqlClient-style keyword string (`Server=db,1433;Database=app;User ID=app;Password=…`), and pools its connections; disposing the source closes them. TCP only. Parameters are named `@p0`, `@p1`, … in the order they are added, and SQL text is never rewritten; `Command Timeout` is 30 s, and `TimeSpan.Zero` means none. `DatabaseServerException.ErrorNumber` carries SQL Server's error number.

```csharp
await using var source = new SqlServerSource(options);
DatabaseConnection connection = await source.OpenConnectionAsync(cancellation);
await using (connection)
{
    // A command without parameters runs at session scope, so the #temp table outlives it.
    await connection
        .CreateCommand("CREATE TABLE #notes (id int IDENTITY PRIMARY KEY, body nvarchar(100))")
        .ExecuteAsync(cancellation);

    // Parameters are named @p0, @p1, ... in the order they are added; the statement runs in sp_executesql.
    DatabaseCommand insert = connection.CreateCommand("INSERT INTO #notes (body) VALUES (@p0), (@p1)");
    insert.Parameters.Add("first");
    insert.Parameters.Add("second");
    inserted = await insert.ExecuteAsync(cancellation);

    DatabaseCommand select = connection.CreateCommand("SELECT id, body FROM #notes WHERE id >= @p0 ORDER BY id");
    select.Parameters.Add(1);
    RowReader reader = await select.ExecuteReaderAsync(cancellation);
    await using (reader)
    {
        while (await reader.ReadAsync(cancellation))
            notes.Add($"{reader.GetInt32(0)}: {reader.GetString(1)}");
    }

    try
    {
        await connection.CreateCommand("SELECT * FROM dbo.drt_missing").ExecuteAsync(cancellation);
    }
    catch (DatabaseServerException error)
    {
        // error.ErrorNumber: 208; error.Message: "SQL Server error 208, class 16, state 1, ...: Invalid object
        // name 'dbo.drt_missing'.", the server's text included because 208 is on the allowlist.
        missing = error;
    }
}
```

**Encryption.** No login, and so no password, ever leaves without TLS. `Encrypt=Mandatory` (the default; `true`, `yes`) runs TLS inside the pre-login exchange and fails before the login when the server does not agree. `Optional` (`false`, `no`) encrypts the whole session when the server asks for it and only the login message when it does not (TDS login-only encryption, as SqlClient), and fails rather than log in without TLS when the server cannot encrypt. `Strict` is TDS 8.0: TLS first (ALPN `tds/8.0`, TLS 1.2 or 1.3), then everything under it; a server without it closes the connection during the handshake, which under `Strict` is a permanent failure (`IsTransient` false) that names the mode, though a broken network looks the same; the 2022 Linux image is such a server, so `Strict` is proved on 2025. Under every mode the certificate's chain and host name are validated, against the system trust store or the PEM file of `Root Certificate`, which then replaces the store; `HostNameInCertificate` names the host the certificate must carry when it differs from `Server`, and `ServerCertificate` names a file the certificate must equal byte for byte instead (only the file's first certificate counts, so a chain file must start with the server's own). SqlClient's `Encrypt=Optional` does not validate the certificate; this driver does, so a stock server's self-signed certificate fails here until `Root Certificate` names its CA. `TrustServerCertificate=true` turns validation off, and together with `Strict` or `ServerCertificate` it throws `ArgumentException`. Outside `Strict` the driver offers TLS 1.2 only. Certificate revocation is not checked.

**Authentication.** A SQL login sends `User ID` and `Password` (UTF-16, never logged). `Integrated Security=true` (or `SSPI`) runs Negotiate through `NegotiateAuthentication` with target `Server SPN`, by default `MSSQLSvc/<fully qualified host>:<port>`; on Linux Kerberos needs `libgssapi_krb5` and a ticket, and NTLM the `gss-ntlmssp` package. Integrated login is tested against SQL Server Express on the Windows dispatch with a local account; Kerberos against a domain is untested. A refused login is a `DatabaseConnectionException` whose inner exception is the server's error; SQL Server sends 18456 with state 1 whatever the cause, so read the server's error log to learn which part was wrong.

**Connection strings.** Keywords and their aliases are SqlClient's, matched ignoring case and spaces. The driver's own keywords are `Root Certificate`, `Cancellation Timeout` (2 s), `Connection Idle Timeout` (300 s), `Connection Pruning Interval` (10 s), `Include Error Detail` and `Log Parameters`. `Persist Security Info` is accepted and ignored; `MultipleActiveResultSets`, `MultiSubnetFailover`, `Enlist`, `ConnectRetryCount`, `Application Intent`, `Authentication` and `Column Encryption Setting` are accepted only at the values that ask for nothing the driver lacks (`false`, `false`, `false`, `0`, `ReadWrite`, `SqlPassword`, `Disabled`). Any other SqlClient keyword (`Failover Partner`, `AttachDBFilename`, `Network Library`, …) or one nobody has throws `ArgumentException` naming it; no message quotes the string or a value, and `ToString` prints `Password=***`. The driver reads no environment variable and no file other than the ones its keywords name.

**Limits.** Every size the server declares is checked before the allocation or work it sizes, against `DatabaseLimits` (on `SqlServerSourceOptions.Limits`) or a fixed cap, as the table says; a violation throws `DatabaseProtocolException` (during the login `DatabaseConnectionException`), names what was exceeded, and breaks the connection.

| Checked | Against |
|---|---|
| A packet's length | the negotiated `Packet Size` (8,000 by default, 512 to 32,768) |
| A row's fields, summed | `MaxRowBytes` |
| A field, and a `PLP` value's total | `MaxFieldBytes` |
| A result's columns | `MaxColumns` (4,096) |
| `FEATUREEXTACK` data | a fixed 64 KiB |
| `LOGINACK`, `ENVCHANGE`, `ERROR`, `INFO`, `ORDER` and `SSPI` tokens | their 2-byte length (64 KiB) |
| The names a column's metadata carries only to be skipped (`TEXT`, `NTEXT` and `IMAGE` table-name parts, XML schema and UDT names) | not held: stepped past a slice at a time |

`MaxMessageBytes` does not apply: a response is read token by token.

**Scope.** A command without parameters is sent as a SQL batch and runs at session scope, so a `#temp` table or a `SET` it makes outlives it. A command with parameters, and every statement of a batch, runs inside `sp_executesql`, whose scope ends with the call: a `#temp` table created there is dropped when the statement ends, and a statement that opens a transaction without closing it fails with error 266.

**Statements after a failure.** A command of several statements is not atomic outside a transaction: when an error follows a statement that already reported a count, the failure reports `OutcomeUnknown` true. Outside an explicit transaction a batch of two or more statements, and every script, runs in a transaction of the driver's own (the wrap), committed when every statement succeeded and rolled back otherwise. Behind a statement-level error the later statements still run, and the wrap rolls them back; a batch-aborting error, meaning any error under `XACT_ABORT ON`, a deadlock (1205) or a conversion failure (245), ends the request, so the statements behind it never run, and inside an explicit transaction the server rolls that transaction back. `CREATE DATABASE` and the other statements SQL Server refuses inside a transaction fail in a script with error 226, because the wrap is a transaction.

**Transactions.** `BeginTransactionAsync` sets the requested isolation level and begins in one request; commit and rollback end the transaction and restore `READ COMMITTED` in the same request. A transaction the server rolled back (a deadlock, an `XACT_ABORT` error), one the caller committed or rolled back with raw SQL, and one the server ended are lost: every later command on it throws, naming the cause and the statement that lost it.

**Values.** A parameter's declaration follows its `ScalarKind`, not the column's type: a `DateTime` is `datetime2(7)`, a string `nvarchar(4000)` (or `nvarchar(max)` above 4,000 characters), a `decimal` `decimal(p, s)` with `s` its own scale and `p` the fewest of 9, 19 and 29 digits that hold it. Compared with a `datetime` column a `datetime2(7)` value can miss rows under compatibility level 130 or later, an `nvarchar` value compared with an indexed `varchar` column converts the column and can defeat the index, and the server keeps fewer decimals of a product or quotient the more digits its operands declare; the cure is `CAST(@p0 AS <column type>)` in the SQL. `AddNull()` without a kind declares `nvarchar(4000)`, which fails with error 257 against `binary`, `varbinary` and `rowversion` columns: pass the kind. `varchar` and `char` results decode through their collation's code page (a UTF-8 collation as UTF-8); an unknown code page or invalid bytes throw `InvalidCastException` naming the column and the collation. `text`, `ntext`, `image`, `xml`, `sql_variant` and CLR types are framed and skipped: every getter on them throws `InvalidCastException`. Arrays have no SQL Server type and throw `NotSupportedException`.

**Pooling and the reset.** A used connection is reset on its next use, with the `RESETCONNECTION` bit on the next command's first packet (no extra round trip). The reset restores the login's database, language and `SET` options, drops `#temp` tables, releases session application locks and closes cursors. It keeps an isolation level a caller set with a raw `SET TRANSACTION ISOLATION LEVEL` in a command without parameters: SQL Server's reset does not restore it, so such a caller sets `READ COMMITTED` again before returning the connection; driver transactions restore it themselves. As with the other drivers the reset runs on the next use, so an idle pooled connection keeps its session application locks and `#temp` tables until then. At return an unread result is drained up to `MaxDrainBytes` and `Cancellation Timeout`, then cancelled with an attention; an open transaction, driver or raw, is rolled back, and a connection whose rollback fails is closed. As with the other drivers, a command or batch kept from an earlier rent throws `ObjectDisposedException` and sends nothing.

**User options.** The driver reads `@@OPTIONS` once per physical connection, after login, and not again after a reset. `IMPLICIT_TRANSACTIONS` in the server's `user options` (2) does not reach the driver's sessions on SQL Server 2022 and 2025; `NOCOUNT` (512) is refused at login with a message naming it; `XACT_ABORT` (16384) is allowed. A reset applies the server's current `user options`, so a change made while a pool is live reaches each pooled session at its next use, unchecked: once `NOCOUNT` is turned on, pooled sessions report `RecordsAffected` -1, so callers that compare counts fail (the ORM's saves among them), while new connections are refused. The cure is to clear the bit with `sp_configure 'user options'` and then recreate the `SqlServerSource` or restart the host, so that no session opened under the old value is left; `Connection Lifetime` bounds how long such a session lives.

## SQL Server provider

`UseSqlServer` (namespace `Darkraise.Data`) puts a context on SQL Server 2022 or 2025 through the SQL Server driver: a
connection string (one `SqlServerSource` per distinct string, shared process-wide) or a `SqlServerSource` the
application owns and disposes. A server older than 2022 is refused at the first connection, naming its version.
`s => s.ManageDatabase()` lets `EnsureCreatedAsync` and `EnsureDeletedAsync` create and drop the database itself, and
`s => s.UseQuerySplittingBehavior(…)` sets the context's default as on PostgreSQL.
`Readme.Sqlserver_readme_provider_sample` runs this code against every SQL Server of the behaviour suite, with `Tea` and
`ShopDb` a plain entity and context (`Name` has `HasMaxLength(64)`, `Version` is a `byte[]` with `IsRowVersion()`):

```csharp
DbContextOptions<ShopDb> options = new DbContextOptionsBuilder<ShopDb>().UseSqlServer(source).Options;
await using (var db = new ShopDb(options))
{
    await db.Database.EnsureCreatedAsync(cancellation); // nvarchar(64), decimal(38,18), datetime2(7), rowversion
    sencha = new Tea
    {
        Name = "Sencha",
        Price = 4.50m,
        AddedAt = DateTime.UtcNow,
    };
    db.Teas.Add(sencha);
    await db.SaveChangesAsync(cancellation); // Id from IDENTITY and Version from the server, read back with OUTPUT
    inserted = sencha.Version;

    sencha.Price = 4.75m;
    await db.SaveChangesAsync(cancellation); // UPDATE ... WHERE ... AND [Version] = @p2; the new Version is read back
}

await using (var db = new ShopDb(options))
{
    found = await db.Teas.AsNoTracking().Where(t => t.Price > 4m).ToListAsync(cancellation);
}
```

**Store types.** A property with no `HasColumnType` takes:

| Kind | Store type | Notes |
|---|---|---|
| `Boolean` | `bit` | |
| `Int16`, `Int32`, `Int64` | `smallint`, `int`, `bigint` | identity: `IDENTITY`; a save that sets the key itself turns `IDENTITY_INSERT` on around that insert, which needs `ALTER` on the table |
| `Single`, `Double` | `real`, `float` | |
| `Decimal` | `decimal(38,18)` | keeps 18 decimals and 20 digits before them; the server rounds a value to a column's scale without an error, so `HasColumnType("decimal(18,2)")` stores 1.005 as 1.01 |
| `String` | `nvarchar(max)`; `nvarchar(n)` with `HasMaxLength(n)` up to 4,000 | `nvarchar(450)` when unbounded and in a key, index or foreign key |
| `Bytes` | `varbinary(max)`; `varbinary(n)` with `HasMaxLength(n)` up to 8,000 | `varbinary(900)` when unbounded and in a key, index or foreign key |
| `Guid` | `uniqueidentifier` | sorts in SQL Server's order, not C#'s |
| `DateOnly` | `date` | |
| `TimeOnly`, `TimeSpan` | `time(7)` | a `TimeSpan` from zero to less than one day |
| `DateTime` | `datetime2(7)` | `Kind` `Utc` only; a column mapped as `datetime` or `smalldatetime` takes and returns `Unspecified` |
| `DateTimeOffset` | `datetimeoffset(7)` | keeps its offset, so its date members read its own clock |
| `byte[]` row version | `rowversion` | written by the server on every update, by anyone |
| `uint` row version | `bigint` | a counter the save increments, as on MySQL |

`text`, `ntext`, `image`, `xml`, `json` and `sql_variant` column types fail model building with the type to use instead.

**Strings.** Comparison is the server's: the column's collation decides case, and `=` ignores trailing spaces.
Concatenation never truncates, `Length` counts UTF-16 units as C# does, and `Contains`, `StartsWith`, `EndsWith` and
`IsNullOrEmpty` hold for empty text, trailing spaces and `[`. A `varchar` key whose collation is one of the old `SQL_…`
collations scans its index, because the parameter is `nvarchar`; naming that collation in the model
(`Property(…).HasColumnType("varchar(40)").UseCollation("SQL_Latin1_General_CP1_CI_AS")`) makes it seek and still match exactly.

**Lists.** Up to 2,098 parameters in one statement, a `Contains` list is written as a padded `IN` list, as on MySQL.
Above that the longest lists each become one JSON parameter read with `OPENJSON`, which needs database compatibility
level 130 or later; below it only these long lists fail. A long list of `float` or `double` that holds a NaN, an
infinity or a subnormal value is refused before any I/O.

**Saving.** A save is one transaction, or one statement without a transaction when it sends only one. Every statement
reports its own row count, so a trigger can neither hide nor fake a conflict, except a declared
trigger that deletes the saved row or changes its key, which reads as a conflict. Generated values come back through
`OUTPUT`, which SQL Server refuses on a table with a trigger (error 334): declare it with
`ToTable(t => t.HasTrigger("name"))`, and the save reads the values from the table after the trigger ran. A deadlock
(1205) or a conversion error ends the transaction: inside a user transaction every later command is refused until
`RollbackAsync`.

**Raw SQL.** A text with holes may hold several statements or call a procedure. Outside a user transaction
`ExecuteSqlAsync` runs it in a transaction of its own, as it runs a text without holes, because `SET NOCOUNT ON` would
otherwise hide from a retry that a part had committed. Statements SQL Server refuses in a transaction (`BACKUP`,
`CREATE DATABASE`) fail with error 226. `SqlQuery` and `FromSql` with nothing composed run in no transaction: once such a
text was sent, every failure carries `OutcomeUnknown` and is not retried, a deadlock of a plain `SELECT` included. Compose
an operator on a text that only reads, or begin a transaction around one that writes.

**`READ_COMMITTED_SNAPSHOT`.** The server's default is off, and then a reader waits for a writer and can deadlock with
it. Turn it on for an application database (`ALTER DATABASE … SET READ_COMMITTED_SNAPSHOT ON`); a database that
`ManageDatabase` creates has it on, and one that exists is left as it is. The job store needs it most: sixteen workers
claiming 200 jobs deadlocked about a hundred times without it and never with it.

**Schema creation.** `EnsureCreatedAsync` runs its DDL in one transaction under an application lock, so a failure leaves
no table behind. A unique index over nullable columns is filtered to the rows that have values, as EF Core writes it.
`Restrict` is written as no action, and a model with two cascade paths to one table, or a cascade from a table to
itself, is refused by the server (error 1785). Names are limited to SQL Server's 128 characters.

`src/Darkraise/Data/PORTING.md` §SQL Server lists every behaviour that differs from PostgreSQL and from EF Core's
provider.

## SQLite storage engine

`Darkraise.Data.Drivers.Sqlite` reads and writes SQLite database files (format 3) in managed code. It is the storage half of the SQLite driver and internal: there is no public type, SQL or `UseSqlite` yet, and the driver and provider come with the later epics of the data programme. Its sub-namespaces are `.Storage` (files and locks), `.Pager` (page cache, rollback journal, savepoints), `.Wal`, `.Records`, `.BTree` and `.Freelist`; `SqliteDatabase` opens a file and hands out `ReadTransaction`s and `WriteTransaction`s, `BTreeCursor` walks and changes a tree, and `IntegrityCheck` verifies a whole file.

**What it reads and writes.** Page sizes 512 to 65,536 (4,096 for a new file), reserved bytes, UTF-8 and UTF-16 text, schema formats 1 to 4 (4 is written), rowid tables, `WITHOUT ROWID` tables, indexes with `BINARY`, `NOCASE` and `RTRIM` columns in either direction, overflow chains and the freelist. `NOCASE` and `RTRIM` in a UTF-16 file compare through .NET's decoder, which replaces a lone surrogate where SQLite keeps it, so text that is not valid UTF-16 can order differently there. The reference `sqlite3` 3.55.0 passes the files it writes in `PRAGMA integrity_check` and reads their rows back. A file never shrinks: freed pages go to the freelist. A database with auto-vacuum or incremental vacuum on is read, its hot journal is recovered and its log checkpointed, but `BeginWriteAsync` refuses it (`DatabaseProtocolException`): writing it takes pointer maps, which the engine does not keep.

**One process owns a file.** Every connection of a process on one file shares one engine and one file handle, and in-process connections read and write side by side. Other processes, native SQLite included, are kept out by SQLite's own lock bytes, because .NET has no shared lock on a writable handle:

| Opened | On Linux | On Windows | On macOS |
|---|---|---|---|
| For writing | other processes get "database is locked" for reads and writes | the same | only other .NET processes are kept out |
| Read-only | native readers work beside it; native writers are locked out in rollback mode, not in WAL mode | native readers and writers are locked out (measured in rollback mode only) | nobody is kept out |

- An open while another process uses the file fails after the busy timeout (5 s) with a `DatabaseConnectionException` whose `IsTransient` is true.
- **macOS:** .NET cannot lock a byte range there. A native SQLite process that writes the file at the same time can have its transaction rolled back by the engine and the file corrupted: never share a file with native SQLite on macOS.
- **Linux:** closing any other handle on the file inside the process, `File.Copy` of it included, drops the process's locks; that is how POSIX locks work. The engine takes them again at every transaction, commit, spill, rollback and checkpoint and before every page it journals. A copy that no other process used to get in does no harm. When another process holds a lock then, or wrote the file, journal or log meanwhile, that call and every later one fails until all connections to the file are closed, and nothing more is written. Do not open, copy or back up the file by other means while it is open.
- **Windows:** such a copy keeps the locks. A copy of a file of 1 GiB or more is expected to fail at the lock bytes while the file is open (not measured).
- Open a file through one path per process. Symbolic links to the database are resolved, so they reach the same engine; a hard link is a second file to the engine.
- A read-only open is what `ReadOnly` asks for and what a file the process may not write gets. It writes nothing, refuses a file that needs recovery from a rollback journal (`DatabaseProtocolException`: open it writable), and reads a write-ahead log without checkpointing it. Beside a native process that writes in WAL mode it follows that process's commits, and keeps pages in its cache from one read to the next only while the log holds a commit; a read whose log frames were overwritten fails with a transient `DatabaseConnectionException`, and a native checkpoint in the middle of a read can show it pages of a later commit. While a file is open read-only, opening it for writing in the same process fails.

**Transactions.** One transaction writes at a time, and the next one waits for it up to the busy timeout; `Savepoint`, `RollbackToAsync` and `Release` nest inside it. In rollback mode readers work beside a writer until its commit, which waits for them up to the busy timeout; new readers wait behind a waiting commit. A commit that times out fails with a transient error and leaves its transaction open, to commit again or roll back. A cancellation stops a commit, a spill or a checkpoint before its first write and not after it, so a commit that throws `OperationCanceledException` has written nothing and also leaves its transaction open; one inside a change to a tree leaves the transaction to be rolled back. A cursor's position is refused (`InvalidOperationException`) once its tree was changed by another cursor or a savepoint's rollback, until it is positioned again. In WAL mode a reader keeps the snapshot of its start and never waits. The engine changes modes with `SwitchToWalAsync` and `SwitchToRollbackAsync`, and the file remembers the mode. The log's index is kept in memory, so no `-shm` file is made; the log is checkpointed after a commit that leaves 1,000 frames in it and at the last close, which empties it. An automatic checkpoint that fails does not fail the commit before it; the next explicit `CheckpointAsync` reports it.

**Durability.** Every commit is synced as under `synchronous=FULL`, the only level: a commit that returned survives a power loss, in every journal mode. A crash in the middle of a transaction leaves the state before it, restored from the journal or the log at the next open. One gap: .NET cannot sync a directory, so a power loss can take a journal or log file created by the transaction in flight with it, after that transaction wrote database pages, and leave a torn database. That is why the journal mode is `Truncate` by default, not SQLite's `DELETE`: it creates the journal once and keeps it, so only the first transaction that finds no journal is exposed, while `Delete` creates one in every transaction. The engine also relies on the file system having made a file's creation or deletion durable once the transaction that did it has committed, which no API promises: a power loss right after a new database's first commit could still take the file.

**Failures.**

- An I/O error is a non-transient `DatabaseConnectionException` with the `IOException` inside. The transaction can then only be rolled back.
- A failure at the commit point fails `CommitAsync` with `OutcomeUnknown` true, and the engine refuses every call until all connections to the file are closed; the next open finds the transaction committed or rolled back.
- A malformed file, journal or log is a `DatabaseProtocolException`, never a wrong result, an endless loop or an unbounded allocation: every length, page number and chain is checked. The engine's messages never name the file's path; the `IOException` inside may.
- On Windows, opening, truncating or deleting a file that a virus scanner or indexer still holds is tried again up to 10 times, 25 ms longer each time.

**Limits.** A record is at most `DatabaseLimits.MaxRowBytes` and a value at most `MaxFieldBytes`: a larger one in a file is refused as malformed input, a larger one to write with `ArgumentException`. The page cache holds 2,000 pages; a transaction that changes more spills them into the file, its journal first, or into the log. When readers keep a spill into the file waiting past the busy timeout, the pages stay in memory instead and the cache grows past its bound until the commit. Savepoints keep 1 MiB in memory before they use a temporary file. Speed on the dev host, against the reference `sqlite3` in rollback mode: a 100,000-row scan takes 1.1 to 1.3 times as long, 10,000 inserts in one transaction 1.1 to 1.4 times (2026-12-22).

**Security.** Keep a database in a folder that only trusted users can write. The engine creates `<file>-journal` and `<file>-wal` beside the database with the database's permissions, and refuses either when it is a symbolic link, because it would write to and truncate the link's target; but it can only look before it opens, so a user who may write to the folder can still swap a link in at the right moment. A hot journal can name a super-journal anywhere on the machine; the engine checks only whether that file exists and never opens it.

**Tests.** The engine's suite is `tests/Darkraise.Tests/Data/Drivers/Sqlite`. `Category=SqliteReference` runs against the pinned `sqlite3` that `DARKRAISE_SQLITE3` names (`python3 tools/data/sqlite_reference.py fetch` installs it and prints its path) and skips without it; `Category=SqliteFaults` is the matrix that crashes and fails every file operation of 17 workloads in each journal mode they apply to (59 in all). Both run in the push run's `sqlite-reference` job. The server-less checks `Sqlite_engine_*` of `tests/Darkraise.Data.Testing` prove the engine under NativeAOT in a build with no other driver (`-p:DataDrivers=sqlite`).

## Model

A context declares its entity types and configures them as an EF Core 10 context does; `UsePostgres` selects the provider. The model is built once per context type and provider, by the first operation that needs it, from conventions, data annotations and `OnModelCreating`, and is never rebuilt for a new context:

```csharp
public enum OrderStatus
{
    Placed,
    Shipped,
}

public enum Rating
{
    Poor = 1,
    Good = 2,
}

public sealed class Customer
{
    public int Id { get; set; }

    public string Name { get; set; } = "";
}

public sealed class Order
{
    public int CustomerId { get; set; }

    public int Number { get; set; }

    public OrderStatus Status { get; set; }

    public Rating? Review { get; set; }

    public string? Note { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime Placed { get; set; }
}

public sealed class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>(); // a set property: read once when the model is built

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Order>(order =>
        {
            order.ToTable("orders", "sales");
            order.HasKey(nameof(Order.CustomerId), nameof(Order.Number));
            order.Property(o => o.Status).HasConversion<string>().HasMaxLength(16);
            order.Property(o => o.Review).IsRequired(false); // a nullable enum is named with Property(...)
            order.Property(o => o.Note).HasColumnName("note").HasColumnType("varchar(200)");
            order.Property(o => o.CreatedAt).HasDefaultValueSql("now()");
            order.HasIndex(o => o.Placed).IsUnique();
        });
    }
}

public static async Task OpenAsync(string connectionString)
{
    var options = new DbContextOptionsBuilder<AppDb>().UsePostgres(connectionString).Options;
    await using var db = new AppDb(options);
}
```

`ReadmeModel.Model_sample` in `tests/Darkraise.Data.Testing` holds this code, and `ModelDocumentationTests` keeps the block above equal to it.

**Entity types.** The type of each public `DbSet<…>` property of the options' `TContext` (read once per model built, the module's one `PropertyInfo.GetValue`) and each type `OnModelCreating` names with `Entity<T>()`. An entity type is a non-abstract class with a public parameterless constructor; a set comes only from `Set<T>()`, and a set property must return it (`=> Set<T>()`, or assigned in the constructor).

**Properties.** Every public instance property, declared or inherited, that is not an indexer and carries no `[NotMapped]`, with a public getter and a setter of any accessibility (`init` and a base class's `private set` included). A get-only property whose getter has a body is not mapped; a get-only auto-property fails the build. Supported types are `bool`, `short`, `int`, `long`, `float`, `double`, `decimal`, `string`, `byte[]`, `Guid`, `DateOnly`, `TimeOnly`, `DateTime`, `DateTimeOffset`, `TimeSpan`, their nullable forms, and enums.

**Enums.** An enum is stored as its underlying integer, widened to the next kind that holds it: `byte`, `sbyte` and `short` as `smallint`; `ushort` and `int` as `integer`; `uint` and `long` as `bigint`. An enum over `ulong` fails the build. A read that narrows and finds a value outside the underlying type throws `InvalidOperationException` naming the entity and the property, never the value. `HasConversion<string>()` stores the member name instead: a read accepts only an exact member name (ordinal), a write of a value with no member name throws, and members sharing a value write the ordinally smallest name; a `[Flags]` enum cannot be stored as a string. A nullable enum must be named with `Property(e => e.X)`, whose type argument gives the binder its type.

**Conventions.** Fluent configuration beats an annotation, which beats a convention, per facet:

| Facet | Convention | Annotation | Fluent |
|---|---|---|---|
| Table | the set property's name; the type's name for a type named only by `Entity<T>()` or by two set properties; no schema | `[Table(Name, Schema =)]` | `ToTable` |
| Column | the property's name | `[Column(Name, TypeName =)]` | `HasColumnName`, `HasColumnType` |
| Key | `Id` or `<TypeName>Id`, ignoring case; `Id` wins | `[Key]` on one property | `HasKey`, composite in the order given; name `PK_<table>` |
| Nullability | value types by `Nullable<T>`; reference types by their nullable annotation, an oblivious one being nullable; a key column is never null | `[Required]` | `IsRequired(bool)` |
| Length | none | `[MaxLength(n)]` | `HasMaxLength` |
| Generation | a single-column key of `short`, `int`, `long` or `Guid` is generated on add | `[DatabaseGenerated]` | `ValueGeneratedNever`, `ValueGeneratedOnAdd`, `ValueGeneratedOnAddOrUpdate` |
| Default | none | none | `HasDefaultValueSql` |
| Index | none | none | `HasIndex`, `IsUnique`, `HasDatabaseName`; name `IX_<table>_<column>_…` |
| Concurrency token | none | `[ConcurrencyCheck]`; `[Timestamp]` for the row version | `IsConcurrencyToken(bool)`, `IsRowVersion()` (§Concurrency tokens) |

`[StringLength]` is not read; `[ForeignKey]`, `[InverseProperty]` and `[Required]` on a navigation are read as §Relationships says. A store type configured with `HasColumnType` or `[Column(TypeName =)]` is kept verbatim; otherwise PostgreSQL's is:

| Kind | Store type | Kind | Store type |
|---|---|---|---|
| `bool` | `boolean` | `byte[]` | `bytea` |
| `short` | `smallint` | `Guid` | `uuid` |
| `int` | `integer` | `DateOnly` | `date` |
| `long` | `bigint` | `TimeOnly` | `time without time zone` |
| `float` | `real` | `DateTime` | `timestamp with time zone` |
| `double` | `double precision` | `DateTimeOffset` | `timestamp with time zone` |
| `decimal` | `numeric` | `TimeSpan` | `interval` |
| `string` | `text`; `character varying(n)` with a length | enum as string | as `string` |

**Startup failures.** A build collects every failure and throws one `InvalidOperationException`, one line per failure naming the context, the entity type and the property at fault, with the fix. A failed build is not kept: the next use builds again. The failures are an entity type that is abstract or has no public parameterless constructor; a get-only auto-property (the fix shows `private set;` and `[NotMapped]`); a property of an unsupported type, an enum over `ulong` included (the fix shows `[NotMapped]`); a nullable enum not named with `Property(...)`; no key, `[Key]` on several properties without `HasKey`, a `HasKey` naming one property twice, or a key over a `Nullable<T>` property; `Property`, `HasKey` or `HasIndex` naming a property that is not mapped; `IsRequired(false)` on a property that cannot hold null or on a key property; a length on a property not stored as `string` or `byte[]`; a row version (`[Timestamp]` or `IsRowVersion()`) on a property that is not a `uint` (SQL Server takes a `byte[]` too), a second row version on one entity type, a row version in a key, a foreign key or an index, or one given a column name, a column type, a default, a length or another value generation by a fluent call or an annotation, or `IsConcurrencyToken(false)`; a concurrency token (`[ConcurrencyCheck]`, `IsConcurrencyToken()` or a row version) on a keyless entity type, or on a column of a store type with no `=` (`json`, `xml`); an entity type whose base class is also an entity type of the model; `HasConversion` to anything but `string`, or to `string` on a property that is not an enum or is a `[Flags]` enum; nullability information unavailable; two properties on one column or two entity types on one table; and a set property whose getter returns null. Three failures belong to the context and are thrown alone: options with no provider (call `UsePostgres`), options whose `TContext` is neither the context's type nor a base of it, and a context type whose model was already built from another `TContext`. An exception the application throws during the build (`OnModelCreating`, a set getter, a builder's `ArgumentException` for a lambda that is not a member access or names a property as another type) propagates as itself. After the build, a set whose entity type is not in the model throws `InvalidOperationException` naming the type, the options' `TContext` and both ways to add it (a `DbSet<T>` property on that `TContext`, or `modelBuilder.Entity<T>()` in its `OnModelCreating`), and any use of a disposed context throws `ObjectDisposedException`.

**Sources.** `UsePostgres(connectionString)` shares one pooled `PostgresSource` per exact connection string, kept for the life of the process. Use it for a fixed set of strings; a host whose strings vary (a database per tenant, a string built from request data) passes its own source to `UsePostgres(source)` and disposes it.

**Concurrency.** Concurrent first uses of one context type wait for one build, and `OnModelCreating` runs once. An operation that needs a model from inside `OnModelCreating` or a set getter of that model's build, in the same asynchronous flow, throws instead of waiting on itself. Two builds on different threads whose `OnModelCreating` each need the other's model deadlock: that is unsupported.

**NativeAOT.** The anonymous-type form of `HasKey` and `HasIndex` (`HasKey(o => new { o.A, o.B })`) raises IL2026 at the application's call site, where the module cannot suppress it; the names form (`HasKey(nameof(Order.CustomerId), nameof(Order.Number))`) and a single-member lambda raise none. `[MaxLength]` raises IL2026 at the attribute, because the BCL marks its constructor `[RequiresUnreferencedCode]`; the fluent `HasMaxLength` is the zero-warning form, and the one `samples/Darkraise.Data.Sample` uses. The get-only check tells an auto-property from a computed one by the `[CompilerGenerated]` attribute on its getter, which the trimmer keeps. Reference-type nullability is read through `NullabilityInfoContext`, which needs the default `NullabilityInfoContextSupport`; an application that turns that switch off gets a startup failure naming it, with `[Required]` or `IsRequired` as the fix, never a model that differs from the JIT's.

## Saving

A context is a unit of work: it tracks the entities it is given or finds, detects their changes against a snapshot, and writes them in one atomic `SaveChangesAsync`:

```csharp
public sealed class Note
{
    public int Id { get; set; }

    public string Body { get; set; } = "";
}

public sealed class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<Note> Notes => Set<Note>();
}

public static void Register(IServiceRegistry registry, string connectionString) =>
    registry.AddDbContext<AppDb>(o => o.UsePostgres(connectionString).EnableRetryOnFailure());

public static async Task<(int Written, int Updated, EntityState State, Note Note, Note? Found)> SampleAsync(
    DbContextOptions<AppDb> options,
    CancellationToken cancellation
)
{
    await using var db = new AppDb(options);
    var note = new Note { Body = "first" };
    db.Notes.Add(note); // Added; an int Id generated on add stays 0
    int written = await db.SaveChangesAsync(cancellation); // 1; note.Id now holds the database's value

    Note? found = await db.Notes.FindAsync([note.Id], cancellation); // the same instance, no I/O
    found!.Body = "changed";
    EntityState state = db.Entry(found).State; // Modified
    int updated = await db.SaveChangesAsync(cancellation); // 1: UPDATE "Notes" SET "Body" = $1 WHERE "Id" = $2

    await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(
        IsolationLevel.Serializable,
        cancellation
    );
    db.Notes.Remove(found);
    await db.SaveChangesAsync(cancellation); // joins the transaction
    await transaction.CommitAsync(cancellation);
    return (written, updated, state, note, found);
}
```

`ReadmeSaving.Saving_sample` in `tests/Darkraise.Data.Testing` runs this code against PostgreSQL, and `SavingDocumentationTests` keeps the block above equal to it. `SampleAsync` takes options without retries: a context registered with `EnableRetryOnFailure`, as `Register` does, begins a transaction only inside `CreateExecutionStrategy().ExecuteAsync` (Retries, below). `EntityState`, `EntityEntry`, `EntityEntry<TEntity>`, `PropertyEntry` and `PropertyValues` are in `Darkraise.Data.ChangeTracking`; `DatabaseFacade`, `IDbContextTransaction`, `IExecutionStrategy`, `DbUpdateException`, `DbUpdateConcurrencyException` and `DataRegistration` in `Darkraise.Data`.

**Identity.** A context holds one instance per key: `FindAsync` returns the tracked instance without I/O, and tracking a second instance with the key of a tracked one throws `InvalidOperationException` and tracks nothing. A context holds a connection only while a save, a find or a transaction needs it.

**States.** Each operation, from each state, gives this state; "all" marks every column written on update. An entity whose key is generated on add and still holds its CLR default can only be `Added` or `Detached`: the cells marked † throw `InvalidOperationException` and change nothing.

| Operation | Detached | Added | Unchanged | Modified | Deleted |
|---|---|---|---|---|---|
| `Add` | Added | Added | Added | Added | Modified, all |
| `Attach` | Unchanged, or Added when its key is generated on add and holds the CLR default | Unchanged † | Unchanged | Unchanged | Unchanged |
| `Update` | Modified, all, or Added when its key is generated on add and holds the CLR default | Added | Modified, all | Modified, all | Modified, all |
| `Remove` | Deleted † | Detached | Deleted | Deleted | Deleted |
| `State = Added` | Added | Added | Added | Added | Added |
| `State = Unchanged` | Unchanged † | Unchanged † | Unchanged, restored | Unchanged, restored | Unchanged |
| `State = Modified` | Modified, all † | Modified, all † | Modified, all | Modified, all | Modified, all |
| `State = Deleted` | Deleted † | Detached | Deleted | Deleted | Deleted |
| `State = Detached` | Detached | Detached | Detached | Detached | Detached |

"Restored" discards the entity's own edits, as EF Core does: every property goes back to its original value, and its reference navigations follow the restored foreign keys. A change to one of its collections, or to the dependent a one-to-one principal holds, belongs to the dependent and is still saved. A move or a removal the application wrote on both sides, in the dependent's reference or foreign key and in its principals' navigations, is taken back on both; the entity added only to another principal's collection is that principal's change, and is still saved. Clearing a required reference or taking the entity out of its principal's collection deletes nothing before the save (§Relationships), so `Unchanged` puts it back under the principal its restored foreign key names. An edit that already deleted the entity, such as removing it or its principal, cannot be restored this way: `Deleted` becomes `Unchanged` with the values the entity holds. `Attach` on a `Modified` entity keeps the current values and takes them as the row's; on an `Unchanged` one it changes nothing, so an edit no detection has seen yet is still saved.

A state change of a tracked entity (`Add`, `Attach`, `Update`, or setting `State`) does not look at its navigations and foreign keys: a relationship the application changed before it stays changed, and the next change detection applies it. A dependent severed from a required relationship and waiting for the save (§Relationships) is the exception: every state but `Deleted` and `Detached` (`Add`, `Attach`, `Update`, `State = Added`, `Unchanged` or `Modified`, and `ReloadAsync`) keeps its row and takes it back under the principal its foreign key names, so `Attach` of an order taken out of its customer's collection puts it back into that collection. `Unchanged` and `ReloadAsync` discard the application's edits first; the others keep them, so a reference set to another principal since the severing (`order.Customer = second; context.Update(order)`), or an addition to another principal's collection, is applied by the next detection and saved. A dependent whose required foreign key is null names no principal and stays severed.

Changes are detected for every entry when a save starts and for one entry when its `State` is read. A changed key, or a changed property generated on add or update, throws `InvalidOperationException` before any I/O.

**Generated values.**

| Property | On insert | On update |
|---|---|---|
| key generated on add, `short`, `int` or `long` | omitted and read back when it holds its CLR default; written otherwise | never written |
| key generated on add, `Guid` | a version-7 `Guid` assigned when the entry becomes `Added` while the key is `Guid.Empty`; written | never written |
| other property generated on add, or with `HasDefaultValueSql` | omitted and read back when it holds its CLR default; written otherwise | written when changed |
| property generated on add or update | never written; read back | never written; read back |
| any other property | written | written when changed |

A column whose default differs from its property's CLR default cannot be inserted holding that CLR default: a `bool` column defaulting to `true` cannot be inserted as `false`, which is omitted and reads back `true`. EF Core has the same rule. Read-back values reach the entities only after the save has committed.

**Round trips.** A save sends deletes, then updates, then inserts, each in the order its entries began tracking; with relationships, statements are ordered per row by their dependencies (§Relationships). One statement is sent alone, with no `BEGIN`: one round trip, atomic on its own. Two or more run in a transaction whose `BEGIN` travels with the first batch and whose `COMMIT` follows the last: two round trips up to 1,000 statements. A batch closes at 1,000 statements or when its parameters reach an estimated 8 MiB; a larger single statement goes alone. A save with nothing to write rents no connection and returns 0. An `UPDATE` sets only the changed columns.

**A failed save** throws `DbUpdateException` (its inner exception is the cause), or `DbUpdateConcurrencyException` when an `UPDATE`, a `DELETE` or an `INSERT` affected a row count other than 1 (a row deleted meanwhile; a concurrency token that no longer matches, §Concurrency tokens; a `BEFORE INSERT` trigger returning null). The save is rolled back, every entry keeps its state, snapshot and changes, no entity receives a value read back by the failed save, and the `Guid` keys assigned on tracking stay, so the same save can run again. The one exception is the orphans of severed required relationships (§Relationships): a save makes every refusal it can before it deletes them, but one that fails after (an optional dependent's navigation setter that refuses null, a cycle of required foreign keys, a value no column can take, the connection or a cancel while the save waits for it, the server) leaves them, and the entities their deletion cascaded to (an order's lines), `Deleted`; an `Added` orphan is detached instead, as an `Added` entity that is removed is. Running the same save again deletes them, with one exception: after a navigation setter refused null, the optional dependent it could not sever still holds its foreign key, so the rerun deletes the principal while that row still references it, and the server's referential action decides (`ClientSetNull`, `Restrict` and `NoAction` write none, so the server refuses the delete); clear that foreign key first, or start a new context. To keep one, reload it and each entity its deletion reached (`ReloadAsync`, or `Entry(order).State = EntityState.Unchanged`, which also takes it back under its principal), or start a new context; putting it back into a collection does not bring it back, where EF Core does. `Entries` names:

| Cause | `Entries` |
|---|---|
| a server error with a statement index (a unique violation, a check constraint) | the entry of that statement |
| a row count other than 1 (`DbUpdateConcurrencyException`) | the entry of that statement |
| a read-back value that does not fit its property; a `DateTime` whose `Kind` does not match its column (`Utc` for `timestamp with time zone`, MySQL's `datetime` and SQL Server's `datetime2`, `Unspecified` for any other); a value the binder or the driver refuses | that entry |
| anything else: the connection, a timeout, a server error with no index, the `BEGIN` or the `COMMIT` | every entry of the save |

`IsTransient` and `OutcomeUnknown` say what a caller may retry:

| Where the save failed | `IsTransient` | `OutcomeUnknown` |
|---|---|---|
| renting the connection, or writing the first statement | the driver's | false |
| a save's own transaction, before its `COMMIT` was written | true when the connection broke; otherwise the driver's | false |
| the `COMMIT`, answered with an error | the driver's (true for `40001`) | false |
| the `COMMIT`, once written, when the connection breaks or the command times out before its answer | false | true |
| a one-statement save, once the statement was written | the driver's | the driver's (true when the connection broke or the command timed out before its answer) |
| inside a user transaction, before the user's `COMMIT` is written | true when the connection broke; otherwise the driver's | false |
| `FindAsync` (never `DbUpdateException`: the driver's exception when its flags match this row, otherwise a `DatabaseConnectionException`, or a `DatabaseTimeoutException` for a timeout, carrying this row's flags with the driver's exception, a `DatabaseServerException` included, inside) | true when the connection broke; otherwise the driver's | false |
| outside a user transaction, a raw query with nothing composed (`FromSql`, `SqlQuery<T>`) once its statement was sent, and `ExecuteSqlAsync`, as a one-statement save (never `DbUpdateException`: the driver's exception, rewrapped only when this row changes a flag) | the driver's | the driver's |

A server ending the session (PostgreSQL's `FATAL` `57P01`, `57P02` or `57P03`, SQL Server's errors of class 20 and above) counts as a broken connection. Failures can also come after the commit: a one-statement save whose statement affected more than one row (`DbUpdateConcurrencyException`), a read-back value of a one-statement save that does not fit its property, or an entity setter that throws while the read-back values are applied. The other entries are applied as on success, the entry at fault is detached, and the `DbUpdateException` says that the save committed (inside a user transaction: that its statements were applied in the open transaction), with both flags false.

**A refused change detection.** A save first detects changes, and one that refuses a change (a key another tracked entity holds, a changed key, a navigation setter or a collection that throws) throws `InvalidOperationException` before any statement. What it applied before the refusal stays, as in EF Core; §Relationships says what taking an edit back then does.

**Cancellation.** A save observes its token throughout, its `COMMIT` included, and a cancelled save throws `OperationCanceledException`, never wrapped, leaving the tracker unchanged, except for the orphans it deleted: a save with orphans to delete (§Relationships) reads its token just before deleting them, and a cancel after that, while it waits for its connection or later, leaves them and what their deletion reached `Deleted` (an `Added` orphan detached), as a failed save does. After a cancelled save, either nothing of it is on the server, or the save returned normally (it completed despite the cancel), or the exception's inner `DatabaseException` has `OutcomeUnknown` true. A one-statement save cancelled once its statement was written reads the statement's answer before it decides; a failure read then, of any kind (a unique violation included), is thrown as the `OperationCanceledException`'s inner exception, with no `DbUpdateException` and so no `Entries`. `CommitAsync` of a user transaction throws the driver's exception unchanged; one that throws has ended the transaction.

**Transactions.** `Database.BeginTransactionAsync` rents a connection and holds it until `CommitAsync`, `RollbackAsync` or disposal, which rolls back (a rollback that fails there, because the connection is gone, is logged as a Warning and not thrown, so the exception that ended an `await using` body is kept; the server rolls the transaction back with the session); a level PostgreSQL lacks throws `NotSupportedException`, and a second begin while one is open throws `InvalidOperationException`. Saves and finds run in it, and a save never commits or rolls it back. Each writing save takes a savepoint, `darkraise_save_<n>`, sent with its first batch, and a failed save rolls back to it, so the transaction holds nothing of that save and accepts the next; the savepoint's `RELEASE` travels with the next command. A savepoint that cannot be rolled back (a broken connection) marks the transaction failed: everything but its rollback, a `RollbackToSavepointAsync` to a savepoint the application took (Savepoints, below) and disposal throws `InvalidOperationException` naming the cause. Each savepoint costs PostgreSQL a subtransaction, and a transaction with more than 64 of them overflows the server's per-session subtransaction cache, a known performance cliff: put a loop of changes in one save, or split it over several transactions.

**Retries.** `EnableRetryOnFailure(maxRetryCount = 6, maxRetryDelay = 30 s)` retries a save or a find outside a transaction whose failure has `IsTransient` true, each attempt on a fresh connection, waiting `min(maxRetryDelay, 2^(n-1) s × a random factor from 1.0 to 1.1)` before retry n. It never retries `OutcomeUnknown`, another failure or a cancellation; the last attempt's failure is thrown unchanged. With retries on, a transaction begins only inside `Database.CreateExecutionStrategy().ExecuteAsync`, which runs the whole delegate again after a transient failure:

```csharp
await db.Database.CreateExecutionStrategy().ExecuteAsync(
    async token =>
    {
        await using var attempt = new AppDb(options);
        await using IDbContextTransaction transaction = await attempt.Database.BeginTransactionAsync(token);
        attempt.Notes.Add(new Note { Body = "retried as a whole" });
        await attempt.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
    },
    cancellation
);
```

Create and dispose the context inside the delegate. A save inside a transaction accepts its changes before the transaction commits, so a context whose transaction then rolled back tracks entities the database does not hold: `ExecuteAsync` refuses to replay while such a context is alive and not disposed, throwing `InvalidOperationException` with the failure attached. A scoped context from `AddDbContext` therefore cannot retry a transaction that saved unless the delegate creates its own context or scope. Without `EnableRetryOnFailure`, `ExecuteAsync` runs the delegate once.

**Registration.** `AddDbContext<TContext>(configure, lifetime = Scoped)` registers `DbContextOptions<TContext>`, built per resolution, and `TContext`, constructed by the container; a second registration of the same context throws. When the options set no logger, a registered `ISimpleLoggerFactory` supplies one for category `Darkraise.Data.DbContext`.

**Logging and sensitive data.** With a logger (`UseLogger`), the context logs each command and batch at `Information` (its `BEGIN`, `COMMIT`, `ROLLBACK` and savepoints included), a failed command at `Error`, a failed save at `Warning` with its outcome and flags, and the model at `Debug`. Parameter, row and key values appear in its log lines and exception messages only with `EnableSensitiveDataLogging()`, and a quoted string value is escaped and cut at 256 characters there too. Without a logger, a failed clean-up (the `ROLLBACK` after a failed save, the rollback of the open transaction when the context is disposed, the rollback of a transaction disposed under a stream when the stream ends, ending a stream after its failure) is reported nowhere: the save's or the stream's own failure is still the one thrown, and neither the context's disposal nor a stream's end throws for a failed rollback. The source's own `Include Error Detail` and `Log Parameters` settings are separate: they still govern the driver's log lines and exceptions, an inner exception's message included.

### Concurrency tokens

A concurrency token makes a save detect that a row changed since the context read it. `IsConcurrencyToken()` or `[ConcurrencyCheck]` marks an application-managed token, a property the application changes itself; `IsRowVersion()` or `[Timestamp]` marks the row version, which the database writes:

```csharp
public sealed class Page
{
    public int Id { get; set; }

    public string Title { get; set; } = "";

    public string Body { get; set; } = "";

    [Timestamp]
    public uint Version { get; set; } // the row version: PostgreSQL's xmin, which the database writes
}

public sealed class Wiki(DbContextOptions<Wiki> options) : DbContext(options)
{
    public DbSet<Page> Pages => Set<Page>();
}

public static async Task<(int Attempts, Page Page)> ConcurrencySampleAsync(
    DbContextOptions<Wiki> options,
    CancellationToken cancellation
)
{
    await using var db = new Wiki(options);
    var page = new Page { Title = "Draft", Body = "first" };
    db.Pages.Add(page);
    await db.SaveChangesAsync(cancellation); // page.Version now holds the row's xmin

    await using (var other = new Wiki(options)) // another writer changes the row meanwhile
    {
        Page theirs = (await other.Pages.FindAsync([page.Id], cancellation))!;
        theirs.Title = "Theirs";
        await other.SaveChangesAsync(cancellation);
    }

    page.Body = "mine";
    int attempts = 0;
    bool saved = false;
    while (!saved)
    {
        try
        {
            attempts++;
            // UPDATE "Pages" SET "Body" = $1 WHERE "Id" = $2 AND "xmin" = $3::text::xid RETURNING "xmin"::text::bigint
            await db.SaveChangesAsync(cancellation);
            saved = true;
        }
        catch (DbUpdateConcurrencyException conflict) when (attempts < 4) // the row changed: nothing was written
        {
            foreach (EntityEntry entry in conflict.Entries)
            {
                PropertyValues proposed = entry.CurrentValues;
                PropertyValues? database = await entry.GetDatabaseValuesAsync(cancellation);
                if (database is null)
                {
                    entry.State = EntityState.Detached; // the row is gone: its pending change is dropped
                    continue;
                }
                foreach (string property in proposed.Properties)
                {
                    // decide per property; here the row's value wins wherever this context changed nothing
                    if (!entry.Property(property).IsModified)
                        proposed[property] = database[property];
                }
                entry.OriginalValues.SetValues(database); // the next save checks against the row as it is now
            }
        }
    }
    return (attempts, page); // 2 attempts; the row holds Title "Theirs" and Body "mine"
}
```

`ReadmeSaving.Concurrency` runs this code against PostgreSQL. The loop throws the fourth conflict instead of resolving it: a save that changes no row also means a trigger or a rule stopped the write, and re-reading the row never cures that. `PropertyValues` is in `Darkraise.Data.ChangeTracking`.

**The two kinds.** Any mapped scalar property may be an application-managed token: nullable, shadow, an enum, a database-generated one; on a key property the mark changes nothing, and `IsConcurrencyToken(false)` clears an annotation. The module never changes such a token: the application assigns its new value (a counter, a timestamp) with its other changes. An entity type has at most one row version, and on PostgreSQL it is a `uint` property mapped to the system column `xmin` (store type `xid`): it takes no column name, column type, default, length or other value generation, whether a fluent call or an annotation (`[Column]`, `[MaxLength]`, `[DatabaseGenerated]`) gives it, is always a token (`IsConcurrencyToken(false)` on it fails the build), is left out of `CREATE TABLE`, and cannot be part of a key, a foreign key or an index. On SQL Server it is a `byte[]` mapped to `rowversion`, or a `uint` counter the save increments (§SQL Server provider). Any other type fails the model build, a `byte[]` on PostgreSQL and MySQL included, and a `uint` property is mapped only as a row version. A keyless entity type takes no token, and a token on a `json` or `xml` column fails the build, since those types have no `=`: map the column as `jsonb` or `text`.

**What a save checks.** The `UPDATE` and the `DELETE` of an entity add one condition per token after the key, the row version first and then the other tokens in property order. Each compares the column with the entry's original value, the one the entity was read, attached or last saved with: `"Version" = $n`, `"Tag" IS NOT DISTINCT FROM $n` for a column that takes NULL, `"xmin" = $n::text::xid` for the row version. The `SET` list is unchanged: an application-managed token is written when the application changed it, and the row version is never written but read back by `RETURNING "xmin"::text::bigint` after each `INSERT` and `UPDATE`, so an accepted save leaves the new value in the entity. When a save sends several commands for one row (the fix-ups that break a foreign-key cycle, §Relationships), each later command checks the row as the earlier ones left it. An entity type with no token saves with the statements it had.

**A conflict.** A token condition that matches no row leaves the row count at 0: the save is rolled back, every entry keeps its state and values, and `DbUpdateConcurrencyException` names the entry at fault and, in its message, the token properties that were checked (their values only under sensitive data logging). It names one entry, the first whose command matched no row, so a save with several stale entries conflicts once per entry: resolve in a loop that saves again, as the sample does. For each entry, `GetDatabaseValuesAsync` reads the row as it is now (null when it is gone), the application decides each property's value, and `OriginalValues.SetValues(database)` makes the next save check against that row.

**Entry values.** `Entry(entity).CurrentValues` and `OriginalValues` are live views of the entity's values and of its snapshot. `GetDatabaseValuesAsync` returns a detached copy of the row, read with `FindAsync`'s statement, or null, and changes nothing in the tracker. `ReloadAsync` makes the row's values the entry's current and original values and its state `Unchanged`, whatever it was, and detaches an entry whose row is gone unless it is `Added`. A `PropertyValues` lists its `Properties` by name (key, shadow and row version included, navigations not), reads and writes by name (`values["Title"]`, `GetValue<T>`, `TryGetValue<T>`), and copies with `SetValues` from values of the same entity type, from an instance of the entity type, or from a dictionary of names; any other object, a DTO included, throws `ArgumentException`, so copy a DTO through a dictionary. Every `SetValues` checks every value before it writes any. `ToObject()` returns a new untracked instance (shadow values are dropped) and `Clone()` a detached copy. `PropertyEntry.OriginalValue` is settable too. The rules of a write: a key property accepts only its present value; an `Added` entity has no original values to set; a write of the original value of a property generated on add or update, the row version included, sets its current value too, while the current view skips such a property whatever value it is offered, so code that copies every property never moves the value the next save checks.

**Isolation levels.** A conflict is a row count of 0 under READ COMMITTED, the default. In a user transaction at `RepeatableRead` or `Serializable`, or under a raised `default_transaction_isolation`, PostgreSQL refuses the write of a row changed since the transaction's snapshot with SQLSTATE 40001 before the token is compared. That stays the failed save it was, a `DbUpdateException` over the driver's exception with the flags of the table above, and is not a `DbUpdateConcurrencyException`: its remedy is to run the transaction again, where a token conflict is resolved per entry.

**A token is compared as it was written.** An accepted save keeps the values it sent and reads back only generated ones, so a token whose column stores another value than the one sent (a `numeric(10,2)` column rounding a `decimal` of more scale) conflicts on its next save with no other writer: use a token the column stores exactly.

**After a rollback.** An entity written by a save that was then rolled back (`RollbackAsync`, or `RollbackToSavepointAsync` to a savepoint taken before the save) keeps that save's token: the value the save set, or the row version it read back, neither of which the row holds any more. Its next save conflicts with no other writer; `ReloadAsync` gives the entry the row's values again.

**What the row version means on PostgreSQL.** `xmin` is the id of the transaction that wrote the row version. It changes on every `UPDATE` of the row, by anyone, a bulk statement and an update that changes no value included; two updates in one transaction outside savepoints leave the same value, which is harmless because that transaction holds the row's lock; a dump and restore gives every row a new value; the counter is 32 bits and wraps after about four billion transactions, as with Npgsql's provider. The module reads the column as `"xmin"::text::bigint` (PostgreSQL names that read-back column `xmin`) and compares it as `"xmin" = $n::text::xid`. A query may select the row version and compare it for equality, `Contains` over a collection included; `Distinct`, `Union` and `GroupBy` over a row-versioned type work, and arithmetic on the cast value is `bigint` arithmetic. `xid` has no ordering, so `<`, `>` and `OrderBy` on the row version are the server's error. A raw SQL root of a row-versioned type selects the column itself, because `SELECT *` returns no system column: `FromSql($"SELECT *, xmin FROM \"Pages\"")`.

### Savepoints

A user transaction takes named savepoints, rolls back to them and releases them:

```csharp
public static async Task<List<string>> SavepointSampleAsync(DbContextOptions<AppDb> options, CancellationToken cancellation)
{
    await using var db = new AppDb(options);
    await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellation);
    db.Notes.Add(new Note { Body = "kept" });
    await db.SaveChangesAsync(cancellation);

    await transaction.CreateSavepointAsync("before import", cancellation); // SAVEPOINT "before import"
    var dropped = new Note { Body = "dropped" };
    db.Notes.Add(dropped);
    await db.SaveChangesAsync(cancellation);
    await transaction.RollbackToSavepointAsync("before import", cancellation); // the second row is gone, the name is kept
    db.Entry(dropped).State = EntityState.Detached; // the tracker is not rolled back: it still held the note as Unchanged

    await transaction.ReleaseSavepointAsync("before import", cancellation);
    await transaction.CommitAsync(cancellation);
    return await db.Notes.OrderBy(n => n.Id).Select(n => n.Body).ToListAsync(cancellation); // kept
}
```

`ReadmeSaving.Savepoints` runs this code against PostgreSQL, with the `Note` and `AppDb` of the Saving sample. `IDbContextTransaction.SupportsSavepoints` is true on PostgreSQL, MySQL and SQL Server. The statements below are PostgreSQL's and MySQL's; on SQL Server a savepoint is `SAVE TRANSACTION` under a server name of its own (`darkraise_user_<n>`), a rollback takes it again in the same command, and a release sends nothing.

| Call | Sends | The names the transaction holds |
|---|---|---|
| `CreateSavepointAsync(name)` | `SAVEPOINT "name"`, after the release of the last save's own savepoint, in one round trip | gains `name` |
| `RollbackToSavepointAsync(name)` | `ROLLBACK TO SAVEPOINT "name"` | loses every name created after the newest `name`, and keeps `name` |
| `ReleaseSavepointAsync(name)` | `RELEASE SAVEPOINT "name"` | loses the newest `name` and every name created after it |

**Names.** A name is sent as a quoted identifier, so any text is one name and nothing in it is SQL. Null throws `ArgumentNullException`; an empty name, one holding a NUL character, one longer than the provider's identifier limit (63 UTF-8 bytes on PostgreSQL, which would truncate it; 64 characters on MySQL; any length on SQL Server, which sees only the module's own name) and one beginning `darkraise_save_` (the saves' own savepoints) throw `ArgumentException`. The same name may be created twice: on PostgreSQL and SQL Server the newer shadows the older until it is released; on MySQL the newer replaces the older, so once it is released the name is held no more.

**Unknown names.** Rolling back to or releasing a name the transaction does not hold throws `InvalidOperationException` before any I/O, because the server's refusal (SQLSTATE 3B001) would abort the whole transaction. The transaction tracks only the savepoints these methods take: one created by raw SQL text is not held, and raw SQL that rolls back to or releases a held name leaves the bookkeeping wrong, so the next command aborts the transaction with SQLSTATE 3B001. End a savepoint taken through these methods through these methods only.

**Recovery.** After a statement aborted the transaction (a failed query, a cancel that landed: SQLSTATE 25P02 for every later command), `RollbackToSavepointAsync` makes it usable again, except on SQL Server, where an error that ends the transaction leaves only `RollbackAsync` (§SQL Server provider). `CreateSavepointAsync` and `ReleaseSavepointAsync` in an aborted transaction throw the server's error and change nothing, so the name is still held for the rollback that recovers. A save, an `ExecuteSqlAsync` or a bulk statement sent into an aborted transaction fails and marks the transaction failed (Transactions, above); `RollbackToSavepointAsync` is accepted on a transaction so marked, and one that succeeds clears the mark. A rollback or a release the server answered with an error did not run and drops no name; one whose answer was not read (a broken connection, a timeout) drops its names, so the transaction never holds a name the server may have destroyed.

**The tracker** is not changed by any of the three calls, as in EF Core: an entity saved after the savepoint stays `Unchanged` although its row is gone, and keeps the token that save set or read back (§Concurrency tokens, After a rollback). Detach it, or call `ReloadAsync`, which detaches an entry whose row is gone. The same holds after `RollbackAsync` of the whole transaction.

**Guards and cost.** Each call enters the context's concurrency detector and is refused while a stream holds the connection and on an ended transaction; on a transaction a save marked failed, creating and releasing are refused. Each user savepoint is a subtransaction and counts toward the 64-subtransaction cliff described under Transactions.

## Relationships

Navigations and foreign keys relate entity types as in EF Core 10: one-to-many, one-to-one and many-to-many, with each foreign key a constraint in the schema. Every entity type of a relationship is named by the application, through a `DbSet<T>` property, `ModelBuilder.Entity<T>()`, or the generic `HasOne<T>`, `HasMany<T>` and `UsingEntity<T>`; a navigation to any other class fails the model build, because the module cannot reach a type's members from a runtime `Type` under NativeAOT (§How entity types reach the module):

```csharp
public sealed class Author
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public List<Novel> Novels { get; set; } = []; // one-to-many: the inverse of Novel.Author
}

public sealed class Novel
{
    public int Id { get; set; }

    public string Title { get; set; } = "";

    public int AuthorId { get; set; } // the foreign key, found by its name

    public Author Author { get; set; } = null!; // not nullable: the relationship is required, so deletes cascade

    public List<Genre> Genres { get; set; } = []; // many-to-many: a join table "GenreNovel"
}

public sealed class Genre
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public List<Novel> Novels { get; set; } = [];
}

public sealed class Shelf(DbContextOptions<Shelf> options) : DbContext(options)
{
    public DbSet<Author> Authors => Set<Author>();

    public DbSet<Novel> Novels => Set<Novel>();

    public DbSet<Genre> Genres => Set<Genre>();
}

public static async Task<(int Saved, bool FixedUp, int Left)> RelationshipsAsync(
    DbContextOptions<Shelf> options,
    CancellationToken cancellation
)
{
    await using var db = new Shelf(options);
    await db.Database.EnsureCreatedAsync(cancellation); // the tables, then their foreign keys and indexes

    var scifi = new Genre { Name = "Science fiction" };
    var herbert = new Author
    {
        Name = "Frank Herbert",
        Novels = [new Novel { Title = "Dune", Genres = [scifi] }, new Novel { Title = "Dune Messiah", Genres = [scifi] }],
    };
    db.Authors.Add(herbert); // Add walks the graph: the novels, the genre and the two join rows are Added too
    int saved = await db.SaveChangesAsync(cancellation); // 6: each generated key reaches its dependents in this save

    var children = new Novel { Title = "Children of Dune", AuthorId = herbert.Id };
    db.Novels.Add(children); // fix-up: the foreign key finds the tracked author
    bool fixedUp = children.Author == herbert && herbert.Novels.Contains(children); // true
    await db.SaveChangesAsync(cancellation);

    db.Authors.Remove(herbert); // Cascade: the three novels and their join rows are Deleted too
    await db.SaveChangesAsync(cancellation);
    int left = await db.Novels.CountAsync(cancellation); // 0
    return (saved, fixedUp, left);
}
```

**Navigations.** A reference navigation is a public property whose type is an entity type of the model, with a setter (public, private or `init`). A collection navigation is an `ICollection<T>`, `ISet<T>`, `HashSet<T>`, `IList<T>`, `List<T>`, `IEnumerable<T>` or `IReadOnlyCollection<T>` of one, with a setter or a collection the class creates; a missing collection is created at its first add, a `List<T>` for `IList<T>` and `List<T>` and a `HashSet<T>` by reference otherwise, and a read-only one throws `InvalidOperationException` naming the navigation. A property whose getter has a body is a navigation only when `HasOne` or `HasMany` names it.

**Conventions.** EF Core 10's, in its order. Two navigations between two types pair when each is the only candidate on its side; otherwise `[InverseProperty]` or the fluent API pairs them, and the build fails naming the candidates. A reference with a collection, or a lone navigation, is one-to-many; two references are one-to-one; two collections are many-to-many. The foreign key is the dependent's first property named `<navigation><key>`, `<navigation>Id`, `<principal type><key>` or `<principal type>Id` (case ignored), or the one `[ForeignKey]` names; with none, a shadow property `<navigation><key>` is declared. A one-to-one's dependent is the side holding the foreign key, or the one `HasForeignKey<TDependent>` or `[ForeignKey]` names, and its foreign key is unique. A relationship is required when its foreign-key properties are non-nullable, or by `[Required]` on the dependent's navigation or `IsRequired()`; a nullable foreign key under a non-nullable navigation stays optional, as in EF Core 10. A shadow foreign key is required when the dependent's reference navigation is non-nullable (`Customer Customer = null!`), so its column is `NOT NULL` and deletes cascade. Each foreign key gets an index `IX_<table>_<columns>`, unless its columns lead the primary key or another index, and a constraint `FK_<dependent table>_<principal table>_<columns>`, both shortened past 63 bytes as key names are.

**Fluent API.** `HasOne` and `HasMany` on `EntityTypeBuilder<TEntity>`, then `WithOne` or `WithMany`, then `HasForeignKey` (an expression, property names, or `HasForeignKey<TDependent>` for a one-to-one), `IsRequired`, `OnDelete` and `HasConstraintName`; `HasMany(…).WithMany(…)` takes `UsingEntity<TJoin>()` or `UsingEntity("Name")`. The fluent API wins over attributes, and attributes over conventions. The anonymous-type form of `HasForeignKey` raises IL2026 under NativeAOT, as `HasKey`'s does; the names form raises none.

**Many-to-many.** Two collections paired with each other make a join table named `<Left><Right>`, the two type names in ordinal order (`GenreNovel` above), with one column per side named `<navigation on the other side><key>` (`GenresId`, `NovelsId`), a primary key of both, two foreign keys with `Cascade` and an index on the second column. `UsingEntity("Name")` renames it; `UsingEntity<TJoin>()` maps an entity type of the model instead, whose rows are then ordinary entities. Adding an entity to either collection adds the pair's join row, and removing it deletes the row; a query, `Include` or load that fills a collection tracks the join rows it read.

**Shadow properties.** A foreign key with no CLR property lives in the tracker: read or set it with `db.Entry(note).Property("CustomerId").CurrentValue`, and query it with `EF.Property<int?>(n, "CustomerId")`, whose name must be a constant. A shadow property in an application type's key is not supported. Only a tracked entity has shadow values: an entity read with `AsNoTracking`, or built by the application, carries none, so `Update` or `Attach` of it writes its shadow foreign key as NULL (the type's zero when required) unless its reference navigation is set or `Property(...).CurrentValue` sets the key first, as in EF Core. `Entry(entity).CurrentValues` and `OriginalValues` hold a shadow property under its name too (§Concurrency tokens, Entry values).

**Delete behaviours.** `OnDelete` takes `Darkraise.Data.Metadata.DeleteBehavior`, with EF Core's seven values; the default is `Cascade` for a required relationship and `ClientSetNull` for an optional one. On tracked entities they act as in EF Core: removing a principal removes its tracked dependents under `Cascade` and `ClientCascade`, and under the others but `ClientNoAction` sets an optional dependent's foreign key and navigation to null. Removing a principal, and detaching an `Added` one, act on its dependents at once, as EF Core's default `CascadeDeleteTiming = Immediate` does. Severing a relationship (setting the navigation to null, or removing the dependent from its principal's collection) sets an optional foreign key to null at once; setting a required foreign key to null severs too. A required relationship's orphan waits for the save, as with EF Core's `DeleteOrphansTiming = OnSaveChanges` (not configurable): it keeps its state, its foreign key and its row, and the save deletes it, with what it cascades to, under `Cascade` and `ClientCascade`, unless it took a principal again first: put back into a collection, given a reference, given an explicit state (§States), or, when the severing set its foreign key to null, given that key back. An orphan severed through a navigation still holds its old foreign key, so assigning that value again (`order.CustomerId = customer.Id`) changes nothing and the save still deletes it: put it back through a navigation instead. So an order taken out of its customer's collection and put back, with a detection between, keeps its row and sends no statement; one moved to another customer is saved there. Until the save the orphan reads in the state it had (an `Unchanged` one reads `Unchanged`, where EF Core reads `Modified`), and an `Added` one keeps its key, so another entity with that key is refused until the save. It is no longer its old principal's dependent: removing that principal leaves it for the save, so it can still be given to another, and tracking that principal again (a query, `Include`, a load) does not put it back into its collection. A save deletes its orphans only after every refusal it can make first: a required `Restrict` (or other non-cascading) dependent the deletion would reach, a severed dependent of a relationship that does not cascade, a dependent of a `Deleted` principal, a duplicate key, a cancelled token; so a refused save deletes nothing (§Saving, A failed save, for a failure after the deletion). A save that still holds a required dependent without its principal under a relationship that does not cascade throws `InvalidOperationException` before any statement ("The association between {Principal} and {Dependent} through {Navigation} has been severed, and the relationship is required."). In the schema, `Cascade` writes `ON DELETE CASCADE`, `SetNull` `ON DELETE SET NULL`, `Restrict` `ON DELETE RESTRICT`, and the four others no clause (`NO ACTION`), as EF Core with Npgsql's provider does.

**Fix-up and graphs.** The context keeps navigations and foreign keys in step for the entities it tracks: tracking an entity, a query or a load connects it to the tracked entities its foreign keys name and that name it; setting a navigation or a foreign key, or changing a collection, is seen by the next change detection, which updates the other side. `Add`, `Attach` and `Update` walk the graph a root reaches and track every entity in it (`Add` as `Added`; `Attach` and `Update` by whether the key is set), all or nothing; each many-to-many pair it holds gets a join row, `Unchanged` under `Attach` and `Added` under `Add` and `Update`, so `Update` of a disconnected graph writes its links, and one that already exists fails the save as a duplicate key. An entity whose delete was saved, an `Added` one that is removed or detached, and one whose row `ReloadAsync` no longer finds leave the graph: their principals' navigations and both ends of their joins no longer hold them, and their dependents' references to them become null. They keep their own navigations, less the dependents a delete behaviour severed from them, and entities deleted together keep their navigations to each other. A navigation that refuses the change, such as a read-only collection, keeps the entity.

**After a refused detection.** A change detection that refuses a change (Saving, above) keeps what it applied before the refusal, as EF Core does: an order moved by `order.Customer = second` already holds the second customer's key and sits in its collection. Setting the navigation back, or moving the order back through both collections, is seen by the next detection and is not saved: the row keeps its old values, although one `UPDATE` may still write them, and a concurrency token can make that `UPDATE` conflict. An edit whose only step was adding the order to another collection (`second.Orders.Add(order)`), taken back by removing it there alone, leaves the order with no principal: it waits for the save as an orphan, which deletes it under a cascading relationship unless it goes back into its old collection, or takes its old customer, first. Put back after a detection (reading `Entry(order).State` is one), it keeps its row; so does a one-to-one dependent a refused edit displaced and that is set back, and a required relationship's nullable key set to null, detected and set back, which saves one `UPDATE` writing the old key. A dependent a one-to-one edit took from another principal and that is not given back is an orphan of that principal: `a.Passport = b.Passport`, refused and set back, keeps `a`'s passport and deletes the one taken from `b` at the save, as EF Core with `OnSaveChanges` does. Two cases still stay deleted, because the module never brings a `Deleted` entity back through a navigation (`PORTING.md`): an orphan the application then removes explicitly (`Remove(order)`) and puts back, and one a save deleted before it failed (§Saving, A failed save) and that is put back.

**Saving order.** A save orders its statements per row: a principal's insert before its dependents', a dependent's delete or move before its principal's delete, a join row after both sides' inserts and before either side's delete, and the release of a unique value before the statement that takes it; rows that do not depend on each other keep the order of §Saving. A cycle through an optional foreign key is broken as EF Core breaks it, by inserting that dependent with the key `NULL` and setting it with one more update; a cycle of required foreign keys throws `InvalidOperationException` before any statement, naming its path.

**Generated keys.** A dependent's insert may need its principal's key, which the database generates in the same save. On PostgreSQL each chain of such inserts and foreign-key updates is one statement of data-modifying CTEs (`WITH "c0" AS (INSERT … RETURNING …), …`), sent in the save's transaction with its `BEGIN`, whose one result row holds each member's row count and read-back values. A member that affects no row (an insert a trigger suppressed, an update that matched nothing) fails the save with `DbUpdateConcurrencyException` naming its entry, and the whole save rolls back. `UsePostgres(…, postgres => postgres.UseChainedSaves(false))` takes the provider-neutral path instead, one round trip per dependency level, each level's statements carrying the keys the previous levels read back. Either way, generated values reach the entities only after the commit.

## Queries

A set is an `IQueryable<T>`. Compose `System.Linq.Queryable` operators on it and run the query with an asynchronous terminal operator of `DataQueryableExtensions`, which keeps EF Core's names (`ToListAsync`, `FirstAsync`, `AsNoTracking`, …). The query becomes one parameterized PostgreSQL statement, cached by its shape, and its rows come back as tracked entities, untracked entities or projections:

```csharp
public sealed class Book
{
    public int Id { get; set; }

    public string Title { get; set; } = "";

    public int Year { get; set; }

    public decimal? Price { get; set; }
}

public sealed class Library(DbContextOptions<Library> options) : DbContext(options)
{
    public DbSet<Book> Books => Set<Book>();
}

public sealed record Listing(string Title, int Year);

public static async Task<(
    List<Listing> Recent,
    int Priced,
    bool SameInstance,
    EntityState Untracked,
    List<string> Streamed
)> SampleAsync(DbContextOptions<Library> options, CancellationToken cancellation)
{
    await using var db = new Library(options);
    var dune = new Book
    {
        Title = "Dune",
        Year = 1965,
        Price = 9.5m,
    };
    db.Books.AddRange(
        dune,
        new Book { Title = "Neuromancer", Year = 1984 },
        new Book
        {
            Title = "Hyperion",
            Year = 1989,
            Price = 12m,
        }
    );
    await db.SaveChangesAsync(cancellation);

    int since = 1980;
    List<Listing> recent = await db
        .Books.Where(b => b.Year >= since) // since is sent as $1, never written into the SQL
        .OrderBy(b => b.Year)
        .Select(b => new Listing(b.Title, b.Year))
        .ToListAsync(cancellation); // [Listing(Neuromancer, 1984), Listing(Hyperion, 1989)]

    int priced = await db.Books.CountAsync(b => b.Price != null, cancellation); // 2

    Book first = await db.Books.SingleAsync(b => b.Title == "Dune", cancellation); // the tracked instance: first == dune
    Book copy = await db.Books.AsNoTracking().OrderBy(b => b.Year).FirstAsync(cancellation); // a new Dune, not tracked
    EntityState untracked = db.Entry(copy).State; // Detached

    List<string> streamed = [];
    await foreach (Book book in db.Books.OrderBy(b => b.Id).AsAsyncEnumerable().WithCancellation(cancellation))
        streamed.Add(book.Title); // the stream holds the context's connection until the loop ends
    return (recent, priced, ReferenceEquals(first, dune), untracked, streamed); // streamed: Dune, Neuromancer, Hyperion
}
```

**Operators.** `Where`, `OrderBy`, `OrderByDescending`, `ThenBy`, `ThenByDescending`, `Skip`, `Take`, `Distinct` and `Select` compose in any order. An operator that follows `Skip`, `Take` or `Distinct` wraps the query so far as a derived table (`FROM (SELECT …) AS "t1"`), so `OrderBy(b => b.Id).Take(10).Where(…)` filters the ten rows, as LINQ does. `ThenBy` needs an `OrderBy` before it. `Distinct` drops the orderings before it, as in EF Core. Overloads that take an index, a comparer or a `Range` are refused. `Join`, `GroupJoin` and `SelectMany` are described under Navigations, joins and Include, `GroupBy` under Grouping and aggregates, `Union`, `Concat`, `Intersect` and `Except` under Set operations. Any other `Queryable` method (`Last`, `ElementAt`, `Reverse`, `OfType`, `Cast`, `SkipWhile`, `TakeWhile`, `Zip`, `Aggregate`, `DistinctBy` and the other `*By` operators, …) throws `NotSupportedException` naming it. A second set of the context, or a captured `IQueryable`, inside a lambda is a subquery of the same statement (Subqueries, collections and captured queries).

**Expressions.** A lambda of `Where`, `OrderBy…`, `Select`, a predicate or a selector may contain:

- mapped properties of the entity, members of a projection made earlier in the chain, `Nullable<T>.HasValue` and `.Value`, and `string.Length`;
- any subtree that names no lambda parameter (a constant, a captured variable, `request.CustomerId`, `DateTime.UtcNow`), which becomes a parameter, evaluated once per execution;
- `==`, `!=`, `<`, `<=`, `>`, `>=` and `Equals` between two values of one type; `&&`, `||`, `!`, and a `bool` column as a predicate;
- `== null`, `!= null`, `HasValue`, `string.IsNullOrEmpty`, `??` (as `COALESCE`) and `?:` (as `CASE`);
- `+`, `-`, `*`, `/` and unary `-` on numbers, `%` on integers and `decimal` (PostgreSQL has no remainder of `float` or `double`, so one is refused), and `+` on two strings, where a null string counts as empty;
- C#'s implicit widening conversions (`int` to `long`, an integer to `double`). A narrowing cast (`(int)b.Price`) is refused, because PostgreSQL rounds where C# truncates;
- `Contains(string)`, `StartsWith(string)`, `EndsWith(string)`, `ToLower()`, `ToUpper()` and `Trim()`; the overloads taking a `char`, a `StringComparison` or a `CultureInfo` are refused. A `StartsWith` or `EndsWith` argument's `%`, `_` and `\` match literally;
- `Contains(x)` over a collection value: an array (C# 14's `MemoryExtensions.Contains` form), `List<T>`, `HashSet<T>`, `SortedSet<T>`, `ICollection<T>`, `IReadOnlySet<T>`, the immutable array, list and hash set, or any `IEnumerable<T>` through `Enumerable.Contains`. It is sent as one array parameter (`x = ANY($1)`); a null collection throws `InvalidOperationException` before any I/O;
- enum comparisons, written as the underlying integer or as the member name according to the column's mapping. `<`, `<=`, `>` and `>=` on an enum stored as text are refused (C# compares the numbers, the column holds names); comparing an integer-stored enum with a text-stored one is refused; a value with no member name, sent to a text column, throws `InvalidOperationException`.

Anything else throws `NotSupportedException` naming the subexpression and the reason. Messages print a constant as its type name and a captured variable as its member name, and a value only under `EnableSensitiveDataLogging()`. A `DateTime` compared with a column must have the `Kind` saving requires for that column (`Utc` for `timestamp with time zone`, `Unspecified` otherwise), or the query throws `ArgumentException` naming the column.

**Null semantics.** Results equal LINQ to Objects': a comparison with a null value becomes `IS NULL`, `a == b` over two nullable columns also matches two NULLs, `!=` and `!` treat NULL as C# does, `Contains` over a collection holding null matches a NULL `x`, and `OrderBy` sorts NULLs first ascending and last descending (`NULLS FIRST`, `NULLS LAST`, written only where the expression can be NULL).

**Projections.** Every member of a `Select` must translate to SQL; nothing runs on the client. A query returns the entity, a scalar of any mapped type or its nullable form (enums included), a record, a type built by a constructor (`new Listing(b.Title, b.Year)`), an anonymous type, a type built by an initializer (`new Dto { Title = b.Title }`), a projection nested in another, or an entity inside a projection. Reading NULL into a target that cannot hold it (`b.Price.Value`, the `Length` of a NULL string, an `int` constructor argument) throws `InvalidOperationException` naming the member and its source expression; no shaper returns `default` for a NULL. In a NativeAOT publish, an anonymous-type or initializer projection raises the trim warning IL2026 in the code that writes it; a record or constructor projection does not.

**Terminal operators.** `ToListAsync`, `ToArrayAsync`, `AsAsyncEnumerable()`; `FirstAsync`, `FirstOrDefaultAsync`, `SingleAsync`, `SingleOrDefaultAsync`, `AnyAsync`, `CountAsync` and `LongCountAsync`, each with and without a predicate; `AllAsync` with a predicate; `SumAsync` and `AverageAsync` over `int`, `long`, `float`, `double`, `decimal` and their nullable forms, with and without a selector; `MinAsync` and `MaxAsync`, with and without a selector. Each that executes takes a `CancellationToken` last. Results and messages follow LINQ: `First` and `Single` on no row throw "Sequence contains no elements", `Single` on two rows "Sequence contains more than one element"; `SumAsync` of no row is 0; `MinAsync`, `MaxAsync` and `AverageAsync` of no row throw for a non-nullable result and return null for a nullable one; `AverageAsync` of integers is computed in `double`. `MinAsync` and `MaxAsync` take numbers, strings and date and time values, not enums. EF Core's other terminal operators are not offered. Synchronous execution (`foreach`, `ToList()`, `First()`, `Count()`) throws `NotSupportedException` naming the asynchronous method, and an extension method applied to a queryable that is not a query of a context throws `InvalidOperationException`.

**Tracking.** By default every entity a query returns, at the top level or inside a projection, is tracked as `Unchanged`. A row whose key is already tracked returns the tracked instance unchanged, whatever its state, without reading the row's other columns into it. `AsNoTracking()`, anywhere in the chain, returns new instances the context does not track. Entities read before a query failed stay tracked.

**Streaming.** `AsAsyncEnumerable()` returns rows as they arrive; each `GetAsyncEnumerator` runs the query again. The first `MoveNextAsync` takes the context's connection and holds it until the stream ends or is disposed. Meanwhile any operation that needs I/O (another query, a save with changes, a `FindAsync` the identity map cannot answer) throws `InvalidOperationException` naming the stream; `Add`, `Remove`, `Entry` and the rest of tracking keep working. A context or user transaction disposed under an open stream logs a Warning, and its connection returns (after the transaction's rollback) when the stream ends or is disposed; a `MoveNextAsync` after the context's disposal ends the stream and throws `ObjectDisposedException`.

**Execution.** A query enters the context's concurrency detector, so a second query started while one runs throws `InvalidOperationException`. Inside a user transaction it runs on the transaction's connection and sees its uncommitted rows. With `EnableRetryOnFailure`, a buffered terminal operator outside a user transaction and outside a strategy delegate is retried on a transient failure whose outcome is known, as `FindAsync` is; a stream is retried only until it hands out its first row. A query's `DatabaseException` is classified and wrapped as `FindAsync`'s is (a raw query with nothing composed is classified as a write: see Raw SQL), and cancellation surfaces as `OperationCanceledException`, never wrapped. Every failure that does not need the server (an untranslatable expression, a wrong `DateTime` `Kind`, a null collection, a disposed context, a cancelled token) is raised before a connection is rented. The SQL is logged at `Information` through the context's logger, its parameter values only under sensitive data logging, and a failure while rows are read is logged once at `Error`. A Warning is logged once per cached text for `Skip` or `Take` without an `OrderBy`, and for `First` or `FirstOrDefault` with neither an ordering nor a predicate: which rows they return is not determined.

**Parameters and the cache.** Every value of the query, constants included, is a parameter (`$1`, `$2`, …), so `b.Year > 18` and `b.Year > 21` share one text, and the only literals the module writes are `0`, `1`, `2`, `''`, the keywords `TRUE`, `FALSE` and `NULL`, and, in the date members' SQL only, `'UTC'`, `'day'` and `'second'`. Each model keeps a cache of SQL texts keyed by the query's shape and by which of its values are null; a hit skips translation. The cache holds at most 1,024 entries per model, texts and the shapes of queries that capture queries together, and evicts the least recently used eighth when it passes that; it keeps no value and no context alive. The meter `Darkraise.Data` publishes three counters, `darkraise.data.query.cache_hits`, `darkraise.data.query.cache_misses` and `darkraise.data.query.cache_evictions`, each tagged `db.context.type` with the context type's full name.

**Differences from LINQ to Objects.**

- Arithmetic overflow and division by zero raise the server's error (SQLSTATE 22003, 22012) where C# wraps or throws `DivideByZeroException`.
- `Length` counts characters where C# counts UTF-16 code units.
- `ToLower` and `ToUpper` follow the database's collation, not the current culture; `StartsWith` and `EndsWith` compare ordinally where C# compares by the current culture.
- A null argument to `Contains`, `StartsWith` or `EndsWith` is false where C# throws, so under `!` it matches every row.
- A member or method on a NULL receiver (`b.Title.Length` of a NULL title, `b.Price.Value`) is NULL, so false in a predicate, where C# throws.
- `OrderBy` of strings and `MinAsync`/`MaxAsync` of strings follow the database's collation; `OrderBy` on an enum stored as text orders by the text.
- `Distinct` drops earlier orderings, where LINQ to Objects keeps first-occurrence order.
- An ordinary index does not serve an ordering on a nullable column, because of `NULLS FIRST`; an index declared `NULLS FIRST` does.
- `NaN == NaN` is true in PostgreSQL.
- A subexpression with no lambda parameter is evaluated once per execution, not per row (`Guid.NewGuid()` in a projection).
- Decimal division and decimal `AverageAsync` carry PostgreSQL's numeric scale (16 or more significant digits), not C#'s 28.
- `float` and `double` sums depend on row order.
- A string function on a column whose store type has none (`length` of `jsonb`) fails on the server with SQLSTATE 42883, after the query was sent.
- `Trim()` sends C#'s whitespace set as a parameter, which needs a UTF-8 database.
- A query's server error inside a user transaction aborts that transaction (SQLSTATE 25P02 until it rolls back), since no savepoint is taken for a query.
- Groups arrive in no order unless the query orders them, where LINQ to Objects yields them by first occurrence; a string key groups by the database's collation; a group's `Count()` above `int.MaxValue` raises the server's 22003.
- `Min`, `Max` and `Average` of a group or a subquery over no row are NULL, which a non-nullable member refuses with the shaper's `InvalidOperationException` where C# throws its own.
- A set operation's result has no order unless the query orders it after the operation; `Union`, `Intersect` and `Except` compare strings by the database's collation; a column type with no equality (`json`) fails on the server with SQLSTATE 42883.
- `Single` and `SingleOrDefault` inside a lambda have no `LIMIT`: a second row fails the statement with SQLSTATE 21000 ("more than one row returned by a subquery used as an expression"), raised as the driver's `DatabaseException` where C# throws `InvalidOperationException`.
- `AsNoTracking`, `AsSplitQuery` and `AsSingleQuery` inside a subquery or a captured query apply to the whole query, as in EF Core; `AsSplitQuery` does not split a collection in a projection.
- A query that reads a group's elements reads a `FromSql` source twice, in one snapshot, so a volatile function in it is evaluated twice.
- A date member over a column in a predicate (`o.PlacedOn.Year == 2026`) is not served by an ordinary index on that column; compare the column with a range (`o.PlacedOn >= start && o.PlacedOn < end`) to use one. The members of a `timestamp with time zone` read the instant in UTC, whatever the session's time zone.
- Because every constant is a parameter, a statement the driver prepares may get PostgreSQL's generic plan after five executions, which cannot use a partial index whose predicate names a constant (`WHERE NOT "IsDeleted"`) and estimates `LIMIT $n` without its value; `plan_cache_mode = force_custom_plan` on the server or the role restores plans per value.

### Navigations, joins and Include

A reference navigation reads its principal through a join, and `SelectMany`, `Join` and `GroupJoin` join sets as EF Core translates them; `Include` and `ThenInclude` load related entities with the ones the query returns:

```csharp
public sealed record Pairing(string Title, string Name);

public static async Task<(
    List<string> First,
    List<Pairing> Genres,
    List<Pairing> Written,
    List<Novel> Split,
    int Fixed
)> IncludeAsync(DbContextOptions<Shelf> options, CancellationToken cancellation)
{
    await using var db = new Shelf(options);
    List<Author> authors = await db
        .Authors.Include(a => a.Novels.OrderBy(n => n.Title).Take(1)) // each author's first novel by title
            .ThenInclude(n => n.Genres)
        .OrderBy(a => a.Name)
        .ToListAsync(cancellation); // one statement: authors, novels and genres joined
    List<string> first = [.. authors.Select(a => a.Novels.Single().Title)]; // Dune, The Dispossessed

    List<Pairing> genres = await db
        .Novels.Where(n => n.Author.Name == "Frank Herbert") // a reference navigation becomes a join
        .SelectMany(n => n.Genres, (n, g) => new Pairing(n.Title, g.Name)) // through the join table
        .ToListAsync(cancellation);

    List<Pairing> written = await db
        .Novels.Join(db.Authors, n => n.AuthorId, a => a.Id, (n, a) => new Pairing(n.Title, a.Name))
        .ToListAsync(cancellation); // INNER JOIN

    List<Novel> split = await db.Novels.Include(n => n.Genres).AsSplitQuery().ToListAsync(cancellation); // two statements
    int fixedUp = authors.Sum(a => a.Novels.Count); // 4: fix-up adds every novel the context now tracks
    return (first, genres, written, split, fixedUp);
}
```

**Navigation access.** `o.Author.Name` in `Where`, `OrderBy`, `Select` or a join key adds one join per navigation path: `INNER JOIN` for a required navigation on the dependent, `LEFT JOIN` otherwise. Reading through a missing optional principal yields `NULL`, where C# would throw. An entity compared with `null` (`n.Customer == null`) tests the foreign key. A reference navigation projected as an element (`Select(o => o.Customer)`) is shaped and tracked like any entity, and is `null` when the principal is missing. A collection navigation is a join source in `SelectMany` and in `Include`; inside a predicate or a projection (`c.Orders.Any()`, `c.Orders.Count()`) it is a subquery, and as a member of a projection a joined collection (Subqueries, collections and captured queries). An entity compares with another entity by key (Entity equality).

**Joins.** `Join` with a single key or an anonymous composite key (each member compared with C#'s equality; the anonymous type raises IL2026 under NativeAOT) is an `INNER JOIN`; `GroupJoin` followed by `SelectMany(g => g.DefaultIfEmpty(), …)` is a `LEFT JOIN`; otherwise each group is a subquery over the inner sequence filtered by the key (`(c, g) => new { c.Name, N = g.Count() }`), and the groups cannot be part of the result themselves. `SelectMany` over a collection navigation (two joins through a many-to-many's join table), optionally filtered by `Where` and ended by `DefaultIfEmpty()`, is an `INNER` or `LEFT JOIN`, and over a set of the same context captured in the lambda it is a join on the lambda's predicate, or a `CROSS JOIN` with none; an inner sequence that pages is numbered per owner (`SelectMany` with a paged inner, below), and one that orders without paging is refused. An inner sequence composed with operators other than `Where` becomes a derived table. The operators after a join work over its rows, and entities in a joined row are shaped and tracked one by one.

**Include.** The include tree of a query (every `Include` and `ThenInclude`, a path named twice counted once) loads in the same statement by default: a reference include adds the navigation's join, a collection include a `LEFT JOIN` to the dependents, ordered after the query's own orderings by the root key and each collection level's key. A root that pages or is distinct is paged first, as a derived table, so the page holds the same roots as without the include, and `FirstAsync` or `SingleAsync` limits roots, not rows. When one level holds two or more collection includes, the rows multiply, and the context log writes one warning per query shape suggesting `AsSplitQuery`. A `Select` that drops an included entity throws `NotSupportedException`; `CountAsync`, `AnyAsync`, `SumAsync` and the other aggregates ignore includes, so paging code can count the query it lists. `Include` takes lambdas only, not navigation paths as strings.

**Filtered Include.** The included collection may be followed by `Where`, `OrderBy`/`ThenBy` (or `…Descending`), `Skip` and `Take`, in that order; `Skip` and `Take` number each owner's dependents with `ROW_NUMBER()`, their values parameters like any other. Including one navigation twice with different filters throws `NotSupportedException`. Under tracking, a collection also holds dependents the context tracked before, or tracks later, that the filter would exclude, as EF Core documents: the sample's `fixedUp` is 4, the two novels the filter kept and the two the later queries tracked.

**Split queries.** `AsSplitQuery()`, or `postgres.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery)` for every query of the context unless `AsSingleQuery()` overrides it, runs one statement for the roots and their reference includes, then one per collection include, each repeating the root's filter, ordering and page. Each statement's rows are read to the end before the next is sent, so a split query buffers: `AsAsyncEnumerable` yields once every statement ran. Outside a transaction the statements see the database at different moments, so rows may change between them; a collection row whose owner was not loaded is discarded. Run a split query in a `RepeatableRead` or `Serializable` transaction when the graph must be consistent. A query with no collection include is one statement either way.

### Grouping and aggregates

`GroupBy` followed by a `Select` of each group's key, aggregates or elements is one statement with `GROUP BY`:

```csharp
public sealed class Sale
{
    public int Id { get; set; }

    public string Region { get; set; } = "";

    public DateTime SoldOn { get; set; } // timestamp with time zone: a UTC instant

    public decimal Amount { get; set; }
}

public sealed class Sales(DbContextOptions<Sales> options) : DbContext(options)
{
    public DbSet<Sale> Rows => Set<Sale>();
}

public sealed record Month(int Year, int Number);

public sealed record MonthTotal(int Year, int Month, decimal Total);

public sealed record RegionTop(string Region, List<Sale> Top);

public static async Task<(List<MonthTotal> Months, List<RegionTop> Tops)> GroupingSampleAsync(
    DbContextOptions<Sales> options,
    CancellationToken cancellation
)
{
    await using var db = new Sales(options);
    db.Rows.AddRange(
        new Sale
        {
            Region = "North",
            SoldOn = new DateTime(2026, 1, 5, 9, 0, 0, DateTimeKind.Utc),
            Amount = 40m,
        },
        new Sale
        {
            Region = "North",
            SoldOn = new DateTime(2026, 1, 20, 9, 0, 0, DateTimeKind.Utc),
            Amount = 70m,
        },
        new Sale
        {
            Region = "South",
            SoldOn = new DateTime(2026, 2, 3, 9, 0, 0, DateTimeKind.Utc),
            Amount = 30m,
        },
        new Sale
        {
            Region = "South",
            SoldOn = new DateTime(2026, 2, 9, 9, 0, 0, DateTimeKind.Utc),
            Amount = 90m,
        },
        new Sale
        {
            Region = "South",
            SoldOn = new DateTime(2026, 3, 1, 9, 0, 0, DateTimeKind.Utc),
            Amount = 15m,
        }
    );
    await db.SaveChangesAsync(cancellation);

    decimal floor = 100m;
    List<MonthTotal> months = await db
        .Rows.GroupBy(s => new Month(s.SoldOn.Year, s.SoldOn.Month)) // the year and month in UTC
        .Where(g => g.Sum(s => s.Amount) >= floor) // HAVING SUM("Amount") >= $1
        .Select(g => new MonthTotal(g.Key.Year, g.Key.Number, g.Sum(s => s.Amount)))
        .OrderBy(m => m.Month)
        .ToListAsync(cancellation); // [MonthTotal(2026, 1, 110), MonthTotal(2026, 2, 120)]

    List<RegionTop> tops = await db
        .Rows.GroupBy(s => s.Region)
        .Select(g => new RegionTop(g.Key, g.OrderByDescending(s => s.Amount).Take(2).ToList())) // ROW_NUMBER() per region
        .ToListAsync(cancellation); // North: 70, 40; South: 90, 30
    return (months, tops);
}
```

**Keys.** A key is one value, an anonymous type, a record or a type built by a constructor (`new Month(s.SoldOn.Year, s.SoldOn.Month)`); each part may read a reference navigation (`o.Customer.Name`, which joins), a date member or any expression of the Expressions list. The element-selector overload (`GroupBy(o => o.CustomerId, o => o.Total)`) and the result-selector overload (`GroupBy(o => o.CustomerId, (k, g) => new { k, N = g.Count() })`) translate too, and `GroupBy(o => 1)` makes one group of every row. A value inside a key is one parameter, written once in `GROUP BY` and in the select list.

**Aggregates.** `Count`, `LongCount`, `Sum`, `Min`, `Max` and `Average`, with and without a predicate or a selector, each optionally over `Where`, `Select` and `Distinct` in that order (`g.Where(o => o.Total > t).Sum(o => o.Total)`, `g.Select(o => o.Note).Distinct().Count()`). A filter is written as a `CASE` inside the aggregate and `Distinct` as `DISTINCT` inside it, a NULL counted once as LINQ counts it. `Sum` over no row is 0, as in C#.

**Operators around the groups.** A `Where` over the groups before the `Select` (`Where(g => g.Count() > n)`), or a `Where` over the `Select`'s result, is `HAVING`. `OrderBy`, `Skip` and `Take` after the `Select` order and page the groups. `CountAsync`, `LongCountAsync` and `AnyAsync` directly after `GroupBy` count the groups. A subquery over another set inside the `Select` or a `Where` over the groups (`Others = db.Orders.Count(o => o.PlacedOn.Year == g.Key)`) reads the grouped select as a derived table. `GroupJoin` with a result selector that reduces its group (`(c, g) => new { c.Name, N = g.Count() }`) reads each use of the group as a subquery.

**Elements of a group.** A `Select` directly over the groups may read their elements: `g.OrderByDescending(s => s.Amount).Take(2).ToList()`, `g.ToList()`, `g.Select(o => o.Total).ToArray()`, an element `g.OrderBy(…).First()`, and one value of one element, `g.OrderBy(…).First().Total`. The groups are a derived table, joined to the source numbered with `ROW_NUMBER() OVER (PARTITION BY <key>)`, every count a parameter; one value of one element is a scalar subquery. Elements are read only in that `Select`: reading one in a `Where` or `OrderBy` over the groups is refused ("read the element in the Select, then filter"), and so is reading elements when the source of the `GroupBy` pages. A `FromSql` source is read twice in such a statement, within one snapshot, so a volatile function in it is evaluated twice.

**Refused**, before any I/O: a query whose result is the groups themselves (`GroupBy(…).ToListAsync()`: "a GroupBy must be followed by a Select of each group's Key, aggregates or elements"); `g.Any`, `g.All` and `g.Contains`; a key that is an entity; an overload taking a comparer; any operator other than `Where`, `Select` and `Distinct` between a group and its aggregate.

### Set operations

`Union`, `Concat` (`UNION ALL`), `Intersect` and `Except` combine two queries of scalars, of one entity type or of one projected type: `db.Customers.Where(…).Union(db.Customers.Where(…))`. Each operand keeps its own `ORDER BY … LIMIT` inside its parentheses when it pages, and the operators after the operation (`Where`, `OrderBy`, `Skip`, `Take`, `Select`, `Include`) read its result as a derived table. Entities from an operation are tracked once per key; an operand rooted in `Database.SqlQuery<T>` makes the operation track nothing. Parts whose store types differ (`varchar(20)` and `text`) are cast to one type.

Refused before any I/O: operands whose shapes differ (an enum stored as text against one stored as an integer, two entity types through `Union<object>`, an entity against an object built with the entity's class, two initializers binding different members), an overload taking a comparer, an in-memory collection as an operand, and an operand with an `Include` ("Include applies after the set operation"). An operand that is a query of another context throws `InvalidOperationException`.

### Subqueries, collections and captured queries

A sequence inside a lambda (a collection navigation, a skip navigation, a set of the same context, a captured query) becomes a subquery or a join of the same statement:

```csharp
public sealed class Author
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public List<Novel> Novels { get; set; } = [];
}

public sealed class Novel
{
    public int Id { get; set; }

    public string Title { get; set; } = "";

    public int Year { get; set; }

    public int AuthorId { get; set; }

    public Author Author { get; set; } = null!;
}

public sealed class Shelf(DbContextOptions<Shelf> options) : DbContext(options)
{
    public DbSet<Author> Authors => Set<Author>();

    public DbSet<Novel> Novels => Set<Novel>();
}

public sealed record AuthorTitles(string Name, int Count, List<string> Titles);

public static async Task<(List<string> Recent, List<AuthorTitles> Listed, List<string> Earlier)> SubqueriesSampleAsync(
    DbContextOptions<Shelf> options,
    CancellationToken cancellation
)
{
    await using var db = new Shelf(options);
    db.Authors.AddRange(
        new Author
        {
            Name = "Le Guin",
            Novels =
            [
                new() { Title = "The Dispossessed", Year = 1974 },
                new() { Title = "The Lathe of Heaven", Year = 1971 },
            ],
        },
        new Author { Name = "Gibson", Novels = [new() { Title = "Neuromancer", Year = 1984 }] },
        new Author { Name = "Banks" }
    );
    await db.SaveChangesAsync(cancellation);

    int after = 1980;
    List<string> recent = await db
        .Authors.Where(a => a.Novels.Any(n => n.Year > after)) // WHERE EXISTS (SELECT 1 FROM "Novel" ...)
        .Select(a => a.Name)
        .ToListAsync(cancellation); // [Gibson]

    List<AuthorTitles> listed = await db
        .Authors.OrderBy(a => a.Name)
        .Select(a => new AuthorTitles(
            a.Name,
            a.Novels.Count(), // a scalar subquery
            a.Novels.OrderBy(n => n.Year).Select(n => n.Title).ToList() // a LEFT JOIN in the same statement
        ))
        .ToListAsync(cancellation); // Banks 0 []; Gibson 1 [Neuromancer]; Le Guin 2 [The Lathe of Heaven, The Dispossessed]

    IQueryable<Novel> early = db.Novels.Where(n => n.Year < after); // captured: spliced into the statement below
    List<string> earlier = await db
        .Authors.Where(a => early.Any(n => n.AuthorId == a.Id))
        .Select(a => a.Name)
        .ToListAsync(cancellation); // [Le Guin]
    return (recent, listed, earlier);
}
```

**Subqueries in a lambda.** `Any`, `All`, `Count`, `LongCount`, `Sum`, `Min`, `Max`, `Average` and `Contains` over a sequence, in any lambda (a predicate, an ordering, a projection, a join key), are an `EXISTS` or a correlated scalar subquery. The sequence is a collection or skip navigation (`c.Orders`, `p.Tags`), a set of the context filtered by the outer row (`db.Orders.Where(o => o.CustomerId == c.Id)`), or a captured query, composed with any operator of this section, paging, `Distinct`, joins and grouping included. `Min`, `Max` and `Average` over no row are NULL: `null` in a nullable member, the shaper's `InvalidOperationException` in a non-nullable one. `ids.Contains(o.CustomerId)` over a subquery matches a NULL value exactly when the subquery yields a NULL, as LINQ does. One element's value (`c.Orders.OrderBy(o => o.PlacedOn).Select(o => o.Total).First()`) is a scalar subquery with `LIMIT 1`; `FirstOrDefault` and `SingleOrDefault` of a non-nullable number or `bool` default to 0 or `false`, and of another non-nullable value type (`Guid`, `DateTime`, an enum) are refused, asking for the nullable form (`Select(o => (Guid?)o.Id).FirstOrDefault()`). An `Include` inside a subquery is ignored.

**`SelectMany` with a paged inner.** `c.Orders.OrderByDescending(o => o.PlacedOn).Take(2)` (with `Where`, `ThenBy`, `Skip` and `DefaultIfEmpty` too) joins a derived table numbered with `ROW_NUMBER()` per owner, every count a parameter. An inner that orders without paging is refused ("order the result after the SelectMany"), and so is a paged inner whose lambdas read the outer row (`c.Orders.Where(o => o.Total > c.MinTotal).Take(3)`), which would need `LATERAL`.

**Collections and one element in a projection.** A member of a `Select`, or its whole result, may be a collection: a collection or skip navigation, bare or composed with `Where`, `OrderBy`/`ThenBy`, `Skip`, `Take` and one `Select` to an entity or a scalar, optionally ended by `ToList()` or `ToArray()`. It is a `LEFT JOIN` in the same statement, and the result arrives as a `List<T>`, a `T[]` or the navigation's collection type, each collection in its own order; an owner with no element gets an empty one. `c.Orders.OrderByDescending(o => o.PlacedOn).FirstOrDefault()` (or `First()`) is the latest order, or `null` when there is none. A root that pages is paged before the collections join, so `Take(3)` returns three results with their whole collections, and `FirstAsync` returns one whole result. After such a `Select`, `Where`, `OrderBy`/`ThenBy`, `Skip`, `Take` and a further `Select` work on the other members; `CountAsync` and the other scalar terminals count results with no join. Entities in a collection are tracked and identity-resolved like any entity of a result; no navigation is marked loaded.

Refused before any I/O: a collection of objects, of enums or of collections, or one inside a nested object ("a collection in a projection holds entities or scalars, and is a direct member of the result"); after a `Select` with a collection, `Distinct`, `GroupBy`, `Join`, `GroupJoin`, `SelectMany`, a set operation, and reading the collection as a sequence (`Where(x => x.Orders.Any())`: "filter on the navigation before the Select").

**Captured queries.** A query held in a variable typed `IQueryable<T>` and used inside a lambda (`early.Any(n => n.AuthorId == a.Id)`) is spliced into the statement before the cache lookup, with its own values as parameters, so two executions with different values share one text. Operators composed on it inside the lambda (`early.Where(n => n.Year > y).Any(…)`) are spliced too, and a captured query may itself capture one. A null captured query throws `InvalidOperationException`, and so do a query of another context and captured queries nested more than 32 deep (a query that captures itself); an `IQueryable<T>` that is not a query of this module (`list.AsQueryable()`) throws `NotSupportedException`, as does a query held in a variable of another type (`IEnumerable<int> ids = db.Customers.Select(c => c.Id)`: "a query used inside a query must be held in a variable typed IQueryable<T>"). `FromSql` called inside a lambda is refused ("build the FromSql query outside the lambda and capture it"); a `FromSql`, `FromSqlRaw`, `SqlQuery` or `SqlQueryRaw` query of another context, joined or captured, throws `InvalidOperationException`. `AsNoTracking`, `AsSplitQuery` and `AsSingleQuery` apply to the whole query wherever they are written: a captured query built with `AsNoTracking()` and used only in a predicate makes the outer query's entities untracked.

**Splitting and side-by-side collections.** `AsSplitQuery` does not split a collection in a projection; only `Include` splits. Two or more collections in one projection multiply each other's rows, so the context log writes a Warning once per query text naming them ("load one collection per query"), whatever the splitting behaviour; with split queries asked for (`AsSplitQuery` or the context's default), one projected collection gets a Warning of its own saying it loads in the same statement.

### Entity equality

`==`, `!=` and `Equals` between two entities of one entity type compare their keys: `o.Customer == o.Backup` reads both foreign keys with no join, and two absent entities are equal, as two `null`s are. `o.Customer == customer`, with a captured entity, sends each key part as a parameter read from the instance (tracked or not); a null `customer` tests the foreign key with `IS NULL`. `c.Orders.Contains(order)` and `db.Orders.Where(…).Contains(order)` are an `EXISTS` on the key. Refused: entities of different types, a keyless entity type, an in-memory collection of entities (`list.Contains(o.Customer)`), and an entity as a `GroupBy`, `OrderBy` or join key; a captured value whose runtime type is not the entity type throws `InvalidOperationException` before any I/O.

### Date and time members

| Type and store type | Members | SQL |
|---|---|---|
| `DateTime` on `timestamp`; `DateOnly` on `date` | `Year`, `Month`, `Day`, `DayOfYear`, `DayOfWeek`; `DateTime` also `Hour`, `Minute`, `Second` | `EXTRACT(YEAR FROM x)::integer`, … ; `Second` truncates the fraction first |
| `DateTime` or `DateTimeOffset` on `timestamp with time zone` | the same | the same over `x AT TIME ZONE 'UTC'` |
| `TimeOnly` on `time` | `Hour`, `Minute`, `Second` | as above |
| `DateTime` on `timestamp` | `Date` | `date_trunc('day', x)` |
| `DateTime` on `timestamp with time zone` | `Date` | `date_trunc('day', x, 'UTC')`, read back with `Kind` `Utc` |
| `DateTimeOffset` | `Date` | `date_trunc('day', x AT TIME ZONE 'UTC')`, a `DateTime` of unspecified kind |
| `DateTime` | `DateOnly.FromDateTime(x)` | `x::date`, over `AT TIME ZONE 'UTC'` for `timestamp with time zone` |

The members compose wherever a value does (a `GroupBy` key, `Where`, `OrderBy`, a projection), also through `Nullable<T>.Value`. `DayOfWeek` is the enum, 0 for Sunday. An instant is always converted with the literal `'UTC'`, so the session's time zone never enters a result, and a `DateTimeOffset` is read with offset zero, so C#'s members see the same clock. A `DateTime` compared with a `Date` result must have the `Kind` of its store type (`Utc` for the `timestamp with time zone` form, `Unspecified` otherwise), or the query throws `ArgumentException` before any I/O. `AddDays` and the other date methods, `Millisecond`, `Ticks`, `TimeOfDay` and `TimeSpan` members are refused.

### Explicit loading

`Entry(entity).Reference(…)` and `Entry(entity).Collection(…)` load one navigation of a tracked entity on demand:

```csharp
public static async Task<(bool Before, int Loaded, int Matching, List<string> Genres)> ExplicitLoadingAsync(
    DbContextOptions<Shelf> options,
    CancellationToken cancellation
)
{
    await using var db = new Shelf(options);
    Author herbert = await db.Authors.SingleAsync(a => a.Name == "Frank Herbert", cancellation); // no novels yet

    CollectionEntry<Author, Novel> novels = db.Entry(herbert).Collection(a => a.Novels);
    bool before = novels.IsLoaded; // false
    await novels.LoadAsync(cancellation); // herbert.Novels now holds both novels, and IsLoaded is true

    int matching = await novels.Query().CountAsync(n => n.Title.StartsWith("Dune M"), cancellation); // 1, loads nothing

    Novel dune = herbert.Novels.Single(n => n.Title == "Dune");
    await db.Entry(dune).Collection(n => n.Genres).LoadAsync(cancellation); // through the join table
    return (before, herbert.Novels.Count, matching, [.. dune.Genres.Select(g => g.Name)]);
}
```

`LoadAsync` queries the principal by the foreign key, the dependent of a one-to-one by the entity's key, or the dependents of a collection (through the join table of a many-to-many); the results are tracked and fixed up, and `IsLoaded` becomes true. It does nothing when `IsLoaded` is already true, and sends nothing when the value it loads by is missing (a `null` foreign key, a key still to be generated). `Query()` returns the load's query, uncomposed and unexecuted, to compose and run like any query. Both throw `InvalidOperationException` on an entity the context does not track. There is no lazy loading.

### Bulk updates and deletes

`ExecuteUpdateAsync` and `ExecuteDeleteAsync` end a query and change every row it selects in one parameterized statement, loading no entity and returning the number of rows:

```csharp
public sealed class Ticket
{
    public int Id { get; set; }

    public string Queue { get; set; } = "";

    public int Priority { get; set; }
}

public sealed class Desk(DbContextOptions<Desk> options) : DbContext(options)
{
    public DbSet<Ticket> Tickets => Set<Ticket>();
}

public static async Task<(int Raised, int Moved, int Deleted)> BulkSampleAsync(
    DbContextOptions<Desk> options,
    CancellationToken cancellation
)
{
    await using var db = new Desk(options);
    db.Tickets.AddRange(
        new Ticket { Queue = "billing", Priority = 1 },
        new Ticket { Queue = "billing", Priority = 2 },
        new Ticket { Queue = "billing", Priority = 9 },
        new Ticket { Queue = "spam", Priority = 1 }
    );
    await db.SaveChangesAsync(cancellation);

    string queue = "billing";
    int urgent = 5;
    // Direct: UPDATE "Tickets" AS "t0" SET "Priority" = "t0"."Priority" + $1 WHERE "t0"."Queue" = $2 AND "t0"."Priority" < $3
    int raised = await db
        .Tickets.Where(t => t.Queue == queue && t.Priority < urgent)
        .ExecuteUpdateAsync(set => set.SetProperty(t => t.Priority, t => t.Priority + 1), cancellation); // 2 rows

    // Keyed, because the source is paged: UPDATE "Tickets" AS "u" SET "Queue" = $1
    // FROM (SELECT "t0"."Id" AS "k0" FROM "Tickets" AS "t0" ORDER BY … LIMIT $2) AS "s" WHERE "u"."Id" = "s"."k0"
    int moved = await db
        .Tickets.OrderByDescending(t => t.Priority)
        .ThenBy(t => t.Id)
        .Take(1)
        .ExecuteUpdateAsync(set => set.SetProperty(t => t.Queue, "escalated"), cancellation); // 1 row

    string junk = "spam";
    int deleted = await db.Tickets.Where(t => t.Queue == junk).ExecuteDeleteAsync(cancellation); // 1 row
    return (raised, moved, deleted); // the four tracked tickets still hold the values they were added with
}
```

`ReadmeQueries.Bulk` runs this code against PostgreSQL. `UpdateSettersBuilder<TSource>` is in `Darkraise.Data.Query`; `ExecuteUpdateAsync` takes EF Core 10's signature, a delegate that calls `SetProperty` once per property with a value or with a lambda over the row, and runs that delegate once per call. A statement's text is cached by the query's shape as a query's is, and every value, a constant in a lambda included, is a parameter.

**The source** is any query whose element is an entity of the model mapped to a table. `Include`, `AsNoTracking`, `AsSplitQuery` and `AsSingleQuery` on it change nothing, an ordering that pages nothing is dropped, and a paged source with no total order logs the paging Warning as a query does.

**Two forms.**

| Form | When | Text |
|---|---|---|
| direct | the source is one table and a predicate: no join, no `Skip` or `Take`, no `Distinct`, no set operation, no raw SQL root, and no set value that needs a join. A collection subquery (`a.Entries.Any(…)`, `a.Entries.Sum(e => e.Amount)`) is correlated to the row and stays direct | `UPDATE "T" AS "t0" SET … WHERE …` and `DELETE FROM "T" AS "t0" WHERE …` |
| keyed | anything else: a reference navigation in the filter or in a set value (`a.Branch.Name`), a page, `Distinct`, `Concat`, `Union`, `SelectMany`, a composed `FromSql` | `UPDATE "T" AS "u" SET … FROM (SELECT …) AS "s" WHERE "u"."Id" = "s"."k0"` and `DELETE FROM "T" AS "u" USING (SELECT …) AS "s" WHERE …`: the source becomes a derived table of the target's key columns, one `AND` per column of a composite key |

In the keyed form a set value is still written in the `SET` list and reads the element's own columns from the target row (`"u"."Balance"`); only what that row does not hold, a column of a joined table, travels through the derived table (`"s"."v0"`). A derived table may hold a key more than once (a `Concat`): the row is changed once and counted once.

**Set values.** A property is written `e => e.Property` or `e => EF.Property<T>(e, "Name")` and names a mapped scalar property of the element, shadow and key properties included. A value is typed against its column as the right-hand side of `e.Property == value` is: an enum by its storage, and a `DateTime` whose `Kind` does not match the column refused before any I/O. NULL into a column that refuses it is the server's error (SQLSTATE 23502), as is an expression whose SQL type the column does not take (SQLSTATE 42804).

**Refused** before a connection is rented. With `NotSupportedException` naming the expression: an element that is not an entity (a projection, a grouped query, a `SqlQuery<T>` row); an entity type mapped to a view; a keyless entity type in a query that needs the keyed form, since that form joins on the key; a property lambda that is not a mapped scalar property of the element (a navigation, a navigation's property, a method call). With `InvalidOperationException`: no `SetProperty` call, the same property set twice, and the row version as a target.

**What a keyed statement does not re-check.** Under READ COMMITTED a statement that meets a row another transaction is changing waits, then continues with the row's newest version. A direct statement re-checks its predicate against that version and computes its values from it. A keyed statement chose its rows and read its joined values in the statement's snapshot: a row changed and committed while the statement waited is still updated or deleted, although it may no longer match the query, and a value read through a navigation is the one of the foreign key the snapshot held. The element's own columns are read from the newest version, so `Balance = a.Balance * a.Branch.Rate` does not lose a committed change of `Balance`. The exception is an element whose own columns come from a raw SQL root (the root itself, or a set operation with such an operand): on PostgreSQL its set values read the root's row from the snapshot and overwrite a change committed meanwhile, while MySQL, and SQL Server without `READ_COMMITTED_SNAPSHOT`, read that row as committed when the lock is released (with the setting on it is not tested); and a root that returns one key twice with different values updates the row from one of them. A caller who needs the re-check writes the statement over a plain filter, or runs it in a transaction at `RepeatableRead`, where the server refuses it with SQLSTATE 40001.

**Execution.** A bulk statement executes as `ExecuteSqlAsync` with holes does (§Raw SQL): outside a user transaction it is one statement in autocommit, retried on a transient failure under `EnableRetryOnFailure` and never when its outcome is unknown; inside one it runs in a save savepoint, so a statement the server refuses leaves the transaction usable. A failure is the driver's `DatabaseException` (a `DatabaseServerException` with its SQLSTATE), never a `DbUpdateException`. A statement that matches no row returns 0, and a count over `int.MaxValue` returns `int.MaxValue` and logs a Warning. A cancelled statement throws `OperationCanceledException`; one cancelled after it was sent may have run.

**The tracker and foreign keys.** A bulk statement never reads or changes the tracker: an entity the context tracks keeps its values, its snapshot and its state, and a later save writes from them. It checks and advances no concurrency token either: filter on a token in `Where` and set it with `SetProperty` where that is wanted (the row version changes with every `UPDATE`, §Concurrency tokens). Foreign keys are the database's to enforce: a delete the schema restricts fails with SQLSTATE 23503, a cascading one cascades on the server, and the client-side delete behaviours do not run.

## Raw SQL

SQL text enters through EF Core's names. On a set, `FromSql` and `FromSqlRaw` return its entities, tracked as a set's query is (`AsNoTracking` turns that off). `Database.SqlQuery<T>` and `SqlQueryRaw<T>` return any `T`, never tracked: a keyed or keyless entity type of the model, a class with a public parameterless constructor and settable properties (no positional records), or a scalar, read from the column `"Value"`. `Database.ExecuteSqlAsync` and `ExecuteSqlRawAsync` run text that returns no rows the caller reads and return the rows affected. The sample runs over the Queries section's `Library`:

```csharp
await using var db = new Library(options);
int since = 1980;
List<Book> recent = await db
    .Books.FromSql($"SELECT * FROM \"Books\" WHERE \"Year\" >= {since}") // since is sent as $1
    .OrderBy(b => b.Year) // FROM (SELECT * FROM "Books" WHERE "Year" >= $1) AS "t0" ORDER BY …
    .ToListAsync(cancellation); // Neuromancer, Hyperion, tracked as a set's query is

List<int> years = await db
    .Database.SqlQuery<int>($"SELECT \"Year\" AS \"Value\" FROM \"Books\" ORDER BY \"Year\"") // sent as written
    .ToListAsync(cancellation); // [1965, 1984, 1989]: a scalar is read from the column "Value"

decimal rate = 1.1m;
int repriced = await db.Database.ExecuteSqlAsync(
    $"UPDATE \"Books\" SET \"Price\" = \"Price\" * {rate} WHERE \"Price\" IS NOT NULL",
    cancellation
); // 2

int seeded = await db.Database.ExecuteSqlRawAsync(
    "INSERT INTO \"Books\" (\"Title\", \"Year\") VALUES ('Solaris', 1961); DELETE FROM \"Books\" WHERE \"Year\" < 1962",
    cancellation
); // 2: a text with no hole runs as a script and returns the sum of its statements' counts
```

**Holes.** Each interpolated value of a `FormattableString`, and each `{n}` of a raw text, is a parameter, numbered `$1`, `$2`, … by first appearance; nothing a caller passes is written into the SQL. A hole's type comes from its value's runtime type: a scalar, an enum (sent as its number) or an array of them, whose null elements are kept in order. A null hole is sent with no type, and the server infers it from where it stands. A `List<T>` hole is refused (pass `.ToArray()`), as is an alignment or format in a hole (`{0,5}`, `{0:x}`) and an argument no hole uses; a `string[]` passed alone to a raw form is spread over the holes by C#, so pass `(object)tags` to send it as one array. `{{` and `}}` are literal braces. The text is not parsed: quotes, comments and the text's own `$n` are not inspected or rewritten.

**Composition.** A raw query with no operator is sent as written. Composing an operator (`Where`, `OrderBy`, `Select`, `Include`, `Count`, …) makes the text a derived table, `FROM (<text>) AS "t0"`, so the text must then stand as a subquery: a trailing semicolon fails, and a data-modifying statement (`INSERT … RETURNING`, a data-modifying `WITH`) runs only with nothing composed. Both forms match columns by exact name, and PostgreSQL folds an unquoted alias to lower case, so write `AS "Value"`; a result that lacks a mapped column, or has it twice, throws `InvalidOperationException` naming it. Types differ: a composed query applies the module's read casts, an uncomposed one applies none, so a column the driver does not read as its property's type (`citext`, a PostgreSQL enum, `numeric` for an integer, `date` for a `DateTime`) throws `InvalidCastException` naming the column and its server type. Cast it in the text (`"Name"::text AS "Name"`) or compose an operator.

**Keyless entity types.** `HasNoKey()` registers a type that is read like an entity and never tracked, saved or found: `Add`, `Attach`, `Remove` and `FindAsync` throw `InvalidOperationException` ("has no key, so it is read only"). `ToView("name")` maps it to a view that queries read and the ensure operations never create; `ToView(null)` gives it no table, so it is read only through raw SQL. `ToView` without `HasNoKey()` fails the model build, `[Key]` with `HasNoKey()` is keyless (the fluent call wins), and EF Core's `[Keyless]` is written `HasNoKey()`.

**Failures and retries.** A composed raw query is classified, wrapped and retried as a LINQ query is. A raw query with nothing composed, the only form in which a data-modifying statement can run, is classified as a one-statement save (the table under Saving): once its statement was sent it throws the driver's exception unchanged, and it is retried only for a failure before the statement was sent or one by which the server applied nothing (a deadlock), for the buffered operators and the opening of a stream alike; a `CALL`, or a PostgreSQL `DO` block, is the exception (Procedures, below). That holds for a plain `SELECT` too, which is then not retried after a connection breaks while its rows are read: compose an operator, or retry in the caller, when the text only reads. Beyond a leading `CALL` or `DO` the module does not inspect the text, so a text that writes through a function (`SELECT place_order({id})`) is classified by its form alone: run it with nothing composed, or through `ExecuteSqlAsync`, so that it is never sent twice. An uncomposed statement cancelled after it was sent throws `OperationCanceledException`, as every query does, and may have run; on SQL Server, and for a `CALL` or a `DO` block, its inner exception then carries `OutcomeUnknown`. A query reads the first result of its text. The results after it are read to their end and dropped before a list returns, or at the end of a stream, so a procedure that fails after its first result set fails the query; a stream left early does not see that error.

**ExecuteSql.** A text with holes is one statement, sent with the extended protocol; a second statement in it fails on the server (SQLSTATE 42601; SQL Server runs it, see its section). A text with no hole runs as a script through the simple-query protocol: any number of statements, and the result is the sum of their row counts (a `SELECT` counts its rows, a command whose tag has no number counts 0, and a text that changes no row returns 0). A count over `int.MaxValue` returns `int.MaxValue` and logs a Warning. Outside a user transaction the statement runs through the context's retrying strategy as `SaveChangesAsync` does: a transient failure is retried and an outcome-unknown one never is. Inside a user transaction it runs in a save savepoint, rolled back to on failure, so the transaction stays usable. A script is the caller's as a whole: a hole-less text holding `BEGIN`, `COMMIT` or `ROLLBACK` defeats both the retries (a retried script repeats what it committed) and the savepoint. A failure throws the driver's `DatabaseException`, rewrapped only when the classification changes a flag, never `DbUpdateException`; cancellation throws `OperationCanceledException`. Every form enters the context's concurrency detector and logs its SQL at `Information`, its values only under sensitive data logging. A script has no parameters: any value in it is part of its text, which is logged as written, so keep secrets such as a password in `ALTER ROLE` out of a hole-less text when the log must not hold them.

**Procedures.** A procedure can commit a part of its work and then fail, and neither the answer nor the error tells, so outside a user transaction a raw text whose first word after white space and comments is `CALL`, on PostgreSQL and MySQL, or `DO`, on PostgreSQL, is never sent twice: every failure after it was sent, a duplicate key included, has `OutcomeUnknown` true and `IsTransient` false, `EnableRetryOnFailure` does not repeat it, and the drivers skip their own second run of a stale prepared statement. (SQL Server's rule covers every raw text: §SQL Server provider.) To keep the retries for a procedure that does not commit by itself, call it inside a transaction of your own in `CreateExecutionStrategy().ExecuteAsync`. Two cases the module cannot see: a `CALL` or a `DO` further on in a text without holes is retried as a plain text; and on MySQL a procedure that runs `COMMIT` inside your transaction commits that transaction too, which a later deadlock hides, so a retrying strategy repeats the whole delegate. Call a procedure that commits by itself first in its text, and outside both a transaction and a retried delegate.

## Schema creation

`Database.EnsureCreatedAsync` creates the model's tables, and `EnsureDeletedAsync` drops them; with `ManageDatabase()` on the provider they also create and drop the database. They are for tests, samples and tools, not migrations:

```csharp
var options = new DbContextOptionsBuilder<Library>()
    .UsePostgres(source, postgres => postgres.ManageDatabase()) // the maintenance database is "postgres"
    .Options;
await using var db = new Library(options);
bool created = await db.Database.EnsureCreatedAsync(cancellation); // true: the database, then "Books"
bool again = await db.Database.EnsureCreatedAsync(cancellation); // false: everything exists, no DDL runs
db.Books.Add(new Book { Title = "Dune", Year = 1965 });
await db.SaveChangesAsync(cancellation); // "Id" is an identity column
bool deleted = await db.Database.EnsureDeletedAsync(cancellation); // true: the database is dropped
bool gone = await db.Database.EnsureDeletedAsync(cancellation); // false: nothing to drop
```

**EnsureCreatedAsync.** When none of the model's tables exists, it creates every entity type's table (keyless ones with a table included, `ToView` types never) with its columns, store types, nullability, identity, default SQL, primary key and indexes (join tables, shadow columns and foreign-key indexes included), after `CREATE SCHEMA IF NOT EXISTS` for each schema the model names, then adds each foreign key with `ALTER TABLE … ADD CONSTRAINT … FOREIGN KEY … REFERENCES`, and returns `true`. When every table exists it returns `false` and runs no DDL, so a database created before its model gained relationships keeps its tables without the new columns and constraints: drop it and create it again until migrations arrive. When only some exist it throws `InvalidOperationException` naming the existing and the missing tables (`Existing: "Loan". Missing: "Note", "Shelf".`, in model order) and creates nothing. A view, index or sequence with a table's name counts as existing (PostgreSQL's `to_regclass` finds it). An identity integer, an `OnAdd` property of `short`, `int` or `long` with no default SQL, becomes `GENERATED BY DEFAULT AS IDENTITY`; any other generated property needs `HasDefaultValueSql` (`gen_random_uuid()` for a `Guid` that is not the sole key), or the call fails before any statement, since saving would insert NULL into it. An `OnAddOrUpdate` property's default SQL sets its value on insert only: computed columns are not created.

**EnsureDeletedAsync.** It drops exactly the model's tables in one `DROP TABLE IF EXISTS`, without `CASCADE`, and returns `true` when any of them existed, `false` otherwise. It never drops a schema, and it never forces: a view or a foreign key the model does not own that depends on a table makes it fail with nothing dropped. So does a view, index or sequence with a table's name, which `DROP TABLE` refuses as not a table.

**Transactions and concurrency.** Each operation refuses to run inside the context's transaction (`InvalidOperationException`), and runs its statements in one transaction of its own, so a failed `EnsureCreatedAsync` leaves no table behind. It first takes a transaction-scoped advisory lock keyed by each schema the model names, then one keyed by the model's table names, so concurrent calls on one model run one after the other, and models that share a schema do not race on creating it: of two `EnsureCreatedAsync` calls started together, one returns `true` and the other `false`. Under `EnableRetryOnFailure` a transient failure replays the whole operation. In tables mode a model with no table returns `false` from both and runs nothing. Both enter the context's concurrency detector, and every statement is logged through the context's logger.

**Identifier lengths.** PostgreSQL truncates names longer than 63 bytes of UTF-8; MySQL's limit is 64 characters, and the MySQL provider counts characters where this paragraph counts bytes; SQL Server's limit is 128 characters. A key or index name the conventions generate (`PK_<table>`, `IX_<table>_<columns>`) is shortened when the model is built, to its first bytes, `_` and 8 hex digits of the SHA-256 of the full name, at most 63 bytes. An explicit key or index name, a table, column, schema or database name over the limit, or two names colliding in one schema, fails `EnsureCreatedAsync` before any statement, naming each.

**Database mode.** `UsePostgres(…, postgres => postgres.ManageDatabase())` (or `ManageDatabase("template1")` to name the maintenance database, `postgres` by default) needs a connection string that names a database. `EnsureCreatedAsync` then creates that database first when it is missing, from a connection to the maintenance database, and creates the tables in it; the database is created outside any transaction, so when its tables then fail it stays, and the next call creates them. `EnsureDeletedAsync` closes the source's idle pooled connections and drops the database, without `WITH (FORCE)`: while another session is connected to it, the server refuses (SQLSTATE 55006) and the database stays. A database that a concurrent caller created or dropped first counts as present or absent. Without `ManageDatabase()`, no ensure operation creates or drops a database.

## Ports and review

A file adapted from an origin opens with three lines, and the origin's link is added to `THIRD-PARTY-NOTICES.md` in the same change:

```
// Origin: https://github.com/npgsql/npgsql/blob/v10.0.0/src/Npgsql/Internal/NpgsqlReadBuffer.cs
// Version: Npgsql 10.0.0, adapted for Darkraise.Data.
// Licence: PostgreSQL License (THIRD-PARTY-NOTICES.md).
```

`PortedFileHeaderTests` checks the three lines and the notice, and convicts a file here that opens with the one-line `// Ported from` form.

Gate 9, "Data review", of `docs/dforge/gates.md` asks the reviewer of every change under this folder for the TLS default mode and its certificate validation, that log calls, exception messages and `ToString` overrides carry no credential or parameter value unless an option opts in, that every query value becomes a parameter with only dialect-quoted identifiers spliced into SQL, and which files were adapted from which origin.

## Suppressions

| Member | Rule id | Justification |
|---|---|---|

A row is added here and to `SuppressAllowed` in one change.

## Design

`docs/dforge/specs/2026-11-29-data-architecture-design.md`
