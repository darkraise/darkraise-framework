# Game format and project defects — design

**Written 2026-12-08.** Framework improvement programme, epic M2 #5
(`docs/dforge/registers/2026-12-06-m2-framework-improvement-core-defects.md` row 5; programme spec
`docs/dforge/specs/2026-12-06-framework-improvement-design.md` R68 and R69, audit defects D29 to D31 and D42 of
`docs/dforge/notes/2026-12-05-framework-audit.md`). darkraise-framework branch `feat/framework-improvement` in
`../darkraise-framework-improvement`, to be fast-forwarded to `197f05692`, which holds the finished Jobs
reliability, Settings, Text and Net epics, and then to take `master` (58 commits ahead on 2026-12-08).
Requirement register: `docs/dforge/registers/2026-12-08-game-format-project-defects.md`.

**Execution strategy:** sequential — inline execution

**Depth:** full — risk

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-08).

1. **Process.** The handoff asked to continue the programme's registers and this is a roadmap epic, so fast mode
   was not offered, as in the Text and Net epics. `Process: architectural, depth full — interface, risk`.
2. **D42, `Darkraise.WpfEx.MaterialDesign`.** Offered: remove it; add it to the solution. Answer: **"Remove it
   (Recommended)"**. As offered: the project folder, its `CLAUDE.md` entry and its line in
   `tools/gates/src-projects.txt` are deleted (§3.4). R69 asks for exactly this ruling.
3. **D29, a KTEX texture whose largest level is cut short.** Offered: decode when at least half of level 0's bytes
   are present; level 0 must be complete. Answer: **"Decode if at least half is there (Recommended)"**. As offered:
   `TryDecode` returns false, before it allocates, when fewer than half of the bytes level 0 needs are present; the
   tolerance `KtexFileTests.Parse_IsStrict_TryDecode_StaysTolerant` pins stays (§3.1).
4. **The same defect beside D29 and D30.** Three more places were found while the findings were re-checked
   (register rows 5 to 7): `Zl01Stream.Decompress`, `ZlibChunkStream.Decompress` and `KtexFile.Decode`. Offered:
   fix them here; keep the epic to the audit's four findings and defer them. Answer: **"Fix them here
   (Recommended)"** (§3.1, §3.2).
5. **D30, the byte order of a `ZL02` size field.** `Zlib.PackZL02` writes it big-endian, the PKG chunk writer
   writes little-endian sizes under the same tag, and DAT loading accepts only `ZL01`. Offered: big-endian as
   `PackZL02` writes; little-endian and fix `PackZL02`; accept either. Answer: **"Big-endian, as PackZL02 writes
   (Recommended)"**. `PackZL02` is unchanged (§3.2).
