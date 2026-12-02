# Data Gates Declared Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** `docs/dforge/gates.md` names the gate that proves each of data R1 to R7 and the linux-x64 R3 run, the machine checks that hold on the empty data module are in place, and a `master` or tag publish cannot pack a build whose data tests or NativeAOT data app failed.

**Architecture:** The manifest gains a requirement-prefix line, data clauses in the Why of gates 2, 4 and 5, gates 7 and 8 reworded for both modules, and a judgment gate 9, "Data review". Two source tests in the core suite add the checks an empty module can hold: a namespace guard over `src/Darkraise/Data` and the three-line origin header with a conviction of the one-line `// Ported from` form; a folder `.editorconfig` makes CS1591 an error there. `publish.yml` passes `database: true` to the reusable portable workflow.

**Tech Stack:** Markdown manifest read by dforge:running-gates, Python 3 `unittest` tool tests, C# / .NET 10 xUnit v3 on Microsoft Testing Platform, GitHub Actions reusable workflow on the ghr pool.

**Spec:** docs/dforge/specs/2026-11-29-data-gates-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 6 (Task 3), which the floor table puts on Opus at high effort

**Parallelism:** sequential — inline execution

**Task check:** `timeout 600 python3 -m unittest discover -s tools/tests && systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'set -o pipefail; timeout 1800 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 && timeout 900 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter "FullyQualifiedName~Darkraise.Tests.Data.Guards|FullyQualifiedName~PortedFileHeaderTests"'; rc=$?; dotnet build-server shutdown; exit $rc` — rule 3: the tool tests and a filter on the suite's own dll over the two changed test areas, on the dev host under the memory cap (programme constraint 5)

**Integration check:** `ALLOW_PUSH=1 git push origin HEAD:feat/data-gates && tools/ci-wait.sh --event push`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: Windows Git Bash, macOS — local: `python3 -m unittest discover -s tools/tests -v`; `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2` — uncovered: Windows Git Bash, macOS

**Worktree setup:** the plan, the spec and the register are committed on `master` in the primary checkout (`git add -f`, done by the planning session; no push); then `git worktree add ../darkraise-framework-data-gates -b feat/data-gates master` (spec `Worktree: worktree`). Nothing is installed; the first Task check restores and builds.

**Plan review:** 2026-11-29 — dforge:judge-opus — executability 14 / coherence 18 / coverage 18 / assumptions 17 (round 1)

## Global Constraints

- `src/Darkraise/Data` stays free of types: the only files added there are `.editorconfig`; the A5 probe of Task 2 is deleted before its commit and never staged.
- Gates 1 to 6 of `docs/dforge/gates.md` change only by text appended to the Why of gates 2, 4 and 5 (A3); no gate's Command, and no Green or Applies of gates 1 to 6, changes.
- Every data requirement in the manifest is written `data R<n>`, one prefix per number; a bare `R<n>` is the portable media stack spec's.
- Builds and tests on the dev host run only under `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800%` with an explicit `timeout`, followed by `dotnet build-server shutdown`. A failed build piped into another command looks green without `set -o pipefail`.
- The branch is pushed exactly once, by the Integration check, after Task 4 (spec `Early CI: none`). `master` and tags are never pushed. Gate 6 applies because the change edits `.github/workflows/`: one `tools/ci-dispatch.sh --expect-step "Corpus tests" corpus=true` follows the push run, run by dforge:running-gates as gate 6 at the finish, not by a task; that is a second pool run, not a second push.
- xUnit's `--filter` cannot be combined with `--filter-class`, `--filter-trait`, `--filter-not-trait` or `--filter-namespace` in one run: use one kind per command.
- On this host four core tests fail for environment reasons (AnimCorpusIndexTests, ColorRowsTests.MaxAndMin, GatesDeclaredAcceptance a20, AskpassServerTests); none is in this plan's filter.
- File-scoped namespaces, one namespace per file. `csharpier format <files>` (printWidth 130) on every C# file touched, before `git add` and in its own command (the pre-commit hook rejects unformatted C# and blocks the whole Bash command); never `dotnet csharpier`. `rg --files` instead of `fd`, which is not installed on the dev host.
- Comments only where the reason is not obvious from the code; never a comment that names this plan, a task or an acceptance statement.
- Dated notes in specs and registers read `Note, 2026-11-29 (data gates spec): <text>`, the form the earlier data epics used.
- Commits: `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no attribution line. `docs/dforge` is git-ignored: files there need `git add -f`.
- `<plugin-root>` in a command is the dforge plugin directory that the session start prints as `Plugin root:`.
- Never touch another project's worktree (`../darkraise-framework-*`, in particular `../darkraise-framework-aot-matrix`), and never switch the primary checkout off `master`.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open; convert with `cygpath -m` first.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool; normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`; pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value; pass it in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` fails; import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument; write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`; use `date -r <epoch>` or compute the value in awk.
- macOS: BSD `readlink` lacks `readlink -f` before 12.3; resolve with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

