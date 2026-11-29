# Data module: data gates declared — design

**Written 2026-11-29.** Data programme epic 8 (`docs/dforge/specs/2026-11-28-data-module-design.md`, R12, with
R4, R5, R6 and R7), after the NativeAOT data test app epic (`docs/dforge/specs/2026-11-29-data-aot-test-app-design.md`).
darkraise-framework at `ec0a30f06`.

**Execution strategy:** sequential — inline execution; one plan on `feat/data-gates` (§3.8).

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
   cancellation, typed failures and the registered target that reaches the parser), so this design adds one gate,
   9, holding R5 and the part of R6 no scan can see (§3.3). Fable ruled the departure sound at the spec review
   (`## Review rulings`); the owner confirms or reverses it there.
5. **The ported-file header.** Asked which header data ports carry, since architecture spec §3.13's one-line
   `// Ported from` form is invisible to the existing scanner. Answer: **"Origin header, 3 lines
   (Recommended)"** — data ports use the existing `// Origin:` / `// Version:` / `// Licence:` lines without the two
   attestation lines; the one scanner accepts that form for files under `src/Darkraise/Data`; §3.13 is amended.
6. **Publishing.** Asked whether `publish.yml` starts the database servers and requires the data tests and the
   NativeAOT app. Answer: **"Yes, gate publish (Recommended)"** — `publish.yml` passes `database: true`, so a
   `master` or tag publish runs the `Category=Database` tests and the data-aot steps with the matching-counts check
   before packing, exactly as a feature-branch push does.
7. **R4 and R5 before any driver exists.** Answer: **"Judgment now, tests later (Recommended)"** — R4 and R5 are
   reviewer verdicts with named evidence now; this epic adds only the machine checks that hold on an empty module
   (§3.4 to §3.6); each driver epic adds its own tests (register rows 6 and 9).

Recorded from standing owner rules, not asked:

Finish: merge

(owner, 2026-11-29: a green data branch is merged into local `master` by the session.)

Worktree: worktree

(`CLAUDE.md`: one worktree per body of work; the primary checkout stays on `master`; confirmed at the spec review.)

Early CI: none

(owner at the spec review, 2026-11-29: **"No early run (Recommended)"**; uncovered platforms: Windows and macOS.
The spec was approved there with **"Approve and run unattended"**, and `Finish: merge` was confirmed.)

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
- A guard that every file under `src/Darkraise/Data` declares a `Darkraise.Data` namespace (§3.5).
- The origin-header scan accepts the three-line header under `src/Darkraise/Data` and convicts the one-line
  `// Ported from` form there (§3.6).
- `publish.yml` passes `database: true` to the portable workflow (§3.7).
- The tool tests that pin the manifest and the workflows; a "Ports and review" section in
  `src/Darkraise/Data/README.md`; dated notes in the architecture and CI services specs, the programme register, and
  `CLAUDE.md` (§3.8).

Out:

- Machine checks of R4 and R5: they need a driver to check (decision 7; register rows 6 and 9).
- R1's one-provider proof (epic 10, data AOT test app decision 6) and R8's benchmark rows (epic 9): R12 does not name
  R8, and R1's gate is the guard tests the push run already holds.
- R3 on win-x64: no gate holds it until hosted runners return (data AOT test app register, its A15); the epic that
  closes that row adds its dispatch to the manifest.
- The default TLS mode of a driver: R5 asks validation on by default whenever TLS is used, and R13 lists the modes
  without naming a default, so epic 10 asks it (architecture spec §3.15, row 10 gains it, §3.8).
- The header form for a file adapted from a §3.13 origin outside `src/Darkraise/Data/` (register row 7).
- Any change to the media gates' commands, Green text for media code, or `Applies` paths for gates 1 to 6.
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

Every data clause below names each of its requirements as `data R<n>`, one prefix per number.

### 3.2 Where each R12 requirement is proved