6. **Ruled without asking** (design choices made while writing this spec; each is open to the spec review):
   - **Where the epic starts.** The Net branch `auto/net-mailing-api-defects` (`197f05692`) is finished and kept.
     Following the owner's answer to the same question in the Text epic ("Stack and sync master"),
     `feat/framework-improvement` is fast-forwarded to it and `master` is merged in before this spec is committed.
     On 2026-12-08 `git merge-tree --write-tree HEAD master` exited 0 (no conflict), and
     `git diff --stat $(git merge-base HEAD master) master` over the paths of §2 printed nothing: `master`'s 58
     commits change none of this epic's files, so the re-check of §1 holds for the merged tree.
   - **One rule for both KTEX decoders** (§3.1). `KtexFile.Decode` applies the half rule of decision 3 and throws
     `DstFormatException`; `TryDecode` returns false. A second, stricter rule for `KtexFile.Decode` would refuse
     a texture `TryDecode` shows.
   - **The row flip works in place** (§3.1). D29 names the second gigabyte the flip allocates, and the owner was
     told the decoder's memory is at most 16 times the data present, which holds only without the copy.
   - **The single-stream decompressors reuse `InflateBuffer`** (§3.2), the Git module's reader of a zlib stream
     with an untrusted declared size, moved to `Darkraise.Helpers`. It refuses a stream that is shorter or longer than
     declared and allocates at most 16 MiB for a size the data does not hold. A second helper with a second bound
     for the same rule would be a duplicate.
   - **The chunked decompressor keeps its loop** (§3.2) and gains one early refusal: a declared size above 1,032
     times the input's length. Deflate cannot expand further (https://zlib.net/zlib_tech.html, "Maximum
     Compression Factor"), so no valid entry is refused. It still refuses a short result and stops at the
     declared size, as today.
   - **Failures are `InvalidDataException`** in the Space Rangers decompressors, the type `Zl01Stream`,
     `ZlibChunkStream`, `InflateBuffer` and the BCL's `ZLibStream` already throw. `Zlib.UnpackZL` returns null
     for another signature, as today, and now also for fewer than 4 bytes (today an argument exception). A ZL
     signature with fewer than 8 bytes is refused with `InvalidDataException` (today an argument exception
     leaves `MemoryStream`'s constructor).
   - **D31 is fixed by comparing bytes** (§3.3): a `.pkg` takes the comparator's existing streamed comparison,
     which checks the lengths first. Comparing the PKG directories instead cannot see a changed entry of equal
     size without reading the data too.
   - **Early CI: none.** `CLAUDE.md` records the owner's rule of 2026-11-29, "CI runs once per epic, pushed at
     its end".
   - **Finish and isolation.** `CLAUDE.md`: "End of a plan or phase: commit locally, keep the branch, no merge
     and no push unless told", and the programme works in its own worktree.
   - **After the critic** (see `## Critic findings`): `InflateBuffer` replaces the helper first drafted; the
     exact-size rule for GAI frames is rated and asked like the one for DAT files (A24); bytes needed are 0 for
     a zero dimension, and a negative dimension or a level over the array limit is refused (§3.1); the admission
     check has one named place and `KtexBlockPatch.Apply` is stated unchanged (§3.1); a refused DAT file's
     exception names its path (§3.2); gate 7 and a neighbouring comparator defect became questions for the spec
     review (decisions 8 and 9); three more adjacent findings are register rows 9 to 11, deferred.
   - **After the spec review round** (see `## Review rulings`): `InflateBuffer` moves to `Darkraise.Helpers`,
     not `Darkraise.IO`, which is the media programme's codec module; a declared size above `Array.MaxLength` is
     refused, not one above `int.MaxValue`; A10 is rated and asked like A11; a format that does not decode keeps
     its `NotSupportedException` whatever its dimensions (§3.1).
7. **The exact-size rule for `ZL01` data** (A10, A11, A24). Asked at the spec review (2026-12-08): does `ZL01`
   data written by the game and the community tools always declare the exact size, so that a mismatch may be
   refused? Answer: **"Right: refuse a mismatch (Recommended)"**. As offered: the rule of §3.2 stays, and one real
   DAT file and one GAI animation are loaded through the branch before the programme merges (register row 13).
8. **A DAT file that does not load** (register row 12). Offered: fix it here; defer it. Answer: **"Fix it here
   (Recommended)"**. As offered: when either side does not load, the two files are compared byte by byte (§3.3).
9. **Gate 7 for the decoders changed here** (register row 8). Offered: accept it not green, with the caps,
   cancellation checks, exception base and fuzz targets as a later epic; widen this epic to meet it. Answer:
   **"Widen this epic"**. As offered: the five decoders get caller-settable caps, cancellation checks, failures as
   a `FileFormatException` subclass and a registered fuzz target each. §3.6 holds the requirement; its design is
   written in the next session and reviewed again before approval.
10. **End-of-epic CI.** Offered: push and wait for the push run; the same plus a Windows, macOS and corpus
    dispatch; no push. Answer: **"Push and wait for the push run (Recommended)"**, consented 2026-12-08. As
    offered: one push of HEAD to `origin feat/game-format-project-defects` with an explicit refspec and no force,
    the Linux push run awaited; never `master`, never tags. The fuzz campaigns gate 7 needs (decision 9) run on
    that pushed branch too; whether their dispatches are covered by this consent is asked with the §3.6 design.

Early CI: none

Finish: keep

Worktree: in-place

## 1. Problem

Every finding was re-checked against `197f05692` on 2026-12-08, as the programme's constraints require. All four
hold, and `master` has not changed the files since (decision 6).

- **D29.** `KtexDecoder.TryDecode` accepts any size up to 16384 x 16384, clamps level 0's byte count to what the
  buffer holds (`Ktex.cs:60-66`) and then decodes. `BlockCompression.DecodeBc1` and `DecodeBc3` and
  `KtexPixels.DecodeRaw` allocate `width * height * 4` bytes first (`BlockCompression.cs:13,36`,
  `KtexFile.cs:137`) and stop reading when the data runs out; `KtexPixels.Flip` allocates the same again
  (`KtexFile.cs:171`). An 18-byte file allocates 2 GiB.
- **Row 7.** `KtexFile.Decode` (`KtexFile.cs:64-73`) has the same path with no size limit at all: `KtexFile.Parse`
  reads 16-bit dimensions and never compares them with the level's data, and `width * height * 4` overflows `int`
  above 23,170 px a side.
- **D30.** `Zlib.UnpackZL` (`Zlib.cs:16-29`) never reads the size at bytes 4 to 7 and copies the inflated stream
  into a `MemoryStream` with no limit. A buffer under 8 bytes throws an argument exception from `BitConverter` or
  `MemoryStream`.
- **Row 5.** `Zl01Stream.Decompress` (`Zl01Stream.cs:30-53`) allocates `new byte[size]` from the header's 32-bit
  field before reading, cuts a stream that holds more at that size without a word, and returns the buffer padded
  with zeros when the stream holds fewer. `GaiFrameDecoder` calls it per frame.
- **Row 6.** `ZlibChunkStream.Decompress` (`ZlibChunkStream.cs:92`) allocates a PKG entry's declared size before
  it reads a chunk; `PkgEntryExtractor.ExtractZl` passes `entry.Size` from the archive's directory.
- **D31.** `ModComparator.CompareModsAsync` sends `ModFileType.Pkg` to `CompareFileLengthAsync`
  (`ModComparator.cs:175`), so a rebuilt `.pkg` of the same length is reported unchanged and is left out of a
  collected mod diff.
- **D42.** `src/Darkraise.WpfEx.MaterialDesign` (40 files) is in neither `Darkraise Framework.slnx` nor any
  project reference, so nothing compiles it. The AutomationHelper sample uses the `MaterialDesignThemes` package
  directly and does not reference the project.

## 2. Scope

In scope: `src/Darkraise/Games/DontStarve/Formats/{Ktex.cs,KtexFile.cs}`;
`src/Darkraise/Games/SpaceRanger/Cryptography/Zlib.cs`;
`src/Darkraise/Games/SpaceRanger/Res/Compression/{Zl01Stream.cs,ZlibChunkStream.cs}`;
`src/Darkraise/Games/SpaceRanger/Loaders/DatFileLoader.cs`;
`src/Darkraise/Games/SpaceRanger/Services/ModComparator.cs`; `src/Darkraise/Git/Objects/InflateBuffer.cs`, moved
to `src/Darkraise/Helpers/InflateBuffer.cs`, with the `using` its two callers (`PackFile.cs`,
`LooseObjectReader.cs`) and three test files (`InflateBufferTests.cs`, `LooseObjectReaderTests.cs`,
`PackedObjectReadTests.cs`) then need, the tests staying in their folder and namespace because
`tests/Darkraise.Core.Tests/migration-baseline.txt` pins their ids; the deletion of `src/Darkraise.WpfEx.MaterialDesign`; one doc comment in
`src/Darkraise.WpfEx/Mvvm/WindowManager.cs` that names a deleted type; `tools/gates/src-projects.txt`; tests in
`tests/Darkraise.Tests/Games/DontStarve` and `tests/Darkraise.Core.Tests/Games/SpaceRanger`; `CHANGELOG.md` and
`CLAUDE.md`.

Out of scope:

- The public `BlockCompression.DecodeBc1` and `DecodeBc3` called directly: their caller states the dimensions, so
  they parse no header. Their unchecked `width * height * 4` is register row 9, deferred.
- A PKG directory size of 0x80000000 or more, which `PkgReader` casts to a negative `int`: nothing is allocated,
  but the failure is an argument or overflow exception instead of a format exception (register row 10, deferred).
- `GaiFrameDecoder` slicing a frame by an unchecked offset and size (register row 11, deferred), and `GiReader`,
  `HaiReader`, `QmReader` and the other Space Rangers readers, none of which was reported.
- The performance findings of these modules (milestone M5), and `Zlib.PackZL01` and `PackZL02`.
- `Darkraise.WpfEx` beyond that one doc comment, and the ThemeDemo and AutomationHelper samples.
- Nothing changes under `src/Darkraise/{Imaging,IO,Data,Jobs,Net,Text}`, `src/Darkraise.Win32UI` or the
  editor. `InflateBuffer` keeps its behaviour; only its folder and namespace move.

Consumers. Inside the framework, `KtexPixels.DecodeStored` is called by `KtexDecoder.TryDecode`,
`KtexFile.Decode` and `KtexBlockPatch.Apply`; `KtexFile.Decode` by `BuildPagePixels` and `ColourCube`;
`Zlib.UnpackZL` by `DatFileLoader.FromDatFile`, which `ModComparator.CompareDatFileAsync` calls;
`Zl01Stream.Decompress` by `GaiFrameDecoder`; `ZlibChunkStream.Decompress` by `PkgEntryExtractor`; the comparator
through `SpaceRangerService`. No sample uses them. Among the apps under `/root/repositories` on 2026-12-08, none
references `Games.SpaceRanger`, `IModComparator`, `KtexDecoder` or `UnpackZL`, and none references
`Darkraise.WpfEx.MaterialDesign`. The modder and the Space Rangers tools are not on this host and were not
checked; §3.5 lists what a caller would see.

## 3. Design

### 3.1 KTEX admission (D29, row 7)

One internal function in `KtexPixels` answers, from a level's format, width, height and pitch, how many bytes of
stored data the level needs, computed in `long`. It is 0 when the width or the height is 0, and otherwise:

| Format | Bytes needed |
|---|---|
| DXT1 | `ceil(w / 4) * ceil(h / 4) * 8` |
| DXT5 | `ceil(w / 4) * ceil(h / 4) * 16` |
| RGBA, RGB | `(h - 1) * stride + w * bpp`, with `stride = max(pitch, w * bpp)` and `bpp` 4 or 3 |

A second internal function, the admission check, refuses a level when its width or height is negative, when its
pixel buffer `w * h * 4` or its bytes needed exceed `Array.MaxLength`, or when twice the bytes present is less
than the bytes needed (`2 * present < needed`, in `long`). `KtexDecoder.TryDecode` and `KtexFile.Decode` call it
before `KtexPixels.DecodeStored`, so it runs before any pixel buffer is allocated. `DecodeStored` itself is
unchanged. For a format that does not decode (DXT3, Unknown) the check admits the level whatever its
dimensions, so `DecodeStored` returns null as today: `KtexFile.Decode` throws `NotSupportedException` and
`TryDecode` returns false.

- `KtexDecoder.TryDecode` returns false for a level 0 that is not admitted. "Bytes present" is level 0's declared
  size clamped to what the buffer holds after the level headers, as today. Its 16384 px limit, its magic and
  level-count checks and its treatment of a cut in the smaller levels are unchanged.
- `KtexFile.Decode` throws `DstFormatException` (offset 0, as the other checks without a file position do) naming
  the level, its dimensions, the bytes it holds and the bytes it needs. "Bytes present" is the level's
  `Data.Length`. A format that does not decode still throws `NotSupportedException`, and a level with a zero
  dimension still decodes to an empty array.
- An admitted level whose data ends early decodes as today: the pixels the data covers, the rest transparent.
- Both decoders flip the rows of the freshly decoded buffer in place, so a decode allocates one pixel buffer.
  `KtexPixels.Flip` keeps its signature and its copy for `KtexBlockPatch.Apply`, which flips its caller's buffer.
- `KtexBlockPatch.Apply` is unchanged. It refuses a caller's buffer that is not `w * h * 4` bytes before it
  decodes (`KtexBlockPatch.cs:16`), so its caller's buffer bounds the pixel buffer, except where `w * h * 4`
  overflows `int`, which is the unchecked multiplication of register row 9.

The bound: the pixel buffer is at most 16 times the bytes present for DXT1, 8 times for DXT5 and under 3 times
for the raw formats.

### 3.2 Space Rangers inflation (D30, rows 5 and 6)

`InflateBuffer.Read(Stream source, int size, Func<Stream> reopen, string subject)` already reads a zlib stream
to a declared, untrusted size (`src/Darkraise/Git/Objects/InflateBuffer.cs`): up to 16 MiB it allocates the
buffer and fills it; above that it first counts the stream's real output and allocates only when the count
equals the size. A stream that is shorter or longer than declared is an `InvalidDataException`. The file moves
to `src/Darkraise/Helpers/InflateBuffer.cs` (namespace `Darkraise.Helpers`, still internal), so `Games` does not
reach into `Git.Objects`; its code does not change. `Darkraise.IO` is not its place: that is the media
programme's codec module, whose buffers go through `AllocationHook` and whose failures are `FileFormatException`
subclasses, and nothing under `src/Darkraise/Git` depends on it today.

- `Zlib.UnpackZL` reads the signature and then the declared size: little-endian for `ZL01`, big-endian for `ZL02`
  (decision 5). It returns null for fewer than 4 bytes or another signature. It throws `InvalidDataException`
  for a ZL signature with fewer than 8 bytes and for a declared size above `Array.MaxLength` (2,147,483,591, the
  limit `PackFile` applies before the same call), and otherwise returns `InflateBuffer.Read` over a `ZLibStream`
  on the bytes after the header.
- `Zl01Stream.Decompress` keeps its header and magic checks, refuses a declared size above `Array.MaxLength`, and
  reads through `InflateBuffer.Read` too. A declared size of zero takes the same path: a stream that inflates to
  nothing gives an empty array, and one that holds data is refused.
- `ZlibChunkStream.Decompress` does not use `InflateBuffer`, because a chunk carries no size of its own that the
  loop reads. Before it allocates, it refuses an `expectedSize` above 1,032 times the input's length with
  `InvalidDataException`. Its loop is unchanged: a short result is refused, and the output stops at
  `expectedSize`.
- `DatFileLoader.FromDatFile` catches the `InvalidDataException` of `UnpackZL` and throws a new one whose message
  starts with the file's path and whose inner exception is the original. GAI frames and PKG entries keep the
  message their decompressor gives; their callers hold the frame index and the entry name.

The bound: a header alone allocates at most 16 MiB in `UnpackZL` and `Zl01Stream`, and at most 1,032 times the
compressed bytes in `ZlibChunkStream`.

### 3.3 `.pkg` comparison (D31)

`CompareModsAsync` drops the `ModFileType.Pkg` arm, so a `.pkg` takes the default arm, `CompareBinaryFilesAsync`:
lengths first, then both files streamed in 80 KiB buffers under the caller's cancellation token.
`IModComparator.CompareFileLengthAsync` stays; it is public and `CompareBinaryFilesAsync` uses it. The cost is
that a scan reads every unchanged `.pkg` pair in full, where it read two file lengths.

`CompareDatFileAsync` (the overload that takes two `ModFile`s) no longer reports "no difference" when either
side's `DatFileLoader.FromDatFile` returns null (a file that does not decrypt, fails its checksum or is not ZL
data: `ModComparator.cs:280-281`). It sends that pair to `CompareBinaryFilesAsync` instead (register row 12).

