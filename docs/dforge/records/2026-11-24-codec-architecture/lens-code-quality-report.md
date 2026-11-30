## Verdict
findings: 0 Critical, 0 Important, 10 Minor

## Findings
- [Minor] src/Darkraise/Imaging/Formats/Export/ExportService.cs:183 — [lens:type-design] Format and Options may disagree; engine trusts Format alone
- [Minor] src/Darkraise.Imaging.Editor/README.md:344 — [lens:docs-comments] README omits IOException and OutOfMemoryException from the unwrapped set
- [Minor] src/Darkraise.Win32UI/Imaging/Wic/WicMetadata.cs:96 — [lens:docs-comments] HasAnyBlocks has no caller and describes the deleted carrier; DfpWriter carrier comment stale
- [Minor] src/Darkraise.Win32UI/Imaging/Wic/WicDecoder.cs:14 — [lens:docs-comments] header comment names deleted IRasterSink
- [Minor] src/Darkraise/IO/ByteSource.cs:155 — [lens:lang-csharp] SeekableStreamSource.ReadAt seeks before the empty-read return; past-end offset can throw
- [Minor] src/Darkraise/Imaging/Codecs/CodecRegistry.cs:27 — [lens:type-design] Codecs returns the internal array; castable and mutable
- [Minor] src/Darkraise/Imaging/Codecs/Png/PngChunkReader.cs:211 — [lens:lang-csharp] CrcMatches rents whole chunk; kept chunks allocated before length checks (dup of security)
- [Minor] src/Darkraise/Imaging/Codecs/Gif/GifCodec.cs:55 — [lens:lang-csharp] encode checks the token once per frame, not per band
- [Minor] src/Darkraise/Imaging/Codecs/CodecRegistryBuilder.cs:22 — [lens:type-design] Add does not enforce SniffLength ≤ 4096
- [Minor] src/Darkraise/IO/ByteSource.cs:101 — [lens:lang-csharp] FileSource leaks the handle when GetLength throws
