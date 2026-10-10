# Plan inputs for cross-platform spec 2 (core builds strict)

Gathered 2026-10-10 while drafting the plan for
`docs/superpowers/specs/2026-10-10-cross-platform-2-core-warnings-design.md`; the session hit its budget before the
plan file was written. Everything below was verified against the code at `d267a4fa` unless marked otherwise.
Per-file counts after the §3.2 opt-outs: `2026-10-10-cross-platform-2-warning-inventory.txt` (by position: 637; the
script counts whole lines: 638, one position carries two messages). Raw build output:
`.superpowers/run/cp2-core-warn-2026-10-10.txt` (ignored, local only).

## Task breakdown (Rule S compliant; scores files-spec-coupling-risk)

| # | Task | Lane | Score | Implementer |
|---|---|---|---|---|
| 1 | Exemptions (`src/Darkraise/.editorconfig`) and `tools/core-warnings.sh` | serial | 1-0-2-0 = 3 | sonnet-medium |
| 2 | EPUB behaviour fixes: `OpfReader` CA2201, `Misc/Html.cs:73` `ToLowerInvariant()`, `PathExt` x3 and `EpubWriter:316` `StartsWith(..., Ordinal)`, test | A | 1-0-0-1 = 2 | sonnet-low |
| 3 | EPUB format models sweep (`Format/*.cs`, not Readers) | A | 0-2-1-1 = 4 | sonnet-medium |
| 4 | EPUB readers sweep (`Format/Readers/*`) | A | 0-2-1-1 = 4 | sonnet-medium |
| 5 | EPUB package, writer, misc sweep (rest of `Text/Epub`) | A | 0-2-1-1 = 4 | sonnet-medium |
| 6 | HTML collection locks to `System.Threading.Lock` + concurrency test | B | 1-0-0-3 = 4 | sonnet-medium (heavy: risk 3) |
| 7 | HTML sweep (CA1510/1859/1805/1826, CS1574, `LiteralExpression:75` invariant) | B | 0-1-1-1 = 3 | sonnet-medium |
| 8 | ModuleInfo + ModComparator culture + test | C | 1-0-0-1 = 2 | sonnet-low |
| 9 | Games sweep (rest of `Games/**`) | C | 0-1-1-0 = 2 | sonnet-low |
| 10 | INI + Structured sweep (nullable; IniParser/IniFileSerializer culture) | C | 0-2-1-1 = 4 | sonnet-medium |
| 11 | Job cancellation tokens (CA2016 in `Jobs/`, CA1068 `InvokeTyped`) + two tests | D | 1-0-0-2 = 3 | sonnet-medium |
| 12 | `TextEncryptor` Pbkdf2 + CA5350/5351 suppression; CA1001 suppressions (RateLimiter, ApplicationSettings, SettingsStore) + test | D | 1-0-0-1 = 2 | sonnet-low |
| 13 | Lane-D culture sites + SimpleTextFormatter test | D | 1-0-0-1 = 2 | sonnet-low |
| 14 | Remaining lane-D sweep (Notion/Proxy forward, CA2250, CA1816, docs, nullable) | D | 0-2-1-1 = 4 | sonnet-medium |
| 15 | Merge lane branches, re-count merged tree, fix fallout (expected `Git/GitConfigFile.cs` only) | serial | 0-1-2-0 = 3 | sonnet-medium |
| 16 | Switch in `Darkraise.csproj`, CHANGELOG, acceptance (spec §6), process reaping | serial | 1-0-1-1 = 3 | sonnet-medium |

Execution line: `subagent` (`claude --model sonnet --effort high`) by owner ruling 4 (parallel lanes), although only
task 6 is heavy; plan-lint will warn, explain it in Assumptions. Items: every task cites register row 24.

## Lane protocol (a human-directed deviation from "never dispatch implementers in parallel")

- After task 1 commits on `feat/cross-platform-2`, the controller runs, from the primary checkout:
  `git worktree add .worktrees/cp2-<x> -b feat/cross-platform-2-<x>` for x in a b c d (`.worktrees/` is ignored).
  Never the Agent tool's `isolation: worktree`: it starts from the remote default branch, far behind local master.
- Lanes run concurrently, tasks inside a lane in order: A 2-3-4-5, B 6-7, C 8-9-10, D 11-12-13-14. Each implementer
  works only inside its worktree path.
