# Register sweep 2 — design

**Written 2026-11-29.** Closes the owner-independent open follow-ups of the M1 epic registers:
`docs/dforge/registers/2026-11-24-codec-architecture.md` #23, `docs/dforge/registers/2026-11-27-conformance-corpora.md` #8,
`docs/dforge/registers/2026-11-27-fuzz-harness.md` #3-#5 and `docs/dforge/registers/2026-11-27-portable-benchmark-harness.md`
#3-#16. darkraise-framework at `f1de573c7`, branch `feat/register-sweep-2`.

**Execution strategy:** sequential — inline execution

**Depth:** full — risk

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-11-29).

1. **Process.** "Full dforge flow (Recommended)". The risk trigger is bench #12: values from `rows.json` reach `bash -c`
   and `sudo apt-get` unquoted (the file is checked in, so the exposure is low).
2. **Bench #17, a host with AVX2 for baselines.** Asked on the premise that the pool VMs expose no AVX2. Answer:
   **"Expose AVX2 on pool VMs (Recommended)"**. The premise was wrong, found after the answer: `results.jsonl` lines 1-3
   report `vector256: false` because `darkraise-bench` was then built at NativeAOT's default instruction set; line 4
   (run 46100372661, the first x86-64-v3 build) reports `vector256: true` on `secondary-25-10-2028`, and both pool hosts
   (`primary`, `secondary-25-10-2028`, read from the jobs' "Machine name" lines) pass the bench tool tests that read the
   real `/proc/cpuinfo` on every push. So no owner action is needed; the row closes on this evidence (owner, Decision 8).
3. **Rulings outside the sweep.** Answer: **"Approve as proposed (Recommended)"**: ci-on-ghr #2 closed (private
   repository; fork-PR workflows already off), fuzz #6 closed as won't-do (the rootless fallback works), codec #14
   deferred to M2's Image metadata epic, codec #15 deferred to the first Windows session, codec #3 and ci-on-ghr #3 kept
   open for the billing dispatch at the M1 close. Recorded in the registers in this spec's commit.
4. **Codec #6 (NU1903)**, proposed for the sweep, closed instead on evidence: a forced restore of all eight sample
   projects on 2026-11-29 (SDK 10.0.404, `Microsoft.DotNet.ILCompiler` 10.0.15) logs no NU19xx advisory.
5. **Codec #23 (byte order mark)** is a confirmed defect, not a question: a probe on 2026-11-29 showed
   `JsonDocument.Parse(byte[])` throws `'0xEF' is an invalid start of a value` on a BOM-prefixed file, so
   `ExportPresetStore.Load` returns no presets and the next `Save` moves the user's file to `.bak`.
6. **Rejections and deferrals proposed by this spec** (confirmed at the spec review, Decision 8): bench #12 S5 rejected (the hostname
   stays in reports and `results.jsonl`: the repository is private, the hostnames are `primary` and
   `secondary-25-10-2028`, and spec §2 and §3.7 require the host identity to compare baselines); bench #15 T8 kept as is
   (spec A17 asks for the source grep; U5's compile test adds the behavioural check), T9 and T12 rejected (style); bench
   #16 C16 and C26 rejected (style; nothing resolves `owningDoc` as a path), C21 already fixed (`run.py` has its
   `__main__` guard); bench #5's real fix (a checksum of the timed decode's own output) and #16 C17 (shared helpers on
   `PngDecodeRow`) deferred to the first M2 epic that adds a benchmark row (a JPEG decode row would reuse the
   `PngDecodeRow` helpers and copy the second-decode checksum), recorded as a row of the M2 register.
7. **Verification** follows CLAUDE.md (owner rule 2026-11-29): builds and filtered tests on the dev host under the
   memory cap; `python3 -m unittest discover -s tools/tests` locally; CI once, at the end: one push of
   `feat/register-sweep-2` (ALLOW_PUSH=1, programme spec §5.3), then one `ci.yml` dispatch with `bench=true` on the
   same commit. `png_bench.c` cannot be compiled on the dev host, so the push is its first compile: a red push is
   fixed and pushed again, and A22 and A23 are read on the last commit.
8. **Spec review** (2026-11-29). Bench #17: **"Close on evidence (Recommended)"**. Decision 6: **"Confirm as proposed
   (Recommended)"**. U5's tool check gating `publish.yml` as well: **"Accept, gates publish too (Recommended)"**.
   Early CI on the uncovered Windows and macOS legs: **"No early run (Recommended)"**. Worktree: **"Work in place on a
   new branch"** (this checkout is already a linked worktree, `../darkraise-framework-aot-matrix`). Approval:
   **"Approve and run unattended"**.

