## Verdict
ready to merge: with fixes

## Findings
- [Important] ledger — every Windows-only class (WIC codecs, WicMetadataBlocks IPTC, Win32UI and editor tests) has never run; WicCodec.NormaliseExif drops EXIF not reaching a BOM, so an unverified WIC EXIF form would silently lose EXIF on every JPEG open
- [Important] src/Darkraise/Imaging/Formats/Dfp/DfpWriter.cs:152 — IptcBlock never written to/read from .dfp; lost after save/reopen with no warning (contradicts the new CHANGELOG line)
- [Important] CHANGELOG.md:365 — consumer note still says ChromaSubsampling and TiffCompression live in Darkraise.Imaging.Formats; they moved to Imaging.Pixels / Codecs.Tiff with no Breaking note (Task 1 discovered, routed to Task 31)
- [Important] src/Darkraise/Imaging/Formats/Export/ExportSettings.cs:57 + ExportAsViewModel.cs:186 — a preset with an unknown format ("jpg") loads then throws in CreatePane; a preset with no "format" key → ArgumentNullException that ExportPresetStore.Load does not catch (inference, unrun)
- [Minor] src/Darkraise/Imaging/Codecs/Png/PngCodec.cs:342 — interlaced token check once per Adam7 pass (Global Constraint: band ≤256 rows; Task 13 deferred)
- [Minor] src/Darkraise/Imaging/Codecs/Png/PngCodec.cs:323 — checked(stride*evenRowCount) OverflowException with raised limits, outside A8's exception set
- [Minor] src/Darkraise/Imaging/Codecs/CodecRegistry.cs:242 — decode resolves Find(id) not the codec whose Sniff matched (spec §3.5 issue, not a deviation)
- [Minor] src/Darkraise/Imaging/Formats/Dfp/DfpReader.cs:138 — BareExif is a pre-2.0 .dfp compatibility branch against "no shims" (plan Task 23 asked for it)
- [Minor] src/Darkraise.Win32UI/Imaging/WindowsCodecs.cs:10 — summary says "decoders"; JPEG/TIFF also encode
- [Minor] src/Darkraise/Imaging/Formats/Dfp/DfpWriter.cs:149 — stale comment naming the deleted carrier
- [Minor] src/Darkraise/Imaging/Codecs/Png/PngCodec.cs LastRow — region early stop unpinned by any test

## Ledger triage (fix before merge)
- Task 1 CHANGELOG ChromaSubsampling: fix. Task 13 interlaced token: fix. Task 31 AddWindowsCodecs summary: fix. Task 21 RawReopenTests corpus case: check on base. Windows/macOS legs: must run before merge (CI).