**C1. The manifest.** `docs/dforge/gates.md` opens with `# Gates`, then its existing paragraph, then a blank line and this paragraph, verbatim:

```
Requirement numbers without a prefix are the portable media stack spec's
(`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`); `data R<n>` are the data module spec's
(`docs/dforge/specs/2026-11-28-data-module-design.md`).
```

It declares gates 1 to 9, titled in order `Branch contains master`, `No new project`, `Conformance pending marks`, `Fuzz floor`, `Push run green`, `Full corpus`, `Untrusted-input contract`, `Documentation`, `Data review`. Gate 9 has `Command: \`true\``, `Evidence: judgment`, no `Tier` field, and `Applies: changes under \`src/Darkraise/Data/\``. Field lines follow the file's existing form: `Field: value`, continuation lines indented two spaces, lines at most 120 characters, paths and identifiers in code spans.

**C2. The data path.** The prefix `src/Darkraise/Data/` (repository-relative, forward slashes) is what selects the data rules in the header scan and the folder the namespace guard reads.

**C3. Namespace rule.** `NamespaceGuardTests.NamespaceFault(string text)` (private static, `string?`) in `tests/Darkraise.Tests/Data/Guards/NamespaceGuardTests.cs`, namespace `Darkraise.Tests.Data.Guards`. A namespace declaration is a line whose text, after leading whitespace, starts with `namespace ` followed by a dotted identifier; it is file-scoped when the identifier is followed (after optional whitespace) by `;`, block-scoped otherwise. Lines whose trimmed text starts with `//`, `/*` or `*` are not declarations. Faults, checked in this order:

| Case | Fault |
|---|---|
| no declaration | `declares no namespace` |
| `n` > 1 declarations | `declares <n> namespaces` |
| one block-scoped declaration of `N` | `declares a block-scoped namespace <N>` |
| one file-scoped `N` that is neither `Darkraise.Data` nor starts with `Darkraise.Data.` | `declares namespace <N>, outside Darkraise.Data` |
| otherwise | `null` |

`NamespaceGuardTests.NamespaceFaults(string folder)` (private static, `IReadOnlyList<string>`) reads every `*.cs` file below `folder`, skipping any directory named `bin` or `obj`, calls `NamespaceFault` on each file's text, and returns one `<path relative to folder, forward slashes>: <fault>` line per convicted file, ordered by path (ordinal). `DataFolder_DeclaresOnlyDataNamespaces` calls it on `<repository>/src/Darkraise/Data`.

**C4. Header rule.** `PortedFileHeaderTests.HeaderFault(string path, string[] lines, string notices)` keeps its signature and its existing faults. When `path` starts with C2's prefix: a first line starting with `// Ported from` gives the fault `line 1 is the one-line '// Ported from' form`; the length rule is `lines.Length < 3` (fault `<n> lines`); lines 1 to 3 follow today's rules; lines 4 and 5 are not checked. Every other path keeps the five-line rule. A new `PortedFileHeaderTests.IsScanned(string path, string firstLine)` (private static, `bool`) is true when `firstLine` starts with `// Origin: `, or when `path` starts with C2's prefix and `firstLine` starts with `// Ported from`; `Every_origin_header_is_complete_and_noticed` selects files with it.

**C5. Test classes the Task check filters.** `Darkraise.Tests.Data.Guards.NamespaceGuardTests` (new) and `Darkraise.Imaging.Tests.Architecture.PortedFileHeaderTests` (existing).

