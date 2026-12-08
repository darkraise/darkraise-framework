# Game format and project defects — design

**Written 2026-12-08.** Framework improvement programme, epic M2 #5
(`docs/dforge/registers/2026-12-06-m2-framework-improvement-core-defects.md` row 5; programme spec
`docs/dforge/specs/2026-12-06-framework-improvement-design.md` R68 and R69, audit defects D29 to D31 and D42 of
`docs/dforge/notes/2026-12-05-framework-audit.md`). darkraise-framework branch `feat/framework-improvement` in
`../darkraise-framework-improvement`, to be fast-forwarded to `197f05692`, which holds the finished Jobs
reliability, Settings, Text and Net epics, and then to take `master` (58 commits ahead on 2026-12-08).
Requirement register: `docs/dforge/registers/2026-12-08-game-format-project-defects.md`. `master` was merged
into the branch on 2026-12-08, after the approval (decision 12).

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
     leaves `MemoryStream`'s constructor). Superseded by decisions 9 and 11: wherever this
     bullet says `InvalidDataException`, the decompressors throw `ResFormatException` (§3.6).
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
     its `NotSupportedException` whatever its dimensions (§3.1; superseded by decision 12).
7. **The exact-size rule for `ZL01` data** (A10, A11, A24). Asked at the spec review (2026-12-08): does `ZL01`
   data written by the game and the community tools always declare the exact size, so that a mismatch may be
   refused? Answer: **"Right: refuse a mismatch (Recommended)"**. As offered: the rule of §3.2 stays, and one real
   DAT file and one GAI animation are loaded through the branch before the programme merges (register row 13).
8. **A DAT file that does not load** (register row 12). Offered: fix it here; defer it. Answer: **"Fix it here
   (Recommended)"**. As offered: when either side does not load, the two files are compared byte by byte (§3.3).
9. **Gate 7 for the decoders changed here** (register row 8). Offered: accept it not green, with the caps,
   cancellation checks, exception base and fuzz targets as a later epic; widen this epic to meet it. Answer:
   **"Widen this epic"**. As offered: the five decoders get caller-settable caps, cancellation checks, failures as
   a `FileFormatException` subclass and a registered fuzz target each. §3.6 holds the design, written on
   2026-12-08 in the session after the answer and reviewed again before approval (decision 11).
10. **End-of-epic CI.** Offered: push and wait for the push run; the same plus a Windows, macOS and corpus
    dispatch; no push. Answer: **"Push and wait for the push run (Recommended)"**, consented 2026-12-08. As
    offered: one push of HEAD to `origin feat/game-format-project-defects` with an explicit refspec and no force,
    the Linux push run awaited; never `master`, never tags. The fuzz campaigns gate 7 needs (decision 9) run on
    that pushed branch too; whether their dispatches are covered by this consent is asked with the §3.6 design
    (decision 12).
11. **Ruled without asking, for §3.6** (each is open to the spec review):
    - **The caps are `Darkraise.Imaging.Codecs.DecodeLimits`**, the engine's existing limit type, not a new
      one. Gate 8 asks that a new public type sit in a folder whose `.editorconfig` makes CS1591 an error, and no
      folder under `src/Darkraise/Games` does; `DecodeLimits` already holds `MaxWidth`, `MaxHeight`, `MaxPixels`
      and `MaxDecompressedBytes`, and its refusal type is a `FileFormatException` subclass.
    - **New overloads, old signatures kept.** Each of the five entry points gains an overload that takes the
      limits and a `CancellationToken`; the existing signature calls it with `DecodeLimits.Default` and no token,
      so no caller inside the framework changes.
    - **The two module exceptions are re-based, not replaced.** `DstFormatException` and `ResFormatException`
      derive from `FileFormatException`; their names, constructors and properties stay.
    - **The Space Rangers decompressors throw `ResFormatException`**, which replaces the `InvalidDataException`
      of decision 6: gate 7 admits only a `FileFormatException` subclass, and no type can be both.
    - **A file that no array can hold is malformed; one over the caller's cap is over a limit.** The array
      limit is checked first and keeps the module's exception, then the caller's cap
      (`ImageLimitExceededException`), then the data-present rules of §3.1 and §3.2. With the default limits
      nothing §3.1 and §3.2 state changes except the exception's type.
    - **`InflateBuffer` stays as it is.** The token is checked by a stream the decompressors put under
      `ZLibStream`, not by a new parameter of `InflateBuffer`, so the Git object readers, which gate 7 would
      otherwise count as changed, keep their code.
    - **Five targets, as offered,** not one per module behind a selector byte.
    - **The framework's own callers pass no limits and no token** (`GaiFrameDecoder`, `PkgEntryExtractor`,
      `DatFileLoader`, `BuildPagePixels`, `ColourCube`): gate 7 is judged on the decoder, and nothing asks for
      a cap above them yet.
12. **Asked with the §3.6 design** (spec review, 2026-12-08).
    - What `KtexFile.Decode` throws for a pixel format it does not decode. Offered: keep `NotSupportedException`
      (recommended); throw `DstFormatException`. Answer: **"Can we implement the support for DXT3 format?"**
      Asked again with what that takes. Offered: decode DXT3 and treat the rest as malformed (recommended);
      decode DXT3 and keep `NotSupportedException`; decode and encode DXT3; no DXT3 in this epic. Answer:
      **"Decode and encode DXT3"**. As offered: DXT3 textures decode through both decoders;
      `KtexEncoder.Encode`, the stored-level encoder and the block patcher accept DXT3, and the existing test
      that pins the encoder's refusal changes; a format number that still does not decode throws
      `DstFormatException` (§3.7, register row 14).
    - Whether decision 10's consent covers the fuzz campaigns. Offered: dispatches and re-pushes (recommended);
      dispatches only; no dispatches. Answer: **"Yes, dispatches and re-pushes (Recommended)"**, consented
      2026-12-08. As offered: the five dispatches after the push run is green, and after each fixed finding a
      push without force of the same branch and the re-run of the affected campaigns, at most three fix rounds
      for one target; never `master`, never tags.
    - The approval. Answer: **"Approve and run unattended"**, given in the same reply as the DXT3 question, so
      before §3.7 was written. §3.7 and A42 to A46 follow the option the owner then chose and had one
      self-review round; no judge read them.
