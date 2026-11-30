# Register sweep 1 — design

**Written 2026-11-25.** Closes the owner-independent open rows of `docs/dforge/registers/2026-11-25-ci-on-ghr.md`
(#4, #5, #6) and `docs/dforge/registers/2026-11-24-codec-architecture.md` (#4, #5, #8, #9, #10, #11, #12, and the
decode half of #13). darkraise-framework at `d81b6b68`.

**Execution strategy:** sequential — inline execution; one plan on `feat/register-sweep-1`, each task verified by a push.

**Depth:** full — risk

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-11-25).

1. **Process.** "Full dforge flow (Recommended)".
2. **Codec #13, which codec decodes.** Asked whether to amend §3.5 of the codec-architecture spec so the decode
   calls use the codec whose `Sniff` matched instead of `Find(formatId, Decode)`. Answer: **"Amend: use the
   sniffing codec (Recommended)"**.
3. **Codec #4, the meaning of `ImageInfo.BitsPerSample`.** Answer: **"Stored depth, PNG's way (Recommended)"**:
   palette images report their index depth, direct colour the widest channel. Only BMP changes.
4. **Codec #9, entries `ExportPresetStore.Load` cannot read.** Answer: **"Skip + keep a backup (Recommended)"**.
5. **Out of scope** (stated with the Process line, not contested): CI #2 (an owner repository setting), CI #3 and
   codec #3 (Windows and macOS legs wait for billing), codec #6 (the `Microsoft.DotNet.ILCompiler` advisory comes
   from the SDK's implicit AOT pack, not from a reference in this repository), codec #7 (a `Category=Corpus` case,
   which no CI leg runs), and the WIC half of codec #13 (Windows only, unverifiable until the Windows leg runs).
6. **Verification** follows the ci-on-ghr spec's Decision 6: no build or test on the dev host; every check is a
   push of `feat/register-sweep-1` and its pool run.
7. **Spec review** (2026-11-25): "Approve and run unattended". Early CI on the uncovered Windows and macOS legs:
   "No early run (Recommended)". The worktree question noted the repository rule that the primary checkout stays
   on `master`; the owner chose "Work in place on a new branch".

Early CI: none

Finish: merge

Worktree: in-place

## 1. Goal and scope

Fix the defects and test gaps the codec-architecture final review and the ci-on-ghr work left open, so the M1
foundations carry no known resource-bound, data-loss or resolution bug into the M2 codecs. Each row in scope is
closed `done` with its evidence, or `done` by a recorded ruling where the design below rules that no code change is
right. The rows out of scope stay open as they are; codec #13 is split so its WIC half stays open.

## 2. Where it stands (read 2026-11-25)