## Assumptions (evidence)

- The three tool test files pass today: `timeout 300 python3 -m unittest tools/tests/test_gates_manifest.py tools/tests/test_gates_declared_acceptance.py tools/tests/test_workflows.py` ran 39 tests, OK (1 skipped), 2026-11-29.
- Core generates its documentation file and silences CS1591 at the root, so a folder `.editorconfig` turns it back on: `src/Darkraise/Darkraise.csproj:13` (`GenerateDocumentationFile`), `.editorconfig:277-278`, and `src/Darkraise/IO/.editorconfig` holds the two lines §3.4 copies.
- `src/Darkraise/Data` holds only `README.md` today: `ls src/Darkraise/Data`, 2026-11-29.
- The header scan's rules are `HeaderFault` and `NoticesFault` in `tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs`; a GitHub origin is matched in the notices by its `https://github.com/<owner>/<repo>` link (`NoticesFault`).
- The bare-number checks are `test_manifest_shape` in `tools/tests/test_gates_manifest.py` (regex `\b{requirement}\b`) and `test_a1_gates_md_is_tracked_and_declares_valid_gates` in `tools/tests/test_gates_declared_acceptance.py` (regex `(?<![A-Za-z0-9-]){requirement}(?![0-9])`, plus the R6/R7 holders loop); both would count `data R1` as a bare R1 today.
- `publish.yml`'s `portable` job calls `./.github/workflows/portable-tests.yml` with only `macos: true`, and `test_workflows.py`'s `DatabaseServersTests.test_servers_start_after_the_suites_and_always_stop` asserts `publish.yml` has no `database:` line: read 2026-11-29.
- The reusable workflow's database path behaves the same under `publish.yml` as under `ci.yml` (spec, Riskiest assumption): both grant `contents: read` and `actions: read`; push run 46241534778 ran the data steps green. Only the first publish run after the owner pushes `master` shows it: register row 8 (A9), deferred.
- The VSTest-syntax `--filter` with `|` selects tests on the suite's dll: the previous data plan's Task check used `--filter "FullyQualifiedName~Darkraise.Tests.Data"` on the same dll; the `|` form is unverified — Task 2 verifies it (its Step 4 output lists both `NamespaceGuardTests` and `ModuleGuardTests` results).
- A11 (running-gates over this manifest reports nine rows, gate 9 with its four verdicts) is shown at the finish by dforge:running-gates, not by a task; A9 is register row 8, deferred to the owner's first publish.

## Task index

1. The manifest declares the data gates
2. Namespace guard and documentation errors in the module
3. The three-line origin header
4. Publish runs the data tests

---

### Task 1: The manifest declares the data gates

**Files:**
- Modify: `docs/dforge/gates.md` (the H1 paragraph; the Why of gates 2, 4 and 5; gates 7 and 8; a new gate 9)
- Modify: `tools/tests/test_gates_manifest.py` (`TITLES`, `test_manifest_shape`, one new test)
- Modify: `tools/tests/test_gates_declared_acceptance.py` (`test_a1_gates_md_is_tracked_and_declares_valid_gates`)

**Interfaces:**
- Consumes: none
- Produces: C1, read by dforge:running-gates at the finish (A11) and by Task 3's README section, which names gate 9.

