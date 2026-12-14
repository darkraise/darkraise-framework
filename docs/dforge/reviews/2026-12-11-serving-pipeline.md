# Review record: 2026-12-11-serving-pipeline

Plan: docs/dforge/plans/2026-12-11-serving-pipeline.md
Retained: 2026-12-15

Review depth: full (spec,task-risk:4)
Acceptance QA: complete — 30 pass, 0 fail, 0 flaky, 6 cannot-test, 0 demo
final review lens code-quality — 0 Critical, 2 Important, 8 Minor; fixed 9, rejected 1; parts lang-csharp=4,lang-python=2,docs-comments=3,type-design=1
final review lens security — 0 Critical, 2 Important, 4 Minor; fixed 5, rejected 1
final review lens silent-failures — 0 Critical, 2 Important, 5 Minor; fixed 7, rejected 0
final review lens test-quality — 0 Critical, 6 Important, 4 Minor; fixed 8, rejected 2
Test ratio: 36699 test / 33237 code lines (1d069b0..bed934a)
Final review: clean (commits ab086048b..18e5d60)

## Amendments

## A1 — Task 1
Reason: no Task 4 test exercises the `serve` verb; `Serve` completes only in Task 6.
Cost if wrong: one clause.
### Old
````text
3. `decode` streams `CodecRegistry.CreateDefault()` decodes with `MaxDecompressedBytes = share`; `serve` is a placeholder verb that prints `{"outcome":"NotBuilt"}` until Task 4 fills it (Task 4's tests exercise it).
````
### New
````text
3. `decode` streams `CodecRegistry.CreateDefault()` decodes with `MaxDecompressedBytes = share`; `serve` is a placeholder verb that prints `{"outcome":"NotBuilt"}` until Task 4 fills it (it reports `outcome` `NotImplementedException` until Task 6 completes `Serve`; Tasks 9 and 12 are the first tests that exercise it).
````

## A2 — Task 3
Reason: Task 6, not Task 5, replaces `Serve`'s throw (Task 6 Step 2 expects it).
Cost if wrong: text only.
### Old
````text
- Create: `src/Darkraise/Imaging/Serving/ImageServer.cs` (entry point; validation and planning only in this task, then `throw new NotImplementedException()` replaced by Task 5)
````
### New
````text
- Create: `src/Darkraise/Imaging/Serving/ImageServer.cs` (entry point; validation and planning only in this task, then `throw new NotImplementedException()`; Task 4 adds identify, the reservation and a decode into a discarding sink before the throw, Task 5 the fan-out decode behind the internal `DecodeOutputs`, and Task 6 replaces the throw)
````

## A3 — Task 4
Reason: the share-refusal test needs a decode call in Task 4, and `Identify` must precede planning.
Cost if wrong: a throwaway discarding sink that Task 5 removes.
### Old
````text
3. `ImageServer` after planning: `Identify` with `MaxMetadataBytes` lowered, `Reserve`, refuse, then the decoder's limits `with { MaxDecompressedBytes = share / divisor }`; a codec's `ImageLimitExceededException` raised while the lowered limit applied is rethrown with the share message (the caller's own header caps keep their original message: compare against `request.Limits` first).
````
### New
````text
3. `ImageServer` after validation: `Identify` with `MaxMetadataBytes` lowered, `ServePlanner.Plan` on its `ImageInfo`, `Reserve`, refuse, then `codecs.Decode` once with `DecodeRequest { TargetSize = plan.TargetSize, Limits = request.Limits with { MaxDecompressedBytes = share / divisor } }` into an internal `DiscardingSink` (accepts `Begin` and `WriteRows`, keeps nothing), followed by the existing `throw new NotImplementedException()`; Task 5 replaces the discarding sink with the fan-out. A codec's `ImageLimitExceededException` raised while the lowered limit applied is rethrown with the share message (the caller's own header caps keep their original message: compare against `request.Limits` first).
````

## A4 — Task 4
Reason: Task 11 must raise any row below its measure; "only lower or confirm" contradicts its test.
Cost if wrong: none; raising is the safe direction.
### Old
````text
2. `ServingDecoderTable` holds the rows of `serving-memory.json` (format id → allowance and divisor), and `ServeBudgetTests::Decoder_table_matches_measurements` asserts every row equals the JSON's; `ServingEncoderTable` starts with conservative rows per format and option class (WebP lossless 4.5 encoded, lossy by quality band, JPEG by quality band and subsampling, PNG 4.5, GIF 1.5, AVIF placeholder 4.0 working 40.0 until Task 32 measures it; Task 11 pins every row by measurement and may only lower or confirm them).
````
### New
````text
2. `ServingDecoderTable` holds the rows of `serving-memory.json` (format id → allowance and divisor) and, for a format id it lacks, the row-wise maximum (Contracts); `ServeBudgetTests::Decoder_table_matches_measurements` asserts every row equals the JSON's and the maximum for an unknown id; `ServingEncoderTable` starts with conservative rows per format and option class (WebP lossless 4.5 encoded, lossy by quality band, JPEG by quality band and subsampling, PNG 4.5, GIF 1.5, AVIF placeholder 4.0 working 40.0 until Task 32 measures it; Task 11 sets every row from its measurements, raising any row a measure exceeds and lowering any row more than 2× its largest measure).
````

## A5 — Task 4
Reason: the `MemoryBound` files are unlisted, and the `AllocationHook` oracle sees requested lengths, not the pooled rented lengths the budget counts.
Cost if wrong: a slightly larger reservation.
### Old
````text
1. `ServeBudget.Reserve` sums spec §4's bullets (counts at allocated length: pooled buffers at the next power of two; exact buffers through `PixelBuffer.Wrap` over `CodecBuffers.Allocate`); add an internal static `ResamplingSink.MemoryBound(SizeI source, SizeI target, PixelFormat, ResampleOptions)` and an internal `ColorConvertingSink.MemoryBound(PixelFormat, int width)` computed from their own allocations (each pinned by a test that compares it with `AllocationHook` reports of one run).
````
### New
````text
1. `ServeBudget.Reserve` sums spec §4's bullets (counts at allocated length: pooled buffers at the next power of two; exact buffers through `PixelBuffer.Wrap` over `CodecBuffers.Allocate`); add an internal static `ResamplingSink.MemoryBound(SizeI source, SizeI target, PixelFormat, ResampleOptions)` in `src/Darkraise/Imaging/Resampling/ResamplingSink.cs` and an internal `ColorConvertingSink.MemoryBound(PixelFormat, int width)` in `src/Darkraise/Imaging/Color/ColorConvertingSink.cs` (both files modified by this task), computed from their own allocations. Each bound is pinned by a `ServeBudgetTests` test that runs the sink once and asserts the bound is at least the bytes rented during the run at rented length, as `LiveBytesMeter` counts them in-process: both sinks rent through `CodecBuffers.Rent`, which reports only the requested length to `AllocationHook` and then rents from `ArrayPool<byte>.Shared` at the next power of two, so `AllocationHook` reports are not the oracle.
````

## A6 — Task 5
Reason: Task 5's tests use `Serve` and `ServeResult`, which exist only from Task 6.
Cost if wrong: one internal method that Task 6 calls anyway.
### Old
````text
- `FanOutTests::One_decode_feeds_every_output` (unit, A1): a counting wrapper codec around `JpegCodec`; three Fit outputs 256, 512, 1024 of a 2048×1536 JPEG; asserts `Decode` was called once and each chain's buffer is 256×192, 512×384, 1024×768.
- `FanOutTests::Chain_equals_the_composition` (unit, theory: Fit, Cover with `AllowUpscale`, Exact; orientations 1, 6, 8; `LinearLight` false and true): the chain's buffer equals, byte for byte, `Resampler.Resize` of the whole decoded buffer (Cover's region by `ServePlanner.CoverRegion`) then `ColorTransform` to sRGB then the orientation applied with `ExifOrientationTransform`, each on whole buffers.
- `FanOutTests::Scaled_decode_is_used` (unit, A5): a 4096×4096 JPEG to a 400×400 Fit; the header the fan-out receives is 512×512 and `ServeResult.DecodedSize` is 512×512.
````
### New
````text
- Every Task 5 test drives the internal `ImageServer.DecodeOutputs(IByteSource source, ServeRequest request, CodecRegistry codecs, CancellationToken cancellationToken)` → `DecodedOutputs(SizeI DecodedSize, IReadOnlyList<OutputChain> Chains)` that Step 3 adds (validate, identify, plan, reserve, one `codecs.Decode` through the `FanOutSink` in place of Task 4's discarding sink); `Serve` keeps throwing `NotImplementedException` until Task 6 calls `DecodeOutputs`.
- `FanOutTests::One_decode_feeds_every_output` (unit, A1): a counting wrapper codec around `JpegCodec`; three Fit outputs 256, 512, 1024 of a 2048×1536 JPEG; asserts `Decode` was called once and each chain's buffer is 256×192, 512×384, 1024×768.
- `FanOutTests::Chain_equals_the_composition` (unit, theory: Fit, Cover with `AllowUpscale`, Exact; orientations 1, 6, 8; `LinearLight` false and true): the chain's buffer equals, byte for byte, `Resampler.Resize` of the whole decoded buffer (Cover's region by `ServePlanner.CoverRegion`) then `ColorTransform` to sRGB then the orientation applied with `ExifOrientationTransform`, each on whole buffers.
- `FanOutTests::Scaled_decode_is_used` (unit, A5): a 4096×4096 JPEG to a 400×400 Fit; the header the fan-out receives is 512×512 and `DecodedOutputs.DecodedSize` is 512×512.
````