- `CodecRegistry.ResolveDecoder` calls `DetectIn` (returns the matching codec's `ImageFormatInfo`) and then
  `Find(format.Id, Decode)`, the first codec of that id in resolution order (`src/Darkraise/Imaging/Codecs/CodecRegistry.cs`).
- `BmpCodec.Describe` sets `BitsPerSample = 8` for every BMP; `PngCodec` reports `Header.BitDepth`.
- `PngChunkReader.Inflate` copies its input (`compressed.ToArray()`), allocates an 80 KiB scratch with `new`, and
  grows a `MemoryStream` up to `MaxMetadataBytes` (16 MiB); none of it goes through `CodecBuffers`, so
  `CodecBuffers.AcquiredForTests` cannot see it.
- `PngCodec.Decode` calls `PngChunkReader.Read(readImageData: true)`, which CRC-checks every IDAT payload while
  walking, before `CheckImage`, the `MaxDecompressedBytes` check and the deflate-ratio check.
- `BmpCodec.Decode` begins the sink for the declared size before reading an RLE stream. `CheckImage` has already run
  in `ParseHeader`.
- `ScmlImport.ReadImages` decodes each image, then adds its decoded size to the project budget
  (`MaxDecodedImageBytes`, 512 MiB) and refuses once past it.
- `ExportPresetStore.Load` returns an empty list when any entry fails, and `ExportAsViewModel` saves the in-memory
  list on the next preset change, replacing the file.
- `tools/ci-summary.py` names a result by `TestMethod@className` + `@name`; the portable run of 2026-11-25 (run
  45545367273, job 138975316242) lists `SpatialTileRendererTests.TileByTile_EqualsOneBuffer_ForEachPreview` three
  times under "slowest" with no way to tell the rows apart.
- `ChangeDebouncerTests` has a `ManualClock`, used by some tests; the `Recorder` tests still wait on real time
  (`Next` up to 3 s, `AssertQuiet` 300 ms each). `CrawlClientTests` has a second `ManualClock` with different
  semantics (fires every due timer at the target time, in list order, ignoring re-arms).
- `tests/Darkraise.Win32UI.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs` ends its A10 test with
  `Assert.Equal(CodecPriority.SystemFallback, -100)` under a comment claiming the portable PNG codec outranks every
  Windows codec; nothing checks that claim. The portable file's `Assert.Equal(-100, CodecPriority.SystemFallback)`
  pins the spec's value beside real resolution checks and stays.

## 3. Design

### 3.1 Registry decodes with the codec that recognised the content (codec #13)

`DetectIn` returns the matching `IImageCodec` (null when none). `Detect` returns its `Format`. `ResolveDecoder` uses
that codec directly: no `Find` call. The frame-index and multi-frame checks are unchanged. `Find` and `Encode` are
unchanged. The codec-architecture spec §3.5 sentence "decoding then resolves `Find(id, Decode)`" becomes "decoding
uses the codec whose `Sniff` (or `SniffWithHint`) matched"; its sentence "for each operation the registry picks …
the one with the highest priority" gains "for encoding and `Find`; detection asks in that order and decoding uses
the codec that matched". The CHANGELOG records it under the codec entry.

### 3.2 `BitsPerSample` for BMP (codec #4)

`BmpCodec.Describe` reports the stored depth: the bit count for 1, 4 and 8-bit palette images; 8 for 24-bit and for
32-bit without masks; for masked images (16-bit default 5-5-5 and `BI_BITFIELDS`) the widest of
the colour channel masks' bit counts (5-5-5 → 5, 5-6-5 → 6, 8-8-8 → 8). RLE4 and RLE8 report 4 and 8. The
`ImageInfo.BitsPerSample` doc comment gains "for a palette image, the index depth".

### 3.3 PNG metadata inflate through `CodecBuffers` (codec #5)

`ReadIccp(byte[] chunk)`, the iTXt reader and `Inflate(byte[] array, int offset, int count)` take the chunk's
array and a range instead of spans, so `Inflate` reads through a `MemoryStream` over that range (no copy). It rents
its scratch from `CodecBuffers.Rent` and returns it in `finally`, inflates into a rented buffer that grows by
renting a larger one (capped at `MaxMetadataBytes`, returned in `finally`), and hands back an exact-length array
from `CodecBuffers.Allocate`. `ZLibStream`'s own internal buffers are out of reach and out of scope. Output is
unchanged; only the acquisitions change.

### 3.4 PNG limits before the CRC walk (codec #11, PNG half)

`PngCodec.Decode` calls `PngChunkReader.Read(readImageData: false)`, which collects the IDAT segments without
reading their payloads, runs `CheckImage`, the `MaxDecompressedBytes` check and the deflate-ratio check, then
CRC-checks the IDAT segments in file order through a new `PngChunkReader.VerifyImageData` (the existing 64 KiB
slice fold), then begins the sink. With no caller left passing `true`, the `readImageData` parameter is removed;
the nine call sites passing it change, and `PngChunkReaderTests.Read_ACriticalChunkWithABadCrc_IsMalformed`'s IDAT
case moves to a `VerifyImageData` test (its non-IDAT critical-chunk case stays on `Read`).
`VerifyImageData` takes the decode's token and checks it at least once per 16 slices (1 MiB). A zero-length IDAT
keeps its CRC check during the walk (a four-byte read, no payload), since it is not recorded as a segment. The CRC
failure message is unchanged. The ancillary chunks keep their CRC checks during the walk, as today.

### 3.5 BMP RLE bound (codec #11, BMP half) — ruling, no code change

An RLE stream may legally cover the whole declared size in two bytes (an end-of-bitmap command leaves every pixel
opaque black), so no compressed-size plausibility bound exists that does not refuse valid files. The sink's
allocation for the declared size is bounded by `DecodeLimits` (`CheckImage` in `ParseHeader`) alone; PNG can add
a deflate-ratio check because deflate has a maximum expansion, and RLE has none.
The row closes by this ruling, with a test pinning both halves (A11).

### 3.6 SCML budget before decoding (codec #8)

`ReadImages` calls `Registry.Identify` with the same limits first, adds `Width × Height × 4` to the running total,
refuses with the existing message when the total passes the budget, and decodes only then. A file that fails to
identify is reported through the existing `Unreadable` path. Each image's header is walked twice (identify, then
decode); for the small PNGs of an SCML project that cost is accepted.