### 3.4 Removing `Darkraise.WpfEx.MaterialDesign` (D42)

`git rm -r src/Darkraise.WpfEx.MaterialDesign`; its line leaves `tools/gates/src-projects.txt`, so gate 2's
command still prints `no new project`; its entry leaves `CLAUDE.md`; the doc comment at
`src/Darkraise.WpfEx/Mvvm/WindowManager.cs:30` stops naming `DarkraiseWindowManager`. The solution file needs no
change. The AutomationHelper sample keeps its own `MaterialDesignThemes` package reference.

### 3.5 What callers observe

- **Breaking:** `KtexDecoder.TryDecode` returns false for a texture with fewer than half of level 0's bytes; it
  returned a mostly transparent image.
- **Breaking:** `KtexFile.Decode` throws `DstFormatException` for such a level, one with a negative dimension or
  one too large for an array; it returned a mostly transparent image or threw `OverflowException`.
- **Breaking:** `Zlib.UnpackZL` and `Zl01Stream.Decompress` throw `InvalidDataException` when the stream does not
  inflate to exactly the size its header declares, or the header declares more than an array can hold.
  `UnpackZL` returned whatever inflated; `Zl01Stream.Decompress` returned a buffer of the declared size, cut or
  padded with zeros.
- `Zlib.UnpackZL` returns null for a buffer under 4 bytes and throws `InvalidDataException` for a ZL signature
  under 8 bytes; both threw an argument exception. `DatFileLoader.FromDatFile` reaches neither:
  `DatCryptor.TryDecrypt` only hands on a buffer that starts with `ZL01` and holds at least 8 bytes.
