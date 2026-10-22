# Cross-platform spec 2 — core builds strict Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make `src/Darkraise` build with `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`, with every one of its 638 warnings fixed or exempted as the spec rules, no public rename, and the behaviour fixes (culture, cancellation, two small breaks, the HTML locks) pinned by tests.

**Architecture:** Task 1 adds the rule-wide opt-outs (`src/Darkraise/.editorconfig`) and a counter (`tools/core-warnings.sh`) that rebuilds core under the strict analysis level and lists its warnings, filtered by folder. Four lanes then run at once in their own git worktrees, each owning disjoint folders of `src/Darkraise`: A `Text/Epub`, B `Text/Html`, C `Games`, `Text/Ini` and `Text/Structured`, D everything else. Task 15 merges the lane branches and fixes cross-lane fallout; Task 16 flips the switch in `Darkraise.csproj`, writes the CHANGELOG and runs the acceptance.

**Tech Stack:** .NET 10 SDK 10.0.401 (`net10.0`), C# latest, Roslyn analyzers (`AnalysisLevel=latest-recommended`), xUnit 2.9 (`tests/Darkraise.Tests`), Git Bash, git worktrees.

**Spec:** docs/superpowers/specs/2026-10-10-cross-platform-2-core-warnings-design.md

**Execution:** subagent — `claude --model sonnet --effort high` — the project's standing rule (CLAUDE.md: plans are executed subagent-driven) and owner ruling 4 (four lanes run in parallel, which only the subagent controller can do); one of 16 tasks is heavy (Task 6, risk 3).

**Plan review:** 2026-10-10 — dr-superpowers:judge-opus — executability 12 / coherence 15 / coverage 15 / assumptions 13 (round 1)

## Global Constraints

- Repository `FW` = `C:/Repositories/Personal/darkraise-framework`. Branch `feat/cross-platform-2` (already checked out in `FW`). Tasks 1, 15 and 16 work in `FW`. Tasks 2 to 14 work in their lane's worktree `W` (Contract C3), named in each task's **Files** block; inside a lane task every path is relative to `W`, and every Bash call starts with `cd <W>`. A lane task never reads or writes a file outside its `W`.
- Ledger directory `L` = `FW/.superpowers/sdd/2026-10-10-cross-platform-2-core-warnings` (git-ignored).
- **Never in a lane task (2 to 14):** `tools/test.sh`, `tools/build.sh`, `tools/test-imaging.sh` or `dotnet build-server shutdown`. They kill test hosts and build servers by name, so in one lane they would kill another lane's run. Use only the two commands below, which use no build server.
- `COUNT <prefix>...` means `bash tools/core-warnings.sh <prefix>...` from the task's working root (`W`, or `FW` in Tasks 1, 15 and 16). Prefixes are paths relative to `src/Darkraise` (a folder ending in `/`, or a whole file path). It prints each warning once, a per-rule count and `total: N`; it exits 0 when N is 0, 1 when warnings remain, 2 on a build error (Contract C1).
- `TEST <filter>` means, from the working root:
  `timeout 900 dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --disable-build-servers --nologo -v m --filter "<filter>" 2>&1 | sed -E 's/ \[[^]]*\]$//' | awk '!s[$0]++' | grep -E ": error |^\s+Failed |Failed!|Passed!|Assert\.|Expected|Actual|Exception :" | grep -v ": warning "`
  `TEST` with no filter is the same command without `--filter "<filter>"` (the whole core suite, about 2,150 tests, a few minutes). A filter names classes as `FullyQualifiedName~<ClassName>`, joined with `|`. Read the `Passed!`/`Failed!` summary line; a `: error ` line means the build failed and the summary describes nothing. Keep `-v m`: under `-v n` the runner prints `Test Run Successful.`/`Total tests:` instead of the `Passed!`/`Failed!` line, and under `-v q` it omits the failure messages.
- If a lane's whole-suite `TEST` fails in a test that does not touch the task's files, run that test class alone with `TEST`. If it passes alone, note it in the report as a concurrent-run collision and continue; if it fails alone, it is this task's failure.
- **Public API (owner ruling 1):** no public or protected type or member is renamed, removed, made static, given a different parameter list or a different return type, except one change: a nullable annotation (`T` to `T?`) on a member whose value can be absent (§4.5). Private and internal members may change freely.
- **Nullable rule (spec §4.5), for every `CS86xx` warning:**
  1. A property, field, return or parameter whose value can be absent becomes `T?`: an optional XML attribute or element (`(string)elem.Attribute(x)` and `elem.Element(x)?.Value` are `string?`), `FirstOrDefault()`, `as`, a dictionary or INI lookup that can miss, any value the code already tests for null. Code that reads the new `T?` handles null with `?.`, `??` or an `is null` branch that keeps today's outcome.
  2. A collection that is always filled gets an empty initializer (`= []`) and keeps its non-nullable type. A collection that a reader fills through `?.` (for example `metadata?.Elements(...).AsObjectList(...)`, null when the parent element is missing) also keeps its non-nullable type, and the reader appends `?? []` to that expression, as `NavReader` already does with `?? new List<NavHeadLink>()`: a missing parent element then yields an empty collection instead of null. This is a behaviour change, which the task that makes it reports.
  3. A value always set in the constructor is set there.
  4. `!` or `= null!` only where an invariant really holds (for example a property that the reader always assigns from a non-null expression), with a one-line comment above it naming the invariant, such as `// Always set by OpfReader.Read.`.
  5. No new argument validation and no new `throw`. No `required` keyword. No `#nullable disable`.
  6. An XML writer passes a value that became `T?` to `new XAttribute(name, value)` only when it is not null (`if (value is not null) elem.Add(new XAttribute(name, value));`, or the conditional the writer already uses for that attribute). `XAttribute` throws on a null value today, so the output for every value that writes today is unchanged.
  7. When none of 1 to 4 clearly applies to a site (for example a possibly-null argument passed to a method that throws on null today), stop and report the file and line as NEEDS_CONTEXT instead of inventing a default.
