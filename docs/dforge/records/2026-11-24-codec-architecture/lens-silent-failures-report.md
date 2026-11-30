## Verdict
findings: 0 Critical, 3 Important, 4 Minor

## Findings
- [Important] src/Darkraise/Imaging/Formats/Dfp/DfpWriter.cs:152 — [lens:silent-failures] IptcBlock is never persisted to .dfp; save then reopen drops IPTC with no warning
  Evidence: DfpWriter.WriteProfilesAndMetadata writes only metadata/exif.bin and xmp.xml; DfpReader reads only those; Preserve export after reopen has Iptc null and no warning.
- [Important] src/Darkraise.Win32UI/Imaging/Wic/WicMetadataBlocks.cs — [lens:silent-failures] WIC block writes ignore TryAdd/cast failure while codecs declare Exif|Xmp|Iptc, so export.metadata-not-carried never fires for a rejected block
  Evidence: WriteIptc returns silently when the frame is not IWICMetadataBlockWriter; `_ = TryAdd`; ExportService warns from the static MetadataSupport flag only.
- [Important] src/Darkraise/Imaging/Formats/Export/ExportService.cs — [lens:silent-failures] codec chosen by s.Format, options by s.Options type; a mismatch silently discards options
  Evidence: new ExportSettings("png", new JpegOptions(...)) → PngCodec ignores JpegEncoderOptions (already ruled in Task 25: "a caller pairing png with JpegOptions gets a default PNG").
- [Minor] src/Darkraise.Win32UI/Imaging/Codecs/WicCodec.cs — [lens:silent-failures] NormaliseExif returns null for an EXIF block without a TIFF header; the block vanishes silently
- [Minor] src/Darkraise/Games/DontStarve/Anim/Scml/ScmlUpdate.cs — [lens:silent-failures] catch widened to FileFormatException hides CodecFaultException as "image changed"
- [Minor] src/Darkraise/Imaging/Codecs/CodecRegistry.cs — [lens:silent-failures] CodecFaultException message omits inner message; ArgumentException from a codec's own argument checks is wrapped as a fault
- [Minor] src/Darkraise.Win32UI/Imaging/Codecs/WicJpegCodec.cs — [lens:silent-failures] wrong options type and ImageMetadata.IccProfile silently ignored by every encoder (ICC on export is the colour epic's, R32, per spec)