13. **Ruled without asking, for §3.7:**
    - **The DXT3 block coders are internal.** `KtexDecoder`, `KtexFile`, `KtexEncoder` and `KtexBlockPatch` are
      how a caller reaches DXT3; a public `DecodeBc2` beside `DecodeBc1` would be one more decoder with the
      unchecked multiplication of register row 9.
    - **Alpha is rounded to the nearest of the 16 levels** when DXT3 is written, and expanded by 17 when read
      (0 and 255 survive exactly), as the format's readers do.
    - **The block patcher and the block delta take DXT3 on their block paths**, like DXT5: a patcher that
      wrote DXT3 only by re-encoding the whole page would not be "the block patcher accepts DXT3".
    - **Decoding is checked against a second decoder**, Pillow 12.3.0 on the dev host, over the same blocks in a
      DDS file; a round trip through this epic's own encoder alone would prove only that the two agree.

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

In scope: `src/Darkraise/Games/DontStarve/Formats/{Ktex.cs,KtexFile.cs,BlockCompression.cs}`, and for DXT3
(§3.7) `KtexBlockPatch.cs` and one guard of `KtexBlockDelta.cs` beside them;
`src/Darkraise/Games/DontStarve/Anim/KleiBinary.cs` (the base of `DstFormatException`);
`src/Darkraise/Games/SpaceRanger/Cryptography/Zlib.cs`;
`src/Darkraise/Games/SpaceRanger/Res/Compression/{Zl01Stream.cs,ZlibChunkStream.cs}` and one new internal stream
beside them; `src/Darkraise/Games/SpaceRanger/Res/ResFormatException.cs` (its base);
`src/Darkraise/Games/SpaceRanger/Loaders/DatFileLoader.cs`;
`src/Darkraise/Games/SpaceRanger/Services/ModComparator.cs`; `src/Darkraise/Git/Objects/InflateBuffer.cs`, moved
to `src/Darkraise/Helpers/InflateBuffer.cs`, with the `using` its two callers (`PackFile.cs`,
`LooseObjectReader.cs`) and three test files (`InflateBufferTests.cs`, `LooseObjectReaderTests.cs`,
`PackedObjectReadTests.cs`) then need, the tests staying in their folder and namespace because
`tests/Darkraise.Core.Tests/migration-baseline.txt` pins their ids; the deletion of `src/Darkraise.WpfEx.MaterialDesign`; one doc comment in
`src/Darkraise.WpfEx/Mvvm/WindowManager.cs` that names a deleted type; `tools/gates/src-projects.txt`; tests in
`tests/Darkraise.Tests/Games/DontStarve` and `tests/Darkraise.Core.Tests/Games/SpaceRanger`; `CHANGELOG.md` and
`CLAUDE.md`. For the fuzz targets of §3.6: five target files and five lines of `FuzzTargets.cs` in
`tests/Darkraise.Imaging.Testing/Fuzzing`; five stores under `tests/assets/verification/fuzz` with their assets
in `tests/assets/verification/register.json` and one sentence of `fuzz/README.md`; the target id list in
`tests/Darkraise.Tests/Imaging/Fuzzing/PngDecodeTargetTests.cs` and the requirement family in
`FuzzStoreTests.cs` beside it, as the data programme's targets needed; the targets' own tests in
`tests/Darkraise.Tests/Games/DontStarve` and `tests/Darkraise.Tests/Games/SpaceRanger`.

Out of scope:

- The public `BlockCompression.DecodeBc1` and `DecodeBc3` called directly: their caller states the dimensions, so
  they parse no header. Their unchecked `width * height * 4` is register row 9, deferred. §3.6 gives them
  internal overloads that take a token; their public signatures and behaviour stay.
- Gate 7 for any parser other than the five entry points of §3.6, and limits or a token passed down by the
  framework's own callers of those five (decision 11). `KtexBlockPatch` gains DXT3 (§3.7) and nothing else: its
  refusals keep their types, and it takes no limits and no token.
- A PKG directory size of 0x80000000 or more, which `PkgReader` casts to a negative `int`: nothing is allocated,
  but the failure is an argument or overflow exception instead of a format exception (register row 10, deferred).
- `GaiFrameDecoder` slicing a frame by an unchecked offset and size (register row 11, deferred), and `GiReader`,
  `HaiReader`, `QmReader` and the other Space Rangers readers, none of which was reported.
- The performance findings of these modules (milestone M5), and `Zlib.PackZL01` and `PackZL02`.
- `Darkraise.WpfEx` beyond that one doc comment, and the ThemeDemo and AutomationHelper samples.
- Nothing changes under `src/Darkraise/{Imaging,IO,Data,Jobs,Net,Text}`, `src/Darkraise.Win32UI` or the
  editor. `InflateBuffer` keeps its behaviour; only its folder and namespace move. No file that an existing
  fuzz target hashes changes, so no existing target's clean hour is reset (A39).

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
| DXT3 (§3.7), DXT5 | `ceil(w / 4) * ceil(h / 4) * 16` |
| RGBA, RGB | `(h - 1) * stride + w * bpp`, with `stride = max(pitch, w * bpp)` and `bpp` 4 or 3 |

A second internal function, the admission check, refuses a level when its width or height is negative, when its
pixel buffer `w * h * 4` or its bytes needed exceed `Array.MaxLength`, or when twice the bytes present is less
than the bytes needed (`2 * present < needed`, in `long`). `KtexDecoder.TryDecode` and `KtexFile.Decode` call it
before `KtexPixels.DecodeStored`, so it runs before any pixel buffer is allocated. `DecodeStored` decodes as
today (§3.6 passes it the token, §3.7 adds DXT3). A format number that does not decode (3, 6, 7 and 8 to 31)
is refused first, whatever the level's dimensions: `KtexFile.Decode` throws `DstFormatException` at offset 4,
the header word (decision 12; it threw `NotSupportedException`), and `TryDecode` returns false, as today.