- **Culture rule (spec §4.2):** text a machine reads (files, protocol commands and headers, URL and API parameters, comparisons, sort orders, keys and every timestamp) uses `CultureInfo.InvariantCulture` or `StringComparison.Ordinal`; text a person reads (exception and log message text, not its timestamp) uses `CultureInfo.CurrentCulture`. Each task names its sites and their class.
- **Mechanical recipes (spec §4.1)**, applied exactly; none changes behaviour:
  - `CA1510`: `if (x is null) throw new ArgumentNullException(nameof(x));` and its `== null` form become `ArgumentNullException.ThrowIfNull(x);`. A throw with a message or a different paramName is left as it is (the rule does not flag it).
  - `CA1859`: change the declared type of the flagged private or internal field, local, parameter or return to the concrete type the warning names, and adjust that member's own uses.
  - `CA1805`: delete the initializer that sets the default value (`= false`, `= 0`, `= null`), keeping the declaration.
  - `CA1826`: `list.FirstOrDefault()` on an `IReadOnlyList<T>` becomes `list.Count > 0 ? list[0] : null` (keep the local you need to evaluate the list once); `First()` becomes `[0]`; `Last()` becomes `[^1]`.
  - `CA1822`: add `static` to the private or internal member; remove any `this.` on calls to it.
  - `CA1816`: add `GC.SuppressFinalize(this);` as the last statement of the flagged `Dispose()` (after an early `return` guard, never before it).
  - `CA1865`: `EndsWith("x")`/`StartsWith("x")` with a one-character string becomes the `char` overload (`EndsWith('x')`), dropping any `StringComparison.Ordinal` argument (the `char` overload is ordinal and takes none).
  - `CS1573`: add the missing `/// <param name="...">...</param>` line in the existing doc comment, in parameter order; for a `CancellationToken` write `/// <param name="cancellationToken">A token that cancels the operation.</param>` (or the parameter's own name).
  - `CS1574`, `CS0419`: point the `cref` at the member that exists (find it with `rg`), fully qualified if needed; if no such member exists in this assembly or the BCL, replace `<see cref="X"/>` with `<c>X</c>`.
  - `CS0414`, `CS0219`: delete the unused field or local and every assignment to it that has no side effect.
- **Suppressions:** only Task 12 adds suppressions (exactly five `[SuppressMessage]` attributes). No other task adds a `[SuppressMessage]`, `#pragma warning disable`, `NoWarn` entry or `.editorconfig` line.
- Lanes never edit `CHANGELOG.md`, `src/Darkraise/Darkraise.csproj` or any `.editorconfig`, and add test files only under `tests/Darkraise.Tests/`. A lane task that changes behaviour or a public annotation ends its report with the `CHANGELOG:` lines of Contract C4.
- Formatting: `csharpier format <files>` (the standalone CLI, never `dotnet csharpier`; width 130) on every `.cs` file the task created or changed, before its commit. The commit hook (`tools/git-guard.sh`) checks the staged files of the repository its own working directory resolves to, which for a lane can be `FW` instead of `W`, so in a lane this format step is the only guard: run `csharpier check <the same files>` before `git commit` and expect no output.
- In a lane worktree `.cs` files are LF (`.gitattributes`: `*.cs text eol=lf`, applied by the fresh checkout); in `FW` most are still CRLF from an older checkout, so no `FW` task uses `sed` on them. `CHANGELOG.md` and `.csproj` files are CRLF everywhere. Edit with the Edit tool. `sed -i` only on LF files and only where a step gives the exact command. Python is not installed (the `python` on PATH is the Windows Store stub). Save a script or file the plan gives with the Write tool, not a heredoc.
- Comments: only those the plan's code carries, plus the invariant comments of the nullable rule; never name a task, a lane, a register row or this plan in a comment.
- Commits are local, conventional (`<type>(<scope>): <subject>`, 50 characters max, imperative). Never push. Only Task 15 merges, and only the lane branches into `feat/cross-platform-2`.
- `docs/superpowers/` is git-ignored: no task adds a file there.

## Contracts

- **C1 — Warning counter** (Task 1; used by every later task): `tools/core-warnings.sh [--except] [prefix ...]`. It builds `src/Darkraise/Darkraise.csproj` with `--no-incremental --disable-build-servers --nologo -v q -p:AnalysisLevel=latest-recommended -p:TreatWarningsAsErrors=false` under `timeout 900`. Output: each warning once as `<path relative to src/Darkraise>(<line>,<col>): warning <RULE>: <message> (<help url>)`, then `--- per rule` and one `<count> <RULE>` line per rule, then `total: <N>`. With prefixes it keeps only warnings whose path starts with one of them; with `--except` only those whose path starts with none. Exit 0 when N is 0, 1 otherwise, 2 on a build error or timeout (errors printed). It never kills a process or shuts the build server down.
- **C2 — Culture helper** (Task 1; used by Tasks 8 and 13): `tests/Darkraise.Tests/TestCulture.cs`, `namespace Darkraise.Tests`, `internal static class TestCulture` with `public static void RunUnderGerman(Action action)`: runs `action` with `CultureInfo.CurrentCulture` set to a clone of `de-DE` whose `NumberFormat.NegativeSign` is `"~"` and `DateTimeFormat.TimeSeparator` is `"."`, restoring the previous culture in `finally`. Test classes under `Darkraise.Tests.*` call it without a `using`.
- **C3 — Lanes** (the controller creates them after Task 1; see Lane protocol):

  | Lane | Worktree `W` | Branch | Owns (relative to `src/Darkraise`) | Tasks | Warnings after Task 1 |
  |---|---|---|---|---|---|
  | A | `FW/.worktrees/cp2-a` | `feat/cross-platform-2-a` | `Text/Epub/` | 2, 3, 4, 5 | 290 |
  | B | `FW/.worktrees/cp2-b` | `feat/cross-platform-2-b` | `Text/Html/` | 6, 7 | 141 |
  | C | `FW/.worktrees/cp2-c` | `feat/cross-platform-2-c` | `Games/`, `Text/Ini/`, `Text/Structured/` | 8, 9, 10 | 110 |
  | D | `FW/.worktrees/cp2-d` | `feat/cross-platform-2-d` | everything else, including `Text/TextEncryptor.cs`, `Text/TextServiceFactory.cs` and `Text/Utils/` | 11, 12, 13, 14 | 97 |

  Lane D's counter call is `COUNT --except Text/Epub/ Text/Html/ Games/ Text/Ini/ Text/Structured/`.
- **C4 — CHANGELOG lines in a lane report:** one line per behaviour change and one per namespace whose public members gained a `?`, each starting `CHANGELOG: Changed — ` or `CHANGELOG: Fixed — ` and followed by the CHANGELOG entry itself. Each lane task gives its lines in a `text` block; the implementer copies them into the report, amended only where the task says so. Task 16 composes the CHANGELOG from these lines.
- **C5 — Cross-lane nullable edge:** lane C annotates `Text/Ini` and `Text/Structured` types, which lane D files read: `Git/GitConfigFile.cs` (INI: `IniPropertyCollection[string]`, declared `string` but returning null on a miss, and `InlineComment`; `IniSectionCollection[...]` already returns `IniSection?`), `Text/Utils/Extension.cs` and `Text/TextServiceFactory.cs` (structured text). `Git/GitHelper.cs` reads only `IniScheme`/`IniSchemeBuilder`, which gain no annotation. Lane C never edits those three files; Task 15 fixes any warning they raise after the merge.

## Lane protocol (controller)

This is a human-directed deviation from running one implementer at a time (owner ruling 4, spec §5).

1. Run Task 1 in `FW`, review it, and record it in the ledger as usual.
2. From `FW`, create the four worktrees from the Task 1 commit, never with the Agent tool's `isolation: worktree` (it starts from the remote default branch, far behind local `master`):
   `git worktree add .worktrees/cp2-a -b feat/cross-platform-2-a` and the same for `b`, `c` and `d`. `.worktrees/` is git-ignored.
3. Run the lanes concurrently: one implementer per lane at a time, tasks inside a lane in order (A 2, 3, 4, 5; B 6, 7; C 8, 9, 10; D 11, 12, 13, 14). Each implementer's prompt names its `W`. A task is reviewed before the next task of its lane starts; another lane's progress never waits on it.
4. A lane is done when its last task's review passes: its `COUNT` reports `total: 0` for its folders and `TEST` passes in its `W`.
5. When a lane finishes, run `pwsh -NoProfile -File tools/orphans.ps1` (list only): a `timeout 900` that cut a `dotnet test` short can leave a `testhost` behind. Kill only a listed process whose command line names that lane's worktree, with `pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"`.
6. Collect every `CHANGELOG:` line from the lane reports into `L/changelog-lines.md`, then run Task 15 only after all four lanes are done, then Task 16.

## Assumptions (evidence)

- The 638 warnings and their split (A 290, B 141, C 110, D 97) were measured with the exact `tools/core-warnings.sh` and `.editorconfig` that Task 1 creates, on `87e3f4f7`, 2026-10-10; the per-file list is `docs/superpowers/notes/2026-10-10-cross-platform-2-warning-inventory.txt` (637 by position; one position carries two messages, the counter counts 638 lines).
- The behaviour tests were compiled and run on 2026-10-10 against `87e3f4f7`: `SimpleTextFormatterCultureTests`, `ModuleInfoCultureTests` and `OpfReaderVersionTests` fail today and pass with the fixes in Tasks 13, 8 and 2; `TextEncryptorTests.Decrypt_CiphertextWrittenBeforePbkdf2Change_StillDecrypts`, `HtmlCollectionConcurrencyTests` and both `JobShutdownWriteTests` pass today. Forwarding the token at `JobWorker.cs:79` alone turns the worker test red (`Expected: Enqueued`, `Actual: Processing`); forwarding it at `JobExecutor.cs:151` turns the executor test red with `TaskCanceledException` (the cancelled write throws out of the shutdown `catch`). Re-verified 2026-10-10 on `6fcaf9ad` in a scratch worktree, together with Task 4's `OpfReaderMissingElementsTests`, which fails today.
- The ModuleInfo `Priority` line needs an explicit `Priority.ToString(CultureInfo.InvariantCulture)` inside the conditional: verified 2026-10-10 by the same run.
- `FileJobStorage` honours a cancelled token at every call (`FileJobStorage.cs:42`, `StorageLock.AcquireAsync(..., cancellationToken)`), which is what makes the job tests sensitive to forwarding.
- No core test binds a fixed port or a fixed temp path (`rg` over `tests/Darkraise.Tests`, 2026-10-10), so the four lanes can run the suite at the same time.
- Spec §4.3 names `ProxyService.cs:124` as a forwarding site; the build puts `CA2016` at `ProxyService.cs:45` (`PingAsync`) and `CA2250` at `:124`. Task 14 fixes both.
- Spec §4.2 no longer asks for a `tr-TR` test (amended 2026-10-10 while planning): no casing site can differ under `tr-TR` (no entity `Misc/Html.cs` matches contains `I`, and `StringExtensions.Capitalize` stays person-facing on `CurrentCulture`).
- `OpfReader.Read` on a package with no `<metadata>`, `<manifest>` or `<spine>` returns without error today, and its `Metadata.Creators`, `Metadata.Titles`, `Manifest.Items` and `Spine.ItemRefs` are `null` (probe 2026-10-10 on `6fcaf9ad`; an earlier probe's `ArgumentNullException (Parameter 'collection')` came from `Assert.Empty(null)`, not from the reader). Nullable rule 2's `?? []` therefore changes what a caller sees, so Task 4 pins it with `OpfReaderMissingElementsTests` (red today). A missing `<guide>` keeps `Guide` null: it is an object, not a collection. `EpubPackageTests` covers the round trip of a complete package.
- Plan review round 1 (2026-10-10, judge-opus) scored executability 12 and assumptions 13 (borderline, no Critical). Every Important finding was fixed in the plan, which closes the review at round 1 under the cap rule: the EPUB collection and `CS8604` sites are now named, the writers belong to Task 4, the semaphore check accepts `new(1, 1)`, and the spec now matches the dropped `tr-TR` test.
- The other culture sites need no test of their own: `IniFileSerializer`'s five `CA1305` sites interpolate only strings and chars, and `DefaultSmtpClient`'s `Date:` header uses the `R` format, which is invariant, so their output cannot change; `TelegramBotClient` and `PubProxyProvider` take the same `ToString(CultureInfo.InvariantCulture)`/`Parse(..., CultureInfo.InvariantCulture)` form the two tested writers do.
- Only `Darkraise.Imaging.Editor` and its test projects build strict against core, and they use only `Darkraise.Mvvm`, whose only change here is one doc comment (`rg TreatWarningsAsErrors`, 2026-10-10).
- `plan-lint` will dispute the subagent Execution line (one heavy task of 16): it is kept for the standing rule and the parallel lanes.
- The Codex executor lane is off (`codex-gate usable=false reason=plugin-not-enabled review=false lane=false`, 2026-10-10), so no task carries an Executor line.
- Self-review 2026-10-10 (after the hook fix `a4e01ba7`): three passes plus an independent Fable read-only pass; every finding is folded in above and in the tasks.

## Open questions

None. Two things stay unknown until execution and are bounded: Task 15's merge fallout (limited to the three C5 files) and any nullable site an implementer reports as NEEDS_CONTEXT (nullable rule 7), which the controller rules on.

## Task index

1. Exemptions, warning counter and culture helper
2. EPUB behaviour and mechanical fixes
3. EPUB format models nullable sweep
4. EPUB readers nullable sweep
5. EPUB package, writer and misc nullable sweep
6. HTML collections lock with System.Threading.Lock
7. HTML mechanical sweep
8. ModuleInfo and ModComparator culture
9. Lane C mechanical sweep
10. INI and structured-text nullable sweep
11. Job shutdown writes and forwarded tokens
12. TextEncryptor key derivation and the CA1001 suppressions
13. Lane D culture sites
14. Lane D remaining sweep
15. Merge the lanes and fix fallout
16. Strict switch, CHANGELOG and acceptance

---

### Task 1: Exemptions, warning counter and culture helper

**Files:**
- Create: `src/Darkraise/.editorconfig`
- Create: `tools/core-warnings.sh`
- Create: `tests/Darkraise.Tests/TestCulture.cs`

Work in `FW` on `feat/cross-platform-2`.

**Interfaces:**
- Consumes: nothing.
- Produces: C1 (the counter), C2 (the culture helper); the opt-outs every later count assumes.

**Items:** 24

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the opt-outs**

Create `src/Darkraise/.editorconfig` with the Write tool (no `root = true`: it adds to the repository's root file):

```ini
[*.cs]

# Public constants carry underscores (Constants.DEFAULT_*); renaming them breaks callers.
dotnet_diagnostic.CA1707.severity = none

# Public types end in reserved suffixes (Zl01Stream, HtmlAttribute); renaming them breaks callers.
dotnet_diagnostic.CA1711.severity = none

# Members named after Visual Basic keywords (Get, Set, Property, Mod, Next); core does not target Visual Basic.
dotnet_diagnostic.CA1716.severity = none

# Identifiers that name a type (ScrVarType.Integer, Object) mirror file formats and APIs.
dotnet_diagnostic.CA1720.severity = none

# Static members on generic types (AppConfig<T>, EpubPackageMetadataPatch<T>); moving them breaks callers.
dotnet_diagnostic.CA1000.severity = none

# Making a public or protected member static breaks callers, so only non-public members are checked.
dotnet_code_quality.CA1822.api_surface = private, internal
```

- [ ] **Step 2: Write the counter**

Create `tools/core-warnings.sh` with the Write tool:

```bash
#!/usr/bin/env bash
# Count the warnings src/Darkraise raises under the strict analysis level, each once, optionally only
# those in files under given path prefixes. It rebuilds without incremental reuse (an unchanged project
# reports no warnings) and keeps warnings as warnings, so every one is listed. It never kills a process
# and never shuts the build server down, so several worktrees can run it at once.
#
#   tools/core-warnings.sh                        every warning in src/Darkraise
#   tools/core-warnings.sh Text/Epub/ Games/      only files under these prefixes (relative to src/Darkraise)
#   tools/core-warnings.sh --except Text/Epub/    only files under none of these prefixes
#
# Exit: 0 when no warning remains, 1 when some do, 2 on a build error or a timeout.
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

EXCEPT=0; PREFIXES=""
while [ $# -gt 0 ]; do
  case "$1" in
    --except) EXCEPT=1; shift ;;
    -h|--help) sed -n '2,11p' "$0"; exit 0 ;;
    *) PREFIXES="$PREFIXES $1"; shift ;;
  esac
done

LOG="$RUN_DIR/core-warnings-$$.log"
trap 'rm -f "$LOG"' EXIT
timeout 900 dotnet build "$ROOT/src/Darkraise/Darkraise.csproj" --no-incremental --disable-build-servers --nologo -v q \
  -p:AnalysisLevel=latest-recommended -p:TreatWarningsAsErrors=false >"$LOG" 2>&1
RC=$?

if [ $RC -eq 124 ]; then echo "TIMED OUT after 900s"; exit 2; fi
ERRORS=$(grep -E ": error " "$LOG" | sed -E 's/ \[[^]]*\]$//' | awk '!seen[$0]++')
if [ -n "$ERRORS" ] || [ $RC -ne 0 ]; then
  [ -n "$ERRORS" ] && printf '%s\n' "$ERRORS"
  echo "build failed (exit $RC)"
  exit 2
fi

WARNINGS=$(grep -E ": warning " "$LOG" | sed -E 's/ \[[^]]*\]$//' | tr '\\' '/' | sed -E 's#^.*src/Darkraise/##' \
  | awk '!seen[$0]++' \
  | awk -v prefixes="$PREFIXES" -v except="$EXCEPT" '
      BEGIN { n = split(prefixes, p, " ") }
      {
        hit = 0
        for (i = 1; i <= n; i++) if (index($0, p[i]) == 1) { hit = 1; break }
        if (n == 0 || (except ? !hit : hit)) print
      }')
N=$(printf '%s' "$WARNINGS" | grep -c . || true)

if [ "$N" -gt 0 ]; then
  printf '%s\n' "$WARNINGS"
  echo "--- per rule"
  printf '%s\n' "$WARNINGS" | grep -oE ': warning [A-Za-z]+[0-9]+' | awk '{ print $3 }' | sort | uniq -c | sort -rn
fi
echo "total: $N"
[ "$N" -eq 0 ]
```

- [ ] **Step 3: Write the culture helper**

Create `tests/Darkraise.Tests/TestCulture.cs`:

```csharp
using System.Globalization;

namespace Darkraise.Tests;

/// <summary>Runs code under a German culture whose negative sign and time separator differ from the invariant ones.</summary>
internal static class TestCulture
{
    public static void RunUnderGerman(Action action)
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("de-DE").Clone();
        culture.NumberFormat.NegativeSign = "~";
        culture.DateTimeFormat.TimeSeparator = ".";
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = culture;
        try
        {
            action();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
```

- [ ] **Step 4: Verify the counts**

Run from `FW`, one at a time (each is a full rebuild of core, about a minute):

```bash
bash tools/core-warnings.sh | tail -1; echo "exit ${PIPESTATUS[0]}"
bash tools/core-warnings.sh Text/Html/ | tail -1
bash tools/core-warnings.sh --except Text/Epub/ Text/Html/ Games/ Text/Ini/ Text/Structured/ | tail -1
```

Expected: `total: 638` with `exit 1`; `total: 141`; `total: 97`. A different number means the opt-outs or the filter differ from Steps 1 and 2: compare the files with the plan.

- [ ] **Step 5: Build the test project**

Run: `timeout 900 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj --nologo -v q 2>&1 | grep -E ": error " | sed -E 's/ \[[^]]*\]$//' | awk '!s[$0]++'; dotnet build-server shutdown`
Expected: no `: error ` line.

- [ ] **Step 6: Format and commit**

```bash
csharpier format tests/Darkraise.Tests/TestCulture.cs
git add src/Darkraise/.editorconfig tests/Darkraise.Tests/TestCulture.cs
git add --chmod=+x tools/core-warnings.sh
git commit -m "chore(core): add warning counter and opt-outs"
```

---

### Task 2: EPUB behaviour and mechanical fixes

**Files:** (lane A, `W` = `FW/.worktrees/cp2-a`)
- Modify: `src/Darkraise/Text/Epub/Format/Readers/OpfReader.cs:136`
- Modify: `src/Darkraise/Text/Epub/Misc/Html.cs:73`
- Modify: `src/Darkraise/Text/Epub/Extensions/PathExt.cs:22,37,50`
- Modify: `src/Darkraise/Text/Epub/EpubWriter.cs:316`
- Modify: `src/Darkraise/Text/Epub/EpubArchive.cs:53` (`Dispose`)
- Modify: `src/Darkraise/Text/Epub/EpubPackage.cs:294,330,360,434,449`
- Modify: `src/Darkraise/Text/Epub/EpubPackageProbe.cs:286-287`, `src/Darkraise/Text/Epub/EpubPackageProbeResult.cs:38`
- Test: `tests/Darkraise.Tests/Text/Epub/OpfReaderVersionTests.cs` (create)

**Interfaces:**
- Consumes: C1, C3.
- Produces: the C4 lines below for Task 16.

**Items:** 24

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 0 - risk 1 = 3

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Text/Epub/OpfReaderVersionTests.cs`:

```csharp
using System.Xml.Linq;
using Darkraise.Text.Epub;
using Darkraise.Text.Epub.Format.Readers;

namespace Darkraise.Tests.Text.Epub;

public class OpfReaderVersionTests
{
    [Fact]
    public void Read_UnsupportedVersion_ThrowsEpubParseException()
    {
        var xml = XDocument.Parse("<package version=\"4.0\" xmlns=\"http://www.idpf.org/2007/opf\"/>");

        var ex = Assert.Throws<EpubParseException>(() => OpfReader.Read(xml));

        Assert.Equal("EPUB parsing error: Unsupported EPUB version: 4.0.", ex.Message);
    }
}
```

- [ ] **Step 2: Run it to verify it fails**

Run: `TEST FullyQualifiedName~OpfReaderVersionTests`
Expected: FAIL, `Exception type was not an exact match`, `Actual: typeof(System.Exception)`.

- [ ] **Step 3: Fix the behaviour sites**

In `Text/Epub/Format/Readers/OpfReader.cs`, `GetAndValidateVersion`:

```diff
-            : throw new Exception($"Unsupported EPUB version: {version}.");
+            : throw new EpubParseException($"Unsupported EPUB version: {version}.");
```

In `Text/Epub/Misc/Html.cs` (`SpecialSymbolsEvaluator`; entity names are machine text):

```diff
-            : m.Groups["defined"].Value.ToLower() switch
+            : m.Groups["defined"].Value.ToLowerInvariant() switch
```

In `Text/Epub/Extensions/PathExt.cs` (paths inside the archive are machine text), three lines:

```diff
-            return str.StartsWith(prefix) ? str : prefix + str;
+            return str.StartsWith(prefix, StringComparison.Ordinal) ? str : prefix + str;
```
```diff
-            if (filename.StartsWith("../"))
+            if (filename.StartsWith("../", StringComparison.Ordinal))
```
```diff
-            else if (filename.StartsWith("./"))
+            else if (filename.StartsWith("./", StringComparison.Ordinal))
```

In `Text/Epub/EpubWriter.cs` (a media type is machine text):

```diff
-            var item in format.Opf.Manifest.Items.Where(e => e.MediaType.StartsWith("image/") && e.Href != coverPath).ToList()
+            var item in format.Opf.Manifest.Items.Where(e => e.MediaType.StartsWith("image/", StringComparison.Ordinal) && e.Href != coverPath).ToList()
```

- [ ] **Step 4: Fix the mechanical sites**

- `EpubArchive.cs` `Dispose()` (`CA1816`): add `GC.SuppressFinalize(this);` as its last statement, after the `if (!_disposed) { ... }` block.
- `EpubPackage.cs:434` and `:449` (`CA2249`; a `char` search is ordinal either way): `path.IndexOf('\0') >= 0` becomes `path.Contains('\0')`.
- `EpubPackage.cs:294`, `:330`, `:360`, `EpubPackageProbe.cs:286-287`, `EpubPackageProbeResult.cs:38` (`CA1859`): apply the Global Constraints recipe, using the type each warning names: `CreateManifest` returns `EpubPackageItem[]`, `CreateReadingOrder` returns `List<EpubPackageItem>`, `ValidateAndIndexEntries` returns `Dictionary<string, ZipArchiveEntry>`, the parameters `compatibilityFindings` and `strictFindings` become `List<EpubProbeFinding>`, `EmptyList` returns `T[]`. All are private or internal; run `COUNT Text/Epub/EpubPackage` after the change and confirm no `CA1859` line remains.

- [ ] **Step 5: Run the test and the count**

Run: `TEST FullyQualifiedName~OpfReaderVersionTests|FullyQualifiedName~EpubPackage`
Expected: `Passed!`, 0 failed.

Run: `COUNT Text/Epub/ | grep -cE "warning (CA|SYSLIB)"`
Expected: `0` (only `CS86xx` nullable warnings remain in the lane; Tasks 3 to 5 own them).

- [ ] **Step 6: Format and commit**

```bash
csharpier format src/Darkraise/Text/Epub tests/Darkraise.Tests/Text/Epub/OpfReaderVersionTests.cs
git add src/Darkraise/Text/Epub tests/Darkraise.Tests/Text/Epub/OpfReaderVersionTests.cs
git commit -m "fix(epub): throw EpubParseException, ordinal paths"
```

Report these C4 lines:
```text
CHANGELOG: Changed — `OpfReader` (reached through the EPUB readers) throws `EpubParseException` instead of `System.Exception` for an unsupported EPUB version; the message gains the "EPUB parsing error: " prefix, and code catching `Exception` still catches it.
```
```text
CHANGELOG: Fixed — EPUB archive paths, media types and entity names are compared and lower-cased culture-invariant.
```

---

### Task 3: EPUB format models nullable sweep

**Files:** (lane A, `W` = `FW/.worktrees/cp2-a`)
- Modify: `src/Darkraise/Text/Epub/Format/EpubFormat.cs`, `NavDocument.cs`, `NcxDocument.cs`, `OcfDocument.cs`, `OpfDocument.cs` (all in `Text/Epub/Format/`, not `Readers/`)

**Interfaces:**
- Consumes: C1, C3; Task 2's commit.
- Produces: the nullable annotations of the EPUB format models, which Tasks 4 and 5 read.

**Items:** 24

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 2 - coupling 1 - risk 1 = 4

The five files hold 95 warnings: `CS8618` 84, `CS8603` 7, `CS8601`, `CS8625`, `CS8604` and `CS8600` 1 each. Most members are `{ get; internal set; }`, so only the readers in `Format/Readers/` assign them.

- [ ] **Step 1: List the warnings**

Run: `COUNT Text/Epub/Format/EpubFormat.cs Text/Epub/Format/NavDocument.cs Text/Epub/Format/NcxDocument.cs Text/Epub/Format/OcfDocument.cs Text/Epub/Format/OpfDocument.cs > /tmp/cp2-a-models.txt; tail -12 /tmp/cp2-a-models.txt`
Expected: `total: 95`.

- [ ] **Step 2: Decide each member with the reader**

For every `CS8618` member, find where it is assigned: `rg -n "<MemberName> =" src/Darkraise/Text/Epub`. Then apply the Global Constraints nullable rule:
- assigned from `(string)elem.Attribute(...)`, `elem.Element(...)?.Value`, `FirstOrDefault()`, `as`, or never assigned on some path: `T?`;
- a collection (`IList<T>`, `List<T>`, `IReadOnlyList<T>`): keep its type and give it `= []` if it has no initializer (nullable rule 2; Task 4 adds `?? []` in the readers);
- always assigned from a non-null expression (`new ...`, a non-nullable method result, a literal, an enum): keep `T`, add `= null!;` with a comment `// Always set by <Reader>.Read.` naming the reader that sets it.

For `CS8603` (a method returning a maybe-null value), make the return type `T?` when the null is a real outcome (a lookup that can miss), and fix its callers inside `Text/Epub/Format/` with `?.`/`??`/`is null` keeping today's outcome.

- [ ] **Step 3: Check the files and the lane**

Run: `COUNT Text/Epub/Format/EpubFormat.cs Text/Epub/Format/NavDocument.cs Text/Epub/Format/NcxDocument.cs Text/Epub/Format/OcfDocument.cs Text/Epub/Format/OpfDocument.cs | tail -1`
Expected: `total: 0`.

Run: `COUNT Text/Epub/ | tail -1`
Expected: a total of at most 274 (the lane's 290 less Task 2's 16): the readers' `CS8601` assignments to now-nullable members disappear. New warnings may appear where a member made `T?` is used: in `Format/Writers/` (Task 4 owns them) or outside `Format/` (Task 5 owns them). None may appear outside `Text/Epub/`: `COUNT --except Text/Epub/ | tail -1` prints `total: 348` (the other lanes' 141 + 110 + 97). Any other number: stop and report the new lines.

- [ ] **Step 4: Run the EPUB tests**

Run: `TEST FullyQualifiedName~Darkraise.Tests.Text.Epub`
Expected: `Passed!`, 0 failed.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise/Text/Epub/Format
git add src/Darkraise/Text/Epub/Format
git commit -m "fix(epub): annotate format models nullable"
```

Report this line only when a public member gained a `?`:

```text
CHANGELOG: Changed — `Darkraise.Text.Epub.Format`: model members that can be absent are now annotated nullable.
```

---

### Task 4: EPUB readers nullable sweep

**Files:** (lane A, `W` = `FW/.worktrees/cp2-a`)
- Modify: `src/Darkraise/Text/Epub/Format/Readers/NavReader.cs`, `NcxReader.cs`, `OcfReader.cs`, `OpfReader.cs`
- Modify: `src/Darkraise/Text/Epub/Format/Writers/OpfWriter.cs`, `NcxWriter.cs`, `OcfWriter.cs` (only where Task 3's annotations raise a warning; they had none before)
- Test: `tests/Darkraise.Tests/Text/Epub/OpfReaderMissingElementsTests.cs` (create)

**Interfaces:**
- Consumes: C1, C3; Task 3's model annotations.
- Produces: the C4 lines below.

**Items:** 24

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 2 - coupling 1 - risk 1 = 4

The readers held 142 nullable warnings before Task 3 (`CS8601` 92, `CS8600` 47, `CS8604` 3); many disappear with Task 3's annotations.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Text/Epub/OpfReaderMissingElementsTests.cs`:

```csharp
using System.Xml.Linq;
using Darkraise.Text.Epub.Format.Readers;

namespace Darkraise.Tests.Text.Epub;

public class OpfReaderMissingElementsTests
{
    [Fact]
    public void Read_PackageWithoutMetadataManifestOrSpine_ReturnsEmptyCollections()
    {
        var xml = XDocument.Parse("<package version=\"3.0\" xmlns=\"http://www.idpf.org/2007/opf\"/>");

        var opf = OpfReader.Read(xml);

        Assert.Empty(opf.Metadata.Creators);
        Assert.Empty(opf.Metadata.Titles);
        Assert.Empty(opf.Manifest.Items);
        Assert.Empty(opf.Spine.ItemRefs);
    }
}
```

Run: `TEST FullyQualifiedName~OpfReaderMissingElementsTests`
Expected: FAIL, `System.ArgumentNullException : Value cannot be null. (Parameter 'collection')` (today the reader leaves these collections `null`, and `Assert.Empty` rejects a null collection). Step 3's `?? []` turns it green.

- [ ] **Step 2: List the warnings**

Run: `COUNT Text/Epub/Format/Readers/ > /tmp/cp2-a-readers.txt; tail -8 /tmp/cp2-a-readers.txt`
Expected: `total:` between 1 and 142.

- [ ] **Step 3: Fix each site**

- `CS8600` (a maybe-null value stored in a non-nullable local): declare the local `T?` (`string? version = (string)...`).
- `CS8601` on a collection filled through `?.` (`Creators = metadata?.Elements(...).AsObjectList(readCreator)`, `ItemRefs = spine?.Elements(...)...`, `Meta = xml.Root.Element(...)?.Elements(...)...`): append `?? []` to the expression (nullable rule 2). Do this for every such collection in the four readers.
- Any other `CS8601` (a maybe-null value assigned to a non-nullable member): the member is in Task 3's files; if Task 3 kept it non-nullable with `= null!`, the reader can produce null, so Task 3's invariant was wrong: make the member `T?` in its model file and record the member in the report.
- `CS8604` sites, each with its fix:
  - `OpfReader.cs:27`: `GetAndValidateVersion(string version)` becomes `GetAndValidateVersion(string? version)`; it already throws `ArgumentNullException` for a missing version and keeps doing so.
  - `OcfReader.cs:20`: `RootFiles = rootFiles.AsObjectList(...)` becomes `RootFiles = rootFiles?.AsObjectList(...) ?? []` (the lambda unchanged). Today a `container.xml` without `<rootfiles>` throws `ArgumentNullException` from `Select`; after the fix `RootFiles` is empty, `RootFilePath` is null, and `EpubPackage` reports its existing `EpubParseException("Epub OCF doesn't specify a root file.")`.
  - `NcxReader.cs:55-59` (`Type` of a page target; `NcxPageTarget.Attributes.Type` is `"type"`, so this reads the same attribute):

    ```diff
    -                                Type = (NcxPageTargetType?)(
    -                                    elem.Attribute(NcxPageTarget.Attributes.Type) == null
    -                                        ? null
    -                                        : Enum.Parse(typeof(NcxPageTargetType), (string)elem.Attribute("type"), true)
    -                                ),
    +                                Type = elem.Attribute(NcxPageTarget.Attributes.Type) is { } typeAttribute
    +                                    ? Enum.Parse<NcxPageTargetType>(typeAttribute.Value, true)
    +                                    : null,
    ```

  - Any other `CS8604`: nullable rule 7 (NEEDS_CONTEXT).
- The writers in `Format/Writers/` raise `CS8604` where they pass a member Task 3 made `T?` to `new XAttribute(...)`, and `CS8602` where they dereference one: apply nullable rule 6 and the `?.`/`is null` forms of rule 1.

- [ ] **Step 4: Check the files**

Run: `COUNT Text/Epub/Format/ | tail -1`
Expected: `total: 0`.

Run: `COUNT --except Text/Epub/ | tail -1`
Expected: `total: 348`.

- [ ] **Step 5: Run the EPUB tests**

Run: `TEST FullyQualifiedName~Darkraise.Tests.Text.Epub`
Expected: `Passed!`, 0 failed, `OpfReaderMissingElementsTests` included.

- [ ] **Step 6: Format and commit**

```bash
csharpier format src/Darkraise/Text/Epub/Format tests/Darkraise.Tests/Text/Epub/OpfReaderMissingElementsTests.cs
git add src/Darkraise/Text/Epub/Format tests/Darkraise.Tests/Text/Epub/OpfReaderMissingElementsTests.cs
git commit -m "fix(epub): handle absent values in readers"
```

Report this line:

```text
CHANGELOG: Fixed — the EPUB readers return empty collections, instead of null, when an optional parent element (OPF metadata, manifest or spine, NCX head, container root files) is missing.
```

and this one only when this task made a public model member `T?` (naming the members):

```text
CHANGELOG: Changed — `Darkraise.Text.Epub.Format`: model members that can be absent are now annotated nullable.
```

---

### Task 5: EPUB package, writer and misc nullable sweep

**Files:** (lane A, `W` = `FW/.worktrees/cp2-a`)
- Modify: `src/Darkraise/Text/Epub/EpubBook.cs`, `EpubNavigation.cs`, `EpubPackage.cs`, `EpubWriter.cs`, `Extensions/ZipArchiveExt.cs`, `Misc/Href.cs`, `Misc/Html.cs`, `EpubPackageProbe.cs`, `EpubPackageEditor.cs`, and any other `Text/Epub/` file `COUNT` lists

**Interfaces:**
- Consumes: C1, C3; Tasks 3 and 4.
- Produces: lane A done (Lane protocol rule 4); the C4 line below.

**Items:** 24

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 2 - coupling 1 - risk 1 = 4

- [ ] **Step 1: List the warnings**

Run: `COUNT Text/Epub/ > /tmp/cp2-a-rest.txt; tail -8 /tmp/cp2-a-rest.txt`
Expected: only `CS86xx` rules; about 37 from before Task 3 (`EpubBook` 20, `EpubNavigation` 6, `EpubWriter` 4, `Misc/Html.cs` 4, `EpubPackage`, `ZipArchiveExt` and `Href` 1 each) plus any Task 3 and 4 created.

- [ ] **Step 2: Fix each site with the nullable rule**

Notes for this folder:
- `EpubBook.Title => Format.Opf.Metadata.Titles.FirstOrDefault()` returns `string?` (a book can have no title); `CoverImage` is `byte[]?` (a book can have no cover). `EpubBook.Format`, `Resources`, `SpecialResources` and `TableOfContents` are always set by the EPUB reader: `= null!` with that comment, or `= []` for `TableOfContents`.
- `EpubChapter` members the navigation reader may leave unset become `T?`: `Parent`, `Previous`, `Next`, `HashLocation`, `Title`, `Id` (`EpubNavigation.cs:51` assigns `link.Attribute("id")?.Value`), and `RelativePath` and `AbsolutePath` (unset when the nav link has no `href`, `:52-60`).
- If Task 3 made `OcfDocument.RootFilePath` `string?`, its readers that store it in a non-nullable local warn: `EpubWriter.cs:83`, `EpubPackageProbe.cs:87`, `EpubPackageEditor.cs:204`. Declare the local `string?` and keep each reader's existing handling of a missing root file (as `EpubPackage.cs:275` already does with `?? throw new EpubParseException(...)`); where a reader has no such handling, nullable rule 7 applies.
- `EpubWriter`: `new XAttribute(name, value)` throws on a null value, so a value that became `T?` is written only when not null: `if (value is not null) elem.Add(new XAttribute(name, value));` or the existing conditional the writer already uses for that attribute. The output for a non-null value is unchanged.
- `Misc/Html.cs` methods that return `null` for missing input return `string?`.

- [ ] **Step 3: Check the lane**

Run: `COUNT Text/Epub/ | tail -1`
Expected: `total: 0`.

Run: `COUNT --except Text/Epub/ | tail -1`
Expected: `total: 348`.

- [ ] **Step 4: Run the whole core suite**

Run: `TEST`
Expected: `Passed!`, 0 failed. `EpubPackageTests` covers the writer's round trip.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise/Text/Epub
git add src/Darkraise/Text/Epub
git commit -m "fix(epub): annotate book and writer nullable"
```

Report this line, naming the members you changed:

```text
CHANGELOG: Changed — `Darkraise.Text.Epub`: public members that can be absent (`EpubBook.Title`, `EpubBook.CoverImage`, chapter links and others) are now annotated nullable.
```

---

### Task 6: HTML collections lock with System.Threading.Lock

**Files:** (lane B, `W` = `FW/.worktrees/cp2-b`)
- Modify: `src/Darkraise/Text/Html/Collections/HtmlChildNodeList.cs`, `HtmlAttributeCollection.cs`, `HtmlNodeCollection.cs`
- Test: `tests/Darkraise.Tests/Text/Html/HtmlCollectionConcurrencyTests.cs` (create)

**Interfaces:**
- Consumes: C1, C3.
- Produces: the C4 line below.

**Items:** 24

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 3 = 4

Each collection owns a `ReaderWriterLockSlim` (`CA1001`: a disposable field in a type that is not disposable). Spec §4.6 replaces it with `System.Threading.Lock`, which is not disposable. Every use today is `_lock.EnterReadLock()`/`EnterWriteLock()` followed by `try { ... } finally { _lock.ExitReadLock()/ExitWriteLock(); }`, with no `TryEnter`, upgradeable lock or recursion, and nothing awaits or yields while holding it; enumerators take a snapshot under the lock. The swap keeps every guarded section as it is. `Lock.Enter()` inside the existing `try { } finally { Exit(); }` is what spec §4.6's `lock (_lock) { ... }` compiles to for a `Lock`, so the plan keeps the existing shape instead of rewriting each block. Concurrent readers of one collection now take turns.

- [ ] **Step 1: Write the guard test**

Create `tests/Darkraise.Tests/Text/Html/HtmlCollectionConcurrencyTests.cs`:

```csharp
using Darkraise.Text.Html.Collections;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Tests.Text.Html;

public class HtmlCollectionConcurrencyTests
{
    [Fact]
    public async Task ChildNodeList_ConcurrentAppendsAndReads_KeepsEveryNode()
    {
        var doc = HtmlParser.Parse("<html><body></body></html>");
        var list = new HtmlChildNodeList(doc.CreateElement("div"));
        var spans = Enumerable
            .Range(0, 8)
            .Select(_ => Enumerable.Range(0, 200).Select(_ => doc.CreateElement("span")).ToArray())
            .ToArray();

        var workers = spans.Select(batch =>
            Task.Run(() =>
            {
                foreach (var span in batch)
                {
                    list.Append(span);
                    _ = list.Count;
                    foreach (var _ in list) { }
                }
            })
        );
        await Task.WhenAll(workers);

        Assert.Equal(1600, list.Count);
    }
}
```

- [ ] **Step 2: Run it on today's lock**

Run: `TEST FullyQualifiedName~HtmlCollectionConcurrencyTests`
Expected: PASS. This test guards the swap: it must still pass after it. The red signal for this task is the `CA1001` count:
Run: `COUNT Text/Html/Collections/ | tail -1`
Expected: `total: 3`.

- [ ] **Step 3: Swap the lock**

Run from `W` (the three files are LF):

```bash
cd src/Darkraise/Text/Html/Collections
sed -i -e 's/private readonly ReaderWriterLockSlim _lock;/private readonly Lock _lock;/' \
  -e 's/_lock = new ReaderWriterLockSlim();/_lock = new Lock();/' \
  -e 's/_lock\.EnterReadLock();/_lock.Enter();/' -e 's/_lock\.EnterWriteLock();/_lock.Enter();/' \
  -e 's/_lock\.ExitReadLock();/_lock.Exit();/' -e 's/_lock\.ExitWriteLock();/_lock.Exit();/' \
  -e 's/thread-safe via an internal reader-writer lock/thread-safe via an internal lock/' \
  -e 's/while the write lock is already held/while the lock is already held/' \
  -e 's/under the read lock/under the lock/' \
  HtmlChildNodeList.cs HtmlAttributeCollection.cs HtmlNodeCollection.cs
cd -
rg -n "ReaderWriterLockSlim|ReadLock|WriteLock|reader-writer|write lock|read lock" src/Darkraise/Text/Html/Collections
```

Expected: the final `rg` prints nothing. If it prints a line, edit that line by hand with the Edit tool to the same pattern (`Enter()`/`Exit()`, "lock").

- [ ] **Step 4: Run the test, the HTML suite and the count**

Run: `TEST FullyQualifiedName~Darkraise.Tests.Text.Html`
Expected: `Passed!`, 0 failed.

Run: `COUNT Text/Html/Collections/ | tail -1`
Expected: `total: 0`.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise/Text/Html/Collections tests/Darkraise.Tests/Text/Html/HtmlCollectionConcurrencyTests.cs
git add src/Darkraise/Text/Html/Collections tests/Darkraise.Tests/Text/Html/HtmlCollectionConcurrencyTests.cs
git commit -m "fix(html): guard collections with Lock"
```

Report this line:

```text
CHANGELOG: Changed — HTML node, child and attribute collections guard their state with `System.Threading.Lock` instead of a `ReaderWriterLockSlim` each, so an element no longer holds two undisposed reader-writer locks; concurrent readers of one collection now take turns.
```

---

### Task 7: HTML mechanical sweep

**Files:** (lane B, `W` = `FW/.worktrees/cp2-b`)
- Modify: every `Text/Html/` file `COUNT Text/Html/` lists: `Core/HtmlDocument.cs`, `Core/HtmlNode.cs`, `Extensions/HtmlCollectionExtensions.cs`, `Extensions/HtmlElementExtensions.cs`, `Extensions/HtmlNodeExtensions.cs`, `Parsing/HtmlParser.cs`, `Parsing/HtmlParserOptions.cs`, `Parsing/HtmlTokenizer.cs`, `Parsing/HtmlTreeBuilder.cs`, `Serialization/HtmlWriter.cs`, `Serialization/HtmlWriterOptions.cs`, `XPath/Expressions/FunctionCallExpression.cs`, `XPath/Expressions/LiteralExpression.cs`, `XPath/Expressions/LocationPath.cs`, `XPath/XPathConvert.cs`, `XPath/XPathEvaluator.cs`, `XPath/XPathLexer.cs`, `XPath/XPathParser.cs`

**Interfaces:**
- Consumes: C1, C3; Task 6.
- Produces: lane B done; the C4 line below.

**Items:** 24

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 1 - coupling 1 - risk 1 = 3

138 warnings: `CA1510` 85, `CA1859` 43, `CA1805` 6, `CA1826` 2, `CS1574` 1, `CA1305` 1. All are fixed with the Global Constraints recipes except the two below.

- [ ] **Step 1: List the warnings**

Run: `COUNT Text/Html/ > /tmp/cp2-b.txt; tail -9 /tmp/cp2-b.txt`
Expected: `total: 138`.

- [ ] **Step 2: Fix the two named sites**

`XPath/Expressions/LiteralExpression.cs:75` (`CA1305`; the XPath text form of a number is machine text):

```diff
-    public override string ToString() => IsNumber ? NumberValue.ToString() : $"'{StringValue}'";
+    public override string ToString() => IsNumber ? NumberValue.ToString(CultureInfo.InvariantCulture) : $"'{StringValue}'";
```

Add `using System.Globalization;` if the file has no such using.

`Core/HtmlDocument.cs:17-18` (`CS1574`; the sentence is also stale, the parser exists):

```diff
-/// The static <see cref="Parse(string)"/> method is a stub; a full parser implementation
-/// will be added in a later phase.
+/// <see cref="Darkraise.Text.Html.Parsing.HtmlParser.Parse(string, Darkraise.Text.Html.Parsing.HtmlParserOptions)"/>
+/// parses markup into a document.
```

`Core/HtmlDocument.cs:71` and `:76` (`CA1826`), for example:

```csharp
    public HtmlElement? Head
    {
        get
        {
            var heads = GetElementsByTagName("head");
            return heads.Count > 0 ? heads[0] : null;
        }
    }
```

and the same shape for `Body` with `"body"`.

- [ ] **Step 3: Apply the recipes to the rest**

`CA1510`, `CA1859` and `CA1805` by the Global Constraints recipes, file by file. Keep every public signature (ruling 1): `CA1859` only flags private and internal members.

- [ ] **Step 4: Check the lane**

Run: `COUNT Text/Html/ | tail -1`
Expected: `total: 0`.

Run: `COUNT --except Text/Html/ | tail -1`
Expected: `total: 497` (the other lanes' 290 + 110 + 97).

- [ ] **Step 5: Run the whole core suite**

Run: `TEST`
Expected: `Passed!`, 0 failed.

- [ ] **Step 6: Format and commit**

```bash
csharpier format src/Darkraise/Text/Html
git add src/Darkraise/Text/Html
git commit -m "refactor(html): fix analyzer warnings"
```

Report this line:

```text
CHANGELOG: Fixed — an XPath number literal's text form is culture-invariant.
```

---

### Task 8: ModuleInfo and ModComparator culture

**Files:** (lane C, `W` = `FW/.worktrees/cp2-c`)
- Modify: `src/Darkraise/Games/SpaceRanger/Models/ModuleInfo.cs:44-91`
- Modify: `src/Darkraise/Games/SpaceRanger/Services/ModComparator.cs:230-231`
- Test: `tests/Darkraise.Tests/Games/SpaceRanger/ModuleInfoCultureTests.cs` (create)

**Interfaces:**
- Consumes: C1, C2, C3.
- Produces: the C4 line below.

**Items:** 24

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Games/SpaceRanger/ModuleInfoCultureTests.cs`:

```csharp
using Darkraise.Games.SpaceRanger.Models;

namespace Darkraise.Tests.Games.SpaceRanger;

public class ModuleInfoCultureTests
{
    [Fact]
    public void ToString_UnderGermanCulture_WritesInvariantNumbers()
    {
        var info = new ModuleInfo("ModuleInfo.txt") { Priority = -5, NoNormalResources = -1 };
        string text = "";

        TestCulture.RunUnderGerman(() => text = info.ToString());

        Assert.Contains("Priority=-5", text);
        Assert.Contains("NoNormalResources=-1", text);
    }
}
```

- [ ] **Step 2: Run it to verify it fails**

Run: `TEST FullyQualifiedName~ModuleInfoCultureTests`
Expected: FAIL, `Assert.Contains() Failure: Sub-string not found` (the text holds `Priority=~5`).

- [ ] **Step 3: Write the fix**

In `Games/SpaceRanger/Models/ModuleInfo.cs`, add `using System.Globalization;` above `using System.Text;`, then from `W` run (the file is LF; this rewrites every `sb.AppendLine($"` in `ToString`):

```bash
sed -i -e 's/sb\.AppendLine(\$"/sb.AppendLine(CultureInfo.InvariantCulture, $"/' \
  -e 's/{(Priority == -1 ? "" : Priority)}/{(Priority == -1 ? "" : Priority.ToString(CultureInfo.InvariantCulture))}/' \
  src/Darkraise/Games/SpaceRanger/Models/ModuleInfo.cs
rg -c 'sb\.AppendLine\(\$"' src/Darkraise/Games/SpaceRanger/Models/ModuleInfo.cs
```

Expected: the `rg -c` prints nothing (no unconverted line). The Priority line reads `sb.AppendLine(CultureInfo.InvariantCulture, $"{KeyPriority}={(Priority == -1 ? "" : Priority.ToString(CultureInfo.InvariantCulture))}");` (the explicit `ToString` is needed: the conditional has no common type under the culture-aware handler).

In `Games/SpaceRanger/Services/ModComparator.cs` (a diff value is file text), add `using System.Globalization;` if absent, and:

```diff
-                newModuleInfo.NoNormalResources?.ToString() ?? "",
-                oldModuleInfo.NoNormalResources?.ToString() ?? ""
+                newModuleInfo.NoNormalResources?.ToString(CultureInfo.InvariantCulture) ?? "",
+                oldModuleInfo.NoNormalResources?.ToString(CultureInfo.InvariantCulture) ?? ""
```

- [ ] **Step 4: Run the tests and the count**

Run: `TEST FullyQualifiedName~Darkraise.Tests.Games.SpaceRanger`
Expected: `Passed!`, 0 failed.

Run: `COUNT Games/SpaceRanger/Models/ModuleInfo.cs Games/SpaceRanger/Services/ModComparator.cs | tail -1`
Expected: `total: 0`.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise/Games/SpaceRanger/Models/ModuleInfo.cs src/Darkraise/Games/SpaceRanger/Services/ModComparator.cs tests/Darkraise.Tests/Games/SpaceRanger/ModuleInfoCultureTests.cs
git add src/Darkraise/Games/SpaceRanger tests/Darkraise.Tests/Games/SpaceRanger/ModuleInfoCultureTests.cs
git commit -m "fix(spaceranger): write ModuleInfo invariant"
```

Report this line:

```text
CHANGELOG: Fixed — `ModuleInfo.ToString` (the ModuleInfo.txt writer) and `ModComparator` write numbers culture-invariant, so a negative priority no longer depends on the user's locale.
```

---

### Task 9: Lane C mechanical sweep

**Files:** (lane C, `W` = `FW/.worktrees/cp2-c`)
- Modify (`Games/`): `DontStarve/Formats/Ktex.cs`, `SpaceRanger/Readers/TextFileReader.cs`, `SpaceRanger/Res/Formats/Gi/GiEncoder.cs`, `SpaceRanger/Res/Formats/Pkg/PkgBuilder.cs`, `SpaceRanger/Res/Formats/Scr/ScrStructure.cs`, `SpaceRanger/Res/Formats/ScriptSource/Compile/{ScriptCodeEmitter,ScriptCompileContext,ScriptCompiler,ScriptTextExtractor,ScriptTextInliner}.cs`, `SpaceRanger/Res/Formats/ScriptSource/Derive/{ScriptBlockDecomposer,ScriptDeriver}.cs`, `SpaceRanger/Res/Io/SpanWriter.cs`
- Modify (`Text/`): `Ini/IniParser.cs`, `Ini/IniFileSerializer.cs`, `Ini/Core/IniScheme.cs`, `Structured/StructuredTextReader.cs`

**Interfaces:**
- Consumes: C1, C3; Task 8.
- Produces: the C4 line below.

**Items:** 24

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 1 - coupling 1 - risk 1 = 3

51 warnings, none nullable: `Games/` 36 (`CA1859` 11, `CS1573` 8, `CA1826` 6, `CA1822` 5, `CS1574` 2, `CA1510`, `CA1068`, `CA1865`, `CA2208` 1 each) and `Text/Ini` plus `Text/Structured` 15 (`CA1305` 5, `CA1310` 3, `CA1805` 2, `CA1822` 2, `CA1859`, `CS0219`, `CS0414` 1 each).

- [ ] **Step 1: List the warnings**

Run: `COUNT Games/ Text/Ini/ Text/Structured/ | grep -vE "warning CS86" | grep -E "warning" > /tmp/cp2-c-mech.txt; wc -l < /tmp/cp2-c-mech.txt`
Expected: `51`.

- [ ] **Step 2: Fix the named sites**

`Games/SpaceRanger/Res/Io/SpanWriter.cs:25` (`CA2208`):

```diff
-            throw new ArgumentOutOfRangeException(nameof(_position), "Write past end of buffer.");
+            throw new ArgumentOutOfRangeException(nameof(value), "Write past end of buffer.");
```

`Games/SpaceRanger/Res/Formats/Pkg/PkgBuilder.cs` (`CA1068`; private): move `CancellationToken ct` after `Counter counter` in `BuildDirectoryAsync`'s parameter list, and swap the last two arguments at both call sites (`:39-47`, the arguments `cancellationToken, counter` become `counter, cancellationToken`; `:117`, `ct, counter` becomes `counter, ct`).

`Text/Ini/IniParser.cs:69`, `:136`, `:174` (`CA1310`; INI syntax is machine text): add `StringComparison.Ordinal` as the second argument of each `StartsWith(_scheme.SectionBegin)` / `StartsWith(_scheme.Comment)`.

`Text/Ini/IniFileSerializer.cs:143`, `:145`, `:176`, `:195`, `:198` (`CA1305`; INI text is machine text, and every hole is a string or char, so the output cannot change): `builder.AppendLine($"...")` becomes `builder.AppendLine(CultureInfo.InvariantCulture, $"...")` and `builder.Append($"...")` becomes `builder.Append(CultureInfo.InvariantCulture, $"...")`; the file already has `using System.Globalization;`.

`Games/SpaceRanger/Res/Formats/ScriptSource/Derive/ScriptBlockDecomposer.cs:157` (`CA1865`): `text.EndsWith("}", StringComparison.Ordinal)` becomes `text.EndsWith('}')`.

`Text/Structured/StructuredTextReader.cs` (`CS0414`, `CA1805` on `deep`, `CS0219` on `count`): delete the field `deep` and every assignment to it; delete the local `count` and every assignment to it. Neither assignment has a side effect.

`Games/SpaceRanger/Res/Formats/ScriptSource/Compile/ScriptCompiler.cs:411`, `:477-479`, `:510`, `:518` (`CA1826` on `context.RelatedTargets(...)`, which returns `IReadOnlyList<ScriptObject>`): evaluate the call once into a local and use `x.Count > 0 ? x[0] : null`. For `:477-479`, keep the `??` chain's order and laziness:

```csharp
                var container = FirstOrNull(context.RelatedTargets(item, "TPlace"))
                    ?? FirstOrNull(context.RelatedTargets(item, "TGroup"))
                    ?? FirstOrNull(context.RelatedTargets(item, "TPlanet"));
```

with one private helper in `ScriptCompiler`, used for all six sites:

```csharp
    private static ScriptObject? FirstOrNull(IReadOnlyList<ScriptObject> list) => list.Count > 0 ? list[0] : null;
```

- [ ] **Step 3: Apply the recipes to the rest**

`CA1859`, `CA1822`, `CA1805` (`Ini/Core/IniScheme.cs`), `CA1510`, `CS1573` and `CS1574` by the Global Constraints recipes.

- [ ] **Step 4: Check and test**

Run: `COUNT Games/ Text/Ini/ Text/Structured/ | grep -vE "warning CS86" | grep -c "warning"`
Expected: `0` (the lane's remaining warnings are the 40 `CS86xx` ones Task 10 owns).

Run: `TEST FullyQualifiedName~Darkraise.Tests.Games|FullyQualifiedName~Darkraise.Tests.Text`
Expected: `Passed!`, 0 failed.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise/Games src/Darkraise/Text/Ini src/Darkraise/Text/Structured
git add src/Darkraise/Games src/Darkraise/Text/Ini src/Darkraise/Text/Structured
git commit -m "refactor(core): fix games and ini analyzer warnings"
```

Report this line:

```text
CHANGELOG: Fixed — the INI parser recognises section and comment markers by ordinal comparison.
```

---

### Task 10: INI and structured-text nullable sweep

**Files:** (lane C, `W` = `FW/.worktrees/cp2-c`)
- Modify: `src/Darkraise/Text/Ini/Core/IniCommentContainerBase.cs`, `IniFile.cs`, `IniProperty.cs`, `IniPropertyCollection.cs`, `IniSection.cs`; `Text/Ini/IniFileSerializer.cs`, `Text/Ini/IniParser.cs`; `Text/Structured/Models/Block.cs`, `ParseData.cs`, `Property.cs`, `StructuredTextOptions.cs`; `Text/Structured/StructuredTextReader.cs`
- Never modify: the three C5 files.

**Interfaces:**
- Consumes: C1, C3; Task 9.
- Produces: the INI and structured-text annotations of C5; lane C done; the C4 line below.

**Items:** 24

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 2 - coupling 1 - risk 1 = 4

40 warnings: `CS8618` 12, `CS8600` 8, `CS8604` 6, `CS8625` 5, `CS8601` 3, `CS8602` 3, `CS8603` 3.

- [ ] **Step 1: List the warnings**

Run: `COUNT Text/Ini/ Text/Structured/ > /tmp/cp2-c-null.txt; tail -9 /tmp/cp2-c-null.txt`
Expected: `total: 40`.

- [ ] **Step 2: Fix each site with the nullable rule**

Notes for these folders:
- A lookup that can miss returns `T?`: `IniPropertyCollection[key]` (declared `string`, returns null on a miss; `IniSectionCollection[...]` already returns `IniSection?`), `IniCommentContainerBase.InlineComment`, and the structured-text lookups. `Git/GitConfigFile.cs` already treats them as nullable (spec §5).
- A `= null` default on a non-nullable parameter (`CS8625`) makes the parameter `T?`; the method already handles null when it has that default.
- Model collections always filled get `= []`.

- [ ] **Step 3: Check the lane and the edge**

Run: `COUNT Games/ Text/Ini/ Text/Structured/ | tail -1`
Expected: `total: 0`.

Run: `COUNT Git/ Text/Utils/ Text/TextServiceFactory.cs | tail -1`
Expected: `total: 4` (`Git/GitRepository.cs`'s two `CA1310` and `Git/GitWorkingDirectory.cs`'s two `CA1822`, lane D's), and no line naming a C5 file. A C5 line is allowed but must be listed in the report for Task 15; do not edit the file.

- [ ] **Step 4: Run the whole core suite**

Run: `TEST`
Expected: `Passed!`, 0 failed.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise/Text/Ini src/Darkraise/Text/Structured
git add src/Darkraise/Text/Ini src/Darkraise/Text/Structured
git commit -m "fix(text): annotate ini and structured nullable"
```

Report this line, and any C5 warning lines from Step 3:

```text
CHANGELOG: Changed — `Darkraise.Text.Ini` and `Darkraise.Text.Structured`: lookups that can miss and members that can be absent are now annotated nullable.
```

---

### Task 11: Job shutdown writes and forwarded tokens

**Files:** (lane D, `W` = `FW/.worktrees/cp2-d`)
- Modify: `src/Darkraise/Jobs/Server/JobExecutor.cs:151,153,188`, `JobWorker.cs:76,79`, `MaintenanceTask.cs:58`, `RecurringJobScheduler.cs:64`, `ScheduledJobPoller.cs:60,64,80,89,92`
- Test: `tests/Darkraise.Tests/Jobs/Server/JobShutdownWriteTests.cs` (create)

**Interfaces:**
- Consumes: C1, C3.
- Produces: the C4 line below.

**Items:** 24

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 2 = 3

Spec §4.3: a write that must happen even after the token fired passes `CancellationToken.None`; every other site forwards the token. The two tests pass before and after the fix; forwarding the token at the two `None` sites turns them red, which Step 5 checks.

- [ ] **Step 1: Write the tests**

Create `tests/Darkraise.Tests/Jobs/Server/JobShutdownWriteTests.cs` (`SlowJob` is the existing job in `JobExecutorTests.cs`, same namespace; `JobExecutor` and `JobWorker` are internal and visible to the tests):

```csharp
using Darkraise.DependencyInjection;
using Darkraise.Jobs;
using Darkraise.Jobs.Server;
using Darkraise.Jobs.Storage;

namespace Darkraise.Tests.Jobs.Server;

public sealed class JobShutdownWriteTests : IDisposable
{
    private readonly string _testDir = Path.Combine(
        Path.GetTempPath(),
        "darkraise_shutdown_test_" + Guid.NewGuid().ToString("N")[..8]
    );
    private readonly FileJobStorage _storage;
    private readonly JobsOptions _options = new() { MaxRetries = 3, JobTimeout = TimeSpan.FromSeconds(5) };
    private readonly JobExecutor _executor;

    public JobShutdownWriteTests()
    {
        _storage = new FileJobStorage(new FileStorageOptions { Directory = _testDir });
        var container = new ServiceContainer();
        container.Register(typeof(SlowJob), typeof(SlowJob), ServiceLifetime.Scoped);
        _executor = new JobExecutor(container, _storage, _options, null);
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDir))
        {
            try
            {
                Directory.Delete(_testDir, true);
            }
            catch { }
        }
    }

    [Fact]
    public async Task Executor_ShutdownTokenAlreadyCancelled_ReEnqueuesJob()
    {
        var job = NewJob("shutdown-1", JobState.Processing);
        await _storage.CreateJobAsync(job);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await _executor.ExecuteAsync(job, cts.Token);

        var updated = await _storage.GetJobAsync("shutdown-1");
        Assert.NotNull(updated);
        Assert.Equal(JobState.Enqueued, updated.State);
    }

    [Fact]
    public async Task Worker_TokenFiresAfterClaim_ReEnqueuesJob()
    {
        await _storage.CreateJobAsync(NewJob("shutdown-2", JobState.Enqueued));
        using var cts = new CancellationTokenSource();
        var worker = new JobWorker(0, new CancelAfterFetchStorage(_storage, cts), _executor, _options, null);

        worker.Start(cts.Token);
        await worker.WaitAsync();

        var updated = await _storage.GetJobAsync("shutdown-2");
        Assert.NotNull(updated);
        Assert.Equal(JobState.Enqueued, updated.State);
    }

    private static JobRecord NewJob(string id, JobState state) =>
        new()
        {
            Id = id,
            JobTypeName = typeof(SlowJob).AssemblyQualifiedName!,
            State = state,
            CreatedAt = DateTime.UtcNow,
            MaxRetries = 3,
        };

    /// <summary>Claims a job through the inner storage, then fires the worker's token, as a shutdown arriving mid-claim would.</summary>
    private sealed class CancelAfterFetchStorage(IJobStorage inner, CancellationTokenSource shutdown) : IJobStorage
    {
        public async Task<JobRecord?> FetchNextJobAsync(string serverName, CancellationToken cancellationToken = default)
        {
            var job = await inner.FetchNextJobAsync(serverName, cancellationToken);
            shutdown.Cancel();
            return job;
        }

        public Task CreateJobAsync(JobRecord job, CancellationToken cancellationToken = default) =>
            inner.CreateJobAsync(job, cancellationToken);

        public Task<JobRecord?> GetJobAsync(string jobId, CancellationToken cancellationToken = default) =>
            inner.GetJobAsync(jobId, cancellationToken);

        public Task<bool> UpdateJobAsync(JobRecord job, JobState expectedState, CancellationToken cancellationToken = default) =>
            inner.UpdateJobAsync(job, expectedState, cancellationToken);

        public Task DeleteJobAsync(string jobId, CancellationToken cancellationToken = default) =>
            inner.DeleteJobAsync(jobId, cancellationToken);

        public Task<IReadOnlyList<JobRecord>> GetJobsByStateAsync(
            JobState state,
            int skip = 0,
            int take = 50,
            CancellationToken cancellationToken = default
        ) => inner.GetJobsByStateAsync(state, skip, take, cancellationToken);

        public Task<IReadOnlyList<JobRecord>> GetDueScheduledJobsAsync(DateTime now, CancellationToken cancellationToken = default) =>
            inner.GetDueScheduledJobsAsync(now, cancellationToken);

        public Task<IReadOnlyList<JobRecord>> FetchAndEnqueueDueScheduledJobsAsync(
            DateTime now,
            CancellationToken cancellationToken = default
        ) => inner.FetchAndEnqueueDueScheduledJobsAsync(now, cancellationToken);

        public Task<IReadOnlyList<JobRecord>> GetJobsReadyForRetryAsync(DateTime now, CancellationToken cancellationToken = default) =>
            inner.GetJobsReadyForRetryAsync(now, cancellationToken);

        public Task<IReadOnlyList<JobRecord>> GetContinuationsAsync(
            string parentJobId,
            CancellationToken cancellationToken = default
        ) => inner.GetContinuationsAsync(parentJobId, cancellationToken);

        public Task<JobStatistics> GetStatisticsAsync(CancellationToken cancellationToken = default) =>
            inner.GetStatisticsAsync(cancellationToken);

        public Task UpsertRecurringJobAsync(RecurringJobRecord recurringJob, CancellationToken cancellationToken = default) =>
            inner.UpsertRecurringJobAsync(recurringJob, cancellationToken);

        public Task<RecurringJobRecord?> GetRecurringJobAsync(
            string recurringJobId,
            CancellationToken cancellationToken = default
        ) => inner.GetRecurringJobAsync(recurringJobId, cancellationToken);

        public Task<IReadOnlyList<RecurringJobRecord>> GetAllRecurringJobsAsync(CancellationToken cancellationToken = default) =>
            inner.GetAllRecurringJobsAsync(cancellationToken);

        public Task DeleteRecurringJobAsync(string recurringJobId, CancellationToken cancellationToken = default) =>
            inner.DeleteRecurringJobAsync(recurringJobId, cancellationToken);

        public Task AddHistoryEntryAsync(string jobId, JobHistoryEntry entry, CancellationToken cancellationToken = default) =>
            inner.AddHistoryEntryAsync(jobId, entry, cancellationToken);

        public Task<IReadOnlyList<JobHistoryEntry>> GetJobHistoryAsync(
            string jobId,
            CancellationToken cancellationToken = default
        ) => inner.GetJobHistoryAsync(jobId, cancellationToken);

        public Task<int> PurgeJobsAsync(
            DateTime completedBefore,
            DateTime failedBefore,
            CancellationToken cancellationToken = default
        ) => inner.PurgeJobsAsync(completedBefore, failedBefore, cancellationToken);
    }
}
```

- [ ] **Step 2: Run them on today's code**

Run: `TEST FullyQualifiedName~JobShutdownWriteTests`
Expected: PASS, 2 passed (today the two writes pass no token, which is the behaviour being pinned).

- [ ] **Step 3: Pass `None` at the shutdown writes**

`Jobs/Server/JobExecutor.cs`, inside `catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)`:

```diff
-            await _storage.UpdateJobAsync(job, expectedState);
+            await _storage.UpdateJobAsync(job, expectedState, CancellationToken.None);
```

and the `AddHistoryEntryAsync(` call that follows it gets `CancellationToken.None` as its third argument, after the `new JobHistoryEntry { ... }` initializer:

```diff
                     Reason = "Re-enqueued due to server shutdown",
-                }
-            );
+                },
+                CancellationToken.None
+            );
```

`Jobs/Server/JobWorker.cs`, `RunAsync`:

```diff
-                var job = await _storage.FetchNextJobAsync(_options.ServerName);
+                var job = await _storage.FetchNextJobAsync(_options.ServerName, cancellationToken);
```

and the `AddHistoryEntryAsync(` (Processing) call right below it gets `CancellationToken.None` as its third argument, the same shape as above (`},` then `CancellationToken.None`). Add this comment on the line above that `await`:

```csharp
                    // The job is claimed: a cancelled write here would skip ExecuteAsync, whose shutdown path re-enqueues it.