- A DAT file refused this way ends `ModComparator.CompareModsAsync` and the `ScanCollectibleModsAsync` loop that
  called it with that exception, as a corrupt zlib stream already does today; the message now names the file.
  `GaiFrameDecoder` passes the exception on in the same way.
- `ZlibChunkStream.Decompress` and `PkgEntryExtractor.Extract` throw `InvalidDataException` for a non-negative
  declared size above 1,032 times the entry's stored bytes, where they allocated it and then threw the same
  type. A negative size is unchanged (register row 10).
- `CompareModsAsync` reports a same-length `.pkg` whose bytes differ as `Modified`, and reads both files to do so.
- The `Darkraise.WpfEx.MaterialDesign` assembly no longer exists. The solution never built it and today's pack
  list (`publish.yml:120-126`) does not hold it; whether an earlier release shipped it was not checked.

### 3.6 Gate 7 for the changed decoders (register row 8)

Not yet designed: the owner brought this into the epic at the spec review (decision 9), and the session that
wrote this spec had reached its context budget. The next session writes this section, its acceptance statements
and its tests, runs one self-review round and presents the spec review again.

What gate 7 (`docs/dforge/gates.md`) asks of each decoder changed here (`KtexDecoder.TryDecode`,
`KtexFile.Decode`, `Zlib.UnpackZL`, `Zl01Stream.Decompress`, `ZlibChunkStream.Decompress`): each declared size
(dimensions, pixel count, decompressed size) checked against a caller-settable cap before the allocation it
sizes; a `CancellationToken` check in each row, block or chunk loop; malformed input failing only with a
`FileFormatException` subclass; and a registered fuzz target that reaches it, which gate 4 covered with a clean
61-minute campaign.

