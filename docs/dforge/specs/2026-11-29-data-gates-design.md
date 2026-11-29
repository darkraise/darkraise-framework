# Data module: data gates declared — design

**Written 2026-11-29.** Data programme epic 8 (`docs/dforge/specs/2026-11-28-data-module-design.md`, R12, with
R4, R5, R6 and R7), after the NativeAOT data test app epic (`docs/dforge/specs/2026-11-29-data-aot-test-app-design.md`).
darkraise-framework at `ec0a30f06`.

**Execution strategy:** sequential — inline execution; one plan on `feat/data-gates` (§3.7).

**Depth:** standard — interface

---

## Decisions

Inherited, not asked again:

1. **Process.** The full dforge flow (owner, 2026-11-29: every remaining data epic; no fast mode is offered).
2. **Where the gates live** (architecture decision 5, "Build the small part now"): the data gates are declared in
   `docs/dforge/gates.md`, beside the media programme's, and the media epics absorb or extend them when they land.
3. **Builds, tests and CI** (programme constraint 5): builds and filtered tests on the dev host under the memory
   cap; the branch is pushed for one pool run at the epic's end.

Asked in this epic's brainstorm (2026-11-29), with the owner's answers quoted:

4. **How the data rules join the manifest.** Asked whether to generalise gates 7 and 8 and add data-only gates, keep
   a separate data section, or fold everything into existing gates. Answer: **"Generalise + add (Recommended)"** —
   gates 7 and 8 are reworded to cover both modules (`DatabaseException`, Data paths), and new gates cover only what
   is data-specific. The option named R5 and "R4's caps and fuzz target per parser" as the new gates' content;
   designing it showed that R4 fits gate 7 whole (its Green already asks for caps checked before the allocation,
   cancellation, typed failures and gate 4's coverage of the target), so this design adds one gate, 9, holding R5
   and the part of R6 no scan can see (§3.3). The spec review confirms or reverses that.
5. **The ported-file header.** Asked which header data ports carry, since architecture spec §3.13's one-line
   `// Ported from` form is invisible to the existing scanner. Answer: **"Origin header, 3 lines
   (Recommended)"** — data ports use the existing `// Origin:` / `// Version:` / `// Licence:` lines without the two
   attestation lines; the one scanner accepts that form for files under `src/Darkraise/Data`; §3.13 is amended.
6. **Publishing.** Asked whether `publish.yml` starts the database servers and requires the data tests and the
   NativeAOT app. Answer: **"Yes, gate publish (Recommended)"** — `publish.yml` passes `database: true`, so a
   `master` or tag publish runs the `Category=Database` tests and the data-aot steps with the matching-counts check
   before packing, exactly as a feature-branch push does.
7. **R4 and R5 before any driver exists.** Answer: **"Judgment now, tests later (Recommended)"** — R4 and R5 are
   reviewer verdicts with named evidence now; this epic adds only the machine checks that hold on an empty module;
   each driver epic adds its own tests. The first driver's tests are register row 6, deferred to epic 10.

Recorded from standing owner rules, not asked:

Finish: merge

(owner, 2026-11-29: a green data branch is merged into local `master` by the session.)

Worktree: worktree

(`CLAUDE.md`: one worktree per body of work; the primary checkout stays on `master`.)

## 1. Goal

R12: the gates every data epic passes before merge are declared — R1, R2, R4 with its fuzz target, R5, R6, R7 and
the R3 run. After this epic, `docs/dforge/gates.md` names, for each of those, the gate that proves it, a data epic
that breaks one is stopped by dforge:running-gates before its merge, and a `master` publish cannot pack a build whose
data tests or NativeAOT data app failed.

## 2. Scope

In:

- `docs/dforge/gates.md`: an intro line on requirement prefixes; data clauses in the Why of gates 2, 4 and 5; gates 7
  and 8 reworded to cover both modules; a new gate 9, "Data review" (§3.1 to §3.3).
- `src/Darkraise/Data/.editorconfig`, making CS1591 an error for the module (§3.4).
- The origin-header scan accepts the three-line header under `src/Darkraise/Data` (§3.5).
- `publish.yml` passes `database: true` to the portable workflow (§3.6).
- The tool tests that pin the manifest and the workflows; dated notes in the architecture and CI services specs, the
  programme register, and `CLAUDE.md` (§3.7).

Out:

- Machine checks of R4 and R5: they need a driver to check (decision 7; register row 6, epic 10).
- R1's one-provider proof (epic 10, data AOT test app decision 6) and R8's benchmark rows (epic 9): R12 does not name
  R8, and R1's gate is the guard tests the push run already holds.
- Any change to the media gates' commands, their Green text for media code, or their `Applies` paths for gates 1
  to 6.
- Restoring hosted Windows and macOS runners: `publish.yml`'s macOS leg is refused for billing today (run
  46249481138, 2026-11-29), so no publish completes until the owner restores them; this epic does not change that
  leg.