- `KtexDecoder.TryDecode` returns false for a level 0 that is not admitted. "Bytes present" is level 0's declared
  size clamped to what the buffer holds after the level headers, as today. Its 16384 px limit, its magic and
  level-count checks and its treatment of a cut in the smaller levels are unchanged.
- `KtexFile.Decode` throws `DstFormatException` (offset 0, as the other checks without a file position do) naming
  the level, its dimensions, the bytes it holds and the bytes it needs. "Bytes present" is the level's
  `Data.Length`. A level with a zero dimension still decodes to an empty array.
- An admitted level whose data ends early decodes as today: the pixels the data covers, the rest transparent.
- Both decoders flip the rows of the freshly decoded buffer in place, so a decode allocates one pixel buffer.
  `KtexPixels.Flip` keeps its signature and its copy for `KtexBlockPatch.Apply`, which flips its caller's buffer.
- `KtexBlockPatch.Apply` is unchanged. It refuses a caller's buffer that is not `w * h * 4` bytes before it
  decodes (`KtexBlockPatch.cs:16`), so its caller's buffer bounds the pixel buffer, except where `w * h * 4`
  overflows `int`, which is the unchecked multiplication of register row 9.

The bound: the pixel buffer is at most 16 times the bytes present for DXT1, 8 times for DXT3 and DXT5 and
under 3 times for the raw formats.

§3.6 adds the caller's limits and the token to both decoders and makes `DstFormatException` a
`FileFormatException`; with the default limits the outcomes above are the same.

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
  (decision 5). It returns null for fewer than 4 bytes or another signature. It throws `ResFormatException`
  for a ZL signature with fewer than 8 bytes and for a declared size above `Array.MaxLength` (2,147,483,591, the
  limit `PackFile` applies before the same call), and otherwise returns `InflateBuffer.Read` over a `ZLibStream`
  on the bytes after the header.
- `Zl01Stream.Decompress` keeps its header and magic checks, refuses a declared size above `Array.MaxLength`, and
  reads through `InflateBuffer.Read` too. A declared size of zero takes the same path: a stream that inflates to
  nothing gives an empty array, and one that holds data is refused.
- `ZlibChunkStream.Decompress` does not use `InflateBuffer`, because a chunk carries no size of its own that the
  loop reads. Before it allocates, it refuses an `expectedSize` above 1,032 times the input's length with
  `ResFormatException`. Its loop keeps its two rules: a short result is refused, and the output stops at
  `expectedSize`. §3.6 adds a token check and two refusals to it.
- `DatFileLoader.FromDatFile` catches the `ResFormatException` of `UnpackZL` and throws a new one whose message
  starts with the file's path and whose inner exception is the original. GAI frames and PKG entries keep the
  message their decompressor gives; their callers hold the frame index and the entry name.

The bound: a header alone allocates at most 16 MiB in `UnpackZL` and `Zl01Stream`, and at most 1,032 times the
compressed bytes in `ZlibChunkStream`.

Every refusal of the three decompressors is a `ResFormatException` (§3.6, which also adds the caller's limits
and the token). `InflateBuffer` itself still throws `InvalidDataException`, as the Git readers expect; the two
decompressors that call it catch that and throw `ResFormatException` with it as the inner exception.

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
- **Breaking:** `KtexFile.Decode` throws `DstFormatException` for a pixel format number that does not decode
  (3, 6, 7 and 8 to 31); it threw `NotSupportedException`.
- A DXT3 texture decodes (§3.7): `KtexDecoder.TryDecode` returns true where it returned false,
  `KtexFile.Decode` returns pixels where it threw `NotSupportedException`, and `KtexEncoder.Encode`,
  `KtexFile.FromLevels`, `KleiAtlasPacker.ToKtex` and `KtexBlockPatch` write DXT3 where they threw it.
- **Breaking:** `Zlib.UnpackZL` and `Zl01Stream.Decompress` throw `ResFormatException` when the stream does not
  inflate to exactly the size its header declares, or the header declares more than an array can hold.
  `UnpackZL` returned whatever inflated; `Zl01Stream.Decompress` returned a buffer of the declared size, cut or
  padded with zeros.
- **Breaking:** `Zlib.UnpackZL`, `Zl01Stream.Decompress` and `ZlibChunkStream.Decompress` throw
  `ResFormatException` for every malformed input (§3.6), where they threw `InvalidDataException`, or
  `ArgumentOutOfRangeException` for a chunk shorter than its header or a cut chunk length. A caller that catches
  `InvalidDataException` around them, around `PkgEntryExtractor.Extract` or around `GaiFrameDecoder` no longer
  catches these failures.
- `DstFormatException` and `ResFormatException` derive from `Darkraise.Imaging.FileFormatException`, so every
  Don't Starve and Space Rangers reader that throws them is caught by a `catch (FileFormatException)` or a
  `catch (ImagingException)`. On 2026-12-08 no catch of either type under `src` encloses a call into the game
  modules.
- `KtexFile.Decode` throws `ImageLimitExceededException` for a level over the default limits that an array could
  hold and half of whose data is present: more than 268,435,456 pixels, which is a level over 16384 px a side.
  `KtexEncoder` writes none, and `KtexDecoder.TryDecode` already refuses them.
- `Zlib.UnpackZL` returns null for a buffer under 4 bytes and throws `ResFormatException` for a ZL signature
  under 8 bytes; both threw an argument exception. `DatFileLoader.FromDatFile` reaches neither:
  `DatCryptor.TryDecrypt` only hands on a buffer that starts with `ZL01` and holds at least 8 bytes.
- A DAT file refused this way ends `ModComparator.CompareModsAsync` and the `ScanCollectibleModsAsync` loop that
  called it with that exception, as a corrupt zlib stream already does today; the message now names the file.
  `GaiFrameDecoder` passes the exception on in the same way.
- `ZlibChunkStream.Decompress` and `PkgEntryExtractor.Extract` throw `ResFormatException` for a non-negative
  declared size above 1,032 times the entry's stored bytes, where they allocated it and then threw
  `InvalidDataException`. A negative size is unchanged (register row 10).
- `CompareModsAsync` reports a same-length `.pkg` whose bytes differ as `Modified`, and reads both files to do so.
- The `Darkraise.WpfEx.MaterialDesign` assembly no longer exists. The solution never built it and today's pack
  list (`publish.yml:120-126`) does not hold it; whether an earlier release shipped it was not checked.

