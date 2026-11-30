# Review record: 2026-11-25-register-sweep-1

Plan: docs/dforge/plans/2026-11-25-register-sweep-1.md
Retained: 2026-11-27

Review depth: full (spec,task-risk:5)
Acceptance QA: skipped (owner constraint: no local test run, no worktree)
Final review: fix wave — 23b147c6..69a6e3f9: 4 fixed (2 preset tests, 1 PNG test, 1 comment), flake rows #7/#8 added, 2 rejected (BMP alpha row impossible per BmpCodec.cs:204-210; redundant IDAT CRC test exists at MERGE_BASE), BOM concern not reproduced; mutants 10-12 runs 45879050160/45879054645/45879058948 each failed its new test; head run 45879045477 green
Final review: integration check at 69a6e3f9 — run 45880291287 success (suite-run pass)
final review lens security — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens silent-failures — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens test-quality — 0 Critical, 4 Important, 0 Minor; fixed 2, rejected 2
final review lens code-quality — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0; parts lang-csharp=0,lang-python=0,type-design=0,docs-comments=0
Test ratio: 1266 test / 267 code lines (7d05d2a..69a6e3f)
Final review: clean (commits 7d05d2a1..69a6e3f9, 1 parked)

## Amendments

## A1 — Task 10
Reason: the `Length` row cannot fail under mutant 5.
Cost if wrong: a stricter fake stream; mutant 5's run would expose a legitimate seek to `Length`.
### Old
````text
- `ByteSourceTests.cs::A_read_at_or_past_the_end_does_not_seek` (unit, Theory at offsets `Length` and `Length + 10`): a `SeekableStreamSource` over a stream that throws on any `Seek` or `Position` set past its length; `ReadAt` returns 0.
````
### New
````text
- `ByteSourceTests.cs::A_read_at_or_past_the_end_does_not_seek` (unit, Theory at offsets `Length` and `Length + 10`): a `SeekableStreamSource` over a stream that throws on any `Seek` or `Position` set at or past its length (so the `Length` row fails too when the source seeks before its empty-read check); `ReadAt` returns 0.
````

## A2 — Task 1
Reason: a timer that re-arms on every callback fires a fourth time at 40 ms.
Cost if wrong: one clause in a test.
### Old
````text
- `tests/Darkraise.Tests/ManualClockTests.cs::Advance_fires_due_timers_in_order_at_their_own_due_time` (unit): given timers due at 30 ms and 10 ms, and a 10 ms timer whose callback re-arms itself for 15 ms, `Advance(40 ms)` records callback order `[10 ms timer, re-armed timer at 25 ms, 30 ms timer]` with `Elapsed` read inside each callback equal to its due time, and `Elapsed` 40 ms afterwards; `GetUtcNow()` equals `2026-10-16T00:00:00Z` + 40 ms.
````
### New
````text
- `tests/Darkraise.Tests/ManualClockTests.cs::Advance_fires_due_timers_in_order_at_their_own_due_time` (unit): given a timer due at 30 ms, and a timer due at 10 ms whose first callback re-arms it once for 15 ms (its second callback does not re-arm), `Advance(40 ms)` records callback order `[10 ms timer, re-armed timer at 25 ms, 30 ms timer]` with `Elapsed` read inside each callback equal to its due time, and `Elapsed` 40 ms afterwards; `GetUtcNow()` equals `2026-10-16T00:00:00Z` + 40 ms.
````

## A3 — Task 3
Reason: spec §3.1 puts the change under the existing codec entry, and the registry has never been released.
Cost if wrong: one CHANGELOG line in the wrong section.
### Old
````text
4. CHANGELOG `[Unreleased]` → `### Changed`: one line saying registry decode calls use the codec whose sniff matched.
````
### New
````text
4. CHANGELOG `[Unreleased]` → the existing portable codec module entry under `### Added`: its `CodecRegistry` clause ("which detect by content, take an extension only as a hint, …") gains "and decode with the codec whose content check matched". No `### Changed` line: the registry has never been released.
````