```

- [ ] **Step 4: Forward the token everywhere else**

Add `cancellationToken` (the enclosing method's token, by its own name) as the last argument of: `ScheduledJobPoller.cs:60` `FetchAndEnqueueDueScheduledJobsAsync`, `:64` `AddHistoryEntryAsync`, `:80` `GetJobsReadyForRetryAsync`, `:89` `UpdateJobAsync`, `:92` `AddHistoryEntryAsync`; `RecurringJobScheduler.cs:64` `GetAllRecurringJobsAsync`; `MaintenanceTask.cs:58` `PurgeJobsAsync`.

`JobExecutor.cs` `InvokeTyped` (`CA1068`; private): move `CancellationToken cancellationToken` after `JobRecord job` in the parameter list, and at its one call site `InvokeTyped(typedMethod, jobInstance, args, context, ct, job)` becomes `InvokeTyped(typedMethod, jobInstance, args, context, job, ct)`.

- [ ] **Step 5: Run the tests, then the mutation check**

Run: `TEST FullyQualifiedName~Darkraise.Tests.Jobs`
Expected: `Passed!`, 0 failed.

Mutation check: in `JobWorker.cs` change the Processing write's `CancellationToken.None` to `cancellationToken`, run `TEST FullyQualifiedName~JobShutdownWriteTests`, and expect `Worker_TokenFiresAfterClaim_ReEnqueuesJob` to FAIL (`Expected: Enqueued`, `Actual: Processing`). Do the same with `JobExecutor.cs`'s `UpdateJobAsync` write and expect `Executor_ShutdownTokenAlreadyCancelled_ReEnqueuesJob` to FAIL with `System.Threading.Tasks.TaskCanceledException` (the cancelled write throws out of the shutdown `catch`). Restore both to `CancellationToken.None` and confirm with `git diff` that only Step 3 and 4's changes remain; run the class again: PASS.

- [ ] **Step 6: Check the count**

Run: `COUNT Jobs/Server/ | tail -1`
Expected: `total: 0`.

- [ ] **Step 7: Format and commit**

```bash
csharpier format src/Darkraise/Jobs/Server tests/Darkraise.Tests/Jobs/Server/JobShutdownWriteTests.cs
git add src/Darkraise/Jobs/Server tests/Darkraise.Tests/Jobs/Server/JobShutdownWriteTests.cs
git commit -m "fix(jobs): forward tokens, keep shutdown writes"
```

Report this line:

```text
CHANGELOG: Fixed — the job server forwards its cancellation token to storage in the worker's fetch, the scheduled and retry poller, the recurring scheduler and maintenance, so shutdown no longer waits for those calls; the shutdown re-enqueue and the worker's Processing history entry still complete, so a job claimed as shutdown begins is re-enqueued instead of left Processing.
```

---

### Task 12: TextEncryptor key derivation and the CA1001 suppressions

**Files:** (lane D, `W` = `FW/.worktrees/cp2-d`)
- Modify: `src/Darkraise/Text/TextEncryptor.cs` (`DeriveKey`, `DecryptLegacy`)
- Modify: `src/Darkraise/RateLimitation/RateLimiter.cs`, `src/Darkraise/Settings/ApplicationSettings.cs`, `src/Darkraise/Settings/SettingsStore.cs` (type declarations)
- Test: `tests/Darkraise.Tests/Text/TextEncryptorTests.cs` (add one fact)

**Interfaces:**
- Consumes: C1, C3; Task 11.
- Produces: the five suppressions Task 16 counts; the C4 line below.

**Items:** 24

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

- [ ] **Step 1: Write the parity test**

In `tests/Darkraise.Tests/Text/TextEncryptorTests.cs`, below `private const string Key = "test-key-123";`, add:

```csharp

    [Fact]
    public void Decrypt_CiphertextWrittenBeforePbkdf2Change_StillDecrypts()
    {
        const string Written = "Al+gtEjSVzb99MmFd0sOFr5CdXkxJTIF6haKgZYZ6dPSuzy2FCVFWSmr/S2DN3rke7wV29a8bcRBgA==";

        Assert.Equal("pbkdf2 parity", TextEncryptor.Decrypt(Written, Key));
    }