### 3.6 Gate 7 for the changed decoders (register row 8)

Gate 7 (`docs/dforge/gates.md`) asks four things of each decoder of external input a change touches: each
declared size checked against a caller-settable cap before the allocation it sizes; a `CancellationToken` check
in each row, block or chunk loop; malformed input failing only with a `FileFormatException` subclass; and a
registered fuzz target that reaches it, with a clean hour under gate 4. The five entry points are
`KtexDecoder.TryDecode`, `KtexFile.Decode`, `Zlib.UnpackZL`, `Zl01Stream.Decompress` and
`ZlibChunkStream.Decompress`.

**Entry points.** Each keeps its signature and gains one overload. The old signature calls the new one with
`DecodeLimits.Default` and `CancellationToken.None`.

| Existing | New overload |
|---|---|
| `KtexDecoder.TryDecode(bytes, out image)` | `TryDecode(bytes, out image, DecodeLimits limits, CancellationToken cancellationToken = default)` |
| `KtexFile.Decode(level, alpha)` | `Decode(level, alpha, DecodeLimits limits, CancellationToken cancellationToken = default)` |
| `Zlib.UnpackZL(src)` | `UnpackZL(src, DecodeLimits limits, CancellationToken cancellationToken = default)` |
| `Zl01Stream.Decompress(input)` | `Decompress(input, DecodeLimits limits, CancellationToken cancellationToken = default)` |
| `ZlibChunkStream.Decompress(input, expectedSize, chunkHeaderSize = 0)` | `Decompress(input, expectedSize, chunkHeaderSize, DecodeLimits limits, CancellationToken cancellationToken = default)` |

A null `limits` is an `ArgumentNullException`. Each new overload has a doc comment that names its limits and its
exceptions.

**Caps.** `DecodeLimits` (`src/Darkraise/Imaging/Codecs/DecodeLimits.cs`, unchanged) supplies them. Every check
below runs before the allocation the declared size would make.

- KTEX reads `MaxWidth`, `MaxHeight` and `MaxPixels` (defaults 65,535, 65,535 and 268,435,456). The order in the
  admission check of §3.1 is: a format number that does not decode is refused as malformed; then a negative
  dimension, or a pixel buffer or needed bytes over `Array.MaxLength`, is refused as malformed; then a width, height or pixel
  count over the limits is refused as over a limit; then the half rule. `KtexDecoder.TryDecode` returns false for
  each refusal and keeps its own 16384 px ceiling, which no limit raises. `KtexFile.Decode` throws
  `DstFormatException` for a malformed level and `ImageLimitExceededException` for one over a limit.
- The three decompressors read `MaxDecompressedBytes` (default 2,147,483,648, above what an array holds, so the
  default refuses nothing §3.2 admits). A declared size above `Array.MaxLength` is malformed, as in §3.2; then a
  declared size above `MaxDecompressedBytes` is `ImageLimitExceededException`; then `InflateBuffer`'s rule, or
  the ratio refusal for `ZlibChunkStream`. For `ZlibChunkStream.Decompress` the declared size is its
  `expectedSize` argument, which `PkgEntryExtractor` takes from the archive's directory.

**Cancellation.** Each new overload checks the token on entry, before it allocates, and then:

- the DXT1, DXT3 and DXT5 decoders once per row of blocks, through internal overloads of
  `BlockCompression.DecodeBc1` and `DecodeBc3` that take the token (the public ones call them with none) and
  the internal DXT3 decoder of §3.7;
- the raw decoder and the row flip once per row, and the demultiply pass once per band of at most 65,536 pixels;
- `UnpackZL` and `Zl01Stream.Decompress` on every read `ZLibStream` makes of the compressed bytes, in both of
  `InflateBuffer`'s passes: the compressed bytes are wrapped in an internal read-only stream in
  `Res/Compression` that checks the token and then reads. `InflateBuffer` gains no parameter;
- `ZlibChunkStream.Decompress` once per chunk.

A cancelled token ends the call with `OperationCanceledException`, never wrapped in a format exception.

**Exceptions.** `DstFormatException` (`Anim/KleiBinary.cs`) and `ResFormatException`
(`Res/ResFormatException.cs`) change their base from `Exception` to `Darkraise.Imaging.FileFormatException` and
nothing else. From the five entry points, file content can produce only:

| Entry point | Malformed | Over a limit |
|---|---|---|
| `KtexDecoder.TryDecode` | returns false | returns false |
| `KtexFile.Decode` | `DstFormatException` | `ImageLimitExceededException` |
| `Zlib.UnpackZL` | `ResFormatException`, format `zl01` or `zl02` | `ImageLimitExceededException` |
| `Zl01Stream.Decompress` | `ResFormatException`, format `zl01` | `ImageLimitExceededException` |
| `ZlibChunkStream.Decompress` | `ResFormatException`, format `pkg` | `ImageLimitExceededException` |

- The decompressors catch the `InvalidDataException` of `InflateBuffer` and of `ZLibStream` (a corrupt stream)
  and throw `ResFormatException` with it as the inner exception; `ResFormatException.Offset` is the offset of the
  field or chunk at fault in the input, 4 for a size field and 8 for the stream.
- Two failures of `ZlibChunkStream.Decompress` that are argument exceptions today become `ResFormatException`: a
  chunk whose length is below `chunkHeaderSize` (`ZlibChunkStream.cs:109`), and one to three bytes left where a
  chunk length is due (`SpanReader.ReadUInt32LE`). A negative `expectedSize` or `chunkHeaderSize` stays an
  `ArgumentOutOfRangeException`: the caller passed it (register row 10 covers the value `PkgReader` passes).
- `DatFileLoader.FromDatFile` catches the `ResFormatException` of `UnpackZL` and throws a new one with the same
  format name and offset, a message that starts with the file's path, and the original as the inner exception.
- `KtexFile.Decode` throws `DstFormatException` for a pixel format number that does not decode (decision 12,
  §3.1), so no failure of the five on file content is outside `FileFormatException`. An index outside `Mips`
  stays an argument exception.
