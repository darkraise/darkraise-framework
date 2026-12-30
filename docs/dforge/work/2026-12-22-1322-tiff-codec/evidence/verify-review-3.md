# Verify review, part 3 of 6: encoder, CCITT decoder and serving tables (dforge:judge-opus)

Diff: `9157dfb4a..d7f2ff3` of TiffEncoder, TiffMetadataWriter, TiffCompression, TiffEncoderOptions, `src/Darkraise/IO/Compression`, the serving tables, `serving-memory.json` and the Win32UI files.

No findings. Nothing shown with a quote or a failing command is a defect in the encoder, the CCITT decoder or the serving tables.

What was checked:
- Fax tables (D8, mkg3states): the Main, White and Black tables built from the code lists in `CcittFaxTables.cs` and compared with libtiff 4.7.1's `tif_fax3sm.c`: equal entry for entry (128, 4,096 and 8,192 entries).
- Fax decoder (D8, `tif_fax3.h` and `tif_fax3.c`): `CcittFaxDecoder.cs` compared with libtiff macro by macro (bit reading, run storage, end-of-line sync and cleanup, the 1D and 2D line expanders, line fill) and the four line decoders (Modified Huffman, Group 3 1D and 2D, Group 4).
  - The run arrays are libtiff's size plus one slot each. Every read of the line above is bounds-checked. libtiff's one undefined case, a read before the start of the line above, stops the segment as damage, as the Log records.
  - Each line consumes bits, so the work per line is bounded.
  - Group 3 without end-of-line codes restarts from the segment's start and keeps the output line, as libtiff does. `Restart` resets what libtiff's `Fax3PreDecode` resets and keeps the "no end-of-line codes" mode and the run arrays.
  - Recovery matches D8: a damaged line is completed, lines after a premature end are zero, an uncompressed-mode code ends its line. The internal interface is the one the plan names.
  - Where it meets `TiffSegments.cs`: one decoder per page, fax requires one sample per pixel (so planes never share it), and the segment's pooled buffer is not read between `Release` and the next `Restart`.
- Encoder (D12):
  - The ten formats all have straight alpha, so writing ExtraSamples 2 is right; BGR is stored as RGB.
  - Strips hold `max(1, 262144 / rowBytes)` rows. LZW and Deflate get predictor 2; PackBits packs each row alone with valid packet headers.
  - Orientation tag 274 is written when it is not 1. Resolution comes from the EXIF block, else 96 dpi.
  - The 4 GiB refusal throws `ArgumentException` before any byte is written.
  - The worst-case buffer sizes hold: PackBits (each literal's header is paid for by the run before it), LZW (12-bit codes, a Clear every 3,836 codes) and Deflate (about an eighth over the input).
  - The writer sorts tags, and no metadata tag can collide with one the encoder sets.
- Metadata write (D13):
  - The IFD0 allowlist's tag numbers are correct. The pointer tags and the maker note are left out. The values carried total at most the block's length.
  - The writer handles block byte order as `TiffMetadataEmbedder` does, except for the BigTIFF types, which the Log records.
  - Duplicate tags cannot raise `ArgumentException`, so metadata cannot fail an encode.
- Windows: `WicTiffCodec` throws `ArgumentException` for PackBits before encoding; `Tiff_PackBitsIsRefused` covers it.
- Serving (D18): the decoder row is 53,248 fixed bytes, a row multiple of 381 and divisor 1. The four encoder rows are 8.75/8.5, 9.75/8.5, 13.5/11.75 and 10/8.5. All match the Log and `serving-memory.json`. The row for codecs nobody measured is unchanged (65,536, 910, 1).

Count: 0 Blocker, 0 High, 0 Medium, 0 Low. Every asked item in the part confirmed. Not checked: whether the tests pass (nothing was run, as instructed), whether the Win32UI tests compare the two allowlists, and how `TiffCodec.cs` and the test files beyond the decoder's boundary behave, which are other parts.
