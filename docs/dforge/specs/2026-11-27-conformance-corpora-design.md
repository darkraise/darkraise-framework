# Conformance corpora and reference outputs — design

**Written 2026-11-27.** M1 epic #3 of the portable media stack
(`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`, R9). darkraise-framework at `5707bf08`.

**Execution strategy:** sequential — inline execution; one plan on `feat/conformance-corpora`, each task verified by
a push.

**Depth:** full — new-subsystem

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-11-27).

1. **Process.** "Full dforge flow (Recommended)".
2. **How the ghr pool gets the corpus bytes**, given the hosted billing failure and no git-lfs on this dev host.
   Asked: GitHub LFS with a host cache, a homelab LFS server, or upstream fetch with only references in LFS. Answer:
   **"GitHub LFS + host cache"**: keep GitHub LFS as R9 says; the job fetches into a persistent object cache on the
   runner host, so an object downloads once per host, not once per run.
3. **M1's sample target.** Asked: PNG (PngSuite vs libpng), BMP (bmpsuite) or GIF (giflib). Answer: **"PNG: PngSuite
   vs libpng"**.
4. **How generated results become LFS commits.** Asked: install git-lfs on this dev host, let the job push, or the
   owner commits. Answer: **"Install git-lfs here"**: the owner allows `apt install git-lfs` on the dev host; the job
   uploads an artifact and a session commits it locally with LFS; the owner pushes as today.
