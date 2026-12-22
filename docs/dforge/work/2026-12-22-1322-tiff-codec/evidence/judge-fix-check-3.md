# Judge, last check, 2026-12-22

The plan is sound in substance, but it needs corrections before the owner decides. All 18 confirmed findings are fixed, one with a small wording slip. The split into phases 3 and 4 leaves the suite red in two ways (points 1 and 2 below), and the text also needs one capability line (point 3). I read the code only; no builds or tests were run.

## 1. The findings

- **F41 fixed** — `MaxFrames` is in D2 and D14, empty directories count, and A7 tests it.
- **F42 fixed**, with one wrong clause in D14. A small page of 1x1 tiles passes the charge. Replace "so a page of 1x1 tiles is refused" with "so a large page of 1x1 tiles is refused before its arrays are allocated".
- **F43 fixed** — D4 states the four steps in the right order and offers the same-depth format first.
- **F44 fixed** — both sentences and the `take` list name `avif-encode`.
- **F45 (refuted)** — the statements about Windows match `WicMetadata.IsDeep` and `AsCodecSink`. "Perhaps with other tones" is correctly hedged.
- **F46 fixed** — the warning is gone from D5 and from the rest of the plan.
- **F47 fixed** — decision 1, D19 and the reading notes match the samples.
- **F48 fixed** — CCITT has session 3 to itself, about 115 KB.
- **F49 fixed** — the skip rule goes, only the three TIFF hashes are re-recorded, and A6 demands "passed and not skipped".
- **F50 fixed** — the flag and the counting test are gone, and `DecodeFrames` still crops.
- **F51 fixed** — D6 reads code 32946, and D16 has a case for it.
- **F52 fixed** — decision 2 states the trade-off.
- **F53 fixed** — the premultiplied names are listed.
- **F54 fixed** — the wording matches the runner's two messages.
- **F55 fixed** — D15 limits the rule to a separated image.
- **F56 fixed** — it is in D5 and decision 2.
- **F57 fixed** — D12 states what is lost.
- **F58 fixed** — one check is still long (see section 3).
- **F59 fixed** — D10 gives the reason.

## 2. The changes beyond my wording

**What works**
- **`TiffCorpusTests`:** it can build its own registry with `CodecRegistryBuilder` and evaluate `row with { Pending = null }`, because `ConformanceCase` is a record.
- **The Corpus trait:** the guard (`test_gates_manifest.py`) asks only that the file lie under gate 6's paths, and `tests/Darkraise.Tests/Imaging/` does.
- **Filters:** the shards and gate 15 exclude the trait. The nightly "Corpus tests" step runs it after generating `tiff-full`. The phase checks reach it, because `tools/test.sh` applies no trait filter of its own.
- **Marks kept until phase 4:** the default registry throws `CodecUnavailableException`, which is a `FileFormatException`, so the runner skips a pending row.

**What does not work**

1. **High: phases 2 and 3 leave the suite red.** Three existing tests look at every `IImageCodec` type in the core assembly, registered or not:
   - `ModuleGuardTests.Every_codec_in_core_is_checked` needs the type in `CodecChecks.Codecs` and in its own expected list.
   - The acceptance test `a7_every_codec_has_a_check` needs a check with the module `Imaging/Codecs/Tiff`.
   - Once that check exists, both allowlist entries must go, and the pinned count of 226 changes.

   All of this is planned for phases 4 and 10, but `TiffCodec` appears in phase 2. Corrected wording:
   - **Phase 2, Changes, add:** "`tests/Darkraise.AotTests/Modules/TiffChecks.cs` (a first check, which identifies a small embedded file), its line in `CheckRegistry.cs`, `CodecChecks.Codecs`, `ModuleGuardTests.cs` (its expected list, and the Tiff allowlist entry goes), the same entry in `aot-matrix.acceptance.cs`, and the five pinned check counts (now 226: two in `ci.yml`, two in `portable-tests.yml`, one in `CheckRegistryTests`)".
   - **Phase 2, bullet, add:** "The guards look at every codec type in core, registered or not, so the first check comes with the class."
   - **Phase 2, Check filter, add:** `|FullyQualifiedName~ModuleGuard|FullyQualifiedName~CheckRegistry|FullyQualifiedName~AotMatrixAcceptance`
   - **Phase 4:** replace "`CodecChecks.cs`" with "`CodecChecks.cs` (its list of built-in codecs)".
   - **Phase 10:** replace "`TiffChecks.cs`, both `ModuleGuard` allowlists, the five pinned check counts (…)" with "`TiffChecks.cs` (the full checks) and the five pinned check counts again".

