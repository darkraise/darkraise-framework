# Data entity model and typed accessors — requirements

**Frozen 2026-12-17:** the data programme is tracked in docs/dforge/plans/2026-12-17-data-programme.md (dforge 6); this file is history and is not updated.

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 11, R17 to R19; architecture spec (docs/dforge/specs/2026-11-29-data-architecture-design.md) §3.4, §3.5, §3.14 and §3.15 row 11; register 2026-11-29-data-aot-test-app row 6; register 2026-11-30-data-postgres-driver row 87
**Covers:** docs/dforge/specs/2026-12-02-data-entity-model-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R17 For every entity type of a context's DbSet<T> properties and every type named by Entity<T>(), the module builds once at startup, through reflection the AOT analyzers accept, a factory, typed property getters and setters, a row materializer, snapshot and compare functions and key accessors. No per-row path boxes a value of an R19 type. Unsupported shapes (no usable constructor, unsupported property type) fail at startup naming the entity and property. | docs/dforge/plans/2026-12-02-data-entity-model.md | A1, A4, A6, A7, A16, A25, A26 | done | - |
| 2 | R18 The model is built at startup from conventions (key Id or <Type>Id, table from the set name, column from the property name, nullability from annotations), data annotations ([Table], [Column], [Key], [Required], [MaxLength], [NotMapped], [DatabaseGenerated]) and an EF-style OnModelCreating (Entity<T>(), ToTable, HasKey including composite keys, Property(...) with HasColumnName, HasColumnType, IsRequired, HasMaxLength, HasDefaultValueSql, enum-to-string conversion, HasIndex, IsUnique). An invalid model fails at startup naming the entity and property. | docs/dforge/plans/2026-12-02-data-entity-model.md | A8, A10, A11, A12, A14 | done | - |
| 3 | R19 Supported property types in the base are those of R15 and their nullable forms. | docs/dforge/plans/2026-12-02-data-entity-model.md | A1, A2, A5 | done | - |
| 4 | Architecture §3.15 row 11: the startup failures of decisions 7 (unassigned auto-property set) and 11 (nullable enum not named with Property(...)) | docs/dforge/plans/2026-12-02-data-entity-model.md | A9, A13 | done | - |
| 5 | Architecture §3.15 row 11: G3's allow-list entry for set discovery (§3.5) | docs/dforge/plans/2026-12-02-data-entity-model.md | A20 | done | - |
| 6 | Architecture §3.15 row 11: the failure for a set whose type is not in the closed model, and discovery reading only TContext's properties (§3.5, §3.14) | docs/dforge/plans/2026-12-02-data-entity-model.md | A15, A18 | done | - |
| 7 | Architecture §3.15 row 11: what one runtime type given options of different TContext does | docs/dforge/plans/2026-12-02-data-entity-model.md | A15 | done | - |
| 8 | Architecture §3.15 row 11: an operation on the building context from inside OnModelCreating or a set getter throws instead of waiting on its own build | docs/dforge/plans/2026-12-02-data-entity-model.md | A17 | done | - |
| 9 | Architecture §3.15 row 11: the first task runs the named nullable enum binder under NativeAOT | docs/dforge/plans/2026-12-02-data-entity-model.md | A1, A3 | done | - |
| 10 | AOT app register row 6 (R10, Windows half): typed accessors, a runtime-built model, expression translation and materialization publish with zero warnings and run on Windows | docs/dforge/plans/2026-12-02-data-entity-model.md | A23 | done | - |
| 11 | Postgres driver register row 87: BehaviourSuiteTests Idle_rule_cases does not finish within 60 s on postgres-14 and postgres-18 in a Debug build (tools/test.sh's default configuration); it passes in Release and in CI | docs/dforge/plans/2026-12-02-data-entity-model.md | A22 | done | - |
| 12 | Values in mapping errors (out-of-range enum, unknown enum name, enum value with no name) behind the context's sensitive-data option | - | - | deferred | Fable spec review 2026-12-02: epic 12 owns context logging and the opt-in (programme row 12); this epic names entity, property and fault only |
| 13 | Porting guide items: composite keys and indexes by anonymous-type lambda raise IL2026 (use the names form); [StringLength], [ForeignKey] and [InverseProperty] are not read; get-only auto-properties need private set | - | - | done | epic 15 (2026-12-06): src/Darkraise/Data/PORTING.md covers each item — the names form for composite keys and indexes (IL2026 on the anonymous-type lambda), [StringLength] different (not read; HasMaxLength), [ForeignKey] and [InverseProperty] unsupported (not read), get-only auto-properties need a private set (commit 6c915253c) |
| 14 | Preflight-27 (parked): DataAotProjectTests named in the plan's Task 1 Step 3.3 pins no counts | - | - | deferred | ruling: harmless no-op; the step's filter surfaces any count assertion |
| 15 | Preflight-26 (parked): the worktree sat on auto/data-entity-model while pool CI runs only on feat/** pushes | - | - | deferred | ruling: plan text stands; the finish pushed feat/data-entity-model for A23 |
| 16 | ReaderTests.cs (A_drain_past_its_bound…): the upper bound of InRange cannot fail on its own | - | - | open | - |
| 17 | Postgres Cancellation.cs class comment 'Each wait for the server arms them' no longer covers every arming | - | - | open | - |
| 18 | Task 3 verification: the Release half of Step 2 (Idle_rule_cases in Release) was not run in the task | - | - | open | - |
| 19 | ReadMessageAsync arms the caller token only on a waiting read; no endless path was found outside a drain, but no test pins it | - | - | open | - |
| 20 | OptionsTests.cs: a PostgresSource created in a test is never disposed | - | - | open | - |
| 21 | OptionsTests.cs: every run adds about seven pooled sources to the process-wide table, each with a live pruning timer for the test host's life | - | - | open | - |
| 22 | PostgresSources.cs: the internal factory overload and failure eviction go beyond the brief's single GetOrCreate(string) | - | - | deferred | kept: the overload serves the tests and failure eviction is required behaviour |
| 23 | ModelTableTests.cs: joining the build depends on a 200 ms sleep | - | - | open | - |
| 24 | ModelTable.cs: a task started inside OnModelCreating keeps the 'under build' mark after the build ends | - | - | open | - |
| 25 | ModelTableTests.cs: DbContext instances are created and never disposed | - | - | open | - |
| 26 | AllocationTests exact-budget comparison failed under full-suite load (+224 bytes) | - | - | done | fixed in the finish: two-sided margin and the DataAllocation collection run alone (fc11880ea) |
| 27 | TlsTests A_cancel_goes_over_tls_when_the_connection_does hits its 30 s TaskCanceledException under full-suite load (pre-existing, 7fe3625db) | - | - | open | - |
| 28 | data-entity-model.acceptance.cs: QA's A2 Quote helper does not double an embedded double quote (test-only) | - | - | open | - |
| 29 | A4 'exactly the budget': the allocation tests accept under 1 KiB per 1,000-row pass; the spec and plan do not record the margin | - | - | open | - |
| 30 | data-entity-model.acceptance.cs: QA's A4 Kinds test measures GetKey but not materializer.ReadKey (covered by AllocationTests only) | - | - | open | - |
| 31 | NullabilityReader.cs: no test drives the NullabilityInfoContextSupport=false branch; a regression gives a raw exception instead of the collected failure | - | - | open | - |
| 32 | ModelTable.cs: a task started in a failed build keeps the key in its flow; a GetModel from it while another thread retries throws 'being built by this flow' instead of waiting | - | - | open | - |
| 33 | Allocation mutation check covers an added per-row allocation only, not a removed one | - | - | open | - |
| 34 | DataAotTestAppAcceptance A7: the 3 s duration pin failed under load | - | - | done | fixed in the finish: duration bounded, not pinned (105d7b8fa) |
| 35 | Foreign (testing framework): darkraise-core-tests under --coverage crashes after 959 passes with COMException 0x80131130 'Unable to get nested type properties' (exit 134); fails CI's Framework coverage step and TestingPlatformToolingAcceptance a10 intermittently (3 of 4 runs at 66722e9; also feat/jpeg-codec run 46809634629) | - | - | open | - |
| 36 | Foreign (data, earlier epic ab3ccc9e6): BehaviourRowsTests.A_test_that_blocks_its_thread_fails_at_the_limit took 4.16 s against its 3 s wall-clock bound on CI | - | - | open | - |
| 37 | Foreign (Windows only): 12 WIC imaging tests and DontStarve AnimCorpusIndexTests (locked folder) fail in the windows=true dispatch | - | - | open | - |
| 38 | Foreign (testing framework): TestingFrameworkProcessAcceptanceTests A5 Kind06 fixture times out under host load | - | - | open | - |
| 39 | Foreign (imaging): JpegCodecAcceptanceTests a3, a7 and a15 read the LFS conformance corpus without the Category=Corpus trait, so they fail in a checkout without the LFS files instead of being excluded | - | - | open | - |
| 40 | Foreign (git): RepositoryWatcherTests.A_throwing_handler_is_traced found no trace within 7 s on CI (push run 46864598452 attempt 4); EditorServerTests.The_server_keeps_listening_after_failing_to_create_a_pipe_instance fails intermittently in full local runs | - | - | open | - |
| 41 | Foreign (load-sensitive timeouts): under host load above 38 on 16 cores, CoreAotAcceptanceTests a5 (dotnet over 600 s), TestingPlatformToolingAcceptance a11 (darkraise-aot over 5 min) and SpotHealTests.AHugeBrushDraggedFarOffTheCanvasRasterizesOnlyTheCanvas fail and the xUnit core process exceeds tools/test.sh's 1800 s | - | - | open | - |