## A4 — Task 5
Reason: the bound has no slack for a check made after its slice read, and the single-IDAT fixture cannot catch a counter that restarts per segment.
Cost if wrong: one slice of slack in the bound.
### Old
````text
- `PngCodecDecodeTests.cs::Cancelling_during_the_CRC_pass_stops_before_the_sink` (unit): given a PNG of 4 MiB of incompressible IDAT data within the limits, read through a source that cancels the token once a read lands past the first 2 MiB of IDAT payload, asserts `OperationCanceledException`, no sink `Begin`, and no read past 3 MiB of payload; fails today because the walk checks the token only once per 4,096 chunks, so a single large IDAT is read whole for its CRC.
````
### New
````text
- `PngCodecDecodeTests.cs::Cancelling_during_the_CRC_pass_stops_before_the_sink` (unit, Theory): rows — a PNG whose 4 MiB of incompressible image data is one IDAT; the same data split into 64 IDATs of 65,536 bytes each — read through a source that cancels the token once a read lands past the first 2 MiB of IDAT payload (payload offsets counted across IDAT segments, chunk headers and CRCs excluded); asserts `OperationCanceledException`, no sink `Begin`, and no read past 3 MiB + 65,536 bytes of payload; fails today because the walk checks the token only once per 4,096 chunks, so the whole 4 MiB is read for its CRC in both rows. The second row is what fails a slice counter that restarts per segment.
````

## A5 — Task 6
Reason: the past-cap test's request assertion is vacuous today.
Cost if wrong: a growth that stops one rent short of the cap fails; the CI run shows it.
### Old
````text
- `PngChunkReaderTests.cs::A_metadata_stream_past_the_cap_yields_nothing` (unit): an iCCP that inflates past 16 MiB yields `IccProfile` null and no recorded request over `PngChunkReader.MaxMetadataBytes`; passes today only for the null half.
- `PngChunkReaderTests.cs::An_uncompressed_XMP_packet_is_allocated_through_CodecBuffers` (unit): an uncompressed iTXt XMP packet of 100,000 bytes records one request of exactly 100,000; fails today because of `text.ToArray()`.

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(png): pin metadata buffer acquisitions`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
Expected: exit 1, the first and third tests fail on the recorded lengths.
````
### New
````text
- `PngChunkReaderTests.cs::A_metadata_stream_past_the_cap_yields_nothing` (unit): an iCCP that inflates past 16 MiB yields `IccProfile` null, records a request of exactly `PngChunkReader.MaxMetadataBytes` (the growth reached the cap through the hook), and no recorded request over `PngChunkReader.MaxMetadataBytes`; fails today because the hook sees no inflate request at all.
- `PngChunkReaderTests.cs::An_uncompressed_XMP_packet_is_allocated_through_CodecBuffers` (unit): an uncompressed iTXt XMP packet of 100,000 bytes records one request of exactly 100,000; fails today because of `text.ToArray()`.

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(png): pin metadata buffer acquisitions`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
Expected: exit 1, all three tests fail on the recorded lengths.
````

