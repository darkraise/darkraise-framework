# Judge on the fixes for F1-F24, 2026-12-22

**F1 fixed.** `docs/dforge/registers/2026-11-24-m5-pdf-write-tiff.md#3` passes `PendingNamesARow`, and `refuse` rows are left unmarked.

**F2 fixed, with one gap.** `JPEGCOLORMODE_RGB` removes the contradiction. Planar YCbCr JPEG still has no rule: D3's YCbCr row says "not JPEG", its JPEG row says "chunky", and the refusals name only subsampled planar files.

**F3 fixed, but the multi-page row type is wrong.**
- The Lab and Float16 changes work. `ToTesting` and `Compare` hard-code four channels, so both must change for `LAB`.
- `SubImages` is used by DDS, not ICO. ICO uses `frames` with `frameSizes`.
- `SubImagesDisagreement` does not catch a refusal from `Decode`, so a pending row whose later page is not built yet fails instead of skipping. It also never runs `DecodeFrames`.
- `frames` with `frameSizes` handles both and checks each page's size.

**F4 fixed.** The crop and the zeroed buffer match libtiff.

**F5 not fixed.** D9 limits the frame's width, component count and precision, but not its height.
- A tile, or a strip other than the last, with a taller frame has no stated outcome. For such a file "exactly as wide … or narrower" passes, so the progressive store is still allocated.
- D14's pixel cap covers only JPEG tiles. A last strip with a huge RowsPerStrip is not covered either.
- State that a frame taller than its segment is malformed, except a last strip up to RowsPerStrip, and apply the pixel cap to strips too.

**F6 fixed.** `MaxEntries` and `MaxTotalBytes` do bound the walk. `ReadBytes(entry)` and the array overloads charge the same budget, so strip offsets and metadata must use the `Span` overloads or a second reader. Otherwise large valid files hit the 16 MiB cap.

**F7 fixed.** Row-by-row tiles need no whole-tile buffer, and the 1,048,576-pixel floor keeps ordinary JPEG tiles readable under a low `MaxPixels`.

**F8 not fixed.** `ReadIfd(long)` works for the walk, but D14's cap undoes the fix in the usual case. A bad next pointer usually lands on arbitrary bytes, whose entry count is mostly above 4,096. `ReadIfd` then throws `ImageLimitExceededException`, not `MalformedFileException`. State that too many entries in a later directory also ends the chain with `tiff.directory-damaged`, and only the cumulative cap fails the file.

**F9 fixed, with a new defect.** `RegionSink` and `IconFile` both throw `ArgumentOutOfRangeException` for a region outside the page, so the pass-through works for TIFF and ICO. But it passes every such exception. An internal slicing bug on a damaged later page would then look like a caller error instead of `CodecFaultException`. Pass only those whose `ParamName` is `region`, `request` or `header`.

**F10 fixed.** Bad blocks, duplicate tags and unsupported types no longer fail the picture.

**F11 not fixed.** D11 has more than the "four stated" differences, so "everything else equal" still fails on some files.
- It skips types that classic TIFF lacks, while `ExifLayout.FromEntry` keeps them.
- It drops a whole block when part of it cannot be read, while `LayOut` drops only the unreadable value.

Name both as exceptions, or drop only the bad entry as `LayOut` does.

**F12 fixed, with a new contradiction.** The high-byte rule matches `cvtcmap`. The new proof in D16 cannot run as written: `TIFFReadRGBAImageOriented` handles chunky RGB only at 8 and 16 bits and CMYK only at 8. The 1, 2 and 4-bit RGB cases and the 1, 2, 4 and 16-bit CMYK cases have no libtiff picture to compare. Limit the claim to what it reads and leave the rest to `TiffMappingTests`.

**F13 fixed.** Whole data with one line per call allows the rewind. The reference tool must keep the buffer when libtiff returns -1, because `EOF1Da` does so after writing valid lines. Otherwise the cut-strip case is recorded as a refusal. D16 should say so.

**F14 fixed.** Measured encoder rows are planned, and only the `serving` campaign is affected.

**F15 not fixed.** The test is now named, but in the wrong phase. `ExportFormats` asks for `CodecCapabilities.Encode`, and the encoder arrives in phase 7. In phase 3 the test can expect TIFF support only if the codec claims `Encode` before it can encode. Move `ExportAsViewModelTests` and `SystemCodecExportTests` to phase 7, and declare `Encode` there.

**F16 fixed.** Ending the line as damage is what `S_Ext` does.

**F17 fixed.** At 300,000 pixels the largest public files I counted drop out, and `quad-tile.jpg.tiff` (196,608 pixels) stays. I did not recount the total with the generated matrix.

**F18 fixed.** Both the codec and its enumerating test are named. Through a registry the `ArgumentException` appears as `CodecFaultException`, which is acceptable.

**F19 fixed.** Integer rounding, 12-bit JPEG, precision mismatch and short JPEG streams each have a rule. The missing 17 to 32-bit rule is under F22.

**F20 fixed.** The limit is stated and goes in the README.

**F21 fixed.** Dropping the extra samples leaves CMYK in the form `PixelConverter.IsSource` accepts.

**F22 fixed, with one gap.** The precision loss is stated, but the conversion to `Float32` has no formula, and `.f32` rows are compared bit for bit. State it, for example `(float)(v / (double)max)`, and say whether WhiteIsZero is inverted before or after it.

**F23 fixed.** All three closed lists are named, and `CodecChecks` is in phase 3.

**F24 fixed.** By file size the split gives about 23 KB of source for phase 4 and 74 KB for phase 5.

**Summary:** F5, F8, F11 and F15 are not fixed. F2, F3, F9, F12, F13 and F22 are fixed but each needs one more sentence. All ten can be corrected in the plan's text.