5. **Which corpus tests a feat/** push runs.** Asked: commit-gate assets on every push, every corpus test on every
   push, or dispatch only. Answer: **"Commit-gate on every push"**: a push fetches and runs only the commit-gate
   assets; nightly and milestone assets run from a dispatch input.
6. **The existing LFS corpora** (PSD/PSB, DCP, pre-move DFP; codec register row #7). Asked: wire and triage, wire
   and make green, or leave out. Answer: **"Wire + triage only"**: one dispatch input runs every LFS corpus test on
   the pool; each failure becomes a register row; fixing them is out of scope.
7. **Approach.** Asked: a data-driven runner (a manifest per format, one generic theory), one hand-written test
   class per format (the do-less option), or pixel hashes in git. Answer: **"Data-driven runner"**.
8. **A15 at the spec review: do the ghr runners keep `$HOME` between jobs?** Answer: **"Probe it first
   (Recommended)"**: keep the `$HOME` default; the first task's marker-file probe decides, and a miss stops the run
   for a host directory.
9. **Approval.** Answer: **"Approve and run unattended"** (2026-11-27).

Early CI: none

Finish: merge

Worktree: worktree

Design choices made without a question, for the critic and Fable to check:

- Reference outputs are PAM files (`P7`, `RGB_ALPHA`, `MAXVAL 65535`), so the comparison never decodes a reference
  with this repository's own codecs (§3.3).
- Every sample is compared, colour under zero alpha included: it is stored data in a lossless format. The PNG
  decoder's zeroing of keyed gray at 8 bits or fewer (`src/Darkraise/Imaging/Codecs/Png/PngNativeRows.cs:7-9`), where
  libpng keeps the colour, is recorded as a `pending` deviation for M2's PNG epic, not masked (critic finding).
- A case the codec does not yet match is marked `pending` in the manifest; a mismatch or a typed disagreement is
  skipped, a crash still fails, and a pass fails so a fix cannot leave a stale mark (§3.6).
- The generator is a new input of `ci.yml`, not a new workflow file: GitHub dispatches only workflows whose file is
  on the default branch, and `origin/master`'s `ci.yml` already declares `workflow_dispatch` (checked 2026-11-27,
  `git show origin/master:.github/workflows/ci.yml`).

## 1. Goal and scope

R9: conformance corpora and reference outputs from the native references live in Git LFS under `tests/assets`, with
a tolerance table per format. M1's exit for this epic (programme spec §9): the corpus harness runs one sample target.

In scope:

- A conformance layout under `tests/assets/verification/conformance/<format>/`, a manifest schema, and a generic
  runner in the portable suite that decodes every case through `CodecRegistry` and compares it with the native
  reference under a tolerance row.
- PngSuite as the first corpus, with libpng reference outputs.
- A reference generator that fetches a public suite pinned by SHA-256 and runs the native reference on the ghr pool,
  dispatched from `ci.yml`.
- LFS on the pool: a host object cache, commit-gate fetching on every push, and a dispatch input that fetches all LFS
  and runs every corpus test once for triage.
- git-lfs on this dev host (owner-approved), and the docs that tell the next codec epic how to add a format.
- A crash or an untyped exception the PNG conformance corpus finds in the PNG codec (`CodecFaultException`,
  `IOException`, anything that is not a `FileFormatException`): an R2 defect, fixed here in one `fix(png)` commit per defect that turns it into a
  typed refusal, with the corpus row as its regression test. A fix that changes the decoded output of any other case
  stops the plan and comes to the owner.

Out of scope: fixing a deviation from the reference (a mismatch or a typed disagreement; each becomes a `pending` row,
§3.6, for M2's PNG epic, R17); fixing the existing corpus tests the triage run fails; corpora for other formats (each
codec epic adds its own); non-raster comparers (PDF text, font shaping: their epics add them); the Windows and macOS
legs, which stay behind billing (codec register row #3).

## 2. Where it stands (checked 2026-11-27)

- `tests/assets/verification` holds the darkfoto verification layer: `register.json` (asset id, kind, storage,
  gate, path glob), `tolerances.json` (rows keyed `suite/op` and depth, bases `photoshop`, `self`, `analytic`),
  and LFS corpora for PSD/PSB, DCP and pre-move DFP files. `tests/Darkraise.Imaging.Testing` reads them through
  `VerificationAssets`, `AssetRegister`, `ToleranceTable` and `ImageCompare` (a testing-only `PixelBuffer` of 8- or
  16-bit interleaved samples, 16-bit stored low byte first).
- `Category=Corpus` appears in 44 test files. Some read LFS fixtures; the Don't Starve classes read a game install
  named by `DARKRAISE_DST_INSTALL` and skip without it. The pool jobs check out without LFS and exclude
  `Category=Corpus` and `Category=Timing` (`.github/workflows/portable-tests.yml:46`). The Windows legs check out with
  `lfs: true` but do not run (hosted billing).
- This dev host has no git-lfs (`git lfs` is not a git command). GitHub's LFS batch API still serves downloads for
  this repository: a download request for `corpus/format-roundtrip/lfs-smoke.bin` returned 200 and the object's
  SHA-256 matched (2026-11-27). Uploads under the failing billing are unverified.
- The ghr hosts are unprivileged LXC guests. darkcloud's `ci.yml` installs a missing tool only where passwordless
  `sudo` works and otherwise fails with "install it on the runner host once". Whether git-lfs, a C compiler and
  libpng's headers are on the framework pool is unknown, and so is whether a runner keeps `$HOME` between jobs.
- PngSuite: `http://www.schaik.com/pngsuite/PngSuite-2017jul19.tgz`, 68,521 bytes, SHA-256
  `0294b244c95a8342c01b00010cf34abdcabc7c6a34fd0fe1bd963917537bfdc8`, 176 PNG files of which 14 are the corrupt
  `x*` cases (`tar -tzf`). Licence: "Permission to use, copy, modify and distribute these images for any purpose and
  without fee is hereby granted. (c) Willem van Schaik, 1996, 2011." The site serves plain HTTP only (HTTPS fails its
  TLS handshake), so the pin is the integrity check (all fetched 2026-11-27).
- `CodecRegistry.DecodeToBuffer(source, target: PixelFormat.Rgba16)` decodes any registered format and converts it
  through `ConvertingSink`; the PNG codec's native formats are Gray, GrayAlpha, Rgb and Rgba at 8 or 16 bits. The
  registry wraps a codec's non-format exception in `CodecFaultException` and passes `IOException` through
  (`CodecRegistry.cs:296-308`).
- `tools/tests` holds Python unittests (`test_workflows.py`, `test_ci_summary.py`, `test_ci_host_check.py`) that the
  pool job runs before the build.

## 3. Design

### 3.1 Layout

```
tests/assets/verification/conformance/
  README.md                      how to add a format (git)
  png/
    source.json                  upstream URL, SHA-256, version, licence, member pattern (git)
    manifest.json                generated case list (git)
    cases/<case>.png             the suite's files (LFS)
    references/<case>.pam        libpng's decodes (LFS)
```

`.gitattributes` puts `tests/assets/verification/conformance/*/cases/**` and `.../references/**` in LFS and keeps
`source.json`, `manifest.json` and `README.md` as text. `register.json` gains one asset per format:
`conformance.png`, kind `corpus`, storage `lfs`, gate `commit`, path glob `conformance/png/**`, requirement ids
`R5` and `R9`, `owningDoc` `conformance/README.md`, `passCriteriaRef` `conformance/png`, provenance "PngSuite
2017-07-19, Willem van Schaik". The asset lands in a commit that already has a file under `conformance/png/`, because
`ImagingAssemblyTests` runs `CheckCompleteness` over the real register. The register is the only place a format's gate
is stated. `THIRD-PARTY-NOTICES.md` gains PngSuite's notice.

### 3.2 Manifest

```json
{
  "schemaVersion": 1,
  "format": "png",
  "toleranceId": "conformance/png",
  "reference": { "library": "libpng", "version": "1.6.<n>", "compiler": "<cc --version line>", "os": "<PRETTY_NAME>",
                 "canonical": "rgba16" },
  "cases": [
    { "id": "basn0g01", "input": "cases/basn0g01.png", "sha256": "<hex>", "outcome": "decode",
      "reference": "references/basn0g01.pam" },
    { "id": "xs1n0g01", "input": "cases/xs1n0g01.png", "sha256": "<hex>", "outcome": "refuse",
      "referenceMessage": "<libpng's error>" },
    { "id": "tbbn0g04", "input": "cases/tbbn0g04.png", "sha256": "<hex>", "outcome": "decode",
      "reference": "references/tbbn0g04.pam", "pending": "docs/dforge/registers/2026-11-27-conformance-corpora.md#5" }
  ]
}
```

`outcome` is what libpng did with the file: `decode` (a reference exists) or `refuse` (libpng raised an error; its
message is kept for the failure text). `sha256` is the input file's hash. Paths are relative to the format directory.
`pending` names the row of this spec's register that tracks a known deviation (§3.6). The generator writes every field
except `pending`, which a session adds by hand after the first run and which the generator always carries over from
the committed manifest (§3.4), so a regeneration never drops a mark. The `<…>` values above are illustrative.

### 3.3 Reference outputs

Every raster reference is canonical RGBA: 4 channels, 16 bits per sample, big-endian, straight alpha, stored samples
with no gamma, colour-management or `sBIT` transform. The file format is PAM:
`P7\nWIDTH <w>\nHEIGHT <h>\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n` followed by the samples. PAM is
trivial to read without a codec, so the PNG comparison does not depend on this repository's PNG decoder. A later
format whose canonical form is not RGBA (CMYK JPEG) adds a `canonical` value and a matching reader in its own epic.

`tests/Darkraise.Imaging.Testing/PamFile.cs` reads exactly this header into the testing `PixelBuffer`
(4 channels, `BitDepth.Sixteen`, converting the file's big-endian samples to the buffer's byte order) and refuses any
other header with a message naming the field.

### 3.4 Generator

- `tools/conformance/png_reference.c` (about 100 lines): libpng's classic API with `png_set_expand`,
  `png_set_expand_16`, `png_set_gray_to_rgb`, `png_set_add_alpha(0xFFFF, PNG_FILLER_AFTER)` and
  `png_set_interlace_handling`, and no `png_set_gamma`. It decodes into memory and writes the PAM only after
  `png_read_end` succeeds. Exit 0 with a complete PAM means `decode`; exit 2 with libpng's message on stderr means
  `refuse`; any other status (a crash, an abort, a bad argument) aborts the generator with an `::error::` naming the
  case, the status and stderr, and nothing is written. `--version` prints `png_get_libpng_ver`. It is compiled on the
  runner, never by a project, and no project references libpng or any native library.
- `tools/conformance/generate.py` holds one table keyed by format (`source` C file, `pkg_config` module, `apt`
  packages). Adding a format adds a C file and a table entry and edits no workflow. Its commands:
  - `generate.py <format> --tools` prints the format's tool list (`cc=gcc pkg-config=pkg-config libpng=libpng-dev
    python3 curl git-lfs`) for the tool check.
  - `generate.py <format> <out-dir> [--carry-from <committed-dir>] [--root <dir>] [--reference-tool <executable>]`
    generates. `--root` (default `tests/assets/verification/conformance`) holds `<format>/source.json`; `source.json`
    may name a `file://` URL; `--reference-tool` skips compilation. It downloads the archive (`curl --max-time 120`)
    into `${DARKRAISE_CONFORMANCE_CACHE:-$HOME/.cache/darkraise-conformance}`, refuses it when its SHA-256 differs
    from the pin, extracts the members matching the pattern, compiles the reference tool with `cc` and `pkg-config
    <module>`, runs it per case, and writes `cases/`, `references/` and `manifest.json` (cases sorted by id,
    `pending` carried over from `--carry-from`'s manifest for every case id still present). All of it is built in a
    temporary directory that is moved to `<out-dir>` only on success, so a refused archive or an aborted case leaves
    `<out-dir>` absent. When the archive cannot be fetched and `--carry-from` holds the format's cases, it uses those,
    after checking each against its manifest `sha256`, and says so; a hash mismatch aborts.
  - `generate.py <format> --verify <generated-dir> <committed-dir>` is compare-only: it generates nothing. It reports,
    strictly, differences in `cases/`, `references/` and each case's `id`, `input`, `sha256`, `outcome` and
    `reference`; and as notices only, differences in `referenceMessage` and the `reference` block (libpng version,
    compiler, OS), which differ between libpng versions and so between the pool's two hosts. It exits 1 on a strict
    difference, listing each.
- `ci.yml` gains a `references` input (string, default empty). The workflow, not `generate.py`, reads it: the value
  reaches the job through `env:`, must match `^[a-z0-9-]+(:verify)?$` and name a directory holding `source.json`, and
  anything else fails with an `::error::`. When set, a `references` job on the pool (`timeout-minutes: 15`):
  1. runs the tool check over `generate.py <format> --tools` (§3.7's `tools/ci-tool-check.sh`);
  2. when `<format>/manifest.json` exists in the checkout ("a committed corpus"), runs the tool check for git-lfs,
     `git lfs install --local --skip-smudge` and the `lfs.storage` line of §3.7, then
     `git lfs pull --include "tests/assets/verification/conformance/<format>/**"`; otherwise logs "no committed
     corpus: first generation";
  3. generates twice into two directories, with `--carry-from` the committed directory when a committed corpus
     exists, and fails when `diff -r` finds any difference between the two (manifests included);
  4. uploads the first as artifact `conformance-<format>`;
  5. with a committed corpus, runs `--verify` against it: plain `<format>` prints its differences as `::notice::`
     lines and succeeds (a deliberate regeneration differs by design); `<format>:verify` fails on a strict
     difference. `<format>:verify` with no committed corpus fails with an `::error::`.
  In a dispatch with `references` set, the reusable portable workflow is skipped (its Linux and macOS legs both), so
  the one-job pool runs only the generator; `macos` and `corpus` are ignored in that dispatch and `windows` keeps its
  own input.
- The concurrency group gains the dispatch inputs
  (`ci-${{ github.ref }}-${{ github.event_name }}-${{ inputs.references }}-${{ inputs.corpus }}`), so a generator
  dispatch and a triage dispatch on the same branch do not cancel each other; a push's group is unchanged in effect
  because its inputs are empty.

### 3.5 Committing a corpus

The plan installs git-lfs on this dev host (`apt install git-lfs`), as the owner allowed, and runs
`git lfs install --skip-smudge` inside the feature worktree. `--skip-smudge` installs the clean filter and the push
hooks, which committing needs, without downloading LFS content on checkout, so every other repository and worktree on
this host keeps checking out pointer files as it does today. Its four hooks land in the repository's shared
`.git/hooks` (none exists there today), so they run in every worktree of this repository: a push from another worktree
uploads any LFS objects it commits, and otherwise does nothing new. A session that needs real files runs
`git lfs pull --include <path>`.

A session downloads the artifact (`gh run download <run> -n conformance-<format>`), deletes the format's `cases/`,
`references/` and `manifest.json`, copies the artifact's in (its manifest already carries the committed `pending`
marks), keeps `source.json`, and commits; the LFS filter stores `cases/` and `references/`. The push of
`feat/conformance-corpora` (allowed for CI by the programme spec §5.3) uploads the LFS objects. A register file a
`pending` mark names is committed with `git add -f`, because `docs/dforge` is git-ignored.

### 3.6 Runner

The verdict logic lives in `tests/Darkraise.Imaging.Testing/ConformanceRunner.cs`, so a test can drive it:
`ConformanceRunner.Evaluate(CodecRegistry registry, ConformanceCase row, string formatDirectory, ToleranceTable
tolerances, AssetGate gate, ConformanceGates gates)` returns `Pass`, `Skip(reason)` or `Fail(message)`.
`ConformanceManifest` (same project) parses a manifest into `ConformanceCase` rows, each carrying its manifest's
`toleranceId`.

- **Gates.** `ConformanceGates.Parse(string? value)` (same project) returns `All` for null, empty or whitespace;
  `Only(set)` for a comma list of `commit`, `nightly`, `milestone`, each name trimmed and compared exactly; and
  `Unknown(name)` for the first name outside the three, an empty element included. This epic's push run uses
  `commit` and its triage run all three; later epics' large video and PDF corpora take `nightly` and `milestone`.
  `Evaluate` checks in this order: with `Unknown`, `Fail("unknown gate <name> in DARKRAISE_CONFORMANCE_GATES")`; with
  `Only` and the row's gate not in it, `Skip("gate <g> not selected")`; with `Only`, an input or reference that is an
  LFS pointer fails, naming the file; with `All` (a developer checkout), it is skipped with "LFS object not fetched:
  <file>"; then the decode. A file is a pointer when it begins with `version https://git-lfs.github.com/spec/v1`.
- **`decode` rows.** `registry.DecodeToBuffer(ByteSource.FromFile(input), target: PixelFormat.Rgba16)`, copied into
  the testing `PixelBuffer`. The runner compares sizes first (a mismatch fails with both sizes), then calls
  `ImageCompare.Diff` with the tolerance the row's `toleranceId` names in `tolerances`, split at its first `/` and
  looked up at `BitDepth.Sixteen`; a `toleranceId` with no depth-16 row is a `Fail`. Every sample is compared, colour under zero alpha included. A sample mismatch fails with the
  maximum and mean delta and the first differing pixel and channel, which the runner finds itself; `ImageCompare` is
  unchanged.
- **`refuse` rows** pass when the decode throws a `FileFormatException` (the type or any subclass) other than
  `CodecFaultException`, which wraps a crash such as `IndexOutOfRangeException` that R2 forbids. A successful decode
  or any other exception fails, quoting libpng's message.
- **`pending` rows** run the same check. Only a disagreement with the reference becomes a skip naming the register
  row: a size or sample mismatch, a `FileFormatException` other than `CodecFaultException` where libpng decoded, or a
  decode where libpng refused. `CodecFaultException` and any exception that is not a `FileFormatException` still fail,
  so a crash regression in a pending case shows on every push. A pass fails with "<case> now matches the reference:
  remove its pending mark and close <row>". Only the `DecodeToBuffer` call is classified; a reference or manifest
  value the runner cannot read is a `Fail` in every mode, `pending` included. Every mark names a row of
  `docs/dforge/registers/2026-11-27-conformance-corpora.md` whose Note names M2's PNG epic (R17); the plan also adds
  the row "PNG epic exit: no `pending` mark left in `conformance/png/manifest.json`" to
  `docs/dforge/registers/2026-11-24-m2-web-formats-serving.md`, since M2's PNG exit is R5.

`tests/Darkraise.Tests/Imaging/Conformance/ConformanceTests.cs`, trait `Category=Conformance` (not `Corpus`, so the
push run's `Corpus` exclusion does not drop it): one `[Theory]` over every `conformance/*/manifest.json`, one row per
case, named `<format>/<case id>`. It calls
`ConformanceGates.Parse(Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES"))` once, then `Evaluate` with
`CodecRegistry.CreateDefault()`, `VerificationAssets.Locate().Tolerances` and the asset's gate from `register.json`,
and maps `Skip` to `Assert.Skip` and `Fail`
to `Assert.Fail`. A theory with no rows fails in xUnit v3, so the theory lands in the same commit as the first
manifest.

`tests/Darkraise.Tests/Imaging/Conformance/ConformanceRunnerTests.cs` (no LFS, no environment variable, no
`Category=Corpus` trait, so the push run includes it) drives `ConformanceGates.Parse` on literal strings and `Evaluate`
over a temporary format directory
holding a fixture-encoded PNG, a hand-written PAM and pointer-file stand-ins, with registries built from stub codecs:
one that decodes, one that throws `MalformedFileException`, one that throws `IndexOutOfRangeException` (wrapped as
`CodecFaultException` by the registry) and one that throws `IOException` (passed through), and a `ToleranceTable`
loaded from a temporary file holding a max-delta-0 and a max-delta-1 row.

`ConformanceManifestTests` (no LFS needed, so it runs on every push): every manifest parses at schema 1; case ids are
unique; every `input` and `reference` file exists (pointer or real); no file in `cases/` or `references/` is left
unnamed by a row; every `decode` row has a reference and every `refuse` row has none; `toleranceId` has a row at depth
16 in `tolerances.json`; `register.json` holds `conformance.<format>`; every `pending` value is `<path>#<row>` naming
an existing file under `docs/dforge/registers` that holds a table line starting `| <row> |`. The repository root is
three directories above `VerificationAssets.LocateRoot()`.

`tolerances.json` gains `{ "id": "conformance/png", "depth": 16, "basis": "native", "maxPerChannelDelta": 0,
"meanDelta": 0 }`; `ReferenceBasis` gains `Native`. PNG is lossless, so the bar is bit-exact (R5).

### 3.7 LFS on the pool

- **Tool check.** `tools/ci-tool-check.sh <command>[=<apt package>]...` exits 0 when every command is present
  (`pkg-config --exists <module>` for a library); for a missing one it installs the package through passwordless
  `sudo` where `sudo -n true` works, and otherwise prints
  `::error::<tool> is not installed on the runner host and the job cannot sudo; install it there once.` and exits 1.
  `tools/tests/test_ci_tool_check.py` covers it in the style of `test_ci_host_check.py`, with stub commands on `PATH`.
- **LFS setup** (`portable-tests.yml`'s pool job after checkout, still `lfs: false`, and the `references` job): the
  tool check for git-lfs; `git lfs install --local --skip-smudge`, so a reused workspace's next checkout does not
  smudge LFS files outside the gate; `git config lfs.storage "${DARKRAISE_LFS_CACHE:-$HOME/.cache/darkraise-framework-lfs}"`;
  then `git lfs pull --include "$(python3 tools/lfs-include.py --gate commit)"`. `DARKRAISE_LFS_CACHE` and
  `DARKRAISE_CONFORMANCE_CACHE` come from the runner's own environment; no workflow sets them. The step counts the
  files under `<cache>/objects` before and after the pull and logs
  `lfs: <n> objects downloaded into <cache> on <hostname>`.
- `tools/lfs-include.py [--register <path>] (--gate <g>)... | --all` prints the comma-joined path globs, prefixed with
  `tests/assets/verification/`, of every asset of the register (default the repository's `register.json`) with
  storage `lfs` and one of the given gates, or of every LFS asset with `--all`. An empty list skips the pull, since
  `git lfs pull --include ""` would fetch everything. The commit gate also selects `corpus.dfp-premove` (about 5.5 MB,
  read only by the Win32UI suite); it is fetched once per host cache and accepted rather than adding a second filter.
- The test step sets `DARKRAISE_CONFORMANCE_GATES=commit`. The push run still excludes `Category=Corpus` and
  `Category=Timing`.
- `publish.yml` calls the same reusable workflow, so its pool leg gets the LFS setup and the gate variable too, and it
  passes no `corpus`. The hosted macOS leg gets the same steps (git-lfs is on GitHub's macOS image); it runs only when
  billing allows. The Windows leg already checks out all LFS and leaves the variable unset, so it runs every
  conformance row.

### 3.8 Triage of the existing corpora

`ci.yml` gains a `corpus` input (boolean, default false), passed to `portable-tests.yml`. With it, the pool job
fetches every LFS object (`--all`), runs the suite with `DARKRAISE_CONFORMANCE_GATES=commit,nightly,milestone`, and
runs a second test step over `Category=Corpus` only (`--filter-trait Category=Corpus --filter-not-trait
Category=Timing`, `--minimum-expected-tests 1`, since the 4000 floor of the main step would fail a corpus-only run on
its count), under `if: ${{ !cancelled() }}` after a successful build so a failing main step does not hide the triage,
reported as its own suite (`corpus`) in the Summary. The plan dispatches it once. Each failing class becomes an open
row of this spec's register with the run id; codec register row #7 (`RawReopenTests`) is closed or updated from that
run. Win32UI corpus classes (`PreMoveDfpTests`) stay on the Windows leg.

### 3.9 Documentation

- `tests/assets/verification/conformance/README.md`: the layout, the manifest fields, the canonical form, the gate
  variable, `pending`, and the steps to add a format (source.json, a reference tool C file and its `generate.py` table
  entry, register asset, tolerance row, dispatch `ci.yml -f references=<format>`, download, commit, the `git add -f`
  rule for register files).
- `CLAUDE.md`'s test-traits line names `Category=Conformance` and `DARKRAISE_CONFORMANCE_GATES`, and its CI section
  says the pool fetches commit-gate LFS objects into the host cache and names the `references` and `corpus` inputs.
- `portable-tests.yml`'s header comment says which LFS objects the pool fetches.

## Acceptance

A1. [test, high] The conformance theory has one row `png/<id>` per PngSuite file (176), and a pool run of a `feat/**` push with gate `commit` reports each as passed or skipped as pending, with none failed.
A2. [test, high] `ConformanceRunnerTests`: a `decode` row passes only when the registry's decode, converted to RGBA 16-bit, matches the reference in every sample, colour under zero alpha included, under the tolerance its `toleranceId` names (a one-step difference fails under a max-delta-0 row and passes under a max-delta-1 row; PNG's row is `conformance/png`, depth 16, basis `native`, max delta 0); a `toleranceId` with no depth-16 row fails; a size mismatch fails naming both sizes, a sample mismatch names the first differing pixel and channel.
A3. [test, neg, high] `ConformanceRunnerTests`: a `refuse` row passes on a `FileFormatException` (the type or any subclass) other than `CodecFaultException`, and fails when the decode succeeds, throws `CodecFaultException`, or throws anything else.
A4. [test, neg, high] `ConformanceRunnerTests`, through `ConformanceGates.Parse` of a literal string: with a gate set, a row of a listed gate whose input or reference is an LFS pointer fails naming the file and is never skipped; a row of an unlisted gate is skipped with "gate <g> not selected"; an unknown gate name fails every row with "unknown gate <name> in DARKRAISE_CONFORMANCE_GATES".
A5. [test, high] `ConformanceRunnerTests`, through `ConformanceGates.Parse(null)` and `Parse("")`: with no gate set, a row whose files are LFS pointers is skipped with "LFS object not fetched: <file>", so a checkout without LFS runs the theory without failures.
A6. [test, neg, high] `ConformanceRunnerTests`: a `pending` row that matches its reference fails with a message to remove the mark and close the named register row; a `pending` row that disagrees with the reference (a mismatch, a typed refusal against libpng's decode, or a decode against libpng's refusal) is skipped naming that row; a `pending` row that throws `CodecFaultException` or a non-`FileFormatException`, or whose reference cannot be read, fails.
A7. [test, high] `ConformanceManifestTests` fails when a manifest is not schema 1, repeats a case id, names a missing file, leaves a file in `cases/` or `references/` unnamed, has a `decode` row without a reference or a `refuse` row with one, names a tolerance id with no depth-16 row, lacks its `register.json` asset, or has a `pending` value that is not `<path>#<row>` naming an existing file under `docs/dforge/registers` holding that row.
A8. [test, high] `PamFile` reads a `P7` `RGB_ALPHA` `MAXVAL 65535` file into a 4-channel 16-bit buffer, the file bytes `12 34` reading back as `SampleAt` = 0x1234, and refuses any other depth, maxval or tuple type with a message naming the field.
A9. [test, neg, high] `generate.py`, run with `--root` over a fixture `source.json` naming a `file://` archive, refuses an archive whose SHA-256 differs from the pin and leaves `<out-dir>` absent.
A10. [test, high] With a stub `--reference-tool`, `generate.py` writes a manifest with cases sorted by id, each input's `sha256`, `decode` for exit 0 and `refuse` for exit 2, the reference's library, version, compiler and OS, and every `pending` mark of the `--carry-from` manifest; it aborts naming the case, status and stderr on any other exit status and leaves `<out-dir>` absent; with an unreachable URL it uses `--carry-from`'s cases when their hashes match and aborts when one does not; `--verify` exits 1 listing each strict difference and only notes a `referenceMessage` or `reference`-block difference.
A11. [test, high] `tools/lfs-include.py --register <fixture>` prints exactly the `tests/assets/verification/`-prefixed globs of the fixture's assets with storage `lfs` and the given gates, and every LFS asset's with `--all`.
A12. [test, neg, high] The workflow tests assert that the push-triggered portable job still excludes `Category=Corpus` and `Category=Timing` and sets `DARKRAISE_CONFORMANCE_GATES=commit`; that the `references` job runs only on the pool, only from a dispatch with `references` set, uploads before it verifies, and fails on a strict difference only for `<format>:verify`; that the portable workflow is skipped in such a dispatch; that the concurrency group includes both dispatch inputs; that the `references` value reaches the script only through `env:` and a value outside `^[a-z0-9-]+(:verify)?$` or naming no `source.json` directory fails; and that with no committed manifest the job skips the fetch, the carry-over and the verify step for `<format>` and fails for `<format>:verify`.
A13. [demo, high] `ci.yml` dispatched on the feature branch with `references=png` generates twice identically, uploads artifact `conformance-png` holding 176 cases, a reference per `decode` case and a manifest naming libpng's version; dispatched with `references=png:verify` after the commit, its `--verify` step passes.
A14. [test, neg, high] `test_ci_tool_check.py`: `ci-tool-check.sh` exits 0 when every tool is present; with a tool missing and a failing stub `sudo` it exits 1 printing the `::error::` naming the tool and "install it there once"; with a working stub `sudo` it runs the install.
A15. [demo, confirmed] Two pool runs whose LFS log lines name the same host: the second logs 0 objects downloaded. The plan's first task probes `$HOME` persistence with a marker file first; if the marker does not survive, the session stops and asks the owner for a host directory (Decision 8).
A16. [demo, high] `ci.yml` dispatched with `corpus=true` runs every portable `Category=Corpus` test with all LFS objects fetched, reports `corpus` as its own suite in the Summary, every failing class becomes an open row of this spec's register with the run id, and codec register row #7 is closed or updated from that run.
A17. [test, neg, high] A `tools/tests` assertion finds no `*.csproj` or `*.props` file naming libpng and no `DllImport` or `LibraryImport` naming `png` or `libpng` anywhere in the repository; `CorePortabilityTests` and `CodecModuleBoundaryTests` still pass.
A18. [demo, high] `conformance/README.md` gives the steps to add a format; `CLAUDE.md` names `Category=Conformance`, `DARKRAISE_CONFORMANCE_GATES`, the pool's commit-gate LFS fetch and the `references` and `corpus` inputs; `THIRD-PARTY-NOTICES.md` carries PngSuite's notice and `source.json` names its origin, version, URL, SHA-256 and licence.
A19. [test, neg, high] A `tools/tests` test: for every manifest `input` and `reference` path, `git check-attr filter` reports `lfs`; for `manifest.json`, `source.json` and `README.md` it does not.
A20. [demo, high] Every crash or untyped exception the A1 run finds in the PNG codec has one `fix(png)` commit, after which its row passes or, where libpng decoded and the codec now refuses with a typed exception, is a `pending` row naming a register row. A run that finds none says so in the plan's report.

## Riskiest assumption

The ghr pool can run the LFS and generator steps: its hosts have, or let a job install, git-lfs, a C compiler and
libpng's headers; GitHub accepts LFS uploads for this repository while the account's billing fails; an artifact
uploaded from the pool can be downloaded with `gh run download` while billing fails; and a dispatch of
`ci.yml --ref feat/conformance-corpora -f references=png` is accepted with an input that only the branch's copy of
`ci.yml` declares.

Evidence: LFS downloads work (batch API 200 and a matching SHA-256 for `lfs-smoke.bin`, 2026-11-27); `origin/master`'s
`ci.yml` declares `workflow_dispatch` (2026-11-27). The tools on the pool, LFS uploads, artifact upload and download,
and the branch-only input are unverified — the plan's first task verifies them. It adds the tool check and the
`references` input on `feat/conformance-corpora`, dispatches the input there, and has that run upload a one-file
artifact the session downloads; the same run writes a marker file into the cache directory and logs, with the host
name, whether an earlier run's marker was there (the A15 persistence probe). It commits one LFS object (a single
PngSuite case) on a throwaway branch `feat/lfs-upload-probe` cut from it, with `[skip ci]` in the commit message body
so the push starts no pool run, pushes that branch, and deletes it locally and on the remote afterwards. A refused
upload makes git-lfs's pre-push hook abort the whole push, so the probe never sits on the plan's branch;
`lfs.allowincompletepush` is not set, and the session reports the hook's error text verbatim. A miss comes to the
owner before anything else is built: a missing tool is a one-time host install; a refused LFS upload or dispatch
reopens Decision 2, a refused artifact reopens Decision 4.

## Critic findings

Architecture critic, 2026-11-27 (`.dforge/critic-2026-11-27-conformance-corpora-design-report.md`): 0 Blocker,
2 High, 6 Medium, 7 Nit. Every finding is fixed in the spec.

- [High] Regenerating a committed corpus had no working path — fixed: `--carry-from` always carries `pending` from the
  committed manifest, the artifact uploads before verification, and only `references=<format>:verify` fails on a
  strict difference (§3.2, §3.4, §3.5, A10, A13).
- [High] `--verify` was host-dependent through `referenceMessage` — fixed: `referenceMessage` and the `reference`
  block are notices; `outcome` and the files stay strict (§3.4, A10).
- [Medium] Dispatches on one branch cancelled each other — fixed: the concurrency group includes both inputs (§3.4,
  A12).
- [Medium] `pending` hid crashes — fixed: only a disagreement with the reference is skipped; `CodecFaultException`
  and non-`FileFormatException` always fail (§3.6, A6).
- [Medium] The alpha-0 mask was global and contradicted bit-exact — fixed: removed; the keyed-gray zeroing becomes a
  `pending` deviation (Decisions, §3.6, A2).
- [Medium] The reference tool's exit statuses were undefined — fixed: 0 is `decode`, 2 is `refuse`, anything else
  aborts the generator; the PAM is written only after `png_read_end` (§3.4, A10).
- [Medium] A refused LFS upload would block the plan's branch — fixed: the probe runs on `feat/lfs-upload-probe`,
  deleted afterwards (Riskiest assumption).
- [Medium] `git lfs install` changed every repository on the host — fixed: `--skip-smudge` (§3.5).
- [Nit] The commit gate fetches `corpus.dfp-premove` too — answered: accepted, once per host cache (§3.7).
- [Nit] `macos` with `references` set — fixed: ignored in that dispatch (§3.4).
- [Nit] The corpus step's minimum test count — fixed: `--minimum-expected-tests 1` (§3.8).
- [Nit] An empty theory fails — fixed: the runner lands with the first manifest (§3.6).
- [Nit] The guard reads git-ignored registers — fixed: the root lookup and the `git add -f` rule are stated (§3.5,
  §3.6).
- [Nit] Three gates with one consumer — answered: later epics' video and PDF corpora use `nightly` and `milestone`
  (§3.6).
- [Nit] HTTP-only upstream — fixed: the generator falls back to the committed cases, checked by their `sha256` (§3.4).

## Review rulings

Fable spec review, round 1, 2026-11-27 (`.dforge/spec-review-2026-11-27-conformance-corpora-design-1-report.md`):
22 rulings, 1 undecided (A15), open 0 Blocker and 1 High (ruling 3), all applied in the spec.

1. Critic High 1's answer holds; no change.
2. Critic High 2's answer holds; no change.
3. The verdict logic is `ConformanceRunner.Evaluate` in the testing project, driven by `ConformanceRunnerTests` with stub codecs; A2-A6 name it (§3.6).
4. "A committed corpus" is a committed `manifest.json`; first generation skips the fetch, carry-over and verify; `--verify` is compare-only; the two generations are compared with `diff -r`; the workflow validates and splits `<format>[:verify]` (§3.4).
5. An empty gate variable counts as unset; an unknown gate name fails every row (§3.6, A4).
6. A crash or untyped exception the corpus finds is fixed in this epic, one `fix(png)` commit each; a fix that changes another case's output stops the plan (§1, A20).
7. Artifact upload and download under the billing failure joins the riskiest assumption; the first task probes it (Riskiest assumption).
8. `generate.py` gains `--root`, `--reference-tool` and `file://` sources, and builds in a temporary directory moved into place on success (§3.4, A9, A10).
9. Every `pending` mark names a row of this spec's register; the plan adds the PNG-epic exit row to the M2 register (§3.6).
10. The pool runs `git lfs install --local --skip-smudge`; the `references` job's tool check lists git-lfs and runs the same LFS setup (§3.4, §3.7).
11. New A19: `git check-attr filter` reports `lfs` for every case and reference file and not for the text files.
12. The tool check is `tools/ci-tool-check.sh` with `test_ci_tool_check.py`; A14 becomes a test (§3.7).
13. The LFS step logs objects downloaded, cache and host name; the cache variables come from the runner's environment; A15 reworded (§3.7).
14. The register asset carries `owningDoc` and `passCriteriaRef` and lands with a file under `conformance/png/` (§3.1).
15. The runner looks up the manifest's `toleranceId`; the hard-coded pair goes (§3.6).
16. A8 states the byte order as `12 34` reading back as 0x1234 (§3.3).
17. The runner compares sizes and finds the first differing sample itself; `ImageCompare` is unchanged (§3.6).
18. "A `FileFormatException` (the type or any subclass)" throughout (§3.6, A3, A6).
19. The probe commit carries `[skip ci]` (Riskiest assumption).
20. `corpus` is ignored with `references`; the corpus step runs under `!cancelled()`; `publish.yml` inherits the LFS steps; `CLAUDE.md` and the workflow header document the inputs (§3.4, §3.7, §3.8, §3.9, A18).
21. Committing a regeneration replaces `cases/`, `references/` and `manifest.json`; the hooks' location in the shared `.git/hooks` is stated (§3.5).
22. `generate.py` holds a per-format table and `--tools` feeds the tool check (§3.4).

Fable's Medium and Nit findings beyond the rulings, all applied: verify-mode assertions in A12; unnamed files and missing register rows in A7; the carried-case fallback in A10; `lfs-include.py --register` with a fixture in A11; A17 reworded to what a test checks; `timeout-minutes: 15` and `curl --max-time 120`.

Fable spec review, round 2, 2026-11-27 (`.dforge/spec-review-2026-11-27-conformance-corpora-design-2-report.md`):
9 rulings, 0 undecided, open 0 Blocker and 0 High, all applied.

1. Round 1's High (runner seam) is closed.
2. `ConformanceGates.Parse` turns the variable into `All`, `Only(set)` or `Unknown(name)`; `Evaluate` takes it and checks unknown gate, gate not selected, LFS pointer, then the decode, in that order (§3.6, A4, A5).
3. `ConformanceCase` carries `toleranceId` and `Evaluate` takes a `ToleranceTable`; the tests use a temporary table with max-delta-0 and max-delta-1 rows (§3.6, A2).
4. A20 becomes a demo: each crash the A1 run finds gets one `fix(png)` commit, after which its row passes or is `pending` (A20).
5. Only the `DecodeToBuffer` call is classified; an unreadable reference or manifest value fails in every mode (§3.6, A6).
6. The `references` job pulls only `conformance/<format>/**` (§3.4).
7. A12 covers the value check and the no-corpus branches.
8. §1's crash scope names the PNG conformance corpus and the PNG codec.
9. `ConformanceRunnerTests` lives in `tests/Darkraise.Tests/Imaging/Conformance/` with no `Corpus` trait (§3.6).