Facts found on 2026-12-08 for that design: `FileFormatException` and its subclasses `MalformedFileException` and
`ImageLimitExceededException` are in `src/Darkraise/Imaging/FileFormatException.cs`, a folder this programme
does not change, so the game formats subclass or throw them from their own folders; `DstFormatException` and
`ResFormatException` derive from `Exception` today, and §3.1 and §3.2 as written throw `DstFormatException` and
`InvalidDataException`, which this section will replace or re-base (a second look at §3.5's breaking list);
six files under `Games/DontStarve` already use `Darkraise.Imaging`, none under `Games/SpaceRanger`; `HaiLimits`
(`Res/Formats/Hai/HaiLimits.cs`) is the module's existing caller-settable limit type; fuzz targets are classes in
`tests/Darkraise.Imaging.Testing/Fuzzing` (`FuzzTargets.cs` lists them, the data programme's PostgreSQL targets
among them), run by `tests/Darkraise.Fuzzing` and `tools/fuzz/run.py`, with the floor checked by
`tools/gates/fuzz_floor.py`.

## 4. Testing

Each defect gets a regression test that fails on the code before its fix (programme constraint). KTEX tests go
to `tests/Darkraise.Tests/Games/DontStarve` (xUnit), Space Rangers tests to
`tests/Darkraise.Core.Tests/Games/SpaceRanger` (the framework host, which CI also runs with NativeAOT). Tests
that state "allocates less than" measure `GC.GetAllocatedBytesForCurrentThread()` around a synchronous call, as
`tests/Darkraise.Core.Tests/Git/InflateBufferTests.cs:53` does. On the code before the fixes the tests of A2,
A14 and A15 each allocate 2 GiB, so each failing run is made once, alone and filtered to that test, under the
memory cap.

- KTEX: the header-only texture; the half boundary for each of the four formats (exactly half decodes, one byte
  fewer does not) through both decoders; the 65535 x 65535 level and a negative dimension through
  `KtexFile.Decode`; the allocation of a complete decode; the needed-bytes function directly, including the raw
  formats' pitch and a zero dimension. The existing KTEX tests pass unchanged,
  `Parse_IsStrict_TryDecode_StaysTolerant` included.
- Inflation: for `UnpackZL` and `Zl01Stream`, a round trip at 0, 1 and 1,048,576 bytes; a huge declared size
  with its allocation; a stream longer and a stream shorter than declared. `UnpackZL` also: both signatures'
  byte order, a 3-byte buffer, a 6-byte buffer with a ZL signature, and the path in `FromDatFile`'s message. For
  `ZlibChunkStream`: the ratio refusal with its allocation and a three-chunk round trip.
- Comparator: two mods on disk whose `.pkg` files are equal, differ in one byte at equal length, and differ in
  length.
- The `InflateBuffer` move and the removal have no test of their own: the Git object tests, the solution build
  and gate 2's command cover them.

The baseline: the full core suite at `197f05692` fails only on foreign tests (log
`.dforge/suites/1796683282-56648.log`). The plan's first task takes the baseline again after `master` is merged
and repeats decision 6's `git diff --stat` on the merged tree, over the paths of §2 with
`src/Darkraise/Git/Objects` and `src/Darkraise/Helpers`; the epic is green when no test outside that list
fails.

## 5. CI

`.github/workflows/ci.yml` runs the portable suite on `ubuntu-24.04` for a push to `feat/**` (through the reusable
`portable-tests.yml`), and `windows-latest` and `macos-latest` only from its `workflow_dispatch` inputs;
`publish.yml` runs on `master` and on tags. The commands this host can run are `tools/build.sh`,
`tools/test.sh --project core` with a filter, and `tools/warnings.sh core`. The host is Linux, so Windows and
macOS are uncovered; the epic adds no shell script and no platform-specific code.

The epic does not merge (`Finish: keep`); the gates of `docs/dforge/gates.md` run when the programme branch
merges. Of those, this epic changes what three will see: gate 2 (the project list, kept equal in §3.4), gate 6
(the full corpus, which applies to a change under `src/Darkraise/Games/DontStarve`) and
gate 7 (the untrusted-input contract, which applies to the five decoders changed here and which the epic now
meets: decision 9, §3.6). At the end of the run HEAD is pushed and the Linux push run awaited (decision 10).

## Acceptance

A1. [test, high] A complete texture of each decodable format (DXT1, DXT5, RGBA, RGB) decodes through `KtexDecoder.TryDecode` and through `KtexFile.Decode`, and every KTEX test that exists at `197f05692` passes unchanged.
A2. [test, neg, high] For a KTEX whose header declares one 16384 x 16384 DXT1 level and holds no level data, `KtexDecoder.TryDecode` returns false and allocates less than 1 MiB.
A3. [test, high] For each decodable format, `KtexDecoder.TryDecode` returns true for an 8 x 8 texture holding exactly half of the bytes level 0 needs, with the declared width and height, and false for one byte fewer.
A4. [test, neg, high] For each decodable format, `KtexFile.Decode` throws `DstFormatException` for an 8 x 8 level holding one byte fewer than half of the bytes it needs, and decodes the level at exactly half.
A5. [test, neg, high] `KtexFile.Decode` throws `DstFormatException` and allocates less than 1 MiB for a 65535 x 65535 DXT1 level that holds 8 bytes.
A6. [test, high] Decoding a complete 1024 x 1024 DXT5 texture allocates less than 6 MiB through `KtexDecoder.TryDecode` and through `KtexFile.Decode`.
A7. [test, high] The bytes a raw level needs are `(height - 1) * pitch + width * bpp` when its pitch is larger than `width * bpp`, and 0 when its width or height is 0; `KtexFile.Decode` returns an empty array for a level of each decodable format whose width or height is 0.
A8. [test, high] `Zlib.UnpackZL` returns the original bytes for the output of `Zlib.PackZL01` and of `Zlib.PackZL02` at 0, 1 and 1,048,576 bytes.
A9. [test, neg, high] `Zlib.UnpackZL` throws `InvalidDataException` and allocates less than 1 MiB when a `ZL01` header (size little-endian) or a `ZL02` header (size big-endian) declares 2,147,483,591 bytes, 2,147,483,592 bytes or 4,294,967,295 bytes, both over a valid zlib stream of 16 bytes or fewer and over 16 bytes that are not a zlib stream.
A10. [test, neg, confirmed] `Zlib.UnpackZL` throws `InvalidDataException` when the stream inflates to more bytes than the header declares.
A11. [test, neg, confirmed] `Zlib.UnpackZL` throws `InvalidDataException` when the stream inflates to fewer bytes than the header declares, so `DatFileLoader.FromDatFile` refuses such a DAT file instead of loading it short.
A12. [test, high] `Zlib.UnpackZL` returns null for a 3-byte buffer, for a 4-to-7-byte buffer with another signature and for a longer buffer with another signature, and throws `InvalidDataException` for a 6-byte buffer that starts with `ZL01`.
A13. [test, high] `Zl01Stream.Decompress` returns the original bytes for the output of `Zl01Stream.Compress` at 0, 1 and 1,048,576 bytes.
A14. [test, neg, high] `Zl01Stream.Decompress` throws `InvalidDataException` and allocates less than 1 MiB when the header declares 2,147,483,591 bytes, 2,147,483,592 bytes or 4,294,967,295 bytes, both over a valid zlib stream of 16 bytes or fewer and over 16 bytes that are not a zlib stream.
A15. [test, neg, high] `ZlibChunkStream.Decompress` throws `InvalidDataException` and allocates less than 64 KiB when `expectedSize` is 2,147,483,591 over a 32-byte input, and still returns the original bytes for a three-chunk output of `ZlibChunkStream.Compress`.
A16. [test, high] `DatFileLoader.FromDatFile` loads a DAT file the framework wrote, and every Space Rangers test that exists at `197f05692` passes unchanged.
A17. [test, high] `ModComparator.CompareModsAsync` returns a `ModDiff` with a `Modified` `FileDiff` for a `.pkg` present in both mods with equal length and one different byte.
A18. [test, neg, high] `ModComparator.CompareModsAsync` reports no `FileDiff` for a `.pkg` whose bytes are equal in both mods: it returns null when nothing else differs, and otherwise a `ModDiff` without a `FileDiff` for that `.pkg`.
A19. [test, high] `ModComparator.CompareModsAsync` reports a `Modified` `FileDiff` for a `.pkg` whose lengths differ.
A20. [demo, neg, high] `git ls-files src/Darkraise.WpfEx.MaterialDesign` prints nothing, `rg -n --hidden 'WpfEx\.MaterialDesign' -g '!.git/**' -g '!.dforge/**' -g '!.superpowers/**' -g '!docs/dforge/**' -g '!CHANGELOG.md'` prints nothing, `rg -n 'DarkraiseWindowManager' src` prints nothing, and gate 2's command prints `no new project`.
A21. [test, high] `tools/build.sh` builds the solution with no error and `tools/warnings.sh core` reports no warning the epic added.
A22. [demo, high] `CHANGELOG.md` lists, under `[Unreleased]`, the three breaking items of §3.5, the `.pkg` comparison with its cost (every unchanged pair is read in full) and the removed project; `CLAUDE.md` no longer lists `Darkraise.WpfEx.MaterialDesign` and states the new test counts of the xUnit core suite and of the framework host.
A23. [test, neg, high] No test outside the foreign-failure baseline of §4 fails in `tools/test.sh --project core`.
A24. [test, neg, confirmed] `Zl01Stream.Decompress` throws `InvalidDataException` when the stream inflates to more bytes than the header declares and when it inflates to fewer, a declared size of zero included, so `GaiFrameDecoder` refuses such a frame instead of decoding it cut or padded with zeros.
A25. [test, high] The `InvalidDataException` `DatFileLoader.FromDatFile` throws for a DAT file whose stream does not match its header has a message that starts with the file's path, and the decompressor's exception as its inner exception.
A26. [test, neg, high] `KtexFile.Decode` throws `DstFormatException` for a level of a decodable format whose width or height is negative, and still throws `NotSupportedException` for a DXT3 level, a negative or a 65535 x 65535 one included.
A28. [test, high] `ModComparator.CompareModsAsync` reports a `Modified` `FileDiff` for a `.dat` file present in both mods that `DatFileLoader.FromDatFile` cannot load on one side or on both, when the two files' bytes differ.
A29. [test, neg, high] `ModComparator.CompareModsAsync` reports no `FileDiff` for such a `.dat` file when the two files' bytes are equal.
A27. [test, high] Every Git test that exists at `197f05692` passes after `InflateBuffer` moves, with no change beyond a `using` line in three test files.

## Riskiest assumption

Real `ZL01` data always declares exactly the size it inflates to. If a tool in the wild writes another size, DAT
files and GAI frames that load today stop loading (A10, A11, A24), and one such DAT file ends a whole mod scan
(§3.5). No test on this host can catch it, because the only fixtures are files the framework wrote.

Evidence, 2026-12-08: the framework's own writers store the exact length (`Zlib.cs:47,65`, `Zl01Stream.cs:70`,
`ZlibChunkStream.cs:63`); `ZlibChunkStream.Decompress` has refused a short result for PKG entries since it was
written (`ZlibChunkStream.cs:118-121`). That a size smaller than the stream cannot work in the game either,
because its reader sizes the buffer from the field, is an inference and was not checked. No file written by the
game or a community tool is on this host, so the assumption is unverified by a real file. The owner confirmed
it at the spec review (decision 7), and register row 13 keeps the check with a real DAT file and a real GAI
animation open until the programme merges.

