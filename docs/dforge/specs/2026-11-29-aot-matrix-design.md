# NativeAOT platform matrix — design

**Written 2026-11-29.** M1 epic #8 of the portable media stack
(`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`, R58). darkraise-framework at `19b60c82b`.

**Execution strategy:** sequential — inline execution; one plan on `feat/aot-matrix` in the worktree
`../darkraise-framework-aot-matrix`, cut from `master`. Each task is verified on the dev host under the memory cap,
and the branch is pushed for CI once, at the end of the epic (decision 7).

**Depth:** full — new-subsystem

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-11-29).

1. **Process.** "Full dforge flow (Recommended)".
2. **Runners.** Asked: hosted runners after billing is restored, hosted for Windows and macOS with QEMU emulation for
   linux-arm64 on the pool, or self-hosted machines added to ghr. Context: hosted jobs are refused for account
   billing (dispatches 46153687020, 46176135680, 46209387834); `ubuntu-24.04-arm` has run in private repositories since
   January 2026 and bills like the others. Answer: **"Hosted, after billing (Recommended)"**: `windows-latest`,
   `macos-latest` and `ubuntu-24.04-arm`; the epic builds everything now, proves linux-x64 on the pool, and closes only
   after the owner restores billing and one dispatch passes on all four platforms.
3. **SIMD scope.** Asked what to do with the engine kernel families that have only 256-bit and scalar paths, and so
   run scalar on arm64: add 128-bit paths here, a separate M1 epic, or read R58 as covering the programme's own kernels
   only. Answer: **"Add 128-bit paths here (Recommended)"**: each gets a Vector128 path (AdvSimd on arm64, SSE on x64),
   bit-identical to scalar as their 256-bit paths are today, with forced-path tests like the primitives' A12.
4. **Modules.** Asked: the programme's modules, all of core, or the programme's modules plus an offline smoke check per
   other core folder. Answer: **"Programme modules (Recommended)"**: Imaging (codecs, pixels, the engine's kernels and
   a document round trip), IO (bits, compression, containers), and each later epic's folder as it lands; the data
   module plugs in through its own epic.
5. **Cadence.** Asked: the pool on every push with the hosted legs required at a milestone close, the hosted legs
   also required for epics that change a SIMD kernel, or the hosted legs required for every epic. Answer: **"Push x64,
   hosted at close (Recommended)"**: every push publishes and runs the app on the pool; a new `ci.yml` input
   `aot=true` runs all four platforms; a new gate 9 requires that dispatch green at a milestone close only.
6. **Approach.** Asked: a hand-written check app, a subset of the existing tests on xUnit 4.0's NativeAOT packages,
   or a `verify` command in `darkraise-bench` (the do-less option). Answer: **"Hand-written check app
   (Recommended)"**.
7. **How tasks are verified.** Not asked here: the owner decided it for the media programme on 2026-11-29 (gates-declared
   spec, decision 8): CI runs once per epic, at its end; builds and tests may run on the dev host under a memory-capped
   scope (`systemd-run --scope -p MemoryMax=6G -p CPUQuota=800%`, `-m:2`, an explicit timeout, `dotnet build-server
   shutdown` afterwards).

Finish: keep

Worktree: worktree

