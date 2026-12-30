# Panel findings, 2026-12-22 (reviewer dforge:judge-opus)

The plan has two High findings in the conformance setup and one in the JPEG design. The rest are Medium or Low.

F1 [High] [feasibility] Phase 1, "mark every case `pending` with the phase that clears it": a pending mark may only name a row of a register file. Phase 1's own check (`ConformanceManifest`) therefore fails on every marked case, and gate 3's workflow has no row to point at. The plan creates no register and does not change the check. — evidence: `PendingNamesARow` in `/root/repositories/darkraise-framework-imaging/tests/Darkraise.Imaging.Testing/ConformanceManifestCheck.cs:161-179` returns false unless `pending.StartsWith("docs/dforge/registers/")`, the text after `#` is all digits, and the file holds a line `| <row> |`. The failure text is "case … has bad pending …". The programme plan's D1 says "dforge 6 has no registers".

F2 [High] [design] D3, D9 and D16, JPEG with photometric YCbCr: three statements contradict each other.
- D16 decodes "every case from libtiff's strip and tile calls, then applies D3's mapping" at "Tolerance 0".
- D3 maps 8-bit YCbCr "through libtiff's integer tables … chroma replicated". D9 takes RGB from the existing JPEG decoder, which uses fancy (triangle) upsampling and libjpeg's own colour tables.
- By default libtiff hands back raw subsampled YCbCr, so the reference and the codec differ on every subsampled file (libtiff's `quad-jpeg.tif`, `quad-tile.jpg.tiff`).

What goes wrong: phase 5's check cannot pass, or the tool gets changed ad hoc. The plan must say the tool sets `JPEGCOLORMODE_RGB` for contiguous YCbCr. It must also say that compression 7 ignores YCbCrCoefficients and ReferenceBlackWhite, and what planar YCbCr JPEG does.
— evidence: `tif_jpeg.c:1385-1412` converts to `JCS_RGB` only when `jpegcolormode == JPEGCOLORMODE_RGB`. Otherwise it sets `JCS_UNKNOWN`, `raw_data_out = TRUE`, and `do_fancy_upsampling = FALSE` where `JPEG_LIB_VERSION >= 70`. `/root/repositories/darkraise-framework-imaging/src/Darkraise/Imaging/Codecs/Jpeg/JpegOutputStage.cs`: "upsampling as jinit_upsampler chooses it with fancy upsampling on".

F3 [High] [feasibility] D16, float and Lab cases inside `conformance/tiff`: `ConformanceTests` runs every row of every `manifest.json`, and its reader cannot read these references.
- `PamFile` accepts only RGB_ALPHA or CMYK at 65535, and RGB or GRAYSCALE at 255, so a Lab PAM throws.
- A float reference is recognised only by the `.f32` extension, so a `.pfm` goes to `PamFile` and throws.
- The throw happens before the decode and becomes `Fail`, even on a pending row.

What goes wrong: phase 3's and phase 5's checks fail, and so does the push run, with the two new test classes sitting beside the failing theory. If the rows move to a directory without `manifest.json`, gate 3 no longer reads them, and A9 is not proven for float and Lab. For Float32 the runner already has an exact `.f32` path, so only Float16 and Lab need new code.
— evidence: `ConformanceTests.Cases()`/`LoadManifests`; `/root/repositories/darkraise-framework-imaging/tests/Darkraise.Imaging.Testing/PamFile.cs` `Supported`; `ConformanceRunner.cs` `referencePath?.EndsWith(".f32")` and `catch (Exception ex) { return new ConformanceVerdict.Fail(…) }`.

F4 [Medium] [design] D9, "A frame larger than its segment is malformed; a smaller one fills the rest with zero samples … as libtiff does": libtiff accepts one oversize case on purpose. A last strip whose JPEG frame still has the full strip height is decoded with a warning. The plan refuses those real files, which libtiff opens. The zero fill is not libtiff's either: `JPEGDecode` stops at `image_height` and leaves the caller's buffer as it was. — evidence: `tif_jpeg.c` `JPEGPreDecode`: "Some files have a last strip, that should be truncated, but their JPEG codestream has still the maximum strip height. Warn about this … but we can safely recover from that."

F5 [Medium] [risk] D9 and D14, the JPEG frame size against the segment: the check has to happen before `JpegDecoder.Decode` is called, and the plan does not say so. For a progressive or multi-scan stream the decoder allocates the whole-image coefficient store from the frame header before it calls `sink.Begin`. A tiny strip whose SOF claims a huge frame can then request up to `MaxDecompressedBytes` (2 GiB by default) before the codec sees the size. That breaks D14's "Before the allocation each one sizes". Read the headers first with `JpegMarkerReader.ReadHeaders`. — evidence: `/root/repositories/darkraise-framework-imaging/src/Darkraise/Imaging/Codecs/Jpeg/JpegDecoder.cs`: `store = multiScan ? JpegCoefficientStore.WholeImage(frame, limits, Emit) …` comes before `Begin(headers, native, scale, sink)`.

F6 [Medium] [risk] D2 and D14, the directory walk: D14 lists no cap for directory entries or for the total parsed. `Identify` walks up to `MaxFrames` (10,000) directories. Each may declare 65,535 entries, and directories may overlap, because loop detection compares only start offsets. A file under about 1 MB can then make `Identify` parse billions of entry bytes. D14 charges only "compressed bytes". With `ToContainerLimits()` the reader's allocation total is 2 GiB. This is inference from the code; I did not build such a file. State an entry cap per directory and a cumulative cap (or charge the tables to `MaxInputBytes`), and use such a file as the fuzz worst case. — evidence: `TiffReader.ReadChain` (`seen.Add(offset)`); `ContainerLimits.MaxEntries = 65_535`; `/root/repositories/darkraise-framework-imaging/src/Darkraise/Imaging/Codecs/DecodeLimitsExtensions.cs`.

F7 [Medium] [risk] D6 and D14, tile size: a tile is capped by `MaxWidth`, `MaxHeight` and `MaxDecompressedBytes`, but not by `MaxPixels`. A 1x1 image that declares a 46,000x46,000 8-bit tile passes every listed cap and allocates about 2 GB from a file of a few hundred bytes. This holds even when the caller set `MaxPixels` to 1 million. — evidence: D14 "tile sides against `MaxWidth` and `MaxHeight` rounded up to 16"; D6 "tiled files hold one row of tiles"; `DecodeLimits` defaults of 65,535 and 2,147,483,648.

F8 [Medium] [design] D2, a damaged later directory: only a loop is handled. `TiffReader.ReadChain` throws when any next-IFD pointer lies past the file or inside the header. `Identify` walks the whole chain for `FrameCount`, so an intact first page becomes unreadable because of a bad trailing pointer. The WIC codec decodes only frame 0, so this looks like a regression on Windows. ICO already has the pattern: keep the frames read and add a warning. — evidence: `ReadIfd` "IFD at … lies inside the …-byte header" and "declares … bytes available" throw `MalformedFileException`, uncaught in `ReadChain`; `IconFile.cs`: "is kept, with ico.truncated".

F9 [Medium] [design] D2 and A1, regions on later pages: `CodecRegistry.DecodeRegion` checks the region against `Identify`'s size, and D2 fixes that to frame 0. On a file whose first page is the smaller one, a valid region of page 2 is refused with `ArgumentOutOfRangeException`. The plan changes only `CreateDefault` in that file, and a `TiffRegionTests` that calls the codec directly would not see it. — evidence: `/root/repositories/darkraise-framework-imaging/src/Darkraise/Imaging/Codecs/CodecRegistry.cs`: `ImageInfo info = Invoke(codec, () => codec.Identify(…)); … region.Right > info.Width || region.Bottom > info.Height`.

F10 [Medium] [design] D11, faults in metadata: D11 keeps two of `WicTiffCodec`'s rules and drops the third, that metadata never fails a decode. `TiffReader` throws on a bad Exif or GPS pointer or a value past the end of the file. `TiffIfdWriter` throws `ArgumentException` on a duplicate tag and on BigTIFF types 16 to 18; that is outside the three allowed failure types. A readable picture with a broken EXIF pointer would stop opening. — evidence: `WicTiffCodec.cs`: "Best-effort: a file the module cannot read has no blocks … because metadata never fails a WIC decode"; `TiffIfdBuilder.AddEntry` "is already added" and `AddBytes` "is not a classic TIFF type".

F11 [Medium] [feasibility] D11, "equal, entry by entry, to what `MetadataReader.Read(…).ToBlocks()` gives": the tools D11 names cannot give that result.
- The module takes IPTC from the Photoshop resources (tag 34377) when 33723 is absent; D11 reads only 33723.
- The module also shifts a maker note's internal offsets, or leaves the note out with a warning. That logic is in `ExifLayout`, in the metadata module D11 says is out of reach. A plain `TiffIfdWriter` copy leaves maker-note offsets pointing at wrong bytes.

What goes wrong: the test fails on such files, or the codec silently differs. Say which rules are copied and which are exceptions.
— evidence: `TiffContainer.AddBlocks` `else if (Block(…, ExifTags.PhotoshopResources, …)) collector.AddIrb`; `/root/repositories/darkraise-framework-imaging/src/Darkraise/Imaging/Metadata/Exif/ExifLayout.cs` `PlanNote` (`Shifted`, `LeftOut`).

F12 [Medium] [requirements] D3, palette: "by libtiff's rule (colour map over 257 …)" is not what libtiff's image reader does. It shifts right by 8. The two differ for any map entry that is not a multiple of 257; 256 gives 1 in libtiff and 0 here. Because the tool "applies D3's mapping", both sides would share the error and the conformance row would pass. — evidence: `tif_getimage.c:2942` `#define CVT(x) ((uint16_t)((x) >> 8))`. The division by 65535/255 is in `pal2rgb.c`, `tiff2bw.c` and `tiff2ps.c`.

F13 [Medium] [design] D8 and Interfaces, the "one line at a time" CCITT decoder: libtiff's recovery works per call, over the whole strip.
- When Group 3 data has no EOL, it sets `FAXMODE_NOEOL` and jumps to a label that reloads the input from the start of the strip. The output position is not reset.
- A premature end of data returns -1 after filling the current line.

A decoder that returns one line and never rewinds cannot equal that for a strip whose missing EOL is found after its first line. D8 and D10 also do not say what a truncated fax strip delivers, given that libtiff's call fails. A2's "damaged lines" depends on both.
— evidence: `tif_fax3.h` `SYNC_EOL`: `sp->b.mode |= FAXMODE_NOEOL; … goto retrywithouteol;`; `tif_fax3.c` `RETRY_WITHOUT_EOL_1D: CACHE_STATE(tif, sp);` and `EOF1Da: … return (-1);`.

F14 [Medium] [requirements] D18, "TIFF becomes a source and an output": only the decoder half is planned. `ServingEncoderTable` has no `tiff` row, so TIFF output is budgeted at `Unknown` (16, 16), which the code calls "a stated guess". D12 plus the "as ICO does" 4 GiB check means the whole file is held in memory, as in the formats that do have measured rows. The serving memory budget for TIFF output is therefore unproven. — evidence: `/root/repositories/darkraise-framework-imaging/src/Darkraise/Imaging/Serving/ServingEncoderTable.cs` `_ => Unknown` and "Every row is measured"; D18 names only `ServingDecoderTable` and `serving-memory.json`.

F15 [Medium] [verification] "What reading the code found" and phase 7, tests that pin no portable TIFF: the editor suite is missing from the list.
- `Formats_FollowTheRegistry` and `For_WithNoBackendAndNoEncoder_KeepsPngGifAndJpegLive_AndNamesWhatTheOthersNeed` build on `CodecRegistry.CreateDefault()` and assert that TIFF is unsupported.
- Phase 7 only builds the editor tests, so they first fail in Verify's hour-long `windows=true` dispatch.

— evidence: `/root/repositories/darkraise-framework-imaging/tests/Darkraise.Imaging.Editor.Tests/Dialogs/ExportAsViewModelTests.cs:540-541` (`[true, true, false, true, false]`, "TIFF export needs a codec that encodes tiff") and `:570-571`.

F16 [Low] [design] D8, "Uncompressed mode is refused, as libtiff refuses it": libtiff does not refuse it. It logs an error, ends the line and goes on, and the strip call can still succeed. Refusing may be the right choice, but it is a deviation from the reference. The corpus case must then be a `refuse` row that the tool does not derive from libtiff's result. — evidence: `tif_fax3.h:616` `extension(a0); goto eol2d;`; `Fax3Extension` only calls `TIFFErrorExtR`.

F17 [Low] [feasibility] D16, "under 15 MB" with "libtiff's `test/images` up to 2 megapixels": the stated selection already passes the limit before the generated matrix. PAM references are 16-bit RGBA, 8 bytes a pixel. I counted 16.0 MB of references and 1.5 MB of cases for `test/images` plus `depth/`. `tiff_with_subifd_chain.tif` alone takes 8.4 MB. The size rule or the limit has to change. — evidence: my count from the directory tags; `PamFile` `("RGB_ALPHA", 4, 65535)`.

F18 [Low] [design] D12, `TiffCompression.PackBits`: `WicTiffCodec` stays public and maps every unknown value to no compression. A host that asks it for PackBits silently gets an uncompressed file. `WicEncodeCodecTests.TiffCases` enumerates the whole enum, so it would run the new value and pass without noticing. Neither file is named in the plan. — evidence: `/root/repositories/darkraise-framework-imaging/src/Darkraise.Win32UI/Imaging/Wic/WicEncoder.cs:69-74` and `:109-115` `_ => Wic.TiffCompressionNone`; `WicEncodeCodecTests.cs` `Enum.GetValues<TiffCompression>()`.

F19 [Low] [design] D3 and D9, scaling and JPEG depth: "scaled to the full range" gives no rounding rule.
- The JPEG decoder widens a 12-bit sample by repeating its bits, which differs from rounded scaling. Sample 200 gives 3200 against 3201.
- D9 is silent on 12-bit JPEG, and on a JPEG precision that differs from BitsPerSample, which libtiff refuses ("Improper JPEG data precision").
- D10 says a strip that ends early fails, but the JPEG decoder pads a short stream and only warns.

Each needs one stated rule, because the tolerance is 0.
— evidence: `JpegOutputStage.cs` "widens each output sample to 16 bits by repeating its bit pattern"; `JpegDecoder.StartEntropyData` `input.PadWithEoi = true`.

F20 [Low] [design] D2 and D15, a refused first page hides the others: `Identify` always describes frame 0, and the registry calls `Identify` before any later frame. When page 1 uses a refused compression, no other page can be opened. — evidence: libtiff's sample `text.tif` has page 1 in compression 32809 and page 2 uncompressed; `CodecRegistry.RefusePastCount` runs `codec.Identify` for every `frame != 0`.

F21 [Low] [design] D3 to D5, CMYK with real alpha: D4 adds a fallback for Lab only. `PixelConverter` takes CMYK only without alpha, so a CMYK file with ExtraSamples 1 or 2 decodes natively. `DecodeToBuffer(Bgra8)`, the thumbnails and the editor then fail with `CodecUnavailableException`. — evidence: `/root/repositories/darkraise-framework-imaging/src/Darkraise/Imaging/Pixels/PixelConverter.cs` `IsSource`: `format.ColorModel == ColorModel.Cmyk && format.AlphaMode == AlphaMode.None`.

F22 [Low] [requirements] D3, 17 to 32-bit integers as `Float32`: the section says "the smallest format that holds them", but a 32-bit float holds 24 significant bits. 25 to 32-bit samples lose their low bits, while R5 asks for bit-exact where lossless and asked 3 names 1 to 32-bit integers. `SampleType` has no wider integer, so this is an honest limit, but the plan does not state it. The table also mentions WhiteIsZero only for 1 to 8 bits. — evidence: the D3 table; `SampleType` is UInt8, UInt16, Float16 or Float32.

F23 [Low] [feasibility] Phase 8, pinned lists the plan does not name:
- `CodecChecks.Registry` needs every default codec in its `Codecs` list, and fails from phase 3, when the codec joins the registry.
- `PngDecodeTargetTests.Ids` equals the exact list of fuzz targets, and `fuzz-harness.acceptance.cs` holds its own list.

Phase 8's filter shows them, so this costs time rather than correctness.
— evidence: `/root/repositories/darkraise-framework-imaging/tests/Darkraise.AotTests/Modules/CodecChecks.cs` `types.All(Codecs.Contains)`; `PngDecodeTargetTests.cs:216` `Assert.Equal(Ids, FuzzTargets.All.Select(t => t.Id))`.

F24 [Low] [feasibility] Phase 4, "about 75 KB to read (the decoder half of `tif_fax3.c`)": the sources add up to more than the 75 KB bound. `tif_fax3.h` is 43 KB, `t4.h` 13 KB, `mkg3states.c` 10 KB, and half of `tif_fax3.c` is about 31 KB. That is about 97 KB before the segment decoder, the notices and the header test. — evidence: `wc -c` on the unpacked 4.7.1.

Checked and held:
- `AddWindowsCodecs()` skips WIC TIFF without a code change.
- The old-LZW test of the first two bytes matches libtiff, and so do the predictor bit depths, except 64-bit, which the plan leaves out.
- APP14 with transform 0 or 1, and none for four components, gives the colour space D9 expects.
- `serving` is the only registered fuzz target whose source list the planned product changes touch, as long as `IO/Containers` and `LzwDecoder.cs` stay unedited.
- The `## Sessions` line has the accepted form.

Not checked, per lens:
- requirements: whether the 84 upstream files cover the D3 and D7 matrix; the licence statements in the picture archive.
- design: the numeric details of the Lab conversions; old-style JPEG (decision 1) beyond libtiff's file list.
- feasibility: no build or test was run; I did not check that `ZLibStream` accepts the trailing-data and old Deflate (32946) samples; reading sizes of phases other than 4.
- verification: the CI steps, seed lines and dispatch inputs in the workflow files; the Windows tests' behaviour at run time.
- risk: I built no hostile files, so F5 to F7 rest on reading the code; `LzwDecoder` against libtiff on corrupt data.