```

The ciphertext was produced on 2026-10-10 by today's `TextEncryptor.Encrypt("pbkdf2 parity", "test-key-123")`.

- [ ] **Step 2: Run it on today's code**

Run: `TEST FullyQualifiedName~TextEncryptorTests`
Expected: PASS (it pins today's key derivation; Step 4 must keep it green).

- [ ] **Step 3: Switch the key derivation and add the suppressions**

`Text/TextEncryptor.cs` (`SYSLIB0060`; `Pbkdf2` yields the same bytes):

```diff
     private static byte[] DeriveKey(string password, byte[] salt)
     {
-        using var pbkdf2 = new Rfc2898DeriveBytes(password, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256);
-
-        return pbkdf2.GetBytes(KeySizeBytes);
+        return Rfc2898DeriveBytes.Pbkdf2(password, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, KeySizeBytes);
     }
```

On `DecryptLegacy` (directly above `public static string DecryptLegacy(`, below its doc comment):

```csharp
    [SuppressMessage(
        "Security",
        "CA5350:Do Not Use Weak Cryptographic Algorithms",
        Justification = "Reads data already written with TripleDES; new data uses AES-GCM."
    )]
    [SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "Reads data already written with an MD5 key hash; new data uses PBKDF2."
    )]
```

and `using System.Diagnostics.CodeAnalysis;` at the top.

On each of the three type declarations, `RateLimiter`, `ApplicationSettings<TSettings>` and `SettingsStore` (directly above the `public class`/`public sealed class` line, below its doc comment), with `using System.Diagnostics.CodeAnalysis;` where the file lacks it:

```csharp
[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "The SemaphoreSlim(1, 1) never touches AvailableWaitHandle, so it owns no unmanaged handle."
)]
```

Before adding each one, confirm the claim: `rg -n "SemaphoreSlim|AvailableWaitHandle" <file>` shows a `SemaphoreSlim` field initialised with `new(1, 1)` or `new SemaphoreSlim(1, 1)` (all three use `new(1, 1)` today) and no `AvailableWaitHandle`. If a file differs, stop and report it.

- [ ] **Step 4: Run the tests and the count**

Run: `TEST FullyQualifiedName~TextEncryptorTests|FullyQualifiedName~Darkraise.Tests.Settings|FullyQualifiedName~RateLimit`
Expected: `Passed!`, 0 failed.

Run: `COUNT Text/TextEncryptor.cs RateLimitation/RateLimiter.cs Settings/ApplicationSettings.cs Settings/SettingsStore.cs | tail -1`
Expected: `total: 0`.

Run: `rg -c "\[SuppressMessage\(" src/Darkraise`
Expected: four lines: `TextEncryptor.cs` with `:2`, and `RateLimiter.cs`, `ApplicationSettings.cs` and `SettingsStore.cs` with `:1` each.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise/Text/TextEncryptor.cs src/Darkraise/RateLimitation/RateLimiter.cs src/Darkraise/Settings/ApplicationSettings.cs src/Darkraise/Settings/SettingsStore.cs tests/Darkraise.Tests/Text/TextEncryptorTests.cs
git add src/Darkraise/Text/TextEncryptor.cs src/Darkraise/RateLimitation/RateLimiter.cs src/Darkraise/Settings tests/Darkraise.Tests/Text/TextEncryptorTests.cs
git commit -m "fix(text): derive keys with Pbkdf2"
```