### 3.7 Export presets skip bad entries and keep a backup (codec #9)

`Load` parses the file as a `JsonDocument` holding the `ExportPresetFile` shape (camelCase, so the array is
`presets`), then deserializes each element of `presets` alone through the source-generated `ExportPreset` type
info (an explicit `[JsonSerializable(typeof(ExportPreset))]` is added to `ExportJsonContext`). An element is
readable only when it deserializes without `JsonException`, `ArgumentException` or `NotSupportedException` and has
a non-null `Name` and `Settings`; any other element (including `null` or a non-object) is skipped; the rest load in file
order. A file that is not JSON, or whose root lacks a `presets` array, loads as empty, as today; so does a file that
cannot be read (`IOException`, `UnauthorizedAccessException`).

The store remembers what its last `Load` read whole: the file's bytes (as a SHA-256) when every element loaded, and
nothing otherwise (a skip, an unreadable or unparseable file, or no `Load` yet). `Save` reads the file on disk
first. When no file exists, it writes. When the file's bytes match what this store last read whole, it replaces the
file with no backup. Otherwise — the file changed since it was read, was read only in part, could not be read, or
this store never loaded it — `Save` writes the bytes it just read to `export-presets.json.bak` through
`AtomicFile.Replace` on a new `AtomicWriteChannel` (`preset-backup`), replacing an older `.bak`, and then replaces
the presets file. If `Save` cannot read the existing file or the backup write fails, it throws what
`AtomicFile.Replace` throws (a failed read is translated the same way) and leaves both files as they were; `ExportAsViewModel`'s handling of a throwing `Save`
is unchanged. After a successful `Save` the store remembers the bytes it wrote as read whole.

### 3.8 Regression tests for the hardening fixes (codec #10)

One test per fix named in the row, each in the suite file of the code it covers:

- sliced PNG CRC: an IDAT over 64 KiB with a correct CRC decodes and with one flipped CRC byte fails, and no
  acquisition over 64 KiB happens for the CRC;
- `iptc.bin` cap: a `.dfp` whose `metadata/iptc.bin` declares more than `FormatCaps.IptcBlockBytes` is refused
  with `MalformedFileException` naming the entry (`DfpReader.ReadEntry`), and one at the cap opens with its block;
- `SniffLength` bound: `CodecRegistryBuilder.Add` refuses -1 and 4097 and accepts 0 and 4096;
- read-only `Codecs`: `CodecRegistry.Codecs` is not an array and refuses mutation through `IList<IImageCodec>`;
- `SeekableStreamSource` past-end read: a read at or past the end returns 0 without seeking the stream;
- interlaced PNG token check: a byte-source wrapper, armed when the sink begins, cancels the token when a read
  reaches pass 6 of a tall incompressible interlaced image at least 1,000 rows before the pass ends; the decode throws
  `OperationCanceledException` with no `WriteRows` call, having requested under 256 rows of that pass plus 64 KiB
  after the cancel (Fable ruling 5);
- GIF token check (before LZW): a one-frame encode into an output stream that cancels the token when it receives the
  graphic-control extension throws `OperationCanceledException`, and no byte follows the local colour table; the
  check inside the frame copy has no deterministic seam and gets no test (Fable ruling 3);
- `ScmlUpdate` fault propagation: an internal `ScmlUpdate.Plan` overload takes a `CodecRegistry`; a fake codec whose
  `Decode` throws `InvalidOperationException` makes the `CodecFaultException` leave `Plan` (Fable ruling 6);
- pooled buffer clear: a `PixelBuffer.Allocate` whose plane comes from a rented array that held non-zero bytes reads
  all zero.

The `FileSource` handle release on a failed `RandomAccess.GetLength` gets no test: nothing outside the constructor
reaches that path, and no seam can make `GetLength` fail on a handle `File.OpenHandle` just opened. Its row note
records the ruling.

Each test is shown to fail with its own fix reverted: one throwaway branch per fix,
`feat/register-sweep-1-mutant-<n>`, each reverting exactly that fix on the sweep's head, pushed one after another
(the pool runs one job per runner). The ledger records, per mutant, the run id and the failing tests; other tests
failing as well is allowed. The branches are deleted afterwards and never merged.