Early CI: none

Finish: keep

Worktree: in-place

## 1. Goal and scope

Fix the defects and test gaps the conformance, fuzz and benchmark final reviews and the codec-architecture review left
open, so the M1 milestone audit meets no unruled row in its epics' registers except those blocked on hosted billing.

| Unit | Rows |
|---|---|
| U1 Export presets | codec #23 |
| U2 Fuzz ledger line | fuzz #3 |
| U3 Fuzz acceptance tests | fuzz #4, #5 |
| U4 Conformance tests | conformance #8 |
| U5 png_bench | bench #3, #4 (native half), #12 S4, #13 F4 and the volatile item, #15 T8's check, #16 C15 (native half) |
| U6 Managed bench CLI | bench #4 (managed half), #6, #12 S6, #13 F5 F6, #15 T6 T7 T10, #16 C14 C15 |
| U7 run.py | bench #11 (host block), #12 S1 S2, #13 F7-F11, #14, #15 T11, #16 C22 C23, #19 |
| U8 Tool check | bench #12 S3 |
| U9 Python test gaps | bench #9, #15 T3 T5 |
| U10 Documents | bench #5 (note), #7, #8, #10, #11 (libpng version) |

Out of scope: every row Decision 3, 4 and 6 rules; the `verify` rows of the aot-matrix, shared-codec-primitives,
gates-declared and codec-architecture registers (hosted billing, or the owner's v2.0.1 tag); the M1 roadmap rows (the
milestone audit).

## 2. Where it stands (read 2026-11-29)

Two read-only judges checked every row against master; each finding below cites what they found and what this session
re-read. All rows in §1 are still true except bench #10 (partly done: README lines 80-84 list the row and native
fields, not the ledger fields) and #16 C21 (fixed).

- `tools/fuzz/run.py:536-544` writes a ledger line only when `featuresFinal > featuresInit`. The committed corpus is
  replaced by each kept campaign's merged corpus, so later campaigns start near saturation (png-decode run 2 ended at
  5019 features, run 3 at 5058). A campaign that finds nothing new loses its CPU-seconds from R3, and a campaign that
  crashes before any new feature gets no ledger line, so `run.py take` refuses its report (`:581-583`) and gate 4 can
  pass over a known finding. Fuzz spec §3.5 allows a null ledger in four cases only (self-test, harness error,
  cancellation, uncommitted sources); the growth rule is a fifth, documented only in the fuzz README (`:149-151`).
- `tools/benchmarks/run.py` checks the x86-64-v3 flags against the real `/proc/cpuinfo` (`:186-191`, `:502`), and only
  `run_in_process` in `tools/tests/test_bench_run.py` overrides `CPUINFO`; every other fixture run depends on the host.
- The dev host has no C compiler or `pkg-config`; both pool hosts have `cc`, `pkg-config` and libpng (bench #11 records
  libpng 1.6.57 and 1.6.48 from bench jobs, which cannot sudo).

## 3. Design

### U1 Export presets (codec #23)

`ExportPresetStore.Load` parses the bytes after a leading UTF-8 byte order mark (`EF BB BF`) and hashes the whole file
as today, so a file whose every preset loads keeps `_wholeHash` and `Save` writes no `.bak`. Tests extend
`tests/Darkraise.Tests/Imaging/Formats/ExportPresetStoreTests.cs`.

### U2 Fuzz ledger line (fuzz #3)

`run.py` writes the ledger line for a clean, non-self-test campaign in two cases:

- it has findings: always, whatever `execs` and `featuresFinal` say (a crash on a seed comes before the `INITED` line
  and any `ft:` figure, so both may be null in the line). Findings already exclude a line from R3's sum, so its
  CPU-seconds never count, and `take` can keep every finding for gate 4. `ledger_line` needs only `seconds`, `workers`
  and the finding count, and `fuzz_floor.py` reads no figure that may be null;
- it has none, ended on libFuzzer's Done line and ran: `execs > 0` and a non-null `featuresFinal > 0`. Growth over
  `featuresInit` is no longer required. When `featuresFinal == featuresInit`, `run.py` prints a `::warning::` line to
  stderr and the job summary ("no new coverage") and still writes the line.

