# Verify review, part 2 of 6: segments and samples (dforge:judge-opus)

Diff: `9157dfb4a..d7f2ff3` of TiffSegments, TiffSampleRows, TiffPredictor, TiffJpegStream and TiffYCbCr.

F1 [Medium] src/Darkraise/Imaging/Codecs/Tiff/TiffJpegStream.cs:185: `CopySegment` stops removing APPn segments at the first fill byte, or at the first stray byte between markers. Everything after that point is copied as stored, so an APP0 JFIF or an APP14 Adobe segment there reaches the JPEG decoder. That breaks D9's rule that every APPn is removed so the photometric tag sets the colour space. — Who it hits: anyone decoding a TIFF whose photometric is RGB, or a separated CMYK page, when a strip or tile holds a stream like `FF D8 FF FF E0 … JFIF` (fill bytes before a marker are legal JPEG) or has stray bytes before its APP segments. The decoder skips fill bytes (JpegMarkerReader.cs:338) and lets JFIF win over the inserted APP14 (JpegColorSpaceRules.cs:38). So RGB samples are run through a YCbCr-to-RGB conversion, and an APP14 with transform 2 turns stored CMYK into a YCCK conversion. libtiff sets the colour space itself (`jpeg_color_space = JCS_UNKNOWN`, tif_jpeg.c:1398) and returns the stored samples. — evidence: `while (at + 1 < segment.Length && segment[at] == 0xFF && segment[at + 1] != 0xFF && segment[at + 1] != 0)` (line 185) followed by `output.AddRange(segment[at..]);` (line 202). For `FF D8 FF FF E0 00 10 'JFIF'…` the loop ends at once because `segment[3] == 0xFF`, and the APP0 is copied. The tables path, `NextMarker` at lines 207-222, does skip fill bytes, so only the segment path has this gap.

Checked and found consistent with libtiff 4.7.1 and the plan:
- YCbCr (D3): `TiffYCbCr` matches tif_color.c line by line: `FIX`, `Code2V`, `CLAMP` and `CLAMPw`, the table formulas, the `initYCbCrConversion` checks, and the ReferenceBlackWhite range that keeps `Code2V`'s integer step from overflowing.
- Predictors (D7): horizontal for 8, 16 and 32 bits, with the byte swap before it on big-endian files; the floating-point predictor (`fpAcc`) and its little-endian output; no swap after predictor 3.
- LZW (D6): the old-style variant is decided once a page. After the first segment's `PreDecode` sets `dec_decode`, libtiff never switches again, so the code's comment is correct.
- JPEG frame checks (D9): match tif_jpeg.c lines 1230-1268.
- JPEG store hold: `WholeSegmentStore` repeats `JpegCoefficientStore.WholeImage` and `JpegSampleStore.Create` exactly.
- Budget and sizes (D14): `TiffBudget` acquires and releases on every path. All size products are bounded by the page charge, which is computed in 128-bit arithmetic before any array is allocated.
- Sample mapping (D3): the scaling formula, the half-float and 24-bit float conversions (subnormals included), and the palette rule (libtiff's `checkcmap`).

1 Medium, no Blocker, High or Low; every asked item in the part was confirmed except D9's APPn removal (F1). Checked libtiff's byte-count repair (`ByteCountLooksBad`) only as far as the plan's Owner choice 2, not against libtiff's strip chopping; did not check that `TiffLab` and the inverted half-float values match the reference tool bit for bit; nothing was run.
