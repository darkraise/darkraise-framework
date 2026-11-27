## Verdict
pass: 22
fail: 0
flaky: 0
cannot-test: 5
mutation green: 0

## Findings
- [Important] tests/Darkraise.Win32UI.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs:96 — [qa] A1: cannot-test: no-surface — Detect naming JPEG, TIFF and GIF through the WIC codecs needs Windows; compiled, not run on this Linux host
- [Important] tests/Darkraise.Win32UI.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs:145 — [qa] A4: cannot-test: no-surface — DecodeRegion on the WIC JPEG, TIFF and GIF decoders (and JPEG orientation 6) needs Windows; compiled, not run on this Linux host
- [Important] tests/Darkraise.Win32UI.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs:220 — [qa] A10: cannot-test: no-surface — the Windows codecs losing to a portable codec at the default priority needs the real WIC codecs; compiled, not run on this Linux host (the priority rule itself is covered portably)
- [Important] tests/Darkraise.Win32UI.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs:315 — [qa] A14: cannot-test: no-surface — editor open of WIC JPEG/TIFF/GIF and a CMYK JPEG, and JPEG/TIFF export keeping EXIF, XMP and IPTC, need Windows; compiled, not run on this Linux host
- [Important] tests/Darkraise.Win32UI.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs:469 — [qa] A19: cannot-test: no-surface — a TIFF with no Make tag renamed .nef opening as a flat image needs the WIC TIFF codec; compiled, not run on this Linux host (the no-TIFF-codec half passes portably)

## Results
Windows halves are separate rows (suffix `-win`). `Darkraise.Tests` = `tests/Darkraise.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs` (the "portable file"); `Win32UI` = `tests/Darkraise.Win32UI.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs`.

| Statement | Test | Result | Mutation |
|---|---|---|---|
| A1 | portable file, a1_detect_names_png_and_bmp_from_content_alone, a1_bytes_no_codec_claims_return_null_and_decode_as_unsupported, a1_a_known_format_without_a_codec_decodes_as_codec_unavailable_naming_it (10 formats), a1_png_and_bmp_without_their_codec_are_still_named_unavailable | pass | n/a |
| A1-win | Win32UI a1_detect_names_jpeg_tiff_and_gif_from_content_alone | cannot-test: no-surface (Windows-only) | n/a |
| A2 | portable file, a2_identify_of_a_256_megapixel_png_reports_its_description_and_allocates_under_1_mib | pass | n/a |
| A3 | portable file, a3_png_decode_emits_the_native_format_and_converts_to_bgra_exactly (60 fixtures, 5,940 pixels, native + Bgra8 + Bgra16), a3_identify_reports_the_same_native_format_the_decode_emits | pass | n/a |
| A4 | portable file, a4_decode_region_is_the_same_rectangle_of_a_full_decode_for_png_and_bmp (68 fixtures, 884 regions, via codec and registry) | pass | n/a |
| A4-win | Win32UI a4_decode_region_is_the_same_rectangle_of_a_full_decode (5 theory rows incl. jpeg-orientation6) | cannot-test: no-surface (Windows-only) | n/a |
| A5 | portable file, a5_a_100x100_region_of_an_8000x8000_png_acquires_bounded_buffers | pass | n/a |
| A6 | portable file, a6_every_byte_source_gives_the_same_decode, a6_a_non_seekable_stream_past_its_cap_fails_with_a_limit_error | pass | n/a |
| A7 | portable file, a7_a_declared_size_over_the_limits_fails_before_any_size_derived_allocation (7 theory rows) | pass | red |
| A8 | portable file, a8_every_truncation_decodes_or_fails_as_malformed_or_over_limit, a8_every_single_byte_corruption_of_the_header_region_decodes_or_fails_as_malformed_or_over_limit | pass | red |
| A9 | portable file, a9_cancelling_inside_the_first_write_stops_the_decode_with_no_further_sink_call (png, png-interlaced, bmp) | pass | n/a |
| A10 | portable file, a10_the_higher_priority_codec_wins_detection_decode_and_encode, a10_a_system_fallback_codec_loses_to_a_default_priority_codec_for_the_same_id | pass | n/a |
| A10-win | Win32UI a10_the_windows_codecs_lose_to_a_portable_codec_registered_at_the_default_priority | cannot-test: no-surface (Windows-only) | n/a |
| A11 | portable file, a11_png_encode_then_decode_round_trips_every_encodable_format_bit_exactly, a11_gif_encodes_a_three_frame_animation_that_reads_back | pass | n/a |
| A12 | portable file, a12_the_portable_modules_reference_nothing_of_the_editor_or_the_wider_imaging_namespace | pass | red |
| A13 | portable file, a13_the_old_seam_type_is_absent_from_the_public_api (17 theory rows), a13_the_name_matcher_sees_a_type_and_a_member_that_exist, a13_the_public_api_has_no_type_of_the_old_seam_in_any_namespace_of_that_name_family, a13_the_epub_types_live_under_documents_epub; Win32UI a13_the_windows_assembly_exposes_none_of_the_old_seam_and_holds_the_store_status_query (portable, ran and passed here) | pass | red |
| A14 | portable file, a14_the_editor_opens_png_bmp_and_a_host_codecs_format_through_the_registry, a14_the_editor_exports_png_gif_and_a_host_webp_through_the_registry; the portable regression-net classes also ran green (see Notes) | pass | n/a |
| A14-win | Win32UI a14_the_editor_opens_every_registry_format, a14_the_editor_exports_png_gif_jpeg_tiff_and_a_host_webp_through_the_registry, a14_a_jpeg_or_tiff_export_keeps_exif_xmp_and_iptc | cannot-test: no-surface (Windows-only) | n/a |
| A15 | portable file, a15_well_known_formats_report_channels_planes_sizes_and_strides (17 rows), a15_meaningless_or_unsupported_combinations_throw_argument_exception | pass | n/a |
| A16 | portable file, a16_every_supported_pair_converts_bit_exactly (40 pairs, every 8-bit and 16-bit sample value), a16_every_other_pair_throws_not_supported_naming_both_formats (15 rows) | pass | n/a |
| A17 | portable file, a17_the_core_assembly_is_portable_and_its_project_builds_with_the_aot_analyzers_as_errors; plus the existing `CorePortabilityTests` run and a forced core rebuild (see Commands) | pass | n/a |
| A18 | portable file, a18_every_public_codec_type_and_member_has_a_summary_or_inheritdoc_in_the_xml (264 entries), a18_the_readme_codecs_sample_equals_the_marked_test_region_and_that_method_runs | pass | n/a (a bonus mutation, deleting one `<summary>`, went red) |
| A19 | portable file, a19_camera_raw_files_still_raise_needs_develop_on_open_and_place (cr2, nef, dng; open and place), a19_a_tiff_without_a_make_tag_renamed_nef_goes_to_the_registry_as_tiff | pass | red |
| A19-win | Win32UI a19_a_tiff_without_a_make_tag_renamed_nef_opens_as_a_flat_image, a19_camera_raw_files_still_raise_needs_develop_with_the_windows_codecs | cannot-test: no-surface (Windows-only) | n/a |
| A20 | portable file, a20_a_preset_file_written_with_enum_names_loads_every_preset_and_saves_them_all_back | pass | red |
| A21 | portable file, a21_an_unexpected_exception_reaches_the_caller_as_a_codec_fault_with_the_original_inside (Sniff, Identify, Decode, Encode), a21_the_four_excepted_families_pass_through_unwrapped (same four members) | pass | red |
| A22 | portable file, a22_a_hint_only_codec_is_detected_for_its_extension_and_never_ahead_of_a_content_match | pass | n/a |

