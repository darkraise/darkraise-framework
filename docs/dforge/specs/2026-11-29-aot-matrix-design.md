# NativeAOT platform matrix — design

**Written 2026-11-29.** M1 epic #8 of the portable media stack
(`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`, R58). darkraise-framework at `19b60c82b`.

**Execution strategy:** sequential — inline execution; one plan on `feat/aot-matrix` in the worktree
`../darkraise-framework-aot-matrix`, cut from `master`. Each task is verified on the dev host under the memory cap,
and the branch is pushed for CI once, at the end of the epic (decision 7).

**Depth:** full — new-subsystem

## Decisions

> Amendment 2026-11-29: merging `master` gave gate 9 to the data review, so the gate this spec calls gate 9
> is gate 10 in `docs/dforge/gates.md`.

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
8. **Row 12.** Asked at the spec review whether this epic absorbs gates-declared register row 12. Answer: **"Absorb
   row 12 (Recommended)"**: §3.5 fixes it and A19 closes that row.

Early CI: first — consented 2026-11-29

(Early CI: the owner chose "After first kernel family (Recommended)": one `aot=true` dispatch on the pushed branch
after the first engine kernel family's 128-bit path, only if hosted billing has been restored by then; otherwise none.)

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
  binary (32 MB) ran (Riskiest assumption). From a clean `obj`, under the memory cap with `-m:2`, the publish took
  46 s and the scope's `memory.peak` was 3.4 GiB (page cache included, so an upper bound).
- **`ISimdVector<TSelf, T>` is not public** in the .NET 10.0.15 reference assemblies (`System.Runtime.Intrinsics.dll`
  names no such type), so one generic body over `Vector128<T>` and `Vector256<T>` would need a wrapper of our own.
- **Vector widths are fixed at compile time.** Under NativeAOT `Vector128.IsHardwareAccelerated` and
  `Vector256.IsHardwareAccelerated` are fixed by the build's `IlcInstructionSet`, and a path guarded by them above it
  is removed from the binary. (`IsSupported` of an instruction set above the baseline may still be a run-time check, so
  the platform line can show `Avx2+` beside `Vector256-`; `--expect` reads only the two width flags.) The x64 default is x86-64-v2
  (Vector128 accelerated, Vector256 not); `-p:IlcInstructionSet=x86-64-v3` accelerates Vector256; arm64's default
  accelerates Vector128 through AdvSimd. A binary built for v3 refuses to start on a CPU without it.
- **The pool has no AVX2** (portable benchmark register row 17: the VM reports `vector256=false`), so the v3 leg runs
  on a hosted x64 runner.
- **Primitives already have three widths.** `SimdWidth` (`Scalar`, `V128`, `V256`) and `SimdSupport.Detected`
  (`src/Darkraise/Imaging/Pixels/SimdSupport.cs`) select the path of the DCTs, colour conversion, resampling,
  `YCbCrMatrix` and `PixelConverter`; their A12 tests compare every width with scalar bit for bit.
  `KernelRunner` (`src/Darkraise/Imaging/Kernels/KernelDispatch.cs`) dispatches `IPixelRowKernel` kernels by the same
  level.
- **Twelve engine files have only 256-bit and scalar paths**, with no `Vector128` reference (268 `Vector256`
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
| `Check`, `CheckContext` | a check is `(string Module, string Name, Action<CheckContext> Run)`; `CheckContext.Require(bool, string)` fails the check with its message, `Random(int seed)` gives a seeded generator, and `CreateTempDirectory()` gives a fresh directory under `Path.GetTempPath()` that the context deletes after the check | nothing |
| `Modules/*Checks.cs` | one static class per module (`IoChecks`, `CodecChecks`, `PixelChecks`, `EngineChecks`, `SimdChecks`) whose `Register` adds its checks | `Darkraise` |
| `TrxReport` | writes the results file (§3.2) | nothing |

`CheckHost` takes the check list, the writers and the clock as arguments, so its tests pass fake checks.

`TrxReport` writes the TRX subset of the data app's spec §3.4, which `tools/ci-summary.py` already reads. Its input is
`TrxResult(string TestName, TrxOutcome Outcome, TimeSpan Duration, string? Message)` with `TrxOutcome` `Passed`,
`Failed` or `NotExecuted`, all three in one file, `TrxReport.cs`, namespace `Darkraise.Testing.Trx`, so the file can be
compiled into either app as a linked file. If the data app is on `master` when this plan starts and its writer already
takes this input, this project links its file; otherwise this epic writes `tests/Darkraise.AotTests/TrxReport.cs` to
this contract and adds a register row asking the data epic to link it. Either way the writer is tested once, by the
epic that owns the file: `Darkraise.Tests` references both apps, so naming the internal `TrxReport` there would be
ambiguous (CS0433), and this app's copy is reached only through `CheckHost` and the file it writes. The data spec's
fixture is `tools/tests/fixtures/trx/data-aot.trx`.

### 3.2 The command line and its output

```
darkraise-aot [--module PREFIX]... [--expect WIDTHS] [--results FILE] [--minimum-expected-checks N]
```

- `--module PREFIX` runs only the checks whose module starts with `PREFIX` (repeatable; default all).
- `--expect WIDTHS` is a comma-separated subset of `v128,v256`, or `none`: the run fails before any check unless
  `Vector128.IsHardwareAccelerated` and `Vector256.IsHardwareAccelerated` are exactly the named set. This is how a CI
  leg proves it compiled the paths it claims to cover.
- `--results FILE` writes the TRX file, creating its directory, once before the first result and again after every
  result, each time to a temporary file in the same directory that then replaces `FILE`, so a killed run leaves the
  finished results and never half a file.
- `--minimum-expected-checks N` fails the run when fewer than `N` checks ran.

An unknown option, a missing value, an unknown width or a negative `N` prints one usage line on standard error and
exits 2; nothing runs. Exit codes: 0 when every check passed; 1 when a check failed, the expected widths differ, fewer
than the minimum ran, or the results file cannot be written; 2 for a usage error.

Standard output:

```
darkraise-aot: linux-x64, Vector128+ Vector256-, Ssse3+ Sse41+ Avx2-, 41 checks
pass Imaging/Codecs/Png round-trip 0.03 s
FAIL Imaging/Pixels simd PixelConverter.Rgba8ToBgra8 0.01 s
  V128 differs from Scalar at element 37: 0x3F800000 / 0x3F800001
result: 40 passed, 1 failed
```

The first line names the runtime identifier, both acceleration flags, the ISA flags the kernels depend on, each
followed by `+` or `-` (`Ssse3`, `Sse41`, `Avx2` on x64; `AdvSimd`, `AdvSimd.Arm64` on arm64), and the number of checks
selected. A failure's
message follows its line, indented two spaces. A check fails when it throws anything or a `Require` fails; a failed
check does not stop the run. Seconds use the invariant culture with two decimals.

Before each check the host writes `start <module> <name>` to standard error and flushes it. A check that hangs until the
step's timeout, or faults the process (an access violation under NativeAOT is fatal, not an exception), therefore
leaves its name as the last line of the step's log.

### 3.3 Module checks

A check reads no repository file, uses no network and needs no Git LFS, so a hosted runner needs only the checkout.
Codec and engine checks use the public API; the `IO` types are internal, and their checks reach them through the
`InternalsVisibleTo` of §3.1. The engine check is the one check that touches the file system, because the public
`.dfp` save and open take a path (`DocumentManager.SaveAsync`, `OpenDfpAsync`) and every `EngineRuntime` creates a
scratch file and a recovery session. It takes a fresh directory from `CheckContext.CreateTempDirectory()` (under
`Path.GetTempPath()`), creates its runtime with `ScratchDirectory`, `Recovery.RecoveryDirectory` and its own
`ApplicationName` all set inside that directory, saves and reopens there, disposes the runtime, and deletes the
directory in `finally`; it never creates a runtime with default options, so no run writes into or sweeps the user's
profile. Each check's expectations are self-contained (a round trip, an identity, or two
paths agreeing); no check pins a digest of floating-point output, because `MathF` transcendental functions may differ
between operating systems' math libraries.

| Module | Checks |
|---|---|
| `IO` | `Crc32` of `"123456789"` is `0xCBF43926`; `ByteSource` reads at offsets over memory and a stream agree |
| `IO/Bits` | LSB and MSB bit writers then readers round-trip seeded values of every width 1 to 32 |
| `IO/Compression` | `BoolEncoder`/`BoolDecoder` and `LzwEncoder`/`LzwDecoder` round-trip seeded data; `HuffmanCodeBuilder` codes decode through `HuffmanDecodeTable`; `QmDecoder` decodes the ITU-T T.81 Annex K.4 test sequence, as `QmDecoderTests` does |
| `IO/Containers` | a TIFF IFD written by `TiffIfdWriter` reads back through `TiffReader`; a RIFF and an ISOBMFF/HEIF stream built in the check parse to the boxes and items they hold |
| `Imaging/Codecs/<Codec>` | one check per codec, its module the codec's folder (`Imaging/Codecs/Png`, `/Bmp`, `/Gif`), by capability. Encode and decode (PNG): each pixel format its encoder accepts round-trips a seeded synthetic image exactly through `Encode` and `DecodeToBuffer`, and `DecodeRegion` of a rectangle equals that rectangle of the full decode. Decode only (BMP): files the check builds in memory (24-bit, and 32-bit `BI_BITFIELDS` with a 108-byte header so the alpha mask is read) decode to the pixels it wrote, and `DecodeRegion` as above. Encode only (GIF): an image of at most 255 opaque colours (above that `GifQuantizer` reduces) encoded with dithering off is parsed in the check, its indices LZW-decoded with `LzwDecoder`, and the palette lookups equal the source. `Imaging/Codecs/Dct` is covered by its `SimdChecks` entries; `Imaging/Codecs` itself by a registry check (`CreateDefault()` resolves each codec by signature) |
| `Imaging/Pixels` | every `PixelConverter` conversion pair the codecs use converts and, where lossless, converts back exactly; `PixelBuffer` rows and strides |
| `Imaging` (engine) | a document with two pixel layers saved as `.dfp` and reopened has the same layers, names, blend modes and pixels; a composite render of the reopened document equals that of the original |

Each later epic's module folder adds its `*Checks` class and calls its `Register` from `CheckRegistry`; the guard of
§3.6 fails until it does.

### 3.4 SIMD checks

`SimdChecks` registers one check per SIMD kernel (module = the kernel's folder, name = `simd <Type>.<Method>`). It is
the one place a width comparison is written: the JIT theory of §4 runs it in the core suite. Every existing xUnit test
that runs a kernel on two paths and compares them moves into it with its inputs and sizes; the plan derives that list
from the code (today it includes `SpatialKernelsTests`, `SharpeningVectorTests`, `NoiseReductionVectorTests`,
`PixelPackTests`, `CoarseRowTests`, `CompositeKernelParityTests`, `PyramidTests`, `CompiledDevelopPlanRowTests`,
`ColorRowsTransferTests`, `ColorRowsTests.VectorApply_IsTheScalarApply_BitForBit` and the primitives' A12 width
comparisons) and records it as a table of moved methods and where their inputs sit (A22). Tests that use a path as an
oracle for other behaviour (`V036NoiseReductionOracle`, `SharpeningTests`) and tests of kernel-specific behaviour stay
where they are.

Each check runs the kernel at `Scalar`, `V128` and `V256`, whatever the build accelerates:

- **Inputs:** at least 10,000 seeded inputs (elements, or blocks for a block kernel such as the 8×8 DCT), plus the edge
  inputs (floating-point: ±0, ±∞, NaN with two payloads, the smallest subnormal, the largest finite value; integer: the
  type's minimum and maximum).
- **Lengths:** with `S` the largest number of elements one loop iteration of any width consumes, in the unit of the
  kernel's own length parameter (for example 64 input bytes for the 2:1 downsamplers), a row kernel runs at every
  length from 0 to 2`S` + 1, so every remainder follows at least one full iteration of each width. A plane kernel runs
  every such width at heights 1, 2, 3 and one larger value.
- **Bounds:** every source and destination sits inside a larger array with at least 64 guard bytes on each side,
  filled with a sentinel pattern; the check fails when a guard byte changed or a source changed.
  Amended 2026-11-29: a kernel that takes a whole array and indexes it from 0 gets the guard after the body only
  (`Guarded<T>.Trailing`), because it writes through bounds-checked spans, so a write before index 0 throws and
  fails the check; a kernel that writes through unchecked references keeps both guards.
- **Equality:** every output of `V128` and `V256` equals `Scalar` bit for bit, with one exception fixed now and
  defined per run by the scalar result: in a run whose inputs hold a NaN together with a second NaN bit pattern or an
  infinity, a lane whose `Scalar` output is a NaN need only be a NaN in the other widths. Which payload survives an
  operation with two NaN operands (one may come from ∞ − ∞ or 0 × ∞ inside the kernel) can follow operand order, which
  the compiler may commute differently in scalar and vector code. Every other lane and every other run is bit for bit,
  and kernels that only move or select values (`ColorRows.Max`, `Min`, `Clamp`, `Gather`, the `PixelConverter`
  permutations, `PixelPack`) get no exception. The edge inputs are scheduled so that runs with a single NaN pattern and
  no infinity, and mixed runs, both occur.

A width the build does not accelerate still runs, through .NET's software fallback, so all three paths are compiled and
executed on every leg; `--expect` (§3.2) proves which ones ran on hardware.

The kernels: the primitives' (`JpegIdct.Islow8x8`, `JpegFdct.Islow8x8`, `Quantize`, `JpegColor` YCbCr↔RGB with its
RGB, RGBA and BGRA outputs, `JpegResample` h2v1 and h2v2, `YCbCrMatrix`, `PixelConverter`'s permutations, gray
expansion and depth changes), `InvertKernel` (its `ProcessRow`, `ProcessRowV128` and `ProcessRowV256` called directly,
plus one call through `KernelRunner` to confirm dispatch), and every engine kernel of §3.5.

### 3.5 Engine kernels: the 128-bit paths

Every kernel method of the twelve files of §2 gets an internal entry point that takes `SimdWidth width`, and a
`Vector128` path beside its `Vector256` one:

- methods that take `bool vectorize` take `SimdWidth width` instead;
- each `CompositeKernels` method that branches inline on `Vector256.IsHardwareAccelerated` becomes an internal overload
  taking `SimdWidth`, which the existing method calls with `SimdSupport.Detected`; `IsAccelerated` becomes
  `SimdSupport.Detected != SimdWidth.Scalar`;
- the public `PyramidMath.Downsample2x2` keeps its signature and calls an internal `Downsample2x2(…, SimdWidth)`;
- `Matrix3` gains a `Vector128<float>` `Apply` beside the 256-bit one.

The default paths pass `SimdSupport.Detected` instead of `Vector256.IsHardwareAccelerated`, so x64 without AVX2 and
arm64 run the 128-bit paths.

- **Bit-identical to scalar.** The 128-bit path performs the same per-lane operations in the same order as the scalar
  and 256-bit paths, with no fused multiply-add the scalar path does not also use, so its output equals scalar bit for
  bit, including NaN payloads and signed zeros, as the 256-bit paths do today.
- **A body per width.** The 128-bit body is written beside the 256-bit one, not as one generic body: with
  `ISimdVector` internal (§2), sharing would need an abstraction of our own across twelve files. Drift between the two
  bodies is what `SimdChecks` (§3.4) catches. An operation with no cross-platform equivalent goes through an
  `Isa`/`Portable` pair as `SimdOps` does (`src/Darkraise/Imaging/Pixels/SimdOps.cs`).
- **`ColorRows.Gather`** gains a `Vector128<int>` overload that loads the elements one by one on every target: the
  128-bit path runs on x64 only without AVX2, and arm64 has no gather instruction.
- **Tests.** The width comparisons are `SimdChecks`' (§3.4). Dispatch is held by an IL test: no core method outside
  `SimdSupport` reads `Vector128.IsHardwareAccelerated` or `Vector256.IsHardwareAccelerated` (seventeen call sites in
  the twelve files do today, such as `CompositeKernels.cs:24` and `SpatialTileRenderer.cs:134`), so every default
  path goes through `SimdSupport.Detected`.
- **Row 12.** The step starts by reproducing the failure: on the dev host it prints, for each failing pair of
  `ColorRowsTests.Specials`, the bits of `Math.Max`, of `ColorRows.Max` and of the rule below, and records them in the
  register (the registers disagree on the cause: gates-declared row 12 blames a missing x86-64-v3 and says the pool
  passes, while the pool has no AVX2). If the vector side departs from the rule, the step stops and reports. Then
  `ColorRows.Max` and `Min` (both widths) and every scalar stage that today calls `Math.Max`/`Math.Min` on floats
  (`CompiledDevelopPlan.cs:495-497`, `:648-650`, `:665-667`, `:988-992`; `CoarseOps.cs:29`, `:40-42`, `:110`,
  `:116`) use one rule, written once as comparisons and selects in a scalar helper beside the
  vector ones (`ColorRows.MaxScalar`/`MinScalar`): IEEE 754:2019 maximum and minimum, returning one operand's bits
  unchanged: a NaN operand wins (`x` when both are NaN), and of `+0` and `-0` the maximum gives `+0` and the minimum
  `-0`, as the vector code's comments in `ColorRows.cs` state today. The scalar
  and vector paths then agree by construction on every host, whatever `Math.Max` does there.
  `ColorRowsTests.MaxAndMin_MirrorMathMaxAndMin` becomes a test of that rule at both widths and the scalar helper, over
  the same special values, and passes on the dev host, which lacks x86-64-v3 (A19). The narrower fix, testing only a
  constant `0f` operand, does not hold: `CompiledDevelopPlan` also calls `Max(r, Max(g, b))`. The helper costs more
  instructions than the `Math.Max` intrinsic in the scalar stages (row tails and single-pixel calls); their speed is not
  gated in this epic, since the develop benchmark rows run only on Windows.

The `src/Darkraise/Imaging/README.md` "Performance floor" section changes to say that every engine kernel has scalar,
128-bit and 256-bit paths, that a NativeAOT consumer gets the 128-bit paths by default on x64 and arm64, and that x64
reaches the 256-bit paths with `x86-64-v3`.

### 3.6 Guards

Two tests in the core suite (`tests/Darkraise.Tests/Aot/`), so a later epic cannot leave R58 behind:

- **Every module has a check.** The test takes the folders under `src/Darkraise` that hold an `.editorconfig` setting
  CS1591 to `error` (the roots) and lists every folder at or below a root that contains a `.cs` file, plus `Imaging`
  for the engine. It fails for each listed folder that no registered check covers. A check covers a folder when its
  module is that folder or one below it; `Imaging` is covered only by a check whose module is exactly `Imaging`, so the
  codec and pixel checks cannot stand in for the engine's. An allowlist entry needs a reason; today
  `Imaging/Codecs/Jpeg`, `Imaging/Codecs/Tiff` and `Imaging/Codecs/WebP` hold only encoder options ("options only;
  the codec's epic removes the entry"). Should `src/Darkraise/Data` gain a CS1591 `.editorconfig`, it takes an entry
  too ("the data module's own app", decision 4). The test also fails for each non-abstract `IImageCodec`
  implementation in core that the codec checks do not list.
- **Every SIMD kernel has an Arm path, two widths and a check.** Extending the IL scanner
  (`tests/Darkraise.Tests/Imaging/Architecture/IlTypeReferences.cs`, with its per-member `Members`), the test lists
  every core type and method that references a generic vector type of `System.Runtime.Intrinsics`
  (`Vector64<T>` to `Vector512<T>`), `System.Numerics.Vector<T>`, or a class of `System.Runtime.Intrinsics.X86` or
  `.Arm`. It first folds each compiler-generated nested type (closures, lambdas: `CompilerGeneratedAttribute`) into its
  outermost declared type, and counts each compiler-generated method (a local function, static or not) for the
  declared method it is named after. It fails for each:
  - type that references a width above 128 bits, or `Vector<T>`, but not `Vector128<T>`;
  - method that calls a member of a `System.Runtime.Intrinsics.X86` class but no member of a
    `System.Runtime.Intrinsics.Arm` class, so an SSE-plus-scalar kernel cannot pass as having an Arm path (`SimdOps`'
    four `Isa` methods call both, as the pattern requires);
  - method that is neither named by a `SimdChecks` entry nor listed under one as a helper it calls, so a kernel added
    to a type that already has checks still needs its own.

  An allowlist entry names a type or method with a reason. Today: `ColorRows.Gather` (256-bit), whose `Avx2` branch has
  no Arm counterpart
  because arm64 has no gather instruction, and whose element-wise fallback is what arm64 runs. No other core file
  calls an x86 intrinsic today: `SimdOps` calls both kinds, `ColorRows` only `Avx2` in `Gather`. `SimdSupport`
  reads only the static classes' `IsHardwareAccelerated`, which the scan does not list, and `KernelDispatch` names no
  vector type, so neither needs an entry.

### 3.7 CI

**Pool, every push** (`portable-tests.yml`, job `linux`), two steps after `Corpus tests` and before the data epic's
`Publish the data test app` and `Start database servers`, so the native compiler never holds memory beside the servers;
the workflow test asserts that order, not adjacency:

1. `Publish the AOT test app`, id `aot`, under `${{ !cancelled() && steps.build.outcome == 'success' }}`, with
   `timeout-minutes: 15` (the dev host's clean publish takes 46 s, §2, so a push gains about one to two minutes): checks
   the link tools as the bench job does (`tools/ci-tool-check.sh clang pkg:zlib=zlib1g-dev`), then `dotnet publish
   tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -o "$RUNNER_TEMP/aot" -m:2`.
2. `AOT tests (linux-x64)`, under `${{ !cancelled() && steps.aot.outcome == 'success' }}`, `timeout-minutes: 10`:
   `"$RUNNER_TEMP/aot/darkraise-aot" --expect v128 --minimum-expected-checks N --results
   "$GITHUB_WORKSPACE/test-results/aot/aot.trx"`, where `N` is the number of checks registered when this epic merges,
   written into the workflow; a core-suite test (`AotWorkflowTests`) reads both workflow files and fails unless every
   leg's `--minimum-expected-checks` equals `CheckRegistry.All.Count`, so an epic that adds checks raises `N` with
   them.

The `Summary` step adds `--suite aot=test-results/aot` whenever the publish step succeeded. A failed publish makes the
job red and skips only step 2. `publish.yml` calls this workflow too, so its Linux gate gains the same two steps.

**Hosted, on dispatch** (`ci.yml`): a boolean input `aot`, "Also publish and run the NativeAOT test app on win-x64,
linux-arm64 and osx-arm64", and a job `aot` under `github.event_name == 'workflow_dispatch' && inputs.aot &&
inputs.references == '' && !inputs.bench && inputs.fuzz == ''` (the `portable` job's condition, so no hosted leg bills
beside a refused dispatch), with a matrix of three legs and `timeout-minutes: 45`:

| Leg | `runs-on` | Publishes and runs |
|---|---|---|
| win-x64 | `windows-latest` | `-r win-x64`, `--expect v128`, step `AOT tests (win-x64)`; then `-r win-x64 -p:IlcInstructionSet=x86-64-v3`, `--expect v128,v256`, step `AOT tests (win-x64, x86-64-v3)` |
| linux-arm64 | `ubuntu-24.04-arm` | `-r linux-arm64`, `--expect v128`, step `AOT tests (linux-arm64)` |
| osx-arm64 | `macos-latest` | `-r osx-arm64`, `--expect v128`, step `AOT tests (osx-arm64)` |

Each run has its own publish directory (`$RUNNER_TEMP/aot-<rid>[-v3]`) and results directory
(`test-results/aot/<rid>[-v3]/aot.trx`), since `tools/ci-summary.py --suite NAME=DIR` reads every `.trx` under a
directory. Each leg checks out without LFS, sets up the SDK with `actions/setup-dotnet@v4` and `dotnet-version:
10.0.x` as the existing hosted jobs do (the composite `./.github/actions/setup-dotnet` serves the pool's read-only tool
cache and has never run on Windows or macOS), checks the link tools on linux-arm64 (`tools/ci-tool-check.sh clang`),
publishes (step timeout 15 minutes), runs (step timeout 10 minutes), uploads `test-results/aot` as artifact
`aot-<rid>`, writes the summary with one suite per run directory (`aot-win-x64`, `aot-win-x64-v3`, `aot-linux-arm64`,
`aot-osx-arm64`), and shuts the build server down. The dispatch also runs the `portable` job, and with it the pool's
`AOT tests (linux-x64)` step. The `bench` and `fuzz` dispatches add `inputs.aot` to their refusal lists; with
`references` the job does not run; `aot` combines with `windows`, `macos` and `corpus`. The concurrency group gains
`inputs.aot`.

**`tools/ci-dispatch.sh`** takes `--expect-step` more than once; it exits 1 unless every named step concluded success
in some job of the run. `tools/tests/test_workflows.py` and the script's own tests cover the new input, the job, the
steps' names and conditions, and the repeated option.

### 3.8 Gate 10 (NativeAOT matrix)

`docs/dforge/gates.md` gains:

```
## 10. NativeAOT matrix
Command: `tools/ci-dispatch.sh --expect-step "AOT tests (linux-x64)" --expect-step "AOT tests (win-x64)"
  --expect-step "AOT tests (win-x64, x86-64-v3)" --expect-step "AOT tests (linux-arm64)"
  --expect-step "AOT tests (osx-arm64)" aot=true`
Green: exit 0
Evidence: exit
Applies: a milestone close (`GATES_BASE=all`)
Why: R58, the app passes on the four platforms with every width compiled; each push already runs the linux-x64 leg
  (gate 5).
```

The block above is wrapped for width only: in `gates.md` the `Command` is one line, as every other gate's is, because
the manifest parser strips the backticks only when both are on the field's first line
(`tools/tests/test_gates_manifest.py:42-43`). That test's `TITLES` list gains gate 9, and it checks the text the way it
checks gates 5 and 6.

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
  and a fixed clock; `TrxReport` once, by the epic that owns the file (§3.1).
- **Engine kernels.** `SimdChecks` (§3.4) run under the JIT on the dev host (x64, no v3) and the pool, and native in
  every AOT leg, arm64 included. `SimdChecks` itself is tested with a deliberately wrong fake kernel per failure kind:
  a differing lane, a write one element past the destination, and a changed source are each reported.
- **Row 12.** The scalar and vector `Max`/`Min` against the rule of §3.5 over the special values.
- **Guards.** Each guard test has a negative case built from a fake list or a fake type set: a module folder with no
  check, an unlisted `IImageCodec`, a type with `Vector256<T>` but no `Vector128<T>`, a method calling `Sse41` with no
  Arm call, and a type missing from the inventory, are each reported by name; a closure's vector use is attributed to
  its declaring type.
- **Workflows.** `tools/tests/test_workflows.py` cases for the two pool steps, the `aot` input, job, matrix, results
  paths and suites, and the refusal in `bench`, `fuzz` and `references`; `AotWorkflowTests` for the minimum;
  `tools/ci-dispatch.sh`'s tests for repeated `--expect-step`.

## 5. Task order

1. The project with a `Program` that prints only the platform line; published for linux-x64 on the dev host with all
   of core rooted, and run. This repeats the riskiest assumption in the real project before anything is built on it.
2. `CheckArguments`, `CheckHost`, `TrxReport` and their tests.
3. The module checks of §3.3 and the JIT theory.
4. `SimdChecks` (§3.4) for the primitives and `InvertKernel`, with the existing width comparisons moved into it.
5. The engine kernels' 128-bit paths (§3.5), one file family per task, each adding its kernels to `SimdChecks`; row 12
   with `ColorRows`.
6. The two guards.
7. The pool steps, the `aot` dispatch, `ci-dispatch.sh`, gate 9 and their tests.
8. Documentation; then the gates that apply (`docs/dforge/gates.md`): 1 and 2; 4, settled on the branch by
   `tools/gates/fuzz_floor.py` for any target whose source paths the epic touches (61 pool minutes each); 5, the push
   run; and 6, the `corpus=true` dispatch, since the change edits `src/Darkraise/Imaging/` and `.github/workflows/`
   (a second pool run, not a second push). Then the final review. The `aot=true` dispatch and gate 9 wait for the
   owner to restore hosted billing (decision 2): the branch merges through gates 1 to 8 with A18 owed on this epic's
   register row 3, which stays open until that dispatch is green, as shared-codec-primitives register row 5 does.

## Acceptance

A1. [test, high] `tests/Darkraise.AotTests` publishes for linux-x64 with `PublishAot`, `TreatWarningsAsErrors` and `<TrimmerRootAssembly Include="Darkraise" />` and produces a binary; the publish prints no warning.
A2. [test, neg, high] `tests/Darkraise.AotTests` has no `PackageReference`, references no project other than `src/Darkraise`, and sets no `IlcInstructionSet`; neither it, `src/Darkraise` nor a `Directory.Build.props` either imports names an `IL2xxx` or `IL3xxx` code in `NoWarn` or `WarningsNotAsErrors`, or sets `SuppressTrimAnalysisWarnings`, `EnableTrimAnalyzer`, `EnableAotAnalyzer`, `IlcTreatWarningsAsErrors` or `ILLinkTreatWarningsAsErrors`; and neither assembly carries an assembly- or module-level `UnconditionalSuppressMessage` (the clauses of the data app's A8).
A3. [test, high] Every option of §3.2 behaves as stated: `--module` selects by prefix, `--expect` fails the run before any check when the acceleration flags differ from the named set, `--minimum-expected-checks` fails a run with fewer checks, and `--results` writes a TRX file that `tools/ci-summary.py --suite aot=<dir>` reads with the same totals.
A4. [test, neg, high] An unknown option, a missing value, an unknown width or a negative minimum prints one usage line on standard error, exits 2, runs no check and writes no results file.
A5. [test, high] A run whose checks all pass exits 0; a run with one failing or throwing check prints `FAIL`, the indented message and the result line, still runs the remaining checks, and exits 1; before every check, `start <module> <name>` is on standard error.
A6. [test, high] Under the JIT in `Darkraise.Tests`, every registered check passes on the dev host and on the pool.
A7. [test, high] The `IO`, `IO/Bits`, `IO/Compression`, `IO/Containers`, `Imaging/Codecs`, `Imaging/Pixels` and `Imaging` checks of §3.3 exist and pass: the PNG round trip for every pixel format its encoder accepts with `DecodeRegion`, the BMP decode of the two in-memory files, the GIF encode verified through `LzwDecoder`, and the `.dfp` document round trip.
A8. [test, neg, high] No check reads a repository file, opens a socket or reads Git LFS content: an IL scan of the app's assembly finds no reference to `System.IO.File`, `FileStream`, `Directory`, `FileInfo`, `DirectoryInfo` or any `System.Net` type outside `TrxReport`, `Program`, `CheckContext.CreateTempDirectory` and `CheckContext.Dispose`, which deletes those directories (amended 2026-11-29, as the plan's Assumptions record); and no check constructs an `EngineRuntime` without `ScratchDirectory` and `Recovery.RecoveryDirectory` set.
A9. [test, high] For every kernel listed in §3.4, the app's SIMD check compares `V128` and `V256` with `Scalar` over at least 10,000 seeded inputs plus the edge inputs and the lengths of §3.4, with the equality rule of §3.4, and passes under the JIT on the dev host and native in the pool's AOT step.
A10. [test, high] Each kernel method of the twelve engine files of §2 has a `Vector128` path reachable through an internal `SimdWidth` entry point, and its `SimdChecks` entry passes.
A21. [test, neg, high] A SIMD check fails when the kernel writes one element past its destination, changes its source, or differs from `Scalar` in one lane: shown with fake kernels.
A22. [demo, high] The plan's table lists every xUnit test method that compared a kernel on two paths, derived from the code, and where its inputs and sizes now sit in `SimdChecks`; none of those methods still compares two paths itself.
A11. [test, neg, high] No core method outside `SimdSupport` reads `Vector128.IsHardwareAccelerated` or `Vector256.IsHardwareAccelerated` (IL test), so every engine kernel's default path dispatches on `SimdSupport.Detected`.
A12. [test, neg, high] The module guard fails, naming the folder, when a folder holding a `.cs` file at or below a CS1591-error root (or `Imaging`) has no covering check and no allowlist entry, and names the type when a non-abstract `IImageCodec` in core is missing from the codec checks.
A13. [test, neg, high] The SIMD guard fails, naming the type or method, when a core type references a width above 128 bits or `Vector<T>` without `Vector128<T>`, when a method calls an x86 intrinsic with no Arm intrinsic and no allowlist entry, or when a method using a vector type is named by no `SimdChecks` entry (a new kernel in an already-checked type included); a closure's or local function's use counts for its declaring type and method.
A14. [test, high] On a push, the pool job publishes the app for linux-x64 and runs `AOT tests (linux-x64)` with `--expect v128`, and the summary table has an `aot` row; a failed publish makes the job red and skips only the run step.
A15. [test, high] `ci.yml` has the boolean input `aot` and the job `aot` with the three legs, publishes, steps, results directories and suites of §3.7, under the `portable` job's condition; `bench` and `fuzz` refuse it, and with `references` the job does not run; the concurrency group includes it.
A16. [test, high] `tools/ci-dispatch.sh` accepts repeated `--expect-step` and exits 1 when any named step did not conclude success in some job of the run.
A17. [test, high] `docs/dforge/gates.md` declares gate 10 (gate 9 until the 2026-11-29 master merge gave 9 to the data review) as §3.8 gives it, applying at a milestone close.
A18. [demo, high] One `aot=true` dispatch on the branch is green on all five steps (`AOT tests (linux-x64)`, `(win-x64)`, `(win-x64, x86-64-v3)`, `(linux-arm64)`, `(osx-arm64)`), each platform line showing the widths its `--expect` named. Owed until the owner restores hosted billing (decision 2).
A19. [test, high] `ColorRows`' scalar, 128-bit and 256-bit `Max` and `Min` follow §3.5's rule over the special values and agree bit for bit, the scalar stages call the scalar helper, and the test passes on the dev host, which lacks x86-64-v3, and on the pool (gates-declared register row 12 closed).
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

The second assumption, that the 128-bit paths equal scalar bit for bit on AdvSimd as on SSE, has no arm64 hardware
evidence yet. The engine's tests that passed on `macos-latest` (cross-platform register row 60, run 38390384240) ran
`Vector256` through the element-wise software fallback, which executes no AdvSimd vector instruction, and the
primitives' arm64 run (shared-codec-primitives register row 5) is still owed to the same billing. On x64 the evidence is
the primitives' A12 results on the pool. The known way the two ISAs differ for these kernels, which NaN payload
survives an operation with two NaN operands, has its outcome fixed now by §3.4's equality rule, so a failure at the
close on that point cannot force a rewrite. Any other arm64 difference is unverified until the `aot=true` dispatch
(A18).

## Alternatives considered

- **QEMU emulation for linux-arm64 on the pool** (decision 2): no billing, but cross-compiling needs an arm64 sysroot on
  every pool host, and an emulated pass is not a hardware pass.
- **xUnit 4.0's NativeAOT packages** (decision 6): reuses real tests, but adds a second xUnit major version beside the
  repository's v3 suites and source-generated discovery the other suites do not use.
- **A `verify` command in `darkraise-bench`** (decision 6): no new project, but that binary is codec-only, published
  only at x86-64-v3 for timing, and would mix correctness checks into a benchmark tool.
- **Pinned output digests in the checks:** rejected because floating-point kernels call `MathF` functions whose last
  bit may differ between operating systems; agreement between paths and round trips carry the proof instead.

## Critic findings

Architecture critic, one round (`.dforge/critic-2026-11-29-aot-matrix-design-report.md`): 1 Blocker, 4 High, 8 Medium,
5 Nit.

- [Blocker] The codec round trip cannot pass for BMP (decode only) or GIF (encode only). Fixed: §3.3 defines the codec
  check by capability, A7 matches.
- [High] Value comparison misses an out-of-bounds store in a new 128-bit path. Fixed: §3.4 adds the remainder lengths
  and guard bytes; A9, A21.
- [High] The guard cannot see an x86-only kernel, since SSE intrinsics use `Vector128<T>`. Fixed: §3.6's per-method
  clause (an x86 intrinsic call needs an Arm one, or an allowlist entry with a reason); A13.
- [High] No arm64 hardware evidence for the engine's 128-bit bodies before the close. Answered: the owner chose hardware
  runners in decision 2, and an emulated pass is rejected under Alternatives considered; whether an early arm64
  dispatch is allowed is asked at the spec review (Early CI). The NaN-payload outcome, the one known difference, is fixed
  now (§3.4), and the Riskiest assumption no longer claims the macOS run as AdvSimd evidence.
- [High] Row 12's fallback compared with `Math.Max` again. Fixed: §3.5 writes the rule once as a scalar helper that
  the scalar stages call, so the paths agree by construction; the critic's narrower option (constant `0f` operand)
  does not hold, because `CompiledDevelopPlan` calls `Max(r, Max(g, b))`.
- [Medium] `CompositeKernels`, `PyramidMath` and `Matrix3` have no forced-width entry point. Fixed in §3.5.
- [Medium] A generic shared body needs `ISimdVector` and hides from the guard. Fixed: `ISimdVector` is internal in
  .NET 10.0.15 (§2), so §3.5 writes a body per width.
- [Medium] Closures live in compiler-generated types. Fixed: §3.6 folds them into the declaring type.
- [Medium] A module nested under an existing root needs no `.editorconfig`. Fixed: §3.6 lists every folder holding a
  `.cs` file at or below a root, and every `IImageCodec`.
- [Medium] The win-x64 leg's two runs shared one results path. Fixed in §3.7.
- [Medium] A hung or faulting check leaves no name. Fixed: the `start` line of §3.2.
- [Medium] Width comparisons written twice. Fixed: `SimdChecks` is the one place (§3.4); A22.
- [Medium] The rooted publish had no measured cost or timeout. Fixed: 46 s and 3.4 GiB measured (§2), a 15-minute step
  timeout (§3.7).
- [Nit] The minimum's test cannot be Python. Fixed: `AotWorkflowTests` in the core suite.
- [Nit] The 128-bit `Avx2` gather branch is dead in production. Fixed: element loads only.
- [Nit] `KernelRunner` cannot be forced. Fixed: direct `ProcessRow*` calls (§3.4).
- [Nit] IO checks use internal API. Fixed in §3.3.
- [Nit] The shared `TrxReport` input was unnamed. Fixed: `TrxResult` and `TrxOutcome` in `Darkraise.Testing.Trx`
  (§3.1).

## Review rulings

Fable, round 1 (`.dforge/spec-review-2026-11-29-aot-matrix-design-1-report.md`): 33 rulings, 2 undecided, open
1 High (its own), answered here; every ruling applied.

- Decisions 1-7, Finish and Worktree honoured; rooting all of core is part of decision 6's recorded answer (register row 7).
- Kept: the win-x64 v3 run, `publish.yml` picking up the pool steps, both guards, repeatable `--expect-step`, one place for width comparisons, `--expect` as an exact set, core's grant to `darkraise-aot`, no pinned float digests.
- [High] Engine check and the file system — fixed: temporary directory with scratch and recovery directories set (§3.3), A8.
- GIF at most 255 opaque colours; BMP 32-bit with a 108-byte header (§3.3).
- Length rule per kernel from its widest iteration, 0 to 2S + 1 (§3.4).
- NaN exception defined per run by the scalar result, none for move/select kernels (§3.4).
- Row 12 reproduced and recorded before the rewrite, call sites listed, scalar speed not gated (§3.5).
- SIMD guard keyed by method, sees `Vector64`-`Vector512` and `Vector<T>`, local functions count for their method; allowlist entries corrected (§3.6), A13.
- Codec checks' modules are their codec folders; `Dct` covered by `SimdChecks` (§3.3).
- One results directory per run (§3.7).
- `TrxReport` tested once by its owning epic; fixture path corrected (§3.1).
- A11 is an IL test; A22 is a demo over a derived table; A2 copies the data app's guard clauses.
- Task 8 names gates 1, 2, 4, 5 and 6; register row 3 stays open for A18 (§5).
- Gate 9's command on one line in `gates.md`, `TITLES` updated (§3.8).
- `aot` job under `portable`'s condition; `bench`/`fuzz` refuse it (§3.7), A15.
- Hosted legs use `actions/setup-dotnet@v4`; results replaced through a temporary file; pool steps ordered before the data app's publish; linux-arm64 checks `clang`; `N` must equal the registry count; `IsSupported` wording softened; 268 uses.
- Undecided, settled at the spec review: A19 absorbs row 12 (decision 8); Early CI after the first engine kernel family if billing is back.
