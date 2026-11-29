# Darkraise.Data

The data module: an object-relational mapper with its own database drivers, in the core library, with no package reference and no native import. It holds no types yet; every public type added to it carries `[Experimental("DRDATA001")]`.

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
- A context receives `DbContextOptions<TContext>`; when its model is built, each public `DbSet<…>` property is read once through `PropertyInfo.GetValue`, which is the module's one reflection invoke.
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
| G3. `PropertyInfo.GetValue`/`SetValue`, `FieldInfo.SetValue`, `MethodBase.Invoke`, `ConstructorInfo.Invoke`, `MethodInvoker.Invoke`, `Delegate.DynamicInvoke` and `Type.InvokeMember` only from the types on a list in the test, each with its reason; the list starts empty and a later epic's spec adds to it | R2 | `tests/Darkraise.Tests/Data/Guards` |
| G4. `UnconditionalSuppressMessage` only on the members on a list in the test, which starts empty | R2 | `tests/Darkraise.Tests/Data/Guards` |
| G5. The layer table above, including its one exception, in every position metadata can hold a type: base type, implemented interface, field, property and event type, method signature, local variable, generic argument and constraint, catch clause, the member and type tokens of a method body, and custom attributes (the attribute's type, its `typeof` arguments, and any string argument that starts with `Darkraise.Data.`, which is how `DynamicDependency` names a type) | R1 | `tests/Darkraise.Tests/Data/Guards` |
| G6. Every top-level public type carries `[Experimental("DRDATA001")]`; a public nested type is covered by its declaring type's | §3.1 | `tests/Darkraise.Tests/Data/Guards` |
| G7. `Darkraise.dll` references only assemblies of the .NET shared framework: those whose file is in the directory of `typeof(object).Assembly.Location` in the framework-dependent test process | R1 | `tests/Darkraise.Tests/Data/Guards` |
| G8. Every `.cs` file under `src/Darkraise/Data` declares exactly one file-scoped namespace, `Darkraise.Data` or one that starts with `Darkraise.Data.` | R1, R2 | `tests/Darkraise.Tests/Data/Guards` |

`ModuleGuardTests.DataModule_HasNoViolation` runs rules G1 to G6 over `Darkraise.dll`, and `ModuleGuardTests.Core_ReferencesOnlyTheSharedFramework` runs G7. A reference is attributed to its outermost declaring type, because lambdas, async methods and iterators compile into nested types. `NamespaceGuardTests.DataFolder_DeclaresOnlyDataNamespaces` runs G8 over the source files, so no type in the folder escapes the namespace-selected rules G1 to G6.

The three allow lists are edited in one place, `GuardRules.Production` in `tests/Darkraise.Tests/Data/Guards/GuardRules.cs`, and each entry carries its reason:

- `CompileAllowed` (G2), keyed by a type's full name. It holds `Darkraise.Data.Query.ParameterEvaluator`.
- `InvokeAllowed` (G3), keyed by a type's full name. It is empty.
- `SuppressAllowed` (G4), keyed by `<type's full name>.<member name>`, or by the type's full name for an attribute on the type. It is empty. An entry excuses every overload of that member name, a type's entry also covers the attribute on its nested types, and an assembly- or module-level suppression that names nothing or something under `Darkraise.Data` is keyed by its `Target` string.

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
