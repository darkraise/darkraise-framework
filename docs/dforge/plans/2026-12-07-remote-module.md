# Remote module: root contracts and guard tests Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Compile the Remote module's shared root contracts (`ITerminalChannel`, `TerminalSize`, `TerminalExit`, `RemoteEndpoint`, six exception types) with their tests, NativeAOT check and README, and make the module's architecture rules RG1 to RG8 fail a test from those first types on.

**Architecture:** The contracts are plain portable types in `src/Darkraise/Remote` (namespace `Darkraise.Remote`), each public type documented and marked `[Experimental("DRREMOTE001")]`. The guard tests live in `tests/Darkraise.Tests/Remote/Guards` and reuse the data module's `GuardScanner`: the scanner takes its experimental id, reported rule names, layer table and two new rule kinds from `GuardRules` properties whose defaults are the data module's values, so the data guard tests stay green with no edit. RG7 (source namespaces) and RG8 (fuzz targets) are pure functions with their own tests.

**Tech Stack:** .NET 10 (BCL only in `Darkraise`), NativeAOT, `Darkraise.Testing` (`tests/Darkraise.Core.Tests`), xUnit v3 (`tests/Darkraise.Tests`), reflection over metadata and IL (`IlTypeReferences`), GitHub Actions (`ubuntu-24.04`, `windows-latest`, `macos-latest`).

**Spec:** docs/dforge/specs/2026-12-07-remote-module-design.md