- A fuzz finding of any other exception type is a defect of this epic and is fixed in it, with its repro.

**Fuzz targets.** Five targets in `tests/Darkraise.Imaging.Testing/Fuzzing`, each a class listed in
`FuzzTargets.All`, each with its store `tests/assets/verification/fuzz/<id>/` (`corpus/`, `repros/`, an empty
`campaigns.jsonl`) and its register asset `fuzz.<id>` (`kind` `corpus`, requirement `R68`, `gate` `commit`).
`FuzzStoreTests` learns the `games-` family beside `data-`, and `PngDecodeTargetTests` lists the five ids.

| Id | Input | Reaches |
|---|---|---|
| `games-ktex-decode` | the whole input is the file | `KtexDecoder.TryDecode` |
| `games-ktex-file` | the whole input is the file | `KtexFile.Parse`, then `KtexFile.Decode` of every level, straight alpha |
| `games-zl-unpack` | the whole input is the data | `Zlib.UnpackZL` |
| `games-zl01` | the whole input is the data | `Zl01Stream.Decompress` |
| `games-zl-chunks` | byte 0: chunk header size, 0 when even and 8 when odd; bytes 1 to 4: the expected size, little-endian, its top bit cleared; the rest: the chunks | `ZlibChunkStream.Decompress` |

