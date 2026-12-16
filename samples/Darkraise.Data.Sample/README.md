# Darkraise data sample

`darkraise-data-sample` is a console app that uses the data module (`Darkraise.Data`) the way an EF Core app uses
EF Core, against PostgreSQL, MySQL or SQL Server, and checks every result it reads. It references `src/Darkraise` only and
publishes with NativeAOT with no trim or AOT warning.

## What it shows

- A context, `CatalogueContext`, registered with `AddDbContext` and `UsePostgres(connection, p => p.ManageDatabase())`,
  `UseMySql(connection, m => m.ManageDatabase())` or `UseSqlServer(connection, s => s.ManageDatabase())`, with a new scope and a new context for each scenario, as a
  request-scoped application does.
- Two entity types configured with data annotations (`[Key]`, `[Required]`) and the fluent API in `OnModelCreating`
  (table names, unique indexes, lengths, a column type, an enum stored as text, a key assigned by the client).
  Lengths are set with `HasMaxLength`: `[MaxLength]` raises the trim warning IL2026 in a NativeAOT app.
- Eleven scenarios, run in order, each printing `ok <name>` or `FAIL <name>: <expected> / <read>`:

| Scenario | What it does |
|---|---|
| `schema` | drops a database left by an earlier run, then creates the database and its tables |
| `create` | `AddRange` of books and members, one `SaveChangesAsync`; generated keys, entries `Unchanged` |
| `read` | `FindAsync` returns one tracked instance per key; a second context reads an equal book; `FirstOrDefaultAsync` |
| `query` | `Where`, `OrderBy`/`ThenByDescending`, `Skip`/`Take`, `CountAsync`, `AnyAsync`, `SumAsync`, `StartsWith`, `AsNoTracking` |
| `projection` | `Select` into a record's constructor, the projection form with no trim warning |
| `update` | a tracked change, then `Update` of a detached member, read back by a new context |
| `delete` | `Remove` and `SaveChangesAsync` |
| `raw-sql` | `FromSql` composed with `Where` and `OrderBy`, `SqlQuery<GenreCount>`, `ExecuteSqlAsync`, each in the provider's own text (identifiers in double quotes on PostgreSQL, backticks on MySQL, brackets on SQL Server) |
| `transaction` | a rolled back save, then a committed one inside `CreateExecutionStrategy().ExecuteAsync` |
| `constraint` | a duplicate ISBN throws `DbUpdateException` over the server's unique violation (SQLSTATE 23505 on PostgreSQL, 23000 with error 1062 on MySQL and 2601 on SQL Server); the context saves again once the entry is detached |
| `cleanup` | drops the database |

## Running it

Start a PostgreSQL test container and read its connection string:

```bash
export SERVERS=$PWD/obj/data-servers.json
python3 tools/data/servers.py up --out "$SERVERS" postgres-18
export DARKRAISE_SAMPLE_CONNECTION="$(python3 tools/data/servers.py connection --out "$SERVERS" --database darkraise_sample postgres-18)"
dotnet run --project samples/Darkraise.Data.Sample -c Release
python3 tools/data/servers.py down --out "$SERVERS"
```

For MySQL, start `mysql-8.4` or `mysql-9.7` instead and set `DARKRAISE_SAMPLE_PROVIDER=mysql` (or pass
`--provider mysql`); `servers.py connection` prints the MySQL connection string for a MySQL server, and
`servers.py database-absent --out "$SERVERS" --database darkraise_sample mysql-8.4` checks that the run left no database.

For SQL Server, start `sqlserver-2022` or `sqlserver-2025` and set `DARKRAISE_SAMPLE_PROVIDER=sqlserver` (or pass
`--provider sqlserver`). Its login must be allowed to create a database, so ask for the admin login with
`servers.py connection --out "$SERVERS" --role admin --database darkraise_sample sqlserver-2022`; `database-absent` takes
a SQL Server id too.

The provider is `postgres` when neither names one.

The connection string can also be passed as `--connection <string>`; the variable keeps its password off the command
line. The sample never prints it. The database it names is created and dropped by the run, so give it a database of
its own.

To run it as a native binary:

```bash
dotnet publish samples/Darkraise.Data.Sample -c Release -r linux-x64 -o out/sample
out/sample/darkraise-data-sample
```

## Exit codes

| Code | Meaning |
|---|---|
| 0 | every scenario passed; the last line is `11 scenarios passed` |
| 1 | a scenario failed; the rest were skipped and `cleanup` ran |
| 2 | no connection string, a provider other than `postgres`, `mysql` or `sqlserver`, or an unknown argument; usage is on standard error |

## Moving an EF Core app

The porting guide, [`src/Darkraise/Data/PORTING.md`](../../src/Darkraise/Data/PORTING.md), lists each EF Core API as
supported, different or unsupported, and shows the changes an EF Core app makes to run on the data module.