Mutations (each in a detached worktree at HEAD, removed afterwards; main worktree unchanged, `git worktree list` shows only the main checkout):
- A7: `DecodeLimits.CheckImage` body emptied. All 7 theory rows red.
- A8: three mutations. Narrowing the catch in `PngCodec.Decode` to `InvalidDataException` only, and to `ArgumentNullException` only, stayed green: with a single-byte corruption the PNG chunk CRC rejects the file before zlib sees it, and truncation is rejected by the chunk reader, so that catch is not reachable from A8's inputs. Changing the chunk reader's "chunk runs past the end" failure (`PngChunkReader`, line 101) from `MalformedFileException` to `EndOfStreamException` went red (both A8 tests). Counted as red.
- A12: a method body in `DecodeLimits` made to call `typeof(Darkraise.Imaging.Tiles.TileSurface).Name`. Red, naming `DecodeLimits -> TileSurface`. (A first attempt with `_ = typeof(...)` emitted no IL, so it was not a reference; it stayed green and was discarded as a bad mutation.)
- A13: a public `Darkraise.Imaging.Formats.FileFormat` enum added. Red in two tests.
- A19: (a) `DocumentFormatSniffer` made never to report raw: the three raw-file rows red. (b) made to report raw on extension alone: the no-Make-tag test red.
- A20: (a) `UseStringEnumConverter = false` in `ExportJsonContext`: red (zero presets load). (b) `ExportSettings.Normalise` no longer lower-cases: red (`"Jpeg"` read back).
- A21: (a) `InvalidOperationException` added to the registry's pass-through list: the four "unexpected exception" rows red. (b) `IOException` removed from it: the four "pass through" rows red.