Report this line:

```text
CHANGELOG: Changed — `TextEncryptor` derives its key with `Rfc2898DeriveBytes.Pbkdf2`, which yields the same bytes, so existing ciphertext still decrypts.
```

---

### Task 13: Lane D culture sites

**Files:** (lane D, `W` = `FW/.worktrees/cp2-d`)
- Modify: `src/Darkraise/Extensions/StringExtensions.cs`, `Helpers/UrlHelper.cs`, `Git/GitRepository.cs`, `Logging/SimpleTextFormatter.cs`, `Mailing/DefaultSmtpClient.cs`, `Net/ProxyProviders/PubProxyProvider.cs`, `Telegram/TelegramBotClient.cs`
- Test: `tests/Darkraise.Tests/Logging/SimpleTextFormatterCultureTests.cs` (create)

**Interfaces:**
- Consumes: C1, C2, C3; Task 12.
- Produces: the C4 lines below.

**Items:** 24

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

These seven files hold 33 warnings; this task fixes all of them.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Logging/SimpleTextFormatterCultureTests.cs`:

```csharp
using Darkraise.Logging;

namespace Darkraise.Tests.Logging;

public class SimpleTextFormatterCultureTests
{
    [Fact]
    public void Format_UnderGermanCulture_WritesInvariantTimestamp()
    {
        var logEvent = new LogEvent
        {
            Timestamp = new DateTimeOffset(2026, 10, 10, 12, 34, 56, 789, TimeSpan.Zero),
            Level = LogLevel.Information,
            RenderedMessage = "hello",
        };
        string text = "";

        TestCulture.RunUnderGerman(() => text = new SimpleTextFormatter().Format(logEvent));

        Assert.StartsWith("2026-10-10 12:34:56.789 ", text);
    }
}
```

- [ ] **Step 2: Run it to verify it fails**

Run: `TEST FullyQualifiedName~SimpleTextFormatterCultureTests`
Expected: FAIL, `Assert.StartsWith() Failure` (the text starts `2026-10-10 12.34.56.789`).

- [ ] **Step 3: Fix every site**

Add `using System.Globalization;` to each file that needs it. All sites are machine-facing except `Capitalize`.

`Logging/SimpleTextFormatter.cs` (a log timestamp is machine text; `CA1805` on `IncludeProperties`):

```diff
-        output.Write(logEvent.Timestamp.ToString(TimestampFormat));
+        output.Write(logEvent.Timestamp.ToString(TimestampFormat, CultureInfo.InvariantCulture));
```
```diff
-    public bool IncludeProperties { get; set; } = false;
+    public bool IncludeProperties { get; set; }
```

`Extensions/StringExtensions.cs`:
- `:99`, `:123` `input.IndexOf(separator)`, `:153`, `:165` `input.LastIndexOf(separator)`, `:266` `input.IndexOf(separator)` (`CA1310`): add `StringComparison.Ordinal` as the last argument.
- `:114`, `:144` (`CA1514`): `input.Substring(sepIndex + 1, input.Length - sepIndex - 1)` becomes `input[(sepIndex + 1)..]`.
- `:217` (`CA1305`; hex is machine text): `Sb.Append(b.ToString("x2"))` becomes `Sb.Append(b.ToString("x2", CultureInfo.InvariantCulture))`.
- `:285` `Capitalize` (`CA1304`; person-facing, so the current culture, stated explicitly):

```diff
-            : char.ToUpper(text[0]) + new string([.. text[1..].Select(x => char.ToLower(x))]);
+            : char.ToUpper(text[0], CultureInfo.CurrentCulture)
+                + new string([.. text[1..].Select(x => char.ToLower(x, CultureInfo.CurrentCulture))]);
```

`Helpers/UrlHelper.cs:26`: `host.StartsWith("www.")` becomes `host.StartsWith("www.", StringComparison.Ordinal)`.

`Git/GitRepository.cs:122` `head.StartsWith(refPrefix)` and `:160` `content.StartsWith(gitdirPrefix)`: add `StringComparison.Ordinal`.

`Mailing/DefaultSmtpClient.cs:434`, `:435`, `:440`, `:443`, `:449`, `:455` (`CA1305`; SMTP headers are machine text, and the `R` date format is already invariant, so the bytes do not change): `sb.Append($"...")` becomes `sb.Append(CultureInfo.InvariantCulture, $"...")`. `:587` (`CA1846`): `sb.Append(base64.Substring(i, len))` becomes `sb.Append(base64.AsSpan(i, len))`.

`Net/ProxyProviders/PubProxyProvider.cs:34`: `int.Parse(p.Port!)` becomes `int.Parse(p.Port!, CultureInfo.InvariantCulture)`.

`Telegram/TelegramBotClient.cs`:
- `:236`, `:291`, `:293`, `:295`, `:344`, `:490`, `:500` (`CA1305`; API parameters are machine text): on exactly these seven lines (not `:496` or `:498`, which are not flagged), the `<x>.ToString()` inside `new StringContent(...)` becomes `<x>.ToString(CultureInfo.InvariantCulture)` (`duration.Value`, `width.Value`, `height.Value`, `chatId`, `replyToMessageId.Value`).
- `:11`, `:12` (`CA1859`): the private fields `_client` and `_fileClient` become `RestClient` instead of `IRestClient`; their constructor assignments already create `RestClient` instances (if one does not, stop and report it).
- `:436` `HandleResponse` (`CA1822`): add `static`.

- [ ] **Step 4: Run the tests and the count**

Run: `TEST FullyQualifiedName~SimpleTextFormatterCultureTests|FullyQualifiedName~Darkraise.Tests.Extensions|FullyQualifiedName~Darkraise.Tests.Mailing|FullyQualifiedName~Darkraise.Tests.Telegram|FullyQualifiedName~Darkraise.Tests.Net`
Expected: `Passed!`, 0 failed.

Run: `COUNT Extensions/StringExtensions.cs Helpers/UrlHelper.cs Git/GitRepository.cs Logging/SimpleTextFormatter.cs Mailing/DefaultSmtpClient.cs Net/ProxyProviders/PubProxyProvider.cs Telegram/TelegramBotClient.cs | tail -1`
Expected: `total: 0`.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise/Extensions/StringExtensions.cs src/Darkraise/Helpers/UrlHelper.cs src/Darkraise/Git/GitRepository.cs src/Darkraise/Logging/SimpleTextFormatter.cs src/Darkraise/Mailing/DefaultSmtpClient.cs src/Darkraise/Net/ProxyProviders/PubProxyProvider.cs src/Darkraise/Telegram/TelegramBotClient.cs tests/Darkraise.Tests/Logging/SimpleTextFormatterCultureTests.cs
git add src/Darkraise tests/Darkraise.Tests/Logging/SimpleTextFormatterCultureTests.cs
git commit -m "fix(core): format machine-facing text invariant"
```