## A7 — Task 6
Reason: the `ServeResult.DecodedSize` check (A5, A34) moves to the first task where `Serve` returns a result.
Cost if wrong: one assertion.
### Old
````text
- `StillServeTests::Result_reports` (integration, A34): `ServedImage` carries size, format id, frame count 1, `ColorOutcome`, `IgnoredProfileReason` (a JPEG with a corrupt ICC gives a non-null reason), `LinearLightApplied`, metadata warnings; `ServeResult.Source.Warnings` are the decode's.
````
### New
````text
- `StillServeTests::Result_reports` (integration, A34): `ServedImage` carries size, format id, frame count 1, `ColorOutcome`, `IgnoredProfileReason` (a JPEG with a corrupt ICC gives a non-null reason), `LinearLightApplied`, metadata warnings; `ServeResult.Source.Warnings` are the decode's; a 4096×4096 JPEG served to a 400×400 Fit gives `ServeResult.DecodedSize` 512×512 (A5).
````

## A8 — Task 34
Reason: A10's AVIF cancellation rows and A16's AVIF clauses are tested nowhere; Task 34 is the first task where Serving writes AVIF.
Cost if wrong: a few tests; the Timing row may expose slow AVIF search loops early.
### Old
````text
- `AnimatedServeTests::Keeps_delays_and_loops` gains the AVIF output column (A12); `Retained_bytes_hit_the_cap` gains an AVIF row (A13).
````
### New
````text
- `AnimatedServeTests::Keeps_delays_and_loops` gains the AVIF output column (A12); `Retained_bytes_hit_the_cap` gains an AVIF row (A13).
- `StillServeTests::Alpha_flattened_for_jpeg_kept_for_webp_png` gains an `avif` output: the served file has an `auxl` alpha item; a new row serves a gray JPEG with no profile to `avif` and asserts the colour item's `av1C` has `monochrome` 1 (A16).
- `ServeRobustnessTests::Cancel_within_one_row` gains an `avif` output row (cancelled from the encoder's test hook after superblock 3: `OperationCanceledException` before superblock 5 begins, every buffer disposed, no destination written), and `ServeRobustnessTests::Cancel_within_100ms` gains a 2048-pixel `avif` output at `Speed` 6 (A10); Step 4 also runs `tools/test.sh --project core "FullyQualifiedName~ServeRobustnessTests.Cancel_within_100ms"` on the dev host as Task 10 does.
````

## A9 — Task 22
Reason: the forced-transform round trips need block shapes and tx-type symbols that the skeleton does not write; name the mechanism.
Cost if wrong: the session invents the mechanism or drops the rectangular cases until Task 25.
### Old
````text
- Round-trip cases `tx-<size>-<type>` (through an internal forced-transform seam; one case per size and type) added: both decoders equal the reconstruction.
````
### New
````text
- Round-trip cases `tx-<size>-<type>` (monochrome 8-bit pictures, so no chroma block rules apply; through an internal forced-transform seam that codes every block at the partition shape whose largest transform is that size under `TX_MODE_LARGEST`: `PARTITION_SPLIT` down to 4×4 for `TX_4X4`, `PARTITION_HORZ`/`PARTITION_VERT` for the 2:1 sizes, `PARTITION_HORZ_4`/`PARTITION_VERT_4` for the 4:1 sizes, writing the partition symbol and, where the intra transform set has more than one type, the `intra_tx_type` symbol through the skeleton's range-encoder writer, which Task 25's `ModeInfoWriter` later generalises; one case per size and type) added: both decoders equal the reconstruction.
````

## A10 — Task 32
Reason: the test's name still promises an RGBA row that the plan review moved to Task 33.
Cost if wrong: a name.
### Old
````text
- `AvifQualityTests::Lossless_rgb_and_rgba_exact` (integration, A20): 8-bit RGB 64×48 photo: dav1d's decode converted back with the identity matrix equals the source exactly (through `avif_reference decode` and the y4m→RGB conversion in the test helper; skipped without references; the core-suite half compares the reconstruction with the source).
````
### New
````text
- `AvifQualityTests::Lossless_rgb_exact` (integration, A20): 8-bit RGB 64×48 photo: dav1d's decode converted back with the identity matrix equals the source exactly (through `avif_reference decode` and the y4m→RGB conversion in the test helper; skipped without references; the core-suite half compares the reconstruction with the source); the RGBA row is Task 33's `AvifItemsTests::Lossless_rgba_exact`.
````

## A11 — Task 40
Reason: the `aot` legs check out with `lfs: false`, so `AvifChecks` cannot read the LFS corpus there.
Cost if wrong: four hash literals that duplicate corpus hashes.
### Old
````text
README sections (the budget and its measure, idle pool arrays and native zlib state outside it, the JPEG decoded-size floor, the 16-bytes-per-pixel guess for unknown encoders, `LinearLight`'s sRGB curve, stale EXIF dimension tags, the largest admitted animated case, AVIF options and determinism); the AOT checks run a small serve, and `AvifChecks` encodes four `avif-encode` corpus cases (an 8-bit 4:2:0 still at speed 6 and 9, a 10-bit 4:4:4 still, a lossless RGBA still) at the scalar, 128-bit and 256-bit widths and compares each SHA-256 with the case's `file_sha256` (A24 on every `aot=true` leg); the notices entries; the layering rules.
````
### New
````text
README sections (the budget and its measure, idle pool arrays and native zlib state outside it, the JPEG decoded-size floor, the 16-bytes-per-pixel guess for unknown encoders, `LinearLight`'s sRGB curve, stale EXIF dimension tags, the largest admitted animated case, AVIF options and determinism); the AOT checks run a small serve of a JPEG built in memory, and `AvifChecks` encodes four inputs generated in code from fixed seeds (no file is read: the `aot` job checks out with `lfs: false`), with the settings of an 8-bit 4:2:0 still at speed 6 and 9, a 10-bit 4:4:4 still and a lossless RGBA still, at the scalar, 128-bit and 256-bit widths, and compares each SHA-256 with a literal pinned in `AvifChecks.cs`; `Darkraise.Tests.Aot.CheckRegistryTests` runs the same checks under the JIT, so the literals are confirmed on the dev host before the push (A24 on every `aot=true` leg); the notices entries; the layering rules in `ServingLayeringTests`.
````

## A12 — Task 40
Reason: `CodecModuleBoundaryTests` already covers `Codecs.Avif`, and Serving's A31 rules would otherwise exist twice.
Cost if wrong: none; `ServingLayeringTests` carries A31.
### Old
````text
- Modify: `tests/Darkraise.Tests/Imaging/Architecture/CodecModuleBoundaryTests.cs` (rules for `Serving` and `Codecs/Avif`)
````
### New
````text
````

## A13 — Task 3
Reason: spec section 2 refuses any `Profile` that is not an RGB display profile; the plan also accepts gray and input-class profiles.
Cost if wrong: gray or input-class targets are refused until the spec widens the rule.
### Old
````text
2. `ServeValidation` covers every case of spec §2's validation sentence; `Profile` accepted when its colour space is RGB or gray and its class is display or input; `CodecRegistry.Find(formatId, Encode)` decides "no encoding codec".
````
### New
````text
2. `ServeValidation` covers every case of spec §2's validation sentence; `Profile` accepted only when its colour space is RGB and its device class is display (`mntr`), as spec §2 states, so a gray profile and an RGB input-class profile throw (`Refuses_invalid_requests` gains both rows); `CodecRegistry.Find(formatId, Encode)` decides "no encoding codec".
````

## A14 — Task 11
Reason: Step 3 fits rows to the noise measure while the test bounds them by every measure; a row cannot satisfy both when the animation measure is larger.
Cost if wrong: rows slightly above the noise-only figure.
### Old
````text
- `EncoderTableTests::Rows_cover_their_measurements` (integration, theory over every row of `ServingEncoderTable` except AVIF: WebP lossless, WebP lossy quality bands 0-49, 50-89, 90-100, JPEG quality bands × subsampling 4:2:0/4:4:4, PNG, GIF; A13): for each row, at that row's options, on a 512×512 photograph, a 512×512 uniform-noise image and, for WebP, PNG and GIF, a 10-frame 256×256 noise animation, the working bytes (peak of `AllocationHook` and pool rentals during the encode, `LiveBytesMeter` in-process) ÷ target pixels and the encoded bytes ÷ (target pixels × frames) are at most the row's entries; fails today because the conservative rows of Task 4 are above or below the measures (the test also fails when a row is more than 2× its noise measure, so the table stays tight).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~EncoderTableTests"`
Expected: FAIL (rows not measured)

- [ ] **Step 3: Implement**

Run the measurements once with a scratch print of each value, set each row to the measured noise value rounded up to the next 0.25 byte per pixel, and record the measurement command and date in a comment above the table (the why: the rows are pinned by `EncoderTableTests`).
````
### New
````text
- `EncoderTableTests::Rows_cover_their_measurements` (integration, theory over every row of `ServingEncoderTable` except AVIF: WebP lossless, WebP lossy quality bands 0-49, 50-89, 90-100, JPEG quality bands × subsampling 4:2:0/4:4:4, PNG, GIF; A13): for each row, at that row's options, on a 512×512 photograph, a 512×512 uniform-noise image and, for WebP, PNG and GIF, a 10-frame 256×256 noise animation, the working bytes (peak of `AllocationHook` and pool rentals during the encode, `LiveBytesMeter` in-process) ÷ target pixels and the encoded bytes ÷ (target pixels × frames) are at most the row's entries; fails today because the conservative rows of Task 4 are above or below the measures (the test also fails when a row entry is more than 2× the largest of its measures, so the table stays tight).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~EncoderTableTests"`
Expected: FAIL (rows not measured)

- [ ] **Step 3: Implement**

Run the measurements once with a scratch print of each value, set each row entry to the largest of its measures (photograph, noise and, where the row has one, the animation) rounded up to the next 0.25 byte per pixel, and record the measurement command and date in a comment above the table (the why: the rows are pinned by `EncoderTableTests`).
````

## A15 — Header
Reason: the decoder table has no stated default for a format id it lacks (test and host codecs), and applied A4 already cites one in the Contracts.
Cost if wrong: an unknown codec over all measured rows could pass its lowered limit yet exceed the budget, which no test catches; otherwise it is only refused early.
### Old
````text
- **Budget (Task 4):** internal `ServeBudget.Reserve(ServePlan plan, ImageInfo info, long sourceLength, ServeRequest request)` → `BudgetReservation { long Total; long DecoderShare; IReadOnlyList<long> PerOutput; long EncodedCap(int output) }`, throwing `ImageLimitExceededException` with message `Serving needs {Total} bytes before decoding, above the memory budget of {MemoryBudget} bytes.` when `Total > MemoryBudget`; internal `ServingDecoderTable.For(string formatId)` → `DecoderAllowance(long FixedBytes, int RowMultiple, int Divisor)`; internal `ServingEncoderTable.For(string formatId, EncoderOptions options)` → `EncoderCost(double WorkingBytesPerPixel, double EncodedBytesPerPixel)` (unknown codec: 16 and 16); `const long ServingFixedBytes` in `ServeBudget`. The decoder's limits are `request.Limits with { MaxDecompressedBytes = DecoderShare / Divisor }`. A codec refusal against that lowered limit is rethrown as `ImageLimitExceededException` with message `The decoder needs more than its share of {share} bytes: the memory budget is {budget} bytes and Serving reserved {reservation}.`
````
### New
````text
- **Budget (Task 4):** internal `ServeBudget.Reserve(ServePlan plan, ImageInfo info, long sourceLength, ServeRequest request)` → `BudgetReservation { long Total; long DecoderShare; IReadOnlyList<long> PerOutput; long EncodedCap(int output) }`, throwing `ImageLimitExceededException` with message `Serving needs {Total} bytes before decoding, above the memory budget of {MemoryBudget} bytes.` when `Total > MemoryBudget`; internal `ServingDecoderTable.For(string formatId)` → `DecoderAllowance(long FixedBytes, int RowMultiple, int Divisor)` (a format id the table lacks, such as a host or test codec: the largest `FixedBytes`, the largest `RowMultiple` and the largest `Divisor` among the measured rows, which `ServeBudgetTests::Decoder_table_matches_measurements` also asserts; a stated guess that Task 40's README names beside the 16-bytes-per-pixel encoder guess); internal `ServingEncoderTable.For(string formatId, EncoderOptions options)` → `EncoderCost(double WorkingBytesPerPixel, double EncodedBytesPerPixel)` (unknown codec: 16 and 16); `const long ServingFixedBytes` in `ServeBudget`. The decoder's limits are `request.Limits with { MaxDecompressedBytes = DecoderShare / Divisor }`. A codec refusal against that lowered limit is rethrown as `ImageLimitExceededException` with message `The decoder needs more than its share of {share} bytes: the memory budget is {budget} bytes and Serving reserved {reservation}.`
````

## A16 — Task 1
Reason: the test's share is below every codec's whole-image check, so no row can decode; the share must be measured (bisection) and the allowance fitted against it, net of the source length.
Cost if wrong: the bisection costs about 20 extra unmeasured decodes per theory row, and the reservation double-counts one resampler bound.
### Old
````text
- `MemoryProbeTests::Decode_peaks_fit_the_share` (integration, theory over a progressive 6000×4000 JPEG, an interlaced PNG, a lossless WebP, an animated GIF and one file of every other decodable format, built in the test's temp directory from the existing generators or `PixelBuffer` encodes): `decode --source F --share S`, with S the decoded size × bytes per pixel ÷ 4 + 4 MiB, streams the decode into a `ResamplingSink` to a 512-pixel box; the allowance is fitted on three sizes (step 3.4) and this test runs a fourth, held-out size per format: asserts `outcome` is `ok` (every row must decode within its share) and `peak ≤ S + allowance(format)` from `serving-memory.json`; fails today because the probe does not exist.
- `MemoryProbeTests::Decoders_stop_at_a_null_frame` (integration, theory over animated GIF, APNG, animated WebP of 20 frames of 64×64): `decode --frames --stop-after 2` reports `detail.framesDecoded` and `detail.charged`; asserts, per decoder, the outcome recorded in `serving-memory.json`'s `stopsAtNullFrame`: when true, `framesDecoded` is 2 and `charged` is at most 3 frames' worth; when false, `framesDecoded` is 20; and asserts the JSON's value was set by this task's measurement (the file carries the probe's own output line beside it); fails today because the probe does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Imaging.Tests.Serving.MemoryProbeTests"`
Expected: FAIL (`MemoryProbeRunner` not found)

- [ ] **Step 3: Implement**

1. The probe project (`net10.0`, `OutputType` Exe, `AssemblyName` `darkraise-memory-probe`, `InternalsVisibleTo` granted by `Darkraise` the way `Darkraise.Tests` is granted, so it can set `AllocationHook.Requested`), wired into `Darkraise.Tests.csproj` exactly as `Darkraise.Core.Tests.csproj` wires `Darkraise.Tests.AskpassHost` (`ReferenceOutputAssembly="false"`, the `GetTargetPath` copy).
2. `LiveBytesMeter` (in `Darkraise.Imaging.Testing`, so both the probe and in-process tests use it) implements spec §4's measure: an `EventListener` on `System.Buffers.ArrayPoolEventSource` keeps rented-not-returned bytes per buffer id (pool id → element size map: `ArrayPool<byte>.Shared`, `<uint>`, `<bool>`, `<int>`, `<ushort>`, learned by renting one array of each type at start-up and reading its pool id; an unknown id sets `outcome` to `UnknownPool`) and the pool-owned array set (allocated, not trimmed or dropped); a sample (`GC.Collect(2, Forced, blocking: true, compacting: false)`, `GC.GetTotalMemory(false)`) at every pool event that raises the running peak, at every `AllocationHook.Requested` call and every 1/32 of the budget allocated. The 1/32 trigger is a GC allocation-tick listener; if calibration (c) fails with it, replace it with a sampler thread polling `GC.GetTotalAllocatedBytes(false)` every 1 ms and re-run (spec §4).
3. `decode` streams `CodecRegistry.CreateDefault()` decodes with `MaxDecompressedBytes = share`; `serve` is a placeholder verb that prints `{"outcome":"NotBuilt"}` until Task 4 fills it (it reports `outcome` `NotImplementedException` until Task 6 completes `Serve`; Tasks 9 and 12 are the first tests that exercise it).
4. Measure, for each format in the theory, the peak minus the codec's charged bytes as `FixedBytes + RowMultiple × (stored width × bytes per pixel)` (fit the two numbers over three sizes, round up to the next 4 KiB and next integer), and each codec's divisor k (the most separately checked whole-image buffers held at once: JPEG 1 per the spec; confirm). Write the table and the largest full-canvas animated case the default budget admits (source format, canvas, frame count, 1024-pixel tier) into `serving-memory.json` (Contracts), and summarise both in spec §4 as one sentence per codec.
````
### New
````text
- `MemoryProbeTests::Decode_peaks_fit_the_share` (integration, theory over a progressive 6000×4000 JPEG, an interlaced PNG, a lossless WebP, an animated GIF and one file of every other decodable format, built in the test's temp directory from the existing generators or `PixelBuffer` encodes; each row's file is its held-out size, and step 3.4 fits on files of 1/4, 1/2 and 3/4 of that width and height, same content kind and frame count): `decode --source F --divisor k`, with k the format's divisor from `serving-memory.json`, streams the decode into a `ResamplingSink` to a 512-pixel box at the share S = k × `required` + 4 MiB with `MaxDecompressedBytes = S / k` (step 3.4 defines `required`; S is the share Serving would give that codec); asserts `outcome` is `ok`, `detail.share` equals k × `detail.required` + 4,194,304, and `peak ≤ S + allowance(format, stored width) + source file length` with the allowance `FixedBytes + RowMultiple × (stored width × bytes per pixel)` from `serving-memory.json`; fails today because the probe does not exist.
- `MemoryProbeTests::Decoders_stop_at_a_null_frame` (integration, theory over animated GIF, APNG, animated WebP of 20 frames of 64×64): `decode --frames --stop-after 2` reports `detail.framesDecoded` and `detail.charged`; asserts, per decoder, the outcome recorded in `serving-memory.json`'s `stopsAtNullFrame`: when true, `framesDecoded` is 2 and `charged` is at most 3 frames' worth; when false, `framesDecoded` is 20; and asserts the JSON's value was set by this task's measurement (the file carries the probe's own output line beside it); fails today because the probe does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Imaging.Tests.Serving.MemoryProbeTests"`
Expected: FAIL (`MemoryProbeRunner` not found)

- [ ] **Step 3: Implement**

1. The probe project (`net10.0`, `OutputType` Exe, `AssemblyName` `darkraise-memory-probe`, `InternalsVisibleTo` granted by `Darkraise` the way `Darkraise.Tests` is granted, so it can set `AllocationHook.Requested`), wired into `Darkraise.Tests.csproj` exactly as `Darkraise.Core.Tests.csproj` wires `Darkraise.Tests.AskpassHost` (`ReferenceOutputAssembly="false"`, the `GetTargetPath` copy).
2. `LiveBytesMeter` (in `Darkraise.Imaging.Testing`, so both the probe and in-process tests use it) implements spec §4's measure: an `EventListener` on `System.Buffers.ArrayPoolEventSource` keeps rented-not-returned bytes per buffer id (pool id → element size map: `ArrayPool<byte>.Shared`, `<uint>`, `<bool>`, `<int>`, `<ushort>`, learned by renting one array of each type at start-up and reading its pool id; an unknown id sets `outcome` to `UnknownPool`) and the pool-owned array set (allocated, not trimmed or dropped); a sample (`GC.Collect(2, Forced, blocking: true, compacting: false)`, `GC.GetTotalMemory(false)`) at every pool event that raises the running peak, at every `AllocationHook.Requested` call and every 1/32 of the budget allocated. The 1/32 trigger is a GC allocation-tick listener; if calibration (c) fails with it, replace it with a sampler thread polling `GC.GetTotalAllocatedBytes(false)` every 1 ms and re-run (spec §4).
3. `decode` streams `CodecRegistry.CreateDefault()` decodes with `MaxDecompressedBytes = share`; `serve` is a placeholder verb that prints `{"outcome":"NotBuilt"}` until Task 4 fills it (it reports `outcome` `NotImplementedException` until Task 6 completes `Serve`; Tasks 9 and 12 are the first tests that exercise it).
4. The codec's charged bytes are measured, not read from decoder internals. `decode` without `--share` first finds `required`, the smallest `MaxDecompressedBytes` (a multiple of 4,096) at which the decode into the same sink completes, by bisection between 0 and the `MaxDecompressedBytes` of a default `DecodeLimits` (any `ImageLimitExceededException` is a refusal; a refusal at the upper end reports `outcome` `RefusedAtDefault`). The bisection runs before the meter starts, followed by a forced full collection and only then the baseline, so the allocations of refused attempts (running-total codecs refuse mid-decode) are outside the peak. The verb then runs the measured decode at S = k × `required` + 4,194,304 with `MaxDecompressedBytes = S / k` (`--divisor k`, default 1; `--share S` skips the bisection and sets S directly) and reports `detail.required`, `detail.share`, `detail.divisor` and `detail.sourceBytes`. For each format, run the three fit sizes at k = 1 and take excess = peak − k × `required` − source file length; `RowMultiple` is the largest of the two slopes (excess difference ÷ row-bytes difference between consecutive sizes, row bytes = stored width × bytes per pixel) rounded up to the next integer (0 when negative), and `FixedBytes` is the largest excess − `RowMultiple` × row bytes over the three, at least 0, rounded up to the next 4 KiB. Run the held-out size: if `Decode_peaks_fit_the_share` fails for it, set k to the number of whole-image buffers that the decoder checks separately against the whole limit and holds at once (count them at the checks the refusal at `required` − 4,096 names; JPEG 1 per the spec, confirm), refit with that k and run it again. The fitted allowance keeps the `ResamplingSink` bytes inside it, a deliberate over-count against Task 4's `MemoryBound`. Write the table (format id → `FixedBytes`, `RowMultiple`, `Divisor`, with each row's `required` and peak per size beside it) and the largest full-canvas animated case the default budget admits (source format, canvas, frame count, 1024-pixel tier) into `serving-memory.json` (Contracts), and summarise both in spec §4 as one sentence per codec.
````

## A17 — Task 9
Reason: Task 9 now writes `serving-memory.json` and the spec's measured sentence, so its Files list must name both.
Cost if wrong: two Files lines.
### Old
````text
- Test: `tests/Darkraise.Tests/Imaging/Serving/AnimatedServeTests.cs`
````
### New
````text
- Modify: `tests/assets/verification/serving-memory.json` (`largestAnimated.frames` and `basis` recomputed, Step 3 item 4)
- Modify: `docs/dforge/specs/2026-12-11-serving-pipeline-design.md` (only the last sentence of section 4's "Measured" paragraph, on the largest animated case)
- Test: `tests/Darkraise.Tests/Imaging/Serving/AnimatedServeTests.cs`
````

## A18 — Task 9
Reason: the recorded 180 frames came from a 48 MiB estimate that the spec's per-frame encoded cap contradicts. The test must state how "largest" is checked so that a later change to the rows is caught.
Cost if wrong: one arithmetic assertion and two small generated GIFs.
### Old
````text
- `AnimatedServeTests::Largest_case_fits_and_the_big_one_is_refused` (integration, A12): the largest full-canvas case of `serving-memory.json` (`largestAnimated`) passes under the default budget (through the probe's `serve` verb: `outcome` ok and `peak ≤ budget`); a 300-frame animated WebP of full 1024×576 frames throws `ImageLimitExceededException`.
````
### New
````text
- `AnimatedServeTests::Largest_case_fits_and_the_big_one_is_refused` (integration, A12): with n = `largestAnimated.frames` of `serving-memory.json` (a full-canvas 1024×576 GIF, tier 1024, one `Animate` output to WebP at the default `Encoder`, Fit box 1024, default request): (a) `ServeBudget.Reserve` for that source and output, called with `sourceLength` = n × 1024 × 576 (the worst case of one source byte per frame pixel), plus the GIF decoder's charge for n full-canvas frames, is at most 268,435,456, and the same sum at n + 1 is above it. The charge is fitted linearly (fixed plus per-frame) from the probe's `decode` verb, the bisected `detail.required`, on generated full-canvas 1024×576 GIFs of 2 and 4 frames. (b) A generated full-canvas n-frame 1024×576 GIF served that way passes under the default budget (through the probe's `serve` verb: `outcome` ok and `peak ≤ budget`). (c) A 300-frame animated WebP of full 1024×576 frames throws `ImageLimitExceededException`.
````

## A19 — Task 9
Reason: Step 3 must produce the value the test reads, and the commit must stage the JSON and the spec sentence.
Cost if wrong: one recomputed JSON value and one sentence in spec §4.
### Old
````text
3. Options `with` loop count (`ServeOutput.LoopCount ?? source's`, clamped) and per-frame delays clamped to the format's range (WebP 16,777,215 ms, GIF 65,535 cs); push faults wrapped as `CodecFaultException` with the format id.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Imaging.Tests.Serving"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Serving tests/Darkraise.Tests/Imaging/Serving && git commit -m "feat(serving): serve animations frame by frame"`
````
### New
````text
3. Options `with` loop count (`ServeOutput.LoopCount ?? source's`, clamped) and per-frame delays clamped to the format's range (WebP 16,777,215 ms, GIF 65,535 cs); push faults wrapped as `CodecFaultException` with the format id.
4. Recompute `largestAnimated`. With today's `ServingEncoderTable` rows, n is the largest frame count that satisfies part (a) of `Largest_case_fits_and_the_big_one_is_refused`. In `tests/assets/verification/serving-memory.json`, set `frames` to n and rewrite `basis` to name: the output (one animated WebP at default options, tier 1024); the worst-case source length of one byte per frame pixel; the full-canvas GIF charge fitted at 1024×576 (its fixed and per-frame bytes); the reservation from `ServeBudget.Reserve`; and the date. Leave `format`, `width`, `height` and `tier` unchanged. In spec §4's "Measured" paragraph, replace only its last sentence with: "The largest full-canvas animated case the default budget admits is a 1024×576 GIF of n frames served to animated WebP at the 1024-pixel tier (from Serving's reservation, the encoded cap counted per kept frame, and the GIF decoder's charge measured at 1024×576; A12 serves it)." Write the number in place of n. If n is below 2, stop and ask the owner.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Imaging.Tests.Serving"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Serving tests/Darkraise.Tests/Imaging/Serving tests/assets/verification/serving-memory.json && git add -f docs/dforge/specs/2026-12-11-serving-pipeline-design.md && git commit -m "feat(serving): serve animations frame by frame"`
````

## A20 — Task 11
Reason: Task 11 moves the encoder rows that n depends on. Part (a) of Task 9's test fails after any row change until n is recomputed, so Task 11 must recompute and commit it.
Cost if wrong: one extra test filter and two extra paths in a commit.
### Old
````text
- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~EncoderTableTests|FullyQualifiedName~ServeBudgetTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Serving tests/Darkraise.Tests/Imaging/Serving && git commit -m "feat(serving): pin the encoder table by measurement"`
````
### New
````text
- [ ] **Step 4: Run test to verify it passes**

With the measured rows in place, recompute `largestAnimated` in `tests/assets/verification/serving-memory.json` exactly as Task 9's Step 3 item 4 does: the same criterion for n, the same `basis` fields with the new date, and the same spec §4 sentence. If n falls below 2, stop and ask the owner.

Run: `tools/test.sh --project core "FullyQualifiedName~EncoderTableTests|FullyQualifiedName~ServeBudgetTests|FullyQualifiedName~AnimatedServeTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Serving tests/Darkraise.Tests/Imaging/Serving tests/assets/verification/serving-memory.json && git add -f docs/dforge/specs/2026-12-11-serving-pipeline-design.md && git commit -m "feat(serving): pin the encoder table by measurement"`
````

## A21 — Task 11
Reason: A9's test asks the default budget for three WebP outputs up to 2048. With the measured rows that A13 requires, that reservation cannot fit, and spec A9 does not name the output format.
Cost if wrong: A9 does not cover the WebP encoder at 2048; restoring that needs the owner to change spec A9's budget or boxes.
### Old
````text
Run: `tools/test.sh --project core "FullyQualifiedName~EncoderTableTests|FullyQualifiedName~ServeBudgetTests|FullyQualifiedName~AnimatedServeTests"`
````
### New
````text
In `tests/Darkraise.Tests/Imaging/Serving/ServeRobustnessTests.cs`, `Large_jpeg_has_no_huge_allocation` (A9) serves its 8000×6000 baseline JPEG to WebP 256, WebP 1024 and JPEG 2048 (all `Fit`, default options; `Output("jpeg", 2048, …)` for the third), assertions unchanged: spec A9 names no output format, and three WebP outputs up to 2048 need about 341 MB of reservation under the measured rows, above the default 256 MiB budget. No spec sentence changes for this; what a WebP or GIF still output costs per target pixel goes into the README section of the documentation task.

In `ServeBudgetTests.Reservation_counts_every_term`, recompute the expected total by hand from its terms and the new rows (do not copy the observed value).

Run: `tools/test.sh --project core "FullyQualifiedName~EncoderTableTests|FullyQualifiedName~ServeBudgetTests|FullyQualifiedName~AnimatedServeTests|FullyQualifiedName~ServeRobustnessTests"`
````

## A22 — Task 11
Reason: The in-process meter jitters from run to run, so an exact fit (largest measure rounded up to 0.25) and a 2× tightness bound on sub-MiB working sets cannot both hold on every run.
Cost if wrong: A JPEG working-memory regression under about 1 MiB at 512² escapes the tightness bound (the coverage bound still holds), or jitter above 5% makes the theory flaky.
### Old
````text
- `EncoderTableTests::Rows_cover_their_measurements` (integration, theory over every row of `ServingEncoderTable` except AVIF: WebP lossless, WebP lossy quality bands 0-49, 50-89, 90-100, JPEG quality bands × subsampling 4:2:0/4:4:4, PNG, GIF; A13): for each row, at that row's options, on a 512×512 photograph, a 512×512 uniform-noise image and, for WebP, PNG and GIF, a 10-frame 256×256 noise animation, the working bytes (peak of `AllocationHook` and pool rentals during the encode, `LiveBytesMeter` in-process) ÷ target pixels and the encoded bytes ÷ (target pixels × frames) are at most the row's entries; fails today because the conservative rows of Task 4 are above or below the measures (the test also fails when a row entry is more than 2× the largest of its measures, so the table stays tight).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~EncoderTableTests"`
Expected: FAIL (rows not measured)

- [ ] **Step 3: Implement**

Run the measurements once with a scratch print of each value, set each row entry to the largest of its measures (photograph, noise and, where the row has one, the animation) rounded up to the next 0.25 byte per pixel, and record the measurement command and date in a comment above the table (the why: the rows are pinned by `EncoderTableTests`).
````
### New
````text
- `EncoderTableTests::Rows_cover_their_measurements` (integration, theory over every row of `ServingEncoderTable` except AVIF: WebP lossless, WebP lossy quality bands 0-49, 50-89, 90-100, JPEG quality bands × subsampling 4:2:0/4:4:4, PNG, GIF; A13): for each row, at that row's options, on a 512×512 photograph, a 512×512 uniform-noise image and, for WebP, PNG and GIF, a 10-frame 256×256 noise animation, the working bytes (peak of `AllocationHook` and pool rentals during the encode, `LiveBytesMeter` in-process, sampled at least once per 1/256 of the bytes the warm-up encode allocated, minimum 4 KiB) ÷ target pixels and the encoded bytes ÷ (target pixels × frames) are at most the row's entries; fails today because the conservative rows of Task 4 are above or below the measures (the test also fails when an encoded entry, or a working entry above 4 bytes per pixel, is more than 2× the largest of its measures, so the table stays tight; working entries at or below 4 bytes per pixel, about 1 MiB at 512², are under the in-process meter's resolution and get the coverage bound only).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~EncoderTableTests"`
Expected: FAIL (rows not measured)

- [ ] **Step 3: Implement**

Run the measurements with a scratch print of each value at a sampling of 1/1024 of the warm-up encode's allocated bytes (minimum 4 KiB), over at least two runs, set each row entry to the largest of its measures over those runs (photograph, noise and, where the row has one, the animation) multiplied by 1.05 for the in-process meter's jitter and rounded up to the next 0.25 byte per pixel, and record the measurement command, the 1.05 margin and the date in a comment above the table (the why: the rows are pinned by `EncoderTableTests`, which samples more coarsely).
````

## A23 — Task 11
Reason: A21's mix (WebP 256, WebP 1024, JPEG 2048) reserves about 133.6 MB. That leaves less than the 144,000,000 bytes the JPEG decoder checks for an 8000×6000 source, so A9 is refused under the default budget.
Cost if wrong: A9 covers the WebP encoder only at 256; moving to WebP 256, WebP 512, JPEG 2048 is a test-only edit.
### Old
````text
In `tests/Darkraise.Tests/Imaging/Serving/ServeRobustnessTests.cs`, `Large_jpeg_has_no_huge_allocation` (A9) serves its 8000×6000 baseline JPEG to WebP 256, WebP 1024 and JPEG 2048 (all `Fit`, default options; `Output("jpeg", 2048, …)` for the third), assertions unchanged: spec A9 names no output format, and three WebP outputs up to 2048 need about 341 MB of reservation under the measured rows, above the default 256 MiB budget. No spec sentence changes for this; what a WebP or GIF still output costs per target pixel goes into the README section of the documentation task.
````
### New
````text
In `tests/Darkraise.Tests/Imaging/Serving/ServeRobustnessTests.cs`, `Large_jpeg_has_no_huge_allocation` (A9) serves its 8000×6000 baseline JPEG to WebP 256, JPEG 1024 and JPEG 2048 (all `Fit`, default options; `Output("jpeg", 1024, …)` and `Output("jpeg", 2048, …)` for the second and third), assertions unchanged, and its code comment says why the larger outputs are JPEG: spec A9 names no output format. Under the measured rows, a WebP lossy q50-89 output reserves about 74 bytes per target pixel of encoder working memory, so a WebP 1024 output alone reserves about 58 MB. The JPEG decoder checks its stored size × 3 bytes per pixel (144,000,000 bytes for 8000×6000) against the share even when it scales, so the reservation must stay at or below about 124 MB. This mix reserves about 84 MB, a share of about 184 MB. If the observed reservation still leaves a share below 144,000,000 bytes, stop and ask the owner; do not change the boxes again. No spec sentence changes for this; what a WebP or GIF still output costs per target pixel goes into the README section of the documentation task.
````
