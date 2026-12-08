# Simple Formats (BMP, ICO, TGA, PNM, QOI) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Extend `BmpCodec` and add `IcoCodec`, `CurCodec`, `TgaCodec`, `PnmCodec` and `QoiCodec` to the portable core: decode with recover-and-warn against per-format reference decoders, encode with the full options of spec Decision 5, and the programme duties (ten conformance corpora and two suites, five fuzz targets, eight bench rows, NativeAOT checks, documentation, notices).

**Architecture:** Reference tools and corpora first, before any decoder C#: five small C tools built from pinned sources (libnsbmp, libpng, stb_image, Netpbm, `qoi.h`) record their answer to every row of the spec's lists B, I, T, N and Q, deterministic Python writers generate the decode corpora, and the run stops for the owner's ruling on the BMP outcomes that change. Each decoder then streams bands of at most 256 rows from pooled buffers under `DecodeLimits`, with one shared recovery rule; ICO reuses BMP's row decoders and `PngCodec` through an internal slice view. The encoders share one palette entry point over the GIF quantizers, and their outputs are pinned by SHA-256 in encode corpora checked against the same references.

**Tech Stack:** .NET 10 BCL (core `Darkraise`, no native import), xUnit v3 on Microsoft Testing Platform, Python 3 tools with `unittest`, C reference tools built with a direct `cc`, GitHub Actions on hosted runners, Git LFS, SharpFuzz/libFuzzer.

**Spec:** docs/dforge/specs/2026-12-07-simple-formats-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 8, with risk-3 tasks (the five decoders of untrusted input and the fuzz targets)

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted Linux (ubuntu-24.04), Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none

**Plan review:** 2026-12-07 — dforge:judge-opus — executability 14 / coherence 17 / coverage 16 / assumptions 16 (round 2)

## Global Constraints