### 3.9 Windows A10 checks real resolution (codec #12)

`AddWindowsCodecs` adds WIC JPEG, TIFF and GIF only (`WindowsCodecs.cs`), and the portable `GifCodec` encodes only,
so today no id is decoded by both sides and the comment's claim has nothing to test. The final `Assert.Equal` and
its comment are replaced by what holds for `CodecRegistry.CreateDefault().ToBuilder().AddWindowsCodecs().Build()`:
every Windows codec is listed after every portable codec in `Codecs`; `Detect` names `png` and `bmp` content with
the `PngCodec` and `BmpCodec` format instances and `gif` content with `WicGifCodec`'s; `Find("gif", Encode)` is the
`GifCodec`. It runs only on the Windows leg. A throwaway branch compile-checks the Win32UI test project on the pool
(`-p:EnableWindowsTargeting=true`); A14 is outside this sweep's pass gate, and row #12 closes with the note
"Windows assertion unexercised — runs with codec row #3".

### 3.10 CI summary names Theory rows (CI #5)

`read_suite` names a result by `UnitTestResult@testName` when it is non-empty, prefixed with
`TestMethod@className` + `.` when `testName` does not already start with the class name; otherwise it falls back to
`className.name` as today. The task first reads the real `UnitTest`/`UnitTestResult` attributes of a Theory from a
pool run (a throwaway `feat/register-sweep-1-trx-probe` branch that prints them from the TRX), and the new case in
`tools/tests/test_ci_summary.py` copies those values verbatim; if `testName` does not carry the data row, the task
stops and reports instead of shipping this rule.

### 3.11 One manual clock, and the debouncer recorder on it (CI #4, #6)

