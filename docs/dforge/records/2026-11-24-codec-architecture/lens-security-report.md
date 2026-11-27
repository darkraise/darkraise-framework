## Verdict
findings: 0 Critical, 2 Important, 4 Minor

## Findings
- [Important] src/Darkraise/Imaging/Codecs/Png/PngCodec.cs:89 — [lens:security] sink Begin (full-image buffer) runs before any check that the IDAT bytes can fill the declared size; ~100-byte PNG declaring 16000x16000 RGB16 rents a 2 GB Bgra16 plane; plausibility check only on the interlaced path and after Begin; BMP RLE unbounded
- [Important] src/Darkraise/Imaging/Codecs/Png/PngChunkReader.cs:211 — [lens:security] CrcMatches rents the whole chunk payload (1.5 GB IDAT → 1.5 GB array, breaks A5's 8 MiB single-buffer bound); kept chunks allocated before length validation (IHDR 13, PLTE ≤768), duplicates too; CheckImage only after the whole-file CRC walk
- [Minor] src/Darkraise/Imaging/Codecs/Png/PngChunkReader.cs:86 — [lens:security] chunk walk takes no token and has no chunk-count cap (millions of empty IDATs)
- [Minor] src/Darkraise/Imaging/Codecs/Bmp/BmpCodec.cs:330 — [lens:security] RLE path rents the whole pixel-data range as one buffer; comment says never buffered whole
- [Minor] src/Darkraise/Imaging/Pixels/PixelBuffer.cs:90 — [lens:security] pooled buffer not cleared; a region decode through BufferSink leaves stale rows of earlier images
- [Minor] src/Darkraise/Imaging/Formats/Export/ExportService.cs:184 — [lens:security] preset Format and Options picked independently; gif + 16-bit PngOptions surfaces as CodecFaultException