**Items:** 1, 2, 5

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_gates_manifest.py::GatesManifestTests::test_manifest_shape` (unit, extended): `TITLES` gains `"Data review"` as its ninth entry, and the bare-number loop's regex becomes `rf"(?<!data )\b{requirement}\b"`; asserts gates numbered 1 to 9 with C1's titles, and each of R1, R2, R3, R5, R6 and R7 named bare in some Why; fails today because the manifest declares 8 gates.
- `tools/tests/test_gates_manifest.py::GatesManifestTests::test_each_data_requirement_is_named_with_its_prefix` (unit): given the parsed manifest, for each `n` in 1 to 7 asserts some gate's Why matches `rf"(?<![A-Za-z0-9-])data R{n}(?![0-9])"`, with `f"data R{n}"` as the message; also asserts the text after `# Gates\n` contains C1's prefix paragraph's first line `Requirement numbers without a prefix are the portable media stack spec's`; fails today with `data R1` because no Why carries a prefixed number.
- `tools/tests/test_gates_declared_acceptance.py::GatesManifestAcceptance::test_a1_gates_md_is_tracked_and_declares_valid_gates` (unit, extended): both regexes (the joined-Why check and the R6/R7 holders loop) gain the lookbehind `(?<!data )` before the existing `(?<![A-Za-z0-9-])`. This tightening is not a failing test: it passes before and after the manifest change, and only keeps this check consistent with `test_manifest_shape`'s (A2's second half).

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 600 python3 -m unittest tools/tests/test_gates_manifest.py tools/tests/test_gates_declared_acceptance.py`
Expected: FAIL — `test_manifest_shape` (lists differ: 8 against 9 gates) and `test_each_data_requirement_is_named_with_its_prefix` (`data R1`); `test_a1_...` passes.

- [ ] **Step 3: Implement**

Edit `docs/dforge/gates.md`; every text below is spec §3.1 to §3.3 verbatim, wrapped to the file's form (C1):

1. After the H1's existing paragraph: a blank line and C1's prefix paragraph.
2. Gate 2's Why: after its last sentence, a space and `data R1 puts the data module in core as well.`
3. Gate 4's Why: after its last sentence, a space and `data R4 gives every database parser a fuzz target; a driver epic registers it as a \`fuzz.\` asset, which this gate then reads.`
4. Gate 5's Why: its final period becomes `;` followed by ` for the data module the run also holds the guard rules and the namespace guard of \`src/Darkraise/Data/README.md\` (data R1, data R2), the origin-header scan over data ports (data R6), and the \`Category=Database\` tests and the NativeAOT data test app against the same servers with matching counts (data R3 on linux-x64).`
5. Gate 7 keeps its title, Command and Evidence; its Applies becomes spec §3.3's (`a parser or decoder of external input added or changed, a parser of bytes from a database server or a database file under \`src/Darkraise/Data/\` included`), its Green becomes §3.3's Green text (the decoder list, the database parser's packet, row and field lengths and nesting depth or chain length, the `CancellationToken` check in each row, block, object or message loop, the command-timeout line, `FileFormatException` or `DatabaseException` subclass, and the registered fuzz target that gate 4 covered), and its Why becomes `R2's three clauses and data R4's are not all machine-checked.`
6. Gate 8 keeps its title, Command, Evidence and Applies; its Green keeps today's text and appends §3.3's `; for \`src/Darkraise/Data/\` the README is \`src/Darkraise/Data/README.md\`: …` clause through `(a driver's source, a provider's \`Use<Provider>\` method, the context) adds or extends a section`; its Why becomes `R7 and data R7.`
7. A new `## 9. Data review` after gate 8, fields in the order Command, Green, Evidence, Applies, Why (gates 7 and 8's order): Command `\`true\``, Green §3.3's gate 9 Green verbatim (TLS default mode and its line, validation default whenever TLS is used, the only caller option that turns validation off or weakens the mode; log calls, exception messages and `ToString` overrides without credential or parameter value, or their opt-in; each value becoming a parameter and only dialect-quoted identifiers spliced; the adapted files with the three-line origin header whose origin is in `THIRD-PARTY-NOTICES.md`, or that nothing was adapted and why; and the closing `a clause with nothing to name in the change is satisfied by saying so`), Evidence `judgment`, Applies `changes under \`src/Darkraise/Data/\``, Why §3.3's gate 9 Why verbatim.
8. No other line of the file changes. Then make the test edits of Step 1.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 600 python3 -m unittest discover -s tools/tests`
Expected: PASS (one skip, as before).

Then the A3 and A4 demos, recorded in the task's report:
- `git diff master...HEAD -- docs/dforge/gates.md` (after the commit) shows, above `## 7.`, only the inserted prefix paragraph and lines appended to the Why of gates 2, 4 and 5.
- `rg -n "packet, row and field lengths|chain length|command timeout|DatabaseException|registered fuzz target|the README is|TLS|ToString|parameter|THIRD-PARTY-NOTICES.md" docs/dforge/gates.md` prints lines inside gates 7, 8 and 9 only.

- [ ] **Step 5: Commit**

```bash
git add -f docs/dforge/gates.md
git add tools/tests/test_gates_manifest.py tools/tests/test_gates_declared_acceptance.py
git commit -m "docs(gates): declare the data gates"
```

### Task 2: Namespace guard and documentation errors in the module

**Files:**
- Create: `src/Darkraise/Data/.editorconfig`
- Create: `tests/Darkraise.Tests/Data/Guards/NamespaceGuardTests.cs`
- Modify: `src/Darkraise/Data/README.md` (section `## Guard rules`: the table gains G8; the "Known limit:" paragraph is removed)

**Interfaces:**
- Consumes: C2
- Produces: C3 (`NamespaceFault`, `NamespaceFaults`), C5 (`NamespaceGuardTests`)

**Items:** 5

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Guards/NamespaceGuardTests.cs::NamespaceRule_Convicts` (unit, theory over `(string text, string fault)`): asserts `Assert.Equal(fault, NamespaceFault(text))` for these rows; fails today because `NamespaceFault` is not defined:
  - `"internal sealed class A { }\n"` → `declares no namespace`
  - `"namespace Darkraise.Imaging;\n"` → `declares namespace Darkraise.Imaging, outside Darkraise.Data`
  - `"namespace Darkraise.DataProvider;\n"` → `declares namespace Darkraise.DataProvider, outside Darkraise.Data`
  - `"namespace Darkraise.Data;\n\nnamespace Darkraise.Data.Sql;\n"` → `declares 2 namespaces`
  - `"namespace Darkraise.Data\n{\n    internal sealed class A { }\n}\n"` → `declares a block-scoped namespace Darkraise.Data`
- `tests/Darkraise.Tests/Data/Guards/NamespaceGuardTests.cs::NamespaceRule_Passes` (unit, theory over `string text`): asserts `Assert.Null(NamespaceFault(text))` for `"namespace Darkraise.Data;\n"`, `"using System;\n\nnamespace Darkraise.Data.Drivers.Postgres;\n"` and `"// namespace Darkraise.Imaging;\nnamespace Darkraise.Data;\n"`; fails today because `NamespaceFault` is not defined.
- `tests/Darkraise.Tests/Data/Guards/NamespaceGuardTests.cs::NamespaceFaults_ReadsEveryCsFileBelowTheFolder` (integration): given a fresh directory under `Path.GetTempPath()` (deleted in `finally`) holding `Good.cs` (`namespace Darkraise.Data;`), `Sub/Bad.cs` (`namespace Darkraise.Imaging;`), `obj/Skipped.cs` and `bin/Skipped.cs` (both `namespace Darkraise.Imaging;`) and `notes.txt` (no namespace), asserts `NamespaceFaults(directory)` equals exactly `["Sub/Bad.cs: declares namespace Darkraise.Imaging, outside Darkraise.Data"]`; fails today because `NamespaceFaults` is not defined. This is what proves the scan half, since the real folder holds no `.cs` file.
- `tests/Darkraise.Tests/Data/Guards/NamespaceGuardTests.cs::DataFolder_DeclaresOnlyDataNamespaces` (integration): finds the repository root by walking up from `AppContext.BaseDirectory` to the directory holding `src/Darkraise/Darkraise.csproj` (as `DataAotProjectTests.RepositoryRoot` does), asserts `src/Darkraise/Data` exists, and asserts `NamespaceFaults` on it is empty, the message joining its lines with `\n`. It passes on the empty module (A12's first half).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'set -o pipefail; timeout 1800 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2'; rc=$?; dotnet build-server shutdown; exit $rc`
Expected: FAIL to compile with `CS0103` for `NamespaceFault` and `NamespaceFaults`, when the test file is written before the rule.

- [ ] **Step 3: Implement**

1. `NamespaceFault(string text)` and `NamespaceFaults(string folder)` in the test class, to C3; the theories call the first, both folder tests the second. The class is `public sealed class NamespaceGuardTests`; no fixture namespace is added, so `ModuleGuardTests.EveryFixtureRoot_IsCoveredByATest` is unchanged.
2. `src/Darkraise/Data/.editorconfig`, exactly (spec §3.4):

   ```
   [*.cs]
   dotnet_diagnostic.CS1591.severity = error
   ```

3. `src/Darkraise/Data/README.md`: the guard table gains the row `| G8. Every \`.cs\` file under \`src/Darkraise/Data\` declares exactly one file-scoped namespace, \`Darkraise.Data\` or one that starts with \`Darkraise.Data.\` | R1, R2 | \`tests/Darkraise.Tests/Data/Guards\` |`; the paragraph after the table gains the sentence `` `NamespaceGuardTests.DataFolder_DeclaresOnlyDataNamespaces` runs G8 over the source files, so no type in the folder escapes the namespace-selected rules G1 to G6. ``; the paragraph beginning `Known limit:` is deleted.
4. `csharpier format tests/Darkraise.Tests/Data/Guards/NamespaceGuardTests.cs` in its own command.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'set -o pipefail; timeout 1800 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 && timeout 900 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter "FullyQualifiedName~Darkraise.Tests.Data.Guards|FullyQualifiedName~PortedFileHeaderTests"'; rc=$?; dotnet build-server shutdown; exit $rc`
Expected: PASS, with `NamespaceGuardTests`, `ModuleGuardTests` and `PortedFileHeaderTests` among the tests run (this checks the `|` filter assumption).

Then the A5 demo, once, recorded in the task's report:
1. Write `src/Darkraise/Data/Probe.cs` holding `namespace Darkraise.Data;` and `public static class Probe { }`.
2. `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 1800 dotnet build src/Darkraise/Darkraise.csproj -c Release -m:2 2>&1 | rg "CS1591"'; dotnet build-server shutdown` prints an `error CS1591` line naming `Probe.cs`.
3. Delete `src/Darkraise/Data/Probe.cs`; the same build without the `rg` exits 0; `git status --short src/Darkraise/Data` lists only `.editorconfig` and `README.md`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/.editorconfig src/Darkraise/Data/README.md tests/Darkraise.Tests/Data/Guards/NamespaceGuardTests.cs
git commit -m "test(data): guard the module's namespaces"
```

### Task 3: The three-line origin header

**Files:**
- Modify: `tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs` (`HeaderFault`, `Every_origin_header_is_complete_and_noticed`, `Convicted`, two new tests)
- Modify: `src/Darkraise/Data/README.md` (a new section `## Ports and review` before `## Suppressions`)
- Modify: `docs/dforge/specs/2026-11-29-data-architecture-design.md` (§3.13, after the paragraph ending `epic 8 turns the header rule into a gate.`)

**Interfaces:**
- Consumes: C1 (gate 9's title and its four checks, named by the README section), C2
- Produces: C4

**Items:** 3

**Depends on:** Task 1

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

The test class gains `DataValid`, the three lines of spec §3.6 (`// Origin: https://github.com/npgsql/npgsql/blob/v10.0.0/src/Npgsql/Internal/NpgsqlReadBuffer.cs`, `// Version: Npgsql 10.0.0, adapted for Darkraise.Data.`, `// Licence: PostgreSQL License (THIRD-PARTY-NOTICES.md).`), and `DataNotices = "[Npgsql](https://github.com/npgsql/npgsql) 10.0.0\n"`.

- `PortedFileHeaderTests.cs::The_data_header_rules_convict` (unit, theory over `(string reason, string[] lines, string notices, string fault)`): first asserts `HeaderFault("src/Darkraise/Data/Valid.cs", DataValid, DataNotices)` is null and that `DataValid` followed by `AttestationLine4` and `AttestationLine5` is null too (A6, and a five-line header passes there); then asserts `Assert.Equal("src/Darkraise/Data/Ported.cs: " + fault, HeaderFault("src/Darkraise/Data/Ported.cs", lines, notices))` for the rows (A7); fails today because the valid three-line header is convicted with `3 lines`:
  - `"line 3 not the Licence line"`, `[DataValid[0], DataValid[1], AttestationLine4]`, `DataNotices` → `line 3 is '<AttestationLine4>'`
  - `"origin missing from the notices"`, `DataValid`, `ValidNotices` → `THIRD-PARTY-NOTICES.md lacks https://github.com/npgsql/npgsql`
  - `"one-line Ported from form"`, `["// Ported from Npgsql 10.0.0 (PostgreSQL License): src/Npgsql/Internal/NpgsqlReadBuffer.cs", "", ""]`, `DataNotices` → `line 1 is the one-line '// Ported from' form`
- `PortedFileHeaderTests.cs::The_scan_reads_origin_and_data_ported_headers` (unit, theory over `(string path, string firstLine, bool scanned)`): asserts `Assert.Equal(scanned, IsScanned(path, firstLine))` for `("src/Darkraise/Data/Drivers/X.cs", "// Ported from Npgsql 10.0.0 (PostgreSQL License): x", true)`, `("src/Darkraise/Imaging/X.cs", "// Ported from libjpeg-turbo", false)`, `("tools/fuzz/x.cc", "// Origin: https://github.com/Metalnem/libfuzzer-dotnet/blob/main/x.cc", true)` and `("src/Darkraise/Data/X.cs", "namespace Darkraise.Data;", false)`; fails today because `IsScanned` is not defined.
- `PortedFileHeaderTests.cs::The_header_rules_convict` (unit, extended): `Convicted` gains the row `{ "three lines outside src/Darkraise/Data", [.. DataValid], DataNotices }`, so at `x/Ported.cs` the three-line header is still convicted (A7's last case). This row passes today; it fails only if the data branch of `HeaderFault` leaks to other paths.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'set -o pipefail; timeout 1800 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2'; rc=$?; dotnet build-server shutdown; exit $rc`
Expected: FAIL to compile with `CS0103` for `IsScanned`.

- [ ] **Step 3: Implement**

1. `HeaderFault` to C4: a `data` flag from `path.StartsWith("src/Darkraise/Data/", StringComparison.Ordinal)`; under it the `// Ported from` check comes first, the length minimum is 3, and the line 4 and line 5 checks are skipped; elsewhere nothing changes.
2. `IsScanned` to C4, and `Every_origin_header_is_complete_and_noticed` selects with `IsScanned(relativePath, lines[0])` instead of its `OriginPrefix` test, keeping its `lines.Length == 0` skip before the call (the relative path is computed before the selection). Its `scanned >= 13` floor and `Every_ported_file_carries_its_origin` with its fixed `Ported` list do not change. The class comment is widened to say data ports under `src/Darkraise/Data/` carry the three-line form.
3. `csharpier format tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs` in its own command.
4. `src/Darkraise/Data/README.md`, a new `## Ports and review` section before `## Suppressions`: a file adapted from an origin opens with the three lines (the §3.6 example in a code block), the origin's link is in `THIRD-PARTY-NOTICES.md` in the same change, the one-line `// Ported from` form is convicted by `PortedFileHeaderTests`; and gate 9, "Data review", of `docs/dforge/gates.md` asks the reviewer, for every change under this folder, the TLS default and its validation, that log calls, exception messages and `ToString` overrides carry no credential or parameter value unless opted in, that every query value becomes a parameter with only dialect-quoted identifiers spliced, and which files were adapted from which origin.
5. Architecture spec §3.13: after the paragraph ending `epic 8 turns the header rule into a gate.`, a blank line and `Note, 2026-11-29 (data gates spec): the header is the three lines \`// Origin: <URL>\`, \`// Version: <project> <version>, adapted for Darkraise.Data.\` and \`// Licence: <licence> (THIRD-PARTY-NOTICES.md).\`, in place of the one-line \`// Ported from\` form, which the origin-header scan convicts under \`src/Darkraise/Data/\`; an origin not on GitHub (SQLite, the MS-TDS specification) needs one stable URL per origin in \`THIRD-PARTY-NOTICES.md\`, as RFC 6386 has, because the scan then requires the Origin line's whole first token there.`

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'set -o pipefail; timeout 1800 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 && timeout 900 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter "FullyQualifiedName~Darkraise.Tests.Data.Guards|FullyQualifiedName~PortedFileHeaderTests"'; rc=$?; dotnet build-server shutdown; exit $rc`
Expected: PASS, `Every_origin_header_is_complete_and_noticed` included.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs src/Darkraise/Data/README.md
git add -f docs/dforge/specs/2026-11-29-data-architecture-design.md
git commit -m "test(data): accept the three-line origin header"
```

### Task 4: Publish runs the data tests

**Files:**
- Modify: `.github/workflows/publish.yml` (job `portable`, its `with:` block)
- Modify: `tools/tests/test_workflows.py` (`DatabaseServersTests.test_servers_start_after_the_suites_and_always_stop`)
- Modify: `docs/dforge/specs/2026-11-29-data-ci-services-design.md` (§3.6), `docs/dforge/specs/2026-11-29-data-architecture-design.md` (§3.11, §3.15 row 10), `docs/dforge/registers/2026-11-28-data-programme.md` (row 8), `CLAUDE.md` (section `## CI`)

**Interfaces:**
- Consumes: C1 (the gate numbers the register note names)
- Produces: none

**Items:** 4

**Depends on:** Task 1

**Evaluation:** files 2 - spec 1 - coupling 0 - risk 2 = 5

- [ ] **Step 1: Extend the test `tools/tests/test_workflows.py::DatabaseServersTests::test_servers_start_after_the_suites_and_always_stop`**

- The assertion `self.assertEqual([line for line in read("publish.yml") if re.match(r"^\s*database:", line)], [])` becomes `self.assertIn("      database: true", jobs(read("publish.yml"))["portable"])`, beside the unchanged `ci.yml` assertion (A8); fails today because `publish.yml`'s `portable` job passes only `macos: true`.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 600 python3 -m unittest tools/tests/test_workflows.py`
Expected: FAIL in `test_servers_start_after_the_suites_and_always_stop` (`'      database: true' not found`).

- [ ] **Step 3: Implement**

1. `.github/workflows/publish.yml`, job `portable`: under `with:`, after `macos: true`, the line `      database: true` (six spaces). Nothing else in the file changes; the macOS leg ignores the input.
2. CI services spec §3.6: after the paragraph ending `needs a test which does not exist yet.` (below the numbered list, so the list stays with its lead-in), a blank line and `Note, 2026-11-29 (data gates spec): \`publish.yml\`'s \`portable\` job now passes \`database: true\`, so a \`master\` or tag publish runs the Data tests, the NativeAOT data run and \`Data runs agree\` before \`publish\`, which needs \`portable\`, packs.`
3. Architecture spec §3.11: below the bullet `- **Epic 8** declares the data gates in \`docs/dforge/gates.md\`.`, an indented line `  Note, 2026-11-29 (data gates spec): done; gates 7 and 8 cover both modules and gate 9, "Data review", is new.` §3.15 row 10's cell ends with `; the default TLS mode of each driver, since data R5 asks validation on by default whenever TLS is used and R13 lists the modes without a default (Note, 2026-11-29, data gates spec)`.
4. `docs/dforge/registers/2026-11-28-data-programme.md` row 8: its State stays `doing`; its Note `-` becomes `gates 2, 4, 5, 7, 8 and the new 9 of docs/dforge/gates.md (Note, 2026-11-29, data gates spec)`.
5. `CLAUDE.md`, section `## CI`: `and stops them; \`publish.yml\` does not.` becomes `and stops them; \`publish.yml\` does too.`

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 600 python3 -m unittest discover -s tools/tests`
Expected: PASS (one skip, as before).

Then the A10 demo, recorded in the task's report: `rg -n "Note, 2026-11-29 \(data gates spec\)|data gates spec\)" docs/dforge/specs/2026-11-29-data-architecture-design.md docs/dforge/specs/2026-11-29-data-ci-services-design.md docs/dforge/registers/2026-11-28-data-programme.md` lists §3.11, §3.13, §3.15 row 10, §3.6 and row 8; `rg -n "publish.yml. does too" CLAUDE.md` prints one line; `rg -n "^\| G8\.|^## Ports and review" src/Darkraise/Data/README.md` prints two lines.

- [ ] **Step 5: Commit**

```bash
git add .github/workflows/publish.yml tools/tests/test_workflows.py CLAUDE.md
git add -f docs/dforge/specs/2026-11-29-data-ci-services-design.md docs/dforge/specs/2026-11-29-data-architecture-design.md docs/dforge/registers/2026-11-28-data-programme.md
git commit -m "ci(publish): run the data tests before packing"
```