A shared `tests/Darkraise.Tests/ManualClock.cs` (`internal sealed class ManualClock : TimeProvider` in
`Darkraise.Tests`) takes the debouncer's semantics — timers fire in due order, each at its own due time, re-arms
included — and offers both `GetTimestamp` and `GetUtcNow` (a fixed epoch plus elapsed ticks). Both test classes drop
their private copies. `Recorder` takes a `ManualClock`: `Next()` advances the clock in 10 ms steps until a report arrives, failing
after `debounce × MaxDelayFactor` with no report, so a step never jumps across a grace window (the default 250 ms or
a test's 100 ms); `AssertQuiet(period)` advances by `period` in the same steps and asserts no report arrived. The
tests whose subject is a report running concurrently with `Dispose` (they block a report handler on purpose) keep
real threads and real time.

## Acceptance

A1. [test, high] When two decoding codecs share a format id and the higher-priority codec's `Sniff` declines the content, `Identify`, `Decode`, `DecodeToBuffer` and `DecodeRegion` use the codec whose `Sniff` matched, and `Detect` returns that codec's format.
A2. [test, neg, high] A decoding codec whose `Sniff` and `SniffWithHint` declined the content is never asked to identify or decode it.
A3. [test, high] `Find` and `Encode` resolve as before: the highest-priority codec of the id with the capability, earliest added on a tie.
A4. [test, high] `BmpCodec` reports `BitsPerSample` 1, 4 and 8 for palette images of those depths, 8 for 24 and 32-bit, 5 for 16-bit 5-5-5, 6 for a 5-6-5 bitfield image, 10 for 10-10-10, 1 when all three colour masks are zero, and 4 and 8 for RLE4 and RLE8; `PngCodec`'s values are unchanged.
A5. [test, high] Inflating a compressed iCCP profile or XMP packet acquires its scratch, growth and output buffers through `CodecBuffers` (each acquisition seen by the test hook, none larger than the cap plus one scratch) and returns the same bytes as today; a profile larger than the first growth size shows the scratch, at least two growth requests and a final request equal to the inflated length, and a stream inflating past 16 MiB yields no metadata with no request over `MaxMetadataBytes`.
A6. [test, neg, high] A PNG whose IHDR fails the decode limits, or whose image data is too small for its declared size, is refused without any `ReadAt` range overlapping an IDAT payload (a recording source).
A7. [test, high] A PNG with a corrupt IDAT CRC, including a zero-length IDAT, is still refused with today's message before the sink begins, and a token cancelled during the CRC pass stops it with `OperationCanceledException` before the sink begins.
A8. [test, high] A BMP RLE file whose stream is a single end-of-bitmap command decodes at its declared size within the limits, every pixel opaque black; one over the limits is refused before the sink begins.
A9. [test, neg, high] An SCML project whose images' identified sizes together pass `MaxDecodedImageBytes` is refused with the budget message even when the image that crosses the budget has a corrupt IDAT CRC (so it was identified, not decoded), while the same corrupt image under the budget reports the CRC message.
A10. [test, high] `ExportPresetStore.Load` on a file holding readable and unreadable entries (an unknown format, options that do not match the format, a wrong JSON type, an unknown `kind`, options with no `kind`, `"settings": null`, a missing `name`) returns every readable entry in file order and does not throw.
A11. [test, high] `Save` over a file this store did not last read whole (read in part, unreadable when loaded, changed on disk since, or never loaded) first leaves a byte-identical copy at `export-presets.json.bak`, replacing an older one; then writes the new presets.
A12. [test, neg, high] `Save` over the unchanged file this store last read whole, or with no file present, writes no `.bak`; and a `Save` whose backup write fails leaves the presets file and any older `.bak` byte-identical.
A13. [test, high] Each hardening fix of codec row #10 except the `FileSource` handle release has a regression test, and the CI run of that fix's mutant branch fails it.
A14. [test, high] (outside this sweep's pass gate) On the Windows leg, the default registry plus `AddWindowsCodecs` lists every Windows codec after every portable one, detects `png` and `bmp` with the portable codecs and `gif` with `WicGifCodec`, and encodes `gif` with `GifCodec` (unexercised until that leg runs).
A15. [test, high] The CI job summary names each row of a Theory by its own display name, so two rows of one Theory are told apart; a Fact keeps `Class.Method`; the unit case's fixture copies attributes read from a real pool TRX.
A16. [test, high] The `Darkraise.Tests` assembly holds exactly one `TimeProvider` subclass, used by both `ChangeDebouncerTests` and `CrawlClientTests`; and no `Thread.Sleep`, `Stopwatch` or timed `TryTake` remains in `ChangeDebouncerTests` outside the two `BlockingReports` tests (an inspection line in the ledger).
A17. [test, neg, high] The portable CI run of the branch's head passes with no new exclusion trait and no test removed.

## Riskiest assumption

That moving the `Recorder` tests onto the manual clock makes every report observable synchronously from
`Advance`: if the debouncer reported on another thread, `Next()` would still have to wait. Evidence (read
2026-11-25): `ChangeDebouncer` creates its only timer through the injected `TimeProvider`
(`src/Darkraise/Git/Watching/ChangeDebouncer.cs`, constructor), and the report is called only from `OnTimer`, inside
the timer callback, under `_dispatch` (same file, `OnTimer`); the manual clock fires callbacks on the thread calling
`Advance`. Whether `CrawlClientTests` depends on its clock's fire-all-at-target semantics is unverified — the plan's
first task verifies it.

## Review rulings

Fable spec review, round 1 (2026-11-25): 26 rulings, 0 undecided, 0 Blocker and 0 High open; report
`.dforge/spec-review-2026-11-25-register-sweep-1-design-1-report.md`. They are binding on the plan; where a ruling
refines §3 beyond the text above, the ruling governs.

1. Critic Blocker §3.7 — resolved by the last-read-whole rule (fresh store per dialog, one Load).
2. Critic Blocker §3.9/A14 — resolved as to what is asserted; compile and run handled by ruling 11.
3. GIF token test — encode one frame into a stream that cancels on the graphic-control extension; the frame-copy check gets no test.
4. Per-fix mutants — one `feat/register-sweep-1-mutant-<n>` branch per fix; runs queue per ref without cancelling.
5. Interlaced PNG token test — cancel from the byte source inside pass 6, bounded by bytes requested after the cancel.
6. `ScmlUpdate` — internal `Plan` overload taking a `CodecRegistry`; a fake codec throws to raise `CodecFaultException`.
7. A9 — the crossing image has a corrupt IDAT CRC, so before/after-decode ordering shows in the message.
8. Presets — readable means no `JsonException`/`ArgumentException`/`NotSupportedException` and non-null `Name` and `Settings`; four more fixture entries; `Load` never throws.
9. A15 — read real TRX attributes from a pool probe first; the fixture copies them; stop if `testName` lacks the row; the test file is `tools/tests/test_ci_summary.py`.
10. Backup — written from the bytes already read, through `AtomicFile.Replace` on a new `preset-backup` channel; failures surface as `AtomicFile.Replace`'s; tests use `VerificationHooks` and a `FileShare.None` hold.
11. A14 — compile-checked on the pool by a throwaway branch; outside the pass gate; row #12 closes noting it runs with codec row #3; decode assertions via `Detect`.
12. CRC pass — `VerifyImageData` takes the token, checked at least once per 1 MiB; tested before the sink begins.
13. Zero-length IDAT — keeps its CRC check during the walk; the segment list is unchanged.
14. A6 — no `ReadAt` range overlaps an IDAT payload (recording source).
15. Inflate buffers — first growth rent no larger than the scratch (81,920 bytes), then doubling to the cap; the uncompressed iTXt copy moves to `CodecBuffers.Allocate`; A5 assertions as written.
16. A16 — one `TimeProvider` subclass in the assembly, plus a ledger inspection line.
17. Bit depth — channel width is `MaskChannel`'s bit count; 10-10-10 reports 10; all-zero colour masks report 1; alpha never counts; `ImageInfo` comment says "may differ from"; codec-architecture §3.4 gains the palette clause.
18. Throwing `Save` in the dialog — the store keeps its design; the editor is untouched; the UI-warning row gains "report a failed preset save instead of letting it escape the click handler".
19. SCML total — `(long)Width × Height × 4` from `Identify`, once per distinct file, before decoding; the post-decode addition is removed; a failed `Identify` takes the decode's catch filter.
20. §3.1 — no `src` caller depends on `Find` for decoding; A1 observes via `Detect` and pixels; amended §3.5 reads A10 as "when both recognise the content"; the `AddWindowsCodecs` skip rule is noted for M2.
21. BMP RLE — ruling stands; the row records that a tiny RLE file allocates up to `MaxPixels × 4`, so untrusted callers must set `DecodeLimits`.
22. `readImageData` removal touches nine call sites (two in `PngCodec`, five in `PngChunkReaderTests`, two in `PngEncoderTests`).
23. Accepted residuals — one `.bak` slot; unknown properties dropped on Save; the read-to-rename window unguarded, as today.
24. Mechanics — the sliced-CRC test calls `VerifyImageData` directly, after §3.4 lands; mutants are hand-written reverts on the sweep's head; the pooled-clear test reuses the same pool bucket on one thread; a mutant branch may narrow its workflow to the test's class and drop `--minimum-expected-tests`.
25. Scope — one sequential plan; order: shared `ManualClock` first, §3.10 early, §3.4 before §3.8.
26. WIC bit depth — `WicCodec` reports 8 or 16 regardless of stored depth; unchanged (Decision 3); recorded on row #4.

## Critic findings

Critic round (dforge:judge-opus, 2026-11-25): 2 Blocker, 2 High, 5 Medium, 5 Nit; report
`.dforge/critic-2026-11-25-register-sweep-1-design-report.md`.

- [Blocker] §3.7 could overwrite every preset with no backup when the file was locked at `Load` or changed by another
  instance — fixed: `Save` backs up unless the file on disk is byte-identical to what this store last read whole, and
  aborts when the read or the copy fails (A11, A12).
- [Blocker] §3.9/A14 tested formats no Windows codec shares, and the GIF part could not pass — fixed: A14 asserts the
  resolution that actually holds.
- [High] GIF token checks are in encode, not decode — fixed in §3.8.
- [High] One all-reverted mutant cannot show each test guards its own fix — fixed: one mutant branch per fix (§3.8, A13).
- [Medium] `readImageData` removal breaks a test and five call sites — fixed in §3.4.
- [Medium] `Next()` jumping `debounce × MaxDelayFactor` crosses grace windows — fixed: 10 ms steps with a cap (§3.11).
- [Medium] camelCase `presets` key and null elements — fixed in §3.7.
- [Medium] skipped presets and the `.bak` leave no user-visible trace — answered: a dialog warning is new UI and
  goes through dforge:ui-ux; recorded as its own register row, out of this sweep. The `.bak` keeps the data.
- [Medium] `Inflate` signatures and A5's reach — fixed in §3.3 and A5.
- [Nit] `BI_ALPHABITFIELDS` is refused — fixed in §3.2.
- [Nit] "as for every format" — fixed in §3.5.
- [Nit] amend codec-architecture spec's priority sentence too — fixed in §3.1.
- [Nit] double header walk in §3.6 — accepted, stated in §3.6.
- [Nit] decide the `FileSource` seam — decided: no test, ruled in §3.8.