2. **Medium: refusal rows that name an exception fail until phase 4.** Without a registered codec, the refusal is `CodecUnavailableException`. The runner compares the name exactly, and the manifest check allows only the three documented types. In D16, replace "`refuse` rows are never marked" with "`refuse` rows are never marked, and get their `exception` only in phase 4, because until the codec is registered the registry refuses every TIFF with `CodecUnavailableException`". Add to phase 4's bullet: "the `refuse` rows gain their `exception`".

3. **Medium: capabilities and unbuilt parts in phases 2 to 6.** If the codec claims `MultiFrameDecode` before it overrides `DecodeFrames`, the default method throws `NotSupportedException`. The registry turns that into `CodecFaultException`, and the runner fails even a pending row. The same happens if an unbuilt layout throws anything untyped. Add to phase 3's bullet: "The codec claims only `Decode` until phase 4 adds `MultiFrameDecode`. Whatever a later phase builds is refused with `UnsupportedFormatException` until then, because a pending row fails on any other exception."

With these three corrections, I found nothing else that leaves a phase red.

## 3. Contradictions, numbers and names

- **"Lossless rows" is ambiguous (Medium).** Uncompressed YCbCr and Lab rows are lossless too, but arrive only in phase 7.
  - **Phase 3 Check:** "every chunky stripped case in None, PackBits, LZW or Deflate, except YCbCr and Lab, passes in `TiffCorpusTests`".
  - **Phase 4 bullet:** "every row except fax, JPEG, YCbCr and Lab loses its mark, and `TiffCorpusTests` stops setting marks aside".
  - **Phase 4 Check:** "those marks are gone, in both directories".
- **`TiffMappingTests` cannot be complete in phase 3 (Low).** Its planar `depth/` files need phase 4; YCbCr, Lab and the sRGB fallback need phase 7. Add to phase 3: "(chunky, without YCbCr and Lab)". Add the file to the Changes of phases 4 and 7, and `TiffLabTests.cs` to phase 7.
- **A misplaced sentence (Low).** "A `pending` mark must name a row of a register file, and a pending row that already matches fails." now ends the camera raw bullet. Move it back to the end of the `ConformanceRunner` bullet.
- **A4 names no test for the thumbnail (Low).** Append "and the Lab case in `ImagePreviewProviderTests`".
- **Phase 9's check is probably still over a minute (Low).** `EncoderTableTests` measures 28 existing rows, eight of them AVIF, in Release. I did not time it. Move it to "After phase 9" in Gates with a budget of 900 s. The check then reads: "`tools/build.sh` on `tests/Darkraise.Win32UI.Tests` and the editor tests, and `<f> "FullyQualifiedName~ImagePreviewProvider|FullyQualifiedName~AssetClassification"`".
- **Workflow edits have no local check (Low).** Phases 2, 9 and 10 change workflow files that `tools/tests/test_workflows.py` pins. Add to Gates: "After phases 2, 9 and 10: `python3 tools/tool-tests.py tools/tests/test_workflows.py` — budget 120 s."

Everything else I checked agrees: the phase numbers in D3, D12, decision 3, the sessions and the Gates, and the panel count (58 confirmed and 1 refuted, of 59).

**A further round: none.** Every correction above is exact wording that can be checked by reading the changed lines. Apply points 1 to 3 of section 2 before the owner approves.
