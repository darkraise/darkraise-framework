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

Out of scope: fixing any codec deviation the PNG corpus finds (each becomes a register row for M2's PNG epic, R17);
fixing the existing corpus tests the triage run fails; corpora for other formats (each codec epic adds its own);
non-raster comparers (PDF text, font shaping: their epics add them); the Windows and macOS legs, which stay behind
billing (codec register row #3).

## 2. Where it stands (checked 2026-11-27)

- `tests/assets/verification` holds the darkfoto verification layer: `register.json` (asset id, kind, storage,
  gate, path glob), `tolerances.json` (rows keyed `suite/op` and depth, bases `photoshop`, `self`, `analytic`),
  and LFS corpora for PSD/PSB, DCP and pre-move DFP files. `tests/Darkraise.Imaging.Testing` reads them through
  `VerificationAssets`, `AssetRegister`, `ToleranceTable` and `ImageCompare` (a testing-only `PixelBuffer` of 8- or
  16-bit interleaved samples).
- `Category=Corpus` marks 44 test classes. Some read LFS fixtures; the Don't Starve classes read a game install named
  by `DARKRAISE_DST_INSTALL` and skip without it. The pool jobs check out without LFS and exclude `Category=Corpus`
  and `Category=Timing` (`.github/workflows/portable-tests.yml:46`). The Windows legs check out with `lfs: true` but
  do not run (hosted billing).
- This dev host has no git-lfs (`git lfs` is not a git command). GitHub's LFS batch API still serves downloads for
  this repository: a download request for `corpus/format-roundtrip/lfs-smoke.bin` returned 200 and the object's
  SHA-256 matched (2026-11-27). Uploads under the failing billing are unverified.
- The ghr hosts are unprivileged LXC guests. darkcloud's `ci.yml` installs a missing tool only where passwordless
  `sudo` works and otherwise fails with "install it on the runner host once". Whether git-lfs, a C compiler and
  libpng's headers are on the framework pool is unknown.
- PngSuite: `http://www.schaik.com/pngsuite/PngSuite-2017jul19.tgz`, 68,521 bytes, SHA-256
  `0294b244c95a8342c01b00010cf34abdcabc7c6a34fd0fe1bd963917537bfdc8`, 176 PNG files of which 14 are the corrupt
  `x*` cases. Licence: "Permission to use, copy, modify and distribute these images for any purpose and without fee
  is hereby granted. (c) Willem van Schaik, 1996, 2011." The site serves plain HTTP only, so the pin is the
  integrity check (all fetched 2026-11-27).
- `CodecRegistry.DecodeToBuffer(source, target: PixelFormat.Rgba16)` decodes any registered format and converts it
  through `ConvertingSink`; the PNG codec's native formats are Gray, GrayAlpha, Rgb and Rgba at 8 or 16 bits.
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
`R5` and `R9`, provenance "PngSuite 2017-07-19, Willem van Schaik". The register is the only place a format's gate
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
`pending` names the register row that tracks a known deviation. The generator writes every field except `pending`,
which a session adds by hand after the first run and which the generator always carries over from the committed
manifest (§3.4), so a regeneration never drops a mark.

### 3.3 Reference outputs

Every raster reference is canonical RGBA: 4 channels, 16 bits per sample, big-endian, straight alpha, stored samples
with no gamma, colour-management or `sBIT` transform. The file format is PAM:
`P7\nWIDTH <w>\nHEIGHT <h>\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n` followed by the samples. PAM is
trivial to read without a codec, so the PNG comparison does not depend on this repository's PNG decoder. A later
format whose canonical form is not RGBA (CMYK JPEG) adds a `canonical` value and a matching reader in its own epic.

`tests/Darkraise.Imaging.Testing/PamFile.cs` reads exactly this header into the testing `PixelBuffer`
(4 channels, `BitDepth.Sixteen`) and refuses any other header with a message naming the field.

### 3.4 Generator

- `tools/conformance/png_reference.c` (about 100 lines): libpng's classic API with `png_set_expand`,
  `png_set_expand_16`, `png_set_gray_to_rgb`, `png_set_add_alpha(0xFFFF, PNG_FILLER_AFTER)` and
  `png_set_interlace_handling`, and no `png_set_gamma`. It decodes into memory and writes the PAM only after
  `png_read_end` succeeds. Exit 0 with a complete PAM means `decode`; exit 2 with libpng's message on stderr means
  `refuse`; any other status (a crash, an abort, a bad argument) aborts the generator with an `::error::` naming the
  case, the status and stderr, and nothing is written for that format. `--version` prints `png_get_libpng_ver`. It is
  compiled on the runner, never by a project, and no project references libpng or any native library.
- `tools/conformance/generate.py <format> <out-dir> [--carry-from <committed-dir>] [--verify <committed-dir>]`:
  reads `source.json`, downloads the archive into `${DARKRAISE_CONFORMANCE_CACHE:-$HOME/.cache/darkraise-conformance}`,
  refuses it and writes nothing when its SHA-256 differs from the pin, extracts the members matching the pattern into
  `<out-dir>/cases`, compiles the reference tool with `cc` and `pkg-config libpng`, runs it per case, and writes
  `references/` and `manifest.json` (cases sorted by id, `pending` carried over from `--carry-from`'s manifest for
  every case id still present). When the archive cannot be fetched and `--carry-from` holds the format's cases, it
  uses those, after checking each against its manifest `sha256`, and says so; the upstream host serves HTTP only.
- `--verify` reports differences between its output and the committed directory: strictly `cases/`, `references/`
  and each case's `id`, `input`, `sha256`, `outcome` and `reference`; as notices only, `referenceMessage` and the
  `reference` block (libpng version, compiler, OS), which differ between libpng versions and so between the pool's
  two hosts. It exits non-zero on a strict difference.
- `ci.yml` gains a `references` input (string, default empty). When set, a `references` job on the pool runs a
  tool check (cc, pkg-config, libpng headers, python3, curl; installed through passwordless `sudo` where it works,
  otherwise `::error::<tool> is not installed on the runner host and the job cannot sudo; install it there once.`),
  fetches the format's committed LFS objects when the format directory exists, generates twice into two directories
  with `--carry-from` the committed directory and fails when the two differ, uploads the first as artifact
  `conformance-<format>`, and then runs `--verify` against the committed directory. The value `<format>` reports
  `--verify`'s differences as notices (a deliberate regeneration differs by design); `<format>:verify` fails the job
  on a strict difference. The upload happens before verification, so a failed check still leaves the artifact.
  In a dispatch with `references` set, the reusable portable workflow is skipped (its Linux and macOS legs both), so
  the one-job pool runs only the generator; `macos` is ignored in that dispatch and `windows` keeps its own input.
- The concurrency group gains the dispatch inputs
  (`ci-${{ github.ref }}-${{ github.event_name }}-${{ inputs.references }}-${{ inputs.corpus }}`), so a generator
  dispatch and a triage dispatch on the same branch do not cancel each other; a push's group is unchanged in effect
  because its inputs are empty.

### 3.5 Committing a corpus

The plan installs git-lfs on this dev host (`apt install git-lfs`, then `git lfs install --skip-smudge` once), as
the owner allowed. `--skip-smudge` installs the clean filter and the push hook, which committing needs, without
downloading LFS content on checkout, so every other repository and worktree on this host keeps checking out pointer
files exactly as it does today; a session that needs real files runs `git lfs pull --include <path>`. A session
downloads the artifact (`gh run download <run> -n conformance-<format>`), copies it over
`tests/assets/verification/conformance/<format>/` (its manifest already carries the committed `pending` marks), and
commits; the LFS filter stores `cases/` and `references/`. The push of `feat/conformance-corpora` (allowed for CI by
the programme spec §5.3) uploads the LFS objects. A new register file a `pending` mark names is committed with
`git add -f`, because `docs/dforge` is git-ignored.

### 3.6 Runner

`tests/Darkraise.Tests/Imaging/Conformance/ConformanceTests.cs`, trait `Category=Conformance` (not `Corpus`, so the
push run's `Corpus` exclusion does not drop it):

- One `[Theory]` over every `conformance/*/manifest.json`, one row per case, named `<format>/<case id>`. A theory
  with no rows fails in xUnit v3, so the runner lands in the same commit as the first manifest.
- Gate selection: the environment variable `DARKRAISE_CONFORMANCE_GATES` holds a comma list of gates (`commit`,
  `nightly`, `milestone`; this epic's push run uses `commit` and its triage run all three, and later epics' large
  corpora, video and PDF, take `nightly` and `milestone`). When it is set, a row whose asset gate is listed runs and a row whose gate is not listed is
  skipped with "gate <g> not selected". A selected row whose input or reference is an LFS pointer fails, naming the
  file. When it is unset (a developer checkout), every row runs, and a row whose files are LFS pointers is skipped with
  "LFS object not fetched: <file>". A file is a pointer when it begins with
  `version https://git-lfs.github.com/spec/v1`.
- `decode` rows: `CodecRegistry.CreateDefault().DecodeToBuffer(ByteSource.FromFile(input), target: PixelFormat.Rgba16)`,
  copied into the testing `PixelBuffer`, compared with the PAM through `ImageCompare.Diff` and
  `ToleranceTable.For("conformance", "<format>", BitDepth.Sixteen)`. Every sample is compared, colour under zero
  alpha included. A size mismatch fails with both sizes; a sample mismatch fails with the maximum and mean delta and
  the first differing pixel and channel.
- `refuse` rows pass when the decode throws a `FileFormatException` subclass other than `CodecFaultException`
  (`CodecFaultException` wraps a crash such as `IndexOutOfRangeException`, which R2 forbids). A successful decode or
  any other exception fails, quoting libpng's message.
- `pending` rows run the same check. Only a disagreement with the reference becomes a skip naming the register row:
  a size or sample mismatch, a typed refusal (a `FileFormatException` subclass other than `CodecFaultException`) where
  libpng decoded, or a decode where libpng refused. `CodecFaultException` and any exception that is not a
  `FileFormatException` still fail, so a crash regression in a pending case shows on every push. A pass fails with
  "<case> now matches the reference: remove its pending mark and close <row>".

`ConformanceManifestTests` (no LFS needed, so it runs on every push): every manifest parses at schema 1; case ids are
unique; every `input` and `reference` file exists (pointer or real); every `decode` row has a reference and every
`refuse` row has none; `toleranceId` has a row at depth 16 in `tolerances.json`; `register.json` holds
`conformance.<format>`; every `pending` value is `<path>#<row>` naming an existing file under `docs/dforge/registers`,
found from the repository root (three directories above `VerificationAssets.LocateRoot()`), which a register file
reaches on the pool only when it was committed with `git add -f`.

`tolerances.json` gains `{ "id": "conformance/png", "depth": 16, "basis": "native", "maxPerChannelDelta": 0,
"meanDelta": 0 }`; `ReferenceBasis` gains `Native`. PNG is lossless, so the bar is bit-exact (R5).

### 3.7 LFS on the pool

`portable-tests.yml`'s pool job, after checkout (still `lfs: false`):

- Tool check for git-lfs with the same `sudo` rule and error as §3.4.
- `git lfs install --local`, `git config lfs.storage "${DARKRAISE_LFS_CACHE:-$HOME/.cache/darkraise-framework-lfs}"`,
  then `git lfs pull --include "$(python3 tools/lfs-include.py --gate commit)"`. `tools/lfs-include.py` prints the
  comma-joined path globs, prefixed with `tests/assets/verification/`, of every `register.json` asset with storage
  `lfs` and the given gates (`--gate` repeatable, `--all` for every LFS asset). An empty list skips the pull, since
  `git lfs pull --include ""` would fetch everything. The step logs how many objects it downloaded. The commit gate
  also selects `corpus.dfp-premove` (about 5.5 MB, read only by the Win32UI suite); it is fetched once per host cache
  and accepted rather than adding a second filter.
- The test step sets `DARKRAISE_CONFORMANCE_GATES=commit`. The push run still excludes `Category=Corpus` and
  `Category=Timing`.
- The hosted macOS leg gets the same steps (git-lfs is on GitHub's macOS image); it runs only when billing allows.
  The Windows leg already checks out all LFS and leaves the variable unset, so it runs every conformance row.

### 3.8 Triage of the existing corpora

`ci.yml` gains a `corpus` input (boolean, default false), passed to `portable-tests.yml`. With it, the pool job
fetches every LFS object (`--all`), runs the suite with `DARKRAISE_CONFORMANCE_GATES=commit,nightly,milestone`, and
runs a second test step over `Category=Corpus` only (`--filter-trait Category=Corpus --filter-not-trait
Category=Timing`, `--minimum-expected-tests 1`, since the 4000 floor of the main step would fail a corpus-only run on
its count), reported as its own suite (`corpus`) in the Summary. The plan
dispatches it once. Each failing class becomes an open row of this spec's register with the run id; codec register
row #7 (`RawReopenTests`) is closed or updated from that run. Win32UI corpus classes (`PreMoveDfpTests`) stay on the
Windows leg.

### 3.9 Documentation

- `tests/assets/verification/conformance/README.md`: the layout, the manifest fields, the canonical form, the gate
  variable, `pending`, and the steps to add a format (source.json, reference tool, register asset, tolerance row,
  dispatch `ci.yml -f references=<format>`, download, commit).
- `CLAUDE.md`'s test-traits line names `Category=Conformance` and `DARKRAISE_CONFORMANCE_GATES`, and its CI section
  says the pool fetches commit-gate LFS objects into the host cache.

## Acceptance

A1. [test, high] The conformance theory has one row `png/<id>` per PngSuite file (176), and a pool run of a `feat/**` push with gate `commit` reports each as passed or skipped as pending, with none failed.
A2. [test, high] A `decode` row passes only when the registry's decode, converted to RGBA 16-bit, equals libpng's reference in every sample, colour under zero alpha included (tolerance row `conformance/png`, depth 16, basis `native`, max delta 0).
A3. [test, neg, high] A `refuse` row fails when the decode succeeds or throws anything other than a `FileFormatException` subclass, and also fails on `CodecFaultException`.
A4. [test, neg, high] With `DARKRAISE_CONFORMANCE_GATES` set, a row of a listed gate whose input or reference is an LFS pointer fails, naming the file; it is never skipped.
A5. [test, high] With `DARKRAISE_CONFORMANCE_GATES` unset, a row whose files are LFS pointers is skipped with "LFS object not fetched: <file>", so a checkout without LFS runs the theory without failures.
A6. [test, neg, high] A `pending` row that matches its reference fails with a message to remove the mark and close the named register row; a `pending` row that disagrees with the reference (mismatch, or typed refusal against libpng's decode, or decode against libpng's refusal) is skipped naming that row; a `pending` row that throws `CodecFaultException` or a non-`FileFormatException` fails.
A7. [test, high] `ConformanceManifestTests` fails when a manifest is not schema 1, repeats a case id, names a missing file, has a `decode` row without a reference or a `refuse` row with one, names a tolerance id with no depth-16 row, lacks its `register.json` asset, or has a `pending` value that is not `<path>#<row>` naming an existing file under `docs/dforge/registers`.
A8. [test, high] `PamFile` reads a `P7` `RGB_ALPHA` `MAXVAL 65535` file into 4-channel 16-bit samples, big-endian, and refuses any other depth, maxval or tuple type with a message naming the field.
A9. [test, neg, high] `generate.py` refuses an archive whose SHA-256 differs from `source.json` and leaves the output directory empty.
A10. [test, high] With a stub reference tool, `generate.py` writes a manifest with cases sorted by id, each input's `sha256`, `decode` for exit 0 and `refuse` for exit 2, the reference's library, version, compiler and OS, and every `pending` mark of the `--carry-from` manifest; it aborts with the case, status and stderr on any other exit status and writes nothing; `--verify` exits non-zero listing each strict difference and only notes a `referenceMessage` or `reference`-block difference.
A11. [test, high] `tools/lfs-include.py --gate commit` prints exactly the `tests/assets/verification/`-prefixed globs of the `register.json` assets with storage `lfs` and gate `commit`; `--all` prints every LFS asset's.
A12. [test, neg, high] The workflow tests assert that the push-triggered portable job still excludes `Category=Corpus` and `Category=Timing`, sets `DARKRAISE_CONFORMANCE_GATES=commit`, that the `references` job runs only on the pool and only from a dispatch with `references` set, that the portable workflow is skipped in such a dispatch, and that the concurrency group includes both dispatch inputs.
A13. [demo, high] `ci.yml` dispatched on the feature branch with `references=png` generates twice identically, uploads artifact `conformance-png` holding 176 cases, a reference per `decode` case and a manifest naming libpng's version; dispatched with `references=png:verify` after the commit, its `--verify` step passes.
A14. [demo, high] On a pool host lacking git-lfs (or, for the generator, cc or libpng headers) without passwordless `sudo`, the job fails at its tool check with an `::error::` naming the tool and "install it there once".
A15. [demo, medium] A second pool run on the same host logs zero LFS objects downloaded for the commit gate. Q: do the ghr runners keep `$HOME` between jobs (persistent, not ephemeral), or should the cache path be a host directory you provision and name in `DARKRAISE_LFS_CACHE`?
A16. [demo, high] `ci.yml` dispatched with `corpus=true` runs every portable `Category=Corpus` test with all LFS objects fetched, reports `corpus` as its own suite in the Summary, every failing class becomes an open row of this spec's register with the run id, and codec register row #7 is closed or updated from that run.
A17. [test, neg, high] No project references libpng or any native library; `CorePortabilityTests` and `CodecModuleBoundaryTests` still pass.
A18. [demo, high] `conformance/README.md` gives the steps to add a format; `CLAUDE.md` names `Category=Conformance`, `DARKRAISE_CONFORMANCE_GATES` and the pool's commit-gate LFS fetch; `THIRD-PARTY-NOTICES.md` carries PngSuite's notice and `source.json` names its origin, version, URL, SHA-256 and licence.

## Riskiest assumption

The ghr pool can run the LFS and generator steps: its hosts have, or let a job install, git-lfs, a C compiler and
libpng's headers; GitHub accepts LFS uploads for this repository while the account's billing fails; and a dispatch of
`ci.yml --ref feat/conformance-corpora -f references=png` is accepted with an input that only the branch's copy of
`ci.yml` declares.

Evidence: LFS downloads work (batch API 200 and a matching SHA-256 for `lfs-smoke.bin`, 2026-11-27); `origin/master`'s
`ci.yml` declares `workflow_dispatch` (2026-11-27). The tools on the pool, LFS uploads and the branch-only input are
unverified — the plan's first task verifies them: it adds the tool checks and the `references` input on
`feat/conformance-corpora` and dispatches the input there, and it commits one LFS object (a single PngSuite case) on a
throwaway branch `feat/lfs-upload-probe` cut from it, pushes that branch, and deletes it locally and on the remote
afterwards. A refused upload makes git-lfs's pre-push hook abort the whole push, so the probe never sits on the plan's
branch; `lfs.allowincompletepush` is not set, and the session reports the hook's error text verbatim. A miss comes to
the owner before anything else is built: a missing tool is a one-time host install; a refused upload or dispatch
reopens Decision 2.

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