(Finish and Worktree from CLAUDE.md: "End of a plan or phase: commit locally, keep the branch, no merge and no push
unless told", and "One worktree per project".)

## 1. Goal and scope

R58 has two clauses. The first asks for a NativeAOT-published app that exercises every module of the programme and
passes in CI on linux-x64, linux-arm64, win-x64 and osx-arm64. The second asks that every SIMD kernel have a scalar
path and an Arm (AdvSimd) path beside its x86 paths. M1's exit criterion is "the NativeAOT test app passes on the four
platforms".

In scope:

- `tests/Darkraise.AotTests`, the test app (§3.1 to §3.4);
- checks for today's programme modules and for every SIMD kernel in core (§3.3, §3.4);
- a Vector128 path for each engine kernel family that has none (§3.5), and gates-declared register row 12
  (`ColorRowsTests.MaxAndMin_MirrorMathMaxAndMin` fails on hosts without x86-64-v3), which sits in that code (A19);
- two guard tests that keep "every module" and "every SIMD kernel" true as epics add code (§3.6);
- the pool step on every push, the `aot=true` dispatch, and repeatable `--expect-step` on `tools/ci-dispatch.sh`
  (§3.7);
- gate 9 in `docs/dforge/gates.md` (§3.8);
- the README and CLAUDE.md lines (§3.9).

Out of scope:

- the data module's NativeAOT app (data epic 7, `2026-11-29-data-aot-test-app-design.md`), which proves a different
  property (an unselected provider is absent from the binary) and keeps its own project and steps;
- Win32UI and the engine's Windows half (`src/Darkraise.Win32UI/Imaging`), which R58 does not name;
- AVX-512 paths and any speed target (R4 belongs to each codec epic and M13);
- new legs in `publish.yml`: it calls `portable-tests.yml`, so its gate picks up the pool steps of §3.7 and nothing
  else;
- conformance against reference decoders (R5, the corpora's job): the app proves the code works under NativeAOT, not
  that a decoder matches libpng.

## 2. What exists

- **Core is NativeAOT-clean when fully rooted.** On 2026-11-29 a throwaway project with
  `<TrimmerRootAssembly Include="Darkraise" />` published for linux-x64 on the dev host with zero warnings, and the
  binary (32 MB) ran (Riskiest assumption).
- **Instruction sets are fixed at compile time.** Under NativeAOT `IsSupported` and `IsHardwareAccelerated` fold to the
  build's `IlcInstructionSet`; a guarded path above it is removed from the binary. The x64 default is x86-64-v2
  (Vector128 accelerated, Vector256 not); `-p:IlcInstructionSet=x86-64-v3` accelerates Vector256; arm64's default
  accelerates Vector128 through AdvSimd. A binary built for v3 refuses to start on a CPU without it.
- **The pool has no AVX2** (portable benchmark register row 17: the VM reports `vector256=false`), so the v3 leg runs
  on a hosted x64 runner.
- **Primitives already have three widths.** `SimdWidth` (`Scalar`, `V128`, `V256`) and `SimdSupport.Detected`
  (`src/Darkraise/Imaging/Pixels/SimdSupport.cs`) select the path of the DCTs, colour conversion, resampling,
  `YCbCrMatrix` and `PixelConverter`; their A12 tests compare every width with scalar bit for bit.
  `KernelRunner` (`src/Darkraise/Imaging/Kernels/KernelDispatch.cs`) dispatches `IPixelRowKernel` kernels by the same
  level.
- **Twelve engine files have only 256-bit and scalar paths**, with no `Vector128` reference (about 290 `Vector256`
  uses): `Compositing/CompositeKernels.cs`, `Compositing/PyramidMath.cs`, `Develop/Pipeline/ColorRows.cs`,
  `Develop/Pipeline/CompiledDevelopPlan.cs` (`FrontRow`, `BackRow`), and in `Develop/Pipeline/Spatial/`:
  `SpatialKernels.cs` (`B3Smooth`, `Gaussian`, `Range3x3`), `Sharpening.cs`, `NoiseReduction.cs`, `PixelPack.cs`,
  `CoarseOps.cs`, `CoarseResult.cs` (`SampleRow`), `SpatialTileRenderer.cs` (dispatch only), and `Color/Matrix3.cs`.
  Most take a `bool vectorize` and pick `Vector256.IsHardwareAccelerated`; their tests (`SpatialKernelsTests`,
  `SharpeningVectorTests`, `NoiseReductionVectorTests`, `PixelPackTests`, `CompiledDevelopPlanRowTests`,
  `ColorRowsTests`) compare vector with scalar bit for bit. `ColorRows.Gather` uses `Avx2.GatherVector256` with an
  element-wise fallback.
- **Programme module folders** are the folders whose own `.editorconfig` makes CS1591 an error (gates-declared
  decision 4): today `src/Darkraise/IO`, `src/Darkraise/Imaging/Codecs` and `src/Darkraise/Imaging/Pixels`; each later
  epic adds one for its folder.
- **The data app's conventions.** `tests/Darkraise.Data.AotTests` (data epic 7, drafted on `master` at `19b60c82b`) has
  no test framework, writes the TRX subset that `tools/ci-summary.py` reads (its §3.4), is referenced by
  `Darkraise.Tests` so the core suite tests its host logic, and adds publish and run steps to the pool job. This app
  follows the same conventions.
- **Hosted legs.** `ci.yml` has dispatch-only `windows` (`windows-latest`) and, through `portable-tests.yml`, `macos`
  (`macos-latest`) jobs. `tools/ci-dispatch.sh --expect-step <name>` exits 1 when no job's step of that name succeeded.

## 3. Design

### 3.1 The project

`tests/Darkraise.AotTests` (namespace `Darkraise.AotTests`, `net10.0`, assembly name `darkraise-aot`, not packed), added
to `Darkraise Framework.slnx`. A console application with `PublishAot`, `IsAotCompatible`, `InvariantGlobalization`,
`TreatWarningsAsErrors` and `AnalysisLevel` `latest-recommended`, no `PackageReference`, and one project reference,
`src/Darkraise`.

- **All of core is rooted:** `<TrimmerRootAssembly Include="Darkraise" />`, so the native compiler analyses every core
  method, not only the ones a check reaches. With `TreatWarningsAsErrors` a trim or AOT warning fails the publish and
  produces no binary, so the CI steps need no warning scan.
- **No instruction set in the project.** The CI legs pass `-p:IlcInstructionSet=x86-64-v3` where they want it (§3.7).
- `src/Darkraise/Darkraise.csproj` grants internals to `darkraise-aot`: the SIMD checks call the internal kernels with a
  forced `SimdWidth`.
- The app grants internals to `Darkraise.Tests`, and `tests/Darkraise.Tests/Darkraise.Tests.csproj` gains a project
  reference to it, as it has to `Darkraise.Benchmarks`. The core suite then runs every check under the JIT (§4), and the
  pool job's `Build` step builds the app.

| Unit | What it does | Depends on |
|---|---|---|
| `Program` | passes the arguments, `CheckRegistry.All`, the console writers and the clock to `CheckHost`; returns its exit code | everything below |
| `CheckArguments` | parses the command line (§3.2) into the options, or a usage error | nothing |
| `CheckHost` | prints the platform line, checks the expected widths, runs the selected checks in order, prints one line per result, decides the exit code | `CheckArguments`, `TrxReport` |
| `CheckRegistry` | the list of every check, built by calling each module's `Register` method; no reflection | the module check classes |
| `Check`, `CheckContext` | a check is `(string Module, string Name, Action<CheckContext> Run)`; `CheckContext.Require(bool, string)` fails the check with its message, and `Random(int seed)` gives a seeded generator | nothing |
| `Modules/*Checks.cs` | one static class per module (`IoChecks`, `CodecChecks`, `PixelChecks`, `EngineChecks`, `SimdChecks`) whose `Register` adds its checks | `Darkraise` |
| `TrxReport` | writes the results file (§3.2) | nothing |

`CheckHost` takes the check list, the writers and the clock as arguments, so its tests pass fake checks.

`TrxReport` writes the TRX subset of the data app's spec §3.4, which `tools/ci-summary.py` already reads. If the data
app is on `master` when this plan starts, this project compiles its `TrxReport.cs` as a linked file; otherwise this
epic writes `tests/Darkraise.AotTests/TrxReport.cs` to the same contract and adds a register row asking the data epic to
link it, so one writer serves both apps.

### 3.2 The command line and its output

```
darkraise-aot [--module PREFIX]... [--expect WIDTHS] [--results FILE] [--minimum-expected-checks N]
```

- `--module PREFIX` runs only the checks whose module starts with `PREFIX` (repeatable; default all).
- `--expect WIDTHS` is a comma-separated subset of `v128,v256`, or `none`: the run fails before any check unless
  `Vector128.IsHardwareAccelerated` and `Vector256.IsHardwareAccelerated` are exactly the named set. This is how a CI
  leg proves it compiled the paths it claims to cover.
- `--results FILE` writes the TRX file, creating its directory, once before the first result and again after every
  result, so a killed run leaves the finished results.
- `--minimum-expected-checks N` fails the run when fewer than `N` checks ran.

An unknown option, a missing value, an unknown width or a negative `N` prints one usage line on standard error and
exits 2; nothing runs. Exit codes: 0 when every check passed; 1 when a check failed, the expected widths differ, fewer
than the minimum ran, or the results file cannot be written; 2 for a usage error.

Standard output:

```
darkraise-aot: linux-x64, Vector128+ Vector256-, Ssse3+ Sse41+ Avx2-, 41 checks
pass Imaging/Codecs png-round-trip 0.03 s
FAIL Imaging/Pixels simd PixelConverter.Rgba8ToBgra8 0.01 s
  V128 differs from Scalar at element 37: 0x3F800000 / 0x3F800001
result: 40 passed, 1 failed
```

The first line names the runtime identifier, both acceleration flags, the ISA flags the kernels depend on, each
followed by `+` or `-` (`Ssse3`, `Sse41`, `Avx2` on x64; `AdvSimd`, `AdvSimd.Arm64` on arm64), and the number of checks
selected. A failure's
message follows its line, indented two spaces. A check fails when it throws anything or a `Require` fails; a failed
check does not stop the run. Seconds use the invariant culture with two decimals.

### 3.3 Module checks

A check exercises its module through the same API a consumer uses, in memory: no files, no network, no Git LFS, so a
hosted runner needs only the checkout. Each check's expectations are self-contained (a round trip, an identity, or two
paths agreeing); no check pins a digest of floating-point output, because `MathF` transcendental functions may differ
between operating systems' math libraries.

| Module | Checks |
|---|---|
| `IO` | `Crc32` of `"123456789"` is `0xCBF43926`; `ByteSource` reads at offsets over memory and a stream agree |
| `IO/Bits` | LSB and MSB bit writers then readers round-trip seeded values of every width 1 to 32 |
| `IO/Compression` | `BoolEncoder`/`BoolDecoder` and `LzwEncoder`/`LzwDecoder` round-trip seeded data; `HuffmanCodeBuilder` codes decode through `HuffmanDecodeTable`; `QmDecoder` decodes the ITU-T T.81 Annex K.4 test sequence, as `QmDecoderTests` does |
| `IO/Containers` | a TIFF IFD written by `TiffIfdWriter` reads back through `TiffReader`; a RIFF and an ISOBMFF/HEIF stream built in the check parse to the boxes and items they hold |
| `Imaging/Codecs` | for every codec of `CodecRegistry.CreateDefault()`: each pixel format its encoder accepts round-trips a seeded synthetic image exactly through `Encode` and `DecodeToBuffer`, and `DecodeRegion` of a rectangle equals that rectangle of the full decode; a codec without an encoder fails this check until its epic adds a decode check of its own |
| `Imaging/Pixels` | every `PixelConverter` conversion pair the codecs use converts and, where lossless, converts back exactly; `PixelBuffer` rows and strides |
| `Imaging` (engine) | a document with two pixel layers saved as `.dfp` and reopened has the same layers, names, blend modes and pixels; a composite render of the reopened document equals that of the original |

Each later epic's module folder adds its `*Checks` class and calls its `Register` from `CheckRegistry`; the guard of
§3.6 fails until it does.

### 3.4 SIMD checks

`SimdChecks` registers one check per SIMD kernel (module = the kernel's folder, name = `simd <Type>.<Method>`). Each runs
the kernel at `Scalar`, `V128` and `V256`, whatever the build accelerates, over at least 10,000 seeded inputs (elements, or
blocks for a block kernel such as the 8×8 DCT) plus the edge inputs its existing JIT tests use (for floating-point kernels: ±0, ±∞, NaN with two payloads, the smallest
subnormal, the largest finite value; for integer kernels: the type's minimum and maximum), and requires every output of
`V128` and `V256` to equal `Scalar` bit for bit. A width the build does not accelerate still runs, through .NET's
software fallback, so all three paths are compiled and executed on every leg; `--expect` (§3.2) proves which ones ran
on hardware.

The kernels: the primitives' (`JpegIdct.Islow8x8`, `JpegFdct.Islow8x8`, `Quantize`,
`JpegColor` YCbCr↔RGB with its RGB, RGBA and BGRA outputs, `JpegResample` h2v1 and h2v2, `YCbCrMatrix`,
`PixelConverter`'s permutations, gray expansion and depth changes), `InvertKernel` through `KernelRunner`, and every
engine kernel of §3.5.

### 3.5 Engine kernels: the 128-bit paths

Each method of the twelve files of §2 that takes `bool vectorize` takes `SimdWidth width` instead, and gains a
`Vector128` path beside its `Vector256` one. The default overloads pass `SimdSupport.Detected` instead of
`Vector256.IsHardwareAccelerated`. `CompositeKernels.IsAccelerated` and `PyramidMath`'s condition test
`SimdSupport.Detected != SimdWidth.Scalar`. `Matrix3` gains a `Vector128` `Transform`.

- **Bit-identical to scalar.** The 128-bit path performs the same per-lane operations in the same order as the scalar
  and 256-bit paths, with no fused multiply-add the scalar path does not also use, so its output equals scalar bit for
  bit, including NaN payloads and signed zeros, as the 256-bit paths do today.
- **One body where possible.** Where a kernel's 256-bit body uses only operations that exist on `Vector128` with the
  same semantics, the two widths share one generic helper over the vector type, so the paths cannot drift; where an
  operation has no cross-platform equivalent it goes through an `Isa`/`Portable` pair as `SimdOps` does
  (`src/Darkraise/Imaging/Pixels/SimdOps.cs`).
- **`ColorRows.Gather`** gains a `Vector128<int>` overload; x64 uses `Avx2.GatherVector128` when `Avx2.IsSupported`,
  and every other target loads the elements one by one (arm64 has no gather instruction).
- **Tests.** Each existing vector-versus-scalar test becomes a theory over `V128` and `V256` against `Scalar`, run on
  every host. A dispatch test asserts that each kernel's default overload uses `SimdSupport.Detected`.
- **Row 12.** `ColorRows.Max` and `Min` are rewritten for both widths so that their output equals the kernel's scalar
  `Math.Max`/`Math.Min` bit for bit on every host, and `ColorRowsTests.MaxAndMin_MirrorMathMaxAndMin` runs at both widths
  and passes on the dev host, which lacks x86-64-v3 (A19). If the investigation shows `Math.Max` itself differs between
  hosts for two NaN operands, the test compares with the kernel's scalar path instead, and the finding is recorded in
  the register.

The `src/Darkraise/Imaging/README.md` "Performance floor" section changes to say that every engine kernel has scalar,
128-bit and 256-bit paths, that a NativeAOT consumer gets the 128-bit paths by default on x64 and arm64, and that x64
reaches the 256-bit paths with `x86-64-v3`.

### 3.6 Guards

Two tests in the core suite (`tests/Darkraise.Tests/Aot/`), so a later epic cannot leave R58 behind:

- **Every module has a check.** The test lists the folders under `src/Darkraise` that hold an `.editorconfig` setting
  CS1591 to `error`, plus `Imaging` for the engine, and fails for each folder that no registered check covers. A check
  covers a CS1591 folder when its module is that folder or one below it; `Imaging` is covered only by a check whose
  module is exactly `Imaging`, so the codec and pixel checks cannot stand in for the engine's.
- **Every SIMD kernel has two widths and a check.** Extending the IL scanner
  (`tests/Darkraise.Tests/Imaging/Architecture/IlTypeReferences.cs`), the test lists every core type whose methods
  reference `Vector256<T>`, `Vector128<T>` or a class of `System.Runtime.Intrinsics.X86` or `.Arm`. It fails for each
  type that references `Vector256<T>` but not `Vector128<T>`, and for each such type that `SimdChecks` does not list in
  its inventory. An allowlist entry needs a reason (today: `SimdSupport`, `KernelDispatch`, which dispatch only).

### 3.7 CI

**Pool, every push** (`portable-tests.yml`, job `linux`), two steps after `Corpus tests` and before `Start database
servers`, so the native compiler never holds memory beside the servers:

1. `Publish the AOT test app`, id `aot`, under `${{ !cancelled() && steps.build.outcome == 'success' }}`: checks the
   link tools as the bench job does (`tools/ci-tool-check.sh clang pkg:zlib=zlib1g-dev`), then `dotnet publish
   tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -o "$RUNNER_TEMP/aot" -m:2`.
2. `AOT tests (linux-x64)`, under `${{ !cancelled() && steps.aot.outcome == 'success' }}`, `timeout-minutes: 10`:
   `"$RUNNER_TEMP/aot/darkraise-aot" --expect v128 --minimum-expected-checks N --results
   "$GITHUB_WORKSPACE/test-results/aot/aot.trx"`, where `N` is the number of checks registered when this epic merges,
   written into the workflow; a workflow test fails when an `N` of any leg exceeds `CheckRegistry.All.Count`, so a
   removed check shows, and later epics raise `N` as they add checks.

The `Summary` step adds `--suite aot=test-results/aot` whenever the publish step succeeded. A failed publish makes the
job red and skips only step 2. `publish.yml` calls this workflow too, so its Linux gate gains the same two steps.

**Hosted, on dispatch** (`ci.yml`): a boolean input `aot`, "Also publish and run the NativeAOT test app on win-x64,
linux-arm64 and osx-arm64", and a job `aot` under `github.event_name == 'workflow_dispatch' && inputs.aot`, with a
matrix of three legs and `timeout-minutes: 45`:

| Leg | `runs-on` | Publishes and runs |
|---|---|---|
| win-x64 | `windows-latest` | `-r win-x64`, `--expect v128`, step `AOT tests (win-x64)`; then `-r win-x64 -p:IlcInstructionSet=x86-64-v3`, `--expect v128,v256`, step `AOT tests (win-x64, x86-64-v3)` |
| linux-arm64 | `ubuntu-24.04-arm` | `-r linux-arm64`, `--expect v128`, step `AOT tests (linux-arm64)` |
| osx-arm64 | `macos-latest` | `-r osx-arm64`, `--expect v128`, step `AOT tests (osx-arm64)` |

Each leg checks out without LFS, runs `./.github/actions/setup-dotnet`, publishes, runs with a step timeout of 10
minutes, uploads `test-results/aot` as artifact `aot-<leg>`, writes the summary, and shuts the build server down. The
dispatch also runs the `portable` job, and with it the pool's `AOT tests (linux-x64)` step. The `bench`, `fuzz` and
`references` dispatches refuse `aot` as they refuse the other inputs; `aot` combines with `windows`, `macos` and
`corpus`. The concurrency group gains `inputs.aot`.

**`tools/ci-dispatch.sh`** takes `--expect-step` more than once; it exits 1 unless every named step concluded success
in some job of the run. `tools/tests/test_workflows.py` and the script's own tests cover the new input, the job, the
steps' names and conditions, and the repeated option.

### 3.8 Gate 9

`docs/dforge/gates.md` gains:

```
## 9. NativeAOT matrix
Command: `tools/ci-dispatch.sh --expect-step "AOT tests (linux-x64)" --expect-step "AOT tests (win-x64)"
  --expect-step "AOT tests (win-x64, x86-64-v3)" --expect-step "AOT tests (linux-arm64)"
  --expect-step "AOT tests (osx-arm64)" aot=true`
Green: exit 0
Evidence: exit
Applies: a milestone close (`GATES_BASE=all`)
Why: R58, the app passes on the four platforms with every width compiled; each push already runs the linux-x64 leg
  (gate 5).
```

The gate's text is checked by the existing gates tests the way gates 5 and 6 are.

### 3.9 Documentation

`tests/Darkraise.AotTests/README.md`: what the app proves, the command line, how a module adds its checks, and the
publish commands for each leg. CLAUDE.md: the project in "Tests & Samples", the publish and run commands in "Build
Commands", and the `aot` input in "CI".

## 4. Testing

- **Every check passes under the JIT.** A theory in `Darkraise.Tests` runs each registered check through `CheckHost`
  on the host's JIT, so a check that is wrong fails on every push without a NativeAOT build, and the same check then
  runs native in the AOT step.
- **Host logic.** `CheckArguments` (every option, every usage error, exit 2 with nothing run), `CheckHost` (pass, fail,
  a throwing check, `--expect` mismatch, the minimum, `--module` selection, the output lines of §3.2) with fake checks
  and a fixed clock; `TrxReport` against the shared fixture (`tools/tests/fixtures/data-aot.trx` or this epic's own if
  §3.1's second branch applies).
- **Engine kernels.** §3.5's theories over both widths, on the dev host (x64, no v3), the pool and, on the `aot`
  dispatch's macOS leg, arm64 through the app's SIMD checks.
- **Guards.** Each guard test has a negative case built from a fake list or a fake type set: a module folder with no
  check, and a type with `Vector256<T>` but no `Vector128<T>`, are each reported by name.
- **Workflows.** `tools/tests/test_workflows.py` cases for the two pool steps, the `aot` input, job and matrix, and the
  refusal in `bench`, `fuzz` and `references`; `tools/ci-dispatch.sh`'s tests for repeated `--expect-step`.

## 5. Task order

1. The project with a `Program` that prints only the platform line; published for linux-x64 on the dev host with all
   of core rooted, and run. This repeats the riskiest assumption in the real project before anything is built on it.
2. `CheckArguments`, `CheckHost`, `TrxReport` and their tests.
3. The module checks of §3.3 and the JIT theory.
4. The engine kernels' 128-bit paths (§3.5), one file family per task, each with its widened tests; row 12 with
   `ColorRows`.
5. `SimdChecks` and the two guards.
6. The pool steps, the `aot` dispatch, `ci-dispatch.sh`, gate 9 and their tests.
7. Documentation; then the push run (gate 5) and the final review. The `aot=true` dispatch and gate 9 wait for the
   owner to restore hosted billing (decision 2).

## Acceptance

A1. [test, high] `tests/Darkraise.AotTests` publishes for linux-x64 with `PublishAot`, `TreatWarningsAsErrors` and `<TrimmerRootAssembly Include="Darkraise" />` and produces a binary; the publish prints no warning.
A2. [test, neg, high] `tests/Darkraise.AotTests` has no `PackageReference`, references no project other than `src/Darkraise`, sets no `IlcInstructionSet`, and neither it nor `src/Darkraise` names an `IL2xxx` or `IL3xxx` code in `NoWarn` or `WarningsNotAsErrors` or sets `SuppressTrimAnalysisWarnings`, `EnableTrimAnalyzer`, `EnableAotAnalyzer` or `IlcTreatWarningsAsErrors`.
A3. [test, high] Every option of §3.2 behaves as stated: `--module` selects by prefix, `--expect` fails the run before any check when the acceleration flags differ from the named set, `--minimum-expected-checks` fails a run with fewer checks, and `--results` writes a TRX file that `tools/ci-summary.py --suite aot=<dir>` reads with the same totals.
A4. [test, neg, high] An unknown option, a missing value, an unknown width or a negative minimum prints one usage line on standard error, exits 2, runs no check and writes no results file.
A5. [test, high] A run whose checks all pass exits 0; a run with one failing or throwing check prints `FAIL`, the indented message and the result line, still runs the remaining checks, and exits 1.
A6. [test, high] Under the JIT in `Darkraise.Tests`, every registered check passes on the dev host and on the pool.
A7. [test, high] The `IO`, `IO/Bits`, `IO/Compression`, `IO/Containers`, `Imaging/Codecs`, `Imaging/Pixels` and `Imaging` checks of §3.3 exist and pass, including a round trip of every codec of `CodecRegistry.CreateDefault()` for every pixel format its encoder accepts and the `.dfp` document round trip.
A8. [test, neg, high] No check reads a file, opens a socket or reads Git LFS content: an IL scan of the app's assembly finds no reference to `System.IO.File`, `FileStream`, `Directory`, `FileInfo`, `DirectoryInfo` or any `System.Net` type outside `TrxReport` and `Program`.
A9. [test, high] For every kernel listed in §3.4, the app's SIMD check compares `V128` and `V256` with `Scalar` over at least 10,000 seeded inputs plus the edge inputs, and passes on the dev host and in the pool's AOT step.
A10. [test, high] Each of the twelve engine files of §2 has a `Vector128` path selected by a `SimdWidth` parameter; its vector-versus-scalar tests run at `V128` and `V256` and pass bit for bit on the dev host and the pool.
A11. [test, high] Each engine kernel's default overload dispatches on `SimdSupport.Detected`: on a host where `Vector256` is not accelerated and `Vector128` is, it runs the 128-bit path.
A12. [test, neg, high] The module guard fails, naming the folder, when a folder with a CS1591-error `.editorconfig` (or `Imaging`) has no registered check.
A13. [test, neg, high] The SIMD guard fails, naming the type, when a core type references `Vector256<T>` without `Vector128<T>`, or references a SIMD type and is absent from `SimdChecks`' inventory and the allowlist.
A14. [test, high] On a push, the pool job publishes the app for linux-x64 and runs `AOT tests (linux-x64)` with `--expect v128`, and the summary table has an `aot` row; a failed publish makes the job red and skips only the run step.
A15. [test, high] `ci.yml` has the boolean input `aot` and the job `aot` with the three legs, publishes and steps of §3.7; `bench`, `fuzz` and `references` refuse it; the concurrency group includes it.
A16. [test, high] `tools/ci-dispatch.sh` accepts repeated `--expect-step` and exits 1 when any named step did not conclude success in some job of the run.
A17. [test, high] `docs/dforge/gates.md` declares gate 9 as §3.8 gives it, applying at a milestone close.
A18. [demo, high] One `aot=true` dispatch on the branch is green on all five steps (`AOT tests (linux-x64)`, `(win-x64)`, `(win-x64, x86-64-v3)`, `(linux-arm64)`, `(osx-arm64)`), each platform line showing the widths its `--expect` named. Owed until the owner restores hosted billing (decision 2).
A19. [test, medium] `ColorRowsTests.MaxAndMin_MirrorMathMaxAndMin` runs at both widths and passes on the dev host, which lacks x86-64-v3, and on the pool (gates-declared register row 12 closed). Q: absorb gates-declared row 12 into this epic, since §3.5 rewrites `ColorRows.Max` and `Min` for the 128-bit path anyway?
A20. [demo, high] `src/Darkraise/Imaging/README.md`'s performance floor, `tests/Darkraise.AotTests/README.md` and CLAUDE.md say what §3.5 and §3.9 give.

## Riskiest assumption

**All of core, fully rooted, publishes with NativeAOT at zero warnings and runs on each of the four platforms.** If
it fails, the app cannot root core and the epic shrinks to whatever a check happens to reach.

Evidence, 2026-11-29: a throwaway project (`AotProbe.csproj` in the session scratchpad: `net10.0`, `PublishAot`,
`InvariantGlobalization`, a project reference to `src/Darkraise`, `<TrimmerRootAssembly Include="Darkraise" />`)
published on the dev host with `dotnet publish -c Release -r linux-x64 -m:2` under the memory cap: exit 0, no warning
line in the log, a 32 MB binary that ran. The other three platforms compile the same IL, and core has no native import
and no platform-conditional code (`CorePortabilityTests`), so a difference can come only from the native toolchain of
each image; that part is unverified until the `aot=true` dispatch runs (A18), and the plan's first task repeats the
linux-x64 probe in the real project.

The second assumption, that the 128-bit paths can equal scalar bit for bit on both SSE and AdvSimd, rests on the
primitives' A12 results on the pool and on the engine's 256-bit tests, which passed on `macos-latest` (arm64, Vector256
through the software fallback; cross-platform register row 60, run 38390384240).

## Alternatives considered

- **QEMU emulation for linux-arm64 on the pool** (decision 2): no billing, but cross-compiling needs an arm64 sysroot on
  every pool host, and an emulated pass is not a hardware pass.
- **xUnit 4.0's NativeAOT packages** (decision 6): reuses real tests, but adds a second xUnit major version beside the
  repository's v3 suites and source-generated discovery the other suites do not use.
- **A `verify` command in `darkraise-bench`** (decision 6): no new project, but that binary is codec-only, published
  only at x86-64-v3 for timing, and would mix correctness checks into a benchmark tool.
- **Pinned output digests in the checks:** rejected because floating-point kernels call `MathF` functions whose last
  bit may differ between operating systems; agreement between paths and round trips carry the proof instead.