## 3. Design

### 3.1 Requirement numbers in the manifest

Both programmes number their requirements from R1, and `gates.md` today names the media stack spec's numbers bare.
The manifest gains one line under its H1, after the existing paragraph:

> Requirement numbers without a prefix are the portable media stack spec's
> (`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`); `data R<n>` are the data module spec's
> (`docs/dforge/specs/2026-11-28-data-module-design.md`).

Every data clause below names its requirement as `data R<n>`.

### 3.2 Where each R12 requirement is proved

| Requirement | Proved by | Change |
|---|---|---|
| data R1 (core only, no package or native import, AOT warning-free build) | gate 2 (no new project), gate 5 (core build at zero warnings, `CorePortabilityTests`, guard rule G7) | Why of gates 2 and 5 |
| data R2 (no runtime code generation, reflection only where listed) | gate 5 (guard rules G1 to G6 of `src/Darkraise/Data/README.md`) | Why of gate 5 |
| data R4 with its fuzz target | gate 7 (each parser's caps, cancellation, command timeout, typed failure) and gate 4 (each registered target's clean hour) | gate 7 reworded; Why of gate 4 |
| data R5 | gate 9 | new |
| data R6 | gate 5 (the origin-header scan, §3.5) and gate 9 (a port that omits its header) | Why of gate 5; gate 9 |
| data R7 | gate 8 and the build (CS1591, §3.4) | gate 8 reworded |
| the R3 run | gate 5 (the push run's Data tests, the NativeAOT app, and the summary's matching counts) | Why of gate 5 |

Gate 4 needs no command change: `tools/gates/fuzz_floor.py` reads every `fuzz.` asset of
`tests/assets/verification/register.json`, so a driver epic's targets join the floor when that epic registers them.
Gate 5 needs no command change: `ci.yml` already passes `database: true` for a push, and the Summary step's
`--same-counts data data-aot` fails the job when the two runs disagree (data AOT test app spec, A13).

The Why lines gain these clauses (the existing text stays and the clause follows it):

- Gate 2: `data R1 puts the data module in core as well.`
- Gate 4: `data R4 gives every database parser a fuzz target; a driver epic registers it as a fuzz. asset, which this gate then reads.`
- Gate 5: `for the data module the run also holds the guard rules of src/Darkraise/Data/README.md (data R1, R2), the origin-header scan over data ports (data R6), and the Category=Database tests and the NativeAOT data test app against the same servers with matching counts (the R3 run of data R12).`

### 3.3 Gates 7, 8 and 9

Gate 7, "Untrusted-input contract", keeps its title, Command (`true`) and Evidence (`judgment`):

- **Applies:** `a parser or decoder of external input added or changed: an image, container or document decoder, or a
  parser of bytes from a database server or a database file under src/Darkraise/Data/`
- **Green:** `for each such parser or decoder, the reviewer names the line where each declared size is checked
  against a caller-settable cap before the allocation it sizes (for a decoder: dimensions, pixel count, frame count,
  decompressed size, nesting depth; for a database parser: packet, row and field lengths), the CancellationToken
  check in each row, block, object or message loop (a check once per bounded band of rows counts as the row loop's),
  for a database parser the line where the command timeout ends the read, and that malformed input fails only with a
  FileFormatException subclass (a decoder) or a DatabaseException subclass of the data module (a database parser);
  and gate 4 covered the target that reaches it`
- **Why:** `R2's three clauses and data R4's are not all machine-checked.`

Gate 8, "Documentation", keeps its title, Command, Evidence and Applies (`a public type added under src/`):

- **Green:** the existing text, followed by `; a public type under src/Darkraise/Data/ is documented in
  src/Darkraise/Data/README.md, and the module's first public type brings that README's runnable sample and the
  test that holds it`
