# NativeAOT Platform Matrix Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A NativeAOT check app, `darkraise-aot`, exercises every programme module and every SIMD kernel of core at the scalar, 128-bit and 256-bit widths; it runs on the pool on every push and on win-x64, linux-arm64 and osx-arm64 from an `aot=true` dispatch, and every engine kernel gains a 128-bit path.

**Architecture:** `tests/Darkraise.AotTests` is a console app with no test framework: `Program` hands the arguments, `CheckRegistry.All`, the platform, the console writers and the clock to `CheckHost`, which runs plain registered checks and writes a TRX file. The core suite references the app and runs every check under the JIT, so a wrong check fails on every push before any native build. The engine kernels that today have only 256-bit and scalar bodies gain a `Vector128` body each, selected through `SimdSupport.Detected`, and `SimdChecks` becomes the one place where paths are compared bit for bit.

**Tech Stack:** C# / .NET 10 (`net10.0`, NativeAOT, `System.Runtime.Intrinsics`), xUnit v3 on Microsoft Testing Platform, Python 3 (`unittest`), GitHub Actions on the ghr pool and hosted runners.

**Spec:** docs/dforge/specs/2026-11-29-aot-matrix-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 7 (the engine kernel tasks, risk 2 on a shared code path), which the floor table puts on Opus at high effort

**Amendment 2026-11-29:** merging `master` gave gate 9 to the data review; this plan's gate 9 is gate 10 in `docs/dforge/gates.md`.

**Parallelism:** sequential — inline execution

**Task check:** `python3 -m unittest discover -s tools/tests && systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'set -o pipefail; dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 && timeout 1500 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter "(FullyQualifiedName~Darkraise.Tests.Aot.|FullyQualifiedName~Darkraise.Tests.Imaging.)&Category!=Corpus&Category!=Timing"'; rc=$?; dotnet build-server shutdown; exit $rc` — rule 3: the tool tests and a namespace filter on the suite's own dll, on the dev host under the memory cap (decision 7)

**Integration check:** `ALLOW_PUSH=1 git push origin HEAD:feat/aot-matrix && tools/ci-wait.sh --event push`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: Windows Git Bash, macOS — local: `python3 -m unittest discover -s tools/tests -v`; `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2` — uncovered: Windows Git Bash, macOS

**Early CI:** after task 9 — consented 2026-11-29

**Worktree setup:** the plan, the spec and the registers are committed on `master` in the primary checkout (`git add -f`, done by the planning session; no push); then `git worktree add ../darkraise-framework-aot-matrix -b feat/aot-matrix master` (spec `Worktree: worktree`). Nothing is installed; the first Task check restores and builds. `clang` and `zlib1g-dev` are already on the dev host.

**Plan review:** 2026-11-29 — dforge:judge-opus — executability 13 / coherence 14 / coverage 17 / assumptions 15 (round 1)

## Global Constraints

