# darkraise-aot

`Darkraise.AotTests` publishes with NativeAOT as `darkraise-aot`, a console app on the `Darkraise.Testing` runner (no
xUnit). It proves two things on every platform it runs on:

- every programme module of core (`src/Darkraise/IO`, the codecs, the pixel module, the resampler, colour management
  and the engine, plus `Text/Fonts`, `Settings`, `Configurations`, `Net/Http`, `Llm`, `Extensions`, `Business/Cqrs`,
  `Business/Actions` and `Jobs`) works when trimmed and compiled ahead of time, with core rooted whole (`TrimmerRootAssembly`) and no trim or
  AOT warning; each checks class that serializes JSON has its own source-generated `JsonSerializerContext`, and a type
  that context does not list throws `NotSupportedException` natively and falls back to reflection under the JIT;
- every SIMD kernel's scalar, 128-bit and 256-bit paths agree bit for bit (NaN payloads aside where the inputs mix
  NaN patterns or infinities), and no path writes outside its destination or changes its source.

The core suite references the app and runs every check under the JIT (`CheckRegistryTests`), so a wrong check fails
on every push before any native build.

## Command line

```
darkraise-aot [--module PREFIX]... [--expect WIDTHS] [--results FILE] [--minimum-expected-checks N]
```

- `--module` selects the checks whose module (a folder under `src/Darkraise`, such as `Imaging/Codecs/Png`) starts
  with the prefix; it may repeat, and with none every check runs.
- `--expect none`, or some of `v128,v256,v512`, fails the run before any check when this build's widths are not exactly those.
  The third is `Avx512BW.IsSupported`, which only the kernels of `Inference` use.
- `--results FILE` keeps a journal, `FILE.journal`, that gets a line after every check, and writes the TRX file
  once, when the run ends; after a crash, `darkraise-core-tests --report-from FILE.journal --results FILE` rebuilds
  the report from the journal.
- `--minimum-expected-checks` fails the run when fewer checks ran.

A usage error exits 2. Otherwise the exit code is 1 when a check failed, the run ended early, a check was left not run,
fewer than the minimum ran, `--expect` named other widths than the host has, or the results file or its journal could
not be written, and 0 otherwise. The output:

```
darkraise-aot: linux-x64, Vector128+ Vector256-, Ssse3+ Sse41+ Avx2- Avx512BW-, 67 checks
pass IO Crc32 of 123456789 0.00 s
FAIL Imaging/Pixels simd YCbCrMatrix.Convert 0.12 s
  YCbCrMatrix.Convert 9: V128 differs from Scalar at element 37: 0x3F800000 / 0x3F800001
result: 66 passed, 1 failed
```

Each check also writes `start <Module> <Name>` on standard error before it runs, so a crash names the check.

## Adding checks

- A module's checks live in `Modules/<Name>Checks.cs`, a class whose `Register(List<Check>)` `CheckRegistry` calls.
  A check reads no repository file, opens no socket and touches the file system only through
  `CheckContext.CreateTempDirectory()` and `CheckContext.WriteFile`, which writes only below a directory the context
  created. An `HttpClient`, a `RestClient` or a client of `Llm` in a check is built on a stub
  `HttpMessageHandler` nested in its checks class. A check whose input is too large for a literal takes it from the
  assembly: `RawVendorChecks` has one camera file a decoder, embedded by the project from
  `conformance/raw-vendor-<part>`, so a build needs those Git LFS objects and a check fails when it was built from
  their pointers.
- A SIMD kernel's check lives in `Modules/SimdChecks.<Family>.cs`, named `simd <Type>.<Method>`, and runs through the
  harness in `Simd/` (`SimdHarness`, `Guarded<T>`) at every width. `Guarded<T>.Trailing` (a guard after the body
  only) is only for a kernel that takes a whole array and writes through bounds-checked spans; any other kernel's
  buffers are guarded on both sides. The vector helpers it reaches go into `SimdChecks.Helpers` under its name.
  Widths are compared bit for bit; only a float kernel of `Inference`, whose sums depend on the number of lanes, uses
  `SimdHarness.AgreeWithin` with a stated tolerance.