- **Why:** `R7 and data R7.`

Gate 9, "Data review", is new:

- **Command:** `true`
- **Evidence:** `judgment`
- **Applies:** `changes under src/Darkraise/Data/`
- **Green:** `the reviewer names, for each driver connection the change adds or changes, the line that turns TLS on
  with certificate validation by default and the caller option that is the only way to turn either off; for each
  log call the change adds in the module, that it carries no credential and no parameter value, or the opt-in option
  that guards it; for each path the change adds from a LINQ query or the raw SQL API to command text, the place
  where each value becomes a parameter, and that the only text spliced into SQL is an identifier quoted by the
  dialect; and for each file the change adapts from an origin of the architecture spec's §3.13, that it opens with
  the three-line origin header and that its origin is in THIRD-PARTY-NOTICES.md`
- **Why:** `data R5 is not machine-checked until its driver epics add tests (data gates spec, decision 7), and the
  origin-header scan reads only files that open with an origin header, so a port that omits it (data R6) is seen
  only by a reviewer.`

A clause with nothing to name (no connection, log call, SQL path or port in the change) is satisfied by saying so.
Gate 9 runs after gate 8, so it adds a judgment only when gates 1 to 8 are green, and it uses no `Tier` field
(branch level, as gates 7 and 8).

### 3.4 Documentation errors in the module

`src/Darkraise/Data/.editorconfig` holds exactly what `src/Darkraise/IO/.editorconfig` holds:

```
[*.cs]
dotnet_diagnostic.CS1591.severity = error
```

The module has no type today, so the file changes no build output; from the first public type on, an undocumented
public member fails the core build, which is gate 8's first clause and R7's first half. R7's second half (the
README's runnable sample) arrives with the first public type, as gate 8's Green says.

### 3.5 The three-line origin header

`tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs` scans `src`, `tools`, `tests` and `samples`
for files whose first line starts with `// Origin: ` and checks five lines. It changes so that a file whose
repository-relative path starts with `src/Darkraise/Data/` needs only the first three:

```
// Origin: https://github.com/npgsql/npgsql/blob/v10.0.0/src/Npgsql/Internal/NpgsqlReadBuffer.cs
// Version: Npgsql 10.0.0, adapted for Darkraise.Data.
// Licence: PostgreSQL License (THIRD-PARTY-NOTICES.md).
```

Lines 1 to 3 follow today's rules (the `// Origin: ` prefix, the `// Version: ` prefix, the `// Licence: ` prefix
ending in ` (THIRD-PARTY-NOTICES.md).`, and the origin's project link present in `THIRD-PARTY-NOTICES.md`). Under
`src/Darkraise/Data/` lines 4 and 5 are not checked; everywhere else they stay the two attestation lines. The
scan checks the Version line's prefix only; `<project> <version>, adapted for Darkraise.Data.` is the convention
§3.13's note states and gate 9's reviewer reads. Only the
generic scan (`Every_origin_header_is_complete_and_noticed`) changes; `Every_ported_file_carries_its_origin` keeps
its fixed list of media ports. The rule is fixed in the fixture test `The_header_rules_convict` and a new theory
beside it: a valid data header passes, and a data header whose third line is not the Licence line, one whose origin
is missing from the notices, and a three-line header outside `src/Darkraise/Data/` are convicted.

Architecture spec §3.13's sentence on the header gains a dated note replacing the one-line form with these three
lines.

### 3.6 Publishing

`publish.yml`'s `portable` job gains `database: true` under `with:`, beside `macos: true`. The reusable workflow
then runs on the Linux leg exactly the steps a push runs: the Test step excludes `Category=Database`, the data test
app is published before the servers start, the servers start, the Data tests and the NativeAOT run follow, the
servers stop, and the Summary step compares the two runs' counts. `publish` already `needs: portable`, so a red
data step stops the publish. The macOS leg ignores the input, as it does under `ci.yml`.

### 3.7 Delivery and testing

One plan on `feat/data-gates` in the worktree `../darkraise-framework-data-gates`, cut from `master`. It changes:

- `docs/dforge/gates.md` (§3.1 to §3.3);
- `tools/tests/test_gates_manifest.py`: `TITLES` gains `Data review`; a new test asserts that each of data R1 to R7
  appears as `data R<n>` in some gate's Why, and that gates 1 to 6 keep their Command, Green, Evidence and Applies
  values unchanged against a copy held in the test;