- **Process hazard (verified):** `tools/test.sh:72` kills every `testhost` created since its start whose command line
  names darkraise, and `tools/build.sh`/`test.sh` run `dotnet build-server shutdown`; run concurrently, one lane would
  kill another lane's tests and builds. In lanes: never run `tools/test.sh`, `tools/build.sh` or
  `dotnet build-server shutdown`; every `dotnet build`/`dotnet test` passes `--disable-build-servers` and runs under
  `timeout 900`. Test command: `timeout 900 dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj
  --disable-build-servers --nologo -v q [--filter "FullyQualifiedName~<class>"]`. Task 16 reaps (orphans script,
  build-server shutdown) after every lane is done.
- Lane ownership for the counter: A `Text/Epub/`; B `Text/Html/`; C `Games/ Text/Ini/ Text/Structured/`;
  D `--except Text/Epub/ Text/Html/ Games/ Text/Ini/ Text/Structured/` (D owns the Text root files and `Text/Utils`).
  Baselines after task 1: A 290, B 141, C 110, D 97, total 638.
- Lanes never edit `CHANGELOG.md`, `Darkraise.csproj` or any `.editorconfig`; they may add test files only under
  `tests/Darkraise.Tests/`.

## Task 1 contents

`tools/core-warnings.sh [--except] [prefix ...]`: builds `src/Darkraise/Darkraise.csproj` with `--no-incremental
--disable-build-servers --nologo -v q -p:AnalysisLevel=latest-recommended -p:TreatWarningsAsErrors=false` under
`timeout 900`; on any `: error ` line prints the errors and exits 2; strips the ` [project]` suffix, turns `\` into
`/`, strips everything through `src/Darkraise/`, dedupes whole lines (`awk '!seen[$0]++'`), keeps lines under a prefix
(or not under any, with `--except`; all lines when no prefix), prints them, then `uniq -c` per rule, then
`total: N`; exits 0 when N is 0, else 1. It never kills processes. Header comment in the style of `tools/build.sh`.
Expected right after task 1: `total: 638`, exit 1.

`src/Darkraise/.editorconfig` (no `root = true`), `[*.cs]`, each line preceded by a one-line reason comment:
`dotnet_diagnostic.CA1707.severity = none`, `CA1711`, `CA1716`, `CA1720`, `CA1000` likewise, and
`dotnet_code_quality.CA1822.api_surface = private, internal`.

## Behaviour fixes with exact code

- Culture (all machine-facing, InvariantCulture/Ordinal) except `StringExtensions.Capitalize` (`:285`, person-facing:
  `char.ToUpper(text[0], CultureInfo.CurrentCulture)`, `char.ToLower(x, CultureInfo.CurrentCulture)`). Forms:
  `sb.AppendLine(CultureInfo.InvariantCulture, $"...")` / `Append(CultureInfo.InvariantCulture, $"...")` (ModuleInfo
  47-91, IniFileSerializer 143-198, DefaultSmtpClient 434-455); `x.ToString(CultureInfo.InvariantCulture)`
  (Telegram 236-500, ModComparator 230-231 `?.ToString(CultureInfo.InvariantCulture) ?? ""`, LiteralExpression 75,
  StringExtensions 217 `ToString("x2", CultureInfo.InvariantCulture)`); `int.Parse(p.Port!, CultureInfo.InvariantCulture)`
  (PubProxyProvider 34); `logEvent.Timestamp.ToString(TimestampFormat, CultureInfo.InvariantCulture)`
  (SimpleTextFormatter 46); `IndexOf/LastIndexOf/StartsWith(..., StringComparison.Ordinal)` (StringExtensions 99, 123,
  153, 165, 266; GitRepository 122, 160; UrlHelper 26; IniParser 69, 136, 174; PathExt 22, 37, 50; EpubWriter 316).
- Culture tests use a cloned `de-DE` with `NumberFormat.NegativeSign = "~"` and `DateTimeFormat.TimeSeparator = "."`,
  set on `CultureInfo.CurrentCulture` in try/finally: SimpleTextFormatter with the default format
  `yyyy-MM-dd HH:mm:ss.fff` (red before: `12.34.56`), `new ModuleInfo(path) { Priority = -5, NoNormalResources = -1 }
  .ToString()` contains `Priority=-5` and `NoNormalResources=-1` (red before: `~5`). No tr-TR test: no casing site can
  differ (no defined entity in `Misc/Html.cs` contains `I`; `Capitalize` keeps CurrentCulture). Spec §4.2's tr-TR
  sentence should be dropped when the plan is written.
- CA2016: `CancellationToken.None` at `JobExecutor.cs:151,153` and `JobWorker.cs:79`; forward everywhere else. Tests
  (pass before the fix; mutation check: forwarding the token must turn them red, then revert): (1) executor: a
  `SlowJob` record in Processing, `ExecuteAsync(job, cts.Token)` with `cts.CancelAfter(100ms)`, assert state
  `Enqueued` (FileJobStorage honours tokens: `FileJobStorage.cs:42` `StorageLock.AcquireAsync(..., cancellationToken)`);
  (2) worker: a delegating `IJobStorage` over `FileJobStorage` whose `FetchNextJobAsync` calls the inner one then
  cancels the worker's CTS; `new JobWorker(0, storage, executor, options, null)` (internal, visible to tests),
  `Start(cts.Token)`, `await WaitAsync()`, assert the job is `Enqueued`. With an already-cancelled token
  `JobExecutor.ExecuteAsync`'s first `GetJobAsync` throws inside its `try`, so the shutdown catch re-enqueues.
  Fixture pattern: `tests/Darkraise.Tests/Jobs/Server/JobExecutorTests.cs:103-130`.
- CA1068: move the token last in private `JobExecutor.InvokeTyped` (`:188`) and private `PkgBuilder.BuildDirectoryAsync`
  (`:69`), and their call sites.
- CA2208: `SpanWriter.cs:24` `new ArgumentOutOfRangeException(nameof(value), "Write past end of buffer.")`.
- CA2201: `OpfReader.cs:136` `throw new EpubParseException($"Unsupported EPUB version: {version}.")`; test:
  `Assert.Throws<EpubParseException>(() => OpfReader.Read(XDocument.Parse("<package version=\"4.0\" xmlns=\"http://www.idpf.org/2007/opf\"/>")))`
  (`OpfReader` is internal static, `Read(XDocument)`; the version is validated before metadata is read).
- SYSLIB0060: `TextEncryptor.DeriveKey` returns `Rfc2898DeriveBytes.Pbkdf2(password, salt, Pbkdf2Iterations,
  HashAlgorithmName.SHA256, KeySizeBytes)`. Parity test: `TextEncryptor.Decrypt("Al+gtEjSVzb99MmFd0sOFr5CdXkxJTIF6haKgZYZ6dPSuzy2FCVFWSmr/S2DN3rke7wV29a8bcRBgA==", "test-key-123")`
  equals `"pbkdf2 parity"` (generated 2026-10-10 by today's code via `dotnet run`, decrypts today).
- HTML locks: in the three collections, field `private readonly Lock _lock;`, `_lock = new Lock();`,
  `EnterReadLock`/`EnterWriteLock` to `Enter()`, `ExitReadLock`/`ExitWriteLock` to `Exit()` (every use is the
  `Enter; try { } finally { Exit; }` shape; no TryEnter, upgradeable or recursion). Update the class comment
  "thread-safe via an internal reader-writer lock" (`HtmlChildNodeList.cs:10` and the others). Test: 8 parallel
  workers each `Append` 200 fresh `doc.CreateElement("span")` to one `new HtmlChildNodeList(parent)` while reading
  `Count` and enumerating; assert `Count == 1600`.

## Nullable sweep rule for tasks 3-5, 10, 14

Spec §4.5. A member the reader can leave unset (an optional XML attribute or element: `(string)elem.Attribute(x)` is
`string?`) becomes `T?`; collections always filled get `= []`; a value always set in the constructor is set there;
`!`/`= null!` only for a real invariant with a one-line comment; readers of the new `T?` use `?.`, `??` or `is null`;
no new argument validation or throw; no `required`. `EpubWriter`: `new XAttribute(name, null)` throws, so a nullable
value is written only when not null. Round-trip coverage: `tests/Darkraise.Tests/Text/Epub/EpubPackageTests.cs`.