Report these lines:
```text
CHANGELOG: Fixed — `SimpleTextFormatter` writes timestamps culture-invariant, so log lines no longer change with the user's locale.
```
```text
CHANGELOG: Fixed — Telegram numeric parameters, proxy ports, SMTP headers and hex strings are formatted culture-invariant, and `StringExtensions` separator lookups, `UrlHelper` and `GitRepository` prefix checks compare ordinally.
```

---

### Task 14: Lane D remaining sweep

**Files:** (lane D, `W` = `FW/.worktrees/cp2-d`)
- Modify: `src/Darkraise/Business/Actions/Business.cs`, `Business/Cqrs/CommandHandler.cs`, `Business/Cqrs/QueryHandler.cs`, `DependencyInjection/ServiceContainer.cs`, `Git/GitWorkingDirectory.cs`, `Jobs/JobTypeResolver.cs`, `Jobs/Storage/IJobStorage.cs`, `Logging/SimpleFileSink.cs`, `Logging/SimpleLogger.cs`, `Mvvm/IConductor.cs`, `Net/Http/RestClient.cs`, `Net/ProxyProviders/ProxyJsonContext.cs`, `Net/ProxyService.cs`, `Net/Routing/RouteTracer.cs`, `RateLimitation/Notion/NotionTrackingDataProvider.cs`, `Settings/ApplicationSettingsRegistration.cs`, `Settings/SettingsOptions.cs`

