# Judge on F25-F40 and the changed text, 2026-12-22

## 1 and 2. Second round, F25 to F40

I confirm all sixteen, so no text needs taking back.

- **F25 confirmed, High; fixed.** `PickContigCase` handles only the depths the reviewer names. The new class list matches it, and the chunky subsampling cases are exactly 0x44, 0x42, 0x41, 0x22, 0x21, 0x12 and 0x11.
- **F26 confirmed, High; not fully fixed.** I recomputed the `depth/` pictures under D3's rules. The 24-bit files equal the 8-bit ones exactly, but two bounds still fail for a correct codec:
  - **6-bit gray:** `flower-minisblack-06` is off by up to 1.117 of its own steps once delivered at 8 bits, and 138 of 3,139 samples pass one step.
  - **32-bit:** gray reaches 1.0007 and RGB 1.0011 16-bit steps, because of `Float32` rounding.
  - **Remedy:** allow one step plus half a delivered step up to 16 bits, and 1.01 16-bit steps for 32 bits.
- **F27 confirmed, Medium; fixed.** The four filter names match real classes and switch the acceptance assembly on.
- **F28 confirmed, Medium; fixed, but there is a simpler setting.** With `commit,nightly`, another format's missing nightly file fails the check. Leaving `DARKRAISE_CONFORMANCE_GATES` unset runs every gate and skips missing files, so `tiff-full` still runs once materialized. The sentence about other formats' failures can then go.
- **F29 confirmed, Medium; fixed.** The order satisfies gates 5, 13 and 14 as their scripts read them.
- **F30 confirmed, Medium; fixed.** The upload is `if: failure()` today. I found no tool test that pins that step.
- **F31 confirmed, Medium; fixed.** The include and seed lines are separate, as described.
- **F32 confirmed, Medium; not fully fixed.** `--exclude-trait Category=ServingMemory` also drops `ServeBudgetTests`, which carries that trait on the class. Its `Decoder_table_matches_measurements` compares `ServingDecoderTable` with `serving-memory.json`, so phase 8 never checks its new decoder row. Add `ServeBudgetTests` as its own run. `tools/test.sh` filters only by `FullyQualifiedName`, so I doubt it can pick just the `tiff` rows of `MemoryProbeTests`. Plan the whole class with its own timeout.
- **F33 confirmed, Medium; fixed.** `WicTiffMetadataTests.cs:50` asserts what the finding says.
- **F34 confirmed, Low; fixed, but it brings a new defect** (section 4, first item).
- **F35 confirmed, Low; fixed.** `TiffNoticesTests` is now a new, listed test.
- **F36 confirmed, Low; fixed.** It is the same point as my F15 note.
- **F37 confirmed, Low; fixed.** `PixelConverter` widens to 16 bits first, then applies `min(max, (c * max + a / 2) / a)`. The tool must follow the same order.
- **F38 confirmed, raise to Medium; not fully fixed.** The encodings are now named, but the 16-bit conversions have no rounding or clamping rule, and the rows compare at tolerance 0 (section 3).
- **F39 confirmed, Low; fixed.** The five places are as listed.
- **F40 confirmed, Low; fixed.** The concurrency groups differ by their inputs.

## 3. Your open points and the Lab encodings

- **F2 fixed.** Planar JPEG planes now have a row.
- **F3 fixed.** `frames` with `frameSizes` skips a pending refusal and runs `DecodeFrames`. That path converts to `Rgba16`, so multi-page cases must not contain CMYK, Lab or float pages.
- **F5 fixed.** Height is bounded, and the pixel cap covers strips.
- **F8 fixed.** Too many entries in a later directory now ends the chain.
- **F9 fixed.** The three parameter names match `RegionSink` and `IconFile`.
- **F11 fixed.** Value-by-value omission matches `LayOut`, and the type difference is stated.
- **F12 fixed.** The proof covers only what the reader handles.
- **F13 fixed.** The tool keeps the buffer after a failed fax call.
- **F15 fixed.** The tests and the `Encode` claim are both in phase 7.
- **F22 fixed.** The formula and the WhiteIsZero order are stated.

**Lab, settled on this host:**
- **CIELab (8):** `tif_color.c:49-54` says L is unsigned over 0 to 65535, and a and b are signed at 256 times their value. The 8-bit call multiplies L by 257 and a and b by 256. D3 is right.
- **The older 16-bit ICC encoding:** `IccPcs.cs:19-25`, the port of Little CMS's constants, puts the top at 0xFF00 with a factor of 65535/65280. That gives a and b = v/256 - 128, as D3 says.

**Lab, not settled here:** that a photometric 9 file stores that older encoding. libtiff only names the tag and "Adobe TIFF Technote 4". Keep phase 6's check of the published text.

**Rules still missing from D3.** Both follow from its encodings:
- **CIELab a and b at 16 bits:** `min(65535, ((s + 32768) * 257 + 128) / 256)`.
- **ICCLab, all three channels at 16 bits:** `min(65535, (v * 257 + 128) / 256)`.

## 4. Contradictions the changes brought in

- **D16 against phase 1.** "Every row carries `pixelFormat`" fails the manifest check. `ConformancePixelFormats` has no names for CMYK, Lab, Float16 or float with alpha, and `ConformanceManifestCheck` rejects unknown names. It is in `ConformanceManifest.cs`, which phase 1 does not list. Add the file and the names, and limit the rule to `decode` rows.
- **D9 against D3.** D9 asks for "the page's" component count, but a planar segment has one component on a page with three or four. Say "one for planar".
- **Phase 8 against D18.** The trait exclusion removes the test that holds the decoder row (F32).
- **D16 against D3.** The one-step bounds contradict D3's own rounding (F26).

I found no contradiction in D14 or in the order of the Gates.

**Lenses that need a further round: none.** What remains is F26, F32, F38, the `pixelFormat` names and D9's component count. Each has an exact correction above that can be checked by reading the changed lines.