- The project and its checks follow spec §3.1 to §3.4 exactly: no `PackageReference`, one project reference (`src/Darkraise`), no `IlcInstructionSet` in the project, `<TrimmerRootAssembly Include="Darkraise" />`, no reflection in the app, and no trim or AOT warning suppressed anywhere in this plan (A2).
- A check reads no repository file, uses no network and needs no Git LFS. Only the engine check touches the file system, through `CheckContext.CreateTempDirectory()`; no check creates an `EngineRuntime` with default options (A8).
- No check pins a digest of floating-point output; expectations are round trips, identities, or two paths agreeing.
- Every 128-bit path performs the same per-lane operations in the same order as the scalar and 256-bit paths, with no fused multiply-add the scalar path does not also use, so its output equals scalar bit for bit (spec §3.5). The 128-bit body is written beside the 256-bit one, never as one generic body.
- Every default kernel path dispatches on `SimdSupport.Detected`; no core method outside `SimdSupport` reads `Vector128.IsHardwareAccelerated` or `Vector256.IsHardwareAccelerated` once Task 16 lands (A11). Public signatures of core do not change (`PyramidMath.Downsample2x2` keeps its signature).
- Every task that adds checks raises the `--minimum-expected-checks` value in `.github/workflows/portable-tests.yml` and `.github/workflows/ci.yml` to the new `CheckRegistry.All.Count` once Task 6 has added it; `AotWorkflowTests` fails otherwise.
- Builds, tests and publishes on the dev host run only under `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800%` with an explicit `timeout`, followed by `dotnet build-server shutdown`. A failed build piped into another command looks green without `set -o pipefail`. There is no GNU `time` on the dev host: measure memory with the scope's cgroup `memory.peak`.
- The dev host lacks x86-64-v3 (no binary built with `-p:IlcInstructionSet=x86-64-v3` runs there) and the pool has no AVX2. Never register QEMU binfmt on the dev host.
- The branch is pushed early once, after Task 9 (the first engine kernel family's 128-bit paths), and only when hosted billing has been restored by then (spec `Early CI: first`, Task 9 step 6); otherwise its only push is the Integration check after Task 17. `master` and tags are never pushed; a push needs `ALLOW_PUSH=1`. Hosted runners are refused for billing until the owner restores it: the `aot` job's steps are checked only by the workflow tests until then (A18).
- Do not touch the data programme's files: `tests/Darkraise.Data.AotTests`, `tests/Darkraise.Data.Testing`, `src/Darkraise/Data` and the data specs, plans and registers. The data session commits to `master` concurrently; gate 1 merges `master` into the branch before the CI gates.
- xUnit's `--filter` cannot be combined with `--filter-trait`, `--filter-not-trait` or `--filter-namespace` in one run: use one kind per command.
- File-scoped namespaces, one namespace per file. `csharpier format <files>` (printWidth 130) on every C# file touched; never `dotnet csharpier`. `rg --files` instead of `fd`, which is not installed on the dev host.
- Comments only where the reason is not obvious from the code; never a comment that names this plan, a task or an acceptance statement.
- Commits: `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no attribution line. `docs/dforge` is git-ignored: files there need `git add -f` with an explicit pathspec.
- `<plugin-root>` in a command is the dforge plugin directory that the session start prints as `Plugin root:`.
- Never touch another project's worktree (`../darkraise-framework-*` other than `../darkraise-framework-aot-matrix`), and never switch the primary checkout off `master`.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open; convert with `cygpath -m` first.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool; normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`; pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value; pass it in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` fails; import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument; write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`; use `date -r <epoch>` or compute the value in awk.
- macOS: BSD `readlink` lacks `readlink -f` before 12.3; resolve with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

**C1. The project.** `tests/Darkraise.AotTests/Darkraise.AotTests.csproj`, in the `/tests/` folder of `Darkraise Framework.slnx` beside `Darkraise.Benchmarks`, referenced by `tests/Darkraise.Tests/Darkraise.Tests.csproj` after the `Darkraise.Benchmarks` reference. Its content, complete:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <AssemblyName>darkraise-aot</AssemblyName>
    <RootNamespace>Darkraise.AotTests</RootNamespace>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <LangVersion>latest</LangVersion>
    <IsPackable>false</IsPackable>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AnalysisLevel>latest-recommended</AnalysisLevel>
    <IsAotCompatible>true</IsAotCompatible>
    <PublishAot>true</PublishAot>
    <InvariantGlobalization>true</InvariantGlobalization>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../../src/Darkraise/Darkraise.csproj" />
    <TrimmerRootAssembly Include="Darkraise" />
  </ItemGroup>
  <ItemGroup>
    <InternalsVisibleTo Include="Darkraise.Tests" />
  </ItemGroup>
</Project>
```

`src/Darkraise/Darkraise.csproj` gains `<InternalsVisibleTo Include="darkraise-aot" />` beside its other grants. Every type of the app is `internal`; app types live in `Darkraise.AotTests` (and `Darkraise.AotTests.Modules`, `Darkraise.AotTests.Simd` for the folders `Modules/` and `Simd/`), except `TrxReport` (C6). `Program` is `internal static class Program` with `static int Main(string[] args)`.

**C2. The publish on the dev host.** `export AOT_OUT=$(mktemp -d)`, then `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 900 dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -o "$AOT_OUT" -m:2 2>&1 | tee "$AOT_OUT/publish.log"; exit ${PIPESTATUS[0]}'`, then `dotnet build-server shutdown`. It produces `$AOT_OUT/darkraise-aot`. "No warning" means `rg -c ': warning [A-Z]+[0-9]+' "$AOT_OUT/publish.log"` prints nothing. `$AOT_OUT` is removed when the task's checks end.

**C3. Checks.** In `Darkraise.AotTests`:

- `internal sealed record Check(string Module, string Name, Action<CheckContext> Run)`. `Module` is a folder path under `src/Darkraise` with `/` separators (`IO/Bits`, `Imaging/Codecs/Png`, `Imaging`); `Name` is free text, `simd <Type>.<Method>` for a SIMD check. `(Module, Name)` is unique in `CheckRegistry.All`.
- `internal sealed class CheckFailedException(string message) : Exception(message)`.
- `internal sealed class CheckContext : IDisposable` with `void Require(bool condition, string message)` (throws `CheckFailedException(message)` when `condition` is false), `Random Random(int seed)` (returns `new Random(seed)`), `string CreateTempDirectory()` (creates and returns `Path.Combine(Path.GetTempPath(), "darkraise-aot-" + Guid.NewGuid().ToString("N"))`) and `Dispose()`, which deletes every directory `CreateTempDirectory` returned, recursively, ignoring `IOException` and `UnauthorizedAccessException`.
- `internal static class CheckRegistry` with `public static IReadOnlyList<Check> All { get; }`, built once by calling, in this order, `IoChecks.Register`, `CodecChecks.Register`, `PixelChecks.Register`, `EngineChecks.Register` and `SimdChecks.Register`, each `internal static void Register(List<Check> checks)` in `Darkraise.AotTests.Modules` (files `tests/Darkraise.AotTests/Modules/<Name>Checks.cs`; `SimdChecks` is `static partial`, one file per kernel family, `Modules/SimdChecks.<Family>.cs`). No reflection.

**C4. `Platform`.** `internal sealed record Platform(string RuntimeIdentifier, bool Vector128, bool Vector256, IReadOnlyList<IsaFlag> Isa)` with `internal readonly record struct IsaFlag(string Name, bool Supported)`. `static Platform Current()`: `RuntimeInformation.RuntimeIdentifier`, `Vector128.IsHardwareAccelerated`, `Vector256.IsHardwareAccelerated`, and on `Architecture.X64` the flags `Ssse3`, `Sse41`, `Avx2` (their `IsSupported`), on `Architecture.Arm64` `AdvSimd`, `AdvSimd.Arm64`, otherwise none. `string Describe(int checks)` returns the first line of C7: `darkraise-aot: <rid>, Vector128<±> Vector256<±>, <name><±> ..., <checks> checks`, where `<±>` is `+` or `-` and the ISA part with its following `, ` is left out when `Isa` is empty. Example: `darkraise-aot: linux-x64, Vector128+ Vector256-, Ssse3+ Sse41+ Avx2-, 3 checks`.

**C5. `CheckArguments`.** `internal sealed record CheckArguments(IReadOnlyList<string> Modules, ExpectedWidths? Expect, string? ResultsPath, int MinimumExpectedChecks)` with `internal readonly record struct ExpectedWidths(bool V128, bool V256)` (its `ToString()` is `none`, `v128`, `v256` or `v128,v256`), `public const string Usage = "usage: darkraise-aot [--module PREFIX]... [--expect WIDTHS] [--results FILE] [--minimum-expected-checks N]"`, and `public static CheckArguments? Parse(IReadOnlyList<string> arguments)`. `Parse` returns `null` for a usage error: an argument that is no option of the four; an option with no following argument; `--expect`, `--results` or `--minimum-expected-checks` given twice; an `--expect` value that is neither `none` nor a comma-separated list of distinct `v128` and `v256`; an N that `int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _)` rejects (so `-1` is a usage error). `--module` may repeat; with none, `Modules` is empty and every check is selected. With no argument it returns `([], null, null, 0)`.

**C6. `TrxReport`.** File `tests/Darkraise.AotTests/TrxReport.cs`, namespace `Darkraise.Testing.Trx`: `internal enum TrxOutcome { Passed, Failed, NotExecuted }`, `internal sealed record TrxResult(string TestName, TrxOutcome Outcome, TimeSpan Duration, string? Message)`, and `internal static class TrxReport` with `public static void Write(string path, DateTimeOffset start, DateTimeOffset finish, IReadOnlyList<TrxResult> results)`. It creates the path's directory, writes the document to `<path>.tmp` with `XmlWriter` (UTF-8, indented) and moves that over `path` (`File.Move` with `overwrite: true`); it lets exceptions through. The document: root `TestRun` in the namespace `http://microsoft.com/schemas/VisualStudio/TeamTest/2010` with no attribute of its own; `Times` with `start` and `finish` as UTC `yyyy-MM-ddTHH:mm:ss.fffffffZ`; `Results` holding one `UnitTestResult` per result with `testName`, `outcome` and `duration` (`hh\:mm\:ss\.fffffff`), in that attribute order, and, when the result has a message, `Output/ErrorInfo/Message` with the message as text. A check's test name is `<Module> <Name>`. The committed fixture `tools/tests/fixtures/trx/aot.trx`, complete:

```xml
<?xml version="1.0" encoding="utf-8"?>
<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <Times start="2026-11-29T12:00:00.0000000Z" finish="2026-11-29T12:00:01.5000000Z" />
  <Results>
    <UnitTestResult testName="Fake/A passes" outcome="Passed" duration="00:00:00.2500000" />
    <UnitTestResult testName="Fake/A fails" outcome="Failed" duration="00:00:00.2500000">
      <Output>
        <ErrorInfo>
          <Message>wrong
second line</Message>
        </ErrorInfo>
      </Output>
    </UnitTestResult>
    <UnitTestResult testName="Fake/B throws" outcome="Failed" duration="00:00:00.2500000">
      <Output>
        <ErrorInfo>
          <Message>InvalidOperationException: boom</Message>
        </ErrorInfo>
      </Output>
    </UnitTestResult>
  </Results>
</TestRun>
```

**C7. `CheckHost`.** `internal static class CheckHost` with `public static int Run(IReadOnlyList<string> arguments, IReadOnlyList<Check> checks, Platform platform, TextWriter output, TextWriter error, Func<DateTimeOffset> clock)`. Order of a run:

1. Parse the arguments. Usage error: `CheckArguments.Usage` on `error`, return 2; nothing else happens (no output line, no results file).
2. Select the checks whose `Module` starts (ordinal) with any `--module` prefix, all when none is given, keeping their order.
3. Read the clock once for the run's start. With a results path, write the results file with no result, its finish equal to its start. If that write throws `IOException`, `UnauthorizedAccessException`, `NotSupportedException` or `ArgumentException`: `darkraise-aot: cannot write <path>: <exception message>` on `error`, return 1, nothing on `output`, no check runs.
4. Print `platform.Describe(selected.Count)` on `output`.
5. With `--expect`, when `(platform.Vector128, platform.Vector256)` differs from the expected set: `darkraise-aot: expected widths <expected>, found <found>` on `error` (both in `ExpectedWidths.ToString()` form), return 1; no check runs.
6. For each selected check: write `start <Module> <Name>` on `error` and flush it; read the clock; run the check with a fresh `CheckContext`, disposed afterwards; read the clock; the duration is the difference. It passes when `Run` returns. It fails with the exception's `Message` when it throws `CheckFailedException`, and with `<exception.GetType().Name>: <Message>` for any other exception. Print `pass <Module> <Name> <seconds> s`, or `FAIL <Module> <Name> <seconds> s` followed by each line of the message (split on `\n`, a trailing `\r` removed) prefixed with two spaces. Rewrite the results file whole with the clock's last reading as its finish; a failing rewrite prints the cannot-write line once for the whole run, and the run goes on.
7. Print `result: <p> passed, <f> failed`, then, when fewer than `MinimumExpectedChecks` checks ran, `ran <n> checks, expected at least <N>`.
8. Return 1 when a check failed, fewer than the minimum ran, or a results write failed; else 0.

`<seconds>` is the duration's total seconds formatted `0.00` in the invariant culture. Every line written ends with `\n` (`TextWriter.Write(line + "\n")`, never `WriteLine`).

**C8. The JIT runner.** `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs` (namespace `Darkraise.Tests.Aot`) has a theory `Every_check_passes_under_the_jit(string module, string name)` whose `MemberData` lists every `(Module, Name)` of `CheckRegistry.All`; its body runs `CheckHost.Run([], [that check], Platform.Current(), output, error, () => DateTimeOffset.UtcNow)` with `StringWriter`s and asserts exit 0, failing with the output text.

**C9. The SIMD harness.** In `Darkraise.AotTests.Simd` (`tests/Darkraise.AotTests/Simd/`):

- `internal sealed class Guarded<T> where T : unmanaged`: a backing array holding the body with at least 64 guard bytes (rounded up to whole elements) on each side, every guard byte `0xA5`. `static Guarded<T> Copy(ReadOnlySpan<T> values)`, `static Guarded<T> Zeroed(int length)`, `static Guarded<T> Trailing(ReadOnlySpan<T> values)` (body at index 0, guard after it only, for a kernel that takes a whole array and indexes it from 0), `T[] Array`, `int Offset`, `Span<T> Body`, `bool GuardsIntact`.
- `internal enum NaNRule { BitExact, NaNWhereScalarIsNaN }`.
- `internal static class SimdHarness`:
  - `static readonly SimdWidth[] Widths = [SimdWidth.Scalar, SimdWidth.V128, SimdWidth.V256]`;
  - `static IEnumerable<int> Lengths(int step)` yields 0 to `2 * step + 1`;
  - `static float[] Floats(Random random, int count, bool mixed)`: `count` seeded values (uniform in [-4, 4], one in eight in [0, 1]) into which the edge inputs are written at seeded, distinct positions: with `mixed`, in this order, `+0`, `-0`, `+∞`, `-∞`, the NaNs `0x7FC00000` and `0x7FC12345`, `float.Epsilon`, `float.MaxValue` and `-float.MaxValue` (nine); without, the same order with no infinity and only `0x7FC00000` (six). When `count` is below the number of edge inputs, the array is the first `count` edge inputs in that order and nothing is drawn;
  - `static T[] Integers<T>(Random random, int count) where T : unmanaged, IBinaryInteger<T>, IMinMaxValue<T>`: seeded values with `T.MinValue`, `T.MaxValue` and zero written at seeded positions;
  - `static NaNRule RuleFor(ReadOnlySpan<float> inputs, bool moveOrSelect)`: `BitExact` when `moveOrSelect`, or when the inputs hold no NaN, or a NaN with neither a second NaN bit pattern nor an infinity; else `NaNWhereScalarIsNaN`;
  - `static void Agree<T>(CheckContext context, string label, SimdWidth width, ReadOnlySpan<T> scalar, ReadOnlySpan<T> other, NaNRule rule) where T : unmanaged`: compares element by element as raw bits; under `NaNWhereScalarIsNaN` a `float` element whose scalar value is a NaN passes when the other is any NaN. The first difference fails the check with `<label>: <width> differs from Scalar at element <i>: 0x<scalar bits> / 0x<other bits>` (upper-case hex, two digits per byte; for example `V128 differs from Scalar at element 37: 0x3F800000 / 0x3F800001`);
  - `static void Intact<T>(CheckContext context, string label, SimdWidth width, Guarded<T> destination)` fails with `<label>: <width> wrote outside its destination` when a guard byte changed, and `static void Unchanged<T>(CheckContext context, string label, SimdWidth width, Guarded<T> source, ReadOnlySpan<T> original)` fails with `<label>: <width> changed its source` when the body or a guard byte changed.
- A SIMD check runs its kernel at every width of `Widths` (an unaccelerated width runs through .NET's software fallback), compares `V128` and `V256` with `Scalar` through `Agree`, and checks every destination with `Intact` and every source with `Unchanged`. A row kernel runs at every length of `Lengths(S)`, `S` the largest number of elements one loop iteration of any width consumes in the unit of the kernel's own length parameter, once with `Floats(…, mixed: false)` inputs and once with `mixed: true` (integers once), plus one run of at least 10,000 seeded elements (blocks, for a block kernel). A plane kernel runs every such width at heights 1, 2, 3 and 7, and one plane of at least 10,000 elements. Move and select kernels (`ColorRows.Max`, `Min`, `Clamp`, `Gather`, the `PixelConverter` permutations, `PixelPack`) use `RuleFor(…, moveOrSelect: true)`.

**C10. Engine kernel entry points.** For each method of the twelve files of spec §2: a method that takes `bool vectorize` takes `SimdWidth width` instead (`Scalar` runs the scalar body, `V128` the new 128-bit body, `V256` the 256-bit body), and its default overload passes `SimdSupport.Detected`; each `CompositeKernels` method that branches on `Vector256.IsHardwareAccelerated` becomes an internal overload with a trailing `SimdWidth width` parameter that its existing signature calls with `SimdSupport.Detected`; `CompositeKernels.IsAccelerated` becomes `SimdSupport.Detected != SimdWidth.Scalar`; `PyramidMath.Downsample2x2` keeps its public signature and calls an internal `Downsample2x2(ReadOnlySpan<byte> src, Span<byte> dst, int qx, int qy, TileFormat format, SimdWidth width)`; `Matrix3` gains an internal `Vector128<float>` `Apply` beside its 256-bit one; `ColorRows` gains a `Vector128<float>` overload of each helper that has a `Vector256<float>` one (`Load`, `Store`, `Max`, `Min`, `Clamp`, `Gather` with `Vector128<int>`, `SampleUnitLut`, `PerLane`, `Decode`, `Encode`) and the scalar `MaxScalar(float x, float y)` and `MinScalar(float x, float y)` of the row-12 rule (spec §3.5).

**C11. Workflow steps.** Pool (`.github/workflows/portable-tests.yml`, job `linux`): step `Publish the AOT test app`, id `aot`, and step `AOT tests (linux-x64)`, after `Corpus tests` and before `Start database servers`. Dispatch (`.github/workflows/ci.yml`): boolean input `aot`, job `aot`, and the steps `AOT tests (win-x64)`, `AOT tests (win-x64, x86-64-v3)`, `AOT tests (linux-arm64)` and `AOT tests (osx-arm64)`. Each run step passes `--minimum-expected-checks <N>` with `N` equal to `CheckRegistry.All.Count`. Results: `test-results/aot/aot.trx` on the pool; `test-results/aot/<rid>[-v3]/aot.trx` on the hosted legs.

## Assumptions (evidence)

- All of core, rooted, publishes with NativeAOT at zero warnings and runs on linux-x64 — spec `## Riskiest assumption` (a scratch probe on 2026-11-29: 46 s, `memory.peak` 3.4 GiB, a 32 MB binary that ran); unverified in the real project — Task 1 verifies it. The other three platforms are unverified until the `aot=true` dispatch (A18).
- `TreatWarningsAsErrors` turns a trim or AOT warning into an error with no binary — the data app's spec, A12 there; unverified here — Task 1 verifies it with a deliberate IL2026.
- A test project may reference an executable project that sets `PublishAot` and read its internals — `tests/Darkraise.Tests/Darkraise.Tests.csproj:29` references `Darkraise.Benchmarks`, which grants internals to `Darkraise.Tests` (`tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj:23-25`).
- The data app is not on `master` (`tests/Darkraise.Data.AotTests` absent, read 2026-11-29), and its plan's writer takes `SuiteResult`, not `TrxResult` (`docs/dforge/plans/2026-11-29-data-aot-test-app.md`, C8). So this epic writes its own `TrxReport.cs` to C6 and adds register row 8 asking the data epic to link it (spec §3.1).
- `tools/ci-summary.py` reads a `UnitTestResult` with no `TestDefinitions` entry by its `testName`, and its table row is `| <suite> | <total> | <passed> | <failed> | <skipped> | <n> s |` — `tools/ci-summary.py:23-32` and `:47-58`, read 2026-11-29.
- xUnit's VSTest-syntax filter accepts `(A|B)&Category!=X` — `tools/test.sh:66-92` builds exactly that form.
- The primitives already have separate `*Scalar`, `*V128` and `*V256` methods (for example `JpegFdct.Islow8x8Scalar`, `Islow8x8V128`, `Islow8x8V256`, `src/Darkraise/Imaging/Codecs/Dct/JpegFdct.cs:37-53`), so their checks call them directly; `InvertKernel` has `ProcessRow`, `ProcessRowV128`, `ProcessRowV256` (`src/Darkraise/Imaging/Kernels/InvertKernel.cs:11-28`).
- The engine kernels that take whole arrays (`SpatialKernels.B3Smooth(float[] src, …)` and the other `float[]` kernels) index them from 0 through bounds-checked spans (`new ReadOnlySpan<float>(a, index, Lanes)`, `SpatialKernels.cs:99-101`), so a write before index 0 throws and fails the check; their buffers use `Guarded<T>.Trailing` (guard after the body only). `CompositeKernels` uses `MemoryMarshal.GetReference` refs over spans (`CompositeKernels.cs:38-40`), so its buffers are guarded on both sides. Deviation from spec §3.4 ("at least 64 guard bytes on each side"), recorded here: a kernel that takes a whole array indexed from 0 gets the trailing guard only, because no array offset exists to put a leading guard in, and the runtime's bounds check already fails a write before index 0.
- A8 also excludes `CheckContext.Dispose`, which deletes the directories `CreateTempDirectory` made; the spec's A8 names only `CreateTempDirectory`, and the deletion has to live somewhere outside the checks.
- `EngineRuntime.Create(EngineOptions)` (`src/Darkraise/Imaging/EngineRuntime.cs:108`), `EngineOptions.ScratchDirectory`, `ApplicationName` and `Recovery` (`EngineOptions.cs:12-20`) and `RecoveryOptions.RecoveryDirectory` (`Recovery/RecoveryManager.cs:18`) exist. `ApplicationPaths.Validate` accepts `darkraise-aot`: it allows ASCII letters, digits and `-` (`src/Darkraise/Imaging/ApplicationPaths.cs:18`, read 2026-11-29).
- `tools/ci-tool-check.sh` takes `pkg:<module>=<apt package>` specs (`tools/ci-tool-check.sh:8`).
- Hosted billing counts as restored only when the owner has said so (in the conversation, the ledger, or a register note): no command reads the account's billing state without an extra token scope, and the spec allows the early run "only if hosted billing has been restored by then; otherwise none" — decision `Early CI: first`, consented 2026-11-29. Task 9 step 6 applies it.
- Plan review round 1 (judge-opus) scored executability 13, borderline: its six Important findings (helper rule, short `Floats`, the Task 9 count, the early-CI condition, Task 17's order, the red steps behind `&&`) were fixed in the plan; no second round runs, since it returned no Critical finding and no score of 8 or below.
- Task check, rule 3: `docs/dforge/gates.md` has no gate with `Tier: task`, and the full suite is a pool run.

## Task index

1. The project, the platform line and the publish probe
2. Command line, check host and results file
3. Module checks and the JIT runner
4. The SIMD harness
5. The primitives' SIMD checks
6. Pool steps and the aot dispatch
7. Repeated expect-step and gate 9
8. Row 12: one Max and Min rule
9. ColorRows and Matrix3 128-bit paths
10. Compositing kernels' 128-bit paths
11. Develop plan rows' 128-bit paths
12. Spatial kernels' 128-bit paths
13. Sharpening and noise reduction 128-bit paths
14. Coarse and packing kernels' 128-bit paths
15. The module guard
16. The SIMD guard and the dispatch rule
17. Documentation, registers and gates

---

### Task 1: The project, the platform line and the publish probe

**Files:**
- Create: `tests/Darkraise.AotTests/Darkraise.AotTests.csproj`
- Create: `tests/Darkraise.AotTests/Program.cs`
- Create: `tests/Darkraise.AotTests/Platform.cs`
- Modify: `Darkraise Framework.slnx`
- Modify: `src/Darkraise/Darkraise.csproj`
- Modify: `tests/Darkraise.Tests/Darkraise.Tests.csproj`
- Create: `tests/Darkraise.Tests/Aot/AotProjectGuard.cs`
- Test: `tests/Darkraise.Tests/Aot/AotProjectTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: the project and its publish (C1, C2), `Platform` (C4).

**Items:** 2026-11-29-aot-matrix#7
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

`AotProjectGuard` (test project, `internal static`, namespace `Darkraise.Tests.Aot`) holds two pure functions: `IReadOnlyList<string> SettingProblems(string name, XDocument project)` and `IReadOnlyList<string> SourceProblems(string name, string source)`.

- `tests/Darkraise.Tests/Aot/AotProjectTests.cs::The_app_is_a_plain_native_aot_host` (unit): given the app's project file, found from the repository root, asserts it has no `PackageReference` and no `IlcInstructionSet`; exactly one each of `PublishAot`, `IsAotCompatible` and `TreatWarningsAsErrors`, each `true`; exactly one `ProjectReference`, whose file name is `Darkraise.csproj`; a `TrimmerRootAssembly` whose `Include` is `Darkraise`; that `typeof(Darkraise.AotTests.Program).Assembly` references no assembly whose name starts with `xunit`; and that `Darkraise Framework.slnx` holds a `Project` whose `Path` is `tests/Darkraise.AotTests/Darkraise.AotTests.csproj`; fails today because the project does not exist.
- `tests/Darkraise.Tests/Aot/AotProjectTests.cs::A_setting_that_switches_trim_or_aot_warnings_off_is_reported` (unit): given `AotProjectGuard.SettingProblems("x", project)` over in-memory projects, asserts exactly `x: NoWarn names IL2026` for `<NoWarn>$(NoWarn);IL2026</NoWarn>`; exactly `x: WarningsNotAsErrors names IL3050` for `<WarningsNotAsErrors>IL3050</WarningsNotAsErrors>`; exactly `x: sets <name>` for each of `SuppressTrimAnalysisWarnings`, `EnableTrimAnalyzer`, `EnableAotAnalyzer`, `IlcTreatWarningsAsErrors` and `ILLinkTreatWarningsAsErrors` present with any value; and no problem for `<NoWarn>$(NoWarn);CA1707;xUnit1051</NoWarn>`; fails today because `AotProjectGuard` does not exist.
- `tests/Darkraise.Tests/Aot/AotProjectTests.cs::An_assembly_wide_suppression_is_reported` (unit): given `AotProjectGuard.SourceProblems("x.cs", source)`, asserts exactly `x.cs: suppresses a warning for the whole assembly or module` for `[assembly: UnconditionalSuppressMessage("Trimming", "IL2026")]`, for `[module: System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050")]` and for `[assembly: CLSCompliant(false), UnconditionalSuppressMessage("Trimming", "IL2026")]`; and no problem for a method carrying `[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "j")]` or for `[assembly: InternalsVisibleTo("Darkraise.Tests")]`; fails today because `AotProjectGuard` does not exist.
- `tests/Darkraise.Tests/Aot/AotProjectTests.cs::Neither_assembly_switches_trim_or_aot_warnings_off` (unit): given the app's project file, `src/Darkraise/Darkraise.csproj`, `tests/Directory.Build.props` and the root `Directory.Build.props`, asserts `SettingProblems` returns nothing for each; and given every `.cs` file under `tests/Darkraise.AotTests` and `src/Darkraise` outside `bin` and `obj`, asserts `SourceProblems` returns nothing for each and that at least one file was read in each directory; fails today because the app's directory does not exist.
- `tests/Darkraise.Tests/Aot/AotProjectTests.cs::The_platform_line_names_the_widths_and_the_isa_flags` (unit): asserts `new Platform("linux-x64", true, false, [new("Ssse3", true), new("Sse41", true), new("Avx2", false)]).Describe(3)` equals `darkraise-aot: linux-x64, Vector128+ Vector256-, Ssse3+ Sse41+ Avx2-, 3 checks`; `new Platform("osx-arm64", true, false, [new("AdvSimd", true), new("AdvSimd.Arm64", true)]).Describe(0)` equals `darkraise-aot: osx-arm64, Vector128+ Vector256-, AdvSimd+ AdvSimd.Arm64+, 0 checks`; and `new Platform("x", false, false, []).Describe(1)` equals `darkraise-aot: x, Vector128- Vector256-, 1 checks`; fails today because `Platform` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check.
Expected: the build fails with CS0234 or CS0246 for `Darkraise.AotTests` and CS0103 for `AotProjectGuard`.

- [ ] **Step 3: Implement**

1. Write the project file exactly as C1 gives it; add it to `Darkraise Framework.slnx` and reference it from `tests/Darkraise.Tests/Darkraise.Tests.csproj` as C1 says; add the `darkraise-aot` grant to `src/Darkraise/Darkraise.csproj`.
2. `Platform.cs`: `Platform`, `IsaFlag`, `Current()` and `Describe` as C4 gives them.
3. `Program.cs`: `Main` writes `Platform.Current().Describe(0)` plus `\n` to standard output and returns 0. Task 2 replaces this body.
4. `AotProjectGuard.SettingProblems`: over every element of the document, by local name: a `NoWarn` or `WarningsNotAsErrors` whose value matches `\bIL[23]\d{3}\b` gives `<name>: <element> names <code>` for each code; an element named one of the five switches gives `<name>: sets <element>`. `AotProjectGuard.SourceProblems`: a match of `\[\s*(assembly|module)\s*:[^\]]*UnconditionalSuppressMessage` gives the one problem text of the test.
5. Publish probe on the dev host (C2), with no other build running. Record each result in the ledger:
   - The publish succeeds and its log holds no warning; `"$AOT_OUT/darkraise-aot"` prints a line starting `darkraise-aot: linux-x64, Vector128+ Vector256-,` and exits 0. Record the publish's wall time and the scope's `memory.peak`.
   - Warnings are errors: copy `Program.cs` to `$AOT_OUT/Program.cs.saved`, add to `Main` the statement `_ = System.Text.Json.JsonSerializer.Serialize(new object());` (that overload carries `RequiresUnreferencedCode` and `RequiresDynamicCode`), and publish into a second `mktemp -d` directory: the publish fails, its log names IL2026 as an error, and the directory holds no `darkraise-aot`. Copy the saved file back and confirm with `cmp` that the two are equal.
   - If the first publish fails or warns, stop and debug with dforge:systematic-debugging before any later task: the design rests on it (spec `## Riskiest assumption`).

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: the five tests of `AotProjectTests` pass with the rest of the filtered suite.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.AotTests tests/Darkraise.Tests/Aot
git add tests/Darkraise.AotTests tests/Darkraise.Tests/Aot tests/Darkraise.Tests/Darkraise.Tests.csproj src/Darkraise/Darkraise.csproj "Darkraise Framework.slnx"
git commit -m "feat(aot): add the native aot check app project"
```

### Task 2: Command line, check host and results file

**Files:**
- Create: `tests/Darkraise.AotTests/Check.cs` (`Check`, `CheckFailedException`, `CheckContext`)
- Create: `tests/Darkraise.AotTests/CheckArguments.cs`
- Create: `tests/Darkraise.AotTests/CheckHost.cs`
- Create: `tests/Darkraise.AotTests/TrxReport.cs`
- Create: `tests/Darkraise.AotTests/CheckRegistry.cs` (an empty `All` until Task 3)
- Modify: `tests/Darkraise.AotTests/Program.cs`
- Create: `tools/tests/fixtures/trx/aot.trx`
- Test: `tests/Darkraise.Tests/Aot/CheckArgumentsTests.cs`, `tests/Darkraise.Tests/Aot/CheckHostTests.cs`, `tools/tests/test_ci_summary.py`

**Interfaces:**
- Consumes: `Platform` (C4).
- Produces: `Check`, `CheckContext` (C3), `CheckArguments` (C5), `TrxReport` (C6), `CheckHost` (C7).

**Items:** 2026-11-29-aot-matrix#7
**Depends on:** Task 1
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

The host tests use three fake checks: `Check("Fake/A", "passes", _ => { })`, `Check("Fake/A", "fails", c => c.Require(false, "wrong\nsecond line"))` and `Check("Fake/B", "throws", _ => throw new InvalidOperationException("boom"))`; the platform `new Platform("linux-x64", true, false, [])`; and a clock whose k-th reading (k from 0) is `2026-11-29T12:00:00Z` plus `0.25 * k` seconds.

- `tests/Darkraise.Tests/Aot/CheckArgumentsTests.cs::Every_option_parses` (unit): asserts `Parse([])` is `([], null, null, 0)`; `Parse(["--module", "IO", "--module", "Imaging/Pixels"]).Modules` is `["IO", "Imaging/Pixels"]`; `--expect none`, `v128`, `v256`, `v128,v256` and `v256,v128` give `(false, false)`, `(true, false)`, `(false, true)`, `(true, true)`, `(true, true)`, and `ExpectedWidths.ToString()` of those is `none`, `v128`, `v256`, `v128,v256`, `v128,v256`; `--results out/a.trx` gives that path; `--minimum-expected-checks 41` gives 41; fails today because `CheckArguments` does not exist.
- `tests/Darkraise.Tests/Aot/CheckArgumentsTests.cs::A_usage_error_returns_null` (unit, theory): asserts `Parse` returns `null` for each of `["--verbose"]`, `["IO"]`, `["--module"]`, `["--expect"]`, `["--expect", "v512"]`, `["--expect", "v128,v128"]`, `["--expect", ""]`, `["--expect", "none", "--expect", "v128"]`, `["--results", "a", "--results", "b"]`, `["--minimum-expected-checks", "-1"]`, `["--minimum-expected-checks", "x"]` and `["--minimum-expected-checks", "1", "--minimum-expected-checks", "2"]`; fails today because `CheckArguments` does not exist.
- `tests/Darkraise.Tests/Aot/CheckHostTests.cs::A_usage_error_exits_2_and_runs_nothing` (unit): given `Run(["--expect", "v512", "--results", <temp>/r.trx], fakes, …)`, asserts exit 2, `error` is exactly `CheckArguments.Usage + "\n"`, `output` is empty and no file exists at `<temp>/r.trx`; fails today because `CheckHost` does not exist.
- `tests/Darkraise.Tests/Aot/CheckHostTests.cs::A_run_prints_every_result_and_fails_on_one_failure` (unit): given `Run([], fakes, …)`, asserts exit 1 and `output` exactly `darkraise-aot: linux-x64, Vector128+ Vector256-, 3 checks\npass Fake/A passes 0.25 s\nFAIL Fake/A fails 0.25 s\n  wrong\n  second line\nFAIL Fake/B throws 0.25 s\n  InvalidOperationException: boom\nresult: 1 passed, 2 failed\n`, and `error` exactly `start Fake/A passes\nstart Fake/A fails\nstart Fake/B throws\n`; and with only the first fake, exit 0 and the last line `result: 1 passed, 0 failed`; fails today because `CheckHost` does not exist.
- `tests/Darkraise.Tests/Aot/CheckHostTests.cs::Module_selects_by_prefix_and_the_minimum_counts_what_ran` (unit): given `Run(["--module", "Fake/B"], fakes, …)`, asserts the first line ends `, 1 checks` and only `Fake/B throws` ran; given `Run(["--module", "Fake/A", "--minimum-expected-checks", "3"], [first fake, second fake] with the second replaced by a passing check, …)`, asserts exit 1 and the last line `ran 2 checks, expected at least 3`; and with `--minimum-expected-checks 2`, exit 0 and no `ran` line; fails today because `CheckHost` does not exist.
- `tests/Darkraise.Tests/Aot/CheckHostTests.cs::Expect_fails_before_any_check_when_the_widths_differ` (unit): given the platform `(true, false)` and `["--expect", "v128,v256"]`, asserts exit 1, `error` exactly `darkraise-aot: expected widths v128,v256, found v128\n` with no `start` line, and `output` only the first line; given `["--expect", "v128"]`, asserts the checks ran; fails today because `CheckHost` does not exist.
- `tests/Darkraise.Tests/Aot/CheckHostTests.cs::The_results_file_is_the_fixture` (unit): given `Run(["--results", <temp>/sub/aot.trx], fakes, …)`, asserts `XNode.DeepEquals` of `XDocument.Load` of that file and of `tools/tests/fixtures/trx/aot.trx` (found from the repository root), and that no `aot.trx.tmp` is left; fails today because `CheckHost` and the fixture do not exist.
- `tests/Darkraise.Tests/Aot/CheckHostTests.cs::An_unwritable_results_path_exits_1_before_any_check` (unit): given a results path whose parent is an existing regular file, asserts exit 1, `output` empty, and `error` exactly one line starting `darkraise-aot: cannot write ` and no `start` line; fails today because `CheckHost` does not exist.
- `tools/tests/test_ci_summary.py::test_reads_the_aot_fixture` (unit, a new method in the existing test class): given `--suite aot=<a temporary directory holding a copy of tools/tests/fixtures/trx/aot.trx>`, asserts the printed table holds a line starting `| aot | 3 | 1 | 2 | 0 |`; fails today because the fixture does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check's two halves separately (its `&&` would stop at the Python failure): first `timeout 300 python3 -m unittest discover -s tools/tests`, then the rest of the Task check from `systemd-run`.
Expected: `test_reads_the_aot_fixture` errors on the missing fixture; the build fails with CS0103 or CS0246 for `CheckArguments`, `CheckHost` and `Check`.

- [ ] **Step 3: Implement**

1. `Check.cs`: `Check`, `CheckFailedException` and `CheckContext` as C3 gives them.
2. `CheckArguments.cs` as C5 gives it; the `--expect` value is split on `,` with no trimming.
3. `TrxReport.cs` as C6 gives it, in namespace `Darkraise.Testing.Trx`. Commit the fixture exactly as C6 gives it, with LF line ends.
4. `CheckHost.cs` as C7 gives it; it builds `TrxResult(<Module> <Name>, Passed|Failed, duration, message)` per check.
5. `Program.Main`: `return CheckHost.Run(args, CheckRegistry.All, Platform.Current(), Console.Out, Console.Error, () => DateTimeOffset.UtcNow);`, with a `CheckRegistry` (C3) whose `All` is an empty list until Task 3 adds the module calls.
6. Add row 8 to `docs/dforge/registers/2026-11-29-aot-matrix.md`: `bash <plugin-root>/scripts/register add docs/dforge/registers/2026-11-29-aot-matrix.md "Data epic 7: link tests/Darkraise.AotTests/TrxReport.cs (TrxResult input, namespace Darkraise.Testing.Trx) instead of a second writer" --state deferred --note "the data app's writer takes SuiteResult; the data session decides when its app links this file"`.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: `CheckArgumentsTests`, `CheckHostTests` and `test_reads_the_aot_fixture` pass.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.AotTests tests/Darkraise.Tests/Aot
git add tests/Darkraise.AotTests tests/Darkraise.Tests/Aot tools/tests/fixtures/trx/aot.trx tools/tests/test_ci_summary.py
git add -f docs/dforge/registers/2026-11-29-aot-matrix.md
git commit -m "feat(aot): add the check host and results file"
```

### Task 3: Module checks and the JIT runner

**Files:**
- Modify: `tests/Darkraise.AotTests/CheckRegistry.cs` (replacing Task 2's empty list)
- Create: `tests/Darkraise.AotTests/Modules/IoChecks.cs`
- Create: `tests/Darkraise.AotTests/Modules/CodecChecks.cs`
- Create: `tests/Darkraise.AotTests/Modules/PixelChecks.cs`
- Create: `tests/Darkraise.AotTests/Modules/EngineChecks.cs`
- Test: `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs`, `tests/Darkraise.Tests/Aot/CheckIsolationTests.cs`

**Interfaces:**
- Consumes: `Check`, `CheckContext` (C3), `CheckHost` (C7).
- Produces: `CheckRegistry.All` and the module names (C3), the JIT runner (C8).

**Items:** 2026-11-29-aot-matrix#5, 2026-11-29-aot-matrix#1
**Depends on:** Task 2
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs::Every_check_passes_under_the_jit` (unit, theory): as C8 gives it; with `MemberData` over `CheckRegistry.All`, it has no rows today, so it fails today because the theory has no data (xUnit reports a theory without data as a failure).
- `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs::The_module_checks_exist` (unit): asserts `CheckRegistry.All` holds at least one check with each module `IO`, `IO/Bits`, `IO/Compression`, `IO/Containers`, `Imaging/Codecs`, `Imaging/Codecs/Png`, `Imaging/Codecs/Bmp`, `Imaging/Codecs/Gif`, `Imaging/Pixels` and `Imaging`; that `(Module, Name)` pairs are distinct; and that every module of `CheckRegistry.All` names an existing folder under `src/Darkraise`; fails today because the registry is empty.
- `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs::A_wrong_expectation_fails_its_check` (unit): given the PNG round-trip check's body run through `CheckHost` with a `PixelBuffer` whose pixel at (0, 0) is changed after encoding (through the internal seam `CodecChecks.RoundTrip(CheckContext context, PixelBuffer source, Action<PixelBuffer> afterDecode)`, which compares the decode with `source` after `afterDecode` runs on it), asserts exit 1 and a `FAIL Imaging/Codecs/Png` line; fails today because `CodecChecks` does not exist.
- `tests/Darkraise.Tests/Aot/CheckIsolationTests.cs::No_check_reaches_the_file_system_or_the_network` (unit): over every method and constructor of every type of `typeof(Darkraise.AotTests.Program).Assembly`, compiler-generated nested types folded into their declaring type, using `IlTypeReferences.Members`, asserts that only `TrxReport`, `Program`, `CheckContext.CreateTempDirectory` and `CheckContext.Dispose` reference a member of `System.IO.File`, `FileStream`, `Directory`, `FileInfo` or `DirectoryInfo` or of any type in a `System.Net` namespace; and that the only method referencing `EngineRuntime.Create` is `EngineChecks.CreateRuntime`; fails today because `EngineChecks` does not exist.
- `tests/Darkraise.Tests/Aot/CheckIsolationTests.cs::The_engine_runtime_lives_in_the_check_directory` (unit): given `EngineChecks.OptionsFor(dir)` for a temporary `dir`, asserts `ScratchDirectory` and `Recovery.RecoveryDirectory` are both under `dir` and `ApplicationName` is `darkraise-aot`; and that `EngineChecks.CreateRuntime(dir)` returns a runtime that disposes without throwing; fails today because `EngineChecks` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check.
Expected: the build fails with CS0103 for `CodecChecks` and `EngineChecks`.

- [ ] **Step 3: Implement**

1. `CheckRegistry` as C3 gives it, calling the four module classes (the `SimdChecks.Register` call is added by Task 5).
2. `IoChecks.Register` adds the checks of spec §3.3's `IO`, `IO/Bits`, `IO/Compression` and `IO/Containers` rows: `Crc32` of the ASCII bytes of `"123456789"` is `0xCBF43926`; `ByteSource` reads at offsets 0, 1, 4095, 4096 and the last byte agree between a memory source and a `MemoryStream` source of the same 10,000 seeded bytes; `LsbBitWriter`/`LsbBitReader` and `MsbBitWriter`/`MsbBitReader` round-trip 1,000 seeded values of every width 1 to 32; `BoolEncoder`/`BoolDecoder` and `LzwEncoder`/`LzwDecoder` round-trip 10,000 seeded bytes; codes built by `HuffmanCodeBuilder` from seeded symbol counts decode through `HuffmanDecodeTable` back to the symbols; `QmDecoder` decodes the ITU-T T.81 Annex K.4 test sequence exactly as `tests/Darkraise.Tests/IO/Compression/QmDecoderTests.cs` does (copy its input and expected bytes); a TIFF IFD written by `TiffIfdWriter` reads back through `TiffReader` with the same tags and values; a RIFF stream and an ISOBMFF/HEIF stream built in the check parse through `RiffReader` and `IsoBmffReader` to the chunks, boxes and items they hold. Use the same APIs the existing tests under `tests/Darkraise.Tests/IO/` use.
3. `CodecChecks.Register` adds, per spec §3.3: `Imaging/Codecs/Png` (every pixel format `PngCodec` accepts round-trips a 37×23 seeded image exactly through `CodecRegistry.Encode` and `DecodeToBuffer`, and `DecodeRegion` of the rectangle (5, 3, 17, 11) equals that rectangle of the full decode; built on `RoundTrip`); `Imaging/Codecs/Bmp` (a 24-bit file and a 32-bit `BI_BITFIELDS` file with a 108-byte header, both built in memory, decode to the pixels written, alpha included, and `DecodeRegion` as above); `Imaging/Codecs/Gif` (an image of at most 255 opaque colours encoded with dithering off is parsed in the check, its LZW data decoded with `LzwDecoder`, and the palette lookups equal the source); `Imaging/Codecs` (`CodecRegistry.CreateDefault()` resolves each of the three codecs by signature, and its codec list is exactly `PngCodec`, `BmpCodec` and `GifCodec` by type).
4. `PixelChecks.Register` adds `Imaging/Pixels` checks: every `PixelConverter` conversion pair the three codecs use converts a seeded row and, where lossless, converts back exactly; `PixelBuffer` rows and strides address the expected bytes for a buffer with padding.
5. `EngineChecks`: `OptionsFor(string directory)` returns `EngineOptions` with `ScratchDirectory = <directory>/scratch`, `Recovery = new RecoveryOptions { RecoveryDirectory = <directory>/recovery }` and `ApplicationName = "darkraise-aot"`; `CreateRuntime(string directory)` returns `EngineRuntime.Create(OptionsFor(directory))`. The `Imaging` check takes `context.CreateTempDirectory()`, creates the runtime there, builds a 64×48 document with two seeded pixel layers (distinct names, the second with a non-normal blend mode), saves it as `.dfp` in the directory, reopens it, asserts the layers, names, blend modes and pixels are the same and that a composite render of the reopened document equals that of the original, and disposes both documents and the runtime in `finally`.
6. Raise nothing in the workflows yet: Task 6 adds the steps with the count at that time.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: `CheckRegistryTests` (one theory row per check) and `CheckIsolationTests` pass. Then publish (C2) and run `"$AOT_OUT/darkraise-aot"`: exit 0, every line `pass`; record the count in the ledger.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.AotTests tests/Darkraise.Tests/Aot
git add tests/Darkraise.AotTests tests/Darkraise.Tests/Aot
git commit -m "feat(aot): add the module checks"
```

### Task 4: The SIMD harness

**Files:**
- Create: `tests/Darkraise.AotTests/Simd/Guarded.cs`
- Create: `tests/Darkraise.AotTests/Simd/SimdHarness.cs` (`SimdHarness`, `NaNRule`)
- Test: `tests/Darkraise.Tests/Aot/SimdHarnessTests.cs`

**Interfaces:**
- Consumes: `CheckContext`, `CheckHost` (C3, C7).
- Produces: `Guarded<T>`, `NaNRule`, `SimdHarness` (C9), used by every SIMD check.

**Items:** 2026-11-29-aot-matrix#2
**Depends on:** Task 2
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

Each fake kernel copies its source into its destination at every width, except where a test says otherwise; each fake check runs it at the three widths over `Guarded<float>.Copy` buffers of 64 elements whose element 37 is `1.0f`, then calls `Agree`, `Intact` and `Unchanged` with the label `fake`, and runs through `CheckHost.Run([], [check], …)`.

- `tests/Darkraise.Tests/Aot/SimdHarnessTests.cs::A_differing_lane_is_reported` (unit): the fake's `V128` adds one ulp to element 37; asserts exit 1 and the message line `  fake: V128 differs from Scalar at element 37: 0x3F800000 / 0x3F800001`; fails today because `SimdHarness` does not exist.
- `tests/Darkraise.Tests/Aot/SimdHarnessTests.cs::A_write_past_the_destination_is_reported` (unit): the fake's `V256` also writes `0f` to `Array[Offset + Body.Length]`; asserts exit 1 and the message `  fake: V256 wrote outside its destination`; and, for a `V256` that writes `Array[Offset - 1]`, the same message; fails today because `Guarded<T>` does not exist.
- `tests/Darkraise.Tests/Aot/SimdHarnessTests.cs::A_changed_source_is_reported` (unit): the fake's `V128` writes `2f` into source element 3; asserts exit 1 and the message `  fake: V128 changed its source`; fails today because `SimdHarness` does not exist.
- `tests/Darkraise.Tests/Aot/SimdHarnessTests.cs::The_nan_rule_relaxes_only_mixed_float_runs` (unit): asserts `RuleFor` is `BitExact` for `[1f, NaN(0x7FC00000)]`, for `[1f, 2f]`, and for `[NaN(0x7FC00000), NaN(0x7FC12345)]` with `moveOrSelect: true`; `NaNWhereScalarIsNaN` for `[NaN(0x7FC00000), NaN(0x7FC12345)]` and for `[NaN(0x7FC00000), +∞]`; and that `Agree` under `NaNWhereScalarIsNaN` passes scalar `0x7FC00000` against other `0x7FC12345` but fails scalar `1f` against other `0x3F800001`, and under `BitExact` fails the NaN pair; fails today because `SimdHarness` does not exist.
- `tests/Darkraise.Tests/Aot/SimdHarnessTests.cs::The_inputs_hold_the_edge_values_and_repeat_per_seed` (unit): asserts `Floats(new Random(1), 10_000, mixed: true)` holds the bit patterns of `+0`, `-0`, `+∞`, `-∞`, `0x7FC00000`, `0x7FC12345`, `float.Epsilon`, `float.MaxValue` and `-float.MaxValue`; with `mixed: false` it holds no infinity and no NaN pattern but `0x7FC00000`; two calls with `new Random(1)` give equal arrays; `Floats(new Random(1), 2, mixed: true)` is exactly the bits of `[+0, -0]`, `Floats(new Random(1), 0, mixed: false)` is empty, and `Floats(new Random(1), 9, mixed: true)` is the nine edge inputs in order; `Integers<short>(new Random(1), 100)` holds `short.MinValue`, `short.MaxValue` and `0`; and `Lengths(8)` is 0 to 17; fails today because `SimdHarness` does not exist.
- `tests/Darkraise.Tests/Aot/SimdHarnessTests.cs::Guards_surround_the_body` (unit): asserts `Guarded<float>.Copy([1f, 2f, 3f])` has `Body` `[1, 2, 3]`, `Offset * 4 >= 64`, `(Array.Length - Offset - 3) * 4 >= 64`, every guard byte `0xA5` and `GuardsIntact`; that `GuardsIntact` turns false after a write to `Array[Offset - 1]` or `Array[Offset + 3]`; that `Guarded<byte>.Zeroed(5).Body` is five zeros; and that `Guarded<float>.Trailing([1f]).Offset` is 0 with at least 64 guard bytes after the body; fails today because `Guarded<T>` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check.
Expected: the build fails with CS0246 for `Guarded<>` and CS0103 for `SimdHarness`.

- [ ] **Step 3: Implement**

1. `Guarded<T>` as C9 gives it: the guard length in elements is `ceil(64 / sizeof(T))`; guard bytes are written and checked through `MemoryMarshal.AsBytes` over the guard ranges.
2. `SimdHarness` as C9 gives it. `Floats` draws every value from the given `Random` in a fixed order, then writes the edge values at positions drawn from it, so one seed always gives one array. Bits are compared through `MemoryMarshal.AsBytes` per element; the hex in a message is the element's bytes read as a little-endian unsigned integer, upper case, `0x` and two digits per byte.
3. `NaNRule` in `SimdHarness.cs`.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: the six tests of `SimdHarnessTests` pass.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.AotTests tests/Darkraise.Tests/Aot
git add tests/Darkraise.AotTests tests/Darkraise.Tests/Aot
git commit -m "feat(aot): add the simd check harness"
```

### Task 5: The primitives' SIMD checks

**Files:**
- Create: `tests/Darkraise.AotTests/Modules/SimdChecks.cs` (`Register`, calling one method per family)
- Create: `tests/Darkraise.AotTests/Modules/SimdChecks.Primitives.cs`
- Modify: `tests/Darkraise.AotTests/CheckRegistry.cs` (the `SimdChecks.Register` call)
- Modify (remove the moved methods and the helpers only they use): `tests/Darkraise.Tests/Imaging/Codecs/Dct/JpegIdctSimdTests.cs`, `tests/Darkraise.Tests/Imaging/Codecs/Dct/JpegFdctTests.cs`, `tests/Darkraise.Tests/Imaging/Pixels/JpegKernelSimdTests.cs`, `tests/Darkraise.Tests/Imaging/Pixels/PixelConverterSimdTests.cs`, `tests/Darkraise.Tests/Imaging/Pixels/YCbCrMatrixTests.cs`, `tests/Darkraise.Tests/Imaging/Kernels/KernelDispatchTests.cs`, `tests/Darkraise.Tests/Imaging/shared-codec-primitives.acceptance.cs`
- Test: `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs`

**Interfaces:**
- Consumes: `SimdHarness`, `Guarded<T>` (C9), `CheckRegistry` (C3).
- Produces: the primitives' checks; the `SimdChecks` partial class each later kernel task adds a family file to.

**Items:** 2026-11-29-aot-matrix#2
**Depends on:** Task 4
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

Moved width comparisons (A22; paths are under `tests/Darkraise.Tests/Imaging/`). Each check carries the inputs, seeds and sizes of every method moved into it, and in addition runs the C9 length sweep with guarded buffers, the edge inputs and at least 10,000 seeded inputs.

| Moved method | Check (module, name) | Inputs carried |
|---|---|---|
| `Codecs/Dct/JpegIdctSimdTests.cs::Vector_paths_equal_scalar` | `Imaging/Codecs/Dct`, `simd JpegIdct.Islow8x8` | `Random(8)`, 100,064 blocks, the 64-block `FillBlock` edge set, output stride 10 |
| `shared-codec-primitives.acceptance.cs::a12_idct_scalar_v128_and_v256_agree_over_100000_blocks` | same | `Random(1201)`, 100,000 blocks by `FillCoefficients` mode, every 17th block DC-only, stride 8 |
| `shared-codec-primitives.acceptance.cs::a12_idct_edge_inputs_agree_across_paths` | same | the 96 edge blocks (magnitude {1023, 2047} × multiplier {1, 2, 17, 255, 1000, 32767} × sign × 4 patterns) |
| `Codecs/Dct/JpegFdctTests.cs::Vector_paths_equal_scalar` | `Imaging/Codecs/Dct`, `simd JpegFdct.Islow8x8` and `simd JpegFdct.Quantize` | `Random(10)`, 100,064 blocks with the `FillBlock` edge set, `FillTable` tables, quantizer input from the scalar DCT |
| `shared-codec-primitives.acceptance.cs::a12_fdct_and_quantize_agree_across_paths_over_100000_blocks` | same | `Random(1202)`, 100,000 blocks, every 5th in -30000..30000, every 11th flat, tables 1..255 |
| `Pixels/JpegKernelSimdTests.cs::Vector_paths_equal_scalar` (10 cases) | `Imaging/Pixels`, `simd JpegColor.YCbCrToRgb`, `simd JpegColor.RgbToYCbCr`, `simd JpegResample.UpsampleH2V1Fancy`, `simd JpegResample.UpsampleH2V2Fancy`, `simd JpegResample.DownsampleH2V1`, `simd JpegResample.DownsampleH2V2` | `Random(11)`, 100,000 rows per case, widths 1..131, a quarter of samples at 0 or 255, down-sampler input lengths 1..(2·width+2) |
| `shared-codec-primitives.acceptance.cs::a12_ycbcr_rgb_conversions_agree_across_paths_for_every_layout_and_odd_widths` | `simd JpegColor.YCbCrToRgb`, `simd JpegColor.RgbToYCbCr` | `Random(1203)`, widths 1..70 up to 100,000 pixels, layouts Rgb, Rgba, Bgra, one row in 7 with Y = 255; alpha 255 for Rgba and Bgra |
| `shared-codec-primitives.acceptance.cs::a12_up_and_downsampling_agree_across_paths_for_odd_widths_and_row_ends` | the four `JpegResample` checks | `Random(1204)`, widths 2..89 up to 100,000 samples, one row in 9 all 255 or all 0, down-sampler input 2·width |
| `Pixels/YCbCrMatrixTests.cs::Vector_paths_equal_scalar` (2 cases) | `Imaging/Pixels`, `simd YCbCrMatrix.Convert` | `Random(12)`, 100,000 rows per output depth, widths 1..67, one row in 8 above the depth maximum |
| `shared-codec-primitives.acceptance.cs::a12_ycbcr_matrix_agrees_across_paths_for_every_depth_standard_and_range` | same | `Random(1205)`, the 48 configurations, widths 900..1099 |
| `Pixels/PixelConverterSimdTests.cs::Vector_paths_equal_scalar` (49 cases) | `Imaging/Pixels`, `simd PixelConverter.ConvertRows` | `Random(14)`, the 49 pairs, 25,000 calls × 4 rows, widths 1..131, padding 0..7 with the `0xCD` padding check |
| `shared-codec-primitives.acceptance.cs::a12_pixel_converter_8_bit_permutations_gray_expansion_and_depth_changes_agree_across_paths` | same | `Random(1206)`, the 18 pairs, 100,000 pixels each, widths 1..97, 20 rows, padding 0..4, destination `0x5A`; `CanConvert` true for each pair |
| `Codecs/Dct/JpegIdctSimdTests.cs::Isa_helpers_match_their_fallbacks` | `Imaging/Pixels`, `simd SimdOps.MultiplyAddAdjacent` and `simd SimdOps.Shuffle` | `Random(12)`, 100,000 rounds over the full `short` range, random bytes and indices |
| `shared-codec-primitives.acceptance.cs::a12_isa_specific_helpers_run_both_branches_and_assert_the_isa` (its comparison only) | same | `Random(1207)`, 100,000 rounds, every 50th round all `short.MinValue` |
| `Kernels/KernelDispatchTests.cs::ScalarV128V256_AreBitIdentical` (3 cases) | `Imaging/Kernels`, `simd InvertKernel.ProcessRow` | `Random(42)` bytes, lengths 1024, 1023 and 15 |
| `Kernels/KernelDispatchTests.cs::KernelRunner_MatchesScalarReference` | same (its one `KernelRunner<InvertKernel, NoArgs>.Run` call) | `Random(7)`, 4096 bytes |

`a12_isa_specific_helpers_run_both_branches_and_assert_the_isa` stays in the acceptance file with only its ISA-presence assertions (the shared-codec-primitives A12 clause "those tests fail on x64 when Ssse3 or Avx2 is unsupported and on arm64 when AdvSimd is"), renamed `a12_the_isa_specific_helpers_have_their_isa`. The `SimdOps` checks compare `Isa` with `Portable` at both widths whatever the host supports, since an unsupported ISA makes `Isa` take its fallback.

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs::The_module_checks_exist`**

- `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs::The_module_checks_exist` (unit): add that `CheckRegistry.All` contains the checks of the table's second column (fourteen names: `simd JpegIdct.Islow8x8`, `simd JpegFdct.Islow8x8`, `simd JpegFdct.Quantize`, the two `JpegColor`, the four `JpegResample`, `simd YCbCrMatrix.Convert`, `simd PixelConverter.ConvertRows`, the two `SimdOps` and `simd InvertKernel.ProcessRow`) with those modules; `Every_check_passes_under_the_jit` then gets one row for each; fails today because no SIMD check is registered.

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check.
Expected: `The_module_checks_exist` fails naming the first missing SIMD check.

- [ ] **Step 3: Implement**

1. `SimdChecks.Register` calls `RegisterPrimitives(checks)` (and each later family's method, added by its task).
2. `SimdChecks.Primitives.cs`: the fourteen checks of the table, each built on `SimdHarness` and `Guarded<T>` as C9 says, calling the per-width methods (`Islow8x8Scalar`, `Islow8x8V128`, `Islow8x8V256`, and so on) directly and also the dispatched entry, which must equal `Scalar`. Copy the input generators the moved methods use (`FillBlock`, `FillTable`, `FillCoefficients`, `Row`, `Samples`, `Pairs`, `RandomRow`, `Acc.RandomBytes`) into the check file as private helpers. `S` for each kernel is the largest per-iteration element count of its `V256` body (for example 64 input bytes for the 2:1 down-samplers, one block for a block kernel).
3. Delete the moved methods, and every helper only they used, from the seven test files; rename the ISA assertion method as above. Leave every method the inventory says stays (accuracy against double references, goldens, `DetectedLevel_*`, `a13_*`, `a14_*`, `a24`-`a32`).
4. Check that no test method left in the seven files calls two of a kernel's widths: `rg -n "V128\(|V256\(|Scalar\(|ProcessRowV" <the seven files>` shows only the kept accuracy tests' single-width oracle calls; record the output in the ledger.
5. Raise `--minimum-expected-checks` in the workflows only once Task 6 has added them.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: `The_module_checks_exist` and the fourteen new rows of `Every_check_passes_under_the_jit` pass; the kept tests of the seven files pass.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.AotTests tests/Darkraise.Tests/Aot tests/Darkraise.Tests/Imaging
git add tests/Darkraise.AotTests tests/Darkraise.Tests/Aot tests/Darkraise.Tests/Imaging
git commit -m "feat(aot): move the primitives' width checks"
```

### Task 6: Pool steps and the aot dispatch

**Files:**
- Modify: `.github/workflows/portable-tests.yml`
- Modify: `.github/workflows/ci.yml`
- Test: `tools/tests/test_workflows.py`, `tests/Darkraise.Tests/Aot/AotWorkflowTests.cs`

**Interfaces:**
- Consumes: the publish (C2), the command line (C5), `CheckRegistry.All` (C3).
- Produces: the step names, results paths and minimum (C11) that Task 7's gate 9 names.

**Items:** 2026-11-29-aot-matrix#6, 2026-11-29-aot-matrix#3, 2026-11-29-aot-matrix#1
**Depends on:** Task 5
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_workflows.py::WorkflowTests::test_pool_publishes_and_runs_the_aot_app` (unit): in `portable-tests.yml` job `linux`, asserts a step `Publish the AOT test app` with id `aot`, `if` `${{ !cancelled() && steps.build.outcome == 'success' }}`, `timeout-minutes` 15, whose `run` holds `tools/ci-tool-check.sh clang pkg:zlib=zlib1g-dev` and `dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -o "$RUNNER_TEMP/aot" -m:2`; a step `AOT tests (linux-x64)` with `if` `${{ !cancelled() && steps.aot.outcome == 'success' }}`, `timeout-minutes` 10, whose `run` holds `"$RUNNER_TEMP/aot/darkraise-aot"`, `--expect v128`, `--minimum-expected-checks` and `--results "$GITHUB_WORKSPACE/test-results/aot/aot.trx"`; that both come after `Corpus tests` and before `Start database servers`, and before `Publish the data test app` when the data epic has added that step (order, not adjacency); and that the `Summary` step's `run` holds `[ "${{ steps.aot.outcome }}" = success ]` and `--suite aot=test-results/aot`; fails today because neither step exists.
- `tools/tests/test_workflows.py::WorkflowTests::test_aot_dispatch_runs_three_hosted_legs` (unit): in `ci.yml`, asserts the boolean input `aot` with description `Also publish and run the NativeAOT test app on win-x64, linux-arm64 and osx-arm64` and default `false`; a job `aot` whose `if` is `github.event_name == 'workflow_dispatch' && inputs.aot && inputs.references == '' && !inputs.bench && inputs.fuzz == ''`, `timeout-minutes` 45, a matrix of exactly the legs `win-x64` on `windows-latest`, `linux-arm64` on `ubuntu-24.04-arm` and `osx-arm64` on `macos-latest`; checkout with `lfs: false`; `actions/setup-dotnet@v4` with `dotnet-version: 10.0.x`; a `tools/ci-tool-check.sh clang` step only on `linux-arm64`; the run steps `AOT tests (${{ matrix.rid }})` with `--expect v128` and `AOT tests (win-x64, x86-64-v3)` (win-x64 only) whose publish passes `-p:IlcInstructionSet=x86-64-v3` and whose run passes `--expect v128,v256`; publish directories `$RUNNER_TEMP/aot-${{ matrix.rid }}` and `$RUNNER_TEMP/aot-win-x64-v3`; results under `test-results/aot/${{ matrix.rid }}/aot.trx` and `test-results/aot/win-x64-v3/aot.trx`; an `actions/upload-artifact@v4` step named for `aot-${{ matrix.rid }}` with path `test-results/aot`; a summary with `--suite aot-${{ matrix.rid }}=` (and `aot-win-x64-v3=` on win-x64); and a `dotnet build-server shutdown` step under `always()`; fails today because the input and job do not exist.
- `tools/tests/test_workflows.py::WorkflowTests::test_aot_is_refused_beside_bench_and_fuzz` (unit): asserts the `bench` job's refusal condition and the `fuzz` job's `COMBINED` both include `inputs.aot`, their error texts name `aot`, the concurrency group contains `${{ inputs.aot }}`, and the `aot` job's condition holds `inputs.references == ''`; fails today because none mentions `aot`.
- `tests/Darkraise.Tests/Aot/AotWorkflowTests.cs::Every_leg_expects_every_registered_check` (unit): reads `.github/workflows/portable-tests.yml` and `.github/workflows/ci.yml` from the repository root, collects every `--minimum-expected-checks (\d+)`, and asserts at least one in the first file and at least two in the second, each equal to `CheckRegistry.All.Count`; fails today because neither file names the option.

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check's two halves separately (its `&&` would stop at the Python failure): first `timeout 300 python3 -m unittest discover -s tools/tests`, then the rest of the Task check from `systemd-run`.
Expected: the three workflow tests fail; `Every_leg_expects_every_registered_check` fails.

- [ ] **Step 3: Implement**

1. `portable-tests.yml`, job `linux`: insert the two steps of spec §3.7 after `Corpus tests` with a one-line comment that the native compiler runs before the database servers start; `N` is `CheckRegistry.All.Count` (count it from the JIT theory's rows). In `Summary`, add `if [ "${{ steps.aot.outcome }}" = success ]; then suites+=(--suite aot=test-results/aot); fi`.
2. `ci.yml`: the input `aot` after `fuzz_minutes`; the concurrency group gains `-${{ inputs.aot }}`; the `bench` refusal and the `fuzz` `COMBINED` gain `|| inputs.aot`, and their error texts name `aot`. The job `aot` as spec §3.7 gives it: matrix `include` entries carry `rid`, `os`, `exe` (`darkraise-aot.exe` on win-x64, else `darkraise-aot`) and `python` (`python` on win-x64, else `python3`); steps use `shell: bash`; the publish steps have `timeout-minutes: 15` and ids `publish` and `publish-v3`, the run steps `timeout-minutes: 10` and `if: ${{ !cancelled() && steps.publish.outcome == 'success' }}` (and `publish-v3`); the win-x64 v3 publish and run steps carry `if: matrix.rid == 'win-x64'` combined with that condition; upload with `if: always()` and `if-no-files-found: ignore`; the summary under `always()` with `continue-on-error: true`.
3. Run `tools/ci-tool-check.sh clang pkg:zlib=zlib1g-dev` on the dev host once: exit 0.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: the three workflow tests and `AotWorkflowTests` pass with the rest of `tools/tests`.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Tests/Aot
git add .github/workflows/portable-tests.yml .github/workflows/ci.yml tools/tests/test_workflows.py tests/Darkraise.Tests/Aot
git commit -m "ci(aot): publish and run the check app"
```

### Task 7: Repeated expect-step and gate 9

**Files:**
- Modify: `tools/ci-dispatch.sh`
- Modify: `docs/dforge/gates.md`
- Test: `tools/tests/test_ci_wait.py`, `tools/tests/test_gates_manifest.py`

**Interfaces:**
- Consumes: the step names (C11).
- Produces: gate 9, applied at a milestone close.

**Items:** 2026-11-29-aot-matrix#6
**Depends on:** Task 6
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_ci_wait.py::CiWaitTests::test_expect_step_repeats` (unit, beside `test_expect_step`, same fixture): a run whose job holds steps `AOT tests (linux-x64)` (success) and `AOT tests (osx-arm64)` (conclusion given per subtest); asserts `ci-dispatch.sh --expect-step "AOT tests (linux-x64)" --expect-step "AOT tests (osx-arm64)" aot=true` exits 0 when both succeeded, and exits 1 with standard error naming `AOT tests (osx-arm64)` when it was `skipped`; and that the argument list `--expect-step` alone (no name, no input) exits 2; fails today because the script reads only the first `--expect-step`.
- `tools/tests/test_gates_manifest.py::GatesManifestTests::test_manifest_shape` (extended): `TITLES` gains `NativeAOT matrix`, so the test fails until gate 9 exists; fails today because `gates.md` has eight gates.
- `tools/tests/test_gates_manifest.py::GatesManifestTests::test_gate_9_runs_every_aot_leg_at_a_close` (unit): asserts gate 9's `Command` is exactly `tools/ci-dispatch.sh --expect-step "AOT tests (linux-x64)" --expect-step "AOT tests (win-x64)" --expect-step "AOT tests (win-x64, x86-64-v3)" --expect-step "AOT tests (linux-arm64)" --expect-step "AOT tests (osx-arm64)" aot=true`, `Green` is `exit 0`, `Evidence` is `exit`, `Applies` holds `milestone close` and `GATES_BASE=all`, and `Why` names `R58`; fails today because gate 9 does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_ci_wait tools.tests.test_gates_manifest -v`
Expected: the three tests fail.

- [ ] **Step 3: Implement**

1. `tools/ci-dispatch.sh`: read every leading `--expect-step <name>` pair into an array (a missing name is a usage error, exit 2); the header comment and the usage line become `[--expect-step <name>]...`; after a green run, check each name in order and exit 1 at the first that concluded success in no job, with the existing message.
2. `docs/dforge/gates.md`: gate 9 exactly as spec §3.8 gives it, its `Command` on one line.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: the three tests pass with the rest of `tools/tests`, `test_gates_declared_acceptance.py` included.

- [ ] **Step 5: Commit**

```bash
git add tools/ci-dispatch.sh tools/tests/test_ci_wait.py tools/tests/test_gates_manifest.py
git add -f docs/dforge/gates.md
git commit -m "ci(gates): add the nativeaot matrix gate"
```

### Task 8: Row 12: one Max and Min rule

**Files:**
- Modify: `src/Darkraise/Imaging/Develop/Pipeline/ColorRows.cs` (`Max`, `Min`, new `MaxScalar`, `MinScalar`)
- Modify: `src/Darkraise/Imaging/Develop/Pipeline/CompiledDevelopPlan.cs` (the scalar float `Math.Max`/`Math.Min` calls only)
- Modify: `src/Darkraise/Imaging/Develop/Pipeline/Spatial/CoarseOps.cs` (the same)
- Test: `tests/Darkraise.Tests/Imaging/Develop/ColorRowsTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `ColorRows.MaxScalar`, `ColorRows.MinScalar` (C10), the rule Task 9's 128-bit `Max` and `Min` follow.

**Items:** 2026-11-29-gates-declared#12, 2026-11-29-aot-matrix#4
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Imaging/Develop/ColorRowsTests.cs::MaxAndMin_MirrorMathMaxAndMin`**

First reproduce: on the dev host run the Task check with its `--filter` expression replaced by `FullyQualifiedName~ColorRowsTests`; record in the ledger, for each failing pair of `Specials`, the bits of `Math.Max`, of `ColorRows.Max` and of the rule below, and copy them to the note of gates-declared register row 12. If the vector side departs from the rule anywhere, stop and report: spec §3.5 rests on the vector code following it.

- `tests/Darkraise.Tests/Imaging/Develop/ColorRowsTests.cs::MaxAndMin_FollowTheIeeeMaximumAndMinimum` (unit, the renamed method): over the 256 pairs of `Specials` × `Specials`, asserts the bits of `ColorRows.MaxScalar(x, y)` and of every lane of the 256-bit `ColorRows.Max` equal the rule's: when `x` is a NaN, `x`'s bits; else when `y` is a NaN, `y`'s bits; else for `+0` and `-0` in either order `+0`; else the larger operand's bits unchanged; and `MinScalar`/`Min` the same with `-0` and the smaller operand; fails today because `MaxScalar` does not exist.
- `tests/Darkraise.Tests/Imaging/Develop/ColorRowsTests.cs::The_scalar_stages_use_the_rule` (unit): with `IlTypeReferences.Members`, asserts that no method of `CompiledDevelopPlan` or of `CoarseOps.cs`'s types calls `Math.Max(float, float)`, `Math.Min(float, float)`, `MathF.Max` or `MathF.Min`; fails today because they do (`CompiledDevelopPlan.cs:495-497`, `:648-650`, `:665-667`, `:988-992`; `CoarseOps.cs:29`, `:40-42`, `:110`, `:116`).

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check with its `--filter` expression replaced by `FullyQualifiedName~ColorRowsTests`.
Expected: the build fails with CS0117 for `MaxScalar`.

- [ ] **Step 3: Implement**

1. `ColorRows.MaxScalar` and `MinScalar`: the rule written once as comparisons and selects on the bits (spec §3.5), no `Math.Max`/`Math.Min`. The 256-bit `Max` and `Min` keep their comparisons-and-selects form if Step 1's record shows they follow the rule; otherwise rewrite them to it.
2. Replace every scalar float `Math.Max`/`Math.Min` call in `CompiledDevelopPlan` and `CoarseOps.cs` (the sites listed in the test) with `ColorRows.MaxScalar`/`MinScalar`, operands in the same order; integer `Math.Max`/`Math.Min` calls stay.
3. Set gates-declared row 12 `doing` with the reproduction in its note: `bash <plugin-root>/scripts/register set docs/dforge/registers/2026-11-29-gates-declared.md 12 doing --note "<the recorded bits>; fixed by docs/dforge/plans/2026-11-29-aot-matrix.md Task 8"`.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: both tests pass on the dev host, which lacks x86-64-v3, and every other filtered test passes (the develop goldens and row tests included).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Imaging/Develop tests/Darkraise.Tests/Imaging/Develop
git add src/Darkraise/Imaging/Develop tests/Darkraise.Tests/Imaging/Develop
git add -f docs/dforge/registers/2026-11-29-gates-declared.md
git commit -m "fix(imaging): give max and min one ieee rule"
```

### Task 9: ColorRows and Matrix3 128-bit paths

**Files:**
- Modify: `src/Darkraise/Imaging/Develop/Pipeline/ColorRows.cs`
- Modify: `src/Darkraise/Imaging/Color/Matrix3.cs`
- Create: `tests/Darkraise.AotTests/Modules/SimdChecks.ColorRows.cs`
- Modify (remove the moved methods): `tests/Darkraise.Tests/Imaging/Develop/ColorRowsTests.cs`, `tests/Darkraise.Tests/Imaging/Develop/ColorRowsTransferTests.cs`
- Modify: `.github/workflows/portable-tests.yml`, `.github/workflows/ci.yml` (the minimum)
- Test: `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs`

**Interfaces:**
- Consumes: `SimdHarness` (C9), `MaxScalar`/`MinScalar` (C10, Task 8).
- Produces: the `Vector128<float>` `ColorRows` helpers and `Matrix3.Apply` (C10) that Task 11 uses.

**Items:** 2026-11-29-aot-matrix#4, 2026-11-29-aot-matrix#2
**Depends on:** Task 7, Task 8
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

Moved width comparisons (A22; under `tests/Darkraise.Tests/Imaging/Develop/`). For a helper on vectors, the `Scalar` width is its scalar counterpart named in the table, and each width runs the helper lane by lane over the same arrays (4 or 8 lanes per step, scalar tail):

| Moved method | Check (module `Imaging/Develop/Pipeline` unless noted) | Inputs carried |
|---|---|---|
| `ColorRowsTests.cs::Clamp_MirrorsMathClamp` | `simd ColorRows.Clamp` (scalar: `Math.Clamp(v, 0f, 1f)`) | the 16 `Specials` |
| `ColorRowsTests.cs::Gather_ReadsEachLanesIndex` | `simd ColorRows.Gather` (scalar: `table[index]`) | 100-entry table `k * 0.5 + 0.25`, indices 0, 99, 5, 17, 42, 1, 98, 63, plus seeded indices over the whole table |
| `ColorRowsTests.cs::SampleUnitLut_MirrorsTheScalarSampler` (2 cases) | `simd ColorRows.SampleUnitLut` (scalar: `CompiledDevelopPlan.SampleUnitLut`) | LUT sizes 1024 and 17 from `Random(size)`; k/(size-1) with one ulp either side, `Specials`, 2,000 values in [-0.3, 1.3) |
| `ColorRowsTests.cs::PerLane_AppliesTheFunctionToEachLane` | `simd ColorRows.PerLane` (scalar: `MathF.Sqrt`) | the 16 `Specials` |
| `ColorRowsTests.cs::VectorApply_IsTheScalarApply_BitForBit` | module `Imaging/Color`, `simd Matrix3.Apply` (scalar: `Matrix3.Apply(float, float, float, out …)`) | `SRgbToXyz.Inverse().Multiply(ProPhotoToXyz)`, `Random(6)`, `Specials` plus 2,000 values in [-0.7, 1.7), y and z permuted as `(i*7+3)` and `(i*13+5)` mod count |
| `ColorRowsTransferTests.cs::Decode_MirrorsSrgbTransferDecode` | `simd ColorRows.Decode` (scalar: `SrgbTransfer.Decode`) | `Inputs(SrgbTransfer.DecodeSize)`: all c/65535, all c/255, table boundaries with one ulp either side, `Specials`, 4,000 from `Random(38)` in [-0.3, 1.3) |
| `ColorRowsTransferTests.cs::Encode_MirrorsSrgbTransferEncode` | `simd ColorRows.Encode` (scalar: `SrgbTransfer.Encode`) | the same with `SrgbTransfer.EncodeSize` |
| `ColorRowsTransferTests.cs::LanesAtOrAboveOne_TakeTheExactCurve_BesideTabledLanes` | `simd ColorRows.Decode` and `simd ColorRows.Encode` (lanes ≥ 1 against `Srgb.Encode`/`Srgb.Decode`) | lanes 0.5, 1, 1.5, -0.25, 3, 0.001, 1, `BitIncrement(1)` |
| (none: the rule test of Task 8 stays) | `simd ColorRows.Max`, `simd ColorRows.Min` (scalar: `MaxScalar`, `MinScalar`; move/select, bit-exact) | the 256 `Specials` pairs plus `Floats` runs |

`Load` and `Store` are helpers of every `ColorRows` check (listed under them for the SIMD guard). `MaxAndMin_FollowTheIeeeMaximumAndMinimum` and `The_scalar_stages_use_the_rule` stay in `ColorRowsTests`, the former extended to the 128-bit `Max` and `Min`.

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs::The_module_checks_exist`**

- `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs::The_module_checks_exist` (unit): add that the nine checks of the table's second column (`simd ColorRows.Clamp`, `Gather`, `SampleUnitLut`, `PerLane`, `Decode`, `Encode`, `Max`, `Min` with module `Imaging/Develop/Pipeline`, and `simd Matrix3.Apply` with module `Imaging/Color`) exist with those modules, so the JIT theory gets their rows; fails today because they are not registered.
- `tests/Darkraise.Tests/Imaging/Develop/ColorRowsTests.cs::MaxAndMin_FollowTheIeeeMaximumAndMinimum` (extended): the same assertion for every lane of the `Vector128<float>` `Max` and `Min`; fails today because those overloads do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check.
Expected: the build fails with CS1503 or CS0121 for the `Vector128<float>` overloads.

- [ ] **Step 3: Implement**

1. `ColorRows`: a `Vector128<float>` overload of each helper of C10, the same operations in the same order as the 256-bit one; `Gather(float[] table, Vector128<int> index)` loads the four elements one by one on every target (spec §3.5). `Matrix3.Apply` over `Vector128<float>` likewise.
2. `SimdChecks.ColorRows.cs` with `RegisterColorRows`, called from `SimdChecks.Register`: the checks of the table, carrying their inputs, plus the C9 sweep, guards and edge inputs. The default paths do not change in this task: no caller uses the new overloads until Task 11.
3. Delete the moved methods and the helpers only they used.
4. Raise `--minimum-expected-checks` in both workflows to the new `CheckRegistry.All.Count`.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: `The_module_checks_exist`, the new JIT rows, `AotWorkflowTests` and the extended rule test pass.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Imaging tests/Darkraise.AotTests tests/Darkraise.Tests
git add src/Darkraise/Imaging tests/Darkraise.AotTests tests/Darkraise.Tests .github/workflows
git commit -m "feat(imaging): add 128-bit color row helpers"
```

- [ ] **Step 6: Early CI (spec `Early CI: first`)**

Ask nothing. First decide whether hosted billing has been restored: it has only when the owner has said so in this conversation, in the ledger, or in the note of aot-matrix register row 3 or shared-codec-primitives register row 5. If not, record `early CI skipped: hosted billing not reported restored` in the ledger and go on to Task 10, with no push. If it has, push and dispatch once: `ALLOW_PUSH=1 git push origin HEAD:feat/aot-matrix`, then `tools/ci-dispatch.sh --expect-step "AOT tests (linux-x64)" --expect-step "AOT tests (win-x64)" --expect-step "AOT tests (win-x64, x86-64-v3)" --expect-step "AOT tests (linux-arm64)" --expect-step "AOT tests (osx-arm64)" aot=true` as a background task, waited on with the Monitor tool. Record the run id and each leg's result in the ledger and in the note of aot-matrix register row 3. If the hosted legs are still refused for billing, record that and go on: no second early run follows. A failing hosted leg is a bug in the 128-bit helpers or the app: debug it with dforge:systematic-debugging before Task 10.

### Task 10: Compositing kernels' 128-bit paths

**Files:**
- Modify: `src/Darkraise/Imaging/Compositing/CompositeKernels.cs`
- Modify: `src/Darkraise/Imaging/Compositing/PyramidMath.cs`
- Create: `tests/Darkraise.AotTests/Modules/SimdChecks.Compositing.cs`
- Modify (remove the moved methods): `tests/Darkraise.Tests/Imaging/Compositing/CompositeKernelParityTests.cs`
- Modify: `.github/workflows/portable-tests.yml`, `.github/workflows/ci.yml` (the minimum)
- Test: `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs`

**Interfaces:**
- Consumes: `SimdHarness` (C9).
- Produces: the compositing entry points of C10.

**Items:** 2026-11-29-aot-matrix#4, 2026-11-29-aot-matrix#2
**Depends on:** Task 6
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

Moved width comparisons (A22; under `tests/Darkraise.Tests/Imaging/Compositing/`). Each check also asserts at `Scalar` what the moved method asserted against its oracle:

| Moved method | Check (module `Imaging/Compositing`) | Inputs carried |
|---|---|---|
| `CompositeKernelParityTests.cs::QuantizeKernel_MatchesDepthFromUnit_IncludingOutOfRangeAccumulators` | `simd CompositeKernels.Quantize` (oracle: `Depth8/16.FromUnit` per channel; the returned flag is "some alpha > 0") | `Random(7)`, 256×256×4 accumulators in [0, 1.02), every 37th one of 0, -0, 1, -1e-9, 1.0000001, 1e-30, 0.5, 255, -3; both depths |
| `CompositeKernelParityTests.cs::Downsample_MatchesBoxAveragePerChannel` | `simd PyramidMath.Downsample2x2` (oracle: (sum of four + 2) / 4 per channel) | `Random(66)` bytes of a 256×256 BGRA tile, all four quadrants |
| `CompositeKernelParityTests.cs::FusedByteSourceBlend_MatchesUnpackThenBlendPerPixel` | `simd CompositeKernels.OverNormal8`, `simd CompositeKernels.OverNormal16` (oracle: `BlendMath.OverPixel`) | `Random(19)`, every run length 1..256, half from a transparent accumulator, cover 1 for every fifth pixel |
| `CompositeKernelParityTests.cs::OverNormalKernels_MatchBlendMathPerPixel` | `simd CompositeKernels.OverNormalUniform` (oracle: `BlendMath.OverPixel`) | `Random(101)`, 60 trials of 1..256 pixels, trials 0..19 transparent, alpha and cover often exactly 0 and 1 |

Staying: `NonUniformStack_MatchesScalarCompositeByteForByte` and `MaskedAndModed_MatchesScalarCompositeByteForByte` compare whole `LayerCompositor` tiles with the test's own scalar composite over `TileStore`, `TileSurface` and `DocumentRevision` fixtures and `Darkraise.Imaging.Testing`'s text engine, at the detected width only: they test composition, not a second width. `PyramidTests` holds no width comparison.

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs::The_module_checks_exist`**

- `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs::The_module_checks_exist` (unit): add the five checks of the table with module `Imaging/Compositing`; fails today because they are not registered and the `SimdWidth` overloads they call do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check.
Expected: the build fails with CS1501 for the `SimdWidth` overloads.

- [ ] **Step 3: Implement**

1. `CompositeKernels` as C10 gives it: each of `OverNormal8`, `OverNormal16`, `OverNormalUniform` and `Quantize` gains the internal `SimdWidth` overload holding the scalar, a new 128-bit and the 256-bit body; the existing signatures call it with `SimdSupport.Detected`; `IsAccelerated` is `SimdSupport.Detected != SimdWidth.Scalar`. The 128-bit body uses `Vector128` forms of `AlphaOfPixel`, `AlphaLane` and `SwapRedBlue` (one pixel per four lanes) and 128-bit forms of `BlendOne`, `Over`, `Scale` and `Round`; a shuffle with no cross-platform equivalent goes through an `Isa`/`Portable` pair in `SimdOps` with its own check row.
2. `PyramidMath` as C10 gives it, with a 128-bit `Box`.
3. `SimdChecks.Compositing.cs` (`RegisterCompositing`): the five checks with their carried inputs plus the C9 sweep and both-sided guards (these kernels take spans).
4. Delete the four moved methods and their now unused helpers; raise the minimum in both workflows.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: the new rows pass; the two staying compositor tests and every other compositing test pass at the dev host's detected width.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Imaging/Compositing tests/Darkraise.AotTests tests/Darkraise.Tests
git add src/Darkraise/Imaging/Compositing tests/Darkraise.AotTests tests/Darkraise.Tests .github/workflows
git commit -m "feat(imaging): add 128-bit compositing kernels"
```

### Task 11: Develop plan rows' 128-bit paths

**Files:**
- Modify: `src/Darkraise/Imaging/Develop/Pipeline/CompiledDevelopPlan.cs`
- Create: `tests/Darkraise.AotTests/Modules/SimdChecks.DevelopRows.cs`
- Modify (remove the moved methods): `tests/Darkraise.Tests/Imaging/Develop/CompiledDevelopPlanRowTests.cs`
- Modify: `.github/workflows/portable-tests.yml`, `.github/workflows/ci.yml` (the minimum)
- Test: `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs`

**Interfaces:**
- Consumes: `SimdHarness` (C9); the 128-bit `ColorRows` helpers and `Matrix3.Apply` (C10, Task 9).
- Produces: `FrontRow(…, SimdWidth)` and `BackRow(…, SimdWidth)` (C10).

**Items:** 2026-11-29-aot-matrix#4, 2026-11-29-aot-matrix#2
**Depends on:** Task 9
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

Moved width comparisons (A22; under `tests/Darkraise.Tests/Imaging/Develop/`). Each check also asserts at `Scalar` that the row equals the per-pixel `Front` or `Back`, as the moved method did:

| Moved method | Check (module `Imaging/Develop/Pipeline`) | Inputs carried |
|---|---|---|
| `CompiledDevelopPlanRowTests.cs::FrontRow_IsFront_BitForBit` (28 cases) | `simd CompiledDevelopPlan.FrontRow` | plans rendered, white-balanced, exact and raw × lengths 1, 7, 8, 9, 64, 67, 300; `Values(n, seed n, finiteOnly: false)` with one in four from `Edges` |
| `CompiledDevelopPlanRowTests.cs::BackRow_IsBack_BitForBit` (42 cases) | `simd CompiledDevelopPlan.BackRow` | plans rendered, presence, tone, exact, raw and curve-hsl × the seven lengths, seed 1000+n, curve-hsl finite only |
| `CompiledDevelopPlanRowTests.cs::BackRow_IsBack_WithTheVignette` (28 cases) | `simd CompiledDevelopPlan.BackRow` | plans vignette and vignette-lift × the seven lengths × mask present or absent; `Mask(n, n)` |

Both checks also run a plan whose camera profile has a HueSatMap and a look table, built in the check from seeded table values through the internal profile types (never from a repository file), so the 128-bit `PerPixel(DcpColorTable, …)` runs; the `raw` plan's camera matrices are copied as constants from `RawColorMathTests.SonyCamera()`.

Staying: `ProcessRow_8Bit_IsThePerPixelLoop_ForEveryByteValueAcrossExposures`, `ProcessRow_IsThePerPixelLoop` and `CompiledDevelopPlanSplitTests.FrontThenBack_IsTheRowLoop_BitForBit_At8Bit`/`_At16Bit` compare the row form with the per-pixel loop at the detected width: they test the row decomposition (tails, placement, depths), not a second width. `CompiledDevelopPlanProfileRowTests` (3 methods) needs the Git LFS corpus, which the app cannot read, and compares the default row with the per-pixel form at one width.

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs::The_module_checks_exist`**

- `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs::The_module_checks_exist` (unit): add `simd CompiledDevelopPlan.FrontRow` and `simd CompiledDevelopPlan.BackRow` with module `Imaging/Develop/Pipeline`; fails today because they are not registered and `FrontRow` takes `bool vectorize`.

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check.
Expected: the build fails with CS1503 (`SimdWidth` to `bool`).

- [ ] **Step 3: Implement**

1. `FrontRow(Span<float> r, Span<float> g, Span<float> b, SimdWidth width)` and `BackRow(…, ReadOnlySpan<float> vignetteMask, SimdWidth width)` replace the `bool vectorize` forms; the default overloads pass `SimdSupport.Detected`. Each 256-bit lane helper (`FrontLanes`, `DecodeLanes`, `EncodeLanes`, both `PerPixel`, `Spill`, `Reload`, `BackLanes`, `EncodeToDisplayLanes`, `ToneLanes`, `PresenceLanes`, `Luma601`) gains a `Vector128<float>` twin with the same operations in the same order, built on Task 9's helpers; `Spill` and `Reload` move four lanes.
2. Update every caller of the `bool` forms (the remaining tests pass `SimdSupport.Detected`).
3. `SimdChecks.DevelopRows.cs` (`RegisterDevelopRows`): the two checks with their carried inputs, the profile plan, the C9 sweep and both-sided guards over spans.
4. Delete the three moved methods and their now unused helpers; raise the minimum in both workflows.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: the new rows pass; the staying row, split and develop tests pass.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Imaging/Develop tests/Darkraise.AotTests tests/Darkraise.Tests
git add src/Darkraise/Imaging/Develop tests/Darkraise.AotTests tests/Darkraise.Tests .github/workflows
git commit -m "feat(imaging): add 128-bit develop plan rows"
```

### Task 12: Spatial kernels' 128-bit paths

**Files:**
- Modify: `src/Darkraise/Imaging/Develop/Pipeline/Spatial/SpatialKernels.cs`
- Create: `tests/Darkraise.AotTests/Modules/SimdChecks.Spatial.cs`
- Modify (remove the moved methods): `tests/Darkraise.Tests/Imaging/Develop/SpatialKernelsTests.cs`
- Modify: `.github/workflows/portable-tests.yml`, `.github/workflows/ci.yml` (the minimum)
- Test: `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs`

**Interfaces:**
- Consumes: `SimdHarness` (C9).
- Produces: `B3Smooth`, `Gaussian` and `Range3x3` with `SimdWidth` (C10), which Task 13's kernels call.

**Items:** 2026-11-29-aot-matrix#4, 2026-11-29-aot-matrix#2
**Depends on:** Task 6
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

Moved width comparisons (A22; under `tests/Darkraise.Tests/Imaging/Develop/`):

| Moved method | Check (module `Imaging/Develop/Pipeline/Spatial`) | Inputs carried |
|---|---|---|
| `SpatialKernelsTests.cs::B3Smooth_VectorsAgreeWithScalarsBitForBit` (6 cases) | `simd SpatialKernels.B3Smooth` | `Noise(w*h, seed 7)` in [0, 1); (w, h, hole) = (1,1,1), (5,3,2), (8,8,1), (17,9,4), (40,23,2), (70,5,8) |
| `SpatialKernelsTests.cs::Gaussian_VectorsAgreeWithScalarsBitForBit` (6 cases) | `simd SpatialKernels.Gaussian` | `Noise(w*h, seed 11)`; (w, h, sigma) = (1,1,0.5), (5,3,0.5), (8,8,0.8), (17,9,2.2), (40,23,1.4), (70,5,3.1), weights from `GaussianWeights(sigma)` |
| `SpatialKernelsTests.cs::Range3x3_VectorsAgreeWithScalarsBitForBit` (9 cases) | `simd SpatialKernels.Range3x3` | `Random(w*31+h)` over -0, +0, 0.25, -0.25, 0.5, 1, 1.5; (w, h) = (1,1), (3,3), (9,4), (10,5), (11,3), (18,6), (19,1), (40,23), (70,5) |

The eight behaviour tests of `SpatialKernelsTests` stay. These kernels take whole arrays indexed from 0, so their buffers use `Guarded<T>.Trailing` (Assumptions).

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs::The_module_checks_exist`**

- `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs::The_module_checks_exist` (unit): add the three checks with module `Imaging/Develop/Pipeline/Spatial`; fails today because they are not registered and the kernels take `bool vectorize`.

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check.
Expected: the build fails with CS1503.

- [ ] **Step 3: Implement**

1. `B3Smooth`, `Gaussian` and `Range3x3` take `SimdWidth width` instead of `bool vectorize`; their default overloads pass `SimdSupport.Detected`; each gains a 128-bit body beside the 256-bit one, with 128-bit `Load` and `Store`. Callers that pass a `bool` (`Sharpening`, `NoiseReduction`) pass the width they will take in Task 13: until then, `vectorize ? SimdWidth.V256 : SimdWidth.Scalar`.
2. `SimdChecks.Spatial.cs` (`RegisterSpatial`): the three plane checks with their carried inputs, plus heights 1, 2, 3 and 7 at every width of the sweep and one plane of at least 10,000 elements, with trailing guards.
3. Delete the three moved methods and their now unused helpers (`Noise`, `SameBits` if no kept test uses them); raise the minimum in both workflows.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: the new rows and the kept spatial, sharpening and noise-reduction tests pass.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Imaging/Develop tests/Darkraise.AotTests tests/Darkraise.Tests
git add src/Darkraise/Imaging/Develop tests/Darkraise.AotTests tests/Darkraise.Tests .github/workflows
git commit -m "feat(imaging): add 128-bit spatial kernels"
```

### Task 13: Sharpening and noise reduction 128-bit paths

**Files:**
- Modify: `src/Darkraise/Imaging/Develop/Pipeline/Spatial/Sharpening.cs`
- Modify: `src/Darkraise/Imaging/Develop/Pipeline/Spatial/NoiseReduction.cs`
- Create: `tests/Darkraise.AotTests/Modules/SimdChecks.Detail.cs`
- Modify (remove the moved methods): `tests/Darkraise.Tests/Imaging/Develop/SharpeningVectorTests.cs`, `tests/Darkraise.Tests/Imaging/Develop/NoiseReductionVectorTests.cs`
- Modify: `.github/workflows/portable-tests.yml`, `.github/workflows/ci.yml` (the minimum)
- Test: `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs`

**Interfaces:**
- Consumes: `SimdHarness` (C9); the `SimdWidth` spatial kernels (Task 12).
- Produces: `Sharpening.Apply(…, SimdWidth)` and `NoiseReduction.Apply(…, SimdWidth)` (C10).

**Items:** 2026-11-29-aot-matrix#4, 2026-11-29-aot-matrix#2
**Depends on:** Task 12
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

Moved width comparisons (A22; under `tests/Darkraise.Tests/Imaging/Develop/`). Each check also asserts what the moved method asserted besides the comparison:

| Moved method | Check (module `Imaging/Develop/Pipeline/Spatial`) | Inputs carried |
|---|---|---|
| `SharpeningVectorTests.cs::Apply_VectorsAgreeWithScalarsBitForBit` (160 cases) | `simd Sharpening.Apply` (also: `PlanePool.Outstanding == 0` after the planes are disposed) | looks unmasked, limited, half and masked × sizes (1,9), (3,3), (9,4), (10,5), (11,6), (17,4), (19,3), (23,7), (67,2), (9,1) × level 0..3; planes from `Random(17*w+h)` in [-0.1, 1.1) |
| `NoiseReductionVectorTests.cs::Apply_VectorsAgreeWithScalarsBitForBit` (128 cases) | `simd NoiseReduction.Apply` (also: the output differs from the input somewhere; `PlanePool.Outstanding == 0`) | looks v036, refined, texture and texture-only × sizes (8,8), (13,5), (11,6), (67,1), (17,4), (23,3), (10,7), (71,1) × level 0..3; planes from `Random(31*w+h)` in [-0.1, 1.1) |

Staying: `SharpeningVectorTests.cs::Apply_ChangesPixels_SoTheComparisonProvesSomething` runs one path and asserts the red plane changed; it becomes a theory over `SimdWidth.V128` and `SimdWidth.V256`. The sharpening and noise-reduction behaviour tests and `V036NoiseReductionOracle` stay.

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs::The_module_checks_exist`**

- `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs::The_module_checks_exist` (unit): add `simd Sharpening.Apply` and `simd NoiseReduction.Apply` with module `Imaging/Develop/Pipeline/Spatial`; fails today because they are not registered and `Apply` takes `bool vectorize`.
- `tests/Darkraise.Tests/Imaging/Develop/SharpeningVectorTests.cs::Apply_ChangesPixels_SoTheComparisonProvesSomething` (extended): a theory over `V128` and `V256`, each asserting the red plane changed; fails today because `Apply` takes a `bool`.

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check.
Expected: the build fails with CS1503.

- [ ] **Step 3: Implement**

1. `Sharpening.Apply` and `NoiseReduction.Apply` take `SimdWidth width` instead of `bool vectorize` and pass it to `SpatialKernels` and to their own helpers (`Shrink`, `Luma`, `Chroma`, `AccumulateShrunk`, `AddInto`, `SoftThreshold`, `SmoothStep`, `Load`, `Store`), each gaining a 128-bit body; the default overloads pass `SimdSupport.Detected`.
2. `SimdChecks.Detail.cs` (`RegisterDetail`): the two plane checks with their carried inputs, plus heights 1, 2, 3 and 7 and one plane of at least 10,000 elements, with trailing guards over the planes' arrays.
3. Delete the two moved methods and their now unused helpers; raise the minimum in both workflows.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: the new rows, the extended theory and the kept behaviour tests pass.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Imaging/Develop tests/Darkraise.AotTests tests/Darkraise.Tests
git add src/Darkraise/Imaging/Develop tests/Darkraise.AotTests tests/Darkraise.Tests .github/workflows
git commit -m "feat(imaging): add 128-bit detail kernels"
```

### Task 14: Coarse and packing kernels' 128-bit paths

**Files:**
- Modify: `src/Darkraise/Imaging/Develop/Pipeline/Spatial/PixelPack.cs`
- Modify: `src/Darkraise/Imaging/Develop/Pipeline/Spatial/CoarseOps.cs`
- Modify: `src/Darkraise/Imaging/Develop/Pipeline/Spatial/CoarseResult.cs`
- Modify: `src/Darkraise/Imaging/Develop/Pipeline/Spatial/SpatialTileRenderer.cs` (dispatch only)
- Create: `tests/Darkraise.AotTests/Modules/SimdChecks.Coarse.cs`
- Modify (remove the moved methods): `tests/Darkraise.Tests/Imaging/Develop/PixelPackTests.cs`, `tests/Darkraise.Tests/Imaging/Develop/CoarseRowTests.cs`
- Modify: `.github/workflows/portable-tests.yml`, `.github/workflows/ci.yml` (the minimum)
- Test: `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs`

**Interfaces:**
- Consumes: `SimdHarness` (C9).
- Produces: `PixelPack.Bgra8`, `CoefficientMap.SampleRow` and `DehazeOp.ApplyRow` with `SimdWidth` (C10).

**Items:** 2026-11-29-aot-matrix#4, 2026-11-29-aot-matrix#2
**Depends on:** Task 6
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

Moved width comparisons (A22; under `tests/Darkraise.Tests/Imaging/Develop/`). Each check also asserts what the moved method asserted besides the comparison:

| Moved method | Check (module `Imaging/Develop/Pipeline/Spatial`) | Inputs carried |
|---|---|---|
| `PixelPackTests.cs::Bgra8_VectorsAgreeWithScalarsAndDepth8` (8 cases) | `simd PixelPack.Bgra8` (move/select; also: the scalar output equals `Depth8.FromUnit` per channel and the source alpha) | counts 1, 7, 8, 9, 16, 31, 64, 67; `Random(count)`, every third sample from `Specials`, the rest in [-0.2, 1.2); random source bytes |
| `CoarseRowTests.cs::SampleRow_VectorsAgreeWithScalarsBitForBit` (120 cases) | `simd CoefficientMap.SampleRow` (also: the scalar row equals `map.Sample(level, x+i, y)`) | `Map(3, w, h, seed 7*w+h)`, (w, h) in (1,1), (2,5), (9,4), (23,7), (40,13) × level 0..3 × (x, y, count) in (0,0,8), (-13,-5,40), (3,2,17), (30,9,33), (-2,40,1), (5,6,9) |
| `CoarseRowTests.cs::DehazeRow_VectorsAgreeWithScalarsBitForBit` (7 cases) | `simd DehazeOp.ApplyRow` (also: the scalar row equals `DehazeOp.Apply` per pixel; elements outside the run untouched; for count ≥ 8 the vector pass changed a value) | counts 1, 7, 8, 9, 23, 40, 67 with `positive` true, true, true, false, true, false, true; `Random(count)`, start 3; haze (0.82, 0.9, 0.77) |

The coarse pass, coefficient map and tile renderer behaviour tests stay.

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs::The_module_checks_exist`**

- `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs::The_module_checks_exist` (unit): add the three checks with module `Imaging/Develop/Pipeline/Spatial`; fails today because they are not registered and the kernels take `bool vectorize`.

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check.
Expected: the build fails with CS1503.

- [ ] **Step 3: Implement**

1. `PixelPack.Bgra8`, `CoefficientMap.SampleRow` and `DehazeOp.ApplyRow` (and any other method of `CoarseOps.cs` and `CoarseResult.cs` that uses a vector type, with its helpers `Channel`, `Bilinear`, `Lerp`) take `SimdWidth width` instead of `bool vectorize`, each with a 128-bit body beside the 256-bit one.
2. `SpatialTileRenderer`: `bool vectorize = Vector256.IsHardwareAccelerated` becomes `SimdWidth width = SimdSupport.Detected`, passed on; the `PixelPack.Bgra8` call passes `SimdSupport.Detected`.
3. `SimdChecks.Coarse.cs` (`RegisterCoarse`): the three row checks with their carried inputs, the C9 sweep and guards (both-sided over spans, trailing over whole arrays).
4. Delete the three moved methods and their now unused helpers; raise the minimum in both workflows.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: the new rows and the kept coarse and renderer tests pass.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Imaging/Develop tests/Darkraise.AotTests tests/Darkraise.Tests
git add src/Darkraise/Imaging/Develop tests/Darkraise.AotTests tests/Darkraise.Tests .github/workflows
git commit -m "feat(imaging): add 128-bit coarse and pack kernels"
```

### Task 15: The module guard

**Files:**
- Create: `tests/Darkraise.Tests/Aot/ModuleGuard.cs`
- Modify: `tests/Darkraise.AotTests/Modules/CodecChecks.cs` (`internal static IReadOnlyList<Type> Codecs`)
- Test: `tests/Darkraise.Tests/Aot/ModuleGuardTests.cs`

**Interfaces:**
- Consumes: `CheckRegistry.All` (C3), the codec checks (Task 3).
- Produces: nothing other tasks consume.

**Items:** 2026-11-29-aot-matrix#5, 2026-11-29-aot-matrix#1
**Depends on:** Task 5
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

`ModuleGuard` (test project, `internal static`, namespace `Darkraise.Tests.Aot`) holds three pure functions: `IReadOnlyList<string> Folders(string sourceRoot)` (every folder, `/`-separated relative to `src/Darkraise`, at or below a folder whose `.editorconfig` sets `dotnet_diagnostic.CS1591.severity = error` and that holds a `.cs` file, plus `Imaging`), `IReadOnlyList<string> Problems(IReadOnlyList<string> folders, IReadOnlyList<string> checkModules, IReadOnlyDictionary<string, string> allowlist)` and `IReadOnlyList<string> UnlistedCodecs(IEnumerable<Type> codecTypes, IReadOnlyList<Type> listed)`. The allowlist, in `ModuleGuardTests`: `Imaging/Codecs/Jpeg`, `Imaging/Codecs/Tiff` and `Imaging/Codecs/WebP` with the reason `options only; the codec's epic removes the entry`, and `Data` with `the data module's own app` (an entry covers its folder and every folder below it).

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Aot/ModuleGuardTests.cs::Every_module_folder_has_a_check` (unit): given `Folders(<repository>/src/Darkraise)`, the modules of `CheckRegistry.All` and the allowlist, asserts `Problems` is empty; and asserts `Folders` holds `IO`, `IO/Bits`, `IO/Compression`, `IO/Containers`, `Imaging/Codecs`, `Imaging/Codecs/Dct`, `Imaging/Codecs/Png`, `Imaging/Pixels` and `Imaging`; fails today because `ModuleGuard` does not exist.
- `tests/Darkraise.Tests/Aot/ModuleGuardTests.cs::An_uncovered_folder_is_named` (unit): with fake lists, asserts `Problems(["IO", "IO/Bits"], ["IO"], {})` is exactly `["IO/Bits: no check covers this folder"]`; `Problems(["Imaging"], ["Imaging/Codecs/Png"], {})` is exactly `["Imaging: no check covers this folder"]` (only a check whose module is exactly `Imaging` covers it); `Problems(["IO/Bits"], ["IO/Bits/Lsb"], {})` is empty (a check below a folder covers it); `Problems(["Imaging/Codecs/Jpeg"], ["Imaging/Codecs/Jpeg"], {"Imaging/Codecs/Jpeg": "r"})` is exactly `["Imaging/Codecs/Jpeg: covered by a check, remove its allowlist entry"]`; fails today because `ModuleGuard` does not exist.
- `tests/Darkraise.Tests/Aot/ModuleGuardTests.cs::Every_codec_in_core_is_checked` (unit): asserts `UnlistedCodecs` over every non-abstract type of `typeof(IImageCodec).Assembly` implementing `IImageCodec`, against `CodecChecks.Codecs`, is empty; and with a fake list missing `GifCodec`, is exactly `["Darkraise.Imaging.Codecs.Gif.GifCodec: no codec check lists this codec"]`; fails today because `ModuleGuard` and `CodecChecks.Codecs` do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check.
Expected: the build fails with CS0103 for `ModuleGuard`.

- [ ] **Step 3: Implement**

1. `ModuleGuard` as above: a check covers a folder when its module equals the folder or starts with the folder plus `/`, except that `Imaging` is covered only by the exact module; a folder under an allowlist entry is skipped unless a check covers it, which is itself a problem. `UnlistedCodecs` names each type by `FullName`.
2. `CodecChecks.Codecs`: `[typeof(PngCodec), typeof(BmpCodec), typeof(GifCodec)]`, the list the codec checks iterate.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: the three tests of `ModuleGuardTests` pass.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.AotTests tests/Darkraise.Tests/Aot
git add tests/Darkraise.AotTests tests/Darkraise.Tests/Aot
git commit -m "test(aot): guard that every module has a check"
```

### Task 16: The SIMD guard and the dispatch rule

**Files:**
- Create: `tests/Darkraise.Tests/Aot/SimdGuard.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Architecture/IlTypeReferences.cs` (only if the scan needs a member the guard reads, such as field and local types)
- Modify: `tests/Darkraise.AotTests/Modules/SimdChecks.cs` (`internal static IReadOnlyDictionary<string, IReadOnlyList<string>> Helpers`)
- Modify (only when Step 3 adds a check): `src/Darkraise/Imaging/Pixels/SimdOps.cs`, a `tests/Darkraise.AotTests/Modules/SimdChecks.*.cs` file, and the minimum in `.github/workflows/portable-tests.yml` and `.github/workflows/ci.yml`
- Test: `tests/Darkraise.Tests/Aot/SimdGuardTests.cs`

**Interfaces:**
- Consumes: `IlTypeReferences` (existing), `CheckRegistry.All` (C3), every SIMD check of Tasks 5 and 9 to 14.
- Produces: `SimdChecks.Helpers`: keyed by a SIMD check's `Name`, the `<Type>.<Method>` names of the vector helpers that check exercises.

**Items:** 2026-11-29-aot-matrix#2
**Depends on:** Task 14
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

`SimdGuard` (test project, `internal static`, namespace `Darkraise.Tests.Aot`): `IReadOnlyList<SimdUse> Inventory(IEnumerable<Type> types)`, where `SimdUse(string Type, string Method, bool Above128, bool Has128, bool CallsX86, bool CallsArm)` records, per declared method (`<outermost declared type name>.<method name>`, overloads merged), whether its signature, locals, fields read or members called reference a `Vector64<T>`, `Vector128<T>`, `Vector256<T>`, `Vector512<T>` or `System.Numerics.Vector<T>`, and whether it calls a member of a class in `System.Runtime.Intrinsics.X86` or `System.Runtime.Intrinsics.Arm`; a compiler-generated nested type (`CompilerGeneratedAttribute`) counts for its outermost declared type, and a compiler-generated method (`<Name>g__…`, `<Name>b__…`) for the declared method it is named after. `IReadOnlyList<string> Problems(IReadOnlyList<SimdUse> uses, IReadOnlySet<string> checked, IReadOnlyDictionary<string, string> allowlist)`, where `checked` holds the `<Type>.<Method>` of every SIMD check name, each also standing for `<Type>.<Method>Scalar`, `<Type>.<Method>V128` and `<Type>.<Method>V256`, and every helper. `IReadOnlyList<string> UnreachedHelpers(IReadOnlyDictionary<string, IReadOnlyList<string>> helpers, Func<string, IReadOnlySet<string>> callees)`: a helper entry is valid only when the IL call graph inside core (`callees` gives the `<Type>.<Method>` names a method calls, compiler-generated members folded in as above) reaches it from the method its check names (or that method's `Scalar`/`V128`/`V256` forms), directly or transitively; each other entry gives `<helper>: listed under <check> but not reached from <Type>.<Method>`. So a new kernel that no checked kernel calls can never pass as a helper. The allowlist: `ColorRows.Gather` with the reason `the 256-bit Avx2 gather has no Arm counterpart; arm64 runs the element-wise fallback`.

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Aot/SimdGuardTests.cs::Every_kernel_has_an_arm_path_two_widths_and_a_check` (unit): over every type of `typeof(SimdSupport).Assembly`, `Problems` against the checks and `SimdChecks.Helpers` and the allowlist is empty, and `UnreachedHelpers(SimdChecks.Helpers, <core's IL call graph>)` is empty; and the inventory holds `JpegIdct.Islow8x8V128`, `CompositeKernels.OverNormal8` and `SpatialKernels.B3Smooth` (so the scan sees the kernels); fails today because `SimdGuard` and `SimdChecks.Helpers` do not exist.
- `tests/Darkraise.Tests/Aot/SimdGuardTests.cs::Each_kind_of_gap_is_named` (unit): over fake types declared in the test file, asserts exactly `WideOnly: references a vector above 128 bits but no Vector128<T>` for a type whose only vector use is a `Vector256<float>` method; `X86Only.Add: calls an x86 intrinsic and no Arm intrinsic` for a method calling `Sse41.Add` with no Arm call; `Unchecked.Run: no SIMD check names this method` for a `Vector128<float>` method absent from `checked`; that a lambda's `Vector256<float>` use inside `Holder.Run` is reported as `Holder` and `Holder.Run`; and that an allowlisted method is not reported; that `Wide.RunV128` and `Wide.RunScalar` are covered by a check named `simd Wide.Run`; and that `UnreachedHelpers({"simd Holder.Run": ["Holder.Stray"]}, <a call graph in which Holder.Run calls only Holder.Load>)` is exactly `["Holder.Stray: listed under simd Holder.Run but not reached from Holder.Run"]` while `Holder.Load` under it passes; fails today because `SimdGuard` does not exist.
- `tests/Darkraise.Tests/Aot/SimdGuardTests.cs::Only_SimdSupport_reads_the_acceleration_flags` (unit, A11): over every method of `typeof(SimdSupport).Assembly`, compiler-generated members folded into their declaring method, asserts that the only declaring type whose IL calls `Vector128.get_IsHardwareAccelerated` or `Vector256.get_IsHardwareAccelerated` is `SimdSupport`; and that a fake type reading `Vector256.IsHardwareAccelerated` is named; fails today because `SimdGuard` does not exist (and, before Tasks 10 to 14, because of the sixteen reads outside `SimdSupport`).

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check.
Expected: the build fails with CS0103 for `SimdGuard`.

- [ ] **Step 3: Implement**

1. `SimdGuard` over `IlTypeReferences.Members` and the method signatures and local types (`MethodBody.LocalVariables`); extend `IlTypeReferences` only if a field or local type is not reachable otherwise.
2. `SimdChecks.Helpers`: for each SIMD check, the vector helpers it exercises (for example `simd ColorRows.Clamp` lists `ColorRows.Load`, `ColorRows.Store`; `simd CompositeKernels.OverNormal8` lists `CompositeKernels.BlendOne`, `Over`, `Scale`, `Round`), listed from the guard's first run under this rule: a method the guard reports as unchecked goes under a check only when that check's named method reaches it in the call graph (`UnreachedHelpers` enforces it); a reported method no checked kernel reaches is a kernel without a check, a gap in Tasks 5 or 9 to 14 that gets its check here.
3. A method the guard reports as x86-only, other than `ColorRows.Gather`, gets its Arm path through an `Isa`/`Portable` pair in `SimdOps` (spec §3.5), with a check.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: the three tests of `SimdGuardTests` pass. Then publish (C2), run `"$AOT_OUT/darkraise-aot" --expect v128 --minimum-expected-checks <N>` with `N` the workflows' value: exit 0; record the count and the time in the ledger.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.AotTests tests/Darkraise.Tests/Aot
git add tests/Darkraise.AotTests tests/Darkraise.Tests
git commit -m "test(aot): guard every simd kernel and its dispatch"
```

### Task 17: Documentation, registers and gates

**Files:**
- Modify: `src/Darkraise/Imaging/README.md` ("Performance floor")
- Create: `tests/Darkraise.AotTests/README.md`
- Modify: `CLAUDE.md`
- Modify: `docs/dforge/registers/2026-11-29-aot-matrix.md`, `docs/dforge/registers/2026-11-29-gates-declared.md`

**Interfaces:**
- Consumes: everything above.
- Produces: nothing.

**Items:** 2026-11-29-aot-matrix#1, 2026-11-29-aot-matrix#3
**Depends on:** Task 16
**Evaluation:** files 1 - spec 2 - coupling 0 - risk 0 = 3

- [ ] **Step 1: No new test, because the README and CLAUDE.md lines are prose that no script reads (the Imaging README's sample blocks, which `CodecDocumentationTests` reads, do not change)**

- [ ] **Step 2: Write the documentation**

1. `src/Darkraise/Imaging/README.md`, "Performance floor": every engine kernel has scalar, 128-bit and 256-bit paths; a NativeAOT consumer gets the 128-bit paths by default on x64 and arm64; x64 reaches the 256-bit paths with `-p:IlcInstructionSet=x86-64-v3`.
2. `tests/Darkraise.AotTests/README.md`: what the app proves (spec §1), the command line of C5 and the output of C7, how a module adds its checks (a `*Checks` class whose `Register` `CheckRegistry` calls; a SIMD kernel's check in a `SimdChecks.<Family>.cs` file and its helpers in `SimdChecks.Helpers`; the guards that fail until it does), the minimum in both workflows, and the publish command of each leg (the pool's, and spec §3.7's three hosted legs).
3. `CLAUDE.md`: `Darkraise.AotTests` in "Tests & Samples"; in "Build Commands" the dev-host publish and run (C2 and `darkraise-aot --expect v128`) and `tools/ci-dispatch.sh [--expect-step <name>]... <input>=<value>...`; in "CI" the pool's two AOT steps and the `aot=true` dispatch input.

- [ ] **Step 3: Run the checks**

Run: the Task check, then `timeout 300 python3 -m unittest tools.tests.test_gates_manifest -v`.
Expected: both pass.

- [ ] **Step 4: Commit the documentation and register row 3**

Aot-matrix row 3 stays open: `bash <plugin-root>/scripts/register set docs/dforge/registers/2026-11-29-aot-matrix.md 3 doing --note "A18 owed: one aot=true dispatch green on all five steps once hosted billing is restored; gate 9 at the M1 close"`; `bash <plugin-root>/scripts/register check docs/dforge/registers/2026-11-29-aot-matrix.md` reports 0 errors.

```bash
git add src/Darkraise/Imaging/README.md tests/Darkraise.AotTests/README.md CLAUDE.md
git add -f docs/dforge/registers/2026-11-29-aot-matrix.md
git commit -m "docs(aot): document the nativeaot check app"
```

- [ ] **Step 5: Integration check, gates and row 12**

1. Run the Integration check (push the branch with every commit, wait for the push run). `HEAD` is now the pushed commit, so `tools/ci-dispatch.sh` accepts it.
2. Run the gates that apply through dforge:running-gates (`docs/dforge/gates.md`): 1 and 2; 4 (`tools/gates/fuzz_floor.py`; a target whose source paths the epic touches needs a 61-minute fuzz dispatch on the branch); 5, the push run; 6, `tools/ci-dispatch.sh --expect-step "Corpus tests" corpus=true` (the change edits `src/Darkraise/Imaging/` and `.github/workflows/`; a second pool run, not a second push). Gate 9 waits for hosted billing (decision 2). A gate that needs a fix commit is pushed again before the next dispatch.
3. Once the push run is green: `bash <plugin-root>/scripts/register set docs/dforge/registers/2026-11-29-gates-declared.md 12 done --note "fixed by docs/dforge/plans/2026-11-29-aot-matrix.md Task 8; MaxAndMin_FollowTheIeeeMaximumAndMinimum passes on the dev host and the pool"`; `bash <plugin-root>/scripts/register check docs/dforge/registers/2026-11-29-gates-declared.md` reports 0 errors. This last commit is local only, after every dispatch:

```bash
git add -f docs/dforge/registers/2026-11-29-gates-declared.md
git commit -m "docs(registers): close the max and min row"
```
