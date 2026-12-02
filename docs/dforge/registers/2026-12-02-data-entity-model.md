# Data entity model and typed accessors — requirements

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 11, R17 to R19; architecture spec (docs/dforge/specs/2026-11-29-data-architecture-design.md) §3.4, §3.5, §3.14 and §3.15 row 11; register 2026-11-29-data-aot-test-app row 6; register 2026-11-30-data-postgres-driver row 87
**Covers:** docs/dforge/specs/2026-12-02-data-entity-model-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R17 For every entity type of a context's DbSet<T> properties and every type named by Entity<T>(), the module builds once at startup, through reflection the AOT analyzers accept, a factory, typed property getters and setters, a row materializer, snapshot and compare functions and key accessors. No per-row path boxes a value of an R19 type. Unsupported shapes (no usable constructor, unsupported property type) fail at startup naming the entity and property. | - | - | open | - |
| 2 | R18 The model is built at startup from conventions (key Id or <Type>Id, table from the set name, column from the property name, nullability from annotations), data annotations ([Table], [Column], [Key], [Required], [MaxLength], [NotMapped], [DatabaseGenerated]) and an EF-style OnModelCreating (Entity<T>(), ToTable, HasKey including composite keys, Property(...) with HasColumnName, HasColumnType, IsRequired, HasMaxLength, HasDefaultValueSql, enum-to-string conversion, HasIndex, IsUnique). An invalid model fails at startup naming the entity and property. | - | - | open | - |
| 3 | R19 Supported property types in the base are those of R15 and their nullable forms. | - | - | open | - |
| 4 | Architecture §3.15 row 11: the startup failures of decisions 7 (unassigned auto-property set) and 11 (nullable enum not named with Property(...)) | - | - | open | - |
| 5 | Architecture §3.15 row 11: G3's allow-list entry for set discovery (§3.5) | - | - | open | - |
| 6 | Architecture §3.15 row 11: the failure for a set whose type is not in the closed model, and discovery reading only TContext's properties (§3.5, §3.14) | - | - | open | - |
| 7 | Architecture §3.15 row 11: what one runtime type given options of different TContext does | - | - | open | - |
| 8 | Architecture §3.15 row 11: an operation on the building context from inside OnModelCreating or a set getter throws instead of waiting on its own build | - | - | open | - |
| 9 | Architecture §3.15 row 11: the first task runs the named nullable enum binder under NativeAOT | - | - | open | - |
| 10 | AOT app register row 6 (R10, Windows half): typed accessors, a runtime-built model, expression translation and materialization publish with zero warnings and run on Windows | - | - | open | - |
| 11 | Postgres driver register row 87: BehaviourSuiteTests Idle_rule_cases does not finish within 60 s on postgres-14 and postgres-18 in a Debug build (tools/test.sh's default configuration); it passes in Release and in CI | - | - | open | - |
| 12 | Values in mapping errors (out-of-range enum, unknown enum name, enum value with no name) behind the context's sensitive-data option | - | - | deferred | Fable spec review 2026-12-02: epic 12 owns context logging and the opt-in (programme row 12); this epic names entity, property and fault only |
| 13 | Porting guide items: composite keys and indexes by anonymous-type lambda raise IL2026 (use the names form); [StringLength], [ForeignKey] and [InverseProperty] are not read; get-only auto-properties need private set | - | - | deferred | Fable spec review 2026-12-02: epic 15's porting guide (programme row 15) |
