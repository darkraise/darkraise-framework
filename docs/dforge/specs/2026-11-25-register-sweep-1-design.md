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
the five call sites passing it change, and `PngChunkReaderTests.Read_ACriticalChunkWithABadCrc_IsMalformed`'s IDAT
case moves to a `VerifyImageData` test (its non-IDAT critical-chunk case stays on `Read`).
The CRC failure message is unchanged. The ancillary chunks keep their CRC checks during the walk, as today.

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
info (an explicit `[JsonSerializable(typeof(ExportPreset))]` is added to `ExportJsonContext`). A `null` or
non-object element, or one that fails with `JsonException` or `ArgumentException`, is skipped; the rest load in file
order. A file that is not JSON, or whose root lacks a `presets` array, loads as empty, as today; so does a file that
cannot be read (`IOException`, `UnauthorizedAccessException`).

The store remembers what its last `Load` read whole: the file's bytes (as a SHA-256) when every element loaded, and
nothing otherwise (a skip, an unreadable or unparseable file, or no `Load` yet). `Save` reads the file on disk
first. When no file exists, it writes. When the file's bytes match what this store last read whole, it replaces the
file with no backup. Otherwise — the file changed since it was read, was read only in part, could not be read, or
this store never loaded it — `Save` copies it to `export-presets.json.bak` (replacing an older `.bak`) and then
replaces it. If `Save` cannot read the existing file or the copy fails, it throws the `IOException` and leaves the
file as it was, as a failing `AtomicFile.Replace` does today; `ExportAsViewModel`'s handling of a throwing `Save`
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
- interlaced PNG token check: a token cancelled from the sink after the first rows of an Adam7 pass stops the
  decode with `OperationCanceledException` within 256 further rows;
- GIF token check: a GIF encode of several frames whose token is cancelled by the frame enumerator after the first
  frame stops with `OperationCanceledException` before the next frame is written (`GifCodec`'s checks are in
  encode; it does not decode);
- `ScmlUpdate` fault propagation: a `CodecFaultException` from decoding reaches the caller unwrapped;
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
every Windows codec is listed after every portable codec in `Codecs`; `png` and `bmp` decode with `PngCodec` and
`BmpCodec`; `gif` decodes with `WicGifCodec` and encodes with `GifCodec`. It runs only on the Windows leg; until
that leg runs the row records it as unexercised.

### 3.10 CI summary names Theory rows (CI #5)

`read_suite` names a result by `UnitTestResult@testName` when it is non-empty, prefixed with
`TestMethod@className` + `.` when `testName` does not already start with the class name; otherwise it falls back to
`className.name` as today. `tools/test-ci-summary.py` gains a case with two rows of one Theory.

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
A4. [test, high] `BmpCodec` reports `BitsPerSample` 1, 4 and 8 for palette images of those depths, 8 for 24 and 32-bit, 5 for 16-bit 5-5-5, 6 for a 5-6-5 bitfield image, and 4 and 8 for RLE4 and RLE8; `PngCodec`'s values are unchanged.
A5. [test, high] Inflating a compressed iCCP profile or XMP packet acquires its scratch, growth and output buffers through `CodecBuffers` (each acquisition seen by the test hook, none larger than the cap plus one scratch) and returns the same bytes as today.
A6. [test, neg, high] A PNG whose IHDR fails the decode limits, or whose image data is too small for its declared size, is refused without reading any IDAT payload byte (a counting source sees reads of chunk headers only).
A7. [test, high] A PNG with a corrupt IDAT CRC is still refused with today's message, before the sink begins.
A8. [test, high] A BMP RLE file whose stream is a single end-of-bitmap command decodes at its declared size within the limits, every pixel opaque black; one over the limits is refused before the sink begins.
A9. [test, neg, high] An SCML project whose images' identified sizes together pass `MaxDecodedImageBytes` is refused with today's message before the image that crosses the budget is decoded.
A10. [test, high] `ExportPresetStore.Load` on a file holding readable and unreadable entries (an unknown format, options that do not match the format, a wrong JSON type for one entry) returns every readable entry in file order.
A11. [test, high] `Save` over a file this store did not last read whole (read in part, unreadable when loaded, changed on disk since, or never loaded) first leaves a byte-identical copy at `export-presets.json.bak`, replacing an older one; then writes the new presets.
A12. [test, neg, high] `Save` over the unchanged file this store last read whole, or with no file present, writes no `.bak`; and a `Save` whose backup copy fails leaves the original file unchanged.
A13. [test, high] Each hardening fix of codec row #10 except the `FileSource` handle release has a regression test, and the CI run of that fix's mutant branch fails it.
A14. [test, high] On the Windows leg, the default registry plus `AddWindowsCodecs` lists every Windows codec after every portable one, decodes `png` and `bmp` with the portable codecs, and decodes `gif` with `WicGifCodec` while encoding it with `GifCodec` (unexercised until that leg runs).
A15. [test, high] The CI job summary names each row of a Theory by its own display name, so two rows of one Theory are told apart; a Fact keeps `Class.Method`.
A16. [test, high] No `ChangeDebouncerTests` test that uses `Recorder` waits on real time, and the test project has one manual `TimeProvider`, used by both `ChangeDebouncerTests` and `CrawlClientTests`.
A17. [test, neg, high] The portable CI run of the branch's head passes with no new exclusion trait and no test removed.

## Riskiest assumption

That moving the `Recorder` tests onto the manual clock makes every report observable synchronously from
`Advance`: if the debouncer reported on another thread, `Next()` would still have to wait. Evidence (read
2026-11-25): `ChangeDebouncer` creates its only timer through the injected `TimeProvider`
(`src/Darkraise/Git/Watching/ChangeDebouncer.cs`, constructor), and the report is called only from `OnTimer`, inside
the timer callback, under `_dispatch` (same file, `OnTimer`); the manual clock fires callbacks on the thread calling
`Advance`. Whether `CrawlClientTests` depends on its clock's fire-all-at-target semantics is unverified — the plan's
first task verifies it.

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