**Interfaces:**
- Consumes: C1, C3; Task 13.
- Produces: lane D done; the C4 line below.

**Items:** 24

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 1 = 4

46 warnings: `CS1573` 16, `CA2016` 8, `CA1816` 5, `CA1513` 4, `CS1574` 3, `CA1822` 2, `CS8604` 2, `CS8602` 2, `CA1805`, `CA1859`, `CA2250`, `CS0419` 1 each.

- [ ] **Step 1: List the warnings**

Run: `COUNT --except Text/Epub/ Text/Html/ Games/ Text/Ini/ Text/Structured/ > /tmp/cp2-d.txt; tail -14 /tmp/cp2-d.txt`
Expected: `total: 46`.

- [ ] **Step 2: Fix the named sites**

`DependencyInjection/ServiceContainer.cs:203`, `:231` (`ServiceContainer`) and `:568`, `:597` (`ServiceScope`) (`CA1513`):

```diff
-        if (Volatile.Read(ref _disposed) != 0)
-            throw new ObjectDisposedException(nameof(ServiceContainer));
+        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
```

(the same in `ServiceScope`; the exception type is unchanged, its `ObjectName` becomes the full type name).

`Net/ProxyService.cs:45` (`CA2016`, forward): `_pinger.PingAsync(proxy.Host, 1, maxPing)` gets `cancellationToken` as its last argument if `PingAsync` takes one (check its signature with `rg -n "PingAsync\(" src/Darkraise/Net`; the warning says it does). `:124-125` (`CA2250`):