The fallback, should that check fail: `Zl01Stream.Decompress` returns the inflated bytes cut at the
declared size, a shorter array when the stream holds fewer (never zero padding); `UnpackZL` returns a shorter
array when the stream holds fewer and still refuses a stream that holds more (R68's bound). Both then read
through a loop of their own instead of `InflateBuffer`. That meets R68 and register row 5 without the
assumption, and A10, A11 and A24 are rewritten to it.

The 1,032 ratio of §3.2 was probed the same day: `python3 -I -c "import zlib; n=1<<26;
print(n/len(zlib.compress(bytes(n),9)))"` printed 1028.7, and 1009.2 for 1 MiB, below the documented limit.

## Critic findings

One `dforge:judge-opus` round on 2026-12-08 (`.dforge/critic-2026-12-08-game-format-project-defects-design-report.md`):
0 Blocker, 1 High, 9 Medium, 8 Nit.

- **High, fixed.** A14 applied the unverified exact-size assumption to GAI frames at `high` with no question:
  the mismatch clauses are now A24, rated `medium` with A11's question, and the fallback is stated for both
  entry points, and A10 follows after the spec review round. The allocation bound (A9, A14) stays `high`; it
  does not depend on the assumption.
- **Medium, fixed.** "All three decompressors call one helper" could not hold for `ZlibChunkStream`: §3.2 now
  says it keeps its loop and gains only the ratio refusal, and decision 6 no longer claims the exact-size rule
  for it.
- **Medium, fixed.** The drafted helper duplicated `InflateBuffer`: the single-stream decompressors reuse it,
  moved to `Darkraise.Helpers` (§3.2).
- **Medium, fixed.** The admission check's place was left open and `KtexBlockPatch.Apply` was not named: §3.1
  fixes the place and states why `Apply` is unchanged.
- **Medium, fixed.** The raw formula refused a zero-width level the spec said decodes, and negative `KtexMip`
  values had no outcome: bytes needed are 0 for a zero dimension and a negative one is refused (A7, A26).
- **Medium, answered.** §3.5's claim about PKG sizes was false for sizes of 0x80000000 and above: §3.5 now says
  "non-negative", and the negative case is register row 10, deferred. It allocates nothing, so R68 holds without
  it.
- **Medium, fixed.** The failure path through the comparator was not traced and no message named the file:
  §3.5 states that the scan ends, and `FromDatFile` adds the path (A25).
- **Medium, fixed.** A DAT file that does not load is reported unchanged (`ModComparator.cs:280-281`), D31's
  defect in the next arm: register row 12, fixed here by the owner's answer (decision 8, §3.3).
- **Medium, asked.** Leaving gate 7 not green was ruled without asking: it was asked at the spec review, and
  the owner widened the epic to meet it (decision 9, §3.6).
- **Medium, fixed.** The findings were re-checked before the merge of `master`: decision 6 records that `master`
  changes none of the epic's files, and the plan's first task repeats the check on the merged tree.
- **Nit.** `Zl01Stream.Decompress` skipped the rule for a declared size of zero (fixed, §3.2). `DecodeRaw`'s own
  `int` arithmetic can overflow for an admitted level (fixed: bytes needed over `Array.MaxLength` are refused).
  The 2 GiB failing run was noted for D29 only (fixed, §4). A6 was tagged `neg` and A4 named no format (fixed).
  A20 missed the doc comment and hidden folders (fixed). A22 named one of two test counts (fixed). The cost of
  the byte comparison was not shown to the owner (fixed: A22 puts it in the changelog). `GaiFrameDecoder` slices
  by unchecked frame bounds (register row 11, deferred).

## Review rulings

One spec review round on 2026-12-08, on `dforge:judge-opus` (the owner's delegation rule prefers it to Fable for
reviews): 21 rulings, 4 undecided, 0 Blocker and 0 High open
(`.dforge/spec-review-2026-12-08-game-format-project-defects-design-1-report.md`). The four undecided items are
the questions of decisions 7 to 10. Rulings that changed the spec:

- `InflateBuffer` moves to `src/Darkraise/Helpers` (namespace `Darkraise.Helpers`), not `Darkraise.IO`: the codec module's own rules (`AllocationHook`, `FileFormatException`) do not fit it, and `Git.Objects` would depend on that module for the first time.
- The move needs a `using` in three test files, and `InflateBufferTests` stays in its folder and namespace because `migration-baseline.txt` pins its ids (§2, A27).
- `UnpackZL` and `Zl01Stream.Decompress` refuse a declared size above `Array.MaxLength`, not `int.MaxValue`: between the two, a crafted stream of about 2 MiB would reach `OutOfMemoryException` (§3.2, A9, A14).
- A10 is rated `medium` with A11's question: refusing a longer stream in `UnpackZL` rests on the same unverified assumption, since such a DAT file loads in full today.
- The fallback of "Riskiest assumption" is stated per entry point so it cannot be read two ways.
- "`UnpackZL` still returns null for fewer than 4 bytes" was false: today it throws; decision 6 says so and §3.5 lists the change.
- A format that does not decode is admitted by the check, so `KtexFile.Decode` keeps `NotSupportedException` and `TryDecode` keeps false whatever the dimensions (§3.1, A26).
- `KtexBlockPatch.Apply`'s bound holds only while `w * h * 4` does not overflow; §3.1 says so and register row 9 names `KtexBlockPatch.cs:16,88`.
- §2's out-of-scope line for `Darkraise.WpfEx` excludes the one doc comment that is in scope.
- The plan's repeated `git diff --stat` also covers `src/Darkraise/Git/Objects` and `src/Darkraise/Helpers` (§4).
- A7 also checks that a zero-dimension level decodes to an empty array; A9 and A14 name both a valid and an invalid 16-byte stream; A12 covers a 4-to-7-byte buffer with another signature; A18 states the null result.
- Register row 8 (gate 7) is `open` and asked at the spec review, no longer deferred under decision 6.
- Stands as written: where the epic starts, one rule for both KTEX decoders, the in-place flip, the chunked decompressor's ratio refusal, `InvalidDataException`, the byte comparison for D31, no early CI, finish and isolation.