`featuresFinal > 0` only shows that libFuzzer ran inputs (the driver has its own coverage). The guards against
uninstrumented target code are: `instrument()` exits 2 when sharpfuzz, which instruments only the target's
`instrumentPrefixes`, leaves `Darkraise.dll` byte-identical (`run.py:227-240`); a new tool test pins `PublishTrimmed`
and `PublishReadyToRun` to false in `Darkraise.Fuzzing.csproj` (fuzz spec §3.4 step 3); the flat-feature warning above;
and the review of a target's prefixes when it is added. The fuzz README (`:149-151` and its ledger field list) and fuzz
spec §3.5 state this rule and that `execs` and `featuresFinal` may be null in a line with findings, the spec edit
marked "amended 2026-11-29, register sweep 2". `tools/tests/test_fuzz_run.py:426-433` changes from pinning the old rule
to pinning the new one.

### U3 Fuzz acceptance tests (fuzz #4, #5)

- A7 (`fuzz-harness.acceptance.cs:616-617`): for the BGRA selectors (1 and 4) the test also asserts verdict `Pass`,
  `BeginSeen` and `RowsSeen[0] == 4`, so rows written under `Bgra8` prove `rows.UnpackBgra` ran. Line 616's indent is
  fixed.
- A9 (`:872-897`): the replay logic takes its store root, following `FuzzStoreTests.CheckStore`: internal
  `CommittedInputs(storeRoot, targets)` and `Replay(storeRoot, input)`, which the existing public members call with
  `VerificationAssets.Path`; the `!SelfTest` filter stays in the public `CommittedInputs()`, since the test passes
  `self-test-crash`. The test builds a store under `Path.GetTempPath()/fuzz-store-<guid>`, deletes it in `finally`,
  and checks one row per committed file, a failing row for the crash input, and one skipped row for a target with no
  committed input (A9's clause, untested today).

### U4 Conformance tests (conformance #8)

- A10 (`tools/tests/test_conformance_generate.py`): the manifest's `reference` keys equal `REFERENCE_FIELDS` and
  `library` is `"none"` for the stub; the stub's crash path writes stderr and the abort test checks the case, the
  status and that stderr; `--verify` is tested with two strict differences and lists both.
- A12 (`tools/tests/test_workflows.py`): the "Validate the references value" step of `ci.yml` is run under `bash -e` the
  way `run_verify_step` runs the verify step, in a temporary directory holding `conformance/png/source.json` and
  `GITHUB_OUTPUT`: `png` and `png:verify` exit 0 and write `format=png`; `PNG`, `png;x`, `png:verify:verify` and
  `../png` exit 1 with "bad references value"; `jpeg` exits 1 naming the missing `source.json`.
- A17 (`tools/tests/test_native_references.py`): the scan matches `\b(?:DllImport|LibraryImport)\s*\(([^)]*)\)` over the
  whole file, so an argument on the next line is seen (as in `NativeMethods.User32.cs`), and flags `png` in the
  argument. It also flags a `"libpng` string literal, but only in files outside `tests/` and in any file that itself
  holds a `DllImport` or `LibraryImport`: `ConformanceRunnerTests.cs` holds `"libpng` literals as manifest data.

### U5 png_bench (bench #3, #4 native, S4, F4, volatile, C15 native, T8 check)

- The decode operation checks the colour type, bit depth and `tRNS` after `png_read_info` in its checksum pre-pass
  (`png_bench.c:266-271`), before any warmup or timing, and fails with a message naming the reason for a palette image,
  a bit depth below 8 or a `tRNS` chunk (#3). The encode operation, which decodes in RGBA mode, still expands such
  inputs. The managed row is unchanged: it expands them, and a native refusal already fails the row.
- `--passes` above `SIZE_MAX / sizeof(double)` is refused at argument parsing, before any file is read (S4).
- The error `message` buffers written between `setjmp` and `longjmp` are `static` (volatile item).
- libpng warnings are printed to stderr (F4); U7 keeps them in the report.
- A repeated option is refused (C15, native half).
- A test-only compile-time define, `PNG_BENCH_CORRUPT_ENCODE`, makes `encode_body` write one row from an altered copy
  (one byte XORed with 0xFF), so `image->pixels` is unchanged when it returns (#4 native half). `PngBenchSourceTests`,
  which never skips, asserts the token occurs in none of `tests/Darkraise.Benchmarks/rows.json`, `tools/benchmarks/run.py`
  and the files under `.github/workflows/`.
- `tools/tests/test_benchmark_corpus.py` gains a compile-and-run test, skipped when `cc` or `pkg-config libpng` is
  missing, that builds `png_bench.c` with the `rows.json` build string and checks: a palette, a 1-, 2- or 4-bit grey
  and an 8-bit RGB with `tRNS` input (built in Python) are refused by the decode operation, while 8-bit grey, RGB and
  RGBA are accepted; `--passes` of 2^62 (between `SIZE_MAX / sizeof(double)` and `LONG_MAX`, below `parse_count`'s own
  limit) is refused; a repeated `--passes` is refused; an ancillary chunk with a bad CRC puts a libpng warning on
  stderr; the encode result's `settings.deflate` holds level -1, strategy 0, window bits 15, memory level 8 and buffer
  size 1048576 (T8); the normal binary's encode checksum of an 8-bit RGBA input equals its decode checksum of that
  input; and a second binary, built by the same substituted command with ` -DPNG_BENCH_CORRUPT_ENCODE` appended, gives a
  different encode checksum for the same input (#4).
- The Linux job of `portable-tests.yml` gains a step before "Tool tests":
  `tools/ci-tool-check.sh cc=gcc pkg-config pkg:libpng=libpng-dev pkg:zlib=zlib1g-dev`, so a pool host without them
  fails the job instead of skipping the test. `publish.yml` calls this workflow, so the requirement also gates master
  and tag publishing.

### U6 Managed bench CLI (bench #4 managed, #6, S6, F5, F6, C14, C15, T6, T7, T10)

- One `(Id, Run)` array in `BenchCommand` serves `list` and `run`; an unknown id is an error (#6).
- `--options` must be the literal `{}`, as on the native side; any other value, malformed JSON included, fails with
  one message that quotes the value it got (S6, F6).
- A repeated option is refused (C15).
- A failure prints the exception's type name with its message (F5, C14).
- `PngEncodeRow` gains an internal overload taking the encoder (`Action<PixelBuffer, Stream>`); a test with an encoder
  that writes different valid pixels expects a different checksum, and `bytesOut` is pinned to the length of an
  independent `registry.Encode` (#4).
- Tests (`tests/Darkraise.Tests/Benchmarks/BenchCommandTests.cs`, `BenchRowsTests.cs`): a theory over every listed id
  checks `bytesOut` is null exactly for decode rows; CLI error inputs (an option without its value, `--passes x`, a
  missing required option, `run` without a row); fixtures for colour type 2 and grey from
  `tests/Darkraise.Imaging.Testing/PngFixture.cs` (T7); expected checksums from the test's own helper over a literal
  known answer, not from the code under test (T10).

### U7 run.py (bench #11a, S1, S2, F7-F11, #14, T11, C22, C23)

- `load_table` checks every key's type and reports a bad table as a harness error with a report, never a traceback
  (#14): `id`, `corpus`, `native`, `operation` and `compare` are strings; `bar` is a non-boolean number above zero;
  `gated` is a boolean; `options` is an object; `tools` is a list of strings matching U8's pattern; each native's
  `source` and `build` are strings, and a natives key must match `^[A-Za-z0-9][A-Za-z0-9._-]*$`, since it becomes the
  last component of `{out}`.
- The build command's `{source}` and `{out}` are `shlex.quote`d (S1); the README's "Adding a row" says the
  placeholders are substituted already quoted and are written bare.
- `read_corpus` checks each file's sha256 against its pin, not only its size, and a pin without `sha256` is refused
  ("input not pinned by hash: <name>"); the test fixture's `pin()` writes hashes (S2).
- `commit()` returns `None` when git fails, times out or is missing (F7). `ledger` refuses, each with a message and no
  traceback: a report that is missing, is not JSON or lacks a key ("cannot read the report: ..."); a commit that is not
  40 hex digits; a `local` or empty run id; a null `hostname`, `cpu`, `pinnedCpu` or `virtualization`; a corrupt
  `results.jsonl` line. `virtualization()` returns `None` when `systemd-detect-virt` is missing, times out or prints
  nothing (F8); `LedgerTests` write the four host facts into the reports they pass.
- `run` records `runAttempt` from `GITHUB_RUN_ATTEMPT` in the report as a positive integer or null, and the ledger line
  copies it; a missing or null `runAttempt`, in a report or a line, counts as attempt 1; the ledger dedupes on run id
  plus attempt, since a re-run attempt is a new measurement (C22). The fixture's `environment()` also removes
  `GITHUB_RUN_ATTEMPT`.
- `loadavg()` returns `None` when `/proc/loadavg` cannot be read (F9). The load is judged on `loadavgAfter`'s
  one-minute figure, whose window lies inside the measurement: above 2.0 (the harness's own pinned process plus one
  more) `run.py` prints a `::warning::` line and never changes the exit code (F10). Tests patch `loadavg()` in process,
  as `InstructionSetTests` patch `CPUINFO`; the README records the threshold.
- A non-Linux host is refused with a harness error before any Linux-only call (C23). Every report has the same host
  keys plus an always-present `system` (`platform.system()`); the Linux-only keys are null there, and `summary_lines`
  prints null facts without failing.
- The host block and toolchain are filled right after the report is created, so a report stopped early (including the
  x86-64-v3 refusal) still names its host; such a report's toolchain holds `cc` only, since `runtime`, `simd` and
  `natives` come from processes that never ran. The job summary prints the host line after the harness errors whenever
  the report has a host (#11a).
- `run.py --summary` also prints the summary lines to stdout, so the job log holds them (#8).
- Each row result keeps `stderr: {"managed": [...], "native": [...]}`, the last 20 non-empty lines of that side's
  round-one process, empty lists when there was no output, on success as well as on failure (F11).
- `run_side` checks each result's `side` on both sides, the managed `row` against the row id and the native `row`
  against `<native key>.<operation>` (what `png_bench` prints, `png_bench.c:299`). In `measure`, beside
  `checksum_problem`, an encode row's `bytesOut` must be equal across rounds for the same side, else an error naming
  the side, the input index and both sizes; `report_row` then takes the sizes from round one. (Bench register row #19,
  found by the bench judge.)
- `run.py` reads the CPU flags and the model name from one path: the file named by `BENCH_CPUINFO` when it is set,
  else `/proc/cpuinfo`; the host block records it as `cpuinfoPath`, and a `BENCH_CPUINFO` naming an unreadable file is
  the "none readable" refusal. `tools/tests/test_bench_run.py`'s `Fixture` sets it for every subprocess run (T11).

### U8 Tool check (S3)

`tools/ci-tool-check.sh` accepts each part of a spec (command, package, module) only when it matches
`^[A-Za-z0-9][A-Za-z0-9.+_-]*$`, and exits 2 otherwise: this closes a leading `-` (`-x`, `a=-x`, `pkg:-x=y`,
`pkg:x=-y`) and the globs an unquoted `$(...)` and apt would expand (`pkg:x*=y`, `ci.yml:243`). `load_table` applies
the same pattern with `re.fullmatch`. Tests extend `tools/tests/test_ci_tool_check.py`.

### U9 Python test gaps (#9, T3, T5)

In `tools/tests/test_bench_run.py`: partial stderr kept on a timeout (the stub gains a print-before-sleep flag);
`bytesOut` validation; encode sizes that differ per round are an error (this replaces #9's "sizes from the last round",
which U7 makes unreachable); `--rows png.encode` alone skips the encode cross-check; zero `--rounds`/`--passes` and
negative `--warmup` refused; the four `resolve_corpus` branches; native-side process failures; the OSError paths;
missing-key, unknown-native and malformed-natives tables; the "(gated)" summary text; `BUILD_TIMEOUT`.
`test_table_row_not_listed` is deleted (T3).

### U10 Documents (#5 note, #7, #8, #10, #11b)

- Bench spec §3.3's build string names `zlib`, as `rows.json` does (#7, review record amendment A4); §2 says the libpng
  version differs by host and each report records it (#11b); §3.7's report schema, ledger line and refusal list gain
  `runAttempt`, `host.cpuinfoPath`, `host.system`, the row `stderr` field, the run-id-plus-attempt dedupe and the new
  refusals, and its A8 and A18 descriptions follow. Each edit is marked "amended 2026-11-29, register sweep 2".
- The bench README lists the ledger fields (#10) and the new report fields; says the decode checksum is taken from a
  second RGBA decode, not the timed one (#5, until the deferred fix); that the managed side runs at x86-64-v3 while
  `png_bench` uses the distribution's libpng and zlib; the load threshold; the bare placeholders; and that the bench
  job refuses six other inputs (`:73` says four; `ci.yml:228-230` refuses six).
- The fuzz README and fuzz spec §3.5 as U2 says.
- CLAUDE.md's AOT line "(the dev host and the pool have no AVX2)" and `tests/Darkraise.AotTests/README.md:74` become
  "the default build uses 128-bit paths only; the dev host and both pool hosts have AVX2, which
  `-p:IlcInstructionSet=x86-64-v3` reaches".
- #8: the summary lines of the end-of-epic bench dispatch are read from its job log (`gh run view --log`, where U7
  prints them) and recorded in the bench #8 register note.
- Each closed row's note names, per sub-finding, the unit that fixed it or the Decision 6 ruling that closed it.

## Acceptance

A1. [test, high] `ExportPresetStore.Load` returns every preset of a file that begins with a UTF-8 byte order mark, and a following `Save` writes no `.bak`.
A2. [test, neg, high] A file that is not JSON after its byte order mark still loads as no presets without throwing, and `Save` keeps a `.bak` of it.
A3. [test, high] `tools/fuzz/run.py` writes a ledger line for a clean, non-self-test campaign without findings that ended on the Done line with `execs > 0` and `featuresFinal > 0` whose `featuresFinal` equals `featuresInit`, and prints the "no new coverage" warning for it.
A4. [test, high] A clean, non-self-test campaign with a finding gets a ledger line, and `run.py take` accepts its report, both when its features did not grow and when its log has no `INITED` or `ft:` line at all.
A5. [test, neg, high] A campaign with no finding and zero executions, or a null or zero `featuresFinal`, gets no ledger line.
A6. [test, high] The A7 fuzz test fails if the BGRA selectors stop writing rows after `Begin`: it asserts verdict `Pass`, `BeginSeen` and four rows written.
A7. [test, neg, high] The A9 fuzz test writes nothing under `tests/assets/verification` (`fuzz/self-test-crash` does not exist there after it); it checks a failing row for the crash input and one skipped row for a target with no committed input, in a temporary store it deletes.
A8. [test, high] The A10 conformance test fails when the manifest's reference block lacks `library` or gains an unknown key, when the abort omits the stub's stderr, or when `--verify` lists only one of two strict differences.
A9. [test, high] The A12 test runs `ci.yml`'s references validation step and checks the accepted values (`png`, `png:verify`), the refused ones (`PNG`, `png;x`, `png:verify:verify`, `../png`) and a format with no `source.json`.
A10. [test, high] The A17 scan flags a `DllImport` or `LibraryImport` whose `png` argument is on the next line, and a `"libpng` string literal outside `tests/` or in a file holding an import, and passes on the current tree.
A11. [test, high] On a host with `cc` and `pkg-config libpng`, `png_bench`'s decode operation refuses a palette, a sub-8-bit and an 8-bit RGB `tRNS` input and accepts 8-bit grey, RGB and RGBA; it refuses `--passes` 2^62 and a repeated option, each with a non-zero exit and a message; a bad-CRC ancillary chunk puts a libpng warning on stderr; the encode result reports the pinned deflate settings.
A12. [test, high] A `png_bench` built with `PNG_BENCH_CORRUPT_ENCODE` gives a different encode checksum from the normal build for the same input (whose encode and decode checksums agree), `PNG_BENCH_CORRUPT_ENCODE` occurs in none of `rows.json`, `run.py` and `.github/workflows/`, a managed encode with a different encoder gives a different checksum, and the managed `bytesOut` equals an independent `registry.Encode` length.
A13. [test, high] `darkraise-bench run` routes every id that `list` prints to its own row, and an unknown id is an error.
A14. [test, high] `darkraise-bench` refuses `--options` other than the literal `{}` and a repeated option, and a failure message names the exception type.
A15. [test, neg, high] A `rows.json` with a wrong value type for any key, a natives key outside its pattern, a tool spec outside U8's pattern, or a path with a space or `$` never produces a traceback or an unquoted shell word: the run ends with a report holding a harness error, or builds with the quoted path.
A16. [test, high] `read_corpus` refuses a corpus file of the pinned size whose sha256 differs, and a pin without `sha256`.
A17. [test, neg, high] `run.py ledger` refuses, each without a traceback: a missing, non-JSON or incomplete report; a commit that is not 40 hex digits, including the `None` that `commit()` returns when git fails, times out or is missing; a run id that is `local` or empty; a null `hostname`, `cpu`, `pinnedCpu` or `virtualization`, including when `systemd-detect-virt` is missing; a corrupt `results.jsonl` line.
A18. [test, high] A report stopped by a harness error, including the x86-64-v3 refusal, names its host and a toolchain holding `cc`, and its job summary prints the host line; a report from a non-Linux host has the same host keys, the Linux-only ones null, and names its hostname and system.
A19. [test, high] `run.py` refuses a result whose `side` differs, a managed result whose `row` is not the row id, a native result whose `row` is not `<native key>.<operation>`, and an encode row whose `bytesOut` differs between rounds on one side, naming the side, input and both sizes.
A20. [test, high] `tools/ci-tool-check.sh` exits 2 for `-x`, `a=-x`, `pkg:-x=y`, `pkg:x=-y` and `pkg:x*=y`, and `load_table` refuses the same tool specs.
A21. [test, high] Every `run.py` subprocess that `Fixture` starts has `BENCH_CPUINFO` set; a run whose `BENCH_CPUINFO` names a file without the x86-64-v3 flags ends with the x86-64-v3 harness error although the real file has them; an unreadable `BENCH_CPUINFO` is refused; a report records the path read as `cpuinfoPath`.
A22. [demo, high] On the last pushed commit of `feat/register-sweep-2` the pool run is green, its tool-check step passed and its log shows U5's compile-and-run test ran, not skipped.
A23. [demo, high] One `ci.yml` dispatch with `bench=true` on that commit ends with a report holding both PNG rows and no error, and its job log holds the summary lines.
A24. [demo, high] Bench spec §2, §3.3 and §3.7, fuzz spec §3.5, the bench, fuzz and AOT test READMEs and CLAUDE.md's AOT line say what U2 and U10 state; the bench #8 note records the dispatch's summary lines; each closed row's note names, per sub-finding, its unit or Decision 6 ruling.
A25. [test, high] A pushed report's ledger line carries `runAttempt`; `ledger` accepts a second attempt of the same run id and refuses the same attempt twice, and a report or line without the field counts as attempt 1.
A26. [test, high] A tool test fails when `Darkraise.Fuzzing.csproj` stops pinning `PublishTrimmed` and `PublishReadyToRun` to false.
A27. [test, high] A successful row keeps each side's stderr tail (at most 20 non-empty lines) in its report, and a timed-out process's partial stderr is kept.
A28. [test, neg, high] An unreadable `/proc/loadavg` does not fail a run, and a `loadavgAfter` one-minute figure above 2.0 prints a warning without changing the exit code.
A29. [test, high] `run.py --summary` prints to stdout the same lines it appends to the summary file.

## Riskiest assumption

That both pool hosts have `cc`, `pkg-config` and libpng's development files, so U5's new tool check before "Tool tests"
passes and the compile-and-run test runs there. The dev host has no C compiler (`cc` is absent, checked 2026-11-29), so
the pool is the only place A11 is checked on a push, and a host without the tools would now fail every push. Evidence
(read 2026-11-29 from the jobs' "Machine name" log lines): successful `bench` jobs ran on `primary` (e.g. run
45963963898) and on `secondary-25-10-2028` (e.g. run 46003742767), and the bench job passes `tools/ci-tool-check.sh`
for `cc`, `pkg-config` and `pkg:libpng` with no sudo on the pool; the hosts are persistent. A22 confirms it on the final
push.

## Critic findings

Architecture critic, 2026-11-29: 0 Blocker, 2 High, 6 Medium, 3 Nit.

- [High, fixed] U2 still dropped the ledger line of a campaign that crashes before any `ft:` figure: a clean,
  non-self-test campaign with findings now always gets its line (U2, A4).
- [High, fixed] U7's "bytesOut the same in every round" contradicted U9's "sizes from the last round": U9 now tests the
  per-round difference as an error and `report_row` takes round one's sizes (U7, U9).
- [Medium, fixed] T11 needed a seam reaching the subprocess: `BENCH_CPUINFO`, recorded as `cpuinfoPath` (U7, A21).
- [Medium, fixed] `GITHUB_RUN_ATTEMPT` is unset where `ledger` runs: `run` records `runAttempt` in the report (U7, A25).
- [Medium, fixed] the compile-and-run test could skip unnoticed after one push: a tool check before "Tool tests" (U5);
  the two-host evidence was re-read from the bench jobs' machine names (Riskiest assumption).
- [Medium, fixed] the job summary hid the host on a harness error, and C23 could not fill the host block: the summary
  prints the host line, C23 fills a portable subset (U7, A18).
- [Medium, fixed] a leading-`-` blocklist left globs through: an allowlist pattern per part (U8, A20).
- [Medium, answered] `featuresFinal > 0` may never trip once the growth rule is gone: the design stands on A11's check,
  since sharpfuzz instruments only the target's `instrumentPrefixes` and `instrument()` refuses a byte-identical DLL
  (`tools/fuzz/run.py:227-240`); a prefix that misses the target's own code is a target-definition error, reviewed when
  a target is added. The old growth rule also refused honest saturated campaigns, which is the defect being fixed.
- [Nit, fixed] where the palette refusal runs: in the checksum pre-pass, before timing; the managed row is unchanged (U5).
- [Nit, fixed] a pin without `sha256` is refused and the fixture writes hashes (U7).
- [Nit, fixed] the host facts the ledger requires are named: `hostname`, `cpu`, `pinnedCpu`, `virtualization` (U7).

## Review rulings

Fable, round 1 (2026-11-29): 34 rulings, 3 undecided, 1 High open; every ruling applied above.

- Critic High 1 (U2) — holds; `execs` and `featuresFinal` may be null in a line with findings, said in the fuzz README and §3.5.
- Critic High 2 (U7, U9) — holds; `bytesOut` equal across rounds per side, checked in `measure`, error names side, input, sizes.
- Critic Medium answered (U2) — holds in part; "ran" not "fed", csproj pin test (A26), flat-feature warning kept (A3).
- [High] U5, A12 native half — no seam; `PNG_BENCH_CORRUPT_ENCODE` test-only define, second binary, source check.
- [Medium] U4 `"libpng` literal — limited to files outside `tests/` and files holding an import (A10).
- [Medium] U7 F9/F10 load — judged on `loadavgAfter` one-minute above 2.0, `loadavg()` patched in process (A28).
- [Medium] U7 `virtualization()` — returns `None` on failure; `LedgerTests` write the four host facts (A17).
- [Medium] A21 — restated as observables of `BENCH_CPUINFO`.
- [Medium] Missing acceptance — F4 in A11, F11 in A27, F7 in A17, F9/F10 in A28.
- [Medium] U10 #8 — `run.py --summary` prints to stdout; read from `gh run view --log` (A29, A23).
- [Medium] U7 `load_table` — every key's type listed (A15).
- [Medium] U10, A24 — bench spec §3.7, both READMEs' field lists, `tests/Darkraise.AotTests/README.md:74` added.
- [Low] U5 tool check — the Linux job gains the step; specs as `rows.json` writes them, zlib included; gates `publish.yml` too.
- [Low] U5, A11 — all three refused inputs built; 8-bit grey, RGB and RGBA accepted.
- [Low] U5 refusal place — the decode operation's pre-pass after `png_read_info`; encode unchanged.
- [Low] U7 result check — native `row` is `<native key>.<operation>`; `side` checked on both.
- [Low] U7 `BENCH_CPUINFO` — one path for flags and model name; unreadable file refused; fixture drops `GITHUB_RUN_ATTEMPT`.
- [Low] U7 C23, A18 — one host key set with `system`; a stopped report's toolchain holds `cc` only.
- [Low] U7 F11 — `stderr` shape: per side, last 20 non-empty lines of round one.
- [Low] U7 `runAttempt` — positive integer or null; missing or null counts as 1 in reports and lines (A25).
- [Low] U7, A17 — missing, non-JSON or incomplete reports are refusals.
- [Low] U7 S1 — natives key pattern; README placeholders written bare.
- [Low] U7 judge's check — bench register row #19, in §1.
- [Low] §1, U7 labels — F8 host facts, F9 loadavg raises, F10 load never judged, F11 stderr only on failure.
- [Low] Decision 6 T8 — U5's test asserts the deflate settings.
- [Low] Decision 6 deferral — the first M2 epic that adds a benchmark row; an M2 register row.
- [Low] A24 — each closed row's note names its sub-findings' units or rulings.
- [Low] Decision 7, A22, A23 — red push fixed and pushed again; read on the last commit; tagged `demo`.
- [Nit] U8 — `re.fullmatch`.
- [Nit] U5 S4 — checked at argument parsing; test value 2^62.
- [Nit] U3 A9 — `!SelfTest` stays in the public `CommittedInputs()`; A7 names the observable.
- [Low] Adjacent, fuzz `take` keyed on `runId` alone — fuzz register row, out of scope.
- [Low] Adjacent, fuzz `classify` error before the first report; bench README `:73` four versus six refused inputs — fuzz register row; README line in U10.
- [Info] U1, U2 references, U3, U6, U7 S2, §2 — checked and correct.

Fable, round 2 (2026-11-29): 6 rulings, 0 undecided, 0 open; applied in U5 and A12.

- [Info] The `PNG_BENCH_CORRUPT_ENCODE` seam catches an encode checksum taken over the inputs, deterministically.
- [Medium] U5 — the define writes one row from an altered copy (one byte XORed), leaving `image->pixels` unchanged.
- [Low] U5 — the second binary is the same substituted command with ` -DPNG_BENCH_CORRUPT_ENCODE` appended.
- [Low] U5, A12 — the source check lives in `PngBenchSourceTests` and names `rows.json`, `run.py` and the workflows.
- [Nit] U5 — the normal binary's encode checksum equals its decode checksum for the same RGBA input.
- [Info] No contradiction from round 1's rulings.