- Core (`Darkraise`) references only the .NET BCL and has no native import (`CorePortabilityTests`); the change adds no project under `src/` (gate 2: `tools/gates/src-projects.txt` unchanged). The encode host has no `.csproj` of its own: `generate.py`'s `encode_host()` writes one into its work directory, as for `gif-encode-host`.
- `Darkraise.csproj` keeps `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`; the core builds with zero warnings (`tools/warnings.sh core` adds none). Every new public type and member carries XML documentation (CS1591 is an error under `src/Darkraise/Imaging`).
- No decoder C# is written before Task 6's stop is answered. Tasks 1 to 6 touch only `tools/`, `tests/assets/verification/`, conformance test support under `tests/Darkraise.Imaging.Testing/` and its tests under `tests/Darkraise.Tests/Imaging/Conformance/`, `.gitignore`, the register and Task 6's probe `BmpOutcomeProbe.cs`, which decodes nothing new and which Task 10 deletes.
- The references decide the edge cases (spec Decision 12). Each decoder implements the record `tools/conformance/simple_lists.json` holds for lists B, I, T, N and Q as written, so every corpus compares at zero tolerance (`tolerances.json` rows `conformance/bmp`, `ico`, `tga`, `pnm`, `qoi`: depth 16, `maxPerChannelDelta` 0, `meanDelta` 0). Decided differences from a reference (list T (b)'s attributes type; a damaged case the reference decodes to other pixels than the recovery rule) go to `source.json` `excluded` with a reason, a hand-computed test and a register row. No `pending` mark remains in a decode corpus after its decoder's task, nor in an encode corpus after Task 25 (gate 3). A case that fails once its mark is removed is a decoder defect to fix; only a damaged case the reference decodes differently may move to `excluded`, and a failing undamaged case is never excluded.
- Recovery (spec Decision 4, §3): pixels decoded before the damage are kept, every later sample is zero, one warning is added and the decode succeeds; a pixel not wholly present in the input counts as after the damage, unless the format's list record says otherwise; a cut header, directory or palette, a zero or negative size and a header field outside its format's values are `MalformedFileException`. Malformed input fails only with `MalformedFileException`, `UnsupportedFormatException` or `ImageLimitExceededException`. A truncated or corrupt PNG payload is refused or dropped as `PngCodec` refuses it (spec Decision 15).
- Untrusted input (spec §4): every declared size goes through `DecodeLimits.CheckImage` before a buffer is sized from it; delivered pixel bytes are charged against `MaxDecompressedBytes` before decoding; every buffer comes from `CodecBuffers`; no decoder holds a whole decoded image; bands are at most 256 rows; the token is checked once per band and at least once per 1 MiB of input in any loop that can consume input without finishing a row.
- These files stay unchanged: `src/Darkraise/Imaging/Codecs/IImageCodec.cs`, `ImageInfo.cs`, `DecodeLimits.cs`, `DecodeLimitsExtensions.cs`, `CodecBuffers.cs`, everything under `Codecs/Png/`, `Codecs/Jpeg/` and `Codecs/WebP/`, `src/Darkraise/IO/` and `KnownSignatures.cs`. `Codecs/Gif/` changes only in Task 18 (the enum rename, GIF output bytes identical). Before changing any other file a fuzz target lists in its `SourcePaths`, a task runs `rg -l '<file name>' tests/Darkraise.Imaging.Testing/Fuzzing` and records each listing target in the note of register row 6 (`bash <plugin-root>/scripts/register set docs/dforge/registers/2026-12-07-simple-formats.md 6 planned --note "campaign owed: <target>"`, keeping the targets already noted); Task 30 runs one campaign for each. No task changes `FuzzTarget.cs`, `FuzzOracle.cs`, `FuzzVerdict.cs` or `ContractSink.cs`, which every target lists.
- Ported code: only `src/Darkraise/Imaging/Codecs/Qoi/QoiCodec.cs` is a port (`qoi.h`, MIT). It opens with the origin header of `PortedFileHeaderTests` (`// Origin:`, `// Version: <commit>, ported to C#.`, `// Licence: MIT (THIRD-PARTY-NOTICES.md).`, the owner attestation line) and joins its `Ported` table. BMP, ICO, TGA and PNM are written from their specifications; no line is copied from libnsbmp, stb_image or Netpbm.
- Builds and filtered test runs on the dev host run under the memory cap: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- <command>` with `-m:2` for raw `dotnet` calls and an explicit timeout, then `dotnet build-server shutdown` (`tools/test.sh` and `tools/build.sh` shut it down themselves). Never run two core suites at once (earlyoom kills them with exit 143). `/tmp` is a small shared tmpfs: export `TMPDIR=$HOME/.cache/darkraise-tmp` (created first) for `generate.py`, NativeAOT publishes and fuzz runs. A killed `ilc` leaves a partial `.o` under `obj/.../native/`: delete it before the next publish. Every Run line of this plan assumes three shell variables: `CAP="systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% --"`, `export TMPDIR=$HOME/.cache/darkraise-tmp` and `export SIMPLE_TOOLS_DIR=$TMPDIR/simple-tools` (the directory holding links to the five reference tools Task 1 builds; a tool test skips without it, and a task whose Run line names it must not report a skipped tool test as a pass).
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Unit tests live in `tests/Darkraise.Tests/Imaging/Codecs/<Bmp|Ico|Tga|Pnm|Qoi>/` (namespace `Darkraise.Imaging.Tests.Codecs.<Format>`), on hand-built files from one builder per format. Acceptance statements map to `tests/Darkraise.Tests/Imaging/simple-formats.acceptance.cs` (Task 7 creates it; Contracts names the filling task of each).
- No test outside the imaging folders is edited (Data, Testing, DontStarve, Git tests stay as they are); a failure there is a finding for the owner. Exceptions the spec names: `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs`, `ModuleGuardTests.cs`, `aot-matrix.acceptance.cs`, `AotWorkflowTests.cs`, `tests/Darkraise.AotTests/Modules/CodecChecks.cs` and `tests/Darkraise.Tests/Benchmarks/` (Tasks 12, 14, 15, 16, 17, 27 and 28).
- Commits stay local. The branch `feat/simple-formats` is pushed with `ALLOW_PUSH=1 git push -u origin feat/simple-formats` only in Task 30 (the owner chose no early CI run), and again there only to answer a failed dispatch; `master` and tags are never pushed. Commit messages are `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no AI attribution. `docs/dforge` is git-ignored: stage files there with `git add -f`. `.superpowers/` is an untracked carried path: stage files by name, never `git add -A`.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

**Acceptance file:** `tests/Darkraise.Tests/Imaging/simple-formats.acceptance.cs`, class `SimpleFormatsAcceptanceTests` in namespace `Darkraise.Imaging.Tests`, one `[Fact]` per statement named `A<n>_<short>`, each calling the tests that prove it; until its filling task lands a fact carries `Skip = "Task <N>"`. Filling tasks: A4 → Task 11; A5 → Task 10 (decode half) and Task 20 (encode half); A6, A7, A14, A37, A38 → Task 13; A8 → Task 14; A9 → Task 15; A10, A33 → Task 16; A1, A3, A11, A12, A13, A17, A24, A31, A35 → Task 17; A16 → Task 17 (corpus half) and Task 26 (seed half); A18 → Task 20; A19 → Task 21; A20 → Task 22 (TGA half) and Task 23 (PNM half); A27 → Task 22; A15, A21, A22, A23, A34, A36 → Task 25; A25 → Task 26 (local half) and Task 30 (ledger half); A26 → Task 27; A28 → Task 28; A29, A30 → Task 29; A2, A32 → Task 30. A statement several tasks fill is skipped with its last task's number until that task; Task 30's dispatches are the CI half of A1, A21, A22, A26 and A28.

**Tools (`tools/conformance/`):**
- Reference tools, one C file each, built by `generate.py` recipes with a direct `cc -O2` from sources pinned under `sources` of each corpus's `source.json` (`name`, `kind`, `url`, `mirror`, `sha256`, `size`, `version`, `origin`, `licence`): `bmp_reference.c` (libnsbmp; `bmp_reference <in.bmp> <out.pam>`), `ico_reference.c` (libnsbmp's icon reader for BMP entries, libpng on the extracted payload for PNG entries; `ico_reference <in> <out-prefix>` writes `<prefix>-<k>.pam` in directory order and prints one line per entry: index, width, height, bits, `png|bmp`, hotspot), `tga_reference.c` (stb_image), `pnm_reference.c` (libnetpbm, and `pfmtopam`'s reader if PFM needs it; scales each sample to the delivered depth with spec §3's formula before writing; PFM writes raw little-endian float rows, top-down, to `<out>.f32`; when only `pfmtopam` reads PFM, `pnm_reference` exits 3 on a PFM and the PFM cases take `oracle: "generator"` with `oracleCheck: "pfmtopam"`), `qoi_reference.c` (`qoi.h`; `--encode <in.pam> <channels> <out.qoi>` too, for A21). Every tool writes the canonical `rgba16` PAM, exits 0 on a decode, 3 on a refusal with the library's message on stderr, 2 on usage.
- `FORMATS` rows in `generate.py`: `bmp`, `ico`, `tga`, `pnm`, `qoi` (`kind: decode`), `bmp-suite`, `qoi-suite` (`suite`), `bmp-encode`, `ico-encode`, `tga-encode`, `pnm-encode`, `qoi-encode` (`kind: encode`, host `simple-encode-host`); build recipes `libnsbmp`, `libnsbmp-libpng`, `stb`, `netpbm`, `qoi`.
- Generators `bmp_generate.py`, `ico_generate.py`, `tga_generate.py`, `pnm_generate.py`, `qoi_generate.py`: `--out <dir> [--probes]`, deterministic, independent of the C# encoders; each writes `<id>.<ext>`, `cases.json` (id, `groups` (a list: a case belongs to every group it exercises), `pixelFormat`, `warnings`, `outcome`, for icons `frameSizes`) and, for every undamaged case, the pixels it wrote as `expected/<id>[-<k>].pam` (PFM: `.f32`).
- `tools/conformance/simple_lists.json`: one object per row of lists B (a)-(k), I (a)-(h), T (a)-(h), N (a)-(e), Q (a)-(c): `{list, row, expected, reference, quote, verdict}`, `verdict` one of `as expected`, `gap` (the reference refuses the input), `excluded` (a decided difference), `owner`. Restated in `tests/assets/verification/conformance/README.md` under `### Simple formats: lists B, I, T, N and Q`.
- `tools/conformance/bmp_outcome_changes.json`: one object per `BmpCodecTests` row and `BmpWicParityTests` variant whose expected outcome changes: `{test, variant, today, new, listRow, libnsbmp, ruling}`; `ruling` is `null` until the owner answers Task 6's stop, then `new` or `keep`; `libnsbmp` is `agrees`, `differs` or `refuses`. `bmp_outcome_probe.py` (`--out <dir>`, a `TABLE` of the changed rows) writes the probe files and the list.
- Manifest fields added to a case (`tests/assets/verification/conformance/<fmt>/manifest.json`): `groups` (the list of `cases.json`; an `excluded` entry of `source.json` carries `groups` too), `pending` (a register reference, the only form `ConformanceManifestCheck` accepts: `docs/dforge/registers/2026-12-07-simple-formats.md#<row>`, row 1 for `bmp`, `bmp-suite` and `bmp-encode`, 2 for `ico` and `ico-encode`, 3 for `tga` and `tga-encode`, 4 for `pnm` and `pnm-encode`, 5 for `qoi`, `qoi-suite` and `qoi-encode`; the decoder's task removes a decode corpus's marks: Task 11 for `bmp` and `bmp-suite`, 13 for `ico`, 14 for `tga`, 15 for `pnm`, 16 for `qoi` and `qoi-suite`; Task 25 writes the encode corpora without marks), `pixelFormat` (the name the decoder must report: a static member of `PixelFormat`, or `GrayFloat32` or `RgbFloat32`), `frameSizes` (`[[w,h],…]` in frame order, icons), `oracle` (`"generator"`, plus `oracleCheck` naming a second decoder, for a reference gap), and a `reference` ending `.f32` with `width`, `height`, `channels` for PFM. `source.json` gains `generatorOracle` (`[{id, refusal, crossCheck, register}]`) and, only when the owner answered a stop about generator-only cases, `generatorOracleRuling` (a string: the owner's answer, with its date); `excluded` keeps its meaning.
- Encode: `tools/conformance/simple-encode-host/Program.cs` (`<format> <cases.json> <out-dir>`; Task 27 adds `benchmark <png-dir> <out-dir>`), `conformance/<fmt>-encode/encode.json` (at most 300 cases and 2 MiB each).
- Corpus rules (`generate.py`'s `generate_simple`, Tasks 3 and 4). List records: for each list row, read the reference's source in the unpacked pin, write the row's object (`expected`: the spec's answer, §3; `reference`: what the reference does; `quote`: file, function and the lines that decide it), then run a probe file through the reference tool (`--probes` writes them) and confirm the quote. `verdict` is `as expected`, `gap` when the reference refuses an undamaged input, `excluded` for a damaged case the reference decodes to other pixels than the recovery rule or a difference the spec already decided; a row the reference decodes to a different answer than `expected` on an undamaged input stops the run: `scripts/auto-run stop --reason "simple formats Task <n>: list <L> (<row>): <reference> gives <answer>, the spec expects <answer>"`. Referencing: `generate.py <fmt> <dir>` runs the generator, references every case, and stops unless the reference's pixels equal `expected/` for every undamaged case it decodes; an undamaged case it refuses stays with `oracle: "generator"`, an `oracleCheck` where a second decoder checked it, and a `generatorOracle` entry; a damaged case it decodes differently goes to `excluded`; one register row is added per reference gap and per excluded difference, not per case (`bash <plugin-root>/scripts/register add docs/dforge/registers/2026-12-07-simple-formats.md "<gap>: <reference> refuses it; the corpus keeps the generator's pixels" --assigned docs/dforge/plans/2026-12-07-simple-formats.md --acceptance "<the statement>'s hand-computed test" --state planned`), its number written into each entry's `register` field; the manifest is written with `pending` marks, `pixelFormat`, `groups`, `warnings`, `frameSizes` and `refuse` outcomes, and the run fails over `byteCap`. When `SimpleManifestGuardTests.Generator_only_cases_are_bounded` fails, no task adds a ruling itself: `scripts/auto-run stop --reason "simple formats Task <n>: <format>: <k> of <total> cases, groups <list>, are vouched for by the generator alone (spec §6)"`.
- Corpus groups (`SimpleCorpus.Groups`; every group has a manifest case, or for a `warn-` group an `excluded` entry, that lists it). `bmp`: `h12 h16 h40 h52 h56 h64 h108 h124 d1 d2 d4 d8 d16 d24 d32 rgb rle4 rle8 rle24 bitfields alphabitfields png jpeg topdown bottomup icc size-1x1 size-odd list-b-a list-b-b list-b-c list-b-d list-b-e list-b-f list-b-g list-b-h list-b-j list-b-k warn-truncated warn-corrupt-rle refuse`. `ico`: `ico cur bmp-d1 bmp-d4 bmp-d8 bmp-d24 bmp-d32 png set-16-32-48-256 list-i-a list-i-b list-i-c list-i-d list-i-e list-i-f list-i-g list-i-h warn-truncated warn-corrupt-entry refuse`. `tga`: `type1 type2 type3 type9 type10 type11 d8 d15 d16 d24 d32 map15 map16 map24 map32 origin-bl origin-br origin-tl origin-tr list-t-a list-t-b list-t-c list-t-d list-t-e list-t-f list-t-g list-t-h warn-truncated warn-corrupt-rle refuse`. `pnm`: `p1 p2 p3 p4 p5 p6 p7 pf-color pf-gray maxval-1 maxval-15 maxval-255 maxval-1023 maxval-65535 pam-d1 pam-d2 pam-d3 pam-d4 list-n-a list-n-b list-n-c list-n-d list-n-e warn-truncated warn-corrupt-sample refuse`. `qoi`: `rgb rgba op-rgb op-rgba op-index op-diff op-luma op-run list-q-a list-q-b list-q-c warn-truncated refuse`.

**Test support (`tests/Darkraise.Imaging.Testing/`):** `FloatRowsFile` (`public static float[] Read(string path, int width, int height, int channels)`); `RecordingByteSource` (`public sealed class RecordingByteSource(IByteSource inner) : IByteSource` with `IReadOnlyList<(long Offset, int Count)> Reads`); `ConformanceRunner` checks `pixelFormat` and `frameSizes` and reads `.f32` references; `SimpleCorpus` (`Formats`, `Groups(format)`, and loaders of a corpus's manifest and `source.json`; Task 3); `SimpleEncodeCorpus` (the encode corpora's loader; Task 25). In `tests/Darkraise.Tests/Imaging/`: the guard class `Conformance/SimpleManifestGuardTests.cs` (Task 3), one file builder per format `Codecs/Ico/IcoFiles.cs`, `Codecs/Tga/TgaFiles.cs`, `Codecs/Pnm/PnmFiles.cs`, `Codecs/Qoi/QoiFiles.cs` beside BMP's existing one, and the inventory `simple-formats.inventory.md` (Task 7).

**Public API (`Darkraise.Imaging.Codecs.{Bmp,Ico,Tga,Pnm,Qoi}`, spec §2):** the six codecs with the ids, extensions and MIME types of spec §2's table; `Capabilities` = `Decode` from each decoder task (`| MultiFrameDecode` for `IcoCodec`, `CurCodec`), `| Encode` (`| MultiFrameEncode` for icons) from each encoder task. Options records `BmpEncoderOptions` (`Depth`: `BmpDepth`, `Rle`, `Quantizer`, `Dither`), `IcoEncoderOptions` (`Depth`: `IconDepth`, `PngThreshold`: `int?`, `Quantizer`, `Dither`), `CurEncoderOptions` (adds `Hotspots`), `TgaEncoderOptions` (`Kind`: `TgaKind`, `Rle`, `BottomUp`, `Quantizer`, `Dither`), `PnmEncoderOptions` (`Format`: `PnmFormat`, `Plain`), `QoiEncoderOptions` (`LinearColorspace`), with the enum members and defaults of spec §2. `IconDirectory.Read(IByteSource, DecodeLimits, CancellationToken)` with `IsCursor` and `Entries` (`IconEntry`: `Width`, `Height`, `BitsPerPixel`, `IsPng`, `Hotspot`, `Frame`). `PaletteQuantizer { MedianCut = 0, Wu = 1 }` and `PaletteDither { None = 0, FloydSteinberg = 1, Ordered = 2 }` in `Darkraise.Imaging.Codecs` replace `GifQuantizerKind` and `GifDither` (Task 18).

**Warning codes (`DecodeWarning.Code`):** `bmp.truncated`, `bmp.corrupt-rle`, `ico.truncated`, `ico.corrupt-entry`, `tga.truncated`, `tga.corrupt-rle`, `pnm.truncated`, `pnm.corrupt-sample`, `qoi.truncated`; each message names the byte offset of the damage (`at byte <offset>`) and, for an icon, `entry <index>`. Structural (also from `Identify`): `bmp.truncated` and `tga.truncated` of an uncompressed file, `pnm.truncated` of a raw PNM or PFM, both icon codes.

**Internal units (`src/Darkraise/Imaging/Codecs/`):**
- `SliceSource` — `internal sealed class SliceSource(IByteSource inner, long offset, long length) : IByteSource` (`Length`, `ReadAt` clipped to the range) (Task 11).
- `CodecCheckpoints` — `internal static class` with `[ThreadStatic] internal static Action<string, long>? Hook`, called after every cancellation check with a checkpoint id and a position (for a `*.band` or `*.encode-band` id, the band's first row; for `ico.entry`, the entry's index; for every other id, the count of bytes that loop has consumed since it started, never the file offset: the first byte of the pixel, token or chunk data, or for `bmp.rle-band` the start of that band's walk. Such a loop makes no check at position 0, remembers the position of its own last check (0 at the start, never reset by a band check or by another id) and checks at the first boundary whose position is at least 1,048,576 more than that; a boundary is the end of a command (`bmp.rle-scan`, `bmp.rle-band`), a packet (`tga.rle-scan`) or a chunk (`qoi.run`), and for `pnm.token` every byte the tokenizer consumes, whitespace and comments included): `bmp.band`, `bmp.rle-scan`, `bmp.rle-band`, `ico.entry`, `tga.band`, `tga.rle-scan`, `pnm.header`, `pnm.band`, `pnm.token`, `qoi.band`, `qoi.run`, `<fmt>.encode-band` (Task 9 creates it).
- BMP (`Codecs/Bmp/`): `BmpHeaderReader` (`internal static BmpHeader Parse(ReadOnlySpan<byte> file, long sourceLength, DecodeLimits limits)`), `BmpRows` (`internal static` row decoders `DecodeRow(ReadOnlySpan<byte> row, Span<byte> bgra, in BmpHeader header)` that `IconFile` reuses), `BmpRle` (RLE4, RLE8, RLE24 with the band-start pass), `BmpEncoder`.
- ICO (`Codecs/Ico/`): `IconFile` (`internal static IconFile Read(IByteSource, DecodeLimits, CancellationToken)`: entries in file order, kept entries with frame indices best first, structural warnings; `internal static void Write(...)`), shared by `IcoCodec`, `CurCodec` and `IconDirectory`.
- `PaletteReducer` (`Codecs/PaletteReducer.cs`, Task 19): `internal static PaletteResult Reduce(ReadOnlySpan<uint> rgb, int width, int height, int maxColors, PaletteQuantizer quantizer, PaletteDither dither, CancellationToken cancellationToken)`; `internal sealed record PaletteResult(byte[] Palette, int Count, byte[] Indices, bool Exact)` (`Palette` is red, green, blue per entry; exact palette in order of first appearance when the colours fit; no transparent slot).

**Fuzz, bench, AOT:**
- Fuzz (Task 26): targets `bmp-decode`, `ico-decode`, `tga-decode`, `pnm-decode`, `qoi-decode` (`<Fmt>DecodeTarget.Target`, each with `internal static Action<string, int>? RunHook`, called with `("decode", 0)`, or for `ico-decode` `("frames", -1)`, `("frame", k)` or `("region", k)`, and `internal static FuzzTarget TargetFor(Func<IImageCodec>)`), stores `tests/assets/verification/fuzz/<id>/`, assets `fuzz.<id>`; only `ico-decode` reads a selector byte.
- Bench (Task 27): rows `bmp.decode`, `bmp.encode`, `tga.decode`, `tga.encode`, `pnm.decode`, `pnm.encode`, `qoi.decode`, `qoi.encode` (natives key `simple`, wrapper `tools/benchmarks/simple_bench.c`, corpus `benchmark.simple` built by `tools/benchmarks/simple_corpus.py`); each row selects its format's files from the corpus by content; `qoi.encode` carries the option `"checksum": "bytes"`.
- AOT: `--minimum-expected-checks` rises with each decoder task, because `ModuleGuardTests` fails as soon as a codec folder or a concrete codec has no check: 112 (Task 12), 113 (Task 14), 114 (Task 15), 115 (Task 16), 116 (Task 28). Final checks: `("Imaging/Codecs/Bmp", "BMP variants decode and round-trip")`, `("Imaging/Codecs/Ico", "icons decode and round-trip")`, `("Imaging/Codecs/Tga", "TGA variants decode and round-trip")`, `("Imaging/Codecs/Pnm", "PNM variants decode and round-trip")`, `("Imaging/Codecs/Qoi", "QOI decodes and round-trips")`. The guard steps of a decoder task that adds a codec: add the codec type to `CodecChecks.Codecs`, register one check for its module, add the module to `CheckRegistryTests.RequiredModules`, and raise `--minimum-expected-checks` at its four places (`portable-tests.yml` twice, `ci.yml` twice, which `AotWorkflowTests` holds to `CheckRegistry.All.Count`; also a literal in `tools/tests/test_workflows.py` or `aot-matrix.acceptance.cs` where one names the count).

## Assumptions (evidence)

- The riskiest assumption (the per-format references can serve as oracles) — unverified — Task 1 builds each tool from its pin and Tasks 3 and 4 record every list row from the reference's source and from probes; a row decoded to a different answer, a corpus more than a quarter generator-only, or a manifest group only the generator vouches for stops the run for the owner.
- libnsbmp 0.1.7 (MIT), bmpsuite 2.8 (public-domain images) and `qoi.h` (MIT) exist as the spec says (web search 2026-12-07); the URL of the QOI reference images, and whether libnsbmp reads PNG icon entries and type-2 cursors, whether libnetpbm or `pfmtopam` reads PFM, and stb_image's 5-bit widening are unverified — Tasks 1, 3, 4 and 5 verify them.
- `generate.py` registers a format through `FORMATS`, `BUILD_ONLY_RECIPES`, `compile_tool`, the `--tools` branch and the dispatch chain of `generate()`; an encode corpus also through `ENCODE_CASE_CAPS` and `encode_host()` (read 2026-12-07, facts file §1).
- `ConformanceTests.Cases()` picks up every directory under `conformance/` with a `manifest.json`; `conformance_pending.py` maps a directory to `src/Darkraise/Imaging/Codecs/<Folder>` by name, so the folders must be `Ico`, `Tga`, `Pnm`, `Qoi` (facts file §2).
- `BmpCodec.cs` is one file of 552 lines today with `Capabilities = Decode`; `HeadBytes = 2048`; the RLE first pass is at lines 363-372 (facts file §7).
- `GifPaletteBuilder.Build` with every pixel drawn and `needsTransparent` false reserves no slot, and `GifQuantizer.Reduce`/`GifWuQuantizer.Reduce` take `GifColorCount` spans, so `PaletteReducer` can call them from outside `Codecs/Gif/` (facts file §9; Fable ruling 21).
- 20 files mention `GifQuantizerKind` or `GifDither`: 19 under `src` and `tests` (facts file §9) and `tools/conformance/gif-encode-host/Program.cs` (plan review round 1, 2026-12-07); none is under `samples/`.
- `--minimum-expected-checks 111` appears at `portable-tests.yml:145`, `:161` and `ci.yml:619`, `:635`; `AotWorkflowTests` requires it to equal `CheckRegistry.All.Count` (facts file §5).
- A bench row receives every file of its corpus (`tools/benchmarks/run.py` `read_corpus`), and `check_encodes` requires a lossless native's encode checksum to equal its corpus's decode checksum. The eight rows therefore share `benchmark.simple` by selecting files by content, as the WebP rows do (`tests/Darkraise.Benchmarks/Rows/WebPDecodeRow.cs`, `WebPInputs.Select`), and the four formats hold the same photographs in the same order, so every decode row gives one checksum; `qoi.encode`, whose bytes spec Decision 13 compares, checksums bytes under the option `"checksum": "bytes"`, which `check_encodes` skips (read 2026-12-07).
- `tools/fuzz/run.py` holds `SELECTOR_TARGETS`; a target whose first byte is a selector is added there, and `ci.yml`'s fuzz job has per-target LFS and seed lines that `tools/tests/test_workflows.py` asserts (facts file §3).

## Task index

1. Reference pins and the five reference tools
2. Conformance runner: pixel format, frame sizes, generator oracle and float references
3. BMP and ICO generators, lists B and I, and their corpora
4. TGA, PNM and QOI generators, lists T, N and Q, and their corpora
5. The public suites bmp-suite and qoi-suite
6. The BMP outcome list and the owner's ruling
7. Acceptance file, test inventory and the recording source
8. BMP headers, depths, masks and palettes
9. BMP run-length decoding and cancellation
10. BMP recovery, warnings and the ICC profile
11. BMP nested payloads and BMP conformance
12. Icon directory walk, frame order and Identify
13. Icon entry decoding, recovery, regions and conformance
14. TGA decoder
15. PNM, PAM and PFM decoder
16. QOI decoder and its origin header
17. Default registry, detection, cross-format guards and engine open
18. Shared palette enums
19. PaletteReducer
20. BMP encoder
21. ICO and CUR encoder
22. TGA encoder
23. PNM encoder
24. QOI encoder
25. Encode host, encode corpora and encoder guards
26. Fuzz targets
27. Benchmark corpus, natives and rows
28. NativeAOT checks
29. Documentation, notices and changelog
30. CI evidence: push, references, Windows, macOS, AOT, corpus, bench and fuzz

---

### Task 1: Reference pins and the five reference tools

**Files:**
- Create: `tools/conformance/bmp_reference.c`, `ico_reference.c`, `tga_reference.c`, `pnm_reference.c`, `qoi_reference.c`
- Modify: `tools/conformance/generate.py` (`FORMATS` rows `bmp`, `ico`, `tga`, `pnm`, `qoi`; the five recipes in `BUILD_ONLY_RECIPES`, `compile_tool`, the `--tools` and `--build-only` branches)
- Create: `tests/assets/verification/conformance/bmp/source.json` (`set`, `byteCap` 2097152, `excluded` `[]`, `generatorOracle` `[]`, `sources`)
- Create: `tests/assets/verification/conformance/tga/source.json` (the same fields)
- Create: `tests/assets/verification/conformance/ico/source.json`, `tests/assets/verification/conformance/pnm/source.json`, `tests/assets/verification/conformance/qoi/source.json` (the same fields)
- Test: `tools/tests/test_simple_references.py`

**Interfaces:**
- Consumes: nothing.
- Produces: Contracts › Tools: the five reference tools, their recipes and the `sources` pins.

**Items:** 1, 2, 3, 4, 5
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_simple_references.py::RecipeTests::test_formats_registered` (unit): for `bmp`, `ico`, `tga`, `pnm`, `qoi`, asserts `generate.FORMATS[f]` has `source` `<f>_reference.c`, `tolerance` `conformance/<f>`, `kind` `decode` and `build` `libnsbmp`, `libnsbmp-libpng`, `stb`, `netpbm`, `qoi` in that order, each recipe a member of `BUILD_ONLY_RECIPES`; fails today with `KeyError: 'bmp'`.
- `...::RecipeTests::test_sources_pinned` (unit): every `sources` entry of the five `source.json` files has a non-empty `name`, `kind`, `url`, `version`, `origin` and `licence`, a 64-hex `sha256` and a `size` above 0; `bmp` and `ico` name the same libnsbmp `sha256` with a `version` of at least `0.1.7`; `tga` holds `stb_image.h` and `stb_image_write.h` with one `version` (a 40-hex commit); `qoi` holds `qoi.h` with a 40-hex `version`; `pnm` holds one Netpbm tarball; fails today because no `source.json` exists.
- `...::RecipeTests::test_tools_lines` (unit): `generate.py <f> --tools` prints `cc=gcc python3 curl git-lfs` for `bmp`, `tga`, `pnm` and `qoi`, and for `ico` the line the `png` row prints with its `pkg_config` and `apt` values (libpng comes from the system, as the PNG reference's does); fails today (exit 2, unknown format).
- `...::ToolTests::test_each_tool_decodes_a_hand_written_file` (integration, skipped unless `SIMPLE_TOOLS_DIR` is set): each tool, given a 2×1 file the test writes byte by byte (24-bit BMP; type-2 24-bit TGA with a top-left origin; `P6 2 1 255`; a QOI of two `QOI_OP_RGB` chunks and the end marker; for `ico_reference` a one-entry icon holding a 2×1 32-bit BMP entry with alpha 255) whose pixels are red then blue, exits 0 and writes a PAM with `WIDTH 2`, `HEIGHT 1`, `DEPTH 4`, `MAXVAL 65535`, `TUPLTYPE RGB_ALPHA` and the samples `(65535, 0, 0, 65535)`, `(0, 0, 65535, 65535)`; fails today because the tools do not exist.
- `...::ToolTests::test_each_tool_refuses_garbage` (integration, same skip): 64 zero bytes give exit 3, a non-empty stderr and no output file; no arguments give exit 2.
- `...::ToolTests::test_ico_reference_lists_entries` (integration, same skip): an icon of a 1×1 32-bit BMP entry followed by a 1×1 PNG entry prints exactly the lines `0 1 1 32 bmp 0 0` and `1 1 1 32 png 0 0` and writes `<prefix>-0.pam` and `<prefix>-1.pam`.
- `...::ToolTests::test_pnm_reference_scales_to_the_delivered_depth` (integration, same skip): `P2 1 1 7` with the sample 1 gives the red, green and blue samples 9252 (`(1 × 255 + 3) / 7 = 36`, then `36 × 257`; scaling straight to 16 bits would give 9362) and alpha 65535; `P2 1 1 1023` with the sample 512 gives 32800 (`(512 × 65535 + 511) / 1023`).
- `...::ToolTests::test_qoi_reference_encodes` (integration, same skip): `qoi_reference --encode <2×1 PAM> 4 <out.qoi>` exits 0, the output starts with `qoif`, and decoding it with the same tool gives the PAM back byte for byte.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_simple_references -v`
Expected: FAIL with `KeyError: 'bmp'` in `test_formats_registered`; the `ToolTests` are skipped.

- [ ] **Step 3: Implement**

1. Pin the sources. Fetch each one, record `url`, `sha256`, `size`, `version`, `origin`, `licence` (and a `mirror` where one exists) in the corpus's `source.json`: libnsbmp's NetSurf release tarball, 0.1.7 or newer, from the host and in the form of the libnsgif entry of `conformance/gif/source.json` (`bmp` and `ico`); `stb_image.h` and `stb_image_write.h` at one commit of `nothings/stb` (`tga`); `qoi.h` at one commit of `phoboslab/qoi` (`qoi`); Netpbm's release tarball (`pnm`). A pin that cannot be fetched, or a tool that cannot be built from its pin with a direct `cc`, stops the run: `scripts/auto-run stop --reason "simple formats Task 1: <source> cannot be <fetched|built>: <error>"`.
2. Write the five tools as Contracts › Tools states them: canonical `rgba16` PAM as `gif_reference.c` writes it (each 8-bit sample `v` as `v × 257`, big-endian), exit 0 on a decode, 3 on a refusal with the library's message on stderr, 2 on usage. `ico_reference` reads BMP entries with libnsbmp's icon reader and decodes each PNG entry with libpng on the extracted payload. `pnm_reference` scales each sample to the delivered depth (255 for a maxval up to 255, 65,535 above) with `(v × full + maxval / 2) / maxval` before widening.
3. PFM. Read the tarball's `lib/` for a PFM reader. If libnetpbm has one, `pnm_reference` uses it and writes `<out>.f32` (raw little-endian floats, top-down). If only `converter/other/pfmtopam.c` reads PFM, the `netpbm` recipe also builds `pfmtopam`, `pnm_reference` exits 3 on `PF` and `Pf` with the message `PFM is read by pfmtopam`, and the tools line and the `--build-only` output name both programs. Record which case holds in `source.json` `notes`; Task 4 reads it.
4. Register the formats in `generate.py`: the `FORMATS` rows, the recipes (`cc -O2` with the include paths of the unpacked source; the `netpbm` recipe writes whatever generated headers libnetpbm's sources include, such as `pm_config.h`, into its build directory), `compile_tool`, the `--tools` lines and the `--build-only` output `<tool>=<path>` per tool.

- [ ] **Step 4: Run test to verify it passes**

Run: `for f in bmp ico tga pnm qoi; do timeout 1800 python3 tools/conformance/generate.py $f --build-only || break; done`, link every printed tool into `$TMPDIR/simple-tools`, then `SIMPLE_TOOLS_DIR=$TMPDIR/simple-tools timeout 600 python3 -m unittest tools.tests.test_simple_references -v && $CAP tools/test.sh --project core --timeout 900 "ConformanceManifest"`
Expected: PASS with no skipped test in `ToolTests`; the manifest tests pass with five directories that hold only `source.json`.

- [ ] **Step 5: Commit**

```bash
git add tools/conformance tools/tests/test_simple_references.py tests/assets/verification/conformance
git commit -m "test(simple): pin and build the references"
```

### Task 2: Conformance runner: pixel format, frame sizes, generator oracle and float references

**Files:**
- Modify: `tests/Darkraise.Imaging.Testing/ConformanceRunner.cs` (manifest fields `pixelFormat`, `frameSizes`, `groups`, `oracle`, `oracleCheck`; `.f32` references)
- Modify: `tests/Darkraise.Imaging.Testing/ConformanceManifestCheck.cs` (the new fields' well-formedness, `generatorOracle`)
- Create: `tests/Darkraise.Imaging.Testing/FloatRowsFile.cs`
- Test: `tests/Darkraise.Tests/Imaging/Conformance/ConformanceRunnerTests.cs`, `ConformanceManifestTests.cs`, `FloatRowsFileTests.cs` (new)

**Interfaces:**
- Consumes: nothing.
- Produces: Contracts › Tools: the manifest fields; Contracts › Test support: `FloatRowsFile`, `ConformanceRunner`'s checks.

**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `ConformanceRunnerTests.cs::Pixel_format_is_compared` (unit): a still row with `pixelFormat: "Gray8"` against the fixture codec reporting `Rgba8` gives `Fail` whose message contains `pixel format: expected Gray8, decoded Rgba8`; the same row with `"Rgba8"` gives `Pass`; a row with no `pixelFormat` passes as today; fails today because the field is not read.
- `...::Frame_sizes_are_compared_in_order` (unit): a frames row with `frameSizes: [[2,2],[1,1]]` and a fixture that delivers a 2×2 then a 1×1 frame gives `Pass`, and `Identify`'s size must be frame 0's (2×2); with `[[1,1],[2,2]]` it gives `Fail` containing `frame 0: expected 1x1, decoded 2x2`; fails today because frames of different sizes are not supported by the row loader.
- `...::Float_reference_compares_bit_exact` (unit): a row whose `reference` is `references/x.f32` with `width` 2, `height` 1, `channels` 3 and `pixelFormat: "RgbFloat32"`, against a fixture delivering those six floats, gives `Pass`; with one float one ULP away it gives `Fail` containing `sample 0`; fails today because a `.f32` reference is read as a PAM.
- `ConformanceManifestTests.cs::Manifest_guard_catches` (unit, four added rows): `oracle` other than `generator` gives `oracle must be "generator"`; a case with `oracle: "generator"` that `source.json` `generatorOracle` does not list gives `generatorOracle does not list <id>`; a `generatorOracle` entry naming no such case gives `generatorOracle lists <id>, which is no generator-oracle case`; `pixelFormat: "Foo"` gives `pixelFormat Foo names no pixel format`; fail today because the checks do not exist.
- `FloatRowsFileTests.cs::Reads_little_endian_rows` (unit): the bytes `00 00 80 3F 00 00 00 C0` read with `(2, 1, 1)` give `[1.0f, -2.0f]`; a file of 7 bytes throws `InvalidDataException` whose message holds `7` and `8`; fails today because the type does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `$CAP tools/test.sh --project core --timeout 900 "ConformanceRunnerTests|ConformanceManifestTests|FloatRowsFileTests"`
Expected: FAIL (compile error: `FloatRowsFile` is not defined).

- [ ] **Step 3: Implement**

1. `FloatRowsFile.Read` as Contracts › Test support gives it.
2. The manifest loader reads the optional fields of Contracts › Tools. `pixelFormat` names a static member of `PixelFormat` (`Bgra8`, `Gray8`, `GrayAlpha8`, `Gray16`, `GrayAlpha16`, `Rgb8`, `Rgb16`, `Rgba8`, `Rgba16`) or `GrayFloat32` or `RgbFloat32` (`new PixelFormat(ColorModel.Gray, SampleType.Float32)` and `new PixelFormat(ColorModel.Rgb, SampleType.Float32, channelOrder: ChannelOrder.Rgb)`).
3. `Evaluate` compares the reported format with `pixelFormat` on `Identify`, `Decode` and `DecodeFrames`; with `frameSizes`, each frame's `ImageHeader.Size`, and `Identify`'s size against the first entry; a `.f32` reference is compared sample by sample through `BitConverter.SingleToInt32Bits`. Rows without the new fields behave exactly as before: the existing tests of both classes pass unchanged.
4. `ConformanceManifestCheck` gains the four checks; `generate.py`'s `--verify` treats `pixelFormat`, `frameSizes`, `groups`, `oracle` and `oracleCheck` as strict fields.

- [ ] **Step 4: Run test to verify it passes**

Run: `$CAP tools/test.sh --project core --timeout 900 "ConformanceRunnerTests|ConformanceManifestTests|FloatRowsFileTests|ConformanceTests" && timeout 300 python3 -m unittest tools.tests.test_conformance_generate -v`
Expected: PASS; the existing corpora's conformance rows still pass.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Imaging.Testing tests/Darkraise.Tests/Imaging/Conformance tools/conformance/generate.py tools/tests/test_conformance_generate.py
git commit -m "test(conformance): read format and frame sizes"
```

### Task 3: BMP and ICO generators, lists B and I, and their corpora

**Files:**
- Create: `tools/conformance/bmp_generate.py`, `tools/conformance/ico_generate.py`
- Create: `tools/conformance/simple_lists.json` (lists B and I)
- Modify: `tools/conformance/generate.py` (`generate_simple` for the `libnsbmp` and `libnsbmp-libpng` recipes)
- Create: `tests/assets/verification/conformance/bmp/manifest.json` (with `cases/` and `references/`)
- Create: `tests/assets/verification/conformance/ico/manifest.json` (with `cases/` and `references/`)
- Modify: `tests/assets/verification/conformance/bmp/source.json`, `tests/assets/verification/conformance/ico/source.json`
- Modify: `tests/assets/verification/register.json` (`conformance.bmp`, `conformance.ico`: LFS, gate `commit`), `tolerances.json` (`conformance/bmp`, `conformance/ico` at zero), `tests/assets/verification/conformance/README.md` (`### Simple formats: lists B, I, T, N and Q`, paragraphs **BMP.** and **ICO and CUR.**)
- Create: `tests/Darkraise.Imaging.Testing/SimpleCorpus.cs`, `tests/Darkraise.Tests/Imaging/Conformance/SimpleManifestGuardTests.cs`
- Test: `tools/tests/test_simple_generate.py`

**Interfaces:**
- Consumes: Contracts › Tools: `bmp_reference`, `ico_reference` (Task 1); the manifest fields (Task 2).
- Produces: Contracts › Tools: the two generators, `simple_lists.json` (lists B and I), `conformance/bmp` and `conformance/ico` with `pending` marks; Contracts › Test support: `SimpleCorpus`.

**Items:** 1, 2
**Depends on:** Task 1, Task 2
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_simple_generate.py::BmpGenerateTests::test_deterministic_and_covering` (unit): two runs of `bmp_generate.py --out` write byte-identical directories; `cases.json` holds at least one case in every group of Contracts › Corpus groups for `bmp`; every undamaged case has `expected/<id>.pam`; fails today because the script does not exist.
- `...::IcoGenerateTests::test_deterministic_and_covering` (unit): the same for `ico_generate.py` and the `ico` groups; every case carries `frameSizes` in best-first order (most pixels, then the higher bit depth, then directory order).
- `...::ListTests::test_lists_b_and_i_are_recorded` (unit): `simple_lists.json` holds exactly one object for each of B (a) to (k) and I (a) to (h), each with a non-empty `expected`, `reference` and `quote` and a `verdict` of `as expected`, `gap`, `excluded` or `owner`; no `verdict` is `owner` (a row that needs the owner stops the task before the file is committed); fails today because the file does not exist.
- `SimpleManifestGuardTests.cs::Every_group_has_a_case` (unit, theory over `SimpleCorpus.Formats` present on disk and their groups): at least one manifest case lists the group, or, for a group whose name starts `warn-`, at least one `excluded` entry of `source.json` lists it; fails today because no manifest exists.
- `...::Generator_only_cases_are_bounded` (unit, theory over the formats): the cases with `oracle: "generator"` are at most a quarter of the manifest, and every group has a case with no `oracle` field or with an `oracleCheck`, unless `source.json` holds a non-empty `generatorOracleRuling` (the owner's answer); every `generatorOracle` and `excluded` entry has a `register` number that `docs/dforge/registers/2026-12-07-simple-formats.md` lists.
- `...::Damaged_cases_decode_with_warnings` (unit, theory): every case with `warnings` has `outcome` `decode` and only codes of Contracts › Warning codes for its format.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_simple_generate -v; $CAP tools/test.sh --project core --timeout 900 "SimpleManifestGuardTests"`
Expected: FAIL (the generators and manifests do not exist).

- [ ] **Step 3: Implement**

1. Record lists B and I first. For each row read libnsbmp's source in the unpacked pin and write the row's object: `expected` (the spec's answer, §3), `reference` (what libnsbmp does), `quote` (file, function and the lines that decide it), then run a probe file through the tool (`--probes` writes them) and confirm the quote. Verdicts: `as expected`; `gap` when libnsbmp refuses an undamaged input (the likely ones: OS/2 2.x headers, RLE24, 2-bit, `BI_PNG`, `BI_JPEG`, type-2 cursors, PNG icon entries); `excluded` only for a damaged case that libnsbmp decodes to other pixels than the recovery rule. A row libnsbmp decodes to a different answer than `expected` on an undamaged input stops the run: `scripts/auto-run stop --reason "simple formats Task 3: list <B|I> (<row>): libnsbmp gives <answer>, the spec expects <answer>"`. Restate the rows in the README section.
2. `bmp_generate.py`: writers for every header size, depth, compression, origin and variant of spec §1, 1×1 and odd widths, every row of list B except (i), one damaged case per warning (`bmp.truncated` uncompressed and RLE, `bmp.corrupt-rle`), refusals (cut header, cut palette, zero size, RLE in a top-down file, each pairing of list B (j) that is malformed, Huffman 1D and a 64-bit file as `UnsupportedFormatException`), a 124-byte header with an ICC profile, and `BI_PNG` and `BI_JPEG` payloads (the PNG written by the script with `zlib`; the JPEG a committed baseline case of `conformance/jpeg/cases`, its expected pixels that corpus's reference PAM). Each case's expected pixels come from the list's `expected` answers, not from libnsbmp.
3. `ico_generate.py`: icons and cursors with BMP entries of 1, 4, 8, 24 and 32 bits and PNG entries, the 16, 32, 48 and 256-pixel set, every row of list I, hotspots, and damaged cases (an entry cut inside its rows, an entry whose header lies outside the file, a payload that is neither PNG nor a bitmap header, 1,000 entries on one PNG payload); refusals (a cut directory, no usable entry, a single truncated PNG entry).
4. `generate.py bmp|ico`: run the generator, reference every case, and stop unless the reference's pixels equal `expected/` for every undamaged case it decodes. An undamaged case it refuses stays with `oracle: "generator"`, an `oracleCheck` where a second decoder checked it (`libpng` for a PNG payload or entry, `libjpeg-turbo` for a JPEG payload), and a `generatorOracle` entry; a damaged case it decodes differently goes to `excluded`. Add one register row per reference gap and per excluded difference, not per case: `bash <plugin-root>/scripts/register add docs/dforge/registers/2026-12-07-simple-formats.md "<gap>: <reference> refuses it; the corpus keeps the generator's pixels" --assigned docs/dforge/plans/2026-12-07-simple-formats.md --acceptance "<A4|A6|A7>'s hand-computed test" --state planned`, and write the row number into each entry's `register` field. Write the manifests with `pending` marks, `pixelFormat` `Bgra8`, `groups`, `warnings`, `frameSizes` and `refuse` outcomes; fail over `byteCap`.
5. `SimpleCorpus`: the format list, each format's groups (Contracts › Corpus groups) and a loader of manifest and `source.json`. Register the two assets and tolerance rows.
6. If `Generator_only_cases_are_bounded` fails, do not add a ruling yourself: `scripts/auto-run stop --reason "simple formats Task 3: <format>: <n> of <total> cases, groups <list>, are vouched for by the generator alone (spec §6)"`.

- [ ] **Step 4: Run test to verify it passes**

Run: `for f in bmp ico; do timeout 3600 python3 tools/conformance/generate.py $f tests/assets/verification/conformance/$f || break; done; timeout 300 python3 -m unittest tools.tests.test_simple_generate -v && $CAP tools/test.sh --project core --timeout 900 "SimpleManifestGuardTests|ConformanceManifestTests|ConformanceTests"`
Expected: PASS; the conformance theory skips every `pending` case of the two corpora.

- [ ] **Step 5: Commit**

```bash
git add tools/conformance tools/tests/test_simple_generate.py tests/assets/verification tests/Darkraise.Imaging.Testing/SimpleCorpus.cs tests/Darkraise.Tests/Imaging/Conformance/SimpleManifestGuardTests.cs
git add -f docs/dforge/registers/2026-12-07-simple-formats.md
git commit -m "test(simple): generate the BMP and ICO corpora"
```

### Task 4: TGA, PNM and QOI generators, lists T, N and Q, and their corpora

**Files:**
- Create: `tools/conformance/tga_generate.py`, `pnm_generate.py`, `qoi_generate.py`
- Modify: `tools/conformance/simple_lists.json` (lists T, N and Q), `tools/conformance/generate.py` (`generate_simple` for `stb`, `netpbm`, `qoi`)
- Create: `tests/assets/verification/conformance/tga/manifest.json` (with `cases/` and `references/`)
- Create: `tests/assets/verification/conformance/pnm/manifest.json` (with `cases/` and `references/`)
- Create: `tests/assets/verification/conformance/qoi/manifest.json` (with `cases/` and `references/`)
- Modify: `tests/assets/verification/conformance/tga/source.json`, `tests/assets/verification/conformance/pnm/source.json`, `tests/assets/verification/conformance/qoi/source.json`
- Modify: `tests/assets/verification/register.json`, `tolerances.json`, `tests/assets/verification/conformance/README.md` (paragraphs **TGA.**, **PNM.**, **QOI.**), `tests/Darkraise.Imaging.Testing/SimpleCorpus.cs` (the three formats' groups)
- Test: `tools/tests/test_simple_generate.py`, `tests/Darkraise.Tests/Imaging/Conformance/SimpleManifestGuardTests.cs`

**Interfaces:**
- Consumes: Contracts › Tools: `tga_reference`, `pnm_reference`, `qoi_reference` (Task 1); `generate_simple`, `SimpleCorpus` (Task 3).
- Produces: Contracts › Tools: the three generators, lists T, N and Q, the three corpora with `pending` marks.

**Items:** 3, 4, 5
**Depends on:** Task 3
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Extend the test `tools/tests/test_simple_generate.py::ListTests::test_lists_b_and_i_are_recorded`**

- Added beside it, `...::ListTests::test_lists_t_n_and_q_are_recorded` (unit): `simple_lists.json` also holds exactly one object for each of T (a) to (h), N (a) to (e) and Q (a) to (c) with the same fields; T (b)'s `verdict` is `excluded` and T (h)'s `quote` names lines of `stb_image.h`; fails today because the rows are missing.
- `...::TgaGenerateTests`, `PnmGenerateTests`, `QoiGenerateTests::test_deterministic_and_covering` (unit): two runs of each generator write byte-identical directories; `cases.json` holds at least one case in every group of Contracts › Corpus groups for `tga`, `pnm` and `qoi`; every undamaged case has `expected/<id>.pam`; PFM cases write `expected/<id>.f32`; fail today because the scripts do not exist.
- `SimpleManifestGuardTests.cs` (the three theories of Task 3) gains the `tga`, `pnm` and `qoi` rows through `SimpleCorpus.Formats`; they fail today because the manifests do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_simple_generate -v`
Expected: FAIL in `test_lists_t_n_and_q_are_recorded` and the three generate classes.

- [ ] **Step 3: Implement**

1. Record lists T, N and Q by Contracts › Corpus rules, from `stb_image.h`, libnetpbm's source and `qoi.h`, with that entry's stop for a row decoded to a different answer. Two rows are decided already and do not stop: T (b) is `excluded` (stb_image does not read the extension area; the attributes cases go to `source.json` `excluded` with a register row each kind, and Task 14 holds their hand-computed test); a truncated QOI that `qoi.h` pads with the last pixel is `excluded` the same way, except the one truncated case step 4 ends on a zero pixel. T (h): quote stb_image's 5-bit widening lines and use that rule in the generator.
2. `tga_generate.py`: types 1, 2, 3, 9, 10, 11 at every depth of spec §1 (8, 15, 16, 24, 32; 15 to 32-bit colour maps), the four origins, RLE packets that cross a row end, a colour map whose first index is not 0, every row of list T, damaged cases (`tga.truncated` raw and RLE, `tga.corrupt-rle`), refusals (types 0, 32 and 33, non-zero interleave bits, a colour-mapped image with no map, a cut header or map). `pixelFormat` per spec Decision 7 (`Bgra8`, `Gray8`, `GrayAlpha8`).
3. `pnm_generate.py`: `P1` to `P6`, `P7` of depth 1 to 4 (and a `BLACKANDWHITE` tuple type), `PF` and `Pf` in both byte orders; maxvals 1, 15, 255, 1,023 and 65,535; comments and odd whitespace in headers; plain PBM digits with no whitespace; a file with data after the first image; damaged cases (`pnm.truncated` raw, plain and PFM, `pnm.corrupt-sample` for a non-numeric token and for a sample above maxval); refusals (a header over 65,536 bytes, a zero size, maxval 0 and 65,536, a PAM of depth 5 as `UnsupportedFormatException`, a zero or NaN PFM scale). PFM expected values are restricted to `k / 65535` when Task 1's `notes` say only `pfmtopam` reads PFM: `generate.py` then runs `pfmtopam -maxval=65535`, requires its integer samples to equal `k`, and the cases take `oracle: "generator"` with `oracleCheck: "pfmtopam"`.
4. `qoi_generate.py`: files using every chunk type (`QOI_OP_RGB`, `RGBA`, `INDEX`, `DIFF`, `LUMA`, `RUN`, runs of 62 and longer), 3 and 4 channels, both colourspace bytes, with and without the end marker, every row of list Q, `qoi.truncated` (one of the truncated cases is a 4-channel file cut after a `QOI_OP_RGBA` chunk of `00 00 00 00`, so `qoi.h`'s padding equals the zeros of the recovery rule and the case stays in the manifest with the reference as its oracle), refusals (channels 5, colourspace 2, a zero size, a cut header).
5. `generate.py tga|pnm|qoi` through `generate_simple`, with the referencing, register rows and stops of Contracts › Corpus rules. Register the three assets and tolerance rows; add the groups to `SimpleCorpus`.

- [ ] **Step 4: Run test to verify it passes**

Run: `for f in tga pnm qoi; do timeout 3600 python3 tools/conformance/generate.py $f tests/assets/verification/conformance/$f || break; done; timeout 300 python3 -m unittest tools.tests.test_simple_generate -v && $CAP tools/test.sh --project core --timeout 900 "SimpleManifestGuardTests|ConformanceManifestTests|ConformanceTests"`
Expected: PASS; every case of the five corpora is skipped as `pending`.

- [ ] **Step 5: Commit**

```bash
git add tools/conformance tools/tests/test_simple_generate.py tests/assets/verification tests/Darkraise.Imaging.Testing/SimpleCorpus.cs
git add -f docs/dforge/registers/2026-12-07-simple-formats.md
git commit -m "test(simple): generate the TGA, PNM, QOI corpora"
```

### Task 5: The public suites bmp-suite and qoi-suite

**Files:**
- Modify: `tools/conformance/generate.py` (`FORMATS` rows `bmp-suite` and `qoi-suite` with `suite`; `generate_simple_suite`; `--materialize`)
- Create: `tests/assets/verification/conformance/bmp-suite/manifest.json`, `source.json`; `conformance/qoi-suite/manifest.json`, `source.json`
- Modify: `tests/assets/verification/register.json` (`conformance.bmp-suite`, `conformance.qoi-suite`: `storage: generated`, gate `nightly`), `tests/assets/verification/conformance/README.md`, `tools/conformance/simple_lists.json` (list B (i): the per-file record)
- Modify: `.gitignore` (the `cases/` and `references/` directories of `bmp-suite` and `qoi-suite`, beside `webp-suite`'s lines: a materialized suite file is never committed, spec §6)
- Test: `tools/tests/test_simple_suites.py`

**Interfaces:**
- Consumes: Contracts › Tools: `bmp_reference`, `qoi_reference` (Task 1); list B (Task 3).
- Produces: Contracts › Tools: the two suites' manifests (every case `pending`).

**Items:** 1, 5
**Depends on:** Task 4
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_simple_suites.py::SuiteTests::test_materialized_files_are_ignored` (unit): `git check-ignore -q` exits 0 for `tests/assets/verification/conformance/bmp-suite/cases/x.bmp`, `bmp-suite/references/x.pam`, `qoi-suite/cases/x.qoi` and `qoi-suite/references/x.pam`, and 1 for each suite's `manifest.json` and `source.json`; fails today because `.gitignore` names neither suite.
- `tools/tests/test_simple_suites.py::SuiteTests::test_suites_registered` (unit): `generate.FORMATS["bmp-suite"]` and `["qoi-suite"]` have a `suite` key, `kind` `decode` and the tolerances `conformance/bmp` and `conformance/qoi`; each `source.json` `suite` object has `url`, `sha256` (or `commit` and `contentSha256`), `files` and `licence`; the register holds both assets with `storage` `generated` and `gate` `nightly`; fails today with `KeyError: 'bmp-suite'`.
- `...::SuiteTests::test_bmp_suite_outcomes_follow_list_b_i` (unit): every `g/` file of the manifest has `outcome` `decode`; every `q/` file has `decode` or `refuse` with `exception` `UnsupportedFormatException`; every `b/` file has `refuse` with `MalformedFileException` or `decode` with a `warnings` list; every `x/` file has `refuse`; list B (i) of `simple_lists.json` names each `q/` and `b/` file with its outcome and reason; fails today because the manifest does not exist.
- `...::SuiteTests::test_materialize_checks_hashes` (unit, on a synthetic two-file archive): `--materialize` copies the files whose hashes the manifest records and exits non-zero on a changed byte; fails today (unknown format).

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_simple_suites -v`
Expected: FAIL with `KeyError: 'bmp-suite'`.

- [ ] **Step 3: Implement**

1. Pin bmpsuite 2.8 (its release archive; images public domain) and the QOI reference images (the archive `qoiformat.org` links, or the image set of `phoboslab/qoi`'s documentation: find the URL, and stop the run if none can be pinned: `scripts/auto-run stop --reason "simple formats Task 5: no URL for the QOI reference images"`).
2. `bmp-suite`: for each file, the expected pixels are libnsbmp's where it decodes the file and they equal the suite's own reference image (the PNG twin, read with libpng), and the suite's reference image otherwise (`oracle` absent in the first case, `oracleCheck: "bmpsuite"` in the second). Outcomes per list B (i): `g/` decodes; each `q/` file decodes to its reference or is `UnsupportedFormatException` (Huffman 1D, 64-bit: spec Decision 15), decided per file by spec §1's scope and recorded in list B (i); each `b/` file is refused or recovered by spec §3's rule, per file; `x/` files are refused. A `g/` file on which libnsbmp and the suite's reference image differ stops the run for the owner.
3. `qoi-suite`: expected pixels from `qoi_reference`, which must equal the archive's PNG twins decoded by libpng, or generation fails.
4. Both suites: `storage: generated`, only `manifest.json` and `source.json` committed, every case `pending`, `--materialize` as `webp-suite` does it.

- [ ] **Step 4: Run test to verify it passes**

Run: `for f in bmp-suite qoi-suite; do timeout 3600 python3 tools/conformance/generate.py $f tests/assets/verification/conformance/$f || break; done; timeout 300 python3 -m unittest tools.tests.test_simple_suites -v && $CAP tools/test.sh --project core --timeout 900 "ConformanceManifestTests"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add .gitignore tools/conformance tools/tests/test_simple_suites.py tests/assets/verification
git commit -m "test(simple): add the BMP and QOI public suites"
```

### Task 6: The BMP outcome list and the owner's ruling

**Files:**
- Create: `tools/conformance/bmp_outcome_probe.py`, `tools/conformance/bmp_outcome_changes.json`
- Create: `tests/Darkraise.Tests/Imaging/Codecs/Bmp/BmpOutcomeProbe.cs` (a fact that does nothing unless `DARKRAISE_BMP_PROBE_DIR` is set; Task 10 deletes it)
- Test: `tools/tests/test_bmp_outcome_changes.py`

**Interfaces:**
- Consumes: Contracts › Tools: `bmp_reference` (Task 1), `bmp_generate.py`'s writers and list B (Task 3).
- Produces: Contracts › Tools: `bmp_outcome_changes.json` with the owner's `ruling` values.

**Items:** 1
**Depends on:** Task 5
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_bmp_outcome_changes.py::test_probe_covers_every_test_and_variant` (unit): every `[Fact]` and `[Theory]` method name of `tests/Darkraise.Tests/Imaging/Codecs/Bmp/BmpCodecTests.cs` that decodes a file, and every variant name string of `tests/Darkraise.Win32UI.Tests/Imaging/Formats/Bmp/BmpWicParityTests.cs`, appears in `bmp_outcome_probe.TABLE`; fails today because the module does not exist.
- `...::test_entries_are_well_formed` (unit): every entry of `bmp_outcome_changes.json` has a `test` that is a method of one of the two files, a `variant` that is `null` or a string found in that method's rows, `today` and `new` that are non-empty and differ, a `listRow` matching `B \([a-k]\)|Decision 4`, a `libnsbmp` of `agrees`, `differs` or `refuses`, and a `ruling` of `null`, `"new"` or `"keep"`; fails today because the file does not exist.
- `...::test_known_changes_are_listed` (unit): the entries include `Decode_ABitCountTheCompressionCannotHave_IsMalformed` with the variants `(40, 24, 4)`, `(40, 32, 6)` and the 2-bit `BI_RGB` row, `Decode_TruncatedPixelsOrMasks_IsMalformed` (its truncated-pixel rows), and `Decode_Rle8_PaintsRunsAbsoluteRunsAndJumps_AndLeavesTheRestBlack` (list B (c)); fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_bmp_outcome_changes -v`
Expected: FAIL (`ModuleNotFoundError`).

- [ ] **Step 3: Implement**

1. `bmp_outcome_probe.py`: `TABLE` holds one row per decoding test of `BmpCodecTests` (each `InlineData` row its own variant) and per variant of `BmpWicParityTests`, each built with `bmp_generate.py`'s writers from the bytes the C# test builds through `BmpFixture`. `--out <dir>` writes every file and, per file, the pixels or the refusal the new rules give (list B and spec Decision 4), computed by the script.
2. `BmpOutcomeProbe.cs`: with `DARKRAISE_BMP_PROBE_DIR` set, decode every `*.bmp` of the directory with today's `BmpCodec` and write `<name>.today.pam` or `<name>.today.txt` (the exception's type name); with it unset the fact returns at once.
3. Run the probe (`python3 tools/conformance/bmp_outcome_probe.py --out "$TMPDIR/bmp-probe"`), the fact (`DARKRAISE_BMP_PROBE_DIR="$TMPDIR/bmp-probe" $CAP tools/test.sh --project core --timeout 900 "BmpOutcomeProbe"`, which writes `<name>.today.pam` or `<name>.today.txt` beside each file) and `bmp_reference` over the directory; write one entry per file whose `today` differs from `new`, with `libnsbmp` recording whether the reference agrees with `new`, differs from it or refuses the file. `ruling` is `null` in every entry.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 300 python3 -m unittest tools.tests.test_bmp_outcome_changes -v`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tools/conformance/bmp_outcome_probe.py tools/conformance/bmp_outcome_changes.json tools/tests/test_bmp_outcome_changes.py tests/Darkraise.Tests/Imaging/Codecs/Bmp/BmpOutcomeProbe.cs
git commit -m "test(bmp): list the outcomes that change"
```

- [ ] **Step 6: Stop for the owner's ruling (always)**

Run `scripts/auto-run stop --reason "simple formats Task 6: the owner rules on tools/conformance/bmp_outcome_changes.json (spec Decision 3)"`, whether or not libnsbmp agrees with every entry, and report the list: each entry's test, variant, today's outcome, the new one and libnsbmp's.

- [ ] **Step 7: Record the ruling**

When the run resumes, every `ruling` is `"new"` or `"keep"` (if one is still `null`, stop again with the same reason). For each `keep`, amend the task that implements the entry's `listRow` (Tasks 8 to 10) through the ruling seat's AMEND path (`scripts/plan-amend`) so that it keeps today's outcome for that file, and note the entry in register row 1. A `keep` on list B (k)'s zero-alpha row adds the first pass over the alpha bytes that spec §3 describes to Task 8 and the exception to Task 20. Commit: `git commit -m "docs(bmp): record the owner's outcome ruling" tools/conformance/bmp_outcome_changes.json`.

### Task 7: Acceptance file, test inventory and the recording source

**Files:**
- Create: `tests/Darkraise.Tests/Imaging/simple-formats.acceptance.cs`
- Create: `tests/Darkraise.Imaging.Testing/RecordingByteSource.cs`
- Create: `tests/Darkraise.Tests/Imaging/simple-formats.inventory.md`
- Test: `tools/tests/test_simple_formats_acceptance.py`, `tests/Darkraise.Tests/Imaging/Codecs/RecordingByteSourceTests.cs`

**Interfaces:**
- Consumes: Contracts › Tools: `bmp_outcome_changes.json` with its rulings (Task 6).
- Produces: Contracts › Acceptance file; Contracts › Test support: `RecordingByteSource`; the inventory.

**Depends on:** Task 6
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_simple_formats_acceptance.py::test_one_fact_per_statement` (unit): the acceptance file holds exactly one method named `A<n>_…` for every statement `A<n>.` under the spec's `## Acceptance` (38 today), each a `[Fact]`; a fact with an empty body carries `Skip = "Task <k>"` with `<k>` the filling task of Contracts › Acceptance file; fails today because the file does not exist.
- `...::test_inventory_lists_every_mentioning_test` (unit): the set of files under `tests/Darkraise.Tests`, `tests/Darkraise.Win32UI.Tests` and `tests/Darkraise.AotTests` matching the test's `INVENTORY_PATTERN` (`Bmp[A-Z]\w*`, `"(bmp|ico|cur|tga|pnm|qoi)"`, `\.(bmp|dib|ico|cur|tga|pnm|pbm|pgm|ppm|pam|pfm|qoi)\b`, `image/(bmp|x-icon|x-tga|qoi|vnd\.microsoft\.icon)`, case-sensitive) equals the paths in the first column of the inventory's table; every row's third column is `none` or `Task <k>` with `<k>` between 8 and 30; fails today because the inventory does not exist.
- `RecordingByteSourceTests.cs::Records_every_read` (unit): over a 100-byte in-memory source, `ReadAt(10, <5-byte span>)` then `ReadAt(90, <20-byte span>)` leave `Reads` equal to `[(10, 5), (90, 20)]` (the offset and the count requested), return what the inner source returns (5, then 10 bytes), and `Length` is 100; fails today because the type does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_simple_formats_acceptance -v; $CAP tools/test.sh --project core --timeout 900 "RecordingByteSourceTests"`
Expected: FAIL (the acceptance file is missing; compile error: `RecordingByteSource` is not defined).

- [ ] **Step 3: Implement**

1. Check the ruling first: `python3 -c "import json,sys; sys.exit(any(e['ruling'] is None for e in json.load(open('tools/conformance/bmp_outcome_changes.json'))))"` exits 0; otherwise this task does not start (Task 6 step 7).
2. The acceptance file: class `SimpleFormatsAcceptanceTests`, the header comment of `webp-codec.acceptance.cs`, 38 facts `A<n>_<short>` with `Skip = "Task <k>"`. A statement that several tasks fill names the last one.
3. `RecordingByteSource` as Contracts › Test support gives it.
4. The inventory: a table `| File | What it asserts about these formats | Changed by |`, one row per file the pattern matches. A row names a task only for a file in the imaging folders or one of the exceptions of Global Constraints; a file outside them that the new rules break is not edited: add a finding row with `bash <plugin-root>/scripts/register add docs/dforge/registers/2026-12-07-simple-formats.md "<file>: <what breaks>" --state open` and write `none` in the table. The Win32UI files `BmpWicParityTests.cs`, `WicDecodeTests.cs`, `WicEncodeTests.cs`, `RegistryOpenTests.cs` and `ImageDecoderTests.cs` are read for assertions that a format has no encoder or no decoder; a row that must change names Task 10 (BMP parity) or Task 17 (registry).

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 300 python3 -m unittest tools.tests.test_simple_formats_acceptance -v && $CAP tools/test.sh --project core --timeout 900 "RecordingByteSourceTests|SimpleFormatsAcceptanceTests"`
Expected: PASS; the 38 acceptance facts are skipped.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests/Imaging/simple-formats.acceptance.cs tests/Darkraise.Tests/Imaging/simple-formats.inventory.md tests/Darkraise.Imaging.Testing/RecordingByteSource.cs tests/Darkraise.Tests/Imaging/Codecs/RecordingByteSourceTests.cs tools/tests/test_simple_formats_acceptance.py
git commit -m "test(simple): add acceptance facts and inventory"
```

### Task 8: BMP headers, depths, masks and palettes

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Bmp/BmpHeaderReader.cs`, `src/Darkraise/Imaging/Codecs/Bmp/BmpRows.cs`
- Modify: `src/Darkraise/Imaging/Codecs/Bmp/BmpCodec.cs` (uses the two units; `Info` gains `.dib`)
- Modify: `tests/Darkraise.Imaging.Testing/BmpFixture.cs` (header sizes 16 to 64, 2-bit rows, compression 6)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Bmp/BmpHeaderTests.cs` (new), `BmpCodecTests.cs` (the rows the ruling changes)

**Interfaces:**
- Consumes: Contracts › Tools: `simple_lists.json` list B and `bmp_outcome_changes.json` with its rulings (Tasks 3, 6).
- Produces: Contracts › Internal units: `BmpHeaderReader.Parse`, `BmpRows.DecodeRow`.

**Items:** 1
**Depends on:** Task 7
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `BmpHeaderTests.cs::Header_sizes_decode_the_same_pixels` (unit, theory over 12, 16, 40, 52, 56, 64, 108, 124): a 2×2 24-bit bottom-up file whose stored rows are (blue, white) then (red, green) decodes to the `Bgra8` bytes `00 00 FF FF 00 FF 00 FF` / `FF 00 00 FF FF FF FF FF`, and `Identify` reports 2×2, `Bgra8`, `FrameCount` 1; fails today for 16 and 64 with `MalformedFileException` ("header size … is not supported").
- `...::Two_bit_files_decode` (unit): a 4×1 2-bit file with the palette black, red, green, blue and the row byte `0x1B` decodes to those four colours, opaque, in that order; fails today (2 bits is refused).
- `...::Alpha_follows_list_B` (unit, theory): the 32-bit pixel `0x80112233` gives `33 22 11 80` with compression 6 (`BI_ALPHABITFIELDS`) in a 40-byte header and with `BI_BITFIELDS` plus the alpha mask `0xFF000000` in a 56, 108 and 124-byte header; `33 22 11 FF` with `BI_BITFIELDS` in a 40 or 52-byte header and with `BI_RGB` in any (list B (a), (b)); a 108-byte file whose every pixel has alpha 0 keeps alpha 0 (list B (k)); fails today for the 56-byte header and for compression 6.
- `...::Masks_of_any_contiguous_run_widen_by_list_B_h` (unit, theory): with the 16-bit masks `F800`, `07E0`, `001F` the pixel `0x8408` gives red 132, green 130, blue 66; with the 32-bit masks `3FF00000`, `000FFC00`, `000003FF`, `C0000000` a red value of `0x2AB` gives 170 and an alpha value of 2 gives 170; a 1-bit mask holding 1 gives 255; fails today for the 2-bit alpha mask (alpha is honoured only for the 8-8-8-8 layout).
- `...::Bad_masks_are_malformed` (unit, theory): the red mask `0x00F0F000` (not contiguous), and the red mask `0x00FF0000` with the green mask `0x0001FF00` (overlapping), throw `MalformedFileException`; fails today because `MaskChannel` accepts both.
- `...::Compression_pairings_follow_list_B_j` (unit, theory over header sizes 40 and 64): compression 3 with 1 bit and a 64-bit file throw `UnsupportedFormatException`; 3 with 16 or 32 bits reads masks; 6 with 16 or 32 bits reads four masks; 3 with 24 bits, 6 with 8 bits, 1 with 4 bits, 2 with 8 bits and 5 with 24 bits throw `MalformedFileException`; fails today (Huffman 1D and 64 bits are `MalformedFileException`, compression 6 is refused).
- `...::BmpRows_decode_one_row` (unit): `BmpRows.DecodeRow` on the row `[0x1B]` with a 2-bit, 4-pixel header writes the same 16 bytes as `Two_bit_files_decode`; fails today because `BmpRows` does not exist.
- `...::Format_lists_the_dib_extension` (unit): `new BmpCodec().Format.Extensions` equals `[".bmp", ".dib"]`; fails today.
- `BmpCodecTests.cs` (existing rows changed, each only where `bmp_outcome_changes.json` holds the row with `ruling: "new"`): `Decode_ABitCountTheCompressionCannotHave_IsMalformed` loses `(40, 32, 6)` and the 2-bit `BI_RGB` row; `Decode_32BitBitfields_HonoursAlphaOnlyWithAV4OrV5Header`, `Decode_32BitBitfields_WithOtherMasks_ReadsOpaque` and `Decode_16BitBitfields_4444_ReadsOpaque` take list B (b)'s answer for the layouts it changes.

- [ ] **Step 2: Run test to verify it fails**

Run: `$CAP tools/test.sh --project core --timeout 900 "BmpHeaderTests"`
Expected: FAIL (compile error: `BmpRows` is not defined).

- [ ] **Step 3: Implement**

1. Move header parsing to `BmpHeaderReader.Parse(ReadOnlySpan<byte> file, long sourceLength, DecodeLimits limits)` and the per-row decoding to `BmpRows.DecodeRow(ReadOnlySpan<byte> row, Span<byte> bgra, in BmpHeader header)`; `BmpHeader`, `Masks` and `MaskChannel` become internal types of the folder. `BmpCodec` keeps `ReadHeader`'s 2,048-byte prefix (`HeadBytes`) and its band loop.
2. Header sizes: 12, any size from 16 to 64 (an OS/2 2.x header: a field the header is too short to hold reads as 0), 40, 52, 56, 108, 124. Depths 1, 2, 4, 8, 16, 24, 32; 64 bits is `UnsupportedFormatException`.
3. One table for the compression field of a 16 to 64-byte header (list B (j)): 0 `BI_RGB`; 1 RLE8 with 8 bits; 2 RLE4 with 4 bits; 3 with 1 bit `UnsupportedFormatException` (Huffman 1D), 3 with 16 or 32 bits `BI_BITFIELDS`; 6 with 16 or 32 bits `BI_ALPHABITFIELDS`; every other pairing of 3 to 6 is `MalformedFileException`. The pairings 4 with 24 bits, 4 with 0 bits and 5 with 0 bits arrive with their decoders in Tasks 9 and 11 and are `MalformedFileException` until then.
4. Masks: any contiguous run per channel; a non-contiguous mask or two masks sharing a bit is `MalformedFileException`. The alpha mask is read for `BI_ALPHABITFIELDS` and for `BI_BITFIELDS` in a 56, 108 or 124-byte header; a zero alpha mask means opaque. Widening as today (list B (h)). No fallback to opaque for an all-zero alpha channel (list B (k)), unless Task 6's ruling amended this task.
5. Palettes and pixel offsets keep today's rules (list B (d), (f), (g)); every existing `BmpCodecTests` fact not named in Step 1 passes unchanged. `limits.CheckImage` still runs before any buffer is sized from the header.

- [ ] **Step 4: Run test to verify it passes**

Run: `$CAP tools/test.sh --project core --timeout 900 "BmpHeaderTests|BmpCodecTests|Region_Equals|BuiltInCodecOpenTests"`, then `csharpier format src/Darkraise/Imaging/Codecs/Bmp tests/Darkraise.Tests/Imaging/Codecs/Bmp tests/Darkraise.Imaging.Testing/BmpFixture.cs`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Bmp tests/Darkraise.Tests/Imaging/Codecs/Bmp tests/Darkraise.Imaging.Testing/BmpFixture.cs
git commit -m "feat(bmp): read every header, depth and mask"
```

### Task 9: BMP run-length decoding and cancellation

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Bmp/BmpRle.cs`, `src/Darkraise/Imaging/Codecs/CodecCheckpoints.cs`
- Modify: `src/Darkraise/Imaging/Codecs/Bmp/BmpCodec.cs`, `BmpHeaderReader.cs` (compression 4 with 24 bits)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Bmp/BmpRleTests.cs` (new), `BmpCodecTests.cs` (the rows the ruling changes)
- Modify: `tools/conformance/bmp_outcome_probe.py` (`TABLE`), `tools/conformance/bmp_outcome_changes.json`, `tools/tests/test_bmp_outcome_changes.py` (the two renamed test methods)

**Interfaces:**
- Consumes: Contracts › Internal units: `BmpHeaderReader`, `BmpRows` (Task 8).
- Produces: Contracts › Internal units: `BmpRle`, `CodecCheckpoints` (`bmp.band`, `bmp.rle-scan`, `bmp.rle-band`); Contracts › Warning codes: `bmp.corrupt-rle`.

**Items:** 1, 6
**Depends on:** Task 8
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `BmpRleTests.cs::Rle24_decodes_runs_and_absolute_runs` (unit): a 3×2 file with a 64-byte header, compression 4, 24 bits and the stream `03 0A 14 1E`, `00 00`, `00 03 01 02 03 04 05 06 07 08 09 00`, `00 01` decodes to the top row `01 02 03 FF 04 05 06 FF 07 08 09 FF` and a bottom row of three `0A 14 1E FF`; fails today (compression 4 is refused).
- `...::Unpainted_pixels_are_transparent` (unit, list B (c)): a 2×2 RLE8 file with the stream `01 01`, `00 01` gives palette entry 1, opaque, at the left of the bottom row and `00 00 00 00` in the other three pixels, with no warning; fails today (they are opaque black).
- `...::A_run_above_the_top_row_is_corrupt` (unit): a 2×1 RLE8 file with the stream `02 01`, `00 00`, `02 01`, `00 01` keeps its two pixels and adds exactly one warning with the code `bmp.corrupt-rle` whose message ends `at byte <pixel offset + 4>`; `Identify` reports no warning; fails today (no warning exists).
- `...::Cancelling_the_first_pass_stops_within_a_megabyte` (unit): a 1×1 RLE8 file whose stream is 4 MiB of the delta `00 02 00 00` followed by `00 01`; a recording `CodecCheckpoints.Hook` that never cancels sees `bmp.rle-scan` at exactly the positions 1,048,576, 2,097,152, 3,145,728 and 4,194,304, and a hook that cancels the token at the second `bmp.rle-scan` call sees exactly two such calls (1,048,576 and 2,097,152) and `Decode` throws `OperationCanceledException`; fails today because `CodecCheckpoints` does not exist and the first pass checks no token.
- `...::Cancelling_the_band_walk_stops_within_a_megabyte` (unit): the same file: the recording hook sees `bmp.rle-band` at exactly 1,048,576, 2,097,152, 3,145,728 and 4,194,304 (the one band's walk starts at the stream's first byte), and a hook cancelling at the second `bmp.rle-band` call sees exactly two such calls, then `OperationCanceledException`.
- `...::Bands_report_one_checkpoint_each` (unit): a 1×600 24-bit file reports `bmp.band` three times with the positions 0, 256 and 512 (the band's first row).
- `BmpCodecTests.cs` (existing rows changed where the ruling is `new`): `Decode_ABitCountTheCompressionCannotHave_IsMalformed` loses `(40, 24, 4)`; `Decode_Rle8_PaintsRunsAbsoluteRunsAndJumps_AndLeavesTheRestBlack` and `An_end_of_bitmap_RLE_stream_paints_the_whole_declared_size_black` expect `00 00 00 00` in the pixels no command paints and are renamed for it (`…_AndLeavesTheRestTransparent`, `…_paints_the_whole_declared_size_transparent`); `tools/tests/test_bmp_outcome_changes.py`, `bmp_outcome_probe.TABLE` and the `test` fields of `bmp_outcome_changes.json` take the new names in this task's commit, so Task 6's Python tests stay green.

- [ ] **Step 2: Run test to verify it fails**

Run: `$CAP tools/test.sh --project core --timeout 900 "BmpRleTests"`
Expected: FAIL (compile error: `CodecCheckpoints` is not defined).

- [ ] **Step 3: Implement**

1. `CodecCheckpoints` as Contracts › Internal units gives it: a thread-static `Hook` that every decoder calls right after each `cancellationToken.ThrowIfCancellationRequested()`, with the checkpoint id and a position as Contracts › Internal units defines it. With no hook set the call is one null check.
2. `BmpRle`: RLE4, RLE8 and RLE24 over the compressed stream, with today's two passes (the first records where each band's data starts; each band is then decoded alone). Band buffers start zeroed, so a pixel no command paints is transparent. A run or delta met after the cursor has moved above the top row stops the painting and adds `bmp.corrupt-rle` with the byte offset of that command; a run past the right edge stays clipped without a warning. RLE in a top-down file is still `MalformedFileException` (list B (e)).
3. Register #13: the first pass and the per-band walk check the token once per 1,048,576 bytes of stream consumed, at the positions Contracts › Internal units defines (`bmp.rle-scan`, `bmp.rle-band`), and once per band (`bmp.band`, in the uncompressed loop too).
4. `BmpHeaderReader` accepts compression 4 with 24 bits (bottom-up only).

- [ ] **Step 4: Run test to verify it passes**

Run: `$CAP tools/test.sh --project core --timeout 900 "BmpRleTests|BmpCodecTests|BmpHeaderTests" && timeout 300 python3 -m unittest tools.tests.test_bmp_outcome_changes -v`, then `csharpier format` on the changed files
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Bmp src/Darkraise/Imaging/Codecs/CodecCheckpoints.cs tests/Darkraise.Tests/Imaging/Codecs/Bmp tools/conformance/bmp_outcome_probe.py tools/conformance/bmp_outcome_changes.json tools/tests/test_bmp_outcome_changes.py
git commit -m "feat(bmp): decode RLE24 and check cancellation"
```

### Task 10: BMP recovery, warnings and the ICC profile

**Files:**
- Modify: `src/Darkraise/Imaging/Codecs/Bmp/BmpCodec.cs`, `BmpRle.cs`, `BmpHeaderReader.cs` (the profile fields of a 124-byte header)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Bmp/BmpRecoveryTests.cs`, `BmpIccTests.cs` (new), `BmpCodecTests.cs` (the rows the ruling changes)
- Modify: `tests/Darkraise.Win32UI.Tests/Imaging/Formats/Bmp/BmpWicParityTests.cs` (the list `DiffersFromWic`), `tools/tests/test_bmp_outcome_changes.py`
- Delete: `tests/Darkraise.Tests/Imaging/Codecs/Bmp/BmpOutcomeProbe.cs`
- Modify: `tests/Darkraise.Tests/Imaging/simple-formats.acceptance.cs` (A5's decode half)

**Interfaces:**
- Consumes: Contracts › Internal units: `BmpRle`, `CodecCheckpoints` (Task 9); `bmp_outcome_changes.json` (Task 6).
- Produces: Contracts › Warning codes: `bmp.truncated`; `BmpCodec.MetadataSupport` = `IccProfile`.

**Items:** 1
**Depends on:** Task 9
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `BmpRecoveryTests.cs::A_cut_uncompressed_file_keeps_the_pixels_before_the_cut` (unit): a 4×4 24-bit bottom-up file cut 30 bytes into its pixel data (two stored rows and two pixels) decodes with image rows 3 and 2 intact, the first two pixels of row 1 intact, and `00 00 00 00` in the last two pixels of row 1 and in all of row 0; exactly one warning, code `bmp.truncated`, message ending `at byte 84`; `Identify` reports the same warning; fails today with `MalformedFileException`.
- `...::A_cut_RLE_stream_keeps_what_it_painted` (unit): a 4×2 RLE8 file whose stream is `04 01`, `00 00`, `02` and then ends decodes with the bottom row painted and the top row `00 00 00 00`, one `bmp.truncated` whose message names the offset of the cut command, and no warning from `Identify`; a stream that ends at a command boundary with no end-of-bitmap code and rows left gives the same warning; a stream with no end-of-bitmap code after its last row's end-of-line gives none; fails today (no warning).
- `...::Zeroes_are_written_not_left_over` (unit): after a decode of an all-white 4×4 file, the cut file of the first test still has `00 00 00 00` in every pixel after the cut; fails today (the file is refused).
- `...::Cut_headers_palettes_and_masks_stay_malformed` (unit, theory): a file cut inside its header, its masks or before its palette's first entry throws `MalformedFileException`; passes today and must keep passing (Step 2 expects it green).
- `BmpIccTests.cs::An_embedded_profile_is_reported_by_Identify_and_Decode` (unit): a 124-byte header with `bV5CSType` `MBED` and a 3,000-byte profile after the pixel data gives `ImageInfo.IccProfile` equal to those bytes from both calls; `new BmpCodec().MetadataSupport` is `MetadataSupport.IccProfile`; fails today (no profile is read).
- `...::Linked_and_out_of_file_profiles_are_not_reported` (unit, theory): `bV5CSType` `LINK`, and an offset plus size that pass the end of the file, give a null profile, no warning and the full pixels, from both calls.
- `...::A_profile_over_MaxMetadataBytes_throws_before_it_is_read` (unit): with `MaxMetadataBytes` 1,024 and a 2,000-byte profile, `Identify` and `Decode` throw `ImageLimitExceededException`, and a `RecordingByteSource` holds no read that starts inside the profile's range.
- `tools/tests/test_bmp_outcome_changes.py::test_parity_list_matches_the_ruling` (unit): the variant names in `BmpWicParityTests.cs`'s `DiffersFromWic` list are exactly the `BmpWicParityTests` entries of `bmp_outcome_changes.json` ruled `new`; fails today because the list does not exist.
- `BmpCodecTests.cs` (existing rows changed where the ruling is `new`): `Decode_TruncatedPixelsOrMasks_IsMalformed` keeps its mask rows only; `Decode_Rle8_DropsWritesPastTheRow_AndStopsWhereAStreamEnds` also expects `bmp.truncated`.

- [ ] **Step 2: Run test to verify it fails**

Run: `$CAP tools/test.sh --project core --timeout 900 "BmpRecoveryTests|BmpIccTests"; timeout 300 python3 -m unittest tools.tests.test_bmp_outcome_changes -v`
Expected: FAIL in every test of Step 1 except `Cut_headers_palettes_and_masks_stay_malformed`.

- [ ] **Step 3: Implement**

1. Uncompressed files: when the source ends inside the pixel data, decode the pixels wholly present, leave every later pixel zero (band buffers are cleared before use, never left with pooled contents), add `bmp.truncated` with the offset of the first missing byte, and succeed. The warning follows from the header and the source length, so `Identify` reports it with the same message.
2. RLE: a stream that ends inside a command's operand bytes, or at a command boundary before an end-of-bitmap code while rows remain, adds `bmp.truncated` (decode only).
3. ICC: for a 124-byte header with `PROFILE_EMBEDDED`, the profile's offset (from the start of the info header) and size are checked against the source length (outside the file: not reported, no warning), the size is charged against `MaxMetadataBytes` before the read, and the bytes are read with `ReadAt` by `Identify` and by `Decode`. A linked profile is ignored.
4. `BmpWicParityTests`: every variant ruled `new` moves from the parity theory to the named list `DiffersFromWic`, each asserting the managed pixels by hand-computed value and WIC's by today's value. This project is `net10.0-windows` and is not built on the dev host: the Python test above checks the list, and Task 30's `windows=true` dispatch runs it (A32).
5. Delete `BmpOutcomeProbe.cs`. Fill A5's decode half in the acceptance file (the fact keeps `Skip = "Task 20"` for the encode half).

- [ ] **Step 4: Run test to verify it passes**

Run: `$CAP tools/test.sh --project core --timeout 900 "BmpRecoveryTests|BmpIccTests|BmpCodecTests|BmpRleTests|BmpHeaderTests" && timeout 300 python3 -m unittest tools.tests.test_bmp_outcome_changes -v`, then `csharpier format` on the changed files
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Bmp tests/Darkraise.Tests/Imaging tests/Darkraise.Win32UI.Tests/Imaging/Formats/Bmp/BmpWicParityTests.cs tools/tests/test_bmp_outcome_changes.py
git commit -m "feat(bmp): recover cut files, read ICC profiles"
```

### Task 11: BMP nested payloads and BMP conformance

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/SliceSource.cs`
- Modify: `src/Darkraise/Imaging/Codecs/Bmp/BmpCodec.cs`, `BmpHeaderReader.cs` (compression 4 and 5 with 0 bits)
- Modify: `tests/assets/verification/conformance/bmp/manifest.json`, `conformance/bmp-suite/manifest.json` (the `pending` marks removed)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/SliceSourceTests.cs`, `tests/Darkraise.Tests/Imaging/Codecs/Bmp/BmpNestedTests.cs` (new); `simple-formats.acceptance.cs` (A4)

**Interfaces:**
- Consumes: Contracts › Tools: `conformance/bmp`, `conformance/bmp-suite` (Tasks 3, 5); the BMP units of Tasks 8 to 10.
- Produces: Contracts › Internal units: `SliceSource`; a BMP decoder with no `pending` case.

**Items:** 1
**Depends on:** Task 10
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `SliceSourceTests.cs::Clips_reads_to_its_range` (unit): over a 100-byte source whose byte `i` is `i`, `new SliceSource(inner, 10, 20)` has `Length` 20; `ReadAt(0, <5 bytes>)` returns 5 and the bytes 10 to 14; `ReadAt(15, <10 bytes>)` returns 5 and the bytes 25 to 29; `ReadAt(20, <1 byte>)` returns 0; a `RecordingByteSource` under it holds no read outside offsets 10 to 29; `new SliceSource(inner, 90, 50).Length` is 10; fails today because the type does not exist.
- `BmpNestedTests.cs::Png_and_jpeg_payloads_decode_as_their_codecs_do` (unit, theory): a 40-byte-header BMP with compression 5 (0 bits) around a 3×2 PNG that `PngCodec` wrote, and one with compression 4 (0 bits) around a 16×16 JPEG that `JpegCodec` wrote, decode to `Bgra8` pixels equal to that codec's decode of the payload alone, converted by `PixelConverter`; fails today with `MalformedFileException`.
- `...::A_payload_of_another_size_is_malformed` (unit): a header declaring 4×4 around the 3×2 PNG throws `MalformedFileException` from `Identify` and from `Decode`.
- `...::The_request_does_not_reach_the_payload` (unit): a `DecodeRequest` with `TargetSize` 8×8 on the 16×16 JPEG file delivers 16×16; a `Region` of (2, 2, 4, 4) delivers the same pixels as that rectangle of a full decode.
- `...::A_cut_jpeg_payload_passes_its_warning_through` (unit): with the JPEG payload cut at 60% of its length (the BMP's size field shortened to match), `Decode` succeeds with the warning codes `JpegCodec` gives for the cut payload alone (`jpeg.truncated`), and `Identify` reports none.
- `...::A_cut_png_payload_is_refused_as_PngCodec_refuses_it` (unit): the exception type equals the one `PngCodec.Decode` throws for the cut payload alone.
- `...::Payload_pixels_are_charged_once` (unit): with `MaxDecompressedBytes` 1,024 the 16×16 JPEG file decodes; with 1,023 it throws `ImageLimitExceededException`.
- `...::An_animated_png_payload_gives_frame_zero` (unit): around a two-frame APNG written by `PngCodec`, `FrameCount` is 1 and the pixels are frame 0's.
- `...::Identify_reads_the_head_the_profile_and_the_payload` (unit): over a `RecordingByteSource`, `Identify` of a 100×100 24-bit file reads nothing at or past offset 2,048; with a profile it also reads only the profile's range; with a PNG payload only what `PngCodec.Identify` reads of the payload's slice.
- `ConformanceTests.cs::Case` (integration, existing theory): every row of `conformance/bmp` and, materialized, of `conformance/bmp-suite` passes once its `pending` mark is removed; fails today for any row whose mark is removed.

- [ ] **Step 2: Run test to verify it fails**

Run: `$CAP tools/test.sh --project core --timeout 900 "SliceSourceTests|BmpNestedTests"`
Expected: FAIL (compile error: `SliceSource` is not defined).

- [ ] **Step 3: Implement**

1. `SliceSource` as Contracts › Internal units gives it; it never reads the inner source outside its range, and a range past the inner source's end is clipped.
2. `BI_PNG` and `BI_JPEG`: the header reader accepts compression 5 and 4 with 0 bits. The payload is the slice from the pixel offset to the end of the image data; it is decoded by `PngCodec` or `JpegCodec` with a request holding only the caller's `Limits`, through a sink that converts to `Bgra8`; the payload's size must equal the header's (`Identify` checks it with the payload codec's `Identify` on the slice); its warnings pass through under their own codes; its delivered `Bgra8` bytes (width × height × 4) are charged once, by `BmpCodec` before the payload decode starts, and the payload codec's own check against the same limits is not added to that charge; its exceptions propagate unchanged; its metadata and orientation are not reported.
3. Conformance: remove the `pending` field from every case of `conformance/bmp`; materialize `bmp-suite` (`timeout 3600 python3 tools/conformance/generate.py bmp-suite --materialize tests/assets/verification/conformance/bmp-suite`), run it with `DARKRAISE_CONFORMANCE_GATES=commit,nightly`, and remove its marks. A case that fails is a decoder defect to fix, or, for a damaged case the reference decodes differently, an `excluded` entry with a hand-computed test and a register row (Global Constraints); a failing undamaged case is never excluded.
4. Fill A4 in the acceptance file (it calls `BmpHeaderTests`, `BmpRleTests` and `BmpNestedTests`).

- [ ] **Step 4: Run test to verify it passes**

Run: `DARKRAISE_CONFORMANCE_GATES=commit,nightly $CAP tools/test.sh --project core --timeout 1800 "SliceSourceTests|BmpNestedTests|ConformanceTests|SimpleManifestGuardTests|SimpleFormatsAcceptanceTests" && ! rg -q '"pending"' tests/assets/verification/conformance/bmp/manifest.json tests/assets/verification/conformance/bmp-suite/manifest.json`, then `csharpier format` on the changed files
Expected: PASS; `rg` finds no `pending` field in `bmp` or `bmp-suite`'s manifest. (`tools/gates/conformance_pending.py` exits 2 until every corpus directory has its codec folder, so it runs first in Task 25.)

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs tests/Darkraise.Tests/Imaging tests/assets/verification/conformance/bmp tests/assets/verification/conformance/bmp-suite
git commit -m "feat(bmp): decode PNG and JPEG payloads"
```

### Task 12: Icon directory walk, frame order and Identify

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Ico/IconFile.cs`
- Create: `src/Darkraise/Imaging/Codecs/Ico/IcoCodec.cs`, `src/Darkraise/Imaging/Codecs/Ico/CurCodec.cs`, `src/Darkraise/Imaging/Codecs/Ico/IconDirectory.cs`, `src/Darkraise/Imaging/Codecs/Ico/IconEntry.cs`
- Create: `tests/Darkraise.Tests/Imaging/Codecs/Ico/IcoFiles.cs` (the builder), `IconDirectoryTests.cs`
- Modify: `tests/Darkraise.AotTests/Modules/CodecChecks.cs` (`Codecs`; the check `Imaging/Codecs/Ico`, `icon directory identifies`), `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs` (`RequiredModules`), `.github/workflows/ci.yml` and `portable-tests.yml` (`--minimum-expected-checks 112`)

**Interfaces:**
- Consumes: Contracts › Internal units: `SliceSource` (Task 11), `CodecCheckpoints` (Task 9).
- Produces: Contracts › Internal units: `IconFile.Read`; Contracts › Public API: `IconDirectory`, `IconEntry`, `IcoCodec` and `CurCodec` with `Sniff` and `Identify`.

**Items:** 2
**Depends on:** Task 11
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `IconDirectoryTests.cs::Sniff_needs_22_bytes_of_a_plausible_directory` (unit, theory): `SniffLength` is 22 for both codecs; reserved 0, type 1, count 1, an entry with reserved byte 0 and image offset 22 passes `IcoCodec.Sniff` and fails `CurCodec.Sniff`; type 2 does the reverse; a count of 0, an entry reserved byte of 1 and an image offset of 21 fail both; the 18 header bytes of a type-2 TGA with a zero colour-map specification fail both (A17); fails today because the types do not exist.
- `...::Entries_are_listed_in_file_order_with_best_first_frames` (unit): for an icon whose entries are 16×16 at 32 bits, 32×32 at 8 bits, 32×32 at 32 bits and a 256×256 PNG, `IconDirectory.Read` gives `IsCursor` false and the entries in that order with `Frame` 3, 2, 1, 0, `IsPng` false, false, false, true and `BitsPerPixel` 32, 8, 32, 32; `Identify` gives `FrameCount` 4, 256×256, `Bgra8`, a null `Animation`; two equal entries keep directory order.
- `...::Sizes_come_from_the_payload` (unit, theory, list I (c), (g)): directory bytes 16×16 over a bitmap header of 24×48 give 24×24; directory bytes 0×0 over a header of 256×512 give 256×256; a PNG entry with directory bytes 16×16 and an `IHDR` of 20×20 gives 20×20.
- `...::Cursor_entries_report_their_hotspots` (unit, list I (f)): a type-2 file with the hotspots (3, 4) and (40, 50) on 32×32 entries gives `IsCursor` true, those `Hotspot` values, and `BitsPerPixel` 24 from the bitmap header.
- `...::Entries_are_dropped_by_the_recovery_rule` (unit, theory): beside one good entry, an entry whose 40-byte header lies past the end of the file, and a PNG entry whose bytes run past it, get `Frame` -1 with the directory's size and one `ico.truncated` warning whose message holds `entry 1` and `at byte`; a payload that starts with neither a PNG signature nor a 40-byte header size gets `ico.corrupt-entry`; `Identify` reports the same warnings; an icon with no entry left, and one whose only entry is a truncated PNG, throw `MalformedFileException`; so does a file cut inside its directory.
- `...::Overlapping_entries_are_capped_by_the_file_length` (unit, A13): 1,000 entries that all point at one 100-byte PNG payload (a file of 16,106 bytes) keep 161 entries and drop 839 with `ico.corrupt-entry`; over a `RecordingByteSource`, no read that starts inside the payload asks for more than 33 bytes.
- `...::Limits_are_checked_before_allocation` (unit, theory): a count of 60,000 with `MaxFrames` 16 throws `ImageLimitExceededException` with no `AllocationHook.Requested` call above 1,024 bytes; an entry whose bitmap header declares 70,000×140,000 throws it from `Identify`.
- `...::Each_codec_refuses_the_other_type` (unit): `IcoCodec.Identify` on a type-2 file and `CurCodec.Identify` on a type-1 file throw `MalformedFileException`.
- `...::The_walk_checks_cancellation_per_entry` (unit): a hook cancelling at the first `ico.entry` call sees exactly one, and `Identify` throws `OperationCanceledException`.

- [ ] **Step 2: Run test to verify it fails**

Run: `$CAP tools/test.sh --project core --timeout 900 "IconDirectoryTests"`
Expected: FAIL (compile error: `IconDirectory` is not defined).

- [ ] **Step 3: Implement**

1. `IconFile.Read`: the 6-byte header (reserved 0, type 1 or 2, a count of at least 1), the count against `MaxFrames` before the entry list is allocated, then the 16-byte entries. For each entry, in directory order: its byte range is its offset and declared length clipped to the file; through a `SliceSource` of that range read its first 40 bytes (33 are enough for a PNG: the signature and `IHDR`, never `PngCodec.Identify`); take the size and bit depth from the bitmap header (height halved) or the `IHDR`; run `CheckImage`; apply the drop rules of spec §3 (Icon entries), including the running sum of kept entries' byte lengths against the source's length. Check the token once per entry (`ico.entry`).
2. Order the kept entries best first: most pixels, then the higher bit depth, then directory order. `IconDirectory.Read` exposes the entries in file order with `Frame` (-1 when dropped).
3. `IcoCodec` and `CurCodec`: `Format` per spec §2's table, `SniffLength` 22, `Sniff`, and `Identify` (frame 0's size and `BitsPerSample`, `Bgra8`, `FrameCount`, a null `Animation`, the structural warnings). `Capabilities` is `CodecCapabilities.None` and `Decode` throws `NotSupportedException` until Task 13. Each codec accepts only its own type word. XML documentation on every public member.
4. The NativeAOT guards (`ModuleGuardTests`): add `IcoCodec` and `CurCodec` to `CodecChecks.Codecs`, register the check `("Imaging/Codecs/Ico", "icon directory identifies")` (a two-entry icon built in the check: `FrameCount` 2 and frame 0's size), add the module to `RequiredModules`, and raise `--minimum-expected-checks` from 111 to 112 at its four places (`AotWorkflowTests` holds them to `CheckRegistry.All.Count`; change a literal 111 in `tools/tests/test_workflows.py` or `aot-matrix.acceptance.cs` if one names it).

- [ ] **Step 4: Run test to verify it passes**

Run: `$CAP tools/test.sh --project core --timeout 900 "IconDirectoryTests|CheckRegistryTests|ModuleGuardTests|AotWorkflowTests|CodecDocumentationTests" && timeout 300 python3 -m unittest tools.tests.test_workflows -v`, then `csharpier format` on the changed files
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Ico tests/Darkraise.Tests/Imaging/Codecs/Ico tests/Darkraise.AotTests/Modules/CodecChecks.cs tests/Darkraise.Tests/Aot .github/workflows tools/tests/test_workflows.py
git commit -m "feat(ico): walk icon directories and identify"
```

### Task 13: Icon entry decoding, recovery, regions and conformance

**Files:**
- Modify: `src/Darkraise/Imaging/Codecs/Ico/IconFile.cs`, `IcoCodec.cs`, `CurCodec.cs`
- Modify: `tests/assets/verification/conformance/ico/manifest.json` (the `pending` marks removed)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Ico/IcoDecodeTests.cs` (new); `simple-formats.acceptance.cs` (A6, A7, A14, A37, A38)

**Interfaces:**
- Consumes: Contracts › Internal units: `IconFile.Read` (Task 12), `BmpRows.DecodeRow` (Task 8), `SliceSource` (Task 11).
- Produces: `IcoCodec` and `CurCodec` with `Decode | MultiFrameDecode`.

**Items:** 2
**Depends on:** Task 12
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `IcoDecodeTests.cs::The_mask_gives_alpha_below_32_bits` (unit, theory over 1, 4, 8 and 24 bits, list I (a)): a 2×2 entry of red pixels with the stored mask rows `10` then `01` (bottom row first) decodes with alpha 255, 0 in the top row and 0, 255 in the bottom row, the opaque pixels `00 00 FF FF`; fails today with `NotSupportedException`.
- `...::Stored_alpha_wins_at_32_bits_unless_it_is_all_zero` (unit, list I (b)): a 2×1 32-bit entry with stored alphas `80`, `00` and mask bits 1, 1 gives the alphas `80`, `00`; with both stored alphas 0 and mask bits 0, 1 it gives 255, 0.
- `...::A_missing_mask_is_opaque` (unit, list I (e)): a 24-bit 4×4 entry whose range ends after its colour rows decodes every pixel with alpha 255 and one `ico.truncated` warning.
- `...::A_cut_entry_keeps_its_rows` (unit): a one-entry icon whose 4×4 24-bit entry ends after two stored rows decodes with image rows 2 and 3 intact and opaque, rows 0 and 1 `00 00 00 00`, `FrameCount` 1, and one `ico.truncated` whose message holds `entry 0` and `at byte`.
- `...::Png_entries_decode_through_PngCodec` (unit, list I (d)): an entry holding a 3×2 PNG that `PngCodec` wrote decodes to its pixels converted to `Bgra8`.
- `...::Frames_come_best_first_at_their_own_sizes` (unit, A6, A14): for the 16, 32, 48 and 256-pixel icon (the last a PNG entry), `DecodeFrames` delivers four frames of 256, 48, 32 and 16 pixels, each `ImageHeader.Size` its own and each delay zero; `Decode` with frame 2 delivers the 32×32 image; a 32×32 entry at 32 bits comes before one at 8 bits.
- `...::A_region_is_in_the_frame's_coordinates` (unit, A37): `Decode` of frame 3 (16×16) with the region (4, 4, 8, 8) delivers the same pixels as that rectangle of its full decode; with (20, 20, 4, 4) it throws `ArgumentOutOfRangeException`; `DecodeFrames` with (100, 100, 50, 50) delivers frame 0's rectangle and then throws `ArgumentOutOfRangeException` at the 48×48 frame.
- `...::A_corrupt_png_entry_fails_its_own_frame` (unit, list I (h), A38): with a 32×32 BMP entry and a 16×16 PNG entry whose `IHDR` reads and whose `IDAT` data is corrupt, `Decode` of frame 0 succeeds, and `DecodeFrames` delivers frame 0 and then throws the exception type `PngCodec.Decode` throws for that payload alone.
- `...::Delivered_bytes_are_charged_across_frames` (unit): with `MaxDecompressedBytes` 262,244 (`256 × 256 × 4 + 100`), `Decode` of frame 0 of the four-image icon succeeds and `DecodeFrames` throws `ImageLimitExceededException` after delivering frame 0.
- `...::Cursors_decode_like_icons` (unit): `CurCodec` decodes a type-2 file of the same entries to the same frames.
- `ConformanceTests.cs::Case` (integration, existing theory): every row of `conformance/ico` passes once its `pending` mark is removed.

- [ ] **Step 2: Run test to verify it fails**

Run: `$CAP tools/test.sh --project core --timeout 900 "IcoDecodeTests"`
Expected: FAIL with `NotSupportedException` from `Decode`.

- [ ] **Step 3: Implement**

1. A BMP entry: the 40-byte header (height counting the colour rows and the mask), the palette, the colour rows through `BmpRows.DecodeRow`, then the 1-bit mask rows, all read through the entry's `SliceSource`, in bands of at most 256 rows. Alpha by list I (a) and (b); at 32 bits "every stored alpha is 0" is decided by one pass over the alpha bytes through `ReadAt` before the bands are delivered. Rows or mask past the range's end follow the recovery rule (rows kept, later pixels zero, a missing mask opaque) with `ico.truncated` naming the entry and the offset.
2. A PNG entry: `PngCodec.Decode` over the entry's `SliceSource` with a request holding only `Limits`, converted to `Bgra8`; its warnings pass through; its exception fails that frame's decode.
3. `Decode` (the request's frame, default 0) and `DecodeFrames` (every kept entry, best first); the delivered bytes of each frame are charged against `MaxDecompressedBytes` cumulatively before that frame is decoded; `Region` is intersected with the frame decoded, and a region that misses it is `ArgumentOutOfRangeException`, as `GifCodec` does for its canvas. `Capabilities` becomes `Decode | MultiFrameDecode`. `IcoCodec`'s XML documentation says that `CodecRegistry.DecodeRegion` checks a region against frame 0's size.
4. Extend the NativeAOT check of Task 12 to decode both frames (same name, same count).
5. Remove the `pending` field from every case of `conformance/ico`, with Global Constraints' rule for a failing case. Fill A6, A7, A14 and A37 in the acceptance file; A38 calls this task's PNG-entry test and Task 11's payload tests.

- [ ] **Step 4: Run test to verify it passes**

Run: `$CAP tools/test.sh --project core --timeout 1200 "IcoDecodeTests|IconDirectoryTests|ConformanceTests|SimpleManifestGuardTests|CheckRegistryTests|SimpleFormatsAcceptanceTests" && ! rg -q '"pending"' tests/assets/verification/conformance/ico/manifest.json`, then `csharpier format` on the changed files
Expected: PASS; `rg` finds no `pending` field in `ico`'s manifest. (`tools/gates/conformance_pending.py` exits 2 until every corpus directory has its codec folder, so it runs first in Task 25.)

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Ico tests/Darkraise.Tests/Imaging tests/Darkraise.AotTests/Modules/CodecChecks.cs tests/assets/verification/conformance/ico
git commit -m "feat(ico): decode icon and cursor frames"
```

### Task 14: TGA decoder

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Tga/TgaCodec.cs`, `TgaHeader.cs`, `TgaRle.cs`
- Create: `tests/Darkraise.Tests/Imaging/Codecs/Tga/TgaFiles.cs` (the builder), `TgaDecodeTests.cs`
- Modify: `tests/assets/verification/conformance/tga/manifest.json` (the `pending` marks removed)
- Modify: `tests/Darkraise.AotTests/Modules/CodecChecks.cs`, `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs`, `.github/workflows/ci.yml` and `portable-tests.yml` (`--minimum-expected-checks 113`); `simple-formats.acceptance.cs` (A8)

**Interfaces:**
- Consumes: Contracts › Internal units: `CodecCheckpoints` (Task 9); Contracts › Tools: `conformance/tga` and list T (Task 4).
- Produces: Contracts › Public API: `TgaCodec` with `Decode`; Contracts › Warning codes: `tga.truncated`, `tga.corrupt-rle`.

**Items:** 3
**Depends on:** Task 13
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `TgaDecodeTests.cs::Types_and_depths_decode_to_their_formats` (unit, theory): type 2 at 24 bits, the bytes `10 20 30`, gives `Bgra8` `10 20 30 FF`; at 32 bits `10 20 30 80` gives `10 20 30 80`; at 16 bits the word `0xFC00` gives red 255, green 0, blue 0, alpha 255 and the word `0x4000` gives the red value list T (h) records for the 5-bit value 16 (list T (a): the top bit ignored); type 3 at 8 bits gives `Gray8` `7F` for `7F`; type 3 at 16 bits gives `GrayAlpha8` `7F 80` for `7F 80`; type 1 at 8 bits with a 24-bit map gives the entries, opaque; types 9, 10 and 11 give the same pixels as their raw twins; fails today because `TgaCodec` does not exist.
- `...::The_four_origins_are_honoured` (unit, theory, list T (c)): a 2×2 file whose stored pixels are 1, 2, 3, 4 decodes to the rows (3, 4)/(1, 2) for bottom-left, (4, 3)/(2, 1) for bottom-right, (1, 2)/(3, 4) for top-left and (2, 1)/(4, 3) for top-right.
- `...::A_packet_crosses_a_row_end` (unit, list T (e)): a 3×2 top-left type-10 file with a run packet of 4 pixels X and a raw packet of Y, Z decodes to X X X / X Y Z.
- `...::A_bottom_up_RLE_file_decodes_band_by_band` (unit): a 2×600 bottom-left type-11 file whose stored row `r` is a run of the value `r % 251` decodes with row `y` holding `(599 - y) % 251`.
- `...::A_colour_map_may_start_past_zero` (unit, list T (d)): with a first index of 2 and two entries E0 and E1, the indices 2, 3, 1, 4 decode to E0, E1, opaque black, opaque black.
- `...::The_attributes_type_decides_alpha` (unit, theory, list T (b)): a 32-bit pixel with alpha `80` in a file with a footer and an extension area decodes with alpha 255 for the attributes types 0, 1 and 2 and with `80` for 3 and 4 (type 4's colour samples as stored); with no footer it keeps `80`.
- `...::Refusals_are_typed` (unit, theory, list T (f), (g)): types 32 and 33 and non-zero interleave bits throw `UnsupportedFormatException`; type 0, type 4, a type-1 file with colour map type 0, a pixel depth of 12, a zero width, a file of 10 bytes and a colour map cut by the end of the file throw `MalformedFileException`.
- `...::Cut_and_corrupt_pixel_data_recover` (unit, theory): a raw 4×4 24-bit top-left file cut 30 bytes into its pixels keeps 10 pixels, zeroes the rest (`00 00 00 00`) and adds one `tga.truncated` ending `at byte 48`, which `Identify` reports too; a type-10 file cut inside a packet does the same with a warning only `Decode` reports; a 2×1 type-10 file whose run packet holds 5 pixels keeps 2 and adds `tga.corrupt-rle`; a file complete up to its last pixel with no footer has no warning.
- `...::Sniffing_needs_the_extension` (unit, theory): `Sniff` is false for every input; `SniffWithHint` is true for a plausible header with `.tga`, `.icb`, `.vda` and `.vst`, and false with `.png`, with a depth of 12, with type 0 and with a zero width.
- `...::Limits_are_checked_before_allocation` (unit, theory): 65,535×65,535 with default limits, and 100×100 at 32 bits with `MaxDecompressedBytes` 39,999, throw `ImageLimitExceededException` from `Identify` or `Decode` with no `CodecBuffers.AcquiredForTests` call above 65,536.
- `...::Cancellation_is_checked_per_band_and_per_megabyte` (unit): a 1×600 raw file reports `tga.band` at rows 0, 256 and 512; on a bottom-left 8-bit type-11 file of 4,096×1,100 written as raw packets of 128 pixels (129 bytes each, 4,540,800 bytes), a recording hook that never cancels sees `tga.rle-scan` at exactly 1,048,641, 2,097,282, 3,145,923 and 4,194,564, and a hook cancelling at the second `tga.rle-scan` call sees exactly two such calls and `Decode` throws `OperationCanceledException`.
- `...::Identify_reads_the_header_the_map_size_and_the_footer` (unit): over a `RecordingByteSource`, `Identify` of a 100×100 file with a footer and an extension area reads only inside the first 18 bytes plus the image id, the last 26 bytes and the extension area's 495 bytes.
- `ConformanceTests.cs::Case` (integration, existing theory): every row of `conformance/tga` passes once its `pending` mark is removed.

- [ ] **Step 2: Run test to verify it fails**

Run: `$CAP tools/test.sh --project core --timeout 900 "TgaDecodeTests"`
Expected: FAIL (compile error: `TgaCodec` is not defined).

- [ ] **Step 3: Implement**

1. `TgaHeader`: the 18-byte header, the image id (skipped), the colour-map specification, and the footer and extension area (read only for the attributes type). Validation and typed refusals as Step 1 lists them; `CheckImage` and the delivered-bytes charge before any buffer.
2. `TgaCodec`: `Format` per spec §2's table; `Sniff` always false and `SniffWithHint` as spec §2 states it (its XML documentation says that a TGA whose first bytes pass the cursor test is read as a cursor); `Identify`; `Decode` in bands of at most 256 rows delivering `Bgra8`, `Gray8` or `GrayAlpha8` (spec Decision 7), with the four origins, colour maps of 15 to 32 bits (list T (d)), list T (a) and (b), and the 5-bit widening list T (h) records in `simple_lists.json`. `Capabilities` is `Decode`; `Encode` throws `NotSupportedException` until Task 22.
3. `TgaRle`: packets of up to 128 pixels that may cross row ends; for a bottom-up file the band-start pass of spec §3 (one pass records each band's start, then each band is decoded alone), checking the token once per 1,048,576 bytes at the packet boundaries Contracts › Internal units defines (`tga.rle-scan`) and once per band (`tga.band`).
4. Recovery by Global Constraints: `tga.truncated` (structural for a raw file), `tga.corrupt-rle`.
5. NativeAOT guards by the guard steps of Contracts › Fuzz, bench, AOT: `TgaCodec` in `CodecChecks.Codecs`, the check `("Imaging/Codecs/Tga", "TGA decodes")` (a 2×2 type-10 file), the module in `RequiredModules`, the count 113.
6. Remove the `pending` field from every case of `conformance/tga` (Global Constraints' rule for a failing case). Fill A8.

- [ ] **Step 4: Run test to verify it passes**

Run: `$CAP tools/test.sh --project core --timeout 1200 "TgaDecodeTests|ConformanceTests|SimpleManifestGuardTests|CheckRegistryTests|ModuleGuardTests|AotWorkflowTests|CodecDocumentationTests|SimpleFormatsAcceptanceTests" && ! rg -q '"pending"' tests/assets/verification/conformance/tga/manifest.json`, then `csharpier format` on the changed files
Expected: PASS; `rg` finds no `pending` field in `tga`'s manifest. (`tools/gates/conformance_pending.py` exits 2 until every corpus directory has its codec folder, so it runs first in Task 25.)

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Tga tests/Darkraise.Tests/Imaging tests/Darkraise.AotTests/Modules/CodecChecks.cs tests/Darkraise.Tests/Aot .github/workflows tools/tests/test_workflows.py tests/assets/verification/conformance/tga
git commit -m "feat(tga): decode TGA images"
```

### Task 15: PNM, PAM and PFM decoder

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Pnm/PnmCodec.cs`, `PnmHeader.cs`
- Create: `tests/Darkraise.Tests/Imaging/Codecs/Pnm/PnmFiles.cs` (the builder), `PnmDecodeTests.cs`
- Modify: `tests/assets/verification/conformance/pnm/manifest.json` (the `pending` marks removed)
- Modify: `tests/Darkraise.AotTests/Modules/CodecChecks.cs`, `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs`, `.github/workflows/ci.yml` and `portable-tests.yml` (`--minimum-expected-checks 114`); `simple-formats.acceptance.cs` (A9)

**Interfaces:**
- Consumes: Contracts › Internal units: `CodecCheckpoints` (Task 9); Contracts › Tools: `conformance/pnm` and list N (Task 4).
- Produces: Contracts › Public API: `PnmCodec` with `Decode`; Contracts › Warning codes: `pnm.truncated`, `pnm.corrupt-sample`.

**Items:** 4
**Depends on:** Task 14
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `PnmDecodeTests.cs::Plain_and_raw_forms_decode` (unit, theory): `P1\n3 1\n101` gives `Gray8` `00 FF 00` (list N (a): digits need no whitespace); `P4` 9×1 with the bytes `80 80` gives `00` then seven `FF` then `00`; `P2 2 1 15` with `0 15` gives `00 FF`; `P5 1 1 1023` with the bytes `02 00` gives `Gray16` 32800; `P3` and `P6` at maxval 255 give `Rgb8` with the samples as stored; `P6` at maxval 65,535 gives `Rgb16` with each big-endian pair as one sample; fails today because `PnmCodec` does not exist.
- `...::Maxvals_scale_by_the_formula` (unit, theory of maxval, sample, result): (1, 1, 255), (7, 1, 36), (15, 7, 119), (255, 200, 200), (1023, 512, 32800), (65535, 40000, 40000).
- `...::Pam_depths_give_their_formats` (unit, theory, list N (c)): depth 1, 2, 3 and 4 at maxval 255 give `Gray8`, `GrayAlpha8`, `Rgb8`, `Rgba8`, and at maxval 65,535 the 16-bit formats, whatever `TUPLTYPE` says; `TUPLTYPE BLACKANDWHITE` with maxval 1 gives 0 and 255 for the samples 0 and 1; depth 5 throws `UnsupportedFormatException`.
- `...::Pfm_rows_come_out_top_down_as_stored` (unit, theory, list N (d)): `PF` 2×2 with scale `-1.0` and the stored floats 1 to 6 then 7 to 12 gives the float RGB rows 7 to 12 then 1 to 6; the same values stored big-endian with scale `1.0` give the same floats; scale `-2.5` gives the stored values unmultiplied; `Pf` gives float gray; a scale of `0`, `nan` or `inf` throws `MalformedFileException`.
- `...::Headers_take_comments_and_any_whitespace` (unit, theory): `P6\n# a comment\n2\t1\r\n255\n` reads as 2×1; a header with a 70,000-byte comment, `P6 0 1 255`, a maxval of 0 or 65,536, and a file that ends inside its header (`P6 2`) throw `MalformedFileException`; `Sniff` is true for `P1` to `P7`, `PF` and `Pf` followed by a whitespace byte and false for `P8 ` and `P6X`.
- `...::Data_after_the_first_image_is_ignored` (unit, list N (e)): a 1×1 `P6` followed by a second `P6` image decodes 1×1 with no warning.
- `...::Cut_and_corrupt_samples_recover` (unit, theory): a raw 2×2 `P6` cut after 6 of its 12 sample bytes keeps two pixels, zeroes two and adds one `pnm.truncated` naming the offset, which `Identify` reports too; a plain `P2` that ends after two of four samples does the same with a decode-only warning; a `Pf` 1×2 cut after one row keeps the bottom image row and leaves the top row `0.0f` (structural); `P2 3 1 255` with the tokens `10 x 300` gives `0A 00 FF` and exactly one `pnm.corrupt-sample` naming the offset of `x`.
- `...::Limits_are_checked_before_allocation` (unit, theory): `P6 70000 1 255`, `P6 60000 60000 255` and a 100×100 `P6` with `MaxDecompressedBytes` 29,999 throw `ImageLimitExceededException` with no `CodecBuffers.AcquiredForTests` call above 65,536.
- `...::Cancellation_is_checked_per_band_and_per_megabyte` (unit): a 1×600 `P5` reports `pnm.band` at rows 0, 256 and 512; `Identify` reports `pnm.header` once; on the header `P2 1 1 255` and one newline, then 3,145,728 spaces, then `7` (positions count from the first space), a recording hook that never cancels sees `pnm.token` at exactly 1,048,576, 2,097,152 and 3,145,728 and the pixel decodes as 7, and a hook cancelling at the second `pnm.token` call sees exactly two such calls and `Decode` throws `OperationCanceledException`.
- `...::Identify_reads_only_the_header` (unit): over a `RecordingByteSource`, `Identify` of a 1,000×1,000 `P6` reads nothing at or past offset 65,536.
- `ConformanceTests.cs::Case` (integration, existing theory): every row of `conformance/pnm` passes once its `pending` mark is removed.

- [ ] **Step 2: Run test to verify it fails**

Run: `$CAP tools/test.sh --project core --timeout 900 "PnmDecodeTests"`
Expected: FAIL (compile error: `PnmCodec` is not defined).

- [ ] **Step 3: Implement**

1. `PnmHeader`: whitespace-separated tokens with `#` comments, reading at most 65,536 bytes (a longer header is `MalformedFileException`); `P7`'s `WIDTH`, `HEIGHT`, `DEPTH`, `MAXVAL`, `TUPLTYPE`, `ENDHDR` lines; PFM's size line and scale. Checks the token once (`pnm.header`).
2. `PnmCodec`: `Format` per spec §2's table (id `pnm`); `Sniff`; `Identify`; `Decode` in bands of at most 256 rows delivering what the file stores (spec Decision 7), samples scaled by `(v × full + maxval / 2) / maxval` in integer arithmetic, two-byte samples most significant first, PBM bits packed most significant first with 1 as black, PFM rows read from the end of the data backwards so the image is delivered top-down, in host byte order, unscaled. Only the first image is read. `Capabilities` is `Decode`; `Encode` throws `NotSupportedException` until Task 23.
3. Plain forms: a tokenizer that checks the token once per 1,048,576 bytes consumed, whitespace and comments included, at the positions Contracts › Internal units defines (`pnm.token`); a non-numeric token reads as 0 and a sample above maxval is clamped, with one `pnm.corrupt-sample` for the first such token.
4. Recovery by Global Constraints: `pnm.truncated` (structural for raw PNM and PFM).
5. NativeAOT guards by the guard steps of Contracts › Fuzz, bench, AOT: the check `("Imaging/Codecs/Pnm", "PNM decodes")` (a `P6` and a `Pf`), the count 114.
6. Remove the `pending` field from every case of `conformance/pnm` (Global Constraints' rule for a failing case). Fill A9.

- [ ] **Step 4: Run test to verify it passes**

Run: `$CAP tools/test.sh --project core --timeout 1200 "PnmDecodeTests|ConformanceTests|SimpleManifestGuardTests|CheckRegistryTests|ModuleGuardTests|AotWorkflowTests|CodecDocumentationTests|SimpleFormatsAcceptanceTests" && ! rg -q '"pending"' tests/assets/verification/conformance/pnm/manifest.json`, then `csharpier format` on the changed files
Expected: PASS; `rg` finds no `pending` field in `pnm`'s manifest. (`tools/gates/conformance_pending.py` exits 2 until every corpus directory has its codec folder, so it runs first in Task 25.)

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Pnm tests/Darkraise.Tests/Imaging tests/Darkraise.AotTests/Modules/CodecChecks.cs tests/Darkraise.Tests/Aot .github/workflows tools/tests/test_workflows.py tests/assets/verification/conformance/pnm
git commit -m "feat(pnm): decode PNM, PAM and PFM images"
```

### Task 16: QOI decoder and its origin header

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Qoi/QoiCodec.cs`
- Create: `tests/Darkraise.Tests/Imaging/Codecs/Qoi/QoiFiles.cs` (the builder), `QoiDecodeTests.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs` (`Ported`), `THIRD-PARTY-NOTICES.md`
- Modify: `tests/assets/verification/conformance/qoi/manifest.json`, `conformance/qoi-suite/manifest.json` (the `pending` marks removed)
- Modify: `tests/Darkraise.AotTests/Modules/CodecChecks.cs`, `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs`, `.github/workflows/ci.yml` and `portable-tests.yml` (`--minimum-expected-checks 115`); `simple-formats.acceptance.cs` (A10, A33)

**Interfaces:**
- Consumes: Contracts › Internal units: `CodecCheckpoints` (Task 9); Contracts › Tools: `conformance/qoi`, `conformance/qoi-suite`, list Q and the `qoi.h` pin (Tasks 1, 4, 5).
- Produces: Contracts › Public API: `QoiCodec` with `Decode`; Contracts › Warning codes: `qoi.truncated`.

**Items:** 5
**Depends on:** Task 15
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `QoiDecodeTests.cs::Every_chunk_type_decodes` (unit): an 8×1, 4-channel file with the chunks `FE 10 20 30`, `FF 01 02 03 80`, `79`, `A5 7A`, `C1`, `15`, `22` and the end marker decodes to the `Rgba8` pixels (16, 32, 48, 255), (1, 2, 3, 128), (2, 2, 2, 128), (6, 7, 9, 128), (6, 7, 9, 128), (6, 7, 9, 128), (16, 32, 48, 255), (1, 2, 3, 128) with no warning; the same file without its end marker gives the same pixels and no warning (list Q (c)); fails today because `QoiCodec` does not exist.
- `...::Three_channels_deliver_Rgb8_and_still_track_alpha` (unit, list Q (b)): a 2×1, 3-channel file with the chunks `FF 01 02 03 80` and `22` decodes to the `Rgb8` pixels (1, 2, 3), (1, 2, 3) (index 34 is the hash of the pixel with alpha 128).
- `...::The_state_starts_as_qoi_h_starts_it` (unit, theory, list Q (a)): a 4-channel file whose first chunk is `C0` gives (0, 0, 0, 255); one whose first chunk is `00` gives (0, 0, 0, 0).
- `...::Bad_headers_are_malformed` (unit, theory): 5 channels, colourspace 2, a zero width and a 13-byte file throw `MalformedFileException`; `Sniff` is true for `qoif` and false for `qoig`.
- `...::A_cut_stream_keeps_its_pixels` (unit, theory): a 4×1, 4-channel file with two `FE` chunks and nothing after keeps two pixels, leaves two `00 00 00 00` and adds one `qoi.truncated` ending `at byte 22`, which `Identify` does not report; cut inside the second chunk's bytes it keeps one pixel; the 3-channel twin leaves `00 00 00`.
- `...::Limits_are_checked_before_allocation` (unit, theory): a header of 65,535×65,535 with default limits, and 100×100 at 4 channels with `MaxDecompressedBytes` 39,999, throw `ImageLimitExceededException` with no `CodecBuffers.AcquiredForTests` call above 65,536.
- `...::Cancellation_is_checked_per_band_and_per_megabyte` (unit): a 1×600 file reports `qoi.band` at rows 0, 256 and 512; on a 1,024×512 file written as `FF` chunks (5 bytes each, 2,621,440 bytes, 1,310,720 per band), a recording hook that never cancels sees `qoi.band` at rows 0 and 256 and `qoi.run` at exactly 1,048,580 and 2,097,160 (the band check does not reset the byte count), and a hook cancelling at the second `qoi.run` call sees exactly two such calls and `Decode` throws `OperationCanceledException`.
- `...::Identify_reads_fourteen_bytes` (unit): over a `RecordingByteSource`, `Identify` reads nothing at or past offset 14.
- `PortedFileHeaderTests.cs` (existing theory over `Ported`, one added row): `Imaging/Codecs/Qoi/QoiCodec.cs` carries the origin header naming `qoi.h`, the commit `conformance/qoi/source.json` pins and the attestation line, and `THIRD-PARTY-NOTICES.md` names the file; fails today because the row and the file are missing.
- `ConformanceTests.cs::Case` (integration, existing theory): every row of `conformance/qoi` and, materialized, of `conformance/qoi-suite` passes once its `pending` mark is removed.

- [ ] **Step 2: Run test to verify it fails**

Run: `$CAP tools/test.sh --project core --timeout 900 "QoiDecodeTests|PortedFileHeaderTests"`
Expected: FAIL (compile error: `QoiCodec` is not defined).

- [ ] **Step 3: Implement**

1. `QoiCodec.cs` opens with the origin header of Global Constraints: `// Origin: https://github.com/phoboslab/qoi/blob/<commit>/qoi.h`, `// Version: <commit>, ported to C#.`, `// Licence: MIT (THIRD-PARTY-NOTICES.md).`, and the attestation line in the wording of the ported files under `Codecs/WebP/`, dated 2026-12-07 (the owner approved the port with the spec, Decision 14). Add the `Ported` row and the notices entry `## QOI: the reference implementation` (the path, the origin and commit, the MIT licence text verbatim).
2. Decode, a port of `qoi_decode`: the 14-byte header (channels 3 or 4, colourspace 0 or 1, a non-zero size; `CheckImage` and the delivered-bytes charge first), then the chunk stream with the 64-entry index and the starting state of list Q (a), delivered as `Rgb8` or `Rgba8` in bands of at most 256 rows. Unlike `qoi.h`, an input that ends before the last pixel leaves the remaining pixels zero and adds `qoi.truncated`; the end marker is not required. The token is checked once per band (`qoi.band`) and once per 1,048,576 input bytes at the chunk boundaries Contracts › Internal units defines (`qoi.run`). `Capabilities` is `Decode`; `Encode` throws `NotSupportedException` until Task 24.
3. NativeAOT guards by the guard steps of Contracts › Fuzz, bench, AOT: the check `("Imaging/Codecs/Qoi", "QOI decodes")` (the file of `Every_chunk_type_decodes`), the count 115.
4. Remove the `pending` field from every case of `conformance/qoi`; materialize `qoi-suite`, run it with `DARKRAISE_CONFORMANCE_GATES=commit,nightly` and remove its marks (Global Constraints' rule for a failing case). Fill A10 and A33.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 3600 python3 tools/conformance/generate.py qoi-suite --materialize tests/assets/verification/conformance/qoi-suite && DARKRAISE_CONFORMANCE_GATES=commit,nightly $CAP tools/test.sh --project core --timeout 1800 "QoiDecodeTests|PortedFileHeaderTests|ConformanceTests|SimpleManifestGuardTests|CheckRegistryTests|ModuleGuardTests|AotWorkflowTests|CodecDocumentationTests|SimpleFormatsAcceptanceTests" && ! rg -q '"pending"' tests/assets/verification/conformance/qoi/manifest.json tests/assets/verification/conformance/qoi-suite/manifest.json`, then `csharpier format` on the changed files
Expected: PASS; `rg` finds no `pending` field in `qoi` or `qoi-suite`'s manifest. (`tools/gates/conformance_pending.py` exits 2 until every corpus directory has its codec folder, so it runs first in Task 25.)

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Qoi tests/Darkraise.Tests/Imaging tests/Darkraise.AotTests/Modules/CodecChecks.cs tests/Darkraise.Tests/Aot .github/workflows tools/tests/test_workflows.py tests/assets/verification/conformance/qoi tests/assets/verification/conformance/qoi-suite THIRD-PARTY-NOTICES.md
git commit -m "feat(qoi): decode QOI images"
```

### Task 17: Default registry, detection, cross-format guards and engine open

**Files:**
- Modify: `src/Darkraise/Imaging/Codecs/CodecRegistry.cs` (`CreateDefault()` and its XML documentation)
- Modify: `tests/Darkraise.AotTests/Modules/CodecChecks.cs` (the `Registry` check's built-in list)
- Create: `tests/Darkraise.Tests/Imaging/Codecs/SimpleFormatsCrossTests.cs`, `tests/Darkraise.Tests/Imaging/Formats/SimpleFormatsOpenTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/CodecRegistryResolutionTests.cs`; the registry files Task 7's inventory names for this task; `simple-formats.acceptance.cs` (A1, A3, A11, A12, A13, A16's corpus half, A17, A24, A31, A35)

**Interfaces:**
- Consumes: the six decoders (Tasks 8 to 16); Contracts › Test support: `RecordingByteSource`, `SimpleCorpus`.
- Produces: a default registry holding the six codecs.

**Items:** 1, 2, 3, 4, 5
**Depends on:** Task 16
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `CodecRegistryResolutionTests.cs::Default_registry_detects_the_simple_formats` (unit, theory, A17): `CodecRegistry.CreateDefault()` resolves a minimal BMP, ICO, CUR, PNM and QOI file from content with no hint to `BmpCodec`, `IcoCodec`, `CurCodec`, `PnmCodec` and `QoiCodec`; a type-2 TGA with a zero colour-map specification resolves to `TgaCodec` with the hint `.tga` and to no codec with no hint (never to `CurCodec`); a TGA whose first 22 bytes pass the cursor test resolves to `CurCodec` even with the hint `.tga`; fails today because the registry holds none of the five new codecs.
- `...::Simple_codecs_are_found_by_id_and_extension` (unit, theory over spec §2's table, A35): each codec's `Format` holds exactly the id, extensions and MIME types of its row, and the default registry finds that codec by its id and by each extension; fails today.
- `SimpleFormatsCrossTests.cs::Identify_agrees_with_decode_on_every_case` (integration, `Category=Conformance`, theory over the decode cases of the five corpora, A3): `Identify`'s size, pixel format, `FrameCount` and structural warnings (Contracts › Warning codes) equal those `Decode` returns; over a `RecordingByteSource`, `Identify`'s reads lie inside the ranges of spec §3's Identify paragraph for the format (BMP: the first 2,048 bytes, the profile, the payload slice; ICO and CUR: the directory and at most 40 bytes of each entry; TGA: the header, image id, footer and extension area; PNM: the first 65,536 bytes; QOI: 14 bytes).
- `...::Damaged_and_refused_cases_fail_only_with_typed_exceptions` (integration, `Category=Conformance`, theory, A16): every case with `warnings` or a `refuse` outcome, and every file an `excluded` entry names, either decodes or throws `MalformedFileException`, `UnsupportedFormatException` or `ImageLimitExceededException`.
- `...::Parallel_decodes_equal_serial_decodes` (integration, `Category=Conformance`, theory over the six codecs, A24): one codec instance decoding 8 different corpus files on 8 threads returns the pixels of 8 serial decodes.
- `SimpleFormatsOpenTests.cs::DocumentManager_opens_each_format` (integration, theory over the six formats, A31): `engine.Documents.OpenAsync` on a file the format's builder wrote gives a document of the file's size and pixels; a four-image ICO opens as its 256-pixel image with exactly one `FirstFrameOnly` warning; a BMP cut inside its pixels opens with a `RecoveredCorruptData` warning whose text contains `bmp.truncated`; fails today with the registry's unknown-format failure.

- [ ] **Step 2: Run test to verify it fails**

Run: `$CAP tools/test.sh --project core --timeout 900 "CodecRegistryResolutionTests|SimpleFormatsCrossTests|SimpleFormatsOpenTests"`
Expected: FAIL (no codec for `ico`, `cur`, `tga`, `pnm`, `qoi`).

- [ ] **Step 3: Implement**

1. `CreateDefault()` adds `IcoCodec`, `CurCodec`, `TgaCodec`, `PnmCodec` and `QoiCodec` after the existing five, at `CodecPriority.Default`; its XML documentation lists them. `AddWindowsCodecs` is unchanged.
2. The AOT `Registry` check's built-in list and `Find` requirements take the five codecs (`CheckRegistryTests.Every_check_passes_under_the_jit` runs it).
3. Update the tests Task 7's inventory assigns to this task (assertions that the default registry holds exactly five codecs, or that one of these formats has no decoder). The Win32UI files among them are not built on the dev host; Task 30's `windows=true` dispatch runs them.
4. Fill the acceptance facts: A1 (`ConformanceTests` rows of the five corpora and `SimpleManifestGuardTests`), A3, A11 (each format's cut and corrupt tests of Tasks 9, 10, 13 to 16), A12 (each format's refusal theories), A13 (each format's limit theories and Task 12's overlap test), A16's corpus half (the fact keeps `Skip = "Task 26"` for the seeds), A17, A24, A31, A35.

- [ ] **Step 4: Run test to verify it passes**

Run: `$CAP tools/test.sh --project core --timeout 1800 "CodecRegistry|SimpleFormatsCrossTests|SimpleFormatsOpenTests|CheckRegistryTests|CodecArchitectureAcceptanceTests|BuiltInCodecOpenTests|SimpleFormatsAcceptanceTests"`, then `csharpier format` on the changed files
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/CodecRegistry.cs tests/Darkraise.Tests/Imaging tests/Darkraise.AotTests/Modules/CodecChecks.cs tests/Darkraise.Win32UI.Tests/Imaging
git commit -m "feat(codecs): register the simple format codecs"
```

### Task 18: Shared palette enums

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/PaletteQuantizer.cs`, `src/Darkraise/Imaging/Codecs/PaletteDither.cs`
- Delete: `src/Darkraise/Imaging/Codecs/Gif/GifQuantizerKind.cs`, `src/Darkraise/Imaging/Codecs/Gif/GifDither.cs`
- Modify: `tools/conformance/gif-encode-host/Program.cs`
- Modify: the 17 other files under `src` and `tests` that name the two enums (Assumptions lists them: `Codecs/Gif/GifEncoder.cs`, `GifEncoderOptions.cs`, `GifPaletteBuilder.cs`, `Formats/Export/ExportService.cs`, `src/Darkraise/Imaging/README.md`, `CodecChecks.cs`, `GifEncodeCorpus.cs`, `CodecDocumentationTests.cs`, the six GIF test files, `ExportServiceGifWebPTests.cs` and the two GIF acceptance files)

**Interfaces:**
- Consumes: nothing.
- Produces: Contracts › Public API: `PaletteQuantizer`, `PaletteDither`.

**Depends on:** Task 17
**Evaluation:** files 1 - spec 1 - coupling 3 - risk 2 = 7

- [ ] **Step 1: No new test, because the rename changes no behaviour: `tests/Darkraise.Tests/Imaging/Conformance/EncodeConformanceTests.cs::Gif_encodes_to_its_recorded_hash` fails on any change to the GIF encoder's bytes, and the compiler fails on a missed use**

- [ ] **Step 2: Run the existing checks before the change**

Run: `$CAP tools/test.sh --project core --timeout 1200 "Gif"`
Expected: PASS (the baseline).

- [ ] **Step 3: Implement**

1. `public enum PaletteQuantizer { MedianCut = 0, Wu = 1 }` and `public enum PaletteDither { None = 0, FloydSteinberg = 1, Ordered = 2 }` in namespace `Darkraise.Imaging.Codecs`, each with the XML documentation of the enum it replaces, reworded for any palette encoder.
2. Delete the two GIF enum files and replace every use: `rg -l 'GifQuantizerKind|GifDither' src tests samples tools` lists the files (20 on 2026-12-07: 19 under `src` and `tests`, and `tools/conformance/gif-encode-host/Program.cs`, which no local build compiles) and must print nothing afterwards. No shim and no `[Obsolete]` alias (spec Decision 9). Member names and numeric values are unchanged, so `conformance/gif-encode/encode.json` is not regenerated.
3. `Codecs/Gif/` is listed by the `gif-decode` fuzz target: note in register row 6 that Task 30 owes one `gif-decode` campaign (`bash <plugin-root>/scripts/register set docs/dforge/registers/2026-12-07-simple-formats.md 6 planned --note "Task 18 changed Codecs/Gif: one gif-decode campaign in Task 30"`).

- [ ] **Step 4: Run the checks after the change**

Run: `rg -l 'GifQuantizerKind|GifDither' src tests samples tools; $CAP tools/test.sh --project core --timeout 1200 "Gif|ExportService|CodecDocumentationTests|CheckRegistryTests"`, then `csharpier format` on the changed files
Expected: `rg` prints nothing; PASS, the GIF encode hashes unchanged.

- [ ] **Step 5: Commit**

```bash
git add -u src tests tools/conformance/gif-encode-host
git add src/Darkraise/Imaging/Codecs/PaletteQuantizer.cs src/Darkraise/Imaging/Codecs/PaletteDither.cs
git add -f docs/dforge/registers/2026-12-07-simple-formats.md
git commit -m "refactor(codecs): share the palette enums"
```

### Task 19: PaletteReducer

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/PaletteReducer.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/PaletteReducerTests.cs`

**Interfaces:**
- Consumes: Contracts › Public API: `PaletteQuantizer`, `PaletteDither` (Task 18); the internal `GifQuantizer`, `GifWuQuantizer` and `GifOrderedDither` of `Codecs/Gif/`, unchanged.
- Produces: Contracts › Internal units: `PaletteReducer.Reduce`, `PaletteResult`.

**Depends on:** Task 18
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `PaletteReducerTests.cs::Colours_that_fit_keep_first_appearance_order` (unit): the pixels `0x0000FF`, `0x00FF00`, `0x0000FF`, `0xFF0000` (`0x00RRGGBB`), 4×1, with 256 colours give `Exact` true, `Count` 3, `Palette` starting `00 00 FF`, `00 FF 00`, `FF 00 00` and `Indices` `0, 1, 0, 2`; fails today because the type does not exist.
- `...::No_slot_is_reserved` (unit): 256 distinct colours with 256 colours give `Exact` true and `Count` 256; 16 distinct colours with 16 give `Count` 16; 2 with 2 give `Count` 2.
- `...::More_colours_than_slots_reduce` (unit, theory over both quantizers and the three dithers): 257 distinct colours (a gray ramp and one red) with 256 colours give `Exact` false, a `Count` of at most 256 and every index below `Count`; with `PaletteDither.None` each index is the palette's nearest entry to its pixel (`GifQuantizer.Nearest`).
- `...::The_palette_is_the_GIF_quantizer's` (unit, theory over both quantizers): for a 33×65 image of seeded noise and 16 colours, `Palette` and `Count` equal those of `GifQuantizer.Reduce` or `GifWuQuantizer.Reduce` on the image's histogram with 16 entries.
- `...::Bad_arguments_throw` (unit, theory): 0, 1 and 257 colours throw `ArgumentOutOfRangeException`; a pixel span whose length is not `width × height` throws `ArgumentException`; a cancelled token throws `OperationCanceledException`.

- [ ] **Step 2: Run test to verify it fails**

Run: `$CAP tools/test.sh --project core --timeout 900 "PaletteReducerTests"`
Expected: FAIL (compile error: `PaletteReducer` is not defined).

- [ ] **Step 3: Implement**

1. `PaletteReducer.Reduce` and `PaletteResult` as Contracts › Internal units give them. One pass counts the distinct colours in order of first appearance; when they fit `maxColors` the palette is exactly those colours and `Exact` is true.
2. Otherwise build the histogram as `GifColorCount` values and call `GifQuantizer.Reduce` or `GifWuQuantizer.Reduce` with `maxColors` entries, then map the pixels with `GifQuantizer.Diffuse` (Floyd–Steinberg), `GifOrderedDither.Map` (ordered, origin 0, 0) or the nearest entry (none), with every pixel drawn and no transparent index. Nothing under `Codecs/Gif/` changes: if a member this needs is private there, stop and rule through the ladder rather than edit the folder (the spec freezes the folder).
3. The token is checked by the calls that already take it and once per 256 rows of the mapping pass.

- [ ] **Step 4: Run test to verify it passes**

Run: `$CAP tools/test.sh --project core --timeout 900 "PaletteReducerTests|GifQuantizerTests|GifPaletteBuilderTests"`, then `csharpier format` on the changed files
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/PaletteReducer.cs tests/Darkraise.Tests/Imaging/Codecs/PaletteReducerTests.cs
git commit -m "feat(codecs): add the shared palette reducer"
```

### Task 20: BMP encoder

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Bmp/BmpEncoder.cs`, `BmpEncoderOptions.cs`, `BmpDepth.cs`
- Modify: `src/Darkraise/Imaging/Codecs/Bmp/BmpCodec.cs` (`Capabilities`, `EncodeFormats`, `Encode`)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Bmp/BmpEncoderTests.cs`; `simple-formats.acceptance.cs` (A18, A5)

**Interfaces:**
- Consumes: Contracts › Internal units: `PaletteReducer` (Task 19), `CodecCheckpoints` (Task 9); the BMP decoder (Tasks 8 to 11).
- Produces: Contracts › Public API: `BmpEncoderOptions`, `BmpDepth`; `BmpCodec` with `Decode | Encode`.

**Items:** 1
**Depends on:** Task 19
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `BmpEncoderTests.cs::Each_depth_decodes_back` (unit, theory, A18): from a 33×65 `Bgra8` image, `Rgb24` of an opaque image, `Argb32` of one with alpha (and of a fully transparent one), `Indexed8` and `Indexed4` of 16 colours and `Indexed1` of 2 colours decode back through `BmpCodec` to the input exactly; `Indexed8` of 257 colours decodes to the image `PaletteReducer.Reduce` gives; `Rgb555` decodes each channel `v` to `((v >> 3) << 3) | (v >> 5)` and `Rgb565` decodes green to `((g >> 2) << 2) | (g >> 6)`; an `Rgba8` frame gives the same bytes as its `Bgra8` twin; fails today with `NotSupportedException`.
- `...::Auto_picks_by_alpha_and_headers_follow_the_depth` (unit, theory): `Auto` writes 24 bits and a 40-byte header for an opaque image and 32 bits for one with a pixel of alpha 254; the info header size is 40 for `Rgb24`, `Rgb555` and the indexed depths, 40 with compression 3 and the masks `F800`, `07E0`, `001F` for `Rgb565`, 108 with compression 3 and the alpha mask `FF000000` for `Argb32`, and 124 with `bV5CSType` `MBED` whenever `Metadata.IccProfile` is set; the height field is positive.
- `...::A_profile_round_trips` (unit, A5): encoding with a 3,000-byte ICC profile and decoding returns it byte for byte.
- `...::Rle_holds_no_delta_and_ends_rows_and_image` (unit, theory over `Indexed4` and `Indexed8`, A36): for a 7×3 image with `Rle`, a walk of the stream finds no `00 02`, exactly three `00 00` codes, each after its row's last pixel, and `00 01` as the last two bytes; the file decodes back exactly.
- `...::Options_refuse_undefined_values` (unit, theory, A23): `Depth = (BmpDepth)99`, `Quantizer = (PaletteQuantizer)9` and `Dither = (PaletteDither)9` throw `ArgumentOutOfRangeException` from the `init` accessor.
- `...::Refused_encodes_write_nothing` (unit, theory, A23, A34): `Rle` with `Rgb24`, `Auto` or `Indexed1`, a `Gray8` frame, an empty sequence and two frames throw `ArgumentException` and leave the output stream's length 0.
- `...::Encoding_checks_cancellation_per_band` (unit, A15): on a 1×600 image a hook cancelling at the first `bmp.encode-band` call sees exactly one and `Encode` throws `OperationCanceledException`.

- [ ] **Step 2: Run test to verify it fails**

Run: `$CAP tools/test.sh --project core --timeout 900 "BmpEncoderTests"`
Expected: FAIL (compile error: `BmpEncoderOptions` is not defined).

- [ ] **Step 3: Implement**

1. `BmpDepth` and `BmpEncoderOptions` as spec §2 gives them (a record deriving from the codecs' options base with its `Metadata`; `init` accessors that validate), XML-documented.
2. `BmpEncoder`: validate the options against the frame first (exactly one frame, `Bgra8` or `Rgba8`; `Rle` only with `Indexed4` or `Indexed8`), then write. Headers and masks per spec §5; rows bottom-up, padded to 4 bytes; `Rgb555` and `Rgb565` keep the top bits of each channel; the indexed depths call `PaletteReducer.Reduce` on the RGB of the pixels with 2, 16 or 256 colours; RLE4 and RLE8 write encoded runs, absolute runs (padded to an even length) and end-of-line and end-of-bitmap codes, never a delta; the ICC profile follows the pixel data with its offset and size in the 124-byte header. The token is checked once per 256 rows (`bmp.encode-band`).
3. `BmpCodec`: `Capabilities` `Decode | Encode`, `EncodeFormats` `[Bgra8, Rgba8]`, `Encode` through `BmpEncoder`.
4. Fill A18 and A5 in the acceptance file.

- [ ] **Step 4: Run test to verify it passes**

Run: `$CAP tools/test.sh --project core --timeout 900 "BmpEncoderTests|BmpCodecTests|CodecDocumentationTests|SimpleFormatsAcceptanceTests"`, then `csharpier format` on the changed files
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Bmp tests/Darkraise.Tests/Imaging
git commit -m "feat(bmp): encode BMP images"
```

### Task 21: ICO and CUR encoder

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Ico/IcoEncoderOptions.cs`, `CurEncoderOptions.cs`, `IconDepth.cs`
- Modify: `src/Darkraise/Imaging/Codecs/Ico/IconFile.cs` (`Write`), `IcoCodec.cs`, `CurCodec.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Ico/IcoEncoderTests.cs`; `simple-formats.acceptance.cs` (A19)

**Interfaces:**
- Consumes: Contracts › Internal units: `IconFile` (Tasks 12, 13), `PaletteReducer` (Task 19), `CodecCheckpoints`.
- Produces: Contracts › Public API: `IcoEncoderOptions`, `CurEncoderOptions`, `IconDepth`; the two codecs with `Encode | MultiFrameEncode`.

**Items:** 2
**Depends on:** Task 20
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `IcoEncoderTests.cs::Frames_are_written_in_the_order_given` (unit, A19): encoding frames of 16, 32, 48 and 256 pixels with default options gives a file whose `IconDirectory.Read` entries are, in file order, those four sizes with `IsPng` false, false, false, true; the frame `IconEntry.Frame` names for entry `k` decodes to input frame `k` exactly; the type word is 1; fails today with `NotSupportedException`.
- `...::PngThreshold_chooses_the_entry_kind` (unit, theory): 48 makes the 48 and 256-pixel entries PNG; `null` writes four BMP entries, the 256-pixel one with the directory bytes 0, 0; a PNG entry's bytes equal `PngCodec`'s encode of that frame with default options; 0 and 257 throw `ArgumentOutOfRangeException` from the accessor.
- `...::Depths_write_their_masks` (unit, theory): at `Rgb24` the alphas 127 and 128 decode back as 0 and 255 with the colours exact; at `Argb32` the mask bit is set exactly where alpha is 0 and the frame decodes back exactly; `Indexed8` of at most 256 RGB colours decodes back to the colours exactly; `Indexed4` and `Indexed1` of more colours decode to `PaletteReducer.Reduce`'s image.
- `...::Cursors_carry_their_hotspots` (unit): `CurCodec` with `Hotspots` (1, 2), (3, 4) for two frames writes type 2 and entries whose `Hotspot` values are those; an empty list writes (0, 0) for each.
- `...::Refused_encodes_write_nothing` (unit, theory, A23, A34): a 257×16 frame, a `Gray8` frame, an empty sequence, a `Hotspots` list of one for two frames and a hotspot of (16, 0) on a 16×16 frame throw `ArgumentException` and leave the stream's length 0; `Depth = (IconDepth)99` throws `ArgumentOutOfRangeException`.
- `...::Encoding_checks_cancellation_per_band` (unit, A15): on one 256×256 BMP-entry frame (`PngThreshold` null), a hook cancelling at the first `ico.encode-band` call sees exactly one and `Encode` throws `OperationCanceledException`.

- [ ] **Step 2: Run test to verify it fails**

Run: `$CAP tools/test.sh --project core --timeout 900 "IcoEncoderTests"`
Expected: FAIL (compile error: `IcoEncoderOptions` is not defined).

- [ ] **Step 3: Implement**

1. `IconDepth`, `IcoEncoderOptions` and `CurEncoderOptions` (deriving from it, adding `Hotspots`) as spec §2 gives them, XML-documented.
2. `IconFile.Write`: validate every frame and option first (`Bgra8` or `Rgba8`, sides of 1 to 256, hotspots inside their frames and one per frame or none), then write the header, one 16-byte entry per frame in the order given (a side of 256 as the byte 0; a cursor's hotspot in the planes and bit-count fields) and the payloads: a PNG entry by `PngCodec` with default options for a frame with a side of at least `PngThreshold`; otherwise a BMP entry at `Depth` (40-byte header with doubled height, palette from `PaletteReducer.Reduce` on RGB alone for the indexed depths, bottom-up colour rows, then the mask: below 32 bits the bit is set where alpha is under 128, at 32 bits where alpha is 0). The token is checked once per 256 rows of a BMP entry (`ico.encode-band`).
3. `IcoCodec` writes type 1 and `CurCodec` type 2; `Capabilities` gains `Encode | MultiFrameEncode`; `EncodeFormats` `[Bgra8, Rgba8]`. `CurCodec` given an `IcoEncoderOptions` writes hotspots of (0, 0).
4. Fill A19.

- [ ] **Step 4: Run test to verify it passes**

Run: `$CAP tools/test.sh --project core --timeout 900 "IcoEncoderTests|IcoDecodeTests|IconDirectoryTests|CodecDocumentationTests|SimpleFormatsAcceptanceTests"`, then `csharpier format` on the changed files
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Ico tests/Darkraise.Tests/Imaging
git commit -m "feat(ico): encode icons and cursors"
```

### Task 22: TGA encoder

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Tga/TgaEncoder.cs`, `TgaEncoderOptions.cs`, `TgaKind.cs`
- Modify: `src/Darkraise/Imaging/Codecs/Tga/TgaCodec.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Tga/TgaEncoderTests.cs`; `simple-formats.acceptance.cs` (A27)

**Interfaces:**
- Consumes: Contracts › Internal units: `PaletteReducer` (Task 19), `CodecCheckpoints`; the TGA decoder (Task 14).
- Produces: Contracts › Public API: `TgaEncoderOptions`, `TgaKind`; `TgaCodec` with `Decode | Encode`.

**Items:** 3
**Depends on:** Task 21
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `TgaEncoderTests.cs::Each_kind_decodes_back` (unit, theory over the kinds, `Rle` and `BottomUp`, A20): `Auto` writes type 2 at 24 bits for an opaque `Bgra8` image, at 32 bits for one with alpha, type 3 at 8 bits for `Gray8` and at 16 bits for `GrayAlpha8`, each decoding back exactly; `TrueColor24` drops alpha; `TrueColor16` decodes each channel to list T (h)'s widening of `v >> 3`; `ColorMapped8` of at most 256 RGBA colours, one with alpha below 255, writes 32-bit map entries and decodes back exactly; of 300 colours with alpha it writes 24-bit entries and decodes to `PaletteReducer.Reduce`'s image, opaque; every case holds with `Rle`, with `BottomUp` and with both (types 9 to 11; the origin bits top-left unless `BottomUp`); fails today with `NotSupportedException`.
- `...::Rle_packets_stay_inside_rows` (unit, A36): for a 300×2 image of one colour with `Rle`, a walk of the packets finds none longer than 128 pixels and a packet boundary after exactly 300 pixels.
- `...::Every_file_ends_with_a_footer` (unit, theory over the kinds, A36): the last 26 bytes are an extension offset, a zero developer offset and `TRUEVISION-XFILE.` with a zero byte; the extension offset is non-zero only for `TrueColor32` and `GrayAlpha16`, where it names a 495-byte area whose attributes-type byte (offset 494) is 3.
- `...::Refused_encodes_write_nothing` (unit, theory, A23, A34): `Kind = Gray8` with a `Bgra8` frame, `Kind = TrueColor24` with a `Gray8` frame, a `Gray16` frame, an empty sequence and two frames throw `ArgumentException` and leave the stream's length 0; `Kind = (TgaKind)99` throws `ArgumentOutOfRangeException`.
- `...::Encoding_checks_cancellation_per_band` (unit, A15): on a 1×600 image a hook cancelling at the first `tga.encode-band` call sees exactly one.

- [ ] **Step 2: Run test to verify it fails**

Run: `$CAP tools/test.sh --project core --timeout 900 "TgaEncoderTests"`
Expected: FAIL (compile error: `TgaEncoderOptions` is not defined).

- [ ] **Step 3: Implement**

1. `TgaKind` and `TgaEncoderOptions` as spec §2 gives them; `TgaKind.ColorMapped8`'s XML documentation says that more than 256 colours are reduced on RGB and written with 24-bit entries, dropping alpha.
2. `TgaEncoder`: validate first (one frame; a gray kind takes only its gray input, a colour kind only `Bgra8` or `Rgba8`), then write the 18-byte header, the colour map, the pixel data and the footer. `ColorMapped8`: the exact palette over RGBA when at most 256 colours occur (32-bit entries if any pixel has alpha below 255, else 24-bit), otherwise `PaletteReducer.Reduce` on RGB with 256 colours and 24-bit entries. `TrueColor16` keeps the top 5 bits of each channel. `Rle` writes run and raw packets of at most 128 pixels, restarted at each row. Rows top-down with the top-left origin bit unless `BottomUp`. A TGA 2.0 footer always; an extension area stating attributes type 3 only for `TrueColor32` and `GrayAlpha16`. The token is checked once per 256 rows (`tga.encode-band`).
3. `TgaCodec`: `Capabilities` `Decode | Encode`, `EncodeFormats` `[Bgra8, Rgba8, Gray8, GrayAlpha8]`.
4. Fill A27: the fact calls `EncodeConformanceTests.Gif_encodes_to_its_recorded_hash`'s rows and assigns the `Quantizer` and `Dither` of `GifEncoderOptions`, `BmpEncoderOptions`, `IcoEncoderOptions`, `CurEncoderOptions` and `TgaEncoderOptions` to variables typed `PaletteQuantizer` and `PaletteDither`.

- [ ] **Step 4: Run test to verify it passes**

Run: `$CAP tools/test.sh --project core --timeout 900 "TgaEncoderTests|TgaDecodeTests|CodecDocumentationTests|SimpleFormatsAcceptanceTests"`, then `csharpier format` on the changed files
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Tga tests/Darkraise.Tests/Imaging
git commit -m "feat(tga): encode TGA images"
```

### Task 23: PNM encoder

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Pnm/PnmEncoder.cs`, `PnmEncoderOptions.cs`, `PnmFormat.cs`
- Modify: `src/Darkraise/Imaging/Codecs/Pnm/PnmCodec.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Pnm/PnmEncoderTests.cs`; `simple-formats.acceptance.cs` (A20)

**Interfaces:**
- Consumes: Contracts › Internal units: `CodecCheckpoints`; the PNM decoder (Task 15).
- Produces: Contracts › Public API: `PnmEncoderOptions`, `PnmFormat`; `PnmCodec` with `Decode | Encode`.

**Items:** 4
**Depends on:** Task 22
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `PnmEncoderTests.cs::Auto_picks_the_format_by_input` (unit, theory): `Gray8` and `Gray16` write `P5` with maxval 255 and 65,535; `Rgb8` and `Rgb16` write `P6`; `GrayAlpha8`, `GrayAlpha16`, `Rgba8`, `Rgba16` and `Bgra8` write `P7` with `TUPLTYPE` `GRAYSCALE_ALPHA` or `RGB_ALPHA`; float RGB writes `PF` and float gray `Pf`; fails today with `NotSupportedException`.
- `...::Each_format_decodes_back` (unit, theory, A20): `Pbm` (from `Gray8` samples of 0 and 255), `Pgm` and `Ppm` at 8 and 16 bits, each raw and `Plain`, `Pam` from the six integer formats with and without alpha, and `Pfm` from both float formats decode back through `PnmCodec` to the input exactly (a `Bgra8` frame decodes as `Rgba8` with the same colours).
- `...::Plain_lines_hold_at_most_70_characters` (unit, A20): a 33×65 `Ppm` at 16 bits with `Plain` has no line over 70 characters.
- `...::Pfm_is_little_endian_and_bottom_up` (unit): a 2×2 float RGB frame writes the header `PF\n2 2\n-1.0\n` and then the bottom row's six floats, little-endian, before the top row's.
- `...::Refused_encodes_write_nothing` (unit, theory, A23, A34): `Rgba8` to `Pgm` or `Ppm`, `Rgb8` to `Pfm`, a float frame to `Ppm`, a `Gray8` frame holding the sample 7 to `Pbm`, `Plain` with `Pam` or `Pfm`, an empty sequence and two frames throw `ArgumentException` and leave the stream's length 0; `Format = (PnmFormat)99` throws `ArgumentOutOfRangeException`.
- `...::Encoding_checks_cancellation_per_band` (unit, A15): on a 1×600 image a hook cancelling at the first `pnm.encode-band` call sees exactly one.

- [ ] **Step 2: Run test to verify it fails**

Run: `$CAP tools/test.sh --project core --timeout 900 "PnmEncoderTests"`
Expected: FAIL (compile error: `PnmEncoderOptions` is not defined).

- [ ] **Step 3: Implement**

1. `PnmFormat` and `PnmEncoderOptions` as spec §2 gives them, XML-documented.
2. `PnmEncoder`: validate first (one frame of `EncodeFormats`; a `Format` the input can fill; `Plain` only with `Pbm`, `Pgm`, `Ppm`; `Pbm` scans its `Gray8` samples for a value other than 0 or 255 before writing anything), then write. Maxval 255 or 65,535 by the sample type, 16-bit samples most significant first; raw PBM packs bits most significant first with 0 for white; plain forms break lines at 70 characters; `P7` headers as `P7\nWIDTH w\nHEIGHT h\nDEPTH d\nMAXVAL m\nTUPLTYPE t\nENDHDR\n` with `GRAYSCALE`, `GRAYSCALE_ALPHA`, `RGB` or `RGB_ALPHA`; PFM little-endian with scale `-1.0`, rows bottom-up. The token is checked once per 256 rows (`pnm.encode-band`).
3. `PnmCodec`: `Capabilities` `Decode | Encode`, `EncodeFormats` as spec §2 lists them (the eight integer formats, `Bgra8` and the two float formats of Decision 7).
4. Fill A20 (it calls this task's tests and Task 22's).

- [ ] **Step 4: Run test to verify it passes**

Run: `$CAP tools/test.sh --project core --timeout 900 "PnmEncoderTests|PnmDecodeTests|CodecDocumentationTests|SimpleFormatsAcceptanceTests"`, then `csharpier format` on the changed files
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Pnm tests/Darkraise.Tests/Imaging
git commit -m "feat(pnm): encode PNM, PAM and PFM images"
```

### Task 24: QOI encoder

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Qoi/QoiEncoderOptions.cs`
- Modify: `src/Darkraise/Imaging/Codecs/Qoi/QoiCodec.cs` (the encoder, in the ported file)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Qoi/QoiEncoderTests.cs`

**Interfaces:**
- Consumes: Contracts › Internal units: `CodecCheckpoints`; the QOI decoder (Task 16).
- Produces: Contracts › Public API: `QoiEncoderOptions`; `QoiCodec` with `Decode | Encode`.

**Items:** 5
**Depends on:** Task 23
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `QoiEncoderTests.cs::The_chunks_are_the_ones_qoi_h_chooses` (unit): the 8×1 `Rgba8` frame (16, 32, 48, 255), (1, 2, 3, 128), (2, 2, 2, 128), (6, 7, 9, 128), (6, 7, 9, 128), (6, 7, 9, 128), (16, 32, 48, 255), (1, 2, 3, 128) encodes to 37 bytes: the header `qoif`, width 8, height 1, channels 4, colourspace 0, then `FE 10 20 30`, `FF 01 02 03 80`, `79`, `A5 7A`, `C1`, `15`, `22` and the end marker `00 00 00 00 00 00 00 01`; fails today with `NotSupportedException`.
- `...::Runs_split_at_62_pixels` (unit): a 200×1 `Rgba8` frame of (9, 9, 9, 255) encodes, after the header, to `A9 88`, `FD FD FD CC` and the end marker.
- `...::Formats_and_options_set_the_header` (unit, theory): an `Rgb8` frame writes channels 3; `Bgra8` writes channels 4 with the same bytes as its `Rgba8` twin; `LinearColorspace` writes the colourspace byte 1.
- `...::Encodes_decode_back` (unit, theory): 1×1, 7×3 and 33×65 seeded-noise frames in `Rgb8` and `Rgba8` decode back through `QoiCodec` exactly.
- `...::Refused_encodes_write_nothing` (unit, theory, A23, A34): a `Gray8` frame, an empty sequence and two frames throw `ArgumentException` and leave the stream's length 0.
- `...::Encoding_checks_cancellation_per_band` (unit, A15): on a 1×600 image a hook cancelling at the first `qoi.encode-band` call sees exactly one.

- [ ] **Step 2: Run test to verify it fails**

Run: `$CAP tools/test.sh --project core --timeout 900 "QoiEncoderTests"`
Expected: FAIL (compile error: `QoiEncoderOptions` is not defined).

- [ ] **Step 3: Implement**

1. `QoiEncoderOptions` as spec §2 gives it, XML-documented.
2. The encoder, a port of `qoi_encode` in `QoiCodec.cs`, choosing among the operations in `qoi.h`'s order (run, index, diff, luma, RGB, RGBA) so the bytes equal the reference's for the same pixels and channel count: validate first (one frame of `Rgb8`, `Rgba8` or `Bgra8`), then the 14-byte header, the chunks and the 8-byte end marker. The token is checked once per 256 rows (`qoi.encode-band`).
3. `QoiCodec`: `Capabilities` `Decode | Encode`, `EncodeFormats` `[Rgb8, Rgba8, Bgra8]`. The origin header already covers the file; `PortedFileHeaderTests` still passes.

- [ ] **Step 4: Run test to verify it passes**

Run: `$CAP tools/test.sh --project core --timeout 900 "QoiEncoderTests|QoiDecodeTests|PortedFileHeaderTests|CodecDocumentationTests"`, then `csharpier format` on the changed files
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Qoi tests/Darkraise.Tests/Imaging/Codecs/Qoi
git commit -m "feat(qoi): encode QOI images"
```

### Task 25: Encode host, encode corpora and encoder guards

**Files:**
- Create: `tools/conformance/simple-encode-host/Program.cs`
- Modify: `tools/conformance/generate.py` (`FORMATS` rows `bmp-encode`, `ico-encode`, `tga-encode`, `pnm-encode`, `qoi-encode`; `ENCODE_CASE_CAPS`; `generate_simple_encode`; the reference checks of `--verify`)
- Create: `tests/assets/verification/conformance/{bmp,ico,tga,pnm,qoi}-encode/encode.json`, `source.json` and `sources/`
- Create: `tests/Darkraise.Imaging.Testing/SimpleEncodeCorpus.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Conformance/EncodeConformanceTests.cs` (five theories), `tests/assets/verification/register.json` (five assets), `.github/workflows/ci.yml` (the references job's .NET host line)
- Test: `tools/tests/test_simple_encode_corpus.py`, `tools/tests/test_workflows.py`; `simple-formats.acceptance.cs` (A15, A21, A22, A23, A34, A36)

**Interfaces:**
- Consumes: the six encoders (Tasks 20 to 24); Contracts › Tools: the reference tools (Task 1), `encode_host()`.
- Produces: Contracts › Tools: the encode host and the five encode corpora; Contracts › Test support: `SimpleEncodeCorpus`.

**Items:** 1, 2, 3, 4, 5
**Depends on:** Task 24
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_simple_encode_corpus.py::test_formats_registered` (unit): the five `<fmt>-encode` rows of `generate.FORMATS` have `kind` `encode` and the host `simple-encode-host`, and `ENCODE_CASE_CAPS` caps each at 300; fails today with `KeyError: 'bmp-encode'`.
- `...::test_case_matrix` (unit): each `encode.json` holds at most 300 cases and its directory at most 2,097,152 bytes; over the sources of spec §6 (1×1, 7×3, 33×65, a photograph crop, 2, 16, 256 and 257 colours, alpha; the 16, 32, 48 and 256-pixel icon set; 16-bit and float sources for PNM) there is a case for every `BmpDepth` and for `Rle` at `Indexed4` and `Indexed8`, with and without an ICC profile; every `IconDepth`, `PngThreshold` of `null`, 48 and 256, and a cursor with hotspots; every `TgaKind` with each of `Rle` and `BottomUp`; every `PnmFormat`, raw and plain, at 8 and 16 bits and float; QOI with 3 and 4 channels and both colourspace bytes; and every `PaletteQuantizer` and `PaletteDither` on a 257-colour source; fails today because the corpora do not exist.
- `...::test_reference_checks_reject_a_wrong_output` (integration, skipped unless `SIMPLE_TOOLS_DIR` is set): on a two-case synthetic corpus, the reference half of `--verify` passes, fails when one output's pixels are changed, fails when a lossless case's output no longer equals its source, and for `qoi-encode` fails when an output differs from `qoi_reference --encode` by one byte.
- `tools/tests/test_workflows.py::test_simple_encode_formats_get_a_dotnet_host` (unit): the references job of `ci.yml` sets up .NET for the five `<fmt>-encode` formats as it does for `gif-encode`; fails today.
- `EncodeConformanceTests.cs::Bmp_encodes_to_its_recorded_hash`, `Ico_…`, `Tga_…`, `Pnm_…`, `Qoi_…` (integration, `Category=Conformance`, one theory per corpus, A22): each case, encoded with its recorded source, options and codec, gives the recorded SHA-256; fail today because the corpora do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_simple_encode_corpus tools.tests.test_workflows -v`
Expected: FAIL with `KeyError: 'bmp-encode'` and in the workflow test.

- [ ] **Step 3: Implement**

1. `simple-encode-host/Program.cs` (`<format> <cases.json> <out-dir>`): for each case, read the source (a canonical PAM, or `.f32` rows for float), convert it to the case's frame format, encode with the case's options through the codec, and write `<id>.<ext>`. It has no project file: `encode_host()` writes one, as for `gif-encode-host`.
2. `generate.py <fmt>-encode`: build the case matrix of Step 1, run the host, record each output's SHA-256 in `encode.json`, carry `pending` marks with `--carry-from`, and fail over the caps. The reference half (`--verify`, which the `references=<fmt>-encode` dispatch runs): decode every recorded output with the format's reference tool and fail unless it reads the file and its pixels equal the managed decoder's, every lossless case equals its source, and every QOI output equals `qoi_reference --encode`'s bytes. An output of a variant `simple_lists.json` records as a `gap` is checked by the second decoder where one is pinned (libpng on each extracted PNG entry; libnsbmp on a cursor with its type word set to 1 when it refuses type 2) and otherwise by the managed decode equalling the source, with the case listed under `generatorOracle` in the corpus's `source.json`.
3. `SimpleEncodeCorpus` (the loader, after `GifEncodeCorpus`), the five theories, the five register assets (`conformance.<fmt>-encode`, LFS, gate `commit`, `passCriteriaRef` `conformance/<fmt>`), and the `ci.yml` line.
4. Fill A15 (it calls every checkpoint test of Tasks 9 and 12 to 16 and the encoders' of Tasks 20 to 24), A21 (the `qoi-encode` theory and Task 24's byte tests; the reference half is Task 30's dispatch), A22, A23, A34 and A36 (the encoders' tests of Tasks 20 to 24).

- [ ] **Step 4: Run test to verify it passes**

Run: `for f in bmp ico tga pnm qoi; do d=tests/assets/verification/conformance/$f-encode; timeout 3600 python3 tools/conformance/generate.py $f-encode $d || break; timeout 3600 python3 tools/conformance/generate.py $f-encode "$TMPDIR/gen/$f-encode" --carry-from $d || break; timeout 3600 python3 tools/conformance/generate.py $f-encode --verify "$TMPDIR/gen/$f-encode" $d || break; done; SIMPLE_TOOLS_DIR=$TMPDIR/simple-tools timeout 600 python3 -m unittest tools.tests.test_simple_encode_corpus tools.tests.test_workflows -v && $CAP tools/test.sh --project core --timeout 1800 "EncodeConformance|SimpleFormatsAcceptanceTests" && python3 tools/gates/conformance_pending.py`
Expected: PASS; the gate prints `conformance pending: none (...)` and names the ten simple corpora and the two suites among the formats it checked.

- [ ] **Step 5: Commit**

```bash
git add tools/conformance tools/tests tests/assets/verification tests/Darkraise.Imaging.Testing/SimpleEncodeCorpus.cs tests/Darkraise.Tests/Imaging .github/workflows/ci.yml
git commit -m "test(simple): add the encode corpora"
```

### Task 26: Fuzz targets

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/BmpDecodeTarget.cs`, `IcoDecodeTarget.cs`, `TgaDecodeTarget.cs`, `PnmDecodeTarget.cs`, `QoiDecodeTarget.cs`
- Create: `tests/assets/verification/fuzz/bmp-decode/campaigns.jsonl`, `tests/assets/verification/fuzz/ico-decode/campaigns.jsonl`, `tests/assets/verification/fuzz/tga-decode/campaigns.jsonl`, `tests/assets/verification/fuzz/pnm-decode/campaigns.jsonl`, `tests/assets/verification/fuzz/qoi-decode/campaigns.jsonl` (each empty, in a store that also holds `corpus/.gitkeep`, `repros/.gitkeep`, `seeds/fuzz-worst.<ext>` and `<id>.dict`)
- Modify: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTargets.cs` (`All`), `tests/assets/verification/register.json` (five `fuzz.<id>` assets), `tests/assets/verification/fuzz/README.md`
- Modify: `tools/fuzz/run.py` (`SELECTOR_TARGETS` gains `ico-decode`), `.github/workflows/ci.yml` (the fuzz job's LFS and seed lines)
- Test: `tests/Darkraise.Tests/Imaging/Fuzzing/SimpleDecodeTargetTests.cs` (new), `PngDecodeTargetTests.cs`, `ContainerTargetTests.cs`, `tools/tests/test_workflows.py`, `tools/tests/test_fuzz_run.py`; `simple-formats.acceptance.cs` (A16's seed half, A25's local half)

**Interfaces:**
- Consumes: the six decoders (Tasks 8 to 16); `IconDirectory` (Task 12); Contracts › Tools: the five decode corpora; Contracts › Test support: `SimpleCorpus`.
- Produces: Contracts › Fuzz, bench, AOT: the five targets and their stores.

**Items:** 1, 2, 3, 4, 5, 6
**Depends on:** Task 25
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `SimpleDecodeTargetTests.cs::Registered_with_their_stores` (unit, theory over `bmp-decode`, `ico-decode`, `tga-decode`, `pnm-decode`, `qoi-decode`): `FuzzTargets.All` lists the id, its store holds `corpus/`, `repros/`, `seeds/` and `<id>.dict`, the register holds `fuzz.<id>` (`storage` `git`, `gate` `commit`, `pathGlob` `fuzz/<id>/**`), and the target's `SourcePaths` hold `src/Darkraise/Imaging/Codecs/Bmp`, `Codecs/Png` and `Codecs/Jpeg` for `bmp-decode`, `Codecs/Ico`, `Codecs/Bmp` and `Codecs/Png` for `ico-decode`, and the codec's own folder for the other three; fails today because `BmpDecodeTarget` does not exist.
- `...::Undamaged_seeds_reach_a_decode` (integration, `Category=Conformance`, theory over the five targets, A25): with `RunHook` recording, every case of the target's corpus whose outcome is a decode with no warning and whose file is at most `MaxFileBytes`, and every file of the store's `seeds/`, gives at least one hook call (`("decode", 0)`; for `ico-decode`, under each of the selectors 3, 4 and 5, `("frames", -1)`, `("frame", k)` and `("region", k)`); a TGA case reaches it only through `SniffWithHint(header, ".tga")`, since `TgaCodec.Sniff` is false; fails today.
- `...::Seeds_and_damaged_cases_fail_only_as_expected` (integration, `Category=Conformance`, theory over every seed, every case with `warnings` or a `refuse` outcome and every `excluded` file of the five corpora, A16): the target's verdict is a pass, or a failure whose exception is `MalformedFileException`, `UnsupportedFormatException` or `ImageLimitExceededException`; fails today.
- `...::Disagreement_is_a_violation` (unit, theory over the five targets and four faults): a wrapping codec given to `TargetFor` whose decode reports another size, another `PixelFormat`, another `FrameCount` or one structural warning fewer than its `Identify` gives a verdict outside the expected set; the unwrapped codec on the same file passes; fails today.
- `...::Ico_selector_chooses_all_frames_one_frame_or_a_region` (unit): on an icon of 16, 32 and 48-pixel entries, selector 3 runs `("frames", -1)`, selector 4 runs `("frame", 1)` and selector 5 runs `("region", 1)`, whose sink receives 16×16 pixels (the region `(8, 8, 16, 16)` of the 32-pixel frame); an input over `MaxFileBytes + 1` bytes, and one the codec does not sniff, give no hook call; fails today.
- `...::Worst_seeds_run_under_two_seconds` (unit, `Category=Timing`, theory over the five targets): `seeds/fuzz-worst.<ext>` (`bmp`, `ico`, `tga`, `ppm`, `qoi`) runs under the target's limits, under every selector for `ico-decode`, in under 2 seconds; fails today because the seeds do not exist.
- `PngDecodeTargetTests.cs::Registry_lists_every_target` (existing; the expected id list gains the five ids after `webp-decode`, in the order bmp, ico, tga, pnm, qoi); `ContainerTargetTests.cs::Each_target_hashes_exactly_its_harness_files` (existing theory, five added rows such as `("bmp-decode", "BmpDecodeTarget.cs")`); both fail today.
- `tools/tests/test_fuzz_run.py::test_seeds_carry_selectors` (existing, one added case): `write_seeds` for `ico-decode` writes `3-`, `4-` and `5-` copies, each with its selector byte first; for `bmp-decode` it writes the seed unchanged; fails today for `ico-decode`.
- `tools/tests/test_workflows.py::test_fuzz_job` (existing, ten added lines): the fuzz job holds, for each of the five formats `<f>`, the line `if [ "$FUZZ" = <f>-decode ]; then include="$(python3 tools/lfs-include.py --asset conformance.<f>)"; fi` and the line `if [ "$FUZZ" = <f>-decode ]; then seeds=(--seeds tests/assets/verification/conformance/<f>/cases --seeds tests/assets/verification/fuzz/<f>-decode/seeds); fi`; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `$CAP tools/test.sh --project core --timeout 900 "SimpleDecodeTargetTests"; timeout 300 python3 -m unittest tools.tests.test_fuzz_run tools.tests.test_workflows -v`
Expected: FAIL (compile error: `BmpDecodeTarget` is not defined; the two Python tests fail on the added lines).

- [ ] **Step 3: Implement**

1. Five targets in the shape of `GifDecodeTarget`: `public const int MaxFileBytes = 1_048_576`, `internal static Action<string, int>? RunHook`, `public static FuzzTarget Target { get; } = TargetFor(...)`, `internal static FuzzTarget TargetFor(Func<IImageCodec> createCodec)`, `internal static DecodeLimits Limits()` starting from `PngDecodeTarget.Limits()`'s values (16,384 by 16,384, 4,194,304 pixels, 16 frames, 67,108,864 decompressed bytes), budgets starting from `gif-decode`'s, the dictionary `<id>.dict`, and a remarks block stating each budget as `GifDecodeTarget`'s does. The codec and the limits are built per run, never in a static initializer.
2. The run body. `bmp-decode`, `pnm-decode` and `qoi-decode` read the whole input as the file, return when it is empty, over `MaxFileBytes` or not sniffed, then run `Identify`, `context.MarkIdentifyDone()`, `RunHook?.Invoke("decode", 0)` and `Decode` into the contract sink, and compare. `tga-decode` is the same with `SniffWithHint(header, ".tga")` in place of `Sniff`. `ico-decode` takes the first byte as a selector and the rest as the file, builds `IcoCodec` or `CurCodec` by which one sniffs the file, and by `selector % 3` runs `DecodeFrames` over every frame (`("frames", -1)`), `Decode` of the frame `(selector / 3) % frameCount` (`("frame", k)`), or `Decode` of that frame with the region `(w / 4, h / 4, max(1, w / 2), max(1, h / 2))` of its size from `IconDirectory.Read` (`("region", k)`). The comparison fails the input when the decode's size, pixel format, frame count or structural warnings (Contracts › Warning codes) differ from `Identify`'s; a region decode compares the frame's header, not the region's size. `Expected` admits the three typed exceptions only.
3. `SourcePaths`: the folders Step 1 names, `Codecs/SliceSource.cs` (`bmp-decode`, `ico-decode`), `Codecs/CodecCheckpoints.cs`, `Codecs/DecodeWarning.cs`, the shared codec, pixel and IO files `GifDecodeTarget` lists except `LzwDecoder.cs`, for `bmp-decode` and `ico-decode` also every shared file `PngDecodeTarget` lists and for `bmp-decode` every one `JpegDecodeTarget` lists (a payload decode reaches them), and the harness files (`<Fmt>DecodeTarget.cs`, `ContractSink.cs`, `FuzzTarget.cs`, `FuzzOracle.cs`, `FuzzVerdict.cs`).
4. The stores: `corpus/.gitkeep`, `repros/.gitkeep`, an empty `campaigns.jsonl`, and the dictionaries (BMP: `BM`, the header sizes and compression values as little-endian words; ICO: the type words 1 and 2, the PNG signature, `IHDR`, `IDAT`; TGA: the image types and `TRUEVISION-XFILE.`; PNM: `P1` to `P7`, `PF`, `Pf`, `WIDTH`, `HEIGHT`, `DEPTH`, `MAXVAL`, `TUPLTYPE`, `ENDHDR`; QOI: `qoif`, the one-byte tags and the end marker). The corpus cases are the seeds; they are not copied.
5. Each target's worst-case seed, by measurement: build the candidates the limits admit (BMP: an RLE8 stream of 1 MiB whose commands paint the most pixels, and one of delta escapes that paints none; ICO: 16 entries of 256×256, as PNG and as 32-bit BMP; TGA: a type-10 file of the largest admitted size in 128-pixel runs; PNM: a plain `P1` of 1 MiB; QOI: 1 MiB of 62-pixel run chunks), time each through the target, commit the slowest as `seeds/fuzz-worst.<ext>`, and lower `MaxPixels` (and the budgets with it) until `Worst_seeds_run_under_two_seconds` passes with a margin of two; record the measurements in the remarks block.
6. Register the targets in `FuzzTargets.All` after `WebPDecodeTarget.Target` and the five assets in `register.json` (the fields of `fuzz.gif-decode`, `requirementIds` `["R3", "R20"]`); add `ico-decode` to `SELECTOR_TARGETS`; add the ten `ci.yml` lines (and the five ids to any list the job checks `$FUZZ` against); describe the five stores in `fuzz/README.md`.
7. Fill A16 (the fact now also calls `Seeds_and_damaged_cases_fail_only_as_expected`; remove its `Skip`) and A25's local half (`Registered_with_their_stores`, `Undamaged_seeds_reach_a_decode`, `Worst_seeds_run_under_two_seconds`; the fact keeps `Skip = "Task 30"` for the ledger half).

- [ ] **Step 4: Run test to verify it passes**

Run: `$CAP tools/test.sh --project core --timeout 1800 "SimpleDecodeTargetTests|Fuzz|ContainerTargetTests|PngDecodeTargetTests|SimpleFormatsAcceptanceTests" && timeout 300 python3 -m unittest tools.tests.test_fuzz_run tools.tests.test_workflows tools.tests.test_fuzz_floor -v`, then `csharpier format` on the changed files
Expected: PASS, the `Timing` theory included.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Imaging.Testing/Fuzzing tests/assets/verification/fuzz tests/assets/verification/register.json tests/Darkraise.Tests/Imaging tools/fuzz/run.py tools/tests/test_fuzz_run.py tools/tests/test_workflows.py .github/workflows/ci.yml
git commit -m "test(simple): add the five decode fuzz targets"
```

### Task 27: Benchmark corpus, natives and rows

**Files:**
- Create: `tools/benchmarks/simple_corpus.py`, `tools/benchmarks/simple_bench.c`
- Create: `tests/assets/verification/benchmark/simple/source.json` and `images/` (96 files)
- Modify: `tools/conformance/simple-encode-host/Program.cs` (the mode `benchmark <png-dir> <out-dir>`)
- Create: `tests/Darkraise.Benchmarks/Rows/BmpDecodeRow.cs`, `BmpEncodeRow.cs`, `TgaDecodeRow.cs`, `TgaEncodeRow.cs`, `PnmDecodeRow.cs`, `PnmEncodeRow.cs`, `QoiDecodeRow.cs`, `QoiEncodeRow.cs`, `SimpleInputs.cs`
- Modify: `tests/Darkraise.Benchmarks/rows.json` (`natives.simple`, eight rows), `BenchCommand.cs` (`DefaultRows`), `README.md`; `tools/benchmarks/run.py` (`check_encodes`); `tests/assets/verification/register.json` (`benchmark.simple`)
- Test: `tools/tests/test_benchmark_corpus.py`, `tools/tests/test_bench_run.py`, `tests/Darkraise.Tests/Benchmarks/BenchRowsTests.cs`; `simple-formats.acceptance.cs` (A26)

**Interfaces:**
- Consumes: the BMP, TGA, PNM and QOI codecs with `Encode` (Tasks 20, 22, 23, 24); Contracts › Tools: the `sources` pins (Task 1), `simple-encode-host` (Task 25).
- Produces: Contracts › Fuzz, bench, AOT: the eight rows, `natives.simple`, `benchmark.simple`.

**Items:** 1, 3, 4, 5
**Depends on:** Task 26
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_benchmark_corpus.py::SimpleCorpusTests::test_source_json` (unit): `benchmark/simple/source.json` `files` holds exactly 96 entries, one `kodim<NN>.bmp`, `.tga`, `.ppm` and `.qoi` for each of the 24 photographs of `benchmark/png/source.json`, each with `name`, `derivedFrom` (the photograph), `format`, `size` and a 64-hex `sha256`, and the file names the encoder settings (24-bit BMP; 24-bit run-length TGA, top-left origin; raw `P6`; 3-channel sRGB QOI); fails today because the file does not exist.
- `...::SimpleCorpusTests::test_every_file_matches_its_pin` and `test_attributes` (unit, the first skipped on LFS pointers, as `GifCorpusTests`' are): every image has its pinned size and hash; `git check-attr filter` gives `lfs` for a path under `benchmark/simple/images/`.
- `...::SimpleBenchBuildTests::test_both_sides_agree` (integration, skipped without `cc`, `curl`, `dotnet`, `sha256sum`, the network and the fetched corpus, as `GifBenchBuildTests` is): with the native built from `natives.simple.build` and `darkraise-bench` built in Release, each of the eight rows run on the four files of `kodim01` prints the same `checksum` on both sides and its own `row` id; the native's `library` names libnsbmp, stb, Netpbm and `qoi.h` with the versions of the pins; each encode row prints one `bytesOut` size; `qoi.encode`'s `bytesOut` is equal on both sides; fails today because neither side exists.
- `tools/tests/test_bench_run.py::test_simple_native_build` (unit): `natives.simple.build` holds the `url` and `sha256` of every `sources` entry of `conformance/bmp`, `tga`, `pnm` and `qoi`'s `source.json` (so the pins cannot drift), checks each download with `sha256sum -c`, names `{source}` and `{out}` and holds no `-march`; `natives.simple` has no `lossy` key; fails today with `KeyError: 'simple'`.
- `...::test_simple_rows_plan` (unit): `run.py --plan` with the rows `bmp.*`, `tga.*`, `pnm.*` and `qoi.*` selected lists the eight rows with the native `simple` and the corpus `benchmark.simple`; fails today.
- `...::test_byte_checksum_rows_skip_the_pixel_check` (unit): `check_encodes` on a synthetic pair of rows of one corpus, a decode row with checksum `a` and an encode row with checksum `b`, fails the encode row with `encode checksum b differs from the decode checksum a`; the same pair with the encode row's `options` `{"checksum": "bytes"}` leaves it without an error; fails today because the option is not read.
- `BenchRowsTests.cs` (extend its row table): the eight rows exist with corpus `benchmark.simple`, native `simple`, `compare` `exact`, `bar` 2.0 and `gated` false, `options` `{"checksum": "bytes"}` on `qoi.encode` and `{}` on the others, `operation` `decode` or `encode`; every existing row is unchanged; `BenchCommand.DefaultRows` holds a runner for each id; `SimpleInputs.Select` on one file of each format returns only the row's format (BMP by `BM`, QOI by `qoif`, PNM by `P6`, TGA as the rest) and throws `InvalidDataException` with `no tga input` when the list holds none; fails today because the rows do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_bench_run tools.tests.test_benchmark_corpus -v; $CAP tools/test.sh --project core --timeout 900 "BenchRows"`
Expected: FAIL (`KeyError: 'simple'`; the C# row table has no simple row).

- [ ] **Step 3: Implement**

1. `simple-encode-host benchmark <png-dir> <out-dir>`: decode each PNG with `PngCodec` and write it with the managed encoders as `<name>.bmp` (`BmpDepth.Rgb24`), `<name>.tga` (`TgaKind.TrueColor24`, `Rle` on, `BottomUp` off), `<name>.ppm` (`PnmFormat.Ppm`, raw) and `<name>.qoi` (3 channels, sRGB).
2. `simple_corpus.py [--png-dir DIR] [--out DIR] [--host COMMAND]`, after `gif_corpus.py`: build the host through `generate.encode_host()` unless `--host` names one, run the `benchmark` mode, replace `<out>/images` and write `<out>/source.json` (the photographs' origin and licence, the settings, and each file's `name`, `derivedFrom`, `format`, `size`, `sha256`). Register `benchmark.simple` (`pathGlob` `benchmark/simple/**`, `storage` `lfs`, `gate` `milestone`, `requirementIds` `["R4", "R20"]`, the fields of `benchmark.gif`).
3. One corpus serves eight rows, so each side selects its row's files from the inputs by content, as the WebP rows select a kind (`WebPInputs.Select`): `SimpleInputs.Select` on the managed side, the same four tests in `simple_bench.c`. A row with no file of its format fails.
4. `simple_bench.c`, in `png_bench.c`'s command line and output protocol, with the row id as its first argument: `bmp.decode` (libnsbmp), `tga.decode` (`stbi_load_from_memory`), `pnm.decode` (libnetpbm over `fmemopen`), `qoi.decode` (`qoi_decode`); `bmp.encode` (`stbi_write_bmp_to_func`), `tga.encode` (`stbi_write_tga_to_func` with `stbi_write_tga_with_rle` 1), `pnm.encode` (libnetpbm's writer, raw), `qoi.encode` (`qoi_encode`). A decode row checksums the pixels as RGBA 8-bit; an encode row decodes the inputs outside the timed region, times the encodes, then decodes its own outputs and checksums those pixels; with the option `"checksum": "bytes"` it checksums the encoded bytes of every input in order instead. `library` is `libnsbmp <version>; stb <commit>; netpbm <version>; qoi <commit>`.
5. The eight managed rows after `GifDecodeRow` and `GifEncodeRow`, with the settings of step 1 on the encode rows; `QoiEncodeRow` takes options and checksums bytes or pixels as the native does. Register them in `BenchCommand.DefaultRows`.
6. `rows.json`: `natives.simple` (`source` `tools/benchmarks/simple_bench.c`, `tools` `["cc=gcc"]`, a `build` that fetches the four pins with `curl`, checks each with `sha256sum -c` and compiles the wrapper with the library sources, as `natives.gif` does) and the eight rows. `run.py`'s `check_encodes` skips an encode row whose `options` hold `"checksum": "bytes"`; nothing else in `run.py` changes. Describe the rows, the selection by content and the byte checksum in `tests/Darkraise.Benchmarks/README.md`.
7. Fill A26 (its fact calls `BenchRowsTests`' simple rows; the dispatch is Task 30's).

- [ ] **Step 4: Run test to verify it passes**

Run: `git lfs pull --include "$(python3 tools/lfs-include.py --asset benchmark.png)" && timeout 3600 python3 tools/benchmarks/simple_corpus.py && timeout 1800 python3 -m unittest tools.tests.test_bench_run tools.tests.test_benchmark_corpus -v && $CAP tools/test.sh --project core --timeout 900 "BenchRows|BenchCommand|SimpleFormatsAcceptanceTests"`, then `csharpier format` on the changed files and `dotnet build-server shutdown`
Expected: PASS; `SimpleBenchBuildTests` is not skipped on the dev host.

- [ ] **Step 5: Commit**

```bash
git add tools/benchmarks tools/conformance/simple-encode-host tools/tests/test_bench_run.py tools/tests/test_benchmark_corpus.py tests/Darkraise.Benchmarks tests/Darkraise.Tests/Benchmarks tests/Darkraise.Tests/Imaging/simple-formats.acceptance.cs tests/assets/verification/benchmark/simple tests/assets/verification/register.json
git commit -m "perf(simple): add the simple format bench rows"
```

### Task 28: NativeAOT checks

**Files:**
- Modify: `tests/Darkraise.AotTests/Modules/CodecChecks.cs` (the five checks of Contracts › Fuzz, bench, AOT)
- Modify: `.github/workflows/ci.yml`, `.github/workflows/portable-tests.yml` (`--minimum-expected-checks 116`)
- Test: `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs`; `simple-formats.acceptance.cs` (A28)

**Interfaces:**
- Consumes: the six codecs with `Decode` and `Encode` (Tasks 8 to 24); the checks Tasks 12, 14, 15 and 16 registered.
- Produces: Contracts › Fuzz, bench, AOT: the five check names and the count 116.

**Items:** 1, 2, 3, 4, 5
**Depends on:** Task 27
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs::The_module_checks_exist`**

- `CheckRegistryTests.cs::The_module_checks_exist` (unit, one added name list `SimpleChecks` beside `GifChecks` and `WebPChecks`): `CheckRegistry.All` holds exactly these checks for the five modules beside BMP's two existing ones: `("Imaging/Codecs/Bmp", "BMP variants decode and round-trip")`, `("Imaging/Codecs/Ico", "icons decode and round-trip")`, `("Imaging/Codecs/Tga", "TGA variants decode and round-trip")`, `("Imaging/Codecs/Pnm", "PNM variants decode and round-trip")`, `("Imaging/Codecs/Qoi", "QOI decodes and round-trips")`, and `CheckRegistry.All.Count` is 116; `Every_check_passes_under_the_jit` runs each; fails today because the registry holds the decode-only names of Tasks 12 to 16 and 115 checks.

- [ ] **Step 2: Run test to verify it fails**

Run: `$CAP tools/test.sh --project core --timeout 900 "CheckRegistryTests"`
Expected: FAIL (`BMP variants decode and round-trip` is not registered).

- [ ] **Step 3: Implement**

1. Replace the four checks of Tasks 12 to 16 and add BMP's, each building its files in the check from byte literals and comparing decoded pixels with pinned values, then encoding and decoding back:
   - BMP: a 4×2 RLE8 file, a 16-bit `BI_BITFIELDS` 5-6-5 file, a top-down 32-bit file and a 124-byte-header file; a 5×3 `Bgra8` buffer encoded at `Argb32`, and at `Indexed8` with `Rle`, decodes back equal.
   - ICO and CUR: an icon of a 32-bit BMP entry and a PNG entry (frame sizes, best first) and a one-entry cursor (its hotspot through `IconDirectory`); two frames encoded with `PngThreshold` 32 decode back equal, matched through `IconEntry.Frame`.
   - TGA: types 1, 2 (bottom-left and top-right origins), 3 and 10; a `TrueColor32` encode with `Rle` decodes back equal.
   - PNM: a plain `P1`, a 16-bit `P5`, a `P6`, a depth-4 `P7` and a `Pf`; a plain `Ppm` encode and a `Pfm` encode decode back equal.
   - QOI: the file of Task 16's `Every_chunk_type_decodes`; a 4×1 `Rgba8` encode equals pinned bytes and decodes back equal.
2. The count becomes 116 at the four workflow places (and in `tools/tests/test_workflows.py` or `aot-matrix.acceptance.cs` where a literal names it).
3. Fill A28 (its fact calls `CheckRegistryTests`, `ModuleGuardTests` and `AotWorkflowTests`; the native legs are Task 30's dispatches).

- [ ] **Step 4: Run test to verify it passes**

Run: `$CAP tools/test.sh --project core --timeout 900 "CheckRegistryTests|ModuleGuardTests|AotWorkflowTests|SimpleFormatsAcceptanceTests" && timeout 300 python3 -m unittest tools.tests.test_workflows -v`, then `csharpier format` on the changed file, then the NativeAOT publish of `CLAUDE.md` with `AOT_OUT=$(mktemp -d)` under `$CAP` and `"$AOT_OUT/darkraise-aot" --expect v128 --minimum-expected-checks 116`, then the same publish with `-p:IlcInstructionSet=x86-64-v3` into a second directory and `--expect v128,v256 --minimum-expected-checks 116`, then `dotnet build-server shutdown`
Expected: PASS; both native runs exit 0 with every check of the five modules passed.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.AotTests/Modules/CodecChecks.cs tests/Darkraise.Tests/Aot tests/Darkraise.Tests/Imaging/simple-formats.acceptance.cs .github/workflows tools/tests/test_workflows.py
git commit -m "test(simple): check the codecs under NativeAOT"
```

### Task 29: Documentation, notices and changelog

**Files:**
- Modify: `src/Darkraise/Imaging/README.md` (`## BMP`, `## ICO and CUR`, `## TGA`, `## PNM`, `## QOI`, the namespace table's codec row, `## Codecs`)
- Modify: `src/Darkraise/Imaging/Codecs/Ico/IcoCodec.cs`, `CurCodec.cs` (the XML documentation of `DecodeRegion`)
- Modify: `CHANGELOG.md`, `CLAUDE.md` (principle 1a, the `Imaging/` entry)
- Test: `tests/Darkraise.Tests/Imaging/Architecture/CodecDocumentationTests.cs`; `simple-formats.acceptance.cs` (A29, A30)

**Interfaces:**
- Consumes: Contracts › Public API (Tasks 8 to 24); `tools/conformance/bmp_outcome_changes.json` with its rulings (Task 6).
- Produces: the five README sections and their samples.

**Items:** 1, 2, 3, 4, 5
**Depends on:** Task 28
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Imaging/Architecture/CodecDocumentationTests.cs::ReadmeSample_IsTheRunnableMethod`**

- `CodecDocumentationTests.cs::ReadmeSample_IsTheRunnableMethod` (unit, five added rows `("## BMP", "bmp")`, `("## ICO and CUR", "ico")`, `("## TGA", "tga")`, `("## PNM", "pnm")`, `("## QOI", "qoi")`): the code block under each heading of the README equals the body between `// README:<marker>` and `// README:end` of a method of this file that the test class also runs: `ReadmeBmpSample` (decode a file, read `Warnings` and the ICC profile, encode at `Indexed8` with `Rle`), `ReadmeIcoSample` (read `IconDirectory`, decode every frame, and re-encode a cursor with each hotspot mapped through `IconEntry.Frame`), `ReadmeTgaSample` (decode through the registry with the `.tga` hint, encode `TrueColor32` with `Rle`), `ReadmePnmSample` (decode a 16-bit `P5` and a PFM, encode a plain `Ppm`), `ReadmeQoiSample` (decode, encode with `LinearColorspace`); fails today because the README has none of the five headings.

- [ ] **Step 2: Run test to verify it fails**

Run: `$CAP tools/test.sh --project core --timeout 900 "CodecDocumentationTests"`
Expected: FAIL (no `## BMP` section).

- [ ] **Step 3: Implement**

1. The five sample methods, each run by a fact on files its format's builder writes, and the five README sections with the same code. Each section states what the codec reads and writes (spec §1), its warnings and what a recovered decode keeps (spec §3), and its encoder options with their defaults (spec §2, §5). `## ICO and CUR` also says that a decode orders frames best first (most pixels, then the higher bit depth, then directory order) while an encode writes them as given, and that `CodecRegistry.DecodeRegion` checks a region against frame 0's size, so a region of a later frame goes through `IconDirectory` and the codec's own `DecodeRegion`; `IcoCodec`'s and `CurCodec`'s XML documentation of `DecodeRegion` says the same. `## TGA` says that TGA has no signature and is detected only with one of its extensions as the hint.
2. The namespace table's codec row and `## Codecs` name the ten codecs of `CreateDefault()`; every sentence an `rg -i 'bmp|ico\b|tga|pnm|qoi'` over `src/Darkraise/Imaging/README.md`, `src/Darkraise.Imaging.Editor/README.md` and `CLAUDE.md` finds that says BMP is decode-only, or that one of these formats needs a host codec, is corrected. `CLAUDE.md` principle 1a and the `Imaging/` entry list PNG, BMP, ICO, CUR, GIF, JPEG, WebP, TGA, PNM and QOI.
3. `CHANGELOG.md` under `## [Unreleased]`: `### Added`: the five new codecs with `IconDirectory`, BMP encoding, the new BMP variants, the BMP ICC profile and `PaletteQuantizer` and `PaletteDither`; `### Changed`: a truncated BMP now decodes with `bmp.truncated` instead of failing, plus one line per `bmp_outcome_changes.json` row ruled `new` (pixels no RLE command paints are transparent; alpha is honoured for more mask layouts), and a **Breaking** entry: `GifQuantizerKind` and `GifDither` are replaced by `PaletteQuantizer` and `PaletteDither` in `Darkraise.Imaging.Codecs`, with the member names unchanged.
4. Fill A29 (its fact compares the `.csproj` files found under `src/` on disk, sorted, with the lines of `tools/gates/src-projects.txt`, and calls `CorePortabilityTests`; the zero-warning half is Step 4's `tools/warnings.sh core`) and A30 (`CodecDocumentationTests.EveryPublicMember_IsDocumented` and the five sample rows).

- [ ] **Step 4: Run test to verify it passes**

Run: `git ls-files 'src/*.csproj' | LC_ALL=C sort | diff - tools/gates/src-projects.txt && $CAP tools/test.sh --project core --timeout 1200 "CodecDocumentationTests|CorePortabilityTests|PortedFileHeaderTests|SimpleFormatsAcceptanceTests" && $CAP tools/warnings.sh core`, then `csharpier format` on the changed C# files
Expected: no diff; PASS; `tools/warnings.sh core` lists no warning.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/README.md src/Darkraise/Imaging/Codecs/Ico CHANGELOG.md CLAUDE.md tests/Darkraise.Tests/Imaging
git commit -m "docs(simple): document the simple format codecs"
```

### Task 30: CI evidence: push, references, Windows, macOS, AOT, corpus, bench and fuzz

**Files:**
- Modify: `tests/assets/verification/fuzz/bmp-decode/campaigns.jsonl`, `tests/assets/verification/fuzz/ico-decode/campaigns.jsonl`, `tests/assets/verification/fuzz/tga-decode/campaigns.jsonl`, `tests/assets/verification/fuzz/pnm-decode/campaigns.jsonl`, `tests/assets/verification/fuzz/qoi-decode/campaigns.jsonl`, `tests/assets/verification/fuzz/gif-decode/campaigns.jsonl` (the campaign lines; also the ledger of each target register row 6's note names)
- Modify: `tests/Darkraise.Tests/Imaging/simple-formats.acceptance.cs` (A2, A32, A25's ledger half)
- Modify: `docs/dforge/registers/2026-12-07-simple-formats.md` (the dispatch evidence)
- Test: `tools/tests/test_simple_formats_acceptance.py`

**Interfaces:**
- Consumes: every earlier task.
- Produces: the dispatch evidence of A1, A2, A21, A22, A25, A26, A28 and A32; gate 4's ledger lines; gates 1, 3, 5 and 6.

**Items:** 1, 2, 3, 4, 5, 6
**Depends on:** Task 29
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_simple_formats_acceptance.py::test_no_fact_is_skipped` (unit): no fact of the acceptance file carries `Skip`, and none has an empty body; fails today because `A2_…`, `A25_…` and `A32_…` are skipped with `Task 30`.
- `simple-formats.acceptance.cs::A25_…` (integration, one added assertion): for each of the five stores, `campaigns.jsonl` holds a line with `seconds` of at least 3,660 and `findings` 0; fails today because the fact is skipped and the five ledgers are empty.
- `simple-formats.acceptance.cs::A2_…` (integration): neither `conformance/bmp-suite/manifest.json` nor `conformance/qoi-suite/manifest.json` holds a `pending` mark, every case records an `outcome`, and every suite file that is materialized passes `ConformanceRunner` (none on a checkout without the fetched suites; the `corpus=true` dispatch runs them all); fails today because the fact is skipped.
- `simple-formats.acceptance.cs::A32_…` (unit): read from the repository root, `BmpWicParityTests.cs`'s `DiffersFromWic` list names exactly the variants `tools/conformance/bmp_outcome_changes.json` rules `new` for `BmpWicParityTests`, and every inventory row for a file under `tests/Darkraise.Win32UI.Tests` names `none`, `Task 10` or `Task 17`; fails today because the fact is skipped.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_simple_formats_acceptance -v`
Expected: FAIL in `test_no_fact_is_skipped`.

- [ ] **Step 3: Implement**

1. Write the test and the three facts, removing their `Skip`; A25 stays red until step 6.
2. Gate 1: `git merge master`. Resolve a conflict in a list (`FuzzTargets.All`, `FORMATS`, `rows.json`, `register.json`, `CodecChecks.Codecs`) by keeping both sides; set `--minimum-expected-checks` to the merged `CheckRegistry.All.Count` at its four places. Then the Integration check, green except A25.
3. `ALLOW_PUSH=1 git push -u origin feat/simple-formats`; `tools/ci-wait.sh --event push` exits 0 (gate 5). Every dispatch below runs as a background task with its own timeout, one at a time (`tools/ci-dispatch.sh` refuses an ambiguous run), and none changes HEAD.
4. The dispatches, each through `tools/ci-dispatch.sh` with the `--expect-step` of its job (`docs/dforge/gates.md` gives those of gates 6 and 10): `references=<f>:verify` for `bmp`, `ico`, `tga`, `pnm`, `qoi` (A1's reference half); `references=<f>-encode:verify` for the same five (A21, A22); `corpus=true` (gate 6; A1, A2); `windows=true` (A22, A32: the Win32UI suite with Task 10's and Task 17's changes); `macos=true` (A22); `aot=true` (A28); `bench=true` with no `bench_rows`, so the existing rows run too (A26).
5. The campaigns: `fuzz=<id> fuzz_minutes=61` for `bmp-decode`, `ico-decode`, `tga-decode`, `pnm-decode`, `qoi-decode` and `gif-decode` (Task 18's rename), and for each target register row 6's note names under the shared-file rule of Global Constraints. After each run, download its artifact with `gh run download <run id> -D "$TMPDIR/fuzz-<id>"`.
6. After the last campaign: `python3 tools/fuzz/run.py take "$TMPDIR/fuzz-<id>"` for each, then `python3 tools/gates/fuzz_floor.py` prints `fuzz floor: met` (gate 4, A25). A finding is a defect: reproduce it with the committed repro, fix it by dforge:systematic-debugging with a test, and run that target's campaign again on the fixed code.
7. A failed dispatch is fixed in a commit, pushed with `ALLOW_PUSH=1`, and run again together with every campaign whose source paths the fix changed; a failure that needs the owner stops the run: `scripts/auto-run stop --reason "simple formats Task 30: <dispatch>: <failure>"`.
8. Record each run's id and conclusion: `bash <plugin-root>/scripts/register set docs/dforge/registers/2026-12-07-simple-formats.md <row> planned --note "<dispatch> run <id> green"` for rows 1 to 6 (row 6: the `bmp-decode` campaign and gate 7's evidence, the cancellation tests of Task 9).
9. Commit (Step 5), push with `ALLOW_PUSH=1`, and `tools/ci-wait.sh --event push` exits 0 on the final HEAD.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 300 python3 -m unittest tools.tests.test_simple_formats_acceptance -v && $CAP tools/test.sh --project core --timeout 900 "SimpleFormatsAcceptanceTests" && python3 tools/gates/fuzz_floor.py && python3 tools/gates/conformance_pending.py && git merge-base --is-ancestor master HEAD && echo "contains master"`
Expected: PASS; `fuzz floor: met`; `conformance pending: none`; `contains master`.

- [ ] **Step 5: Commit**

```bash
git add tests/assets/verification/fuzz tests/Darkraise.Tests/Imaging/simple-formats.acceptance.cs tools/tests/test_simple_formats_acceptance.py
git add -f docs/dforge/registers/2026-12-07-simple-formats.md
git commit -m "test(simple): record the CI and fuzz evidence"
```