Command: bash /root/.claude-alt/plugins/cache/darkraise/dforge/5.1.1/scripts/with-timeout 600 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --filter-class '*CodecArchitectureAcceptance*' --filter-not-trait Category=Corpus --filter-not-trait Category=Timing → 110 passed, 0 failed (under `systemd-run --scope -p CPUQuota=300% -p MemoryMax=6G`, built with `dotnet build tests/Darkraise.Tests -c Release -m:2`, 0 warnings)
Command: bash /root/.claude-alt/plugins/cache/darkraise/dforge/5.1.1/scripts/with-timeout 180 dotnet tests/Darkraise.Win32UI.Tests/bin/Release/net10.0-windows/Darkraise.Win32UI.Tests.dll --filter-class '*CodecArchitectureAcceptance*' → 16 total, 1 passed (A13, portable), 15 skipped via `Assert.SkipUnless(OperatingSystem.IsWindows(), ...)`; built with `dotnet build tests/Darkraise.Win32UI.Tests -c Release -m:2 -p:EnableWindowsTargeting=true`, 0 warnings. The skipped rows were compiled and not run.
Command (A17): `dotnet build src/Darkraise -c Release --no-incremental -m:2 -warnaserror` → Build succeeded, 0 warnings, 0 errors. `CorePortabilityTests` passed inside the 73-test invocation listed below.
Command (A13 Epub tests): `dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --filter-namespace 'Darkraise.Tests.Documents.Epub'` → 63 passed.
Command (A14 regression net, portable members): `--filter-class` for `OpenAsyncTests`, `PlacedSourceLoaderTests`, `WebPOpenTests`, `ExportServiceTests`, `ExportServiceGifWebPTests`, `SystemCodecExportTests`, `ExportPresetStoreTests`, `AnimExportTests`, `CorePortabilityTests` → 73 passed.

## Notes
These are observations, not graded rows.

1. A14, regression net. The portable members above pass. A review of `git diff 4f0d9d4a HEAD` over the named test files found changes beyond the two exceptions the statement allows (WIC carrier blocks, and the over-limit exception type in `OpenAsyncTests`):
   - `PlacedSourceLoaderTests` also changed its over-limit expectation from `MalformedFileException` to `ImageLimitExceededException`. That matches §3.6 (Place shares the open path), but the statement names `OpenAsyncTests` only.
   - `OpenAsyncTests` lost about 136 lines: `ProbeAsync_SniffsSignature_NotExtension`, `ProbeAsync_IdentifiesFormatAndSourceBySignature`, `ProbeAsync_UnknownMagic_ThrowsUnsupportedFormatException`, `CodecRegistry_All_ExposesExpectedCapabilities`, `CodecRegistry_QueryStoreCodecs_ReportsHeicAvifJxl`. They test API the spec deletes (§3.6 lists `ProbeResult`, `CodecDescriptor`, `StoreCodecStatus`), and §3.7 treats the old-seam tests as replaced, yet it lists `OpenAsyncTests` in the unchanged-assertion net. Their observable claims are covered by A1 here.
   - `WebPOpenTests` (`TheRegistryRow_ComesFromThePlugin` and the descriptor assertions), `ExportPortTests`, `ExportAsViewModelTests`, `ExportPresetTests`, `SystemCodecOpenTests` and `MetadataPreserveTests` dropped assertions on deleted types (`FileFormat`, plug-in rows, `MetadataBlocks`, store status); most are retyped to format ids rather than removed.
   The windows/editor members (`SystemCodecOpenTests`, `ExportGoldenTests`, `ExportServiceJpegTests`, `MetadataPreserveTests`, `DfpMetadataRoundTripTests`, `DocumentMetadataTests`, `ExportAsViewModelTests`, `ExportPresetTests`, `ExportPortTests`) were not run here (Windows only).
2. A3, reading used. §3.6 states the 1-, 2- and 4-bit gray scaling and the tRNS-keyed rules, but not the native format of a tRNS-keyed gray at 1, 2 or 4 bits. The test expects `GrayAlpha8` with gray 0 and alpha 0 for a keyed pixel (the text "for gray at 8 bits or fewer its gray value is 0" covers it). The code agrees.
3. A18, README region. The statement does not say where the marked region ends. The test takes the region from `// README:codecs` to a following `// README:end` marker, or to the end of the enclosing method when there is none, and runs the method it finds by reflection. The implemented suite's marked method uses the `// README:end` form and the sample matches it.
4. A11, loop flag. `GifEncoderOptions.LoopForever = true` is asserted as NETSCAPE loop count 0; `false` is asserted only as "not 0" (the test reader returns null for no block).
5. A2 checks `Exif` and `Xmp` blocks and `BitsPerSample` too (spec §3.4); the five items A2 names all hold, and the calling thread allocated well under 1 MiB on both the codec and the registry path.
6. A7 allocation check. The test treats "an allocation sized from the declared values" as any single codec-buffer acquisition of 128 KiB or more through `CodecBuffers.AcquiredForTests`; its fixtures are 1-bit images so the declared-size buffers are always larger than that, and the compressed image data is kept under it. An earlier version with a bigger compressed `IDAT` tripped on the codec buffering that chunk; that was the test's fault and was fixed, not a finding.
7. Host state: `dotnet build-server shutdown` was run; no `testhost` or `dotnet test` process started by this seat remains. Files created: the two acceptance files (committed as 69de989a and 5e6ab87d). Nothing was pushed. The code under test was not edited.