**Execution:** inline — `claude --model opus --effort high` — Tasks 3 and 5 score 7 (they change the scanner the data module's guards run on)

**Parallelism:** sequential — inline execution

**Task check:** `tools/test.sh --project core --timeout 1800 'Darkraise.Tests.Remote.|Darkraise.Tests.Data.Guards.|Darkraise.Tests.Aot.ModuleGuardTests|Darkraise.Tests.Aot.AotWorkflowTests|Darkraise.Tests.Aot.CheckRegistryTests'` — the owner's rule (spec §4.13, `CLAUDE.md` §CI): each task is verified by a filtered core run on the dev host; no gate has `Tier: task` and no `suites.tsv` row exists

**Integration check:** `tools/test.sh --project core --timeout 3600`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, ubuntu-24.04-arm, Windows Git Bash, macOS — local: `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2`; `dotnet build tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -m:2` — uncovered: macOS

**Worktree setup:** none — the plan works in place in `D:/Repositories/Personal/darkraise-framework-remote` on `feat/remote`

**Plan review:** 2026-12-08 — dforge:judge-opus — executability 14 / coherence 17 / coverage 17 / assumptions 15 (round 1)

## Global Constraints

- Everything portable is in `src/Darkraise/Remote`, inside `Darkraise.csproj`: no package reference, no native import, no new `src` project (R1, gate 2). No protocol, parser or cryptography code, no `RemoteLimits`, no secret type (spec §2).
- No type built from a runtime `Type`, no reflection invoke, no trim or AOT suppression in the module (R2).
- Every public type of the module carries `[Experimental("DRREMOTE001")]` and every public member is documented with XML comments (R3); internal types of the module carry the attribute too, as the data module's do, so the module references its own types without a diagnostic.
- The root namespace references nothing else in the module and nothing else in core but `Darkraise.Logging` (spec §4.1).
- Under `tests/Darkraise.Tests/Data` only `Guards/GuardScanner.cs`, `Guards/LayerTable.cs`, `Guards/GuardRules.cs` and `Guards/GuardFixtures.cs` may change (decision 10, A9). No `*Tests.cs` or `*.acceptance.cs` file there changes, and no file under `src/Darkraise/Data`.
- `GuardRules` keeps its six positional parameters in their order: two acceptance files and `GuardFixtures.cs` construct it positionally. Every new value is an init-only property whose default is the data module's value.
- The Remote fixtures live under `Darkraise.Tests.Remote.Guards.Fixtures`, never under `Darkraise.Tests.Data.Guards.Fixtures`, whose list of roots a data test pins.
- The three allow lists of RG2, RG3 and RG6 start empty; RG1 has no allow list.
- The dev host is Windows (Git Bash): run `tools/test.sh` and `tools/build.sh` as they are (they shut the build server down); `systemd-run` does not exist here. Give every build and test command an explicit timeout. Kill only processes you started (`pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"`).
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Commits: `<type>(<scope>): <subject>`, subject ≤ 50 chars, imperative, no attribution; local only. `docs/dforge` is git-ignored, so its files are staged with `git add -f`.
- Pushes: no task pushes. The branch is pushed for CI once, after the last task, by the gates step (`ALLOW_PUSH=1 git push origin feat/remote`, spec §4.13 and `CLAUDE.md`'s standing rule); never `master`, never a tag. A10 is read from that push run.
- Do not switch or cut a branch in the base checkout `D:/Repositories/Personal/darkraise-framework`, and do not delete unfamiliar untracked files (its `dev/null/` folder included).
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

Spec sections are cited as §n.

- **C1 Root contracts** (`src/Darkraise/Remote`, namespace `Darkraise.Remote`, one type per file, each `[Experimental("DRREMOTE001")]`), with exactly these public members:
  - `public interface ITerminalChannel : IAsyncDisposable`: `ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)`; `ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)`; `ValueTask ResizeAsync(TerminalSize size, CancellationToken cancellationToken = default)`; `ValueTask<bool> SendBreakAsync(TimeSpan duration, CancellationToken cancellationToken = default)`; `Task<TerminalExit> Completion { get; }`.
  - `public readonly record struct TerminalSize(int Columns, int Rows, int PixelWidth = 0, int PixelHeight = 0)`.
  - `public readonly record struct TerminalExit(int? ExitCode = null, string? Signal = null)`.
  - `public sealed record RemoteEndpoint(string Host, int Port)`: `Host` and `Port` are get-only (no `init`), so `with` cannot bypass validation. The constructor throws `ArgumentNullException` for a null host, `ArgumentException` for an empty host and `ArgumentOutOfRangeException` for a port below 1 or above 65535. `ToString()` is `host:port`, with the host in square brackets when it parses as an IPv6 address (`[::1]:22`).
  - `public class RemoteException : Exception`: `public RemoteException(string message, bool isTransient, RemoteEndpoint? endpoint = null, Exception? innerException = null)`; `public bool IsTransient { get; }`; `public RemoteEndpoint? Endpoint { get; }`.
  - `public class RemoteConnectionException : RemoteException` with the same public constructor shape (`message, isTransient, endpoint, innerException`).
  - `public class RemoteProtocolException`, `RemoteHostKeyException`, `RemoteAuthenticationException`, `RemoteTimeoutException`, each `: RemoteException`, each with one `internal` constructor `(string message, RemoteEndpoint? endpoint = null, Exception? innerException = null)`; `IsTransient` is `false` for the first three and `true` for `RemoteTimeoutException`.
- **C2 Diagnostic id** `DRREMOTE001`. A test project that names a Remote type adds it to `NoWarn`: `tests/Darkraise.Core.Tests` (Task 1), `tests/Darkraise.AotTests` (Task 2), `tests/Darkraise.Tests` (Task 7).
- **C3 NativeAOT checks** (`tests/Darkraise.AotTests/Modules/RemoteChecks.cs`, `internal static class RemoteChecks` with `Register(List<Check>)`): two checks under module `Remote`, named `RemoteEndpoint validates and formats` and `Exception family keeps its members`. `CheckRegistry.All.Count` becomes 105, and the four `--minimum-expected-checks 103` in `.github/workflows/portable-tests.yml` and `.github/workflows/ci.yml` become `105`.
- **C4 Scanner seams** (`tests/Darkraise.Tests/Data/Guards`, Task 3):
  - `GuardRules` init-only properties: `string ExperimentalId` (default `"DRDATA001"`); `IReadOnlyDictionary<string, string> RuleNames` (default empty; the scanner reports `RuleNames[id]` when the key exists, else its own id); `ILayerTable Layers` (default `LayerTable.Data`).
  - `internal interface ILayerTable` in `LayerTable.cs`: `bool Allows(GuardRules rules, Type source, Type target)`; `bool AllowsName(GuardRules rules, Type source, string typeName)`. `LayerTable.Data` is the instance that answers with the data module's table (the existing static `LayerTable.Allows` and `AllowsName`, which stay). `LayerTable.IsCompilerOwn(GuardRules rules, Type target)` becomes `internal`.
  - The scanner's own rule ids stay `G1` (runtime generation, Emit), `G2` (compile), `G3` (invoke), `G4` (suppression), `G5` (layer), `G6` (public surface) and gain `G9` (framework type, Task 5).
  - `GuardScanner.Scanned(Assembly assembly, GuardRules rules) : IReadOnlyList<string>`: the distinct full names, sorted ordinally, of the outermost types under `rules.Root` that `Scan` reads; `Scan` iterates the same selection.
- **C5 Surface rule values** (`GuardRules`, Task 5): `IReadOnlyList<string> NoPublicTypeNamespaces` (default empty; namespaces relative to `Root`; a public top-level type in one, or in a sub-namespace of one, is reported as `new GuardViolation(<G6's name>, <type full name>, "", "namespace", <the type's namespace>)`); `IReadOnlyList<string> ForbiddenFrameworkTypes` (default empty; full type names; a referenced type breaks the rule when it or one of its base types is named); `IReadOnlyList<string> ForbiddenFrameworkNamespaces` (default empty; a referenced type whose namespace is one of them, or under one, breaks the rule); `IReadOnlyDictionary<string, string> FrameworkAllowed` (default empty; key `"<owner full name> -> <referenced type full name>"`, value the reason). A breach is `new GuardViolation(<G9's name>, <owner>, <member>, <position>, <referenced type full name>)`, in every position `Reference` reports.
- **C6 Remote rules** (`tests/Darkraise.Tests/Remote/Guards/RemoteGuardRules.cs`, namespace `Darkraise.Tests.Remote.Guards`, `internal static class RemoteGuardRules`):
  - `const string FixtureRoot = "Darkraise.Tests.Remote.Guards.Fixtures"`.
  - `static IReadOnlyDictionary<string, string> Names`: `G1`→`RG1`, `G2`→`RG1`, `G3`→`RG2`, `G4`→`RG3`, `G5`→`RG4`, `G6`→`RG5`, `G9`→`RG6`.
  - `static GuardRules Production`: root `Darkraise.Remote`, logging `Darkraise.Logging`, dependency injection `Darkraise.DependencyInjection` (the Remote table never reads it), the three allow lists empty, `ExperimentalId = "DRREMOTE001"`, `RuleNames = Names`, `Layers = RemoteLayerTable.Instance`; from Task 5 also `NoPublicTypeNamespaces = ["Cryptography"]`, `ForbiddenFrameworkTypes` = `System.Security.Cryptography.DSA`, `.MD5`, `.HMACMD5`, `.TripleDES`, `.DES`, `.RC2`, `ForbiddenFrameworkNamespaces = ["System.IO.Compression"]`, `FrameworkAllowed` empty.
  - `static GuardRules Fixture(string root)`: `Production` with root `FixtureRoot + "." + root` and logging `FixtureRoot + ".Core.Logging"`.
  - `RemoteLayerTable` (`RemoteLayerTable.cs`, `internal sealed class RemoteLayerTable : ILayerTable`, `static RemoteLayerTable Instance`): rows relative to the root, a namespace taking the row with the longest prefix on a dot boundary and the root row otherwise; the rows and what each may reference are §4.1's table, copied in the Layer rows list below. A target in another assembly, or a compiler-own type (`LayerTable.IsCompilerOwn`), is never a layer reference. A target in the same assembly outside the root is allowed only when it is under `rules.Logging` and the source row is not `Cryptography`. `AllowsName(rules, source, typeName)` answers the same question for a type named by a string, as the data table's `LayerTable.AllowsName` does: a string that does not start with `rules.Root + "."` names nothing and is allowed; otherwise its namespace is the text before its last dot, and the answer is the row rule for that namespace.
- **Layer rows** (§4.1; row → rows it may reference besides itself): root `""` → none; `Cryptography` → none; `Connections` → root; `Ssh.Transport` → root, `Cryptography`, `Connections`, `Ssh.Keys`; `Ssh.Keys` → root, `Cryptography`; `Ssh.KnownHosts` → root, `Ssh.Keys`; `Ssh.Agent` → root, `Ssh.Keys`; `Ssh.Authentication` → root, `Ssh.Transport`, `Ssh.Keys`, `Ssh.Agent`; `Ssh.Channels` → root, `Ssh.Transport`; `Ssh.Forwarding` → root, `Ssh.Channels`, `Connections`; `Ssh.Configuration` → root; `Ssh` → `Ssh.Transport`, `Ssh.Keys`, `Ssh.KnownHosts`, `Ssh.Agent`, `Ssh.Authentication`, `Ssh.Channels`, `Ssh.Forwarding`, `Ssh.Configuration`, root, `Connections`; `Sftp` → root, `Ssh`; `Telnet` → root, `Connections`. A row does not inherit what the rows it lists may reference.
- **C7 Source rules** (Task 6, `tests/Darkraise.Tests/Remote/Guards`):
  - `internal static class RemoteNamespaceRule`: `static string? Fault(string text)` returns `declares no namespace`, `declares <n> namespaces`, `declares a block-scoped namespace <name>`, `declares namespace <name>, outside Darkraise.Remote`, or null; `static IReadOnlyList<string> Faults(string folder)` returns `"<relative path with />: <fault>"` for every `.cs` file below the folder outside `bin` and `obj`, sorted ordinally by path.
  - `internal static class RemoteFuzzRule`: `static readonly string[] ParsingNamespaces` = `Connections`, `Ssh.Transport`, `Ssh.Keys`, `Ssh.KnownHosts`, `Ssh.Agent`, `Ssh.Authentication`, `Ssh.Channels`, `Ssh.Forwarding`, `Ssh.Configuration`, `Sftp`, `Telnet`; `static string Prefix(string parsingNamespace)` = `remote-` + the name in lower case with dots as hyphens + `-`; `static IReadOnlyList<string> Missing(IEnumerable<string> namespaces, IEnumerable<string> targetIds, IEnumerable<string> assetIds)` returns, sorted ordinally, `"Darkraise.Remote.<ns>: no fuzz target whose id starts with <prefix>"` for a parsing namespace that holds a type (a listed namespace equal to it or under it) and has no target id with its prefix, and `"Darkraise.Remote.<ns>: target <id> has no asset fuzz.<id>"` for each of its targets without that asset id.
- **C8 README sample** (Task 7): `src/Darkraise/Remote/README.md` has a section `## Reading a terminal channel` whose first code block equals, line by line after trimming, the lines between `// README:terminal-read` and `// README:end` in `tests/Darkraise.Tests/Remote/TerminalChannelSample.cs`.

## Assumptions (evidence)

- `src/Darkraise/Remote` and `tests/Darkraise.Tests/Remote` do not exist — unverified, Task 1 verifies it (`ls` both before creating).
- `GuardRules` is constructed positionally with six arguments in `tests/Darkraise.Tests/Data/Guards/data-architecture.acceptance.cs` (`Rules`, `a1_…`), `tests/Darkraise.Tests/Data/Model/data-entity-model.acceptance.cs` (`A20_…`) and `tests/Darkraise.Tests/Data/Guards/GuardFixtures.cs` (`Rules`), and through `with` in `data-linq-queries.acceptance.cs` (`a34_g2_g3_g4_…`) and `MemberRuleTests.cs`; `data-context-saving.acceptance.cs` (`a25_the_production_…`) scans with `GuardRules.Production` (read 2026-12-07), which is why C4 and C5 are init-only properties with defaults.
- `GuardScanner.Marking` compares against the constant `ExperimentalId = "DRDATA001"`, `TypeScan.Reference` and `Argument` call the static `LayerTable.Allows`/`AllowsName`, and `LayerTable.Allows` returns true for any target in another assembly (`GuardScanner.cs`, `LayerTable.cs`, read 2026-12-07): the scanner judges no framework type today, so RG6 is a new branch in `Reference`.
- `ModuleGuard.Folders` lists a folder only when an `.editorconfig` above it sets `dotnet_diagnostic.CS1591.severity = error` and the folder holds a `.cs` file, and `ModuleGuard.Problems` reports it unless a check's module equals it (`tests/Darkraise.Tests/Aot/ModuleGuard.cs`, read 2026-12-07). Task 1 therefore adds the types without the `.editorconfig`, and Task 2 adds the `.editorconfig` and the check in one commit.
- `AotWorkflowTests.Every_leg_expects_every_registered_check` requires every `--minimum-expected-checks` in both workflows to equal `CheckRegistry.All.Count`; it is 103 in four places (`portable-tests.yml` twice, `ci.yml` twice; `grep`, 2026-12-07).
- `Darkraise.csproj` grants internals to `Darkraise.Tests`, `darkraise-aot` and `darkraise-core-tests` (read 2026-12-07), so tests and the check construct the four exception types whose constructors are internal. §4.8 names public constructors for `RemoteException` and `RemoteConnectionException` only ("public because the Windows half throws them too"); the other four are internal until an epic needs them outside core.
- An `[Experimental]` diagnostic is not reported inside a declaration that carries the attribute; the data module marks internal types too (`src/Darkraise/Data/SetDiscovery.cs`), and `Darkraise.csproj` has no `NoWarn` for `DRDATA001`.
- `Darkraise.Testing`'s `Assert` has `Throws<T>` (exact type), `ThrowsAny<T>`, `ThrowsAsync<T>` and `ThrowsAnyAsync<T>` (`src/Darkraise.Testing`, `grep`, 2026-12-07).
- `tools/test.sh --project core '<a|b>'` runs both core hosts with the filter text, each alternative matched against the fully qualified name; a host where nothing matches does not fail the run, and `core: no match` is printed only when neither host matches (`tools/test.sh`, `run_core`, read 2026-12-08).
- The data module's fuzz guard and `FuzzTargets.All` hold no id starting with `remote-`, and the verification register no `fuzz.remote-` asset (`tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTargets.cs`, `tests/assets/verification/register.json`, read 2026-12-07), so RG8 over the real lists reports nothing while no parsing namespace holds a type.
- RG6 matches a subclass of every listed type, not of `DSA` alone: `TripleDESCryptoServiceProvider` is the algorithm the list names. The spec's A6 asks for the `DSA` subclass case only.
- `System.Security.Cryptography.DSAOpenSsl` exists as a type on every platform the core suite runs on — unverified, Task 5 verifies it on this host (`typeof(DSA).Assembly.GetType("System.Security.Cryptography.DSAOpenSsl")` is not null); the push run verifies Linux and the macOS dispatch is not run by this epic (decision 9). If the type is missing, the fixture uses `DSACryptoServiceProvider`, and the test's expected target for `UsesDsaSubclass` is that type's full name.
- C1's `RemoteEndpoint` has get-only `Host` and `Port` where §4.3 shows the positional record `RemoteEndpoint(string Host, int Port)`, whose generated properties have `init`: with `init`, `endpoint with { Port = 0 }` would build an endpoint the constructor rejects. The constructor, `Deconstruct`, equality and `ToString` are as §4.3 says, and `ArgumentNullException` and `ArgumentOutOfRangeException` are the `ArgumentException` it names. A planning decision the plan review noted (2026-12-08), reported to the owner at the finish.
- C3 registers two checks under `Remote` where §4.12 says one: one per acceptance statement (A13, A14), so a native failure names the contract that broke. A16 is met by the pair, and the count pins move to 105 together.
- The layer fixtures give 15 sources and 17 ids; by the Layer rows list 182 of the 240 calls are forbidden (root 15, `Cryptography` 16, `Connections` 14, `Ssh.Transport` 10, `Ssh.Transport.Kex` 10, `Ssh.Keys` 13, `Ssh.KnownHosts` 13, `Ssh.Agent` 13, `Ssh.Authentication` 10, `Ssh.Channels` 12, `Ssh.Forwarding` 12, `Ssh.Configuration` 14, `Ssh` 4, `Sftp` 13, `Telnet` 13).
- The Integration check runs core only: this epic adds a namespace to core and tests to the two core hosts, and Win32UI and the editor reference none of it (decision 9).
- Git LFS objects are present in this worktree (`git lfs ls-files` marks them `*`, 2026-12-07), so the full core run includes the corpus tests.

## Task index

1. Root contracts and their tests
2. Documentation rule and the NativeAOT check
3. The scanner takes its module values from its rules
4. The Remote layer table (RG4)
5. Member and surface rules (RG1 to RG3, RG5, RG6)
6. Production scan, namespace rule and fuzz rule (A1, RG7, RG8)
7. README, its sample and CLAUDE.md

---

### Task 1: Root contracts and their tests

**Files:**
- Create: `src/Darkraise/Remote/ITerminalChannel.cs`, `TerminalSize.cs`, `TerminalExit.cs`, `RemoteEndpoint.cs`, `RemoteException.cs`, `RemoteConnectionException.cs`, `RemoteProtocolException.cs`, `RemoteHostKeyException.cs`, `RemoteAuthenticationException.cs`, `RemoteTimeoutException.cs` (all in `src/Darkraise/Remote/`)
- Modify: `tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj` (`NoWarn`)
- Test: `tests/Darkraise.Core.Tests/Remote/RemoteEndpointTests.cs`, `tests/Darkraise.Core.Tests/Remote/RemoteExceptionTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: C1, C2.

**Items:** 1
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

Both files are in namespace `Darkraise.Tests.Remote`, on `Darkraise.Testing`.

- `tests/Darkraise.Core.Tests/Remote/RemoteEndpointTests.cs::Constructor_RejectsAnEmptyHostAndAPortOutsideTheRange` (unit): `new RemoteEndpoint("", 22)` throws `ArgumentException` (`Assert.Throws`, exact type), `new RemoteEndpoint(null!, 22)` throws `ArgumentNullException`, `new RemoteEndpoint("example.org", 0)` and `new RemoteEndpoint("example.org", 65536)` throw `ArgumentOutOfRangeException`, and ports 1 and 65535 construct endpoints whose `Host` is `example.org` and whose `Port` is the value given; fails today because `RemoteEndpoint` does not exist.
- `RemoteEndpointTests.cs::ToString_PutsAnIpv6LiteralInBrackets` (unit): `new RemoteEndpoint("example.org", 22).ToString()` is `example.org:22`, `new RemoteEndpoint("192.0.2.1", 22).ToString()` is `192.0.2.1:22` and `new RemoteEndpoint("::1", 22).ToString()` is `[::1]:22`; fails today because the type does not exist.
- `RemoteEndpointTests.cs::Endpoints_WithTheSameHostAndPortAreEqual` (unit): two `new RemoteEndpoint("example.org", 22)` are equal and have the same hash code, and differ from `new RemoteEndpoint("example.org", 23)` and from `new RemoteEndpoint("example.net", 22)`; fails today because the type does not exist.
- `tests/Darkraise.Core.Tests/Remote/RemoteExceptionTests.cs::EveryDerivedType_IsARemoteExceptionAndKeepsItsMembers` (unit, one row per derived type): each of `RemoteConnectionException`, `RemoteProtocolException`, `RemoteHostKeyException`, `RemoteAuthenticationException` and `RemoteTimeoutException`, built with the message `m`, the endpoint `new RemoteEndpoint("example.org", 22)` and an inner `InvalidOperationException`, is assignable to `RemoteException`, has `Message == "m"`, `Endpoint` equal to that endpoint and `InnerException` the same instance; built without endpoint and inner exception, both are null; fails today because the types do not exist.
- `RemoteExceptionTests.cs::IsTransient_IsFixedByTheTypeOrGivenToTheConstructor` (unit): `IsTransient` is `false` for the protocol, host key and authentication types and `true` for the timeout type; for `RemoteException` and `RemoteConnectionException` it is `true` when the constructor was given `true` and `false` when given `false`; fails today because the types do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `ls src/Darkraise/Remote tests/Darkraise.Tests/Remote; tools/build.sh tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj`
Expected: both `ls` paths are missing, and the build FAILS with CS0246 for `RemoteEndpoint`.

- [ ] **Step 3: Implement**

1. The ten types of C1, one per file, file-scoped namespace `Darkraise.Remote`, each with `[Experimental("DRREMOTE001")]` and XML documentation on the type and every public member. The interface's documentation carries §4.3's three rules: `ReadAsync` returns 0 only at an orderly end of output; output received before a failure is returned first and then `ReadAsync` throws the `RemoteException` that `Completion` faults with, on that call and every later one; output stays readable after `Completion` has completed. `SendBreakAsync` returns false when the endpoint has no break.
2. `RemoteEndpoint`: a positional record whose two properties are declared explicitly as get-only and initialised from validated parameters, so the generated `Deconstruct` and equality stay and `with` cannot set them; `ToString` overridden as C1 says, using `IPAddress.TryParse` and `AddressFamily.InterNetworkV6`.
3. The exception family as C1 says. No serialization constructor, no parameterless constructor.
4. `tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj`: add `DRREMOTE001` to `NoWarn`, and name it in the comment above the property.
5. No `.editorconfig` in the folder yet (Task 2 adds it with the check `ModuleGuardTests` then demands).

- [ ] **Step 4: Run test to verify it passes**

Run: `csharpier format src/Darkraise/Remote tests/Darkraise.Core.Tests/Remote && tools/test.sh --project core --timeout 1800 'Darkraise.Tests.Remote.'`
Expected: PASS on `darkraise-core-tests` and the suite ends `core: passed`; the xUnit host matches nothing, which does not fail the run. The core build has zero warnings.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Remote tests/Darkraise.Core.Tests/Remote tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj
git commit -m "feat(remote): add the root contracts"
```

### Task 2: Documentation rule and the NativeAOT check

**Files:**
- Create: `src/Darkraise/Remote/.editorconfig`
- Create: `tests/Darkraise.AotTests/Modules/RemoteChecks.cs`
- Modify: `tests/Darkraise.AotTests/CheckRegistry.cs` (`Build`), `tests/Darkraise.AotTests/Darkraise.AotTests.csproj` (`NoWarn`)
- Modify: `.github/workflows/portable-tests.yml`, `.github/workflows/ci.yml` (`--minimum-expected-checks`)
- Test: `tests/Darkraise.Tests/Aot/ModuleGuardTests.cs`, `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs`

**Interfaces:**
- Consumes: C1, C2.
- Produces: C3.

**Items:** 1
**Depends on:** Task 1
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Aot/ModuleGuardTests.cs::Every_module_folder_has_a_check`**

- `tests/Darkraise.Tests/Aot/ModuleGuardTests.cs::Every_module_folder_has_a_check` (integration): the `expected` folder list gains `Remote`, so the test asserts that `ModuleGuard.Folders(src/Darkraise)` contains `Remote` (the folder's `.editorconfig` makes CS1591 an error, read with the rule `ModuleGuard` applies, A12) and that `ModuleGuard.Problems` is empty with the unchanged allow list (a check covers `Remote`, no allow-list entry, A16); fails today because `src/Darkraise/Remote` has no `.editorconfig`, so `Remote` is not among the folders.
- `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs::The_module_checks_exist` (integration): `RequiredModules` gains `Remote`; fails today because no check has that module. The existing `Every_check_passes_under_the_jit` then runs both new checks, and the existing `AotWorkflowTests::Every_leg_expects_every_registered_check` fails until the four workflow numbers are 105.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 1800 'Darkraise.Tests.Aot.ModuleGuardTests|Darkraise.Tests.Aot.CheckRegistryTests'`
Expected: FAIL: `Every_module_folder_has_a_check` (no `Remote` among the folders) and `The_module_checks_exist`.

- [ ] **Step 3: Implement**

1. `src/Darkraise/Remote/.editorconfig`, the two lines of `src/Darkraise/Data/.editorconfig`:

   ```ini
   [*.cs]
   dotnet_diagnostic.CS1591.severity = error
   ```

2. `RemoteChecks` as C3 names it. `RemoteEndpoint validates and formats` requires what A13 states: an empty host and ports 0 and 65536 throw an `ArgumentException` (or a subclass), ports 1 and 65535 are accepted, `ToString` gives `example.org:22` and `[::1]:22`, and two endpoints with the same host and port are equal. `Exception family keeps its members` constructs all six types and requires what A14 states: each derived type is a `RemoteException` and keeps its message, inner exception and endpoint; `IsTransient` is false for protocol, host key and authentication, true for timeout, and what the constructor was given for the other two. Each failed requirement goes through `CheckContext.Require` with a message that names the value read.
3. `CheckRegistry.Build` calls `RemoteChecks.Register(checks)` after `JobsChecks`.
4. `Darkraise.AotTests.csproj`: `<NoWarn>$(NoWarn);DRREMOTE001</NoWarn>`.
5. Replace `--minimum-expected-checks 103` with `--minimum-expected-checks 105` in the two places of each workflow file.
6. A member of Task 1 left undocumented now fails the core build with CS1591: document it.

- [ ] **Step 4: Run test to verify it passes**

Run: `csharpier format tests/Darkraise.AotTests/Modules/RemoteChecks.cs tests/Darkraise.AotTests/CheckRegistry.cs tests/Darkraise.Tests/Aot/ModuleGuardTests.cs tests/Darkraise.Tests/Aot/CheckRegistryTests.cs && tools/test.sh --project core --timeout 1800 'Darkraise.Tests.Remote.|Darkraise.Tests.Aot.ModuleGuardTests|Darkraise.Tests.Aot.AotWorkflowTests|Darkraise.Tests.Aot.CheckRegistryTests'`
Expected: PASS, including the two `Every_check_passes_under_the_jit` rows for `Remote`; `grep -c "minimum-expected-checks 105" .github/workflows/portable-tests.yml .github/workflows/ci.yml` prints 2 for each file.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Remote/.editorconfig tests/Darkraise.AotTests tests/Darkraise.Tests/Aot/ModuleGuardTests.cs tests/Darkraise.Tests/Aot/CheckRegistryTests.cs .github/workflows/portable-tests.yml .github/workflows/ci.yml
git commit -m "test(remote): check the root contracts natively"
```

### Task 3: The scanner takes its module values from its rules

**Files:**
- Modify: `tests/Darkraise.Tests/Data/Guards/GuardRules.cs`, `tests/Darkraise.Tests/Data/Guards/GuardScanner.cs`, `tests/Darkraise.Tests/Data/Guards/LayerTable.cs`
- Test: `tests/Darkraise.Tests/Remote/Guards/ScannerSeamTests.cs`

**Interfaces:**
- Consumes: nothing from an earlier task.
- Produces: C4.

**Items:** 1
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

`ScannerSeamTests` (namespace `Darkraise.Tests.Remote.Guards`, xUnit) scans the data module's existing fixtures through `GuardFixtures.Assembly` and `GuardFixtures.Rules(...)`, read and not edited.

- `tests/Darkraise.Tests/Remote/Guards/ScannerSeamTests.cs::RuleNames_RenameWhatTheScanReports` (unit): a scan of `GuardFixtures.Rules("Members") with { RuleNames = { G1→X1, G2→X1, G3→X2, G4→X3 } }` reports 17 violations whose rules are exactly 7 `X1`, 9 `X2` and 1 `X3`, and the same scan without `RuleNames` still reports `G1` to `G4`; fails today because `GuardRules` has no `RuleNames`.
- `ScannerSeamTests.cs::ExperimentalId_ComesFromTheRules` (unit): a scan of `GuardFixtures.Rules("Experimental") with { ExperimentalId = "OTHER001" }` does not report `…Experimental.WrongId`, reports `…Experimental.Unmarked` with an empty target, and reports every public fixture type marked `DRDATA001` with the target `DRDATA001`; fails today because the id is a constant.
- `ScannerSeamTests.cs::Layers_AnswerComesFromTheRules` (unit): a scan of `GuardFixtures.Rules("Layers") with { Layers = <an in-test ILayerTable that allows everything> }` reports no `G5` violation, where the default rules report 138 at the `.Calls` types; fails today because `GuardRules` has no `Layers`.
- `ScannerSeamTests.cs::Scanned_ListsTheOutermostTypesUnderTheRoot` (unit): `GuardScanner.Scanned(GuardFixtures.Assembly, GuardFixtures.Rules("Experimental"))` is sorted, contains `Darkraise.Tests.Data.Guards.Fixtures.Experimental.Unmarked`, and every name starts with that root and contains no `+`; fails today because `Scanned` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/build.sh tests/Darkraise.Tests/Darkraise.Tests.csproj`
Expected: FAIL with CS0117 or CS1061 for `RuleNames`, `ExperimentalId`, `Layers` and `Scanned`.

- [ ] **Step 3: Implement**

1. `GuardRules.cs`: the three init-only properties of C4 in the record's body, with the defaults C4 names; `Production` is unchanged. Update the file's leading comment to say what the new values are.
2. `LayerTable.cs`: declare `ILayerTable`; add `LayerTable.Data`, a private nested implementation that forwards to the existing static `Allows` and `AllowsName`; make `IsCompilerOwn` internal. The data table's rows and rules do not change.
3. `GuardScanner.cs`: remove the `ExperimentalId` constant and compare `Marking` against `rules.ExperimentalId`; call `rules.Layers.Allows` and `rules.Layers.AllowsName` where `LayerTable.Allows` and `LayerTable.AllowsName` are called; pass every rule id through one private helper that applies `rules.RuleNames` at the point a `GuardViolation` is created (the type scan and the global suppressions; `AssemblyReferences` keeps `G7`, it takes no rules); extract the type selection of `Scan` into `Scanned` as C4 says and have `Scan` use the same selection.
4. No other file under `tests/Darkraise.Tests/Data` changes.

- [ ] **Step 4: Run test to verify it passes**

Run: `csharpier format tests/Darkraise.Tests/Data/Guards/GuardRules.cs tests/Darkraise.Tests/Data/Guards/GuardScanner.cs tests/Darkraise.Tests/Data/Guards/LayerTable.cs tests/Darkraise.Tests/Remote/Guards && tools/test.sh --project core --timeout 1800 'Darkraise.Tests.Remote.|Darkraise.Tests.Data.Guards.|a25_the_production|a34_g2_g3_g4|A20_the_guard_rules' && git diff --name-only "$(git merge-base master HEAD)" -- tests/Darkraise.Tests/Data src/Darkraise/Data`
Expected: PASS, the data guard tests and the three scanner consumers outside that namespace included (`a25_the_production_allow_lists_are_those_of_the_base_commit`, `a34_g2_g3_g4_the_layer_rules_and_public_surface_guards_hold`, `A20_the_guard_rules_pass_over_core_and_the_allow_lists_are_one_new_entry_and_an_empty_g4`); the `git diff` prints only `tests/Darkraise.Tests/Data/Guards/GuardRules.cs`, `GuardScanner.cs` and `LayerTable.cs` (A9).

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests/Data/Guards/GuardRules.cs tests/Darkraise.Tests/Data/Guards/GuardScanner.cs tests/Darkraise.Tests/Data/Guards/LayerTable.cs tests/Darkraise.Tests/Remote/Guards/ScannerSeamTests.cs
git commit -m "test(guards): read module values from the rules"
```

### Task 4: The Remote layer table (RG4)

**Files:**
- Create: `tests/Darkraise.Tests/Remote/Guards/RemoteGuardRules.cs`, `tests/Darkraise.Tests/Remote/Guards/RemoteLayerTable.cs`
- Create: `tests/Darkraise.Tests/Remote/Guards/Fixtures/Layers/` — `Root.cs`, `Cryptography.cs`, `Connections.cs`, `SshTransport.cs`, `SshTransportKex.cs`, `SshKeys.cs`, `SshKnownHosts.cs`, `SshAgent.cs`, `SshAuthentication.cs`, `SshChannels.cs`, `SshForwarding.cs`, `SshConfiguration.cs`, `Ssh.cs`, `Sftp.cs`, `Telnet.cs`, `SshOther.cs`
- Create: `tests/Darkraise.Tests/Remote/Guards/Fixtures/Core/Logging.cs`, `Fixtures/Core/Entities.cs`, `Fixtures/Positions/Telnet.cs`, `Fixtures/Positions/Sftp.cs`
- Test: `tests/Darkraise.Tests/Remote/Guards/RemoteLayerRuleTests.cs`

**Interfaces:**
- Consumes: C4.
- Produces: C6 (without the Task 5 values), Layer rows.

**Items:** 1
**Depends on:** Task 3
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

Fixture ids are the row names without dots (`SshTransport`), `Root` for the root row, `SshTransportKex` for the sub-namespace `Ssh.Transport.Kex`, and `Logging` and `Entities` for the core stand-ins `…Fixtures.Core.Logging` and `…Fixtures.Core.Entities`: 17 ids, of which the 15 module ones are sources.

- `tests/Darkraise.Tests/Remote/Guards/RemoteLayerRuleTests.cs::Scan_ReportsExactlyTheCallsTheTableForbids` (unit): the test holds a literal copy of the Layer rows as `id → allowed ids` (with `Logging` in every row but `Cryptography`, `SshTransportKex` wherever `SshTransport` is and the two allowing each other, and `Entities` in no row), computes the forbidden `(source id, "To" + target id)` pairs, asserts there are 182, and asserts they equal the `RG4` violations a scan of `RemoteGuardRules.Fixture("Layers")` reports at types ending in `.Calls`, read as `(source id, member)` (A3, A4); fails today because `RemoteGuardRules` does not exist.
- `RemoteLayerRuleTests.cs::Scan_ReportsAReferenceInEveryPosition` (unit, 24 rows): for the pair `Telnet` → `Sftp`, a scan of `RemoteGuardRules.Fixture("Positions")` contains `new GuardViolation("RG4", "…Positions.Telnet." + source, member, position, "…Positions.Sftp." + target)` for each of the 24 `InlineData` rows of the data module's `Scan_ReportsAReferenceInEveryPosition` in `tests/Darkraise.Tests/Data/Guards/LayerRuleTests.cs` (`BaseTypePosition` to `FunctionPointerReturnPosition`, same members, positions and target names; the string of `AttributeStringPosition` is the full name `…Positions.Sftp.Thing`, which `RemoteLayerTable.AllowsName` judges) (A3); fails today because the fixtures and rules do not exist.
- `RemoteLayerRuleTests.cs::Scan_TreatsANamespaceThatOnlySharesAPrefixAsItsParentsRow` (unit): `…Layers.SshOther` shares the text `Ssh` without being under it, so it is the root's row: `…Layers.Telnet.SiblingCalls.ToSshOther`, which references `…Layers.SshOther.Marker`, is not reported, and no violation has a type under `…Layers.SshOther`; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/build.sh tests/Darkraise.Tests/Darkraise.Tests.csproj`
Expected: FAIL with CS0103 for `RemoteGuardRules`.

- [ ] **Step 3: Implement**

1. `RemoteLayerTable` as C6 says, its rows written once as a dictionary from the Layer rows list. Row matching and the outside-namespace rule are its own; it reuses `LayerTable.IsCompilerOwn` and `GuardScanner.Outermost`.
2. `RemoteGuardRules` as C6 says, without the three Task 5 lists.
3. `Fixtures/Layers`: one file per id in the namespace `Darkraise.Tests.Remote.Guards.Fixtures.Layers` plus the row (`…Layers` itself for `Root`, `…Layers.Ssh.Transport.Kex` for `SshTransportKex`), each with an `internal sealed class Marker` and an `internal static class Calls` holding one `To<Id>()` method per other id of the 17 that creates that id's `Marker`. `SshOther.cs` holds `…Layers.SshOther.Marker` only; `Telnet.cs` also holds `SiblingCalls.ToSshOther()`. `Fixtures/Core/Logging.cs` and `Entities.cs` hold a `Marker` each in `…Fixtures.Core.Logging` and `…Fixtures.Core.Entities`.
4. `Fixtures/Positions/Sftp.cs` holds the targets (`Thing`, `IThing`, `ThingHandler`, `ThingException`, `ThingAttribute`) in `…Positions.Sftp`, and `Fixtures/Positions/Telnet.cs` the 24 source types in `…Positions.Telnet`, each the shape of its namesake in `tests/Darkraise.Tests/Data/Guards/Fixtures/Positions/Drivers.cs`.

- [ ] **Step 4: Run test to verify it passes**

Run: `csharpier format tests/Darkraise.Tests/Remote/Guards && tools/test.sh --project core --timeout 1800 'Darkraise.Tests.Remote.|Darkraise.Tests.Data.Guards.'`
Expected: PASS; `EveryFixtureRoot_IsCoveredByATest` of the data guards still passes (the Remote fixtures are outside its root).

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests/Remote/Guards
git commit -m "test(remote): guard the layer table"
```

### Task 5: Member and surface rules (RG1 to RG3, RG5, RG6)

**Files:**
- Modify: `tests/Darkraise.Tests/Data/Guards/GuardRules.cs`, `tests/Darkraise.Tests/Data/Guards/GuardScanner.cs`
- Modify: `tests/Darkraise.Tests/Remote/Guards/RemoteGuardRules.cs`
- Create: `tests/Darkraise.Tests/Remote/Guards/Fixtures/Members/Forbidden.cs`, `Fixtures/Members/NearNeighbours.cs`, `Fixtures/Allowed/AllowListed.cs`, `Fixtures/Surface/Types.cs`, `Fixtures/Surface/Cryptography.cs`, `Fixtures/Framework/Forbidden.cs`, `Fixtures/Framework/Neighbours.cs`, `Fixtures/Framework/AllowListed.cs`
- Test: `tests/Darkraise.Tests/Remote/Guards/RemoteMemberRuleTests.cs`, `tests/Darkraise.Tests/Remote/Guards/RemoteSurfaceRuleTests.cs`

**Interfaces:**
- Consumes: C4, C6.
- Produces: C5, and C6's three Task 5 values.

**Items:** 1
**Depends on:** Task 3, Task 4
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

`F` is `Darkraise.Tests.Remote.Guards.Fixtures`.

- `tests/Darkraise.Tests/Remote/Guards/RemoteMemberRuleTests.cs::Scan_ReportsEveryForbiddenMemberAndNoNeighbour` (unit): a scan of `RemoteGuardRules.Fixture("Members")` equals exactly 17 violations at `F.Members.Forbidden`, position `body`: `RG1` for `EmitType` (`System.Reflection.Emit.DynamicMethod`), `MakeGenericType` (`System.Type.MakeGenericType`), `MakeGenericMethod` (`System.Reflection.MethodInfo.MakeGenericMethod`), `ActivatorCreateInstanceOfType` (`System.Activator.CreateInstance`), `TypeGetTypeByName` (`System.Type.GetType`), `LambdaCompile` (`System.Linq.Expressions.LambdaExpression.Compile`) and `ExpressionOfTCompile` (``System.Linq.Expressions.Expression`1.Compile``); `RG2` for the nine members of `GuardScanner.InvokeMemberNames`, one method each named as in the data fixture (`PropertyGetValue` … `TypeInvokeMember`); and `new GuardViolation("RG3", F + ".Members.Forbidden", "Suppressed", "attribute", "IL2026")`; nothing is reported for `F.Members.NearNeighbours` (A2); fails today because the fixtures do not exist.
- `RemoteMemberRuleTests.cs::Scan_AllowListsExcuseRg2AndRg3Only` (unit): with `InvokeAllowed = { F.Allowed.AllowListed }` and `SuppressAllowed = { F.Allowed.AllowListed.Suppressed }`, a scan of `Fixture("Allowed")` reports exactly the two `RG1` violations of `AllowListed` (`MakeGenericType` and `Compile`); without the lists it reports `RG1` twice, `RG2` for `Invoke` and `RG3` for `Suppressed` (A2); fails today for the same reason.
- `tests/Darkraise.Tests/Remote/Guards/RemoteSurfaceRuleTests.cs::Scan_ReportsThePublicSurfaceRule` (unit): a scan of `Fixture("Surface")` equals exactly five violations: `("RG5", F.Surface.Unmarked, "", "", "")`, `("RG5", F.Surface.WrongId, "", "", "OTHER001")`, `("RG5", F.Surface.Cryptography.PublicMarked, "", "namespace", F.Surface.Cryptography)`, `("RG5", F.Surface.Cryptography.PublicUnmarked, "", "namespace", F.Surface.Cryptography)` and `("RG5", F.Surface.Cryptography.PublicUnmarked, "", "", "")`; the marked public `F.Surface.Marked`, its public nested type, the internal `F.Surface.Hidden` and the internal `F.Surface.Cryptography.Kernel` are not reported (A5); fails today because `GuardRules` has no `NoPublicTypeNamespaces`.
- `RemoteSurfaceRuleTests.cs::Scan_ReportsEveryForbiddenFrameworkType` (unit): a scan of `Fixture("Framework")` equals exactly ten violations, each `new GuardViolation("RG6", <type>, <field>, "field", <target full name>)`: `F.Framework.UsesDsa`, field `Value`, `System.Security.Cryptography.DSA`; `UsesMd5`, `Value`, `…MD5`; `UsesHmacMd5`, `Value`, `…HMACMD5`; `UsesTripleDes`, `Value`, `…TripleDES`; `UsesDes`, `Value`, `…DES`; `UsesRc2`, `Value`, `…RC2`; `UsesDsaSubclass`, `Value`, `…DSAOpenSsl` (the subclass's own name, not `DSA`); `UsesCompression`, `Value`, `System.IO.Compression.ZLibStream`; and `F.Framework.AllowListed` twice, field `Hash` with `…MD5` and field `Cipher` with `…DES`; `F.Framework.Neighbours`, whose fields `Hash`, `Cipher` and `Mac` are `SHA256`, `Aes` and `HMACSHA1`, is not reported; with `FrameworkAllowed = { "F.Framework.AllowListed -> System.Security.Cryptography.MD5" }` the scan equals the same list without the `Hash` violation (A6); fails today because `GuardRules` has no `ForbiddenFrameworkTypes`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/build.sh tests/Darkraise.Tests/Darkraise.Tests.csproj`
Expected: FAIL with CS0117 for `NoPublicTypeNamespaces`, `ForbiddenFrameworkTypes`, `ForbiddenFrameworkNamespaces` and `FrameworkAllowed`.

- [ ] **Step 3: Implement**

1. `GuardRules.cs`: the four init-only properties of C5, defaults empty.
2. `GuardScanner.cs`: in `Marking`, after the experimental check, report C5's `namespace` violation under `G6`'s name for a public top-level type whose namespace is, or is under, `rules.Root + "." + entry` for an entry of `NoPublicTypeNamespaces`. In `Reference`, for each named target, report C5's `G9` violation when the target or one of its base types is in `ForbiddenFrameworkTypes`, or its namespace is in or under an entry of `ForbiddenFrameworkNamespaces`, unless `FrameworkAllowed` holds the key for the owner and the target's full name. With the default empty lists neither branch reports, so the data scans are unchanged.
3. `RemoteGuardRules.Production` gains the three values C6 names for Task 5; `Fixture` inherits them, so `Fixture("Surface")` treats `F.Surface.Cryptography` as the no-public namespace.
4. Fixtures: `Members/Forbidden.cs` and `NearNeighbours.cs` and `Allowed/AllowListed.cs` have the shape of their namesakes under `tests/Darkraise.Tests/Data/Guards/Fixtures`. `Surface/Types.cs`: public `Unmarked`; public `WrongId` with `[Experimental("OTHER001")]`; public `Marked` with `[Experimental("DRREMOTE001")]` and a public nested type; internal `Hidden`. `Surface/Cryptography.cs` in `F.Surface.Cryptography`: public `PublicMarked` (with the attribute), public `PublicUnmarked`, internal `Kernel`. `Framework/Forbidden.cs`: one internal type per case, each with one field `Value` of the case's type, the shape of `FieldPosition` in `tests/Darkraise.Tests/Data/Guards/Fixtures/Positions/Drivers.cs`, and no other member; `UsesDsaSubclass.Value` is a `DSAOpenSsl` (first check the type exists, as Assumptions says; the test's expected target follows the type the fixture names). `Framework/Neighbours.cs`: `Neighbours` with the fields `Hash` (`SHA256`), `Cipher` (`Aes`) and `Mac` (`HMACSHA1`). `Framework/AllowListed.cs`: `AllowListed` with the fields `Hash` (`MD5`) and `Cipher` (`DES`).

- [ ] **Step 4: Run test to verify it passes**

Run: `csharpier format tests/Darkraise.Tests/Data/Guards/GuardRules.cs tests/Darkraise.Tests/Data/Guards/GuardScanner.cs tests/Darkraise.Tests/Remote/Guards && tools/test.sh --project core --timeout 1800 'Darkraise.Tests.Remote.|Darkraise.Tests.Data.Guards.|a25_the_production|a34_g2_g3_g4|A20_the_guard_rules' && git diff --name-only "$(git merge-base master HEAD)" -- tests/Darkraise.Tests/Data src/Darkraise/Data`
Expected: PASS, the data guard tests included; the `git diff` prints only files among `GuardRules.cs`, `GuardScanner.cs`, `LayerTable.cs` and `GuardFixtures.cs` of `tests/Darkraise.Tests/Data/Guards` (A9).

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests/Data/Guards/GuardRules.cs tests/Darkraise.Tests/Data/Guards/GuardScanner.cs tests/Darkraise.Tests/Remote/Guards
git commit -m "test(remote): guard members and public surface"
```

### Task 6: Production scan, namespace rule and fuzz rule (A1, RG7, RG8)

**Files:**
- Create: `tests/Darkraise.Tests/Remote/Guards/RemoteNamespaceRule.cs`, `tests/Darkraise.Tests/Remote/Guards/RemoteFuzzRule.cs`
- Test: `tests/Darkraise.Tests/Remote/Guards/RemoteModuleGuardTests.cs`, `RemoteNamespaceGuardTests.cs`, `RemoteFuzzGuardTests.cs` (same folder)

**Interfaces:**
- Consumes: C1, C4, C5, C6.
- Produces: C7.

**Items:** 1
**Depends on:** Task 1, Task 5
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Remote/Guards/RemoteModuleGuardTests.cs::RemoteModule_HasNoViolation` (integration): `GuardScanner.Scan(typeof(Darkraise.DependencyInjection.ServiceContainer).Assembly, RemoteGuardRules.Production)` is empty (the failure message lists the violations), and `GuardScanner.Scanned` with the same arguments contains `Darkraise.Remote.RemoteException` (A1); a guard that passes on creation: it fails for a type of the module that breaks one of RG1 to RG6, and for a production root that selects no type (the `Scanned` assertion).
- `RemoteModuleGuardTests.cs::AllowLists_StartEmpty` (unit): `CompileAllowed`, `InvokeAllowed`, `SuppressAllowed` and `FrameworkAllowed` of `RemoteGuardRules.Production` are empty, `ExperimentalId` is `DRREMOTE001` and `NoPublicTypeNamespaces` is `["Cryptography"]`; a guard that passes on creation: it fails when an allow list gains an entry, or the id or the list changes, without this test being edited with it.
- `RemoteModuleGuardTests.cs::EveryFixtureRoot_IsCoveredByATest` (unit): the distinct first segments below `Darkraise.Tests.Remote.Guards.Fixtures.` among the test assembly's namespaces are exactly `Allowed`, `Core`, `Framework`, `Layers`, `Members`, `Positions`, `Surface`; a guard that passes on creation: it fails for a fixture root added or renamed without a test that scans it being named here.
- `tests/Darkraise.Tests/Remote/Guards/RemoteNamespaceGuardTests.cs::NamespaceRule_Convicts` (unit, rows): `RemoteNamespaceRule.Fault` returns `declares no namespace` for a file with a type and no namespace, `declares namespace Darkraise.Net, outside Darkraise.Remote` for `namespace Darkraise.Net;`, `declares namespace Darkraise.RemoteControl, outside Darkraise.Remote` for `namespace Darkraise.RemoteControl;`, `declares 2 namespaces` for two file-scoped declarations, and `declares a block-scoped namespace Darkraise.Remote` for a block-scoped one; it returns null for `namespace Darkraise.Remote;`, for `namespace Darkraise.Remote.Ssh.Transport;` after a `using`, and for a file whose only other `namespace` line is a comment (A7); fails today because `RemoteNamespaceRule` does not exist.
- `RemoteNamespaceGuardTests.cs::PlantedFiles_AreReported_AndTheModuleFolderIsClean` (integration): the test copies every `.cs` file of `src/Darkraise/Remote` into a temporary folder, plants `Planted/Outside.cs` (`namespace Darkraise.Net;`), `Planted/Two.cs` (two declarations), `Planted/None.cs` (no namespace) and `Planted/Block.cs` (block-scoped), and asserts `RemoteNamespaceRule.Faults(copy)` equals exactly the four lines `Planted/Block.cs: declares a block-scoped namespace Darkraise.Remote`, `Planted/None.cs: declares no namespace`, `Planted/Outside.cs: declares namespace Darkraise.Net, outside Darkraise.Remote`, `Planted/Two.cs: declares 2 namespaces`; `Faults(src/Darkraise/Remote)` is empty and the folder exists; the temporary folder is deleted in `finally` (A7); fails today because `RemoteNamespaceRule` does not exist.
- `tests/Darkraise.Tests/Remote/Guards/RemoteFuzzGuardTests.cs::Missing_ReportsANamespaceWithoutItsTargetOrAsset` (unit): for the namespaces `Darkraise.Remote`, `Darkraise.Remote.Cryptography`, `Darkraise.Remote.Ssh.Transport`, `Darkraise.Remote.Ssh.Authentication.Methods`, `Darkraise.Remote.Ssh.Forwarding`, `Darkraise.Remote.Sftp`, the target ids `remote-ssh-transport-packets`, `remote-ssh-channels-open`, `remote-sftp-messages`, `png-decode` and the asset ids `fuzz.remote-ssh-transport-packets`, `fuzz.remote-ssh-channels-open`, `fuzz.png-decode`, `RemoteFuzzRule.Missing` equals exactly `Darkraise.Remote.Sftp: target remote-sftp-messages has no asset fuzz.remote-sftp-messages`, `Darkraise.Remote.Ssh.Authentication: no fuzz target whose id starts with remote-ssh-authentication-`, `Darkraise.Remote.Ssh.Forwarding: no fuzz target whose id starts with remote-ssh-forwarding-` (`Ssh.Forwarding` is the namespace whose only remote target, `remote-ssh-channels-open`, carries another namespace's prefix; `Ssh.Authentication` is reported through its sub-namespace; `Ssh.Transport` has both and is not reported; `Ssh.Channels` holds no type and is not reported although it has a target; the root and `Cryptography` are never reported); with the asset `fuzz.remote-sftp-messages` and the targets `remote-ssh-authentication-userauth` and `remote-ssh-forwarding-socks` and their assets added, it is empty (A8); fails today because `RemoteFuzzRule` does not exist.
- `RemoteFuzzGuardTests.cs::EveryParsingNamespace_HasAFuzzTarget` (integration): `Missing` over the distinct namespaces of `Darkraise.dll`, the ids of `FuzzTargets.All` and the ids of `VerificationAssets.Locate().Register.Assets` is empty, and `RemoteFuzzRule.ParsingNamespaces` has eleven entries, `Ssh.Authentication` and `Ssh.Forwarding` among them (A8); fails today because `RemoteFuzzRule` does not exist, and from then on for the first type a later epic adds to a parsing namespace without its fuzz target and asset.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/build.sh tests/Darkraise.Tests/Darkraise.Tests.csproj`
Expected: FAIL with CS0103 for `RemoteNamespaceRule` and `RemoteFuzzRule`.

- [ ] **Step 3: Implement**

1. `RemoteNamespaceRule` as C7 says: the line scan of the data module's `NamespaceGuardTests` (a `namespace` declaration at the start of a trimmed line that is not a comment line, file-scoped when it ends in `;`), with the root `Darkraise.Remote`; the faults in the order no namespace, more than one, block-scoped, outside.
2. `RemoteFuzzRule` as C7 says.
3. The three test classes. The repository root is found as the data guards find it (the folder that holds `src/Darkraise/Darkraise.csproj`).
4. If `RemoteModule_HasNoViolation` reports a violation in the Task 1 types, fix the type, not the rule.

- [ ] **Step 4: Run test to verify it passes**

Run: `csharpier format tests/Darkraise.Tests/Remote/Guards && tools/test.sh --project core --timeout 1800 'Darkraise.Tests.Remote.|Darkraise.Tests.Data.Guards.'`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests/Remote/Guards
git commit -m "test(remote): scan the module and its sources"
```

### Task 7: README, its sample and CLAUDE.md

**Files:**
- Create: `src/Darkraise/Remote/README.md`
- Modify: `CLAUDE.md` (Git Workflow, Testing & Build Gotchas, Project Architecture → Core Library, Tests & Samples, Namespace Conventions)
- Modify: `tests/Darkraise.Tests/Darkraise.Tests.csproj` (`NoWarn`)
- Test: `tests/Darkraise.Tests/Remote/TerminalChannelSample.cs`, `tests/Darkraise.Tests/Remote/RemoteDocumentationTests.cs`

**Interfaces:**
- Consumes: C1, C2, C6, C7.
- Produces: C8.

**Items:** 1
**Depends on:** Task 1, Task 6
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

First add `DRREMOTE001` to `NoWarn` in `tests/Darkraise.Tests/Darkraise.Tests.csproj` and name it in the comment above the property: a file of that project that names a Remote type does not compile without it. `TerminalChannelSample.cs` holds the sample and its two tests (Step 3 item 1 gives its shape), so those two pass once the file compiles; the README test is the one that fails.

- `tests/Darkraise.Tests/Remote/TerminalChannelSample.cs::Sample_ReadsEveryByteBeforeAnOrderlyEnd` (unit): an in-test `ITerminalChannel` scripted with the chunks `hello ` and `world`, then an orderly end, whose `Completion` is `new TerminalExit(0)`; the sample method, whose body is the lines between `// README:terminal-read` and `// README:end`, writes exactly the bytes of `hello world` to its output, the channel's last `ReadAsync` returned 0, and the sample returns `new TerminalExit(0)` (A15); fails today because the file does not exist.
- `TerminalChannelSample.cs::Sample_ReadsWhatArrivedBeforeAFailure_ThenSeesTheCompletionFault` (unit): the channel yields `partial`, then throws a `RemoteConnectionException("link lost", isTransient: true)` from that `ReadAsync` and every later one, and `Completion` is faulted with the same instance; the sample has written exactly the bytes of `partial` when it throws, and the exception it throws is the same instance (`Assert.Same`) that `await channel.Completion` throws (A15).
- `tests/Darkraise.Tests/Remote/RemoteDocumentationTests.cs::Readme_sample_equals_the_test_body` (integration): the first code block of the `## Reading a terminal channel` section of `src/Darkraise/Remote/README.md` equals, line by line after trimming, the non-empty block between the two markers in `TerminalChannelSample.cs`, as `DriverDocumentationTests` does for the data README (A15, gate 8); fails today because the README does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 1800 'Darkraise.Tests.Remote.RemoteDocumentationTests|Darkraise.Tests.Remote.TerminalChannelSample'`
Expected: FAIL: `Readme_sample_equals_the_test_body` fails on the missing README; the two sample tests pass.

- [ ] **Step 3: Implement**

1. `TerminalChannelSample.cs` (namespace `Darkraise.Tests.Remote`, xUnit): the sample method `static async Task<TerminalExit> ReadToEndAsync(ITerminalChannel channel, Stream output, CancellationToken cancellationToken)`, whose marked body reads into one buffer until `ReadAsync` returns 0, writes each chunk to `output`, and then returns `await channel.Completion`; a failure surfaces as the `RemoteException` that `ReadAsync` throws. The in-test channel is a private nested class in the same file; its `WriteAsync`, `ResizeAsync` and `SendBreakAsync` do nothing (`SendBreakAsync` returns false).
2. `tests/Darkraise.Tests/Darkraise.Tests.csproj` keeps Step 1's `NoWarn` edit; nothing more changes there.
3. `src/Darkraise/Remote/README.md`. Its source is the design, `docs/dforge/specs/2026-12-07-remote-module-design.md`: open it for this step and copy from it the layer table and the rules below it (§4.1), the rules of §4.4 to §4.10 and the rule table RG1 to RG8 (§4.11), reworded only where a sentence speaks of the spec or of an epic's plan. The sections, in this order: the module's status (what it is for; that it holds today only the root namespace's contracts, named one by one; that every public type carries `[Experimental("DRREMOTE001")]`, so a consumer adds `DRREMOTE001` to its `NoWarn`); `## Layers` with §4.1's table and the rules it implies; `## Reading a terminal channel` with the three rules of §4.3 and the sample block; `## Algorithm policy` (§4.4); `## Cryptography` (§4.5); `## Bounded input` (§4.6); `## Buffers and throughput` (§4.7); `## Failure model` (§4.8, saying which members the six types carry today); `## Lifetimes and concurrency` (§4.9); `## Untrusted text, secrets and diagnostics` (§4.10); `## Guard rules` with the table RG1 to RG8, the test class that runs each (`RemoteModuleGuardTests`, `RemoteLayerRuleTests`, `RemoteMemberRuleTests`, `RemoteSurfaceRuleTests`, `RemoteNamespaceGuardTests`, `RemoteFuzzGuardTests`), where the lists are edited (`RemoteGuardRules.Production`) and that the allow lists of RG2, RG3 and RG6 are empty; and last the design's path, `docs/dforge/specs/2026-12-07-remote-module-design.md`. Sections for §4.4 to §4.10 state the rules as the spec does and say that the code they bind arrives with later epics.
4. `CLAUDE.md`: under Git Workflow, a paragraph that Remote module work has one worktree, `../darkraise-framework-remote` (it covers `src/Darkraise/Remote`, `Darkraise.Win32UI.Remote`, their tests and every plan and epic of the Remote programme; no other worktree is created for it; the paragraph states no branch naming rule, which is the owner's to set); under Core Library, a `**Remote/**` entry (namespace `Darkraise.Remote`, every public type `[Experimental("DRREMOTE001")]`; holds so far `ITerminalChannel`, `TerminalSize`, `TerminalExit`, `RemoteEndpoint` and the `RemoteException` family of six; layer table, rules and guard rules RG1 to RG8 in `src/Darkraise/Remote/README.md`, enforced by `tests/Darkraise.Tests/Remote/Guards`); under Tests & Samples, that `Darkraise.Tests` holds the Remote guards and `Darkraise.Core.Tests` the Remote contract tests, and that `Darkraise.AotTests` checks the module's root types; under Namespace Conventions, `Remote` with its planned sub-namespaces (`.Cryptography`, `.Connections`, `.Ssh` (+sub), `.Sftp`, `.Telnet`) marked as planned.

- [ ] **Step 4: Run test to verify it passes**

Run: `csharpier format tests/Darkraise.Tests/Remote && tools/test.sh --project core --timeout 1800 'Darkraise.Tests.Remote.|Darkraise.Tests.Data.Guards.|Darkraise.Tests.Aot.ModuleGuardTests|Darkraise.Tests.Aot.AotWorkflowTests|Darkraise.Tests.Aot.CheckRegistryTests|CorePortabilityTests'`
Expected: PASS on both hosts. Then read the README once against A11's list (status, layer table, rules of §4.4 to §4.10, guard rules with empty allow lists, the spec's path) and `CLAUDE.md` against its three items. Last, run `tools/test.sh --project core --timeout 3600` and write each core host's test total into the two places `CLAUDE.md` gives them (`17,802` and `4,220` today: the suite-size line of Testing & Build Gotchas and the `Darkraise.Core.Tests` entry of Tests & Samples), adjusting the `~41,000` sum only if its rounding changes.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Remote/README.md CLAUDE.md tests/Darkraise.Tests/Darkraise.Tests.csproj tests/Darkraise.Tests/Remote/TerminalChannelSample.cs tests/Darkraise.Tests/Remote/RemoteDocumentationTests.cs
git commit -m "docs(remote): add the module README and sample"
```