```diff
-        if (cancellationToken.IsCancellationRequested)
-            throw new OperationCanceledException(cancellationToken);
+        cancellationToken.ThrowIfCancellationRequested();
```

`RateLimitation/Notion/NotionTrackingDataProvider.cs:24`, `:25`, `:55`, `:92`, `:101`, `:115`, `:124` (`CA2016`, forward): add the enclosing method's `cancellationToken` as the last argument of each named call (`GetPage`, `GetPageByTitle`, `GetAllPages`, `UpdatePage`). `:63` (`CS8602`; `Title` and `Text` are nullable in the Notion model):

```diff
-            var page = allPages.FirstOrDefault(x => x.Properties["Service Name"].Title.Text.Content == serviceId);
+            var page = allPages.FirstOrDefault(x => x.Properties["Service Name"].Title?.Text?.Content == serviceId);
```

`Net/Routing/RouteTracer.cs:276` (`CS8602`):

```diff
-            if (reply.Status == IPStatus.Success && reply.Address.Equals(_destinationAddress))
+            if (reply.Status == IPStatus.Success && reply.Address?.Equals(_destinationAddress) == true)
```

`Settings/ApplicationSettingsRegistration.cs:75` and `:108` (`CS8604`; `ApplicationSettings` loads or creates its settings in its constructor, `_settings = Load()`). The identical lines at `:37` and `:131` are not flagged; leave them unchanged.

```diff
-        registry.RegisterInstance(typeof(TSettings), appSettings.Settings);
+        // ApplicationSettings loads or creates Settings in its constructor, so it is never null here.
+        registry.RegisterInstance(typeof(TSettings), appSettings.Settings!);
```

Doc comments:
- `Jobs/JobTypeResolver.cs:9` (`CS0419`): `<see cref="Type.GetType"/>` becomes `<see cref="Type.GetType(string)"/>`.
- `Mvvm/IConductor.cs:4` (`CS1574`; a WpfEx type core cannot see): `<see cref="TabControlAssist"/>` becomes `<c>TabControlAssist</c>`.
- `Net/ProxyProviders/ProxyJsonContext.cs:8`: `<see cref="JsonSourceGenerationOptions.PropertyNameCaseInsensitive"/>` becomes `<see cref="System.Text.Json.Serialization.JsonSourceGenerationOptionsAttribute.PropertyNameCaseInsensitive"/>`.
- `Settings/SettingsOptions.cs:24`: `<see cref="JsonSerializerContext"/>` becomes `<see cref="System.Text.Json.Serialization.JsonSerializerContext"/>`.
- `Jobs/Storage/IJobStorage.cs` (`CS1573` 16): each method's doc comment gains `/// <param name="cancellationToken">A token that cancels the operation.</param>` as its last `<param>` line.

- [ ] **Step 3: Apply the recipes to the rest**

`CA1816` (`Business.cs`, `CommandHandler.cs` two classes, `QueryHandler.cs`, `SimpleLogger.cs`), `CA1822` (`GitWorkingDirectory.ScanDirectory`, `EnumerateGitDirectories`), `CA1805` (`SimpleFileSink.AutoFlush`), `CA1859` (`RestClient.cs:264`, the parameter `queryParameters` to the type the warning names) by the Global Constraints recipes. In `SimpleLogger.Dispose`, `GC.SuppressFinalize(this);` goes after the `lock` block, below the early-return guard.

- [ ] **Step 4: Check the lane**

Run: `COUNT --except Text/Epub/ Text/Html/ Games/ Text/Ini/ Text/Structured/ | tail -1`
Expected: `total: 0`.

- [ ] **Step 5: Run the whole core suite**

Run: `TEST`
Expected: `Passed!`, 0 failed.

- [ ] **Step 6: Format and commit**

```bash
csharpier format $(git diff --name-only -- src/Darkraise)
git add src/Darkraise
git commit -m "refactor(core): fix remaining analyzer warnings"
```

Report this line:

```text
CHANGELOG: Fixed — `ProxyService` and the Notion rate-limit provider forward their cancellation token to pings and Notion API calls.
```

---

### Task 15: Merge the lanes and fix fallout

**Files:**
- Modify (only if Step 3 lists warnings): `src/Darkraise/Git/GitConfigFile.cs`, `src/Darkraise/Text/Utils/Extension.cs`, `src/Darkraise/Text/TextServiceFactory.cs`

Work in `FW` on `feat/cross-platform-2`, after all four lanes are done (Lane protocol rule 6). The lane worktrees are idle now, so `tools/test.sh` is allowed again.

**Interfaces:**
- Consumes: C1, C3, C5; the four lane branches.
- Produces: the merged tree with `total: 0`, which Task 16 switches strict.

**Items:** 24

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 1 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Merge the lane branches**

```bash
git status --short
git merge --no-ff -m "chore(core): merge EPUB warning fixes" feat/cross-platform-2-a
git merge --no-ff -m "chore(core): merge HTML warning fixes" feat/cross-platform-2-b
git merge --no-ff -m "chore(core): merge games and INI warning fixes" feat/cross-platform-2-c
git merge --no-ff -m "chore(core): merge remaining warning fixes" feat/cross-platform-2-d
```

Expected: `git status --short` lists no path outside `docs/` (the controller's ledger and register edits under `docs/superpowers/` are git-ignored or committed by the controller and do not block a merge; any other path: stop and report it); every merge succeeds without a conflict (the lanes own disjoint files). On a conflict: `git merge --abort` and stop BLOCKED with the conflicting paths.

- [ ] **Step 2: Count the merged tree**

Run: `bash tools/core-warnings.sh | tail -8`
Expected: `total: 0`, or only lines in the three C5 files.

- [ ] **Step 3: Fix the fallout**

For each line Step 2 listed in a C5 file, apply the Global Constraints nullable rule: the INI and structured-text lookups now return `T?`, and the reading code handles null with `?.`, `??` or `is null`, keeping today's outcome. Rerun `bash tools/core-warnings.sh | tail -1` until it prints `total: 0`. If Step 2 listed a line outside the C5 files, stop BLOCKED with it.

- [ ] **Step 4: Run the core suite**

Run: `bash tools/test.sh --project core`
Expected: the core suite passes, 0 failed.

- [ ] **Step 5: Commit the fallout (only if Step 3 changed a file)**

```bash
csharpier format <the changed files>
git add <the changed files>
git commit -m "fix(core): handle nullable INI lookups"
```

- [ ] **Step 6: Remove the lane worktrees**

```bash
for x in a b c d; do git worktree remove ".worktrees/cp2-$x" && git branch -d "feat/cross-platform-2-$x"; done
git worktree list
```

Expected: `git worktree list` shows only `FW`. `git branch -d` refuses an unmerged branch; if it does, stop and report it.

---

### Task 16: Strict switch, CHANGELOG and acceptance

**Files:**
- Modify: `src/Darkraise/Darkraise.csproj` (the first `PropertyGroup`)
- Modify: `CHANGELOG.md` (`## [Unreleased]`, its `### Changed` and `### Fixed` subsections)

Work in `FW` on `feat/cross-platform-2`.

**Interfaces:**
- Consumes: C1; Task 15's merged tree; `L/changelog-lines.md` (the lanes' C4 lines, collected by the controller).
- Produces: the spec's §6 acceptance evidence, written to `L/acceptance.md`.

**Items:** 24

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Flip the switch**

In `src/Darkraise/Darkraise.csproj` (CRLF; use the Edit tool), below `<WarningsAsErrors>$(WarningsAsErrors);CA1416</WarningsAsErrors>`:

```xml
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AnalysisLevel>latest-recommended</AnalysisLevel>
```

`GenerateDocumentationFile`, `NoWarn CS1591` and `WarningsAsErrors CA1416` stay.

- [ ] **Step 2: Build core strict**

Run: `bash tools/core-warnings.sh | tail -1` — Expected: `total: 0`.
Run: `timeout 900 dotnet build src/Darkraise/Darkraise.csproj --no-incremental --nologo -v q 2>&1 | grep -cE ": (error|warning) "; echo "exit ${PIPESTATUS[0]}"; dotnet build-server shutdown`
Expected: `0` and `exit 0`.

- [ ] **Step 3: Build the solution**

Run: `bash tools/build.sh`
Expected: `errors: 0` and a zero exit. Warnings in other projects (core's new `T?` annotations surfacing in `Darkraise.Win32UI` or samples) are allowed; `Darkraise.Imaging.Editor` builds strict and must have no error.

- [ ] **Step 4: Run both suites**

Start `bash tools/test.sh --project all` as a background Bash task with a 3600000 ms timeout and wait for it with the Monitor tool.
Expected: `Darkraise.Tests` and `Darkraise.Win32UI.Tests` both pass, 0 failed. A failure: stop BLOCKED with the failing tests' output.

- [ ] **Step 5: Check the suppressions and the named tests**

```bash
rg -c "\[SuppressMessage\(" src/Darkraise | awk -F: '{ s += $NF } END { print "SuppressMessage " s }'
rg -c "UnconditionalSuppressMessage" src/Darkraise | awk -F: '{ s += $NF } END { print "Unconditional " s }'
rg -c "#pragma warning disable" src/Darkraise | awk -F: '{ s += $NF } END { print "pragma " s+0 }'
rg -l "OpfReaderVersionTests|OpfReaderMissingElementsTests|HtmlCollectionConcurrencyTests|ModuleInfoCultureTests|JobShutdownWriteTests|SimpleTextFormatterCultureTests|Decrypt_CiphertextWrittenBeforePbkdf2Change_StillDecrypts" tests/Darkraise.Tests | wc -l
```

Expected: `SuppressMessage 5`, `Unconditional 11`, `pragma 0`, `7`.

- [ ] **Step 6: Write the CHANGELOG**

In `CHANGELOG.md` (CRLF, Edit tool), under `## [Unreleased]`:
- At the top of `### Changed`, add:

  ```markdown
  - `Darkraise` (core) builds with `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`, as
    `Darkraise.Imaging` does. Five rules that would force a public rename are off for core
    (`src/Darkraise/.editorconfig`), and `CA1822` checks only non-public members.
  ```

- Then, from `L/changelog-lines.md`, each line that starts `CHANGELOG: Changed — ` becomes one bullet under `### Changed`, and each line that starts `CHANGELOG: Fixed — ` becomes one bullet at the top of `### Fixed`. Drop that prefix, and wrap at about 110 characters with a two-space continuation indent like the entries around them. Merge lines that name the same namespace into one bullet. Every behaviour change of spec §7 must appear: machine-facing output (Tasks 2, 7, 8, 9, 13), forwarded tokens (Tasks 11, 14), the two breaks (Tasks 2, 12), the HTML lock (Task 6), the EPUB reader's empty collections (Task 4), and one line per namespace whose public annotations changed.

- [ ] **Step 7: Record the acceptance and reap**

Write `L/acceptance.md` with the output lines of Steps 2 to 5, each under a heading naming spec §6 items 1 to 5 (item 3 notes that Ubuntu and macOS run on the owner's `feat/**` push).
Run: `dotnet build-server shutdown; pwsh -NoProfile -File tools/orphans.ps1`
Expected: no process this plan started is listed (a process started before the plan, such as the owner's own app, may be).

- [ ] **Step 8: Commit**

```bash
git add src/Darkraise/Darkraise.csproj
git commit -m "chore(core): build core strict"
git add CHANGELOG.md
git commit -m "docs(changelog): record strict core build"
```
