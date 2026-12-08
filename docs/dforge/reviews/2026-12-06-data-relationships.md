# Review record: 2026-12-06-data-relationships

Plan: docs/dforge/plans/2026-12-06-data-relationships.md
Retained: 2026-12-07

Review depth: full (spec,task-risk:10)
Final review: step 0 gates (base f3b66de82, head 5afad26d4) → gate 1 Branch contains master RED (master moved since the epic began; a trial merge is clean): first finding of the fix wave, gates rerun after it; gates 2-4 run for information: 2 no new project, 3 conformance pending: none, 4 fuzz floor: met (10 targets); 5 push run and 6 corpus dispatch need a pushed feat/** tree, run by the finish after its push; 7-9 judgment gates given to the final reviewer; step 0.2 ui-proof ok (gate off)
Final review: step 2 external round — agy gemini-4-argon/high FAILED (refused), codex SKIPPED (setting), lists=0: one list (Claude review + lenses security, silent-failures, test-quality, code-quality)
Acceptance QA: complete — 27 pass, 2 fail, 0 flaky, 1 cannot-test, 0 demo
Final review: fix wave verification — data namespace with postgres-14/18 at 99e99e037: 3170 total, 3162 passed, 4 failed (A2, A10 disputed per Task 2 rulings R6/R5; DataCiServicesAcceptanceTests.A8 postgres not-protocol probe and a33 fail only beside concurrent server tests: both passed alone, 18 of 18)
Final review: gates rerun after the fix wave at 99e99e037 — 1 contains master, 2 no new project, 3 conformance pending: none, 4 fuzz floor: met (10 targets); 5 and 6 left to the finish's push; scoped re-review (judge-opus) and the integration check (suite-run) running
Final review: scoped re-review (judge-opus, final-rereview-report.md) over 5afad26d4..99e99e037 — all 32 findings addressed or rejection upheld (none NOT ADDRESSED, none DISPUTED); 1 Important (A2/A10 tests vs the unamended spec) and 3 Minor raised
final review lens security — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens silent-failures — 0 Critical, 1 Important, 2 Minor; fixed 1, rejected 2
final review lens code-quality — 0 Critical, 2 Important, 5 Minor; fixed 3, rejected 4; parts type-design=4,lang-csharp=2,docs-comments=1
final review lens test-quality — 0 Critical, 3 Important, 4 Minor; fixed 4, rejected 3
Test ratio: 27255 test / 13352 code lines (f3b66de..17fe0c6)
Final review: integration check via suite-run at 17fe0c6c5 (log .dforge/suites/1796607334-250583.log) — core 24195 total, 3 failed: TestingPlatformToolingAcceptance a10 (known foreign coverage flake under load) and PngApngQaAcceptanceTests a27 x2 (master's PNG epic tests diff the fixed base c1c739a8 over src/Darkraise and list only src/Darkraise/Git files, whose tree equals master's: git diff master HEAD -- src/Darkraise/Git is empty); framework host 4371, 0 failed; Python run alone (core's failure stopped the &&): 696 ran, only the foreign A18 failed; ui-proof check ok (gate off)
Final review: clean (commits f3b66de..17fe0c6, 3 parked)

## Amendments

## A1 — Header
Reason: `Activator.CreateInstance<TEntity>()` creates every materialized entity; a constructor with parameters fails at the first join row.
Cost if wrong: one extra creation path on the entity type for join types.
### Old
````text
- **K6 Join rows.** `sealed class JoinRow(ScalarValue[] values)` (`Metadata/JoinRow.cs`) is the CLR class of every implicit join type; its properties are not shadow (`IsShadow` false): their binders read and write the `JoinRow` object's own array, so join-row keys live on the entity, not in `InternalEntry.Shadow`; `RuntimeEntityType<JoinRow>` instances differ by `Name`; implicit join `Name` is `<Left><Right>` of the two `DisplayName`s in ordinal order unless `UsingEntity(name)`.
````
### New
````text
- **K6 Join rows.** `sealed class JoinRow` (`Metadata/JoinRow.cs`) with a public parameterless constructor and `ScalarValue[] Values { get; } = new ScalarValue[2]` (an implicit join entity has exactly its two foreign-key properties, §3.3; `RuntimeEntityType<TEntity>.Create()` is `Activator.CreateInstance<TEntity>()`, which `EntityMaterializer` calls, so a constructor with parameters would fail at the first materialized join row) is the CLR class of every implicit join type; its properties are not shadow (`IsShadow` false): their binders read and write `Values` at the property's index, so join-row keys live on the entity, not in `InternalEntry.Shadow`; `RuntimeEntityType<JoinRow>` instances differ by `Name`; implicit join `Name` is `<Left><Right>` of the two `DisplayName`s in ordinal order unless `UsingEntity(name)`.
````

## A2 — Task 5
Reason: `RuntimeEntityType<TEntity>`'s constructor throws unless every property has a binder, and shadow binders arrive in Task 6.
Cost if wrong: Task 5 needs a throwing placeholder binder instead.
### Old
````text
2. Shadow foreign keys are declared here as `RuntimeProperty` with `IsShadow` (their binders come in Task 6; until then a model with a shadow key builds but cannot track).
````
### New
````text
2. Shadow foreign keys are declared here as `RuntimeProperty` with `IsShadow`, held by their `RuntimeForeignKey` only: `RuntimeEntityType<TEntity>`'s constructor throws unless `Properties` and binders are one to one, and shadow binders arrive in Task 6, which moves these properties into `Properties` (index and bit space per §3.2). Until Task 6 a model with a shadow key builds, has no column for it and cannot track it; this task's tests read the shadow property, its type and nullability through the foreign key's `Properties`.
````

## A3 — Task 5
Reason: the shadow-property-in-key failure is Task 6's (its test and its `Property<T>(name)` declarations), not Task 5's.
Cost if wrong: Task 6's test passes before its implementation.
### Old
````text
- `RelationshipConventionTests::Model_failures` (unit, theory over every §3.2 failure, the ones Task 4 and Task 8 own excepted): one `InvalidOperationException` line each with its `Fix:`, no key or row value in the text, and building a second instance of the same test-local failing context (one per failure, constructed with `DbContextOptions` as K13's contexts are) fails again (no partial model cached) (A3).
````
### New
````text
- `RelationshipConventionTests::Model_failures` (unit, theory over every §3.2 failure, the ones Task 4, Task 6 (a shadow property in an application type's key) and Task 8 own excepted): one `InvalidOperationException` line each with its `Fix:`, no key or row value in the text, and building a second instance of the same test-local failing context (one per failure, constructed with `DbContextOptions` as K13's contexts are) fails again (no partial model cached) (A3).
````

## A4 — Task 8
Reason: a join row's properties have no getter or setter `MethodInfo`, so their binder over `JoinRow.Values` is new code in `ColumnBinders.cs`.
Cost if wrong: one unused list entry.
### Old
````text
- Modify: `src/Darkraise/Data/RelationshipConventions.cs` (skip navigations), `src/Darkraise/Data/Metadata/RuntimeModel.cs`
````
### New
````text
- Modify: `src/Darkraise/Data/RelationshipConventions.cs` (skip navigations), `src/Darkraise/Data/Metadata/RuntimeModel.cs`, `src/Darkraise/Data/Metadata/ColumnBinders.cs` (the `ColumnBinder<JoinRow>` that reads and writes `JoinRow.Values` at the property's index; today's binders are built from a property's getter and setter `MethodInfo`s, which a join row's properties lack). Step 5 commits every file this list names: five in all.
````

## A5 — Task 10
Reason: no task builds §3.3's join-row fix-up, which Tasks 21 and 24 and A13 rely on.
Cost if wrong: Task 21 edits `NavigationFixer.cs` outside its list.
### Old
````text
- `FixupTests::Known_principal_key_is_copied_before_indexing` (unit): two new `Parcel`s (`ParcelNo` 1 and 1) added by navigation only under two tracked `Shipment`s with assigned `Guid` keys `g1` and `g2` track without a key conflict, with keys `(g1, 1)` and `(g2, 1)`; a new `Manifest` under `g1` has key `g1`; a new `Line` with `LineNo` 1 added to each of two tracked orders 10 and 11 gets keys `(10, 1)` and `(11, 1)` (R3, round 2).
````
### New
````text
- `FixupTests::Known_principal_key_is_copied_before_indexing` (unit): two new `Parcel`s (`ParcelNo` 1 and 1) added by navigation only under two tracked `Shipment`s with assigned `Guid` keys `g1` and `g2` track without a key conflict, with keys `(g1, 1)` and `(g2, 1)`; a new `Manifest` under `g1` has key `g1`; a new `Line` with `LineNo` 1 added to each of two tracked orders 10 and 11 gets keys `(10, 1)` and `(11, 1)` (R3, round 2).
- `FixupTests::Tracked_join_row_connects_its_ends` (unit, theory over join row first and ends first): a `PostTag` join row tracked `Unchanged` through the state manager, and an explicit `ArticleLabel` tracked through `Attach`, whose two ends are tracked, put each end in the other's skip collection once; an end tracked after the row is connected the same way (§3.3, R14). `NavigationFixer.Tracked` does it from a join type's two foreign keys; Task 21's skip Include and Task 24's skip load rely on it.
````

## A6 — Task 13
Reason: Task 12's interim severing sits in the detection path it builds, which may be `NavigationFixer.cs`.
Cost if wrong: one unused list entry.
### Old
````text
- Modify: `src/Darkraise/Data/ChangeTracking/StateManager.cs` (the `Deleted` transition), `src/Darkraise/Data/SaveExecutor.cs` (the before-I/O check)
````
### New
````text
- Modify: `src/Darkraise/Data/ChangeTracking/StateManager.cs` (the `Deleted` transition), `src/Darkraise/Data/SaveExecutor.cs` (the before-I/O check), `src/Darkraise/Data/ChangeTracking/NavigationFixer.cs` (replaces Task 12's interim optional-severing null with the call to `DeleteBehaviors.Severed`, wherever Task 12 placed it). Step 5 commits every file this list names: five in all.
````

## A7 — Task 18
Reason: `SlotWalker` makes every closed constant a slot, so `EF.Property`'s name would be a value slot.
Cost if wrong: A12's "different SQL per name" fails without the walker change.
### Old
````text
- Modify: `src/Darkraise/Data/Query/ExpressionTranslator.cs`, `src/Darkraise/Data/Query/QueryTranslator.cs`, `src/Darkraise/Data/Query/ShapeKey.cs`, `src/Darkraise/Data/Query/EntityShaper.cs` (a navigation as the element)
````
### New
````text
- Modify: `src/Darkraise/Data/Query/ExpressionTranslator.cs`, `src/Darkraise/Data/Query/QueryTranslator.cs`, `src/Darkraise/Data/Query/ShapeKey.cs`, `src/Darkraise/Data/Query/EntityShaper.cs` (a navigation as the element), `src/Darkraise/Data/Query/ValueSlots.cs` (the constant name argument of `EF.Property` stays structure: `IsSlot` today makes every closed constant a slot; the call is recognised by its declaring type's full name `Darkraise.Data.EF`, as `AsNoTracking` is by `ExtensionsType`, because `Query` may not reference the root). Step 5 commits every file this list names: seven in all.
````

## A8 — Task 2
Reason: a behaviour row's name is its method name alone and the filter matches substrings of names, so `ChainProbes` matches nothing.
Cost if wrong: none.
### Old
````text
Run: `SRV=$(mktemp)`, `python3 tools/data/servers.py up --out "$SRV"`, then `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=ChainProbes systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
````
### New
````text
Run: `SRV=$(mktemp)`, `python3 tools/data/servers.py up --out "$SRV"`, then `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=UpdateOfRowInsertedInSameStatement,UniqueReleaseAndTakeInOneStatement,TriggerSuppressedInsertCountsZero,FailedCheckRollsBack systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"` (a row's name is its method name alone, `BehaviourSuite.Test`, and the variable matches substrings of names, so a class name matches nothing)
````

## A9 — Task 3
Reason: the Files list names seven files.
Cost if wrong: none.
### Old
````text
`git commit -m "feat(data): add relationship builders"` with the six files.
````
### New
````text
`git commit -m "feat(data): add relationship builders"` with the seven files.
````

## A10 — Task 6
Reason: `RuntimeProperty` is built in `ModelConventions.cs` and binders in `EntityConfiguration.cs`; Task 6's shadow work has no file without them.
Cost if wrong: two unused list entries.
### Old
````text
- Modify: `src/Darkraise/Data/Metadata/ColumnBinders.cs`, `src/Darkraise/Data/Metadata/RuntimeEntityType.cs` (`Snapshot`/`Compare` with the shadow array), `src/Darkraise/Data/Metadata/EntityMaterializer.cs`
````
### New
````text
- Modify: `src/Darkraise/Data/Metadata/ColumnBinders.cs`, `src/Darkraise/Data/Metadata/RuntimeEntityType.cs` (`Snapshot`/`Compare` with the shadow array), `src/Darkraise/Data/Metadata/EntityMaterializer.cs`
- Modify: `src/Darkraise/Data/ModelConventions.cs` (declares a shadow property for each `Property<T>(name)` configuration no CLR property has, moves the shadow foreign keys Task 5 declared into `Properties` at their place in index and bit space, assigns `ShadowIndex`, and fails a shadow property in an application type's key), `src/Darkraise/Data/Metadata/Builders/EntityConfiguration.cs` (builds every binder, shadow ones included: `RuntimeEntityType<TEntity>`'s constructor requires one per property). Step 5 commits every file this task names: six in all.
````

## A11 — Task 9
Reason: A13's golden DDL for two implicit many-to-many join tables is in no task.
Cost if wrong: one extra assertion.
### Old
````text
- `SchemaOperationsTests::Relationships_create_after_tables` (unit): `Create(ShopContext model)` lists every `CREATE TABLE`, then the indexes (foreign-key indexes included), then one `AddForeignKeyOperation` per relationship; `BlogContext` includes table `PostTag` (A1 DDL half, A13); a model without relationships produces exactly today's list (A26).
````
### New
````text
- `SchemaOperationsTests::Relationships_create_after_tables` (unit): `Create(ShopContext model)` lists every `CREATE TABLE`, then the indexes (foreign-key indexes included), then one `AddForeignKeyOperation` per relationship; `BlogContext` includes table `PostTag` (A1 DDL half, A13); a test-local model with two implicit many-to-many relationships between different pairs of types lists both join tables at their places in `Name` order, and the DDL the dialect writes for it is a golden text (A13: "golden DDL fixes where the join tables sort"); a model without relationships produces exactly today's list (A26).
````

## A12 — Task 12
Reason: K7's `InternalEntry.Navigations` lives in `InternalEntry.cs`, and the scalar snapshot is taken in `EntityTracker.cs`.
Cost if wrong: two unused list entries.
### Old
````text
- Modify: `src/Darkraise/Data/ChangeTracking/StateManager.cs` (`DetectChanges`), `src/Darkraise/Data/ChangeTracking/NavigationFixer.cs`
````
### New
````text
- Modify: `src/Darkraise/Data/ChangeTracking/StateManager.cs` (`DetectChanges`), `src/Darkraise/Data/ChangeTracking/NavigationFixer.cs`, `src/Darkraise/Data/ChangeTracking/InternalEntry.cs` (`NavigationSnapshot? Navigations`, K7), `src/Darkraise/Data/ChangeTracking/EntityTracker.cs` (takes the navigation snapshot where it takes the scalar one). Step 5 commits every file this list names: six in all.
````

## A13 — Task 15
Reason: Step 1's `Chained_saves_option` test lives in an existing file that the list and commit omit.
Cost if wrong: none.
### Old
````text
- Test: `tests/Darkraise.Tests/Data/Saving/SaveLevelTests.cs`
````
### New
````text
- Test: `tests/Darkraise.Tests/Data/Saving/SaveLevelTests.cs`, `tests/Darkraise.Tests/Data/Saving/OptionsTests.cs` (existing; gains `Chained_saves_option`). Step 5 commits every file this list names: six in all.
````

## A14 — Task 20
Reason: the Validation tests need translator changes, the split flag is read where `AsNoTracking` is, and the `SurfaceTests` row needs its file.
Cost if wrong: unused list entries.
### Old
````text
- Modify: `src/Darkraise/Data/DataQueryableExtensions.cs` (`Include`, `ThenInclude`, `AsSplitQuery`, `AsSingleQuery`), `src/Darkraise/Data/Query/ShapeKey.cs`
- Test: `tests/Darkraise.Tests/Data/Query/IncludeTreeTests.cs`
````
### New
````text
- Modify: `src/Darkraise/Data/DataQueryableExtensions.cs` (`Include`, `ThenInclude`, `AsSplitQuery`, `AsSingleQuery`), `src/Darkraise/Data/Query/ShapeKey.cs`
- Modify: `src/Darkraise/Data/Query/QueryTranslator.cs` (recognises the four operators by `ExtensionsType`, builds the include tree, refuses an Include on an entity result until Task 21, throws K14's Select-drop and two-filter messages and the composite-result refusal, and drops includes under the scalar terminals, A29), `src/Darkraise/Data/Query/ValueSlots.cs` (reads `AsSplitQuery`/`AsSingleQuery` into the shape as it reads `AsNoTracking` into `Untracked`)
- Test: `tests/Darkraise.Tests/Data/Query/IncludeTreeTests.cs`, `tests/Darkraise.Tests/Data/Query/SurfaceTests.cs` (existing; the row Step 1 names). Step 5 commits every file this task names: eight in all.
````

## A15 — Task 21
Reason: the existing once-per-text query warning is `QueryText.PagingWarning`, logged in `QueryExecutor.Prepare`; `ContextLog` has no such path, and K7's `Loaded` lives in `InternalEntry.cs`.
Cost if wrong: a second warning path beside the paging one.
### Old
````text
- Modify: `src/Darkraise/Data/Query/QueryTranslator.cs` (include joins, ordering, wrapping), `src/Darkraise/Data/Query/EntityShaper.cs` (graph shaping), `src/Darkraise/Data/ContextLog.cs` (the multiple-collection Warning)
````
### New
````text
- Modify: `src/Darkraise/Data/Query/QueryTranslator.cs` (include joins, ordering, wrapping), `src/Darkraise/Data/Query/EntityShaper.cs` (graph shaping), `src/Darkraise/Data/Query/QueryCache.cs` (`QueryText` carries the multiple-collection Warning and claims it once per text, as `PagingWarning`/`ClaimPagingWarning` do), `src/Darkraise/Data/QueryExecutor.cs` (`Prepare` logs it through `context.Options.Logger` beside the paging Warning), `src/Darkraise/Data/ChangeTracking/InternalEntry.cs` (`bool[] Loaded`, K7). Step 5 commits every file this task names: seven in all.
````

## A16 — Task 24
Reason: K11's interface has no file, the state manager must hold the loader, and the commit count is wrong.
Cost if wrong: two unused list entries.
### Old
````text
- Create: `src/Darkraise/Data/ChangeTracking/NavigationEntries.cs` (K12), `src/Darkraise/Data/ChangeTracking/PropertyEntry.cs`, `src/Darkraise/Data/NavigationLoader.cs`
- Modify: `src/Darkraise/Data/ChangeTracking/EntityEntry.cs` (`Property(string)`), `EntityEntryOfTEntity.cs` (`Reference`, `Collection`), `src/Darkraise/Data/DbContext.cs` (hands `NavigationLoader` to the state manager)
````
### New
````text
- Create: `src/Darkraise/Data/ChangeTracking/NavigationEntries.cs` (K12), `src/Darkraise/Data/ChangeTracking/PropertyEntry.cs`, `src/Darkraise/Data/NavigationLoader.cs`, `src/Darkraise/Data/ChangeTracking/INavigationLoader.cs` (K11)
- Modify: `src/Darkraise/Data/ChangeTracking/EntityEntry.cs` (`Property(string)`), `EntityEntryOfTEntity.cs` (`Reference`, `Collection`), `src/Darkraise/Data/DbContext.cs` (hands `NavigationLoader` to the state manager), `src/Darkraise/Data/ChangeTracking/StateManager.cs` (holds the loader). Step 5 commits every file this task names: nine in all.
````

## A17 — Task 25
Reason: `BehaviourRegistration` fails a method listed twice and a shared name, and `BehaviourSuite.Test` names a row by its method name.
Cost if wrong: improvised row names that the CI floors and `Data runs agree` then depend on.
### Old
````text
Server rows against postgres-14 and postgres-18. Each save row is listed twice in `BehaviourSuite.All`: `Relationships.<Name>` with the default options and `Relationships.<Name>.RoundTrip` building the same K13 context with `UseChainedSaves(false)` (one method taking the options variant), so the counts `Data runs agree` and Task 28's floors read include both:
````
### New
````text
Server rows against postgres-14 and postgres-18, public static methods of `Relationships` whose names start with `Save_graph_` (a row's name is its method name alone, `BehaviourSuite.Test`; `BehaviourRegistration` fails a method listed twice and a name two behaviour methods share). Every row below except `Fixup`, which saves nothing, is two methods, each listed once in `BehaviourSuite.All`: `Save_graph_<Name>` with the default options and `Save_graph_<Name>_round_trip` building the same K13 context with `UseChainedSaves(false)`; both call one private helper that takes the options, so the counts `Data runs agree` and Task 28's floors read include both. `Fixup` is the one method `Save_graph_Fixup`. The bullets name each row `Relationships.<Name>`:
````

## A18 — Task 25
Reason: the filter matches substrings of method names, so `Relationships` matches nothing.
Cost if wrong: none.
### Old
````text
Run: the server rows as Global Constraints state, `DARKRAISE_DATA_TESTS=Relationships`.
````
### New
````text
Run: the server rows as Global Constraints state, `DARKRAISE_DATA_TESTS=Save_graph_` (the variable matches substrings of method names; a class name matches nothing).
````

## A19 — Task 26
Reason: the filter matches substrings of method names, so `RelationshipQueries` matches nothing.
Cost if wrong: none.
### Old
````text
Run: the server rows, `DARKRAISE_DATA_TESTS=RelationshipQueries`.
````
### New
````text
Run: the server rows, `DARKRAISE_DATA_TESTS=Query_graph_`. Each row is a public static method of `RelationshipQueries` named `Query_graph_<Name>` for its bullet's `RelationshipQueries.<Name>`, because a row's name is its method name alone and the variable matches substrings of names.
````

## A20 — Task 28
Reason: Step 1's new test lives in `ModelDocumentationTests.cs`, which the list omits.
Cost if wrong: none.
### Old
````text
- Modify: `.github/workflows/portable-tests.yml`, `.github/workflows/ci.yml` (test-count floors)
````
### New
````text
- Modify: `.github/workflows/portable-tests.yml`, `.github/workflows/ci.yml` (test-count floors)
- Modify: `tests/Darkraise.Tests/Data/Model/ModelDocumentationTests.cs` (Step 1's new test), and `tests/Darkraise.Tests/Data/Porting/PortingGuideTests.cs` only if its guard rows change. Step 5 commits the files of this task that changed: nine when both tests change.
````

## A21 — Header
Reason: A1's fixed two-value array overflows when either side of an implicit many-to-many has a composite key, which §3.2 step 3 allows and no model failure refuses.
Cost if wrong: one unused count parameter on the join-row binder when every join type has exactly two properties.
### Old
````text
- **K6 Join rows.** `sealed class JoinRow` (`Metadata/JoinRow.cs`) with a public parameterless constructor and `ScalarValue[] Values { get; } = new ScalarValue[2]` (an implicit join entity has exactly its two foreign-key properties, §3.3; `RuntimeEntityType<TEntity>.Create()` is `Activator.CreateInstance<TEntity>()`, which `EntityMaterializer` calls, so a constructor with parameters would fail at the first materialized join row) is the CLR class of every implicit join type; its properties are not shadow (`IsShadow` false): their binders read and write `Values` at the property's index, so join-row keys live on the entity, not in `InternalEntry.Shadow`; `RuntimeEntityType<JoinRow>` instances differ by `Name`; implicit join `Name` is `<Left><Right>` of the two `DisplayName`s in ordinal order unless `UsingEntity(name)`.
````
### New
````text
- **K6 Join rows.** `sealed class JoinRow` (`Metadata/JoinRow.cs`) with a public parameterless constructor (`RuntimeEntityType<TEntity>.Create()` is `Activator.CreateInstance<TEntity>()`, which `EntityMaterializer` calls, so a constructor with parameters would fail at the first materialized join row), `ScalarValue[] Values { get; private set; } = []` and `internal ScalarValue[] ValuesFor(int count)`, which replaces an empty `Values` with `new ScalarValue[count]` and returns `Values`. It is the CLR class of every implicit join type; its properties are not shadow (`IsShadow` false): each binder is built with its join type's property count (one foreign-key property per key property of each side, §3.2 step 3, so more than two when a side's key is composite) and reads and writes `ValuesFor(count)` at the property's index, so join-row keys live on the entity, not in `InternalEntry.Shadow`; `RuntimeEntityType<JoinRow>` instances differ by `Name`; implicit join `Name` is `<Left><Right>` of the two `DisplayName`s in ordinal order unless `UsingEntity(name)`.
````

## A22 — Task 2
Reason: Task 2's EF Core 10 answers for R5, R6 and R25 differ from the spec's expectations; the step states what was observed and ruled.
Cost if wrong: none beyond the item rulings' own costs; the step is already done.
### Old
````text
2. EF Core 10 confirmations, in a scratch console project outside the repository (copy `tools/data/efcore-inventory/EfCoreInventory.csproj`'s package references; delete the project after): for an optional relationship configured `OnDelete(Cascade)`, removing the dependent from the principal's collection and calling `DetectChanges` gives the dependent state `Deleted` (R5); a nullable `int?` foreign key under a non-nullable reference navigation gives a required relationship and a `NOT NULL` column in `GenerateCreateScript()` (R6); an untracked entity with a set generated key, added to a tracked principal's collection, gets state `Modified` after `DetectChanges` (R13); `GenerateCreateScript()` writes `ON DELETE RESTRICT` for `ClientSetNull` and `ClientCascade`, nothing for `NoAction` and `ClientNoAction` (R25).
````
### New
````text
2. EF Core 10 confirmations, in a scratch console project outside the repository (copy `tools/data/efcore-inventory/EfCoreInventory.csproj`'s package references; delete the project after), recorded in the notes file and ruled (rulings-blocked-plan-2): for an optional relationship configured `OnDelete(Cascade)` or `ClientCascade`, removing the dependent from the principal's collection and calling `DetectChanges` nulls its foreign key (`Modified`); only a required orphan is `Deleted` (R5, the module follows EF Core); a nullable `int?` foreign key under a non-nullable reference navigation stays optional with a nullable column and `ClientSetNull`, a non-nullable navigation makes a relationship required only over a shadow key, and `IsRequired()` makes the `int?` column `NOT NULL` (R6, the module follows EF Core); an untracked entity with a set generated key, added to a tracked principal's collection, gets state `Modified` after `DetectChanges` (R13, as the spec states); `GenerateCreateScript()` writes `ON DELETE RESTRICT` for `Restrict` only and no clause for `ClientSetNull`, `ClientCascade`, `NoAction` and `ClientNoAction` (R25, the module follows EF Core).
````

## A23 — Task 13
Reason: R5 ruling: an optional severing nulls the foreign key under every behaviour, as EF Core 10.0.15 does.
Cost if wrong: one theory cell flips back.
### Old
````text
- `DeleteBehaviorTests::Severing_by_behaviour` (unit, theory): an optional relationship nulls the key except under `Cascade`/`ClientCascade` (with Task 2's confirmed R5 answer), which delete the dependent; a required one deletes the orphan under `Cascade`/`ClientCascade` and fails at the save under the other four, `ClientNoAction` included (A10).
````
### New
````text
- `DeleteBehaviorTests::Severing_by_behaviour` (unit, theory): an optional relationship nulls the dependent's key and navigation (`Modified`) under all seven behaviours, `Cascade` and `ClientCascade` included (Task 2's R5 answer: EF Core 10.0.15 deletes only a required orphan); a required one deletes the orphan under `Cascade`/`ClientCascade` and fails at the save under the other four, `ClientNoAction` included (A10 as ruled: its last clause, an optional `Cascade` removal, nulls the key).
````

## A24 — Task 13
Reason: R5 ruling: the implementation follows the ruled severing table, not the spec's optional-`Cascade` delete.
Cost if wrong: one branch in `DeleteBehaviors.Severed`.
### Old
````text
1. §3.4's paragraph as amended by R5 and round 2: `PrincipalRemoved` on the `Deleted` transition, `Severed` from detection, `CheckBeforeSave` at the start of the save before any rent.
````
### New
````text
1. §3.4's paragraph as amended by R5 and round 2, and by Task 2's ruled R5 answer: `PrincipalRemoved` on the `Deleted` transition (unchanged: `Cascade`/`ClientCascade` delete tracked dependents, optional ones included), `Severed` from detection (an optional relationship nulls the foreign key under every behaviour; a required one deletes the orphan under `Cascade`/`ClientCascade` and is left to fail otherwise), `CheckBeforeSave` at the start of the save before any rent.
````

## A25 — Task 25
Reason: R5 ruling: the `Severed` row must not assert the spec's optional-`Cascade` delete from A10's last clause.
Cost if wrong: one assertion of the row flips back.
### Old
````text
- `Relationships.Cascade` (A8: tracked and server `ON DELETE CASCADE`), `Relationships.SetNullAndRestrict` (A9), `Relationships.Severed` (A10).
````
### New
````text
- `Relationships.Cascade` (A8: tracked and server `ON DELETE CASCADE`), `Relationships.SetNullAndRestrict` (A9), `Relationships.Severed` (A10 as ruled by Task 2's R5 answer: removing an order from the collection of an optional `Cascade` relationship saves it with a `NULL` foreign key, not deleted).
````

## A26 — Task 5
Reason: R6 ruling: a nullable CLR foreign key under a non-nullable navigation stays optional, as EF Core 10.0.15 does; the test pins both that and `IsRequired()`.
Cost if wrong: two theory cells flip.
### Old
````text
- `RelationshipConventionTests::Foreign_key_name_forms` (unit, theory): each step 3 form (`CustomerId`, `CustomerID`, `BuyerId` for navigation `Buyer`, composite prefixes in key order) is found; none present declares shadow `CustomerId`; with a nullable `Customer?` navigation it is nullable, optional, `ClientSetNull`; with a non-nullable navigation it is non-nullable, required, `Cascade`; a lone collection over a shadow key is optional and nullable (A2, R6).
````
### New
````text
- `RelationshipConventionTests::Foreign_key_name_forms` (unit, theory): each step 3 form (`CustomerId`, `CustomerID`, `BuyerId` for navigation `Buyer`, composite prefixes in key order) is found; none present declares shadow `CustomerId`; with a nullable `Customer?` navigation it is nullable, optional, `ClientSetNull`; with a non-nullable navigation it is non-nullable, required, `Cascade`; a lone collection over a shadow key is optional and nullable; a CLR `int? CustomerId` under a non-nullable `Customer` navigation is optional with a nullable property and `ClientSetNull`, and with `IsRequired()` it is required, non-nullable (`NOT NULL`) and `Cascade` (A2 as ruled by Task 2's R6 answer).
````

## A27 — Task 5
Reason: R6 ruling: the required rule is stated where it is coded, since the spec text still says otherwise.
Cost if wrong: one condition in the required rule.
### Old
````text
1. `RelationshipConventions.Apply(…)` runs §3.2 steps 1 to 8 in order, with R24's self-reference rules and R6's required rule (navigation nullability read through `NullabilityReader`, oblivious as nullable), precedence fluent over annotation over convention per facet, and Task 2's confirmed R6 answer.
````
### New
````text
1. `RelationshipConventions.Apply(…)` runs §3.2 steps 1 to 8 in order, with R24's self-reference rules and the required rule as ruled from Task 2's R6 answer: required when the foreign key's CLR properties are all non-nullable, or `[Required]` is on the dependent's reference navigation, or `IsRequired()`, or the foreign key is shadow and that navigation is declared non-nullable (navigation nullability read through `NullabilityReader`, oblivious as nullable); a nullable CLR foreign key under a non-nullable navigation stays optional; a required relationship over a nullable CLR key makes the property non-nullable (`NOT NULL`); precedence fluent over annotation over convention per facet.
````

## A28 — Task 9
Reason: R25 ruling: EF Core 10.0.15 with Npgsql 10.0.4 writes no clause for `ClientSetNull` and `ClientCascade`.
Cost if wrong: two switch arms change back.
### Old
````text
- Produces: `enum ReferentialAction { NoAction, Cascade, SetNull, Restrict }` and `sealed record AddForeignKeyOperation(SqlTable Dependent, string Name, IReadOnlyList<string> Columns, SqlTable Principal, IReadOnlyList<string> PrincipalColumns, ReferentialAction OnDelete) : DdlOperation`, both in `Darkraise.Data.Sql` (which may reference only `Drivers`); `SchemaOperations` (root) maps `DeleteBehavior` to it per Task 2's confirmed R25 answer (`Cascade`→`Cascade`, `SetNull`→`SetNull`, `Restrict`/`ClientSetNull`/`ClientCascade`→`Restrict`, `NoAction`/`ClientNoAction`→`NoAction`). The task also switches every message from `ClrType.Name` to `DisplayName` (one mechanical replace in `StateManager.cs`, `DbSet.cs`, `QueryTranslator.cs`, `SaveCommandBuilder.cs`, `SaveExecutor.cs`, `SchemaOperations.cs`; text identical for application types).
````
### New
````text
- Produces: `enum ReferentialAction { NoAction, Cascade, SetNull, Restrict }` and `sealed record AddForeignKeyOperation(SqlTable Dependent, string Name, IReadOnlyList<string> Columns, SqlTable Principal, IReadOnlyList<string> PrincipalColumns, ReferentialAction OnDelete) : DdlOperation`, both in `Darkraise.Data.Sql` (which may reference only `Drivers`); `SchemaOperations` (root) maps `DeleteBehavior` to it per Task 2's R25 answer as ruled (EF Core 10.0.15 with Npgsql 10.0.4: `Cascade`→`Cascade`, `SetNull`→`SetNull`, `Restrict`→`Restrict`, `ClientSetNull`/`ClientCascade`/`NoAction`/`ClientNoAction`→`NoAction`). The task also switches every message from `ClrType.Name` to `DisplayName` (one mechanical replace in `StateManager.cs`, `DbSet.cs`, `QueryTranslator.cs`, `SaveCommandBuilder.cs`, `SaveExecutor.cs`, `SchemaOperations.cs`; text identical for application types).
````

## A29 — Task 9
Reason: R25 ruling: the golden clause per behaviour follows EF Core's DDL.
Cost if wrong: two golden rows change back.
### Old
````text
- `DdlGenerationTests::Foreign_key_operations` (golden, theory over the four `ReferentialAction`s, mapped from the seven `DeleteBehavior`s by `SchemaOperations`): the operation writes `ALTER TABLE "Order" ADD CONSTRAINT "FK_Order_Customer_CustomerId" FOREIGN KEY ("CustomerId") REFERENCES "Customer" ("Id")` followed by Task 2's confirmed clause (`ON DELETE CASCADE`, `ON DELETE SET NULL`, `ON DELETE RESTRICT` for `Restrict`, `ClientSetNull`, `ClientCascade`, nothing for `NoAction`, `ClientNoAction`); fails today because the operation does not exist.
````
### New
````text
- `DdlGenerationTests::Foreign_key_operations` (golden, theory over the four `ReferentialAction`s, mapped from the seven `DeleteBehavior`s by `SchemaOperations`): the operation writes `ALTER TABLE "Order" ADD CONSTRAINT "FK_Order_Customer_CustomerId" FOREIGN KEY ("CustomerId") REFERENCES "Customer" ("Id")` followed by Task 2's ruled clause (`ON DELETE CASCADE` for `Cascade`, `ON DELETE SET NULL` for `SetNull`, `ON DELETE RESTRICT` for `Restrict` only, nothing for `ClientSetNull`, `ClientCascade`, `NoAction`, `ClientNoAction`, as EF Core 10.0.15 with Npgsql 10.0.4 writes); fails today because the operation does not exist.
````

## A30 — Task 2
Reason: the release-and-take outcome follows member execution order on postgres-14 and postgres-18; the row asserts that dependence instead of a 23505 the sent form never produces.
Cost if wrong: a server version that changes CTE execution order flips the success half, which comes back as a ruling.
### Old
````text
- `ChainProbes.UniqueReleaseAndTakeInOneStatement`: an update releasing a unique value and an insert taking it, in one `WITH`, fails with SQLSTATE 23505 (the outcome R2's cut rule assumes); a success on either server is a contrary observation routed through Step 3.3's ruling path, not a changed assertion.
````
### New
````text
- `ChainProbes.UniqueReleaseAndTakeInOneStatement`: an update releasing a unique value (member `"c0"`) and an insert taking it (member `"c1"`), in one `WITH`, succeed or fail by the order the members run (the dependence R2's cut rule avoids; ruling on Task 2's contrary observation): each in its own rolled-back transaction, the main query reading `"c0"` first (`SELECT (SELECT count(*) FROM "c0") + (SELECT count(*) FROM "c1")`) returns `2`, and the same members read `"c1"` first (`SELECT (SELECT count(*) FROM "c1") + (SELECT count(*) FROM "c0")`) fail with SQLSTATE 23505.
````

## A31 — Header
Reason: Rule 4 fails at the first public member, but the plan writes porting rows only in Task 28, so every Integration check from Task 3 to Task 27 would fail on the porting guard.
Cost if wrong: about nine inventory sections become `darkraise-only` rows if the owner freezes the inventory's type list.
### Old
````text
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
````
### New
````text
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Porting rows go with the API (porting rule 4: every public member of `Darkraise.Data`, `Darkraise.Data.ChangeTracking` and `Darkraise.Data.Metadata.Builders` is named by a `supported`, `different` or `darkraise-only` row). A task that adds such a member adds its rows to `src/Darkraise/Data/PORTING.md` in the same task, and `PortingGuideTests` and `DataBaseExitAcceptanceTests` pass at its end.
  - If a counterpart already exists in a section, that EF Core row changes from `unsupported` to `supported`, or to `different` when the signature, return type or behaviour differs; a `different` row always has a note.
  - If the EF Core type declaring the counterpart member is not in the inventory, add its full metadata name (for example ``Microsoft.EntityFrameworkCore.Metadata.Builders.ReferenceNavigationBuilder`2``) to `typeNames` in `tools/data/efcore-inventory/Program.cs` and regenerate the inventory with `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 dotnet run --project tools/data/efcore-inventory -- tools/data/efcore-inventory.txt; dotnet build-server shutdown`. Then add a section headed with the type's inventory line, in ordinal order among the sections, with one row per inventory member of that type. Members the module does not offer are `unsupported` with `-` in the Darkraise cell.
  - The inventory lists only members declared on each type itself. If the counterpart's name is missing from its type's regenerated lines, it is declared on a base type (a non-generic base builder or `MemberEntry`) or on a `Microsoft.EntityFrameworkCore.Relational*BuilderExtensions` class; add that declaring type too.
  - A member with no EF Core counterpart gets a `darkraise-only` row under `## Darkraise only`, as `UseChainedSaves` does.
  - Types outside rule 3's namespaces (`DeleteBehavior` in `Darkraise.Data.Metadata`) are never named in a cell: Task 28 covers them in prose.
  - Known cases:
    - Task 3's five builders.
    - `HasConstraintName` on the reference builders, declared on ``Microsoft.EntityFrameworkCore.RelationalForeignKeyBuilderExtensions``.
    - K12's `NavigationEntry`, `ReferenceEntry<,>` and `CollectionEntry<,>` (EF Core's `ChangeTracking` types of those names).
    - K1's `QuerySplittingBehavior` (``Microsoft.EntityFrameworkCore.QuerySplittingBehavior``).
    - `UseQuerySplittingBehavior` (declared on ``Microsoft.EntityFrameworkCore.Infrastructure.RelationalDbContextOptionsBuilder`2``).
    - K5's `EF.Property`, `PropertyEntry` and `EntityEntry.Property`, and K10's `Include`, `ThenInclude`, `AsSplitQuery` and `AsSingleQuery`, already have sections.
  - These three files count among any such task's Files and its commit.
  - Task 28 adds the difference rows and paragraphs of §3.12 and the attribute rows; it does not re-add the per-member rows.
````

## A32 — Task 3
Reason: Task 3's builders fail rule 4 at the Integration check, and its committed work (89b7f8c14) has no porting rows.
Cost if wrong: one extra documentation commit on the branch.
### Old
````text
`git commit -m "feat(data): add relationship builders"` with the seven files.
````
### New
````text
`git commit -m "feat(data): add relationship builders"` with the seven files.

Then, per the Global Constraints' porting bullet, make a second commit, `git commit -m "docs(data): port the relationship builders"`, with `src/Darkraise/Data/PORTING.md`, `tools/data/efcore-inventory/Program.cs` and `tools/data/efcore-inventory.txt`:
- In the `EntityTypeBuilder<TEntity>` section, `HasOne` and `HasMany` become `supported` (or `different` with a note where the signature differs), naming `EntityTypeBuilder<TEntity>.HasOne` and `EntityTypeBuilder<TEntity>.HasMany`. The non-generic `EntityTypeBuilder` section's rows stay `unsupported`.
- The following types join `typeNames` and each gets a section:
  - in `Microsoft.EntityFrameworkCore.Metadata.Builders`, EF Core's ``ReferenceNavigationBuilder`2``, ``CollectionNavigationBuilder`2``, ``ReferenceCollectionBuilder`2``, ``ReferenceReferenceBuilder`2`` and ``CollectionCollectionBuilder`2``;
  - ``Microsoft.EntityFrameworkCore.RelationalForeignKeyBuilderExtensions``, whose `HasConstraintName` row names `ReferenceCollectionBuilder<TPrincipal, TDependent>.HasConstraintName` and `ReferenceReferenceBuilder<TEntity, TRelated>.HasConstraintName`;
  - any base type the regenerated lines show a counterpart is declared on.
- `UsingEntity` is `different`, with the note that `UsingEntity(string)` returns its `CollectionCollectionBuilder` (ledger ruling, Task 3).

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Porting|FullyQualifiedName~DataBaseExitAcceptance"`, then `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 python3 -m unittest tools.tests.test_data_base_exit_acceptance.A12_InventoryCheck; dotnet build-server shutdown`. Expected: PASS, with no `rule` line.
````

## A33 — Task 28
Reason: The per-member rows now arrive with each task, so Task 28's rows are only §3.12's differences and the attribute rows. Moving `[ForeignKey]` and `[InverseProperty]` off `unsupported`, which the spec requires because §3.2 reads them, breaks an existing guard assertion; the edit replaces it with a stronger one.
Cost if wrong: Task 28 duplicates rows that earlier tasks already wrote, and rule 1 or 2 flags the duplicates.
### Old
````text
2. PORTING.md rows per §3.12; CLAUDE.md's data Architecture entry names the relationship, Include and explicit loading types.
````
### New
````text
2. PORTING.md rows per §3.12. The per-member rows and inventory sections that earlier tasks added under the Global Constraints' porting bullet stay as they are. This task adds the difference rows and `## Behaviour that differs` paragraphs of §3.12. They include `DeleteBehavior` in `Darkraise.Data.Metadata`, which no table cell can name because rule 3 resolves cells only in its five namespaces. The `HasOne`/`HasMany` rows of the non-generic `EntityTypeBuilder` section get a note pointing to `EntityTypeBuilder<TEntity>`.
   - Move the `[ForeignKey]` and `[InverseProperty]` attribute rows to `supported` or `different`, and remove them from the "Attributes not read" paragraph. In the same step, in `PortingGuideTests.The_committed_guide_marks_the_named_rows`, keep `StringLengthAttribute` alone in the `Assert.NotEqual("supported", …)` loop, and assert that the rows of `Schema.ForeignKeyAttribute` and `Schema.InversePropertyAttribute` have a status of `supported` or `different`. This guard edit follows the spec's change to attribute reading; it is not a golden edit under A26.
   - CLAUDE.md's data Architecture entry names the relationship, Include and explicit loading types.
````

## A34 — Header
Reason: Data-base-exit spec §3.3 and its acceptance test fix the inventory's type list, and relationships §3.12 holds the guide "to the inventory as today". New members without an inventory counterpart are therefore `darkraise-only` rows, not new inventory types.
Cost if wrong: about nine `darkraise-only` groups move into new inventory sections once the owner extends the data-base-exit type list.
### Old
````text
- Porting rows go with the API (porting rule 4: every public member of `Darkraise.Data`, `Darkraise.Data.ChangeTracking` and `Darkraise.Data.Metadata.Builders` is named by a `supported`, `different` or `darkraise-only` row). A task that adds such a member adds its rows to `src/Darkraise/Data/PORTING.md` in the same task, and `PortingGuideTests` and `DataBaseExitAcceptanceTests` pass at its end.
  - If a counterpart already exists in a section, that EF Core row changes from `unsupported` to `supported`, or to `different` when the signature, return type or behaviour differs; a `different` row always has a note.
  - If the EF Core type declaring the counterpart member is not in the inventory, add its full metadata name (for example ``Microsoft.EntityFrameworkCore.Metadata.Builders.ReferenceNavigationBuilder`2``) to `typeNames` in `tools/data/efcore-inventory/Program.cs` and regenerate the inventory with `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 dotnet run --project tools/data/efcore-inventory -- tools/data/efcore-inventory.txt; dotnet build-server shutdown`. Then add a section headed with the type's inventory line, in ordinal order among the sections, with one row per inventory member of that type. Members the module does not offer are `unsupported` with `-` in the Darkraise cell.
  - The inventory lists only members declared on each type itself. If the counterpart's name is missing from its type's regenerated lines, it is declared on a base type (a non-generic base builder or `MemberEntry`) or on a `Microsoft.EntityFrameworkCore.Relational*BuilderExtensions` class; add that declaring type too.
  - A member with no EF Core counterpart gets a `darkraise-only` row under `## Darkraise only`, as `UseChainedSaves` does.
  - Types outside rule 3's namespaces (`DeleteBehavior` in `Darkraise.Data.Metadata`) are never named in a cell: Task 28 covers them in prose.
  - Known cases:
    - Task 3's five builders.
    - `HasConstraintName` on the reference builders, declared on ``Microsoft.EntityFrameworkCore.RelationalForeignKeyBuilderExtensions``.
    - K12's `NavigationEntry`, `ReferenceEntry<,>` and `CollectionEntry<,>` (EF Core's `ChangeTracking` types of those names).
    - K1's `QuerySplittingBehavior` (``Microsoft.EntityFrameworkCore.QuerySplittingBehavior``).
    - `UseQuerySplittingBehavior` (declared on ``Microsoft.EntityFrameworkCore.Infrastructure.RelationalDbContextOptionsBuilder`2``).
    - K5's `EF.Property`, `PropertyEntry` and `EntityEntry.Property`, and K10's `Include`, `ThenInclude`, `AsSplitQuery` and `AsSingleQuery`, already have sections.
  - These three files count among any such task's Files and its commit.
  - Task 28 adds the difference rows and paragraphs of §3.12 and the attribute rows; it does not re-add the per-member rows.
````
### New
````text
- Porting rows go with the API (porting rule 4: every public member of `Darkraise.Data`, `Darkraise.Data.ChangeTracking` and `Darkraise.Data.Metadata.Builders` is named by a `supported`, `different` or `darkraise-only` row). A task that adds such a member adds its rows to `src/Darkraise/Data/PORTING.md` in the same task, and `PortingGuideTests` and `DataBaseExitAcceptanceTests` pass at its end.
  - The inventory's type list does not change. The data-base-exit spec §3.3 fixes it, `DataBaseExitAcceptanceTests.a12_the_inventory_holds_exactly_the_types_of_the_list_and_no_members_for_attributes` holds it at 58 types, and §3.12 holds the guide "to the inventory as today". No task edits `tools/data/efcore-inventory/Program.cs`, `tools/data/efcore-inventory.txt` or that test, and no task adds an `### ` section under `## API tables`.
  - If the counterpart is a member of an inventory type, so that it already has a row in that type's section, that row changes from `unsupported` to `supported`. It changes to `different` instead when an EF Core overload is missing or the signature, return type or behaviour differs, and a `different` row always has a note naming what differs or is missing.
  - Every other new public member gets a `darkraise-only` row under `## Darkraise only`: `EF Core` cell `-`, `Darkraise` cell naming the member as `Type.Member`, and a note naming EF Core's counterpart when there is one (for example "EF Core: `ReferenceNavigationBuilder<TEntity, TRelatedEntity>.WithMany`"). That includes members of EF Core types the inventory does not list, which have "no counterpart among the inventory's members" (data-base-exit spec §3.2 item 4). This follows the precedent of `DatabaseServerException.SqlState`'s note naming Npgsql's member and of `UseChainedSaves`.
  - Types outside rule 3's namespaces (`DeleteBehavior` in `Darkraise.Data.Metadata`) are never named in a cell: Task 28 covers them in prose.
  - Known cases:
    - `darkraise-only`: every public member of Task 3's five builders, `HasConstraintName` and `UsingEntity` included; K12's `NavigationEntry`, `ReferenceEntry<,>` and `CollectionEntry<,>`; K1's `QuerySplittingBehavior` and its values; `UseQuerySplittingBehavior`.
    - Rows in existing sections: `HasOne` and `HasMany` of `Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<TEntity>`; K12's `Reference` and `Collection` of `Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<TEntity>` (the non-generic `EntityEntry` section's `Reference` and `Collection` rows stay `unsupported`); K5's `EF.Property`, `PropertyEntry` and `EntityEntry.Property`; K10's `Include`, `ThenInclude`, `AsSplitQuery` and `AsSingleQuery`.
  - `src/Darkraise/Data/PORTING.md` counts among any such task's Files and its commit.
  - Task 28 adds the difference rows and paragraphs of §3.12 and the attribute rows; it does not re-add the per-member rows.
````

## A35 — Task 3
Reason: The inventory's type list is frozen (A1), so the porting commit carries `PORTING.md` alone, and the session's uncommitted inventory changes are reverted.
Cost if wrong: the builder rows move from `## Darkraise only` into new inventory sections once the owner extends the type list.
### Old
````text
Then, per the Global Constraints' porting bullet, make a second commit, `git commit -m "docs(data): port the relationship builders"`, with `src/Darkraise/Data/PORTING.md`, `tools/data/efcore-inventory/Program.cs` and `tools/data/efcore-inventory.txt`:
- In the `EntityTypeBuilder<TEntity>` section, `HasOne` and `HasMany` become `supported` (or `different` with a note where the signature differs), naming `EntityTypeBuilder<TEntity>.HasOne` and `EntityTypeBuilder<TEntity>.HasMany`. The non-generic `EntityTypeBuilder` section's rows stay `unsupported`.
- The following types join `typeNames` and each gets a section:
  - in `Microsoft.EntityFrameworkCore.Metadata.Builders`, EF Core's ``ReferenceNavigationBuilder`2``, ``CollectionNavigationBuilder`2``, ``ReferenceCollectionBuilder`2``, ``ReferenceReferenceBuilder`2`` and ``CollectionCollectionBuilder`2``;
  - ``Microsoft.EntityFrameworkCore.RelationalForeignKeyBuilderExtensions``, whose `HasConstraintName` row names `ReferenceCollectionBuilder<TPrincipal, TDependent>.HasConstraintName` and `ReferenceReferenceBuilder<TEntity, TRelated>.HasConstraintName`;
  - any base type the regenerated lines show a counterpart is declared on.
- `UsingEntity` is `different`, with the note that `UsingEntity(string)` returns its `CollectionCollectionBuilder` (ledger ruling, Task 3).

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Porting|FullyQualifiedName~DataBaseExitAcceptance"`, then `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 python3 -m unittest tools.tests.test_data_base_exit_acceptance.A12_InventoryCheck; dotnet build-server shutdown`. Expected: PASS, with no `rule` line.
````
### New
````text
Then, per the Global Constraints' porting bullet, make a second commit, `git commit -m "docs(data): port the relationship builders"`, with `src/Darkraise/Data/PORTING.md` only:
- First run `git restore -- tools/data/efcore-inventory/Program.cs tools/data/efcore-inventory.txt`, and remove from `PORTING.md` the six `### ` sections an earlier attempt added: the five `Microsoft.EntityFrameworkCore.Metadata.Builders` navigation and relationship builder sections and `Microsoft.EntityFrameworkCore.RelationalForeignKeyBuilderExtensions`. The inventory's type list does not change, and `data-base-exit.acceptance.cs` is not edited.
- In the `Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<TEntity>` section, `HasOne` and `HasMany` become `supported`, naming `EntityTypeBuilder<TEntity>.HasOne` and `EntityTypeBuilder<TEntity>.HasMany`. They become `different` instead, with a note naming the missing overloads or the differing signature, when not every EF Core overload is offered as is. The non-generic `EntityTypeBuilder` section's rows stay `unsupported`.
- Under `## Darkraise only`, every public member of the five Darkraise builder types (`ReferenceNavigationBuilder<,>`, `CollectionNavigationBuilder<,>`, `ReferenceCollectionBuilder<,>`, `ReferenceReferenceBuilder<,>`, `CollectionCollectionBuilder<,>`, written with the type's own parameter names) gets one `darkraise-only` row per member name, with `EF Core` cell `-`. Each note names EF Core's counterpart (for example "EF Core: `ReferenceNavigationBuilder<TEntity, TRelatedEntity>.WithMany`").
  - `HasConstraintName`'s note says EF Core declares it on `RelationalForeignKeyBuilderExtensions`.
  - `UsingEntity`'s note says `UsingEntity(string)` returns its `CollectionCollectionBuilder` (ledger ruling, Task 3) and names the EF Core overloads it does not offer.

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Porting|FullyQualifiedName~DataBaseExitAcceptance"`, then `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 python3 -m unittest tools.tests.test_data_base_exit_acceptance.A12_InventoryCheck; dotnet build-server shutdown`. Expected: PASS, with no `rule` line, and `git status` shows no change to `tools/data/efcore-inventory/` or `tools/data/efcore-inventory.txt`.
````

## A36 — Task 28
Reason: Under A1, earlier tasks add no inventory sections, so Task 28's step cannot refer to "inventory sections that earlier tasks added".
Cost if wrong: only a wording mismatch; a Task 28 that added sections would fail A12 at once.
### Old
````text
2. PORTING.md rows per §3.12. The per-member rows and inventory sections that earlier tasks added under the Global Constraints' porting bullet stay as they are. This task adds the difference rows and `## Behaviour that differs` paragraphs of §3.12. They include `DeleteBehavior` in `Darkraise.Data.Metadata`, which no table cell can name because rule 3 resolves cells only in its five namespaces. The `HasOne`/`HasMany` rows of the non-generic `EntityTypeBuilder` section get a note pointing to `EntityTypeBuilder<TEntity>`.
````
### New
````text
2. PORTING.md rows per §3.12. The per-member rows that earlier tasks added under the Global Constraints' porting bullet stay as they are: rows in existing sections and `darkraise-only` rows. The inventory's type list does not change, and this task adds no `### ` section. This task adds the difference rows and `## Behaviour that differs` paragraphs of §3.12. They include `DeleteBehavior` in `Darkraise.Data.Metadata`, which no table cell can name because rule 3 resolves cells only in its five namespaces. The `HasOne`/`HasMany` rows of the non-generic `EntityTypeBuilder` section get a note pointing to `EntityTypeBuilder<TEntity>`.
````

## A37 — Task 28
Reason: "the new inventory lines" is the only text implying an extended inventory, and it contradicts §3.12's "as today" and the data-base-exit A12 test.
Cost if wrong: none beyond A1's.
### Old
````text
- `tests/Darkraise.Tests/Data/Model/ModelDocumentationTests.cs::Readme_relationship_samples_equal_their_tests` (new, beside `Readme_model_sample_equals_the_check`, over `relationships`, `include`, `explicit-loading`) and `tests/Darkraise.Tests/Data/Porting/PortingGuideTests.cs` (its existing guard rows over the new inventory lines): the README samples equal their test bodies between `// README:<name>` and `// README:end` (A28); the porting guard tests pass with every inventory row for a member this epic offers moved to `supported` or `different` and §3.12's difference rows present (Task 2's answers included); fails today because the samples and rows do not exist.
````
### New
````text
- `tests/Darkraise.Tests/Data/Model/ModelDocumentationTests.cs::Readme_relationship_samples_equal_their_tests` (new, beside `Readme_model_sample_equals_the_check`, over `relationships`, `include`, `explicit-loading`) and `tests/Darkraise.Tests/Data/Porting/PortingGuideTests.cs` (its existing guard rows over the inventory, whose type list stays as the data-base-exit epic fixed it): the README samples equal their test bodies between `// README:<name>` and `// README:end` (A28); the porting guard tests pass with every inventory row for a member this epic offers moved to `supported` or `different`, the members without an inventory counterpart in `darkraise-only` rows, and §3.12's difference rows present (Task 2's answers included); fails today because the samples and rows do not exist.
````

## A38 — Task 15
Reason: the `new principal` save row of Task 12's theory needs read-back references across batches, which arrive here; the case's one-batch script must change in this task.
Cost if wrong: one extra test file in Task 15's list and commit.
### Old
````text
- Test: `tests/Darkraise.Tests/Data/Saving/SaveLevelTests.cs`, `tests/Darkraise.Tests/Data/Saving/OptionsTests.cs` (existing; gains `Chained_saves_option`). Step 5 commits every file this list names: six in all.

**Interfaces:**
- Consumes: K8 (`SaveGraph`, references).
- Produces: K8 `SaveLevels.Split`, `DbContextOptions.ChainedSaves`, public `UseChainedSaves`.

**Items:** 10
**Depends on:** Task 14
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `SaveLevelTests::Three_levels_three_batches` (unit, scripted source, `UseChainedSaves(false)`): saving a new customer with two orders of two lines sends three batches inside one `BEGIN`…`COMMIT`; each later batch's parameters hold the earlier batch's read-back values; afterwards every order's `CustomerId` is the customer's generated id and every line's key its order's (A5, chaining off).
- `SaveLevelTests::No_generated_value_is_one_batch` (unit): a graph whose keys are all assigned is one batch, as today.
- `SaveLevelTests::Failure_in_a_later_level_rolls_back` (unit): a failing second batch rolls back and leaves every entity, entry, navigation and collection as before the save.
- `tests/Darkraise.Tests/Data/Saving/OptionsTests.cs::Chained_saves_option` (unit): `UseChainedSaves()` defaults to true, `UseChainedSaves(false)` sets it false, and neither changes the model key.
````
### New
````text
- Test: `tests/Darkraise.Tests/Data/Saving/SaveLevelTests.cs`, `tests/Darkraise.Tests/Data/Saving/OptionsTests.cs` (existing; gains `Chained_saves_option`), `tests/Darkraise.Tests/Data/Saving/NavigationDetectionTests.cs` (existing; the `new principal` case is rescripted). Step 5 commits every file this list names: seven in all.

**Interfaces:**
- Consumes: K8 (`SaveGraph`, references).
- Produces: K8 `SaveLevels.Split`, `DbContextOptions.ChainedSaves`, public `UseChainedSaves`.

**Items:** 10
**Depends on:** Task 14
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `SaveLevelTests::Three_levels_three_batches` (unit, scripted source, `UseChainedSaves(false)`): saving a new customer with two orders of two lines sends three batches inside one `BEGIN`…`COMMIT`; each later batch's parameters hold the earlier batch's read-back values; afterwards every order's `CustomerId` is the customer's generated id and every line's key its order's (A5, chaining off).
- `SaveLevelTests::No_generated_value_is_one_batch` (unit): a graph whose keys are all assigned is one batch, as today.
- `SaveLevelTests::Failure_in_a_later_level_rolls_back` (unit): a failing second batch rolls back and leaves every entity, entry, navigation and collection as before the save.
- `tests/Darkraise.Tests/Data/Saving/OptionsTests.cs::Chained_saves_option` (unit): `UseChainedSaves()` defaults to true, `UseChainedSaves(false)` sets it false, and neither changes the model key.
- `tests/Darkraise.Tests/Data/Saving/NavigationDetectionTests.cs::Each_navigation_change_is_reflected`, case `new principal` (existing; the save-row half Task 12 could not meet, because the new customer's key is generated by the same save): its script is rewritten for the provider-neutral path (if the scripted provider's dialect chains, its options turn chained saves off), so the save sends the customer's `INSERT` alone in the first batch, answered with key 5, and `UPDATE "Order" SET "CustomerId" = $1 WHERE "Id" = $2` alone in a later batch with parameters `[(ScalarKind.Int32, 5), (ScalarKind.Int32, 10)]`, the first batch's read-back; afterwards `fresh.Id` and `order.CustomerId` are 5 and both entries are `Unchanged`. Fails before this task because the UPDATE goes in the INSERT's batch carrying `CustomerId` 1.
````

## A39 — Task 19
Reason: the existing `["join"]` refusal case asserts the opposite of spec decision 12 and A15, so it fails under any correct Task 19; it is a refusal assertion, not A26 golden SQL, statements or DDL, so removing it is not a golden edit.
Cost if wrong: one refusal row restored as a still-refused case (for example `GroupJoin` alone) in a follow-up test edit.
### Old
````text
- Test: `tests/Darkraise.Tests/Data/Query/JoinGoldenTests.cs`
````
### New
````text
- Test: `tests/Darkraise.Tests/Data/Query/JoinGoldenTests.cs`
- Modify: `tests/Darkraise.Tests/Data/Query/OperatorGoldenTests.cs` (existing; remove the `["join"]` entry of `BuildRefusalCases`, which refuses `Patrons(s).Join(s.Visits, p => p.Id, v => v.PatronId, (p, v) => p)`: spec decision 12 and A15 make that query translate, and its SQL is pinned by `JoinGoldenTests::Table_rows`. Every other refusal case of the method, `second-set` included, stays unchanged. This is not a golden edit under A26: it removes a refusal assertion, not golden SQL, save statements or DDL). Step 5 commits every file this task names: five in all.
````

## A40 — Task 19
Reason: the a4 acceptance block that refuses `Join` asserts the opposite of spec decision 12, §3.6 and A15, so it fails under any correct Task 19. Removing it is not a golden edit under A26.
Cost if wrong: a `GroupJoin`-without-`SelectMany` block is added to the same test in a follow-up edit.
### Old
````text
- Modify: `tests/Darkraise.Tests/Data/Query/OperatorGoldenTests.cs` (existing; remove the `["join"]` entry of `BuildRefusalCases`, which refuses `Patrons(s).Join(s.Visits, p => p.Id, v => v.PatronId, (p, v) => p)`: spec decision 12 and A15 make that query translate, and its SQL is pinned by `JoinGoldenTests::Table_rows`. Every other refusal case of the method, `second-set` included, stays unchanged. This is not a golden edit under A26: it removes a refusal assertion, not golden SQL, save statements or DDL). Step 5 commits every file this task names: five in all.
````
### New
````text
- Modify: `tests/Darkraise.Tests/Data/Query/OperatorGoldenTests.cs` (existing; remove the `["join"]` entry of `BuildRefusalCases`, which refuses `Patrons(s).Join(s.Visits, p => p.Id, v => v.PatronId, (p, v) => p)`: spec decision 12 and A15 make that query translate, and its SQL is pinned by `JoinGoldenTests::Table_rows`. Every other refusal case of the method, `second-set` included, stays unchanged. This is not a golden edit under A26: it removes a refusal assertion, not golden SQL, save statements or DDL).
- Modify: `tests/Darkraise.Tests/Data/data-linq-queries.acceptance.cs` (existing; in `DataLinqQueriesRefusalAcceptance.a4_an_untranslatable_form_throws_naming_the_subexpression_and_opens_no_connection`, delete only the last block, `Assert.Contains("Join", (await Refused(source, shop.Patrons.Join(shop.Visits, p => p.Id, v => v.PatronId, (p, v) => p.Id))).Message, StringComparison.Ordinal);`. This epic's decision 12, §3.6 and A15 replace that query's refusal under the earlier spec's A4 with a translation. Every other block of the test, and `a4_last_and_a_second_set_are_refused`, stays unchanged, and no replacement assertion is added: `JoinGoldenTests::Refusals` pins the join refusal still in force (A16). This is not a golden edit under A26). Step 5 commits every file this task names: six in all.
````

## A41 — Task 26
Reason: spec A15 (anonymous composite join key on the server) together with A25 (zero-warning NativeAOT run of every row) needs one more suppressed method, and two pre-plan guards pin that list.
Cost if wrong: two expected-list entries and one comment line are reverted, and those two §3.6 forms lose their server rows.
### Old
````text
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`
````
### New
````text
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`
- Modify: `tests/Darkraise.Tests/Data/Aot/DataAotProjectTests.cs` (existing; in `Query_projection_suppressions` add `"RelationshipQueries.cs: IL2026 on Query_graph_JoinForms",` as the last element of the expected list, keeping ordinal order, and extend the comment above the assertion to: `// The model epic's anonymous HasKey case keeps its own suppression; queries add one per projection form; the relationships epic adds one for the anonymous composite join key and GroupJoin carrier (§3.6).` Nothing else changes.)
- Modify: `tests/Darkraise.Tests/Data/data-linq-queries.acceptance.cs` (existing; in `DataLinqQueriesRepositoryAcceptance.a28_the_suite_holds_one_suppressed_method_per_projection_form_and_the_aot_app_keeps_its_gates` add `"Query_graph_JoinForms"` as the last element of the expected array, keeping ordinal order. Every other assertion of the test stays unchanged.) Neither edit is a golden edit under A26: they extend a list of suppressed test methods, not golden SQL, save statements or DDL. `Query_graph_JoinForms` is the only method of the new rows that carries `[UnconditionalSuppressMessage("Trimming", "IL2026", …)]`, and every result projection of the rows is a record constructor. Step 5 commits every file this task names: five in all.
````

## A42 — Task 28
Reason: Raising the floors (Step 3.3) fails five pre-plan Python pins that the Integration check runs; the Files list must name them.
Cost if wrong: three extra files in the docs commit, which `e89e1554f` already set as precedent.
### Old
````text
- Modify: `tests/Darkraise.Tests/Data/Model/ModelDocumentationTests.cs` (Step 1's new test), and `tests/Darkraise.Tests/Data/Porting/PortingGuideTests.cs` only if its guard rows change. Step 5 commits the files of this task that changed: nine when both tests change.
````
### New
````text
- Modify: `tests/Darkraise.Tests/Data/Model/ModelDocumentationTests.cs` (Step 1's new test), and `tests/Darkraise.Tests/Data/Porting/PortingGuideTests.cs` only if its guard rows change.
- Modify: `tools/tests/test_workflows.py`, `tools/tests/test_data_aot_test_app_acceptance.py`, `tools/tests/test_data_ci_services_acceptance.py` (existing; their `--minimum-expected-tests` pins follow Step 3.3's floors, as `e89e1554f` did in the previous data epic: `238` becomes the new Linux floor (309) in the regexes of `test_workflows.py` (two), `test_data_aot_test_app_acceptance.py` (one) and `test_data_ci_services_acceptance.py` (one); `11` becomes `12` in `test_workflows.py`'s Windows no-server regex; `test_A9_the_run_step_has_a_timeout_a_results_file_and_the_minimum_of_238` is renamed to end in `_309`. Each pin keeps pinning the exact floor; nothing else in these files changes. This is not a golden edit under A26). Step 5 commits the files of this task that changed: twelve when both tests change.
````

## A43 — Task 28
Reason: The commit count follows A1's Files list.
Cost if wrong: none.
### Old
````text
`git commit -m "docs(data): document relationships"` with the nine files.
````
### New
````text
`git commit -m "docs(data): document relationships"` with the files of this task that changed: twelve when both tests change.
````
