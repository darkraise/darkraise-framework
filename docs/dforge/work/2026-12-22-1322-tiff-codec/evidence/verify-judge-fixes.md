# Verify review: the judge's check of the fixes (dforge:judge-opus)

Over `d7f2ff3..fff9dcb` (`fixes.diff`), with the red, green, mutation and take-simulation logs as run evidence. The judge edited, built and ran nothing.

| Fix | Ruling | Evidence |
|---|---|---|
| e11da88 (R2-F1) | Confirmed, with one new Low defect | `CopySegment` now finds each marker through `NextMarker`, which skips fill bytes and stray bytes, and it drops every APPn until SOS or EOI. Bytes outside markers are kept as stored. The new theory covers a fill `FF` and a stray `00` in front of a JFIF APP0 (`jpeg-rgb`) and an Adobe APP14 with transform 2 (`jpeg-cmyk`). It compares the format and samples with the unprefixed file, and the red run shows all four rows failing before the fix. |
| 6846dec (R4-F1) | Confirmed | A 1040x1040 gray JPEG tile on a 16x16 page is 1,081,600 pixels, over the 1,048,576 cap. The test expects "a JPEG strip or tile is limited to 1048576 pixels" and checks that no request reached 1 MiB first. The mutant (cap set to `long.MaxValue`) fails with "No exception was thrown", so no other check catches this tile. |
| b2c84e8 (G1) | Confirmed | `IdentifyBudget` and `BufferBudget` are now 1,048,584 bytes, exactly two arrays of 131,073 entries of 4 bytes, the most the widest 2D line asks for; the remark is corrected. Selector codings 2 and 3 are `Group3TwoDimensional` and `Group4` (CcittFaxDecoder.cs enum), so the new theory tests both 2D codings at width 65,535. The committed repro's SHA-256 is `d13505878f11…abf00`, matching verify-gates.md. |
| fff9dcb (R5-F1) | Confirmed | Before any campaign (both `campaigns.jsonl` files are 0 bytes today) the corpus pins still hold. Once a ledger line exists, the tests check only that the corpus has units; `FuzzReplayTests` replays `corpus` and `repros` either way. The ccitt-fax seed pin always holds, as the note asked. The a25 acceptance test checks only the workflow's seed lines, not corpus contents, so nothing else breaks. The take simulation passed both ways. |

New defect, Low (F-new-1): `TiffJpegStream.CopySegment` (e11da88) can create a marker that was not in the stream. The bytes kept in front of a marker include its fill `FF` bytes; when that marker is an APPn and is dropped, the kept `FF` ends up next to whatever follows the APPn. `FF D8 FF FF E0 <APP0> D9 FF DB …` becomes `FF D8 … FF D9 FF DB …`, which ends the stream with an EOI before any scan; a stray `C0` in the same place would make a false frame header. libjpeg skips the stray `D9` with a warning and decodes the image. It happens only when a fill byte comes before an APPn and stray bytes come after it. Fix: drop the `FF` bytes from a kept gap (libjpeg ignores fill bytes) or drop the gap in front of a removed APPn; a test row with that sequence would fail today.

Weaker tests, Low:
- F-new-2 (6846dec): the test sets `MaxPixels = 1 << 20`, the same as the floor, so it cannot catch a cap that uses only `MaxPixels` or only the 1,048,576 floor instead of the larger of the two. A second row with `MaxPixels` below the floor would tell them apart.
- F-new-3 (fff9dcb): after a take, `CcittFaxTargetTests.Seeds_and_corpus_pass` still requires `inputs.Length > 40`. A minimised corpus of fewer than 18 units (23 seeds plus 18 makes 41) would fail it. Unlikely for an hour-long campaign, and the simulated take passed.

Counts: 4 fixes confirmed, 0 not confirmed; new findings: 0 Blocker, 0 High, 0 Medium, 3 Low.