- `src/Darkraise/Data/.editorconfig` (§3.4);
- `PortedFileHeaderTests` (§3.5);
- `.github/workflows/publish.yml` and `tools/tests/test_workflows.py`, whose assertion that `publish.yml` passes no
  `database` input becomes one that its `portable` job passes `database: true` (§3.6);
- dated notes: architecture spec §3.13 (the header) and §3.11 (epic 8 done), CI services spec §3.6 (`publish.yml`
  now passes the input), programme register row 8, and `CLAUDE.md`'s CI paragraph ("`publish.yml` does not" becomes
  "`publish.yml` does too").

Each task is verified on the dev host under the memory cap: `timeout 600 python3 -m unittest discover -s tools/tests`
for the tool tests, and a filtered run of the core suite's dll (`--filter-class` on `PortedFileHeaderTests`) after a
`timeout 1800` Release build of `tests/Darkraise.Tests`, then `dotnet build-server shutdown`. The branch is pushed
for one pool run at the end (decision 3), and dforge:running-gates runs the manifest this epic writes, gate 9
included, at the finish. Nothing here behaves differently on Windows or macOS: the scan reads text, the editorconfig
is read by the compiler on every platform, and the workflow change runs on the pool.

## Acceptance

A1. [test, high] `docs/dforge/gates.md` declares gates 1 to 9, numbered contiguously, the first eight with today's titles and gate 9 titled `Data review` with Command `true`, Evidence `judgment` and an Applies naming `src/Darkraise/Data/`; `tools/tests/test_gates_manifest.py` and `tools/tests/test_gates_declared_acceptance.py` pass.
A2. [test, high] Each of data R1, R2, R3, R4, R5, R6 and R7 is named as `data R<n>` in at least one gate's Why, and each of the bare R1, R2, R3, R5, R6 and R7 is still named in at least one.
A3. [test, neg, high] Gates 1 to 6 keep their Command, Green, Evidence and Applies values exactly as they were at `ec0a30f06`; only their Why lines change.
A4. [demo, high] Gate 7's Green names packet, row and field caps, the command timeout and `DatabaseException` beside today's decoder clauses; gate 8's names `src/Darkraise/Data/README.md`; gate 9's names the four checks of §3.3 (TLS default, logging, parameters, origin headers).
A5. [test, high] With `src/Darkraise/Data/.editorconfig` in place, a probe public type without an XML comment added under `src/Darkraise/Data/` fails the core build with CS1591, and the build passes again once the probe is removed.
A6. [test, high] The origin-header scan accepts a file under `src/Darkraise/Data/` that opens with the three lines of §3.5 and whose origin's project link is in `THIRD-PARTY-NOTICES.md`.
A7. [test, neg, high] The scan convicts a file under `src/Darkraise/Data/` whose third line is not the Licence line, one whose origin link is missing from the notices, and a three-line header outside `src/Darkraise/Data/`.
A8. [test, high] `publish.yml`'s `portable` job passes `database: true`, `ci.yml`'s still does, and `tools/tests/test_workflows.py` asserts both and passes.
A9. [demo, high] The first `Publish packages` run after this epic reaches origin's `master` shows the Linux leg's Data tests, the NativeAOT data run and the Summary's matching-counts line, before the `publish` job.
A10. [demo, high] Architecture spec §3.13 carries a dated note giving the three-line header in place of the one-line form, the CI services spec §3.6 a dated note that `publish.yml` passes `database: true`, `CLAUDE.md`'s CI paragraph says `publish.yml` runs the data tests, and programme register row 8 its note.

## Riskiest assumption

That the reusable workflow's database path behaves the same when `publish.yml` calls it as when `ci.yml` does.
Evidence: both call `./.github/workflows/portable-tests.yml`, and both grant the called jobs `contents: read` and
`actions: read` (`ci.yml` lines 42 to 44; `publish.yml`'s `portable` job; `portable-tests.yml`'s jobs ask for the
same two). The data steps use the pool host's Docker and `github.token` only, no secret. `ci.yml` passes
`database: true` today, and push run 46241534778 (2026-11-29, at `3cee9a41c`) ran the Data tests and the NativeAOT
data run green with matching counts. What only the first publish run can show is the Linux leg running under a
`master` push of `publish.yml`; A9 records it.