| Requirement | Proved by | Change |
|---|---|---|
| data R1 (core only, no package or native import, AOT warning-free build) | gate 2 (no new project), gate 5 (core build at zero warnings, `CorePortabilityTests`, guard rules G5 and G7, and the namespace guard of §3.5) | Why of gates 2 and 5 |
| data R2 (no runtime code generation, reflection only where listed) | gate 5 (guard rules G1 to G6 of `src/Darkraise/Data/README.md`, the namespace guard of §3.5, and the core build's trim and AOT analyzers as errors) | Why of gate 5 |
| data R4 with its fuzz target | gate 7 (each parser's caps, cancellation, command timeout and typed failure, and a last clause naming the registered target that reaches the parser) and gate 4 (that target's clean hour) | gate 7 reworded; Why of gate 4 |
| data R5 | gate 9 | new |
| data R6 | gate 5 (the origin-header scan, §3.6) and gate 9 (a port that omits its header) | Why of gate 5; gate 9 |
| data R7 | gate 8 and the build (CS1591, §3.4) | gate 8 reworded |
| data R3 on linux-x64 (the R3 run of R12) | gate 5 (the push run's Data tests, the NativeAOT run, and the `Data runs agree` step) | Why of gate 5 |

Gate 4 needs no command change: `tools/gates/fuzz_floor.py` reads every `fuzz.` asset of
`tests/assets/verification/register.json`, so a driver epic's targets join the floor when that epic registers them;
gate 4 alone cannot show that a parser has a target, which is why gate 7's last clause names it. Gate 5 needs no
command change: `ci.yml` already passes `database: true` for a push, and the `Data runs agree` step
(`ci-summary.py --same-counts`) fails the job when the two runs disagree.

The Why lines gain these clauses (the existing text stays and the clause follows it):

- Gate 2: `data R1 puts the data module in core as well.`
- Gate 4: `data R4 gives every database parser a fuzz target; a driver epic registers it as a fuzz. asset, which this gate then reads.`
- Gate 5: `for the data module the run also holds the guard rules and the namespace guard of src/Darkraise/Data/README.md (data R1, data R2), the origin-header scan over data ports (data R6), and the Category=Database tests and the NativeAOT data test app against the same servers with matching counts (data R3 on linux-x64).`

### 3.3 Gates 7, 8 and 9

Gate 7, "Untrusted-input contract", keeps its title, Command (`true`) and Evidence (`judgment`):

- **Applies:** `a parser or decoder of external input added or changed, a parser of bytes from a database server or
  a database file under src/Darkraise/Data/ included`
- **Green:** `for each such parser or decoder, the reviewer names the line where each declared size is checked
  against a caller-settable cap before the allocation it sizes (for a decoder: dimensions, pixel count, frame count,
  decompressed size, nesting depth; for a database parser: packet, row and field lengths, and nesting depth or chain
  length where the format nests or chains, such as array and composite values or page chains), the CancellationToken
  check in each row, block, object or message loop (a check once per bounded band of rows counts as the row loop's),
  for a database parser the line where the command timeout ends the read, and that malformed input fails only with a
  FileFormatException subclass (a decoder) or a DatabaseException subclass of the data module (a database parser);
  and the registered fuzz target that reaches it, which gate 4 covered`
- **Why:** `R2's three clauses and data R4's are not all machine-checked.`

Gate 8, "Documentation", keeps its title, Command, Evidence and Applies (`a public type added under src/`):

- **Green:** the existing text, followed by `; for src/Darkraise/Data/ the README is src/Darkraise/Data/README.md:
  the change that adds the module's first public type adds its first sample section and the test that holds it, and
  each later change that adds a public entry point an application calls first (a driver's source, a provider's
  Use<Provider> method, the context) adds or extends a section`
- **Why:** `R7 and data R7.`

Gate 9, "Data review", is new:

- **Command:** `true`
- **Evidence:** `judgment`
- **Applies:** `changes under src/Darkraise/Data/`
- **Green:** `the reviewer names, for each network connection a driver in the change opens, the default TLS mode and
  the line that sets it, the line that makes certificate validation the default whenever the session uses TLS, and
  the caller option that is the only way to turn validation off or to weaken the mode; for each log call, exception
  message and ToString override the change adds in the module, that it carries no credential and no parameter value,
  or the opt-in option that guards it; for each path the change adds from a LINQ query or the raw SQL API to command
  text, the place where each value becomes a parameter, and that the only text spliced into SQL is an identifier
  quoted by the dialect; and the files under src/Darkraise/Data/ the change adapts, taken from the origins and
  versions the epic's spec names (architecture spec §3.13), each opening with the three-line origin header whose
  origin is in THIRD-PARTY-NOTICES.md, or, when that spec names an origin and no file carries a header, that nothing
  was adapted and why; a clause with nothing to name in the change is satisfied by saying so`
- **Why:** `data R5 is not machine-checked until its driver epics add tests (data gates spec, decision 7), and the
  origin-header scan reads only files that open with an origin header, so a port that omits it (data R6) is seen
  only by a reviewer.`

Gate 9 runs after gate 8, so it adds a judgment only when gates 1 to 8 are green, and it uses no `Tier` field
(branch level, as gates 7 and 8). It applies to this epic itself, whose change adds
`src/Darkraise/Data/.editorconfig`: its verdict is four "nothing to name" clauses.

### 3.4 Documentation errors in the module

`src/Darkraise/Data/.editorconfig` holds exactly what `src/Darkraise/IO/.editorconfig` holds:

```
[*.cs]
dotnet_diagnostic.CS1591.severity = error
```

The module has no type today, so the file changes no build output; from the first public type on, an undocumented
public member fails the core build, which is gate 8's first clause and R7's first half. R7's second half (the
README's runnable sample) arrives with the first public type, as gate 8's Green says.

### 3.5 The namespace guard

The guard scanner selects types by namespace, so a type in `src/Darkraise/Data` declared outside `Darkraise.Data.*`
escapes rules G1 to G6 (`src/Darkraise/Data/README.md`, "Known limit"). A source test in
`tests/Darkraise.Tests/Data/Guards` closes that: every `.cs` file under `src/Darkraise/Data` declares exactly one
file-scoped namespace, and it is `Darkraise.Data` or starts with `Darkraise.Data.` (the provider's `Use<Provider>`
extension type, declared in `Darkraise.Data`, passes). Its rule is fixed on fixture strings, as the header rule is:
a file with no namespace, one with `namespace Darkraise.Imaging;`, one with two namespaces and one with a block-scoped
namespace are convicted; `namespace Darkraise.Data;` and `namespace Darkraise.Data.Drivers.Postgres;` pass. It holds
on the empty module today (the folder holds only `README.md`). The README's "Known limit" paragraph becomes a rule
row, G8, enforced by that test.

### 3.6 The three-line origin header

`tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs` scans `src`, `tools`, `tests` and `samples`
for files whose first line starts with `// Origin: ` and checks five lines. It changes so that a file whose
repository-relative path starts with `src/Darkraise/Data/` needs only the first three:

```
// Origin: https://github.com/npgsql/npgsql/blob/v10.0.0/src/Npgsql/Internal/NpgsqlReadBuffer.cs
// Version: Npgsql 10.0.0, adapted for Darkraise.Data.
// Licence: PostgreSQL License (THIRD-PARTY-NOTICES.md).
```

Under `src/Darkraise/Data/` the length rule becomes three lines (today's first rule is `lines.Length < 5`), lines 1
to 3 follow today's rules (the `// Origin: ` prefix, the `// Version: ` prefix, the `// Licence: ` prefix ending in
` (THIRD-PARTY-NOTICES.md).`, and the origin's link present in `THIRD-PARTY-NOTICES.md`), and lines 4 and 5 are not
checked, so a five-line header there passes too; everywhere else they stay the two attestation lines. The scan
checks the Version line's prefix only; `<project> <version>, adapted for Darkraise.Data.` is the convention §3.13's
note states and gate 9's reviewer reads. A file under `src/Darkraise/Data/` whose first line starts with
`// Ported from` is convicted, so the form §3.13 shows today cannot be copied.

Only the generic scan (`Every_origin_header_is_complete_and_noticed`) and a new check for the `// Ported from` line
change; `Every_ported_file_carries_its_origin` keeps its fixed list of media ports. The rules are fixed in the fixture
test `The_header_rules_convict` and a new theory beside it: a valid data header passes, and a data header whose third
line is not the Licence line, one whose origin is missing from the notices, a three-line header outside
`src/Darkraise/Data/`, and a data file opening with `// Ported from` are convicted.

Architecture spec §3.13's sentence on the header gains a dated note replacing the one-line form with these three
lines, and saying that an origin not on GitHub (SQLite, the MS-TDS specification) needs one stable URL per origin in
`THIRD-PARTY-NOTICES.md`, as RFC 6386 has, because the scan then requires the Origin line's whole first token there.

### 3.7 Publishing

`publish.yml`'s `portable` job gains `database: true` under `with:`, beside `macos: true`. The reusable workflow
then runs on the Linux leg exactly the steps a push runs: the Test step excludes `Category=Database`, the data test
app is published before the servers start, the servers start, the Data tests and the NativeAOT run follow, the
`Data runs agree` step compares the two runs' counts before the servers stop, and the Summary step reports.
`publish` already `needs: portable`, so a red data step stops the publish. The macOS leg ignores the input, as it
does under `ci.yml`. A red data step caused by the host, not the code, is re-run; the input is one line to revert if
a release cannot wait.

### 3.8 Delivery and testing

One plan on `feat/data-gates` in the worktree `../darkraise-framework-data-gates`, cut from `master`. It changes:

- `docs/dforge/gates.md` (§3.1 to §3.3);
- `tools/tests/test_gates_manifest.py`: `TITLES` gains `Data review`; a new test asserts that each of data R1 to R7
  appears as `data R<n>` in some gate's Why; the bare-number checks there and in
  `tools/tests/test_gates_declared_acceptance.py` exclude a number preceded by `data `;
- `src/Darkraise/Data/.editorconfig` (§3.4);
- the namespace guard and its fixture test in `tests/Darkraise.Tests/Data/Guards` (§3.5);
- `PortedFileHeaderTests` (§3.6);
- `.github/workflows/publish.yml` and `tools/tests/test_workflows.py`, whose assertion that `publish.yml` passes no
  `database` input becomes one that its `portable` job passes `database: true` (§3.7);
- `src/Darkraise/Data/README.md`: rule G8 in place of "Known limit", and a short "Ports and review" section naming
  the three-line header and gate 9's four checks;
- dated notes: architecture spec §3.13 (the header), §3.11 (epic 8 done) and §3.15 row 10 (the default TLS mode, R5
  and R13), CI services spec §3.6 (`publish.yml` now passes the input), programme register row 8, and `CLAUDE.md`'s
  CI paragraph ("`publish.yml` does not" becomes "`publish.yml` does too").

Each task is verified on the dev host under the memory cap: `timeout 600 python3 -m unittest discover -s tools/tests`
for the tool tests, and a filtered run of the core suite's dll (`--filter-class` on the guard and header test
classes) after a `timeout 1800` Release build of `tests/Darkraise.Tests`, then `dotnet build-server shutdown`. The
branch is pushed once at the end (decision 3); gate 6 applies because the change edits `.github/workflows/`, so one
`corpus=true` dispatch of the pushed branch follows the push run: a second pool run, not a second push. The change
touches no fuzz target's source path (gate 4). dforge:running-gates runs the manifest this epic writes, gate 9
included, at the finish. Nothing here behaves differently on Windows or macOS: the scans read text, the editorconfig
is read by the compiler on every platform, and the workflow change runs on the pool.

## Acceptance

A1. [test, high] `docs/dforge/gates.md` opens with its H1 followed by the prefix line of §3.1 and declares gates 1 to 9, numbered contiguously, the first eight with today's titles and gate 9 titled `Data review` with Command `true`, Evidence `judgment` and an Applies naming `src/Darkraise/Data/`; `tools/tests/test_gates_manifest.py` and `tools/tests/test_gates_declared_acceptance.py` pass.
A2. [test, high] Each of data R1, R2, R3, R4, R5, R6 and R7 is named as `data R<n>` in at least one gate's Why, and each of the bare R1, R2, R3, R5, R6 and R7, not preceded by `data `, is still named in at least one.
A3. [demo, neg, high] In `git diff <merge base>...HEAD -- docs/dforge/gates.md`, gates 1 to 6 change only by text appended to the Why of gates 2, 4 and 5.
A4. [demo, high] Gate 7's Applies keeps today's open category and adds the database parser; its Green names packet, row and field caps, nesting depth or chain length, the command timeout, `DatabaseException` beside today's decoder clauses, and the registered target; gate 8's Green names `src/Darkraise/Data/README.md` and when a section is added; gate 9's names the four checks of §3.3 (TLS default, logging and exception text, parameters, ported files).
A5. [demo, neg, high] Once on the dev host under the memory cap, with `src/Darkraise/Data/.editorconfig` in place, a probe public type without an XML comment added under `src/Darkraise/Data/` fails the core build with CS1591, and the build passes again once the probe is removed.
A6. [test, high] The origin-header scan accepts a file under `src/Darkraise/Data/` that opens with the three lines of §3.6 and whose origin's link is in `THIRD-PARTY-NOTICES.md`.
A7. [test, neg, high] The scan convicts a file under `src/Darkraise/Data/` whose third line is not the Licence line, one whose origin link is missing from the notices, one whose first line starts with `// Ported from`, and a three-line header outside `src/Darkraise/Data/`.
A8. [test, high] `publish.yml`'s `portable` job passes `database: true`, `ci.yml`'s still does, and `tools/tests/test_workflows.py` asserts both and passes.
A9. deferred — register row 8
A10. [demo, high] Architecture spec §3.13 carries a dated note giving the three-line header in place of the one-line form, §3.11 and §3.15 row 10 theirs, the CI services spec §3.6 a dated note that `publish.yml` passes `database: true`, `CLAUDE.md`'s CI paragraph says `publish.yml` runs the data tests, `src/Darkraise/Data/README.md` has rule G8 and its "Ports and review" section, and the register rows ruled at the spec review are in place.
A11. [demo, high] dforge:running-gates over the manifest at the epic's finish reports nine rows, gate 9 with its four verdicts.
A12. [test, neg, high] The namespace guard passes on `src/Darkraise/Data` today and convicts, on fixture strings, a file with no namespace, one declaring `Darkraise.Imaging`, one with two namespaces and one with a block-scoped namespace, while `Darkraise.Data` and `Darkraise.Data.Drivers.Postgres` pass.

## Riskiest assumption

That the reusable workflow's database path behaves the same when `publish.yml` calls it as when `ci.yml` does.
Evidence: both call `./.github/workflows/portable-tests.yml`, and both grant the called jobs `contents: read` and
`actions: read` (`ci.yml` lines 42 to 44; `publish.yml` lines 39 to 41; `portable-tests.yml`'s jobs ask for the same
two at lines 30 to 32 and 153 to 155). The data steps read no secret (`tools/data/servers.py` reads only the
runner's own variables; `Summary` uses `github.token`), and the macOS job has no database step. `ci.yml` passes
`database: true` today, and push run 46241534778 (2026-11-29, at `3cee9a41c`) ran the Data tests and the NativeAOT
data run green with matching counts. What only the first publish run can show is the Linux leg running under a
`master` push of `publish.yml`; register row 8 records it.

## Critic findings

Folded into Fable's round (`.dforge/spec-review-2026-11-29-data-gates-design-1-report.md`): 0 Blocker, 0 High,
6 Medium, 3 Nit; every one applied.

- [Medium] The guard scanner's namespace hole was left to review by no gate: fixed by the namespace guard (§3.5, A12)
  and its clause in gate 5's Why.
- [Medium] Gate 7's Applies became a closed list: fixed, the open category stays and the database parser is added.
- [Medium] Gate 8's data clause read two ways and was satisfied once: fixed, a section per public entry point.
- [Medium] The port clause asked the reviewer to see an absence: fixed, the scan convicts `// Ported from` under the
  module and gate 9's reviewer works from the origins the epic's spec names.
- [Medium] The logging clause missed exception text and `ToString`: fixed in gate 9's Green.
- [Medium] A kept copy of gates 1 to 6 would fail every later media edit: fixed, the copy is dropped and A3 is a demo
  over this epic's diff.
- [Nit] No way out when the host blocks a release: fixed, one sentence in §3.7.
- [Nit] The header example covered only a GitHub origin: fixed in §3.13's note (§3.6).
- [Nit] `src/Darkraise/Data/README.md` was not among the files changed: fixed (§3.8, A10).

## Review rulings

Fable, one round (depth standard): 27 rulings, 0 undecided, 0 Blocker and 0 High open.

- Decision 4's one new gate instead of "new gates 9–10" — sound; gate 7 gains nesting depth or chain length; register row 2 notes it.
- Decisions 1, 2, `Finish: merge` and `Worktree: worktree` — sound as written.
- Decision 3 — gate 6 applies to this change, so a `corpus=true` dispatch follows the push run (§3.8).
- Decision 5 — a five-line header under the module passes too; gate 9's port clause is limited to `src/Darkraise/Data/`; register row 7 defers ports elsewhere.
- Decision 6 — the counts are compared by `Data runs agree`, not `Summary` (§3.2, §3.7).
- Decision 7 — two machine checks that hold on an empty module were missing: the namespace guard and the `// Ported from` conviction.
- data R1 — proved by gates 2 and 5 as claimed; the one-provider half stays out of scope.
- data R2 — the core build's trim and AOT analyzers are named in §3.2.
- data R4 — gate 4 cannot show a parser has a target; gate 7's last clause names it (§3.2, §3.3).
- data R5 — gate 9's TLS clause names the default mode and validation whenever TLS is used; the default mode goes to epic 10 (§2, architecture §3.15 row 10).
- data R6 — gates 5 and 9 as claimed.
- data R7 — gate 8 and the build as claimed; the mechanism (root `.editorconfig`, folder override, documentation file) holds.
- The R3 run — proved for linux-x64 only; win-x64 is out of scope (§2) and gate 5's Why says linux-x64.
- §3.1 against the Why text — every data number carries its own prefix; the bare-number checks exclude `data `.
- Gate 9's "nothing to name" sentence — moved into its Green.
- Gate 9's manifest form — valid; it applies to this epic itself.
- §3.4 — sound.
- §3.6 — the length rule is three lines under the module.
- A1 and A4 — gain the prefix line and gate 7's Applies.
- A3 — a demo over this epic's diff.
- A5 — a demo, run once on the dev host.
- A9 — deferred to register row 8.
- A10 — gains §3.11 and the register rows; A11 added (running-gates reports nine rows).
- Riskiest assumption — the evidence holds; run 46241534778 taken as reported.
- Register — row 6 cites decision 7; row 9 defers R5's parameter clause to epics 13 and 14.
