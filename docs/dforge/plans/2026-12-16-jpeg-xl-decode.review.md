# JPEG XL decode Verify — reviewer findings (aa1269514..94096b38f)

Each ID is <part>-F<n>; G is the gate 7/8 reviewer. Severities are the reviewers'. Paths are under the repository
/root/repositories/darkraise-framework-imaging unless absolute.

## Part 01 (Bitstream, Container, Metadata/Jxl, CodecRegistry)

- P01-F1 [High] Codecs/JpegXl/Bitstream/JxlEntropyDecoder.cs:366: entropy-code histograms (per-cluster prefix tables up to 32,768 ints, `byte[alphabetSize]` up to 65,536, context map `new byte[contexts]`) are never charged to the decode budget; `JxlEntropyCode.Read` has no budget parameter. A VarDCT frame keeps one code per pass (`_codes[pass] = JxlEntropyCode.Read(reader, _numHistograms * BlockContext.NumAcContexts, long.MaxValue);`, VarDct/JxlVarDctFrame.cs:348, up to 11 passes) — estimated ~370 MB from a file of tens of KB outside MaxDecompressedBytes (D10 lists histograms as charged; serving's 64 MiB BufferBudget, owner choice 7). Evidence: `PrefixCodes[i] = sizes[i] > 1 ? ReadPrefixCode(reader, sizes[i]) : PrefixCode.Single(0);`
- P01-F2 [Low] JxlEntropyDecoder.cs:360: prefix-code alphabet size not checked against 1<<15 (libjxl DecodeANSCodes refuses `alphabet_sizes[c] > max_alphabet_size`). Evidence: `sizes[i] = ReadVarLenUint16(reader) + 1;`
- P01-F3 [Low] JxlEntropyDecoder.cs:1227: refuses initial ANS state < 2^16; libjxl does not check it (only CheckANSFinalState). Evidence: `_state = reader.ReadBits(32); if (_state < 1u << 16) { throw new MalformedFileException(...`
- P01-F4 [Low] Bitstream/JxlHeader.cs:159: CheckPreamble bounds command size by encodedSize; libjxl bounds by min(0x400, enc_size) decoded so far and refuses output size > 1<<28. Evidence: `if (commandSize > uint.MaxValue || (ulong)pos + commandSize > encodedSize || outputSize + 65536 < encodedSize)`
- P01-F5 [Low] Bitstream/JxlHeader.cs:131: ICC stream loop (up to MaxMetadataBytes symbols) has no cancellation; `JxlHeader.Read` takes no token (D11: per 65,536 symbols of a global stream). Evidence: `encoded[i] = (byte)decoder.ReadHybridUint(JxlIccPredictor.Context(i, b1, b2));` in `for (long i = 0; i < size; i++)`.
- P01-F6 [Low] Container/JxlCodestream.cs:47: `ftyp` rules of libjxl decode.cc (second box must be ftyp, size >= 12, brand "jxl ") not enforced although the doc says boxes are refused "as libjxl's decoder refuses them". Evidence: only `jxlc`/`jxlp` examined after `JxlBoxes.Walk`.

## Part 02 (codec surface, Color, Simd)

- P02-F1 [Medium] JpegXl/JpegXlCodec.cs:187: `DecodeFrames` ignores `DecodeRequest.Frame` (always from frame 0, numbered from 0), unlike IImageCodec's contract and GIF/WebP/PNG/AVIF (`if (index >= request.Frame)`). No test calls DecodeFrames with a non-zero frame. Evidence: no `request.Frame` / `CheckFrame` in DecodeFrames; `int index = 0;` at line 436.
- P02-F2 [Medium] Color/JxlIccProfiles.cs:60,72,95 + JpegXlCodec.cs:632: a non-ICC colour encoding whose profile cannot be built (bad white point, y=0, singular primaries) gets no profile and still decodes; libjxl fails the header (`ColorEncoding::VisitFields` → `CreateICC()` → JXL_FAILURE). Evidence: `if (!CieXyzFromWhiteCieXy(wx, wy, out float[] wtpt) || !CreateXyzTag(wtpt, tags)) return null;` and `IccProfile = Header.Icc ?? JxlIccProfiles.Create(Image.ColorEncoding),`
- P02-F3 [Low] JpegXlCodec.cs:658: frame delay overflows (duration up to 2^32-1 × denominator up to 1024 × 10^7 wraps through `(long)` cast; can be negative). Evidence: `TimeSpan.FromTicks((long)((Int128)duration * header.TpsDenominator * TimeSpan.TicksPerSecond / Math.Max(header.TpsNumerator, 1u)))`
- P02-F4 [Low] JpegXlCodec.cs:266: two `jbrd` boxes: rebuilt from the first; libjxl refuses ("multiple JPEG reconstruction boxes not supported", decode.cc:1844). Evidence: `var box = file.Codestream.Boxes.First(candidate => candidate.Type == JxlBoxes.Jbrd);`
- P02-F5 [Low] JpegXlCodec.cs:557: a damaged Exif box fails Identify/Decode/DecodeFrames/DecodePreview; libjxl decodes pixels without reading unrequested boxes; no Owner choice line. Evidence: `throw new MalformedFileException($"The JPEG XL Exif box at {offset} puts its TIFF header past its end.");`
- P02-F6 [Low] JpegXlCodec.cs:268, 517: box payload allocated as one array after a charge whose default cap (2,147,483,648) exceeds Array.MaxLength → OutOfMemoryException, not FileFormatException. Evidence: `budget.Charge(box.PayloadSize, "jbrd box"); byte[] payload = new byte[box.PayloadSize];` (same as G-F6)

## Part 03 (Frames: decoder, header, dimensions, TOC, scan, budget, blending, loop filter)

- P03-F1 [High] Frames/JxlFrameHeader.cs:247: a frame with UseDcFrame gets an empty extra-channel upsampling array (libjxl defaults one factor of 1 per extra channel); `JxlModularFrame.DecodeGlobalInfo` (`int upsampling = _header.ExtraChannelUpsampling[ec];`) and JxlFrameDecoder.cs:232 index it → IndexOutOfRangeException (CodecFaultException) on every image with alpha/extra channel and an LF frame. Reproduced: `cjxl rgba.png lf.jxl -d 1 --progressive_dc=1` (djxl decodes it) fails; without alpha decodes. Scratch: /var/tmp/claude/claude-0/s/332115739764/scratchpad/dcf. Evidence: `int[] extraUpsampling = new int[usesDcFrame ? 0 : extraChannels];`
- P03-F2 [Medium] Frames/JxlFrameDecoder.cs:614-619: "not built yet" refusals remain for LF frames of non-XYB images and modular YCbCr frames, unlogged (phase 3 Log says each refusal is "lifted by its phase"). Reproduced: `cjxl rgb.png nx1.jxl -d 1 --progressive_dc=1 --disable_perceptual_optimizations` → `UnsupportedFormatException: JPEG XL LF frames of non-XYB images are not available yet.` Evidence: `: header.FrameType == JxlFrameType.Dc && header.ColorTransform != JxlColorTransform.Xyb ? "LF frames of non-XYB images"`
- P03-F3 [Low] Frames/JxlFrameScan.cs:44-47: preview read before the counting loop, not counted against MaxFrames (D7/README: every frame counts). Evidence: `preview = ReadFrame(codestream, codec, offset, isPreview: true, limits);` before `if (frames.Count >= limits.MaxFrames)`. (same as G-F8)
- P03-F4 [High, adjacent] gray VarDCT without XYB/YCbCr decodes far from djxl: `cjxl l.png gl.jxl -d 1 --disable_perceptual_optimizations` → gray up to 119 off on 54,807 of 60,000 pixels; gray+alpha alpha up to 240 off. RGB with same flags matches within 1. Partial cause: JxlFrameDecoder.Decode cuts a gray image to one plane only after YCbCr (313-319) or after from-linear; a gray frame with no colour transform returns three planes; JxlImageOutput.Sources returns `[.. frame.Color, frame.Extra[ec]]`, so gray+alpha takes colour plane 1 as alpha. Root cause of the wrong gray values not located. (related to P04-F1, P04-F2)

## Part 04 (Splines, Patches, Noise, Render)

- P04-F1 [High] Render/JxlBlendingStage.cs:70: blending indexes the background slot's colour planes by the current frame's colour count, without the one-plane fallback JxlPatches.cs:258 uses (`reference.Color[Math.Min(c, reference.Color.Length - 1)]`); a gray non-XYB image can hold a one-plane slot (modular frame) and a three-plane frame (VarDCT, no colour transform) → IndexOutOfRangeException. Evidence: `outColor[c] = Background(colorBackground, colorBackground?.Color[c], imageWidth, imageHeight, budget);`
- P04-F2 [Medium] Render/JxlImageOutput.cs:263: output writes every colour plane even for a Gray format; the three-plane gray frame produces 3–4 channel rows under a 1–2 channel header (libjxl stage_write.cc `num_color_(main_.num_channels_ < 3 ? 1 : 3)`). Evidence: `return [.. frame.Color, frame.Extra[ec]];` and `return frame.Color;` with `int channels = sources.Length;` (line 159).
- P04-F3 [Low] Frames/JxlSplines.cs:451: point bound's 1% margin too small near 2^22 coordinates (float step 0.5) — valid splines refused. Emulation: `python3 -I /var/tmp/claude/claude-0/s/332115739764/scratchpad/sim/sp.py` → `4194304 (3000, 4000) points 6001 bound 5083 refused`. Evidence: `if (output.Count >= bound - 1)`
- P04-F4 [Medium] Frames/JxlSplines.cs:281: segment index charged 16 B/entry but the List's doubling growth, `_segmentIndices` copy (line 163) and `_segmentYStart` uncharged; `SegmentsFromPoints` and `segmentsByY.Sort()` (line 162) have no cancellation (one check per spline); estimated ~6×10^7 entries for a large-sigma spline on 1 MP. Evidence: `budget.Charge((Math.Max(0, y1 - y0) * 16) + 40, "spline segments");` then `segmentsByY.Add((y, _segments.Count));` and `segmentsByY.Sort();`
- P04-F5 [Low] Frames/JxlPatches.cs:117: positions charged 16 B but `Position(long X, long Y, int RefIndex)` is 24; `_refPositions` uncharged; lists grow by doubling. Evidence: `budget.Charge(idCount * (16 + (12L * patches._blendingsStride)), "patch dictionary");`
- P04-F6 [Low] Render/JxlSpotStage.cs:198: one cancellation check per colour channel over a whole plane (D11: per band of 256 rows). Evidence: `JxlCheckpoints.Check(JxlCheckpoint.Spot, c, cancellationToken);` outside `for (int x = 0; x < p.Length; x++)`.

## Part 05 (Modular)

- P05-F1 [High] Modular/JxlModularDecoder.cs:362: gradient property (top+left−topleft) truncated to 32 bits; libjxl's decoder (encoding.cc 280-299) and encoder (enc_encoding.cc 416-433), for trees that fit the ±8192 lookup (cjxl -e 2 kGradientFixedDC), compute it in 64 bits and clamp: `std::max<pixel_type_w>(-kPropRangeFast, top + left - topleft)`. Lossless float32 with gradients beyond int32 picks another context → wrong samples. Inferred, no file built. Evidence: `properties[9] = (int)(left + n - nw);`
- P05-F2 [Medium] Modular/JxlModularDecoder.cs:326: per-row reference-property buffer uncharged; palette channel up to 137,727 wide × 240 × 4 ≈ 132 MB from a few hundred bytes. Evidence: `int[] references = new int[referenceCount * width];`
- P05-F3 [Low] Modular/JxlMaTree.cs:86: tree-reading loop has no cancellation; Read takes no token (D11). Evidence: `while (toDecode > 0)`.
- P05-F4 [Low] Modular/JxlModularFrame.cs:317: whole-plane int→float conversion with no cancellation in XybToFloat path (D11 per 256-row band). Evidence: `plane[i] = samples[i] * single;` in `for (int i = 0; i < count; i++)`.
- P05-F5 [Low] Modular/JxlSqueeze.cs:13: comment claims libjxl's vector FastUnsqueeze gives the scalar results; false for differences beyond 32 bits (wrapping lanes). Evidence: `libjxl's vector track (FastUnsqueeze) gives the scalar track's results; only the scalar one is ported.`

## Part 06 (VarDCT decoding)

- P06-F1 [Medium] VarDct/JxlVarDctFrame.cs:293: overlapping varblocks overwrite earlier ones; libjxl refuses "Invalid AC strategy: block overlap". Evidence: `Strategy[(by * XBlocks) + bx] = (byte)((raw << 1) | (by == y && bx == x ? 1 : 0));` with only the origin checked (`if (Strategy[(y * XBlocks) + x] != JxlAcStrategy.Invalid) continue;`).
- P06-F2 [Medium] VarDct/JxlGroupDecoder.cs:210: chroma block context reads the quant field at the full-resolution position; libjxl LoadBlock passes the subsampled bx (`qf_row[bx]`, dec_group.cc:477). Subsampled YCbCr VarDCT with varying quant field and qf thresholds decodes wrong. Evidence: `int blockCtx = blockContext.Context(frame.QuantDc[row + bx], frame.QuantField[row + bx], ord, c);`
- P06-F3 [Low] VarDct/JxlVarDctFrame.cs:66: LF frame checked by total sample count, not width; a cropped frame with UseDcFrame of equal count but different width reads DC with the wrong stride. Evidence: `if (dcFrame is not null && dcFrame.Any(plane => plane.Length != blocks))`
- P06-F4 [Low] VarDct/JxlVarDctFrame.cs:346: AC histogram context map, coefficient orders (up to 394,000 ints per pass) and raw quant tables (line 439) uncharged. Evidence: `_orders[pass] = new int[JxlCoeffOrder.Size(UsedAcs)];` (overlaps P01-F1)
- P06-F5 [Low] VarDct/JxlCoeffOrder.cs:142: no cancellation while reading permutations (~1.2M symbols per pass) or the AC context map. Evidence: `int[] permutation = JxlPermutation.Read(decoder!, llf, size);` with no `JxlCheckpoints.Check` in Decode.

## Part 07 (VarDCT transforms)

No findings.

## Part 08 (JPEG reconstruction)

- P08-F1 [Medium] Jpeg/JxlJpegDataReader.cs:47: one cancellation check before inflating; none inside the segment loops; `JxlJpegData.Read` takes no token (~16,384 segments × 64 KiB ≈ 1–2 GiB under the default cap). Evidence: `JxlCheckpoints.Check(JxlCheckpoint.JpegData, 0, cancellationToken);` then `for (int i = 0; i < data.InterMarkerSizes.Length; i++) { var bytes = new byte[data.InterMarkerSizes[i]]; stream.Read(bytes); ...` (same as G-F1)
- P08-F2 [Medium] JpegXlCodec.cs:285: ICC segments filled from `file.Header.Icc ?? []`; libjxl uses `color_encoding.ICC()`, which for an enumerated encoding is the CreateICC profile — a jbrd with ICC segments over an enumerated encoding is refused here, rebuilt by libjxl. Phase 11 Log line states the opposite. Evidence: `jpeg.SetFromIcc(file.Header.Icc ?? []);` vs line 632 `Header.Icc ?? JxlIccProfiles.Create(Image.ColorEncoding)`.
- P08-F3 [Low] Jpeg/JxlJpegData.cs:470: padding bits / reset points / zero runs allocated after a bits-left check only, never charged (up to 16× expansion). Evidence: `CheckEnoughBits(reader, bits); data.PaddingBits = new byte[bits];`
- P08-F4 [Low] Jpeg/JxlJpegWriter.cs:1029: Huffman codes stored as ushort (libjxl int); oversubscribed tables the reader accepts lose high bits. Evidence: `Code[symbol] = (ushort)codes[p];`

## Part 09 (AOT checks, Imaging.Testing, fuzz targets and their tests, guards)

- P09-F1 [Medium] tests/Darkraise.Tests/Aot/SimdGuardTests.cs:69: SIMD guard inventory only sees methods naming Vector128/256 directly; JPEG XL kernels use JxlLane128/256 structs, which are allowlisted, so deleting a `simd Jxl*` check or adding a kernel without one stays green. Evidence: `rg -c 'Vector(128|256)' src/Darkraise/Imaging/Codecs/JpegXl/` → only Simd/JxlLanes.cs; allowlist `.SelectMany(m => new[] { $"JxlLane128.{m}", $"JxlLane256.{m}" })`.
- P09-F2 [Medium] tests/Darkraise.Tests/Imaging/Fuzzing/JxlJbrdTargetTests.cs:115: `A_damaged_stored_part_fails_only_as_expected` flips bytes ^1..^57, but the last box of `jbrd-com-tail-jbrU.jxl` is the 837-byte `jxlp`, so the jbrU box is never damaged. Evidence: `damaged[^cut] ^= 0x5A;`; boxes `[(JXL ,0,12),(ftyp,12,20),(jxlp,32,17),(jbrU,49,586),(jxlp,635,837)]`.
- P09-F3 [Medium] tests/Darkraise.Imaging.Testing/Fuzzing/JxlDecodeTarget.cs:144: oracle checks only BeginFrame counts, not that each frame got Begin, full extent and every row (PNM/BMP/TGA/QOI/ICO targets do); `DecodePreview` returning true without Begin passes (`&& previewSink.Header is { } header`, line 190). Evidence: `frames.ThrowIfCountDiffers(frameCount);`
- P09-F4 [Low] tests/Darkraise.Imaging.Testing/Fuzzing/MetadataReadTarget.cs:33: hashed sources of metadata-read, metadata-rewrite, jxl-header, xmp omit Codecs/JpegXl/Color/JxlColorEncoding.cs, reached through JxlImageMetadata.Read. Evidence: Sources() lists only `.../JpegXl/Bitstream` and `.../JpegXl/Container`.
- P09-F5 [Low] tests/Darkraise.AotTests/Modules/JpegXlChecks.cs:105: `FrameDelays.All(...)` passes on an empty or short list. Evidence: `animation.FrameDelays.All(delay => delay == TimeSpan.FromMilliseconds(100)),`
- P09-F6 [Low] tests/Darkraise.AotTests/Modules/JpegXlChecks.cs:200: AOT VarDCT and LF-frame checks compare three channel sums within ±64; transposes, swaps and mirrors pass. Evidence: `bool near = Enumerable.Range(0, 3).All(c => Math.Abs(sums[c] - expected[c]) <= VarDctSumTolerance);`

## Part 10 (JPEG XL codec tests)

- P10-F1 [Medium] tests/Darkraise.Tests/Imaging/Codecs/JpegXl/JxlConformance.cs:46: runner requires delivered profile == reference.icc byte for byte when libjxl 0.11.2 wrote it, including the 12 PQ/HLG commit rows whose curves come from Math.Pow/Log/Exp; D6 allows 1 unit for those; JxlIccProfilesTests skips byte equality for PQ/HLG. Fails on a runtime whose libm differs (Windows/macOS). Evidence: `if (JxlProfileComparison.WrittenByLibjxl0112(icc.Data!))` / `Assert.Equal(icc.Data, delivered);`
- P10-F2 [Medium] JxlIdentifyTests.cs:50: A3's loop count never checked; cases.json records no loop value. Evidence: `rg -n 'LoopCount|num_loops|loop' tests/Darkraise.Tests/Imaging/Codecs/JpegXl/` finds only a comment.
- P10-F3 [Medium] JxlConformance.cs:85: A4/D4 straight vs premultiplied alpha: no test checks the delivered AlphaMode. Evidence: only use `private static bool Fourth(PixelFormat format) => format.AlphaMode != AlphaMode.None || ...`
- P10-F4 [Medium] JxlCancellationTests.cs:18-58: A7's "each loop of D11": PatchRead, PatchDraw, SplineRead, SplinePoint checkpoints never targeted (Log calls it a build decision, not an Owner choice); no checkpoint for the global-stream symbol loop. Evidence: site list ends `{ nameof(JxlCheckpoint.SplineRow), "animation_spline", "frames" },`
- P10-F5 [Medium] JxlLimitsTests.cs:11-12,17-37: A7's "each cap of D10 refuses an input one past it": preview and crop size caps never decide a row; MA tree node, spline point/area and patch-count limits have no row. Evidence: rows `{ nameof(DecodeLimits.MaxWidth), "synth-mc-rgb8" }, … { nameof(DecodeLimits.MaxHeight), "synth-crop-empty-canvas" },`
- P10-F6 [Low] JxlCorpusFloorTests.cs:229-245: never pins lossless limit 0 nor the owner-ruled area limits; only area ≥ mode. Evidence: `Assert.Equal(limit.GetProperty("rms_error").GetDouble(), frame.GetProperty("rms_error").GetDouble());`
- P10-F7 [Low] JxlLimitsTests.cs:60-61: MaxDecompressedBytes assertion cannot fail for budgeted allocations (Allocate charges before AllocationHook reports). Evidence: `if (cap == nameof(DecodeLimits.MaxDecompressedBytes)) Assert.True(largest <= smallest - 1, …)`

## Part 11 (tools, workflows, docs)

- P11-F1 [Low] THIRD-PARTY-NOTICES.md:345: libjxl section names only three ported files; 62 files carry a libjxl origin header. Evidence: `rg -l '^// Origin:' src/Darkraise/Imaging/Codecs/JpegXl src/Darkraise/Imaging/Metadata/Jxl | wc -l` → 62.
- P11-F2 [Low] THIRD-PARTY-NOTICES.md:408: says suite pins are in source.json; URLs and SHA-256 are in jpeg-xl-full/cases.json.
- P11-F3 [Low] tests/assets/verification/conformance/README.md:1024: "about ten seconds once the tools are cached" — generate_corpus("jpeg-xl") downloads the 622 MB suite first (jxl_generate.py:937 `suite = suite_rows(work)`).
- P11-F4 [Low] conformance/README.md:1019: limits paragraph omits `areaLimits` (owner choices 2 and 4), which govern all 25 synthetic VarDCT rows.

## Gates 7 and 8 reviewer (gate 8 green; gate 7 red)

- G-F1 [Medium] = P08-F1 (jbrd segment loops without cancellation).
- G-F2 [Medium] tests/assets/verification/fuzz/jxl-decode/campaigns.jsonl:1: gate 7 needs a target "which gate 4 covered"; jxl-decode and jxl-jbrd have no campaign lines; existing jxl-header, metadata-read, metadata-rewrite, xmp, serving lines are voided by this change. (The plan sends gate 4 to CI.)
- G-F3 [Low] = P01-F5 (ICC stream without cancellation).
- G-F4 [Low] Frames/JxlSplines.cs:74: starting-point loop (up to 2^20) and control-point validation loop (~110-134) have no cancellation (D11: per 256 splines). Evidence: `for (long i = 0; i < numSplines; i++) { long x = decoder.ReadHybridUint(StartingPositionContext);`
- G-F5 [Low] Modular/JxlMaTree.cs:48: tree depth checked against libjxl's fixed HeightLimit 2048, not a caller-settable cap (MaxNestingDepth unread). No crash risk.
- G-F6 [Low] = P02-F6 (array larger than Array.MaxLength).
- G-F7 [Low] JpegXlCodec.cs:458: Read never checks MaxInputBytes; only CodecRegistry.cs:362 does; JPEG and DDS codecs check it themselves. Evidence: `rg -n MaxInputBytes src/Darkraise/Imaging/Codecs/JpegXl` finds nothing.
- G-F8 [Low] = P03-F3 (preview not counted in MaxFrames).

## Judge's rulings (dforge:judge-opus, 2026-12-18)

All 61 IDs confirmed, none refuted; duplicates merged (P03-F4 into P04-F2; G-F1 into P08-F1; G-F3 into P01-F5; G-F6
into P02-F6; G-F8 into P03-F3): 56 findings, Blocker 0, High 5, Medium 14, Low 37. Severity changes: P04-F2 up to
High (wrong pixels on stock cjxl gray output); P02-F2, P06-F1, P09-F2 down to Low; G-F2 Low (gate 4 is CI's). Every
other finding keeps its reviewer's severity.

- High: P01-F1, P03-F1, P04-F1, P04-F2 (with P03-F4), P05-F1.
- Medium: P02-F1, P03-F2, P04-F4, P05-F2, P06-F2, P08-F1, P08-F2, P09-F1, P09-F3, P10-F1, P10-F2, P10-F3, P10-F4,
  P10-F5.
- Notes: P03-F2's modular-YCbCr refusal is logged in phase 8 as a build decision, not an owner choice; P08-F2 is from
  the source (stock cjxl kept the embedded ICC in the judge's run), and the phase 11 Log line stating the opposite is
  wrong; P04-F1 is shown by reading, not run.

## Fixed in Verify

- `a44eede3e` P04-F2, P03-F4, P04-F1: gray frames cut to one plane; blending reads a one-plane slot.
- `d7fef9d80` P03-F1: LF-frame extra-channel upsampling defaults.
- `bcc6adf94` P05-F1: the gradient-only tree's clamped property.
- `df709f4d2` regression rows `synth-vardct-gray-plain`, `synth-vardct-gray-alpha-plain`, `synth-lf-frame-alpha`,
  `synth-float32-e2` (each fails before its fix; checked with the fixed sources set aside).
- `de47ca810` P01-F1 with P06-F4, P05-F2 and P01-F2: histograms, coefficient orders, raw quant tables and reference
  rows charged; prefix codes over 32,768 refused; serving's JPEG XL peak input remade at 408 a side.
- `7a7edd482` P02-F1: `DecodeFrames` from `DecodeRequest.Frame` (`JxlDeliveryTests`).
- `bd64c4763` P03-F2: LF frames of non-XYB images and modular YCbCr frames decode (rows `synth-lf-frame-plain`,
  `synth-modular-ycbcr`); subsampled modular YCbCr is owner choice 8.
- `871e28a7f` P06-F2: chroma AC contexts read the quant field at the channel's block (no file shows it).
- `3ab99b614` P08-F2: jbrd ICC segments from an enumerated encoding's profile (row `jbrd-icc-enumerated`).
- `32c588111` P04-F4: spline row index by counting sort, charged, `SplineSegment` checkpoint.
- `a9fa385bf` P08-F1 (with G-F1): token checked between jbrd segments and in the bundle's loops.
- `6fd6cf21f` P09-F1: the SIMD guard counts JPEG XL and AV1 lanes at their widths.
- `5c038be25` P09-F3: `jxl-decode`'s oracle holds frames and the preview to whole deliveries.
- `d616b936d` P10-F1: PQ and HLG profiles compared under D6 in the area runner.
- `7047ae3f1` P10-F3: the area runner checks each delivered frame's `AlphaMode`.
- `5173c187e` P10-F2: loop counts recorded and checked (row `synth-animation-loops`, its header rewritten to 3 loops).
- `ac66f6b16` P10-F4: `GlobalSymbols` checks in the MA tree and ICC stream; rows for the patch reading and drawing
  checks (`synth-patches-line`) and hand-built spline sections for the spline reading and point checks.
- `9de929375` P10-F5: MA tree size refusal is `ImageLimitExceededException`; one-past rows for MA tree nodes, spline
  control points and area, patch references (hand-built), the preview (`synth-preview-large`) and a crop past the
  canvas (`synth-crop-over-canvas`).

## Judge's confirmation of the fixes (dforge:judge-opus, 2026-12-18, `94096b38f..9de929375`)

15 FIXED, 4 PARTIAL, 0 NOT FIXED; new defects: 1 High, 3 Low.

- PARTIAL P01-F1: the charges are right, but no test fails if a call site drops its `charge:` (the VarDCT per-pass
  site `JxlVarDctFrame.cs:348-353` included); P10-F7 still holds.
- PARTIAL P03-F2: lifting the LF refusal opened the gray case (N1); the Log's "needed only its refusal lifted" is wrong
  for gray.
- PARTIAL P04-F4: the spline index charge is checked by reading only; `JxlHandBuilt.Splines` can now build a failing
  case.
- PARTIAL P05-F2: `references` charged and released, untested (a hand-built tree with reference properties, or a commit
  row under AllocationHook).
- N1 [High] `JxlFrameDecoder.cs:612-619`, `:287`, `JxlGroupDecoder.cs:243`: a non-XYB gray image with an LF frame
  saves one LF plane (`JxlModularFrame.ColorChannels`), and the group decoder reads `frame.Dc[c]` for c = 0..2:
  IndexOutOfRangeException where it was UnsupportedFormatException. libjxl copies channel 0 into three planes
  (`rgb_from_gray`, dec_modular.cc:548-563). Stock cjxl writes it: a PGM with `-d 1 --progressive_dc=1
  --disable_perceptual_optimizations`. The comment at `JxlFrameDecoder.cs:26` ("as their three planes") is wrong for it.
- N2 [Low] histogram charges are never released (`JxlEntropyDecoder.cs:340,368,381`, `JxlVarDctFrame.cs:352`,
  `JxlMaTree.cs:71,87`): per-frame AC codes and per-group trees pile up, so a long valid animation can be refused under
  serving's 64 MiB.
- N3 [Low] three entropy codes still uncharged (`JxlPermutation.cs:18`, `JxlCoeffOrder.cs:91`, `JxlHeader.cs:118`): up
  to about 6.7 MB for the ICC stream's 41 clusters.
- N4 [Low] the `GlobalSymbols` row uses nightly `cmyk_layers` (skipped on push); the MA-tree site has no row
  (`JxlHandBuilt.MaTree` could build one past 65,536 nodes).
- Lows fixed along the way: P01-F2, P01-F5 (with G-F3), P05-F3, P06-F4; the other 33 stay open.