## A6 — Task 12
Reason: the compile check ran before the assertion was committed, and the register note was unlisted and never committed.
Cost if wrong: one extra commit and push.
### Old
````text
**Files:**
- Modify: `tests/Darkraise.Win32UI.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs` (the A10 test's final assertion and its comment)

**Interfaces:**
- Consumes: decoding through the matched codec (Task 3).
- Produces: none.

**Items:** 2026-11-24-codec-architecture#12

**Depends on:** Task 3

**Evaluation:** files 0 - spec 2 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Extend the test `tests/Darkraise.Win32UI.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs::a10_the_windows_codecs_lose_to_a_portable_codec_registered_at_the_default_priority`**

- Contract: with `registry = CodecRegistry.CreateDefault().ToBuilder().AddWindowsCodecs().Build()`, asserts every `WicCodec` in `registry.Codecs` sits after every portable codec; `Detect` of a PNG fixture returns `PngCodec`'s `Format` instance, of a BMP fixture `BmpCodec`'s, of a GIF fixture `WicGifCodec`'s; and `registry.Find("gif", CodecCapabilities.Encode)` is a `GifCodec`. It would fail if `AddWindowsCodecs` registered above the default priority. It replaces the constant assertion and its comment. No leg can run it before the implementation (spec Decision 5), so its proof here is compile-only (Step 2).

- [ ] **Step 2: Run test to verify it fails**

Run: not runnable — the Windows leg waits for billing (spec Decision 5). Compile check instead: on `feat/register-sweep-1-win32ui-build`, add a step to `portable-tests.yml` running `dotnet build tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj -c Release -m:2 -p:EnableWindowsTargeting=true`; push with `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1-win32ui-build && tools/ci-wait.sh`, then delete the branch.
Expected: the build step succeeds; if the pool cannot build that project at all (a failure unrelated to this file), record "Win32UI test file uncompiled on the pool" in row #12's note.

- [ ] **Step 3: Implement**

The assertion change above; nothing else in the test.

- [ ] **Step 4: Run test to verify it passes**

Commit (`test(codecs): assert the Windows codecs' real rank`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
Expected: exit 0 (the portable leg is unaffected). Row #12's note: "Windows assertion unexercised — runs with codec row #3" plus the compile-check run id.

- [ ] **Step 5: Commit**

Already committed in Step 4.
````
### New
````text
**Files:**
- Modify: `tests/Darkraise.Win32UI.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs` (the A10 test's final assertion and its comment)
- Modify: `docs/dforge/registers/2026-11-24-codec-architecture.md` (row #12 note)

**Interfaces:**
- Consumes: decoding through the matched codec (Task 3).
- Produces: none.

**Items:** 2026-11-24-codec-architecture#12

**Depends on:** Task 3

**Evaluation:** files 0 - spec 2 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Extend the test `tests/Darkraise.Win32UI.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs::a10_the_windows_codecs_lose_to_a_portable_codec_registered_at_the_default_priority`**

- Contract: with `registry = CodecRegistry.CreateDefault().ToBuilder().AddWindowsCodecs().Build()`, asserts every `WicCodec` in `registry.Codecs` sits after every portable codec; `Detect` of a PNG fixture returns `PngCodec`'s `Format` instance, of a BMP fixture `BmpCodec`'s, of a GIF fixture `WicGifCodec`'s; and `registry.Find("gif", CodecCapabilities.Encode)` is a `GifCodec`. It would fail if `AddWindowsCodecs` registered above the default priority. It replaces the constant assertion and its comment. No leg can run it before the implementation (spec Decision 5), so its proof here is compile-only (Step 4).

- [ ] **Step 2: Run test to verify it fails**

Run: not runnable — the Windows leg waits for billing (spec Decision 5), and no push run compiles the Win32UI test project. The compile check runs in Step 4, after the change is committed, so it compiles the new file.

- [ ] **Step 3: Implement**

The assertion change above; nothing else in the test.

- [ ] **Step 4: Run test to verify it passes**

Commit (`test(codecs): assert the Windows codecs' real rank`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
Expected: exit 0 (the portable leg is unaffected).

Then the compile check, cut from that pushed head: `git switch -c feat/register-sweep-1-win32ui-build`, add a step to `portable-tests.yml` running `dotnet build tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj -c Release -m:2 -p:EnableWindowsTargeting=true`, commit (`chore(ci): compile the Win32UI tests`), `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1-win32ui-build && tools/ci-wait.sh`, `git switch feat/register-sweep-1`, `git branch -D feat/register-sweep-1-win32ui-build`, `ALLOW_PUSH=1 git push origin --delete feat/register-sweep-1-win32ui-build`.

Expected: the build step succeeds. If it fails in `CodecArchitectureAcceptanceTests.cs`, fix the test on `feat/register-sweep-1` in a new commit, push it, and rerun the compile check from the new head. If the pool cannot build that project at all (a failure unrelated to this file), record "Win32UI test file uncompiled on the pool" in row #12's note.

- [ ] **Step 5: Commit**

Set row #12's note: "Windows assertion unexercised — runs with codec row #3" plus the compile-check run id, then `git add -f docs/dforge/registers/2026-11-24-codec-architecture.md` and `git commit -m "docs(registers): record the Win32UI compile check"`.
````