- Every target returns at once for an input over 1,048,576 bytes (the campaign's `-max_len`), `games-zl-chunks`
  also for one under 5 bytes, and passes the run's deadline token to the decoder.
- Limits. The KTEX targets pass `MaxWidth` and `MaxHeight` 4,096 and `MaxPixels` 4,194,304 (a 16 MiB pixel
  buffer). The three others pass `MaxDecompressedBytes` 33,554,432, above `InflateBuffer`'s 16 MiB single-pass
  limit so that both of its paths are reached.
- Budgets. These decoders request nothing from `CodecBuffers`, so the three request budgets are 0 and
  `HeapCeiling` is the one that binds: 67,108,864 bytes for every target, twice the 32 MiB the decompressors'
  limit admits and four times the KTEX targets' 16 MiB pixel buffer. A peak-input test per target measures it
  (README, "Adding a target", step 5).
- Expected exceptions. All five targets use the codec rule (`Expected` null: a `FileFormatException` that is
  not a `CodecFaultException`).
- Instrumentation and hash. `InstrumentPrefixes` are `Darkraise.Games.DontStarve` for the KTEX targets and
  `Darkraise.Games.SpaceRanger` with `Darkraise.Helpers.InflateBuffer` for the others. `SourcePaths` name the
  decoder's files, `InflateBuffer.cs` and the exception files where used, the target's own file and the harness
  files it runs (`FuzzTarget.cs`, `FuzzOracle.cs`, `FuzzVerdict.cs`), never a directory of targets.
- Starting corpus. Each store's `corpus/` starts with valid inputs written by the framework's own writers: an
  8 x 8 texture per format `KtexEncoder` writes (DXT1, DXT3, DXT5, RGBA), a two-level chain and a hand-built
  RGB texture; the output of
  `PackZL01`, `PackZL02`, `Zl01Stream.Compress` and a three-chunk `ZlibChunkStream.Compress` behind its
  five-byte prefix. `FuzzReplayTests` replays them on every push. No dictionary, no checksum repair (the code
  after zlib's checksum is one size comparison, which the valid inputs reach) and no change to `ci.yml`: a
  campaign starts from the committed corpus.

**Campaigns.** After the end-of-epic push (decision 10), one dispatch per target on the pushed branch, with
gate 4's own command, `gh workflow run ci.yml --ref feat/game-format-project-defects -f fuzz=<id> -f
fuzz_minutes=61`. `tools/ci-dispatch.sh` is not used: it refuses a second dispatch of one commit as ambiguous.
The five are started one after another, each run's id read before the next starts, and then run at the same
time, each awaited with `tools/ci-wait.sh --run <id>`. Each artifact is taken with
`python3 tools/fuzz/run.py take <dir>` and its ledger line and corpus committed. A campaign with a finding is
taken with `--repros`; the decoder fix and its repro go into one commit, the branch is pushed again and the
campaign of every target whose source paths the fix changed runs again. Three fix rounds for one target end the
run with a report instead of a fourth. The ledger commits follow the campaigns and change no source path, so
gate 4 reads them at HEAD without another push.

### 3.7 DXT3 textures (decision 12, register row 14)

A DXT3 (BC2) block is 16 bytes: 8 bytes of alpha, four bits a pixel in row order with the low nibble first, then
the 8-byte colour block DXT5 uses, always read in four-colour mode. KTEX format number 1 is DXT3
(`KtexPixelFormat.Dxt3`); nothing reads or writes it today, and `KtexBlockDelta` already counts its blocks as 16
bytes.

- **Decoding.** `BlockCompression` gains an internal DXT3 decoder for a whole level, which takes the token of
  §3.6, and one for a single block. A pixel's alpha is its four bits times 17; its colour comes from the existing
  colour-block reader. `KtexPixels.DecodeStored` routes `Dxt3` to it, so `KtexDecoder.TryDecode` and
  `KtexFile.Decode` decode DXT3 under the admission check, limits and token of §3.1 and §3.6, then flip and
  demultiply as for DXT5.
- **Encoding.** `BlockCompression` gains an internal DXT3 encoder for a whole level, which encodes block rows in
  parallel as the DXT5 one does, and for a single block from a level or from 16 pixels. Alpha is rounded to the
  nearest of 16 levels, `(a * 15 + 127) / 255`; colour goes through the existing colour-block writer.
  `KtexPixels.EncodeStored` routes `Dxt3` to it. `KtexEncoder.MaxWidth(Dxt3)` is DXT5's 16,380 (the same
  16-byte blocks under the same 16-bit pitch), and `KtexEncoder.Encode`, `KtexFile.FromLevels` and
  `KleiAtlasPacker.ToKtex` then write DXT3 with no change of their own beyond the encoder's message and doc
  comment. `KtexEncoder.Encode` still refuses RGB and the undefined format numbers with
  `NotSupportedException`: that is its caller's argument, not file content.
- **Patching.** `KtexBlockPatch.Apply(original, newLevel0)` patches a DXT3 page block by block, as DXT5.
  `Apply(original, newLevel0, dirty, out changedBlocks)` takes its rectangle path for a power-of-two DXT3 page
  and reports the changed blocks; `KtexBlockPatch.DecodeBlocks` decodes DXT3 blocks; and
  `KtexBlockDelta.Diff(before, after, changedBlocks)` takes its block path for DXT3, where it fell back to the
  whole comparison. Each of the four picks the coder by format, three ways where it chose between two. Their
  other refusals and their unchecked `w * h * 4` (register row 9) are unchanged.
- **The existing test.** `KtexEncoderTests.FormatsTheDecoderCannotOpen_AreRefused` loses its `Dxt3` row and
  keeps `Rgb` and `Unknown`.
- **Evidence that the decoder is right.** The blocks of a 16 x 16 DXT3 level with every alpha nibble and both
  colour-endpoint orders, wrapped in a DDS header, are decoded by Pillow 12.3.0 on the dev host; that output is
  the expected value of a known-answer test, kept in the test file as constants with the command that made it.
  No DXT3 file written by the game is on this host, so the Klei container around the blocks (format number,
  bottom-up rows, premultiplied colour) is covered only by this epic's own writer and reader.

## 4. Testing

Each defect gets a regression test that fails on the code before its fix (programme constraint). KTEX tests go
to `tests/Darkraise.Tests/Games/DontStarve` (xUnit), Space Rangers tests to
`tests/Darkraise.Core.Tests/Games/SpaceRanger` (the framework host, which CI also runs with NativeAOT). Tests
that state "allocates less than" measure `GC.GetAllocatedBytesForCurrentThread()` around a synchronous call, as
`tests/Darkraise.Core.Tests/Git/InflateBufferTests.cs:53` does. On the code before the fixes the tests of A2,
A14 and A15 each allocate 2 GiB, so each failing run is made once, alone and filtered to that test, under the
memory cap.

- KTEX: the header-only texture; the half boundary for each of the five formats (exactly half decodes, one byte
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
- Gate 7 (§3.6). Limits: each entry point at a limit and one over it, with the allocation of the refusal.
  Cancellation: each entry point with a token cancelled before the call. Exceptions: the two re-based types, the
  inner exception of a corrupt stream, and the two chunk failures that were argument exceptions. The checks
  inside the loops have no test of their own: a token cannot be cancelled at a chosen iteration without a hook in
  the decoder, and a timed cancel would be a wall-clock test. Gate 7's reviewer names those lines, and the
  targets pass the oracle's deadline token through them.
- DXT3 (§3.7): the known-answer decode against Pillow's output; a round trip through `KtexEncoder.Encode` and
  both decoders for a single level and a chain; the patcher's two `Apply` overloads against a whole re-encode;
  `DecodeBlocks` and the block delta on a DXT3 page. The half-boundary and limit tests above cover DXT3 as one
  of five decodable formats.
- Fuzz targets (xUnit, `tests/Darkraise.Tests/Games/DontStarve` and `tests/Darkraise.Tests/Games/SpaceRanger`,
  where the oracle is referenced): per target, the peak input within budget, and malformed inputs that end as a
  pass with a typed refusal. The existing `FuzzStoreTests`, `FuzzReplayTests`, `FuzzCliTests` and the two
  own-file guards (`ContainerTargetTests`, `gates-declared.acceptance.cs`) run over `FuzzTargets.All` and so
  cover the five new targets without a new row.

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

Gate 4 (the fuzz floor) reads the five new targets as soon as their register assets exist, and is below the
floor for them until their campaigns are taken. The campaigns of §3.6 run after that push, as `ci.yml`
dispatches of the pushed branch (`fuzz=<id>`, `fuzz_minutes=61`, one hosted `ubuntu-24.04` runner each for about
70 minutes, the five at the same time), and `python3 tools/gates/fuzz_floor.py` is run on this host afterwards. `gh` is signed in on this
host (checked 2026-12-08). The new corpus files are replayed by the push run's `FuzzReplayTests`; the minimised
corpus a campaign returns is replayed locally before its commit.

## Acceptance

A1. [test, high] A complete texture of each decodable format (DXT1, DXT3, DXT5, RGBA, RGB) decodes through `KtexDecoder.TryDecode` and through `KtexFile.Decode`, and every KTEX test that exists at `197f05692` passes unchanged, except that `KtexEncoderTests.FormatsTheDecoderCannotOpen_AreRefused` loses its `Dxt3` row.
A2. [test, neg, high] For a KTEX whose header declares one 16384 x 16384 DXT1 level and holds no level data, `KtexDecoder.TryDecode` returns false and allocates less than 1 MiB.
A3. [test, high] For each decodable format, `KtexDecoder.TryDecode` returns true for an 8 x 8 texture holding exactly half of the bytes level 0 needs, with the declared width and height, and false for one byte fewer.
A4. [test, neg, high] For each decodable format, `KtexFile.Decode` throws `DstFormatException` for an 8 x 8 level holding one byte fewer than half of the bytes it needs, and decodes the level at exactly half.
A5. [test, neg, high] `KtexFile.Decode` throws `DstFormatException` and allocates less than 1 MiB for a 65535 x 65535 DXT1 level that holds 8 bytes.
A6. [test, high] Decoding a complete 1024 x 1024 DXT5 texture allocates less than 6 MiB through `KtexDecoder.TryDecode` and through `KtexFile.Decode`.
A7. [test, high] The bytes a raw level needs are `(height - 1) * pitch + width * bpp` when its pitch is larger than `width * bpp`, and 0 when its width or height is 0; `KtexFile.Decode` returns an empty array for a level of each decodable format whose width or height is 0.
A8. [test, high] `Zlib.UnpackZL` returns the original bytes for the output of `Zlib.PackZL01` and of `Zlib.PackZL02` at 0, 1 and 1,048,576 bytes.
A9. [test, neg, high] `Zlib.UnpackZL` throws `ResFormatException` and allocates less than 1 MiB when a `ZL01` header (size little-endian) or a `ZL02` header (size big-endian) declares 2,147,483,591 bytes, 2,147,483,592 bytes or 4,294,967,295 bytes, both over a valid zlib stream of 16 bytes or fewer and over 16 bytes that are not a zlib stream.
A10. [test, neg, confirmed] `Zlib.UnpackZL` throws `ResFormatException` when the stream inflates to more bytes than the header declares.
A11. [test, neg, confirmed] `Zlib.UnpackZL` throws `ResFormatException` when the stream inflates to fewer bytes than the header declares, so `DatFileLoader.FromDatFile` refuses such a DAT file instead of loading it short.
A12. [test, high] `Zlib.UnpackZL` returns null for a 3-byte buffer, for a 4-to-7-byte buffer with another signature and for a longer buffer with another signature, and throws `ResFormatException` for a 6-byte buffer that starts with `ZL01`.
A13. [test, high] `Zl01Stream.Decompress` returns the original bytes for the output of `Zl01Stream.Compress` at 0, 1 and 1,048,576 bytes.
A14. [test, neg, high] `Zl01Stream.Decompress` throws `ResFormatException` and allocates less than 1 MiB when the header declares 2,147,483,591 bytes, 2,147,483,592 bytes or 4,294,967,295 bytes, both over a valid zlib stream of 16 bytes or fewer and over 16 bytes that are not a zlib stream.
A15. [test, neg, high] `ZlibChunkStream.Decompress` throws `ResFormatException` and allocates less than 64 KiB when `expectedSize` is 2,147,483,591 over a 32-byte input, and still returns the original bytes for a three-chunk output of `ZlibChunkStream.Compress`.
A16. [test, high] `DatFileLoader.FromDatFile` loads a DAT file the framework wrote, and every Space Rangers test that exists at `197f05692` passes unchanged.
A17. [test, high] `ModComparator.CompareModsAsync` returns a `ModDiff` with a `Modified` `FileDiff` for a `.pkg` present in both mods with equal length and one different byte.
A18. [test, neg, high] `ModComparator.CompareModsAsync` reports no `FileDiff` for a `.pkg` whose bytes are equal in both mods: it returns null when nothing else differs, and otherwise a `ModDiff` without a `FileDiff` for that `.pkg`.
A19. [test, high] `ModComparator.CompareModsAsync` reports a `Modified` `FileDiff` for a `.pkg` whose lengths differ.
A20. [demo, neg, high] `git ls-files src/Darkraise.WpfEx.MaterialDesign` prints nothing, `rg -n --hidden 'WpfEx\.MaterialDesign' -g '!.git/**' -g '!.dforge/**' -g '!.superpowers/**' -g '!docs/dforge/**' -g '!CHANGELOG.md'` prints nothing, `rg -n 'DarkraiseWindowManager' src` prints nothing, and gate 2's command prints `no new project`.
A21. [test, high] `tools/build.sh` builds the solution with no error and `tools/warnings.sh core` reports no warning the epic added.
A22. [demo, high] `CHANGELOG.md` lists, under `[Unreleased]`, every item §3.5 marks **Breaking**, the two exception types' new base, the five new overloads with their limits, the `.pkg` comparison with its cost (every unchanged pair is read in full) and the removed project; `CLAUDE.md` no longer lists `Darkraise.WpfEx.MaterialDesign` and states the new test counts of the xUnit core suite and of the framework host.
A23. [test, neg, high] No test outside the foreign-failure baseline of §4 fails in `tools/test.sh --project core`.
A24. [test, neg, confirmed] `Zl01Stream.Decompress` throws `ResFormatException` when the stream inflates to more bytes than the header declares and when it inflates to fewer, a declared size of zero included, so `GaiFrameDecoder` refuses such a frame instead of decoding it cut or padded with zeros.
A25. [test, high] The `ResFormatException` `DatFileLoader.FromDatFile` throws for a DAT file whose stream does not match its header has a message that starts with the file's path, and the decompressor's exception as its inner exception.
A26. [test, neg, high] `KtexFile.Decode` throws `DstFormatException` for a level of a decodable format whose width or height is negative, and `DstFormatException` for a level whose format number is 3, 6, 7 or 31, a negative or a 65535 x 65535 one included; `KtexDecoder.TryDecode` returns false for those four format numbers.
A28. [test, high] `ModComparator.CompareModsAsync` reports a `Modified` `FileDiff` for a `.dat` file present in both mods that `DatFileLoader.FromDatFile` cannot load on one side or on both, when the two files' bytes differ.
A29. [test, neg, high] `ModComparator.CompareModsAsync` reports no `FileDiff` for such a `.dat` file when the two files' bytes are equal.
A27. [test, high] Every Git test that exists at `197f05692` passes after `InflateBuffer` moves, with no change beyond a `using` line in three test files.
A30. [test, neg, high] With `DecodeLimits` whose `MaxWidth`, `MaxHeight` or `MaxPixels` is one below what a complete 64 x 64 texture declares, `KtexDecoder.TryDecode` returns false and `KtexFile.Decode` throws `ImageLimitExceededException`, each allocating less than 8 KiB; with each limit equal to what the texture declares, both decode it.
A31. [test, neg, high] With `DecodeLimits.MaxDecompressedBytes` of 65,535, `Zlib.UnpackZL` (for `ZL01` and for `ZL02`), `Zl01Stream.Decompress` and `ZlibChunkStream.Decompress` each throw `ImageLimitExceededException` for the packed form of 65,536 zero bytes, allocating less than 32 KiB; with a limit of 65,536 each returns the original bytes.
A32. [test, neg, high] Each of the five new overloads throws `OperationCanceledException` for a token cancelled before the call, on a valid input that decodes to 16 KiB or more, and allocates less than 8 KiB.
A33. [test, high] Each existing signature of the five entry points returns what its new overload returns with `DecodeLimits.Default` and no token, for a valid input and for one malformed input, and each new overload throws `ArgumentNullException` for null limits.
A34. [test, high] `DstFormatException` and `ResFormatException` are assignable to `Darkraise.Imaging.FileFormatException`, and every test that asserts either type at `197f05692` passes unchanged.
A35. [test, neg, high] For corrupt zlib data behind a valid header, `Zlib.UnpackZL`, `Zl01Stream.Decompress` and `ZlibChunkStream.Decompress` each throw `ResFormatException` whose inner exception is the `InvalidDataException` of the BCL; `ZlibChunkStream.Decompress` throws `ResFormatException` for a chunk whose length is below `chunkHeaderSize`, for one to three bytes where a chunk length is due and for a chunk length beyond the input, and still throws `ArgumentOutOfRangeException` for a negative `expectedSize` or `chunkHeaderSize`.
A36. [test, high] `FuzzTargets.All` lists `games-ktex-decode`, `games-ktex-file`, `games-zl-unpack`, `games-zl01` and `games-zl-chunks`; `FuzzStoreTests`, `FuzzCliTests` and both own-file guards pass with them, and `FuzzReplayTests` passes on at least one committed corpus input per target.
A37. [test, high] For each of the five targets, its peak input (KTEX: a DXT1 level of 4,000,000 pixels or more that holds just over half of its data; the others: the packed form of 33,554,432 zero bytes), which is under 1,048,576 bytes, ends as `pass` through `FuzzOracle` with no exception, 0 bytes requested from `CodecBuffers` and a heap figure of 16 MiB or more that is within the target's `HeapCeiling`.
A38. [test, neg, high] For each of the five targets, an empty input, a header cut short, a valid input with one payload byte changed, an input whose declared size is over the target's limits and an input of 1,048,577 bytes each end as `pass` through `FuzzOracle`, never as `crash`, `overcap` or `hang`; both KTEX targets end as `pass` for a texture whose format number is 3, and each target's `Expected` is null.
A39. [demo, neg, high] With the merged base being the commit that merges `master` into the branch, `git diff --name-only <merged base> HEAD` names no file or directory that a target existing at the merged base lists in its `SourcePaths`, and `python3 tools/gates/fuzz_floor.py` prints the same line for each of those targets at the merged base and at HEAD.
A40. [demo, high] After the campaigns of §3.6, `python3 tools/gates/fuzz_floor.py` prints, for each of the five `games-` targets, a line of 3,600 s or more at the current hash and no `below floor` line that names one of them, and each target's `campaigns.jsonl` holds a line with `findings` 0 whose `runId` is a run of the pushed branch.
A42. [test, high] A 16 x 16 DXT3 level whose blocks hold every alpha nibble and both colour-endpoint orders decodes, through `KtexFile.Decode` with premultiplied alpha, to the pixels Pillow 12.3.0 gave for the same blocks in a DDS file, row order aside.
A43. [test, high] `KtexEncoder.Encode` with `KtexPixelFormat.Dxt3` writes a KTEX of format number 1 with 16 bytes a block, for one level and for a full chain; decoded again by `KtexDecoder.TryDecode`, an opaque pixel and a fully transparent pixel keep their alpha exactly, every other alpha `a` comes back as `((a * 15 + 127) / 255) * 17`, and the size and row order are the source's.
A44. [test, high] `KtexEncoder.MaxWidth(KtexPixelFormat.Dxt3)` is 16,380; `KtexEncoder.Encode` throws `ArgumentOutOfRangeException` for a DXT3 width of 16,381 and still throws `NotSupportedException` for `Rgb` and `Unknown`; `KleiAtlasPacker.ToKtex` with `Dxt3` returns a file both decoders read.
A45. [test, high] For a power-of-two DXT3 page with a mip chain, `KtexBlockPatch.Apply(original, newLevel0)` and the rectangle overload return the same bytes; a block whose pixels did not change keeps its stored bytes at every level; the rectangle overload reports the changed blocks and not null; `KtexBlockPatch.DecodeBlocks` writes those blocks' pixels as `KtexFile.Decode` gives them; and `KtexBlockDelta.Diff` with those blocks equals the whole `Diff`.
A46. [test, neg, high] `KtexBlockPatch.Apply` still throws `NotSupportedException` for a page of format number 3 or 7, and a DXT1, DXT5, RGBA or RGB page is patched to the same bytes as at `197f05692`.
A41. [demo, high] Gate 7's reviewer can name, from the branch, the line of each limit check, each token check and each refusal of §3.6 for the five entry points: the final review's report lists them in one table.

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

A second unknown, §3.6: how many findings the five campaigns return cannot be known before they run. Two
failures of that kind are already named and fixed by design (A35); each further one costs a fix, a push and
another 70 minutes for the targets it touches, and §3.6 ends the run at three rounds for one target.

A third, §3.7: that the DXT3 this epic reads is the DXT3 the game writes. The block layout is checked against
Pillow; the format number 1 is the framework's own enum and its 16-byte unit in `KtexBlockDelta`. No DXT3 file
from the game is on this host, so a real one is the only full check, and none is planned in this epic.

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
- Superseded after the round by the owner's answer to decision 12: a format number that does not decode is refused first with `DstFormatException`, and DXT3 decodes (§3.1, §3.7, A26); the round had ruled that such a format keeps `NotSupportedException`.
- `KtexBlockPatch.Apply`'s bound holds only while `w * h * 4` does not overflow; §3.1 says so and register row 9 names `KtexBlockPatch.cs:16,88`.
- §2's out-of-scope line for `Darkraise.WpfEx` excludes the one doc comment that is in scope.
- The plan's repeated `git diff --stat` also covers `src/Darkraise/Git/Objects` and `src/Darkraise/Helpers` (§4).
- A7 also checks that a zero-dimension level decodes to an empty array; A9 and A14 name both a valid and an invalid 16-byte stream; A12 covers a 4-to-7-byte buffer with another signature; A18 states the null result.
- Register row 8 (gate 7) is `open` and asked at the spec review, no longer deferred under decision 6.
- Stands as written: where the epic starts, one rule for both KTEX decoders, the in-place flip, the chunked decompressor's ratio refusal, the byte comparison for D31, no early CI, finish and isolation.
- Superseded after the round by the owner's answer to decision 9: the decompressors' failure type is `ResFormatException`, a `FileFormatException`, not `InvalidDataException` (§3.6, decision 11). §3.6 and A30 to A41 were written after this round and had the self-review of 2026-12-08, not a judge's round.