- A kernel in `Remote/Cryptography` is checked on a known answer written into the check. The published vector sets are
  repository files, so they run in `darkraise-core-tests`, natively too.
- A check that pins a result the JIT computed through `Math.Sin`, `Math.Pow` or `Math.Cbrt` (Lanczos3, the sRGB curve,
  Lab) compares within a level or a small float tolerance: those functions can differ in the last bit between the C
  runtimes of the `aot=true` legs. Fixed-point and polynomial results match exactly (`ResamplingChecks`,
  `ColorChecks`).
- Guards in the core suite fail until a new module or kernel has its check: `ModuleGuardTests` (every documented
  module folder, and each of the seven folders above, has a check, and every codec in core is in
  `CodecChecks.Codecs`) and `SimdGuardTests` (every method that uses a vector has a 128-bit path, an Arm path beside
  any x86 intrinsic, and a check or a reaching helper entry; a method of 256 or 512 bits, named `...V256` or `...V512`, may
  leave both to the `...V128` beside it; only `SimdSupport` reads the acceleration flags, `KernelAcceleration` for the
  kernels in `Remote/Cryptography`, which may not reference it, and `CpuFeatures` for those of `Inference`).
- `--minimum-expected-checks` in `.github/workflows/portable-tests.yml` and `.github/workflows/ci.yml` must equal
  `CheckRegistry.All.Count`; `AotWorkflowTests` fails otherwise, so an epic that adds checks raises it in both.

## Publishing

The Linux job, on every push (`portable-tests.yml`, job `linux`, on `ubuntu-24.04`):

```bash
dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -o "$RUNNER_TEMP/aot" -m:2
"$RUNNER_TEMP/aot/darkraise-aot" --expect v128 --minimum-expected-checks 566 --results test-results/aot/aot.trx
```

The Linux job runs both builds on every push: the one above and the x86-64-v3 build of the table's first row, into
`$RUNNER_TEMP/aot-v3` with results in `test-results/aot-v3/aot.trx`. A host without the x86-64-v3 instructions
aborts the v3 binary at start: the Summary row then reads `aot-v3 | no results`, and the job log's "Machine name"
line names the host.

The other legs, from an `aot=true` dispatch of `ci.yml`:

| Leg | Publish | Run |
|---|---|---|
| linux-x64, x86-64-v3 (every push) | `-r linux-x64 -p:IlcInstructionSet=x86-64-v3` | `--expect v128,v256` |
| win-x64 | `-r win-x64` | `--expect v128` |
| win-x64, x86-64-v3 | `-r win-x64 -p:IlcInstructionSet=x86-64-v3` | `--expect v128,v256` |
| linux-arm64 | `-r linux-arm64` | `--expect v128` |
| osx-arm64 | `-r osx-arm64` | `--expect v128` |

Each leg publishes into `$RUNNER_TEMP/aot-<rid>[-v3]` and writes `test-results/aot/<rid>[-v3]/aot.trx`. On the dev
host, publish under the memory cap and run with `--expect v128` (the default build uses 128-bit paths only; the dev
host and the hosted x64 runners have AVX2, which `-p:IlcInstructionSet=x86-64-v3` reaches):

```bash
export AOT_OUT=$(mktemp -d) AOT_V3=$(mktemp -d)
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 900 dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -o "$AOT_OUT" -m:2 -nodeReuse:false && timeout 900 dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -p:IlcInstructionSet=x86-64-v3 -o "$AOT_V3" -m:2 -nodeReuse:false'
dotnet build-server shutdown
"$AOT_OUT/darkraise-aot" --expect v128
"$AOT_V3/darkraise-aot" --expect v128,v256
```
