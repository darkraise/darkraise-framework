using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.Ico;
using Darkraise.Imaging.Codecs.Tga;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Architecture;
using Darkraise.Imaging.Tests.Codecs;
using Darkraise.Imaging.Tests.Codecs.Bmp;
using Darkraise.Imaging.Tests.Codecs.Ico;
using Darkraise.Imaging.Tests.Codecs.Pnm;
using Darkraise.Imaging.Tests.Codecs.Qoi;
using Darkraise.Imaging.Tests.Codecs.Tga;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.Imaging.Tests.Formats;
using Darkraise.Imaging.Tests.Fuzzing;
using Darkraise.Tests.Aot;
using Darkraise.Tests.Benchmarks;
using Xunit;

namespace Darkraise.Imaging.Tests;

// Acceptance tests for the simple formats spec (docs/dforge/specs/2026-12-07-simple-formats-design.md), one fact per
// statement (A<n> -> A<n>_...), each calling the tests that prove it; a fact whose task has not landed is skipped with
// its number.
public sealed class SimpleFormatsAcceptanceTests
{
    [Fact]
    public void A1_CorporaDecodeLikeTheirReferences()
    {
        var guards = new SimpleManifestGuardTests();
        foreach (var row in SimpleManifestGuardTests.Groups())
            guards.Every_group_has_a_case(row.Data.Item1, row.Data.Item2);
        foreach (string format in SimpleCorpus.Formats)
        {
            guards.Generator_only_cases_are_bounded(format);
            guards.Warning_codes_in_the_manifest_are_the_format_codes(format);
            guards.Decode_rows_carry_what_the_runner_compares(format);
            Assert.DoesNotContain(SimpleCorpus.LoadManifest(format).Cases, row => row.Pending is not null);
        }

        var conformance = new ConformanceTests();
        var rows = new SkippedRows();
        foreach (var row in ConformanceTests.Cases().Where(row => SimpleCorpus.Formats.Contains(row.Data.Item1)))
            rows.Run(() => conformance.Case(row.Data.Item1, row.Data.Item2));
        rows.SkipIfAny();
    }

    // A suite file that is not fetched skips its row and not this fact: the corpus dispatch runs every one of them.
    [Fact]
    public void A2_SuitesGiveTheirRecordedOutcomes()
    {
        string[] suites = ["bmp-suite", "qoi-suite"];
        foreach (string suite in suites)
        {
            var cases = SimpleCorpus.LoadManifest(suite).Cases;
            Assert.NotEmpty(cases);
            Assert.DoesNotContain(cases, row => row.Pending is not null);
            Assert.All(cases, row => Assert.Contains(row.Outcome, new[] { "decode", "refuse" }));
        }

        var conformance = new ConformanceTests();
        var rows = new SkippedRows();
        foreach (var row in ConformanceTests.Cases().Where(row => suites.Contains(row.Data.Item1)))
            rows.Run(() => conformance.Case(row.Data.Item1, row.Data.Item2));
    }

    [Fact]
    public void A3_IdentifyAgreesWithDecode()
    {
        var cross = new SimpleFormatsCrossTests();
        var rows = new SkippedRows();
        foreach (var row in SimpleFormatsCrossTests.DecodeCases())
            rows.Run(() => cross.Identify_agrees_with_decode_on_every_case(row.Data.Item1, row.Data.Item2));
        rows.SkipIfAny();
    }

    [Fact]
    public void A4_BmpVariantsHandComputed()
    {
        var headers = new BmpHeaderTests();
        foreach (int headerSize in new[] { 12, 16, 40, 52, 56, 64, 108, 124 })
            headers.Header_sizes_decode_the_same_pixels(headerSize);
        headers.Two_bit_files_decode();
        headers.A_core_header_reads_sixteen_and_thirty_two_bits(16, 0x7FFF, 255);
        headers.A_core_header_reads_sixteen_and_thirty_two_bits(32, 0x80FFFFFF, 255);
        headers.Compression_pairings_follow_list_B_j(40);
        headers.Compression_pairings_follow_list_B_j(64);

        var codec = new BmpCodecTests();
        foreach (int bits in new[] { 1, 4, 8 })
            codec.Decode_Indexed_LooksUpThePalette(bits, 40);
        codec.Decode_16BitRgb_Is555_WidenedByBitReplication();
        codec.Decode_24Bit_ReadsRowsInEitherOrder(40, topDown: false);
        codec.Decode_24Bit_ReadsRowsInEitherOrder(40, topDown: true);
        codec.Decode_32BitRgb_IgnoresTheFourthByte(40);
        codec.Decode_Rle8_PaintsRunsAbsoluteRunsAndJumps_AndLeavesTheRestTransparent();
        codec.Decode_Rle4_AlternatesNibbles();
        new BmpRleTests().Rle24_decodes_runs_and_absolute_runs();

        var nested = new BmpNestedTests();
        nested.Png_and_jpeg_payloads_decode_as_their_codecs_do(5);
        nested.Png_and_jpeg_payloads_decode_as_their_codecs_do(4);
    }

    [Fact]
    public void A5_BmpIccProfileRoundTrips()
    {
        var icc = new BmpIccTests();
        icc.An_embedded_profile_is_reported_by_Identify_and_Decode();
        icc.A_profile_over_MaxMetadataBytes_throws_before_it_is_read();
        var encoder = new BmpEncoderTests();
        encoder.A_profile_round_trips(BmpDepth.Auto, false);
        encoder.A_profile_round_trips(BmpDepth.Argb32, false);
        encoder.A_profile_round_trips(BmpDepth.Rgb565, false);
        encoder.A_profile_round_trips(BmpDepth.Indexed8, true);
    }

    [Fact]
    public void A6_IconFramesDirectoryAndHotspots()
    {
        new IcoDecodeTests().Frames_come_best_first_at_their_own_sizes();
        var directory = new IconDirectoryTests();
        directory.Entries_are_listed_in_file_order_with_best_first_frames();
        directory.Cursor_entries_report_their_hotspots();
        // Register row 31: entries that share one payload are capped by the file's length.
        directory.Overlapping_entries_are_capped_by_the_file_length();
    }

    [Fact]
    public void A7_IconAlphaFromMaskOrStoredAlpha()
    {
        var decode = new IcoDecodeTests();
        foreach (int bits in new[] { 1, 2, 4, 8, 16, 24 })
            decode.The_mask_gives_alpha_below_32_bits(bits);
        // Register row 29: a 32-bit entry whose stored alpha is all zero takes the mask.
        decode.Stored_alpha_wins_at_32_bits_unless_it_is_all_zero();
        // Register row 30: a missing or short mask is opaque where it is missing.
        decode.A_missing_mask_is_opaque();
        decode.A_short_mask_is_opaque_where_it_is_missing();
        decode.A_cut_entry_keeps_its_rows();
    }

    [Fact]
    public void A8_TgaVariantsHandComputed()
    {
        var decode = new TgaDecodeTests();
        // Each type with its run-length twin, at each depth and colour-map entry size.
        foreach (var (type, bits, mapBits) in new[] { (2, 15, 0), (2, 16, 0), (2, 24, 0), (2, 32, 0), (3, 8, 0), (3, 16, 0) })
            decode.Types_and_depths_decode_to_their_formats(type, bits, mapBits);
        foreach (int mapBits in new[] { 15, 16, 24, 32 })
            decode.Types_and_depths_decode_to_their_formats(1, 8, mapBits);
        foreach (bool runLength in new[] { false, true })
        {
            decode.The_four_origins_are_honoured(TgaFiles.BottomLeft, runLength, [3, 4, 1, 2]);
            decode.The_four_origins_are_honoured(TgaFiles.BottomRight, runLength, [4, 3, 2, 1]);
            decode.The_four_origins_are_honoured(TgaFiles.TopLeft, runLength, [1, 2, 3, 4]);
            decode.The_four_origins_are_honoured(TgaFiles.TopRight, runLength, [2, 1, 4, 3]);
        }
        decode.A_packet_crosses_a_row_end();
        // Register row 32: the attributes types stb_image does not read.
        foreach (
            var (attributes, alpha) in new (int?, byte)[] { (0, 0xFF), (1, 0xFF), (2, 0xFF), (3, 0x80), (4, 0x80), (null, 0x80) }
        )
            decode.The_attributes_type_decides_alpha(attributes, alpha);
        // Register rows 42 and 43: a colour map whose first index is not 0, and indices outside the map.
        decode.A_colour_map_may_start_past_zero();
        // Register rows 33 and 34: pixel data cut at a pixel's end, inside a pixel, inside a 16-bit packet and in a
        // colour-mapped row.
        foreach (string cut in new[] { "raw-cut", "raw-cut-in-a-pixel", "packet-cut", "packet-cut-at-16-bits", "raw-mapped-cut" })
            decode.Cut_and_corrupt_pixel_data_recover(cut);
        // Register row 44: interleaved rows are refused.
        decode.Refusals_are_typed("interleave-two-way", unsupported: true);
        decode.Refusals_are_typed("interleave-four-way", unsupported: true);
    }

    [Fact]
    public void A9_PnmVariantsHandComputed()
    {
        var decode = new PnmDecodeTests();
        // P1 to P6, plain and raw, at 8 and 16 bits. Register row 35: "p1" and "p2" end with their last number.
        foreach (string form in new[] { "p1", "p4", "p4-padding", "p2", "p5", "p5-1023", "p3", "p6", "p6-65535", "p3-65535" })
            decode.Plain_and_raw_forms_decode(form);
        foreach (
            var (maxval, sample, result) in new[]
            {
                (1, 1, 255),
                (15, 7, 119),
                (255, 200, 200),
                (1023, 512, 32800),
                (65535, 40000, 40000),
            }
        )
            decode.Maxvals_scale_by_the_formula(maxval, sample, result);
        foreach (string depth in new[] { "d1", "d2", "d3", "d4", "d1-16", "d2-16", "d3-16", "d4-16", "blackandwhite" })
            decode.Pam_depths_give_their_formats(depth);
        // Register row 36: a tuple type that needs more planes than the depth, and BLACKANDWHITE at another maxval.
        foreach (string named in new[] { "d1-named-rgb", "d2-named-rgb-alpha", "blackandwhite-maxval-255" })
            decode.Pam_depths_give_their_formats(named);
        // Register row 37: PF and Pf in both byte orders, the rows top-down.
        foreach (string floats in new[] { "little", "big", "gray", "gray-big" })
            decode.Pfm_rows_come_out_top_down_as_stored(floats);
        decode.A_bottom_up_PFM_decodes_band_by_band();
        // Register row 45: the size of the scale multiplies nothing, and an infinite scale is refused.
        foreach (string scale in new[] { "scale-2.5", "scale-exponent", "scale-inf", "scale-negative-inf" })
            decode.Pfm_rows_come_out_top_down_as_stored(scale);
        // Register row 38: a header over 65,536 bytes.
        decode.Headers_take_comments_and_any_whitespace("long-comment");
        // Register row 39: rasters cut by the end of the file.
        foreach (
            string cut in new[]
            {
                "raw-p6",
                "raw-p6-in-pixel",
                "raw-p5-in-sample",
                "raw-p4-in-row",
                "raw-p7",
                "raw-no-raster",
                "plain-p2",
                "plain-p3-in-pixel",
                "plain-p1",
                "pf",
                "pf-in-row",
                "pf-in-pixel",
            }
        )
            decode.Cut_and_corrupt_samples_recover(cut);
        // Register row 40: tokens that are no number, and samples above the maxval.
        foreach (
            string corrupt in new[]
            {
                "corrupt-p2",
                "corrupt-p2-once",
                "corrupt-p3-above",
                "corrupt-p2-huge",
                "corrupt-p5-above",
                "corrupt-p5-wide-above",
                "corrupt-p1",
            }
        )
            decode.Cut_and_corrupt_samples_recover(corrupt);
    }

    [Fact]
    public void A10_QoiChunksHandComputed()
    {
        var decode = new QoiDecodeTests();
        // Every chunk type as Rgba8, with and without the end marker. Register row 46: the file without it ends on
        // chunks that hold colours, which qoi.h does not read.
        decode.Every_chunk_type_decodes();
        decode.Three_channels_deliver_Rgb8_and_still_track_alpha();
        foreach (var (chunk, alpha) in new[] { (0xC0, 255), (0x6A, 255), (0x00, 0) })
            decode.The_state_starts_as_qoi_h_starts_it(chunk, alpha);
        decode.Differences_wrap_around();
        // Register row 41: a stream that ends early leaves zeros where qoi.h repeats the last pixel.
        foreach (string cut in new[] { "after-two-chunks", "inside-a-colour", "three-channels", "header-only" })
            decode.A_cut_stream_keeps_its_pixels(cut);
    }

    [Fact]
    public void A11_DamagedInputRecoversWithWarnings()
    {
        var bmp = new BmpRecoveryTests();
        bmp.A_cut_uncompressed_file_keeps_the_pixels_before_the_cut();
        bmp.A_cut_RLE_stream_keeps_what_it_painted();
        new BmpRleTests().A_run_above_the_top_row_is_corrupt();

        var tga = new TgaDecodeTests();
        foreach (string damage in new[] { "raw-cut", "packet-cut", "run-too-long", "raw-too-long" })
            tga.Cut_and_corrupt_pixel_data_recover(damage);

        var pnm = new PnmDecodeTests();
        foreach (string damage in new[] { "raw-p6", "plain-p2", "pf", "corrupt-p2" })
            pnm.Cut_and_corrupt_samples_recover(damage);

        var qoi = new QoiDecodeTests();
        qoi.A_cut_stream_keeps_its_pixels("after-two-chunks");
        qoi.An_end_marker_before_the_last_pixel_ends_the_data("no-chunk");

        // An icon whose only entry is cut inside its rows, and one with an entry whose header lies outside the file.
        new IcoDecodeTests().A_cut_entry_keeps_its_rows();
        var directory = new IconDirectoryTests();
        directory.A_bitmap_entry_cut_in_its_rows_is_kept_with_a_warning("two-of-four-rows", warns: true);
        directory.Entries_are_dropped_by_the_recovery_rule("header-outside", "ico.truncated");
        directory.A_dropped_entry_names_where_its_bytes_stop();
    }

    [Fact]
    public void A12_MalformedInputIsRefused()
    {
        var recovery = new BmpRecoveryTests();
        foreach (string cut in new[] { "header", "masks", "palette start", "palette" })
            recovery.Cut_headers_palettes_and_masks_stay_malformed(cut);
        new BmpCodecTests().Decode_AnInvalidSize_IsMalformed();
        var headers = new BmpHeaderTests();
        foreach (int headerSize in new[] { 13, 15, 65, 107, 125 })
            headers.Other_header_sizes_are_malformed(headerSize);
        // List B (j)'s pairings, with the two BMP inputs Decision 15 refuses: Huffman 1D and 64 bits.
        headers.Compression_pairings_follow_list_B_j(40);
        headers.Compression_pairings_follow_list_B_j(64);

        // The third input Decision 15 refuses, types 32 and 33, and the interleave bits.
        var tga = new TgaDecodeTests();
        foreach (
            string name in new[]
            {
                "type-32",
                "type-33",
                "interleave-two-way",
                "interleave-four-way",
                "index-of-15-bits",
                "index-of-16-bits",
                "packed-index-of-16-bits",
            }
        )
            tga.Refusals_are_typed(name, unsupported: true);
        foreach (
            string name in new[]
            {
                "type-0",
                "type-4",
                "type-12",
                "mapped-without-a-map",
                "mapped-with-an-empty-map",
                "map-entry-of-8-bits",
                "map-type-2",
                "depth-12",
                "colour-at-8-bits",
                "gray-at-24-bits",
                "zero-width",
                "zero-height",
                "ten-bytes",
                "empty",
                "cut-map",
            }
        )
            tga.Refusals_are_typed(name, unsupported: false);

        var pnm = new PnmDecodeTests();
        foreach (
            string name in new[]
            {
                "zero-width",
                "zero-height",
                "maxval-0",
                "maxval-65536",
                "cut",
                "cut-magic",
                "cut-after-maxval",
                "cut-in-comment",
                "pf-cut",
                "empty",
            }
        )
            pnm.Headers_take_comments_and_any_whitespace(name);
        foreach (string name in new[] { "no-width", "no-endhdr", "endhdr-cut", "depth-0", "maxval-0", "maxval-65536" })
            pnm.Pam_headers_are_lines_in_any_order(name, malformed: true);
        pnm.Pam_depths_give_their_formats("depth-5");

        var qoi = new QoiDecodeTests();
        foreach (
            string name in new[]
            {
                "channels-5",
                "channels-2",
                "colourspace-2",
                "zero-width",
                "zero-height",
                "thirteen-bytes",
                "empty",
                "magic",
            }
        )
            qoi.Bad_headers_are_malformed(name);

        var directory = new IconDirectoryTests();
        foreach (
            string kind in new[]
            {
                "no-usable-entry",
                "only-a-cut-png",
                "cut-directory",
                "cut-header",
                "type-3",
                "reserved-word",
                "no-images",
            }
        )
            directory.An_icon_with_no_entry_left_or_a_cut_directory_is_refused(kind);
    }

    [Fact]
    public void A13_LimitsRefuseBeforeAllocation()
    {
        var bmp = new BmpHeaderTests();
        bmp.Limits_are_checked_before_allocation(65_535, 65_535, 2_147_483_648, identifyRefuses: true);
        bmp.Limits_are_checked_before_allocation(100_000, 1, 2_147_483_648, identifyRefuses: true);
        bmp.Limits_are_checked_before_allocation(1, 100_000, 2_147_483_648, identifyRefuses: true);
        bmp.Limits_are_checked_before_allocation(100, 100, 39_999, identifyRefuses: false);

        var tga = new TgaDecodeTests();
        tga.Limits_are_checked_before_allocation(65_535, 65_535, 2_147_483_648, identifyRefuses: true);
        tga.Limits_are_checked_before_allocation(101, 1, 2_147_483_648, identifyRefuses: true, maxWidth: 100);
        tga.Limits_are_checked_before_allocation(1, 101, 2_147_483_648, identifyRefuses: true, maxHeight: 100);
        tga.Limits_are_checked_before_allocation(100, 100, 39_999, identifyRefuses: false);

        var pnm = new PnmDecodeTests();
        pnm.Limits_are_checked_before_allocation("P6 70000 1 255\n", 0, 2_147_483_648, identifyRefuses: true);
        pnm.Limits_are_checked_before_allocation("P6 1 70000 255\n", 0, 2_147_483_648, identifyRefuses: true);
        pnm.Limits_are_checked_before_allocation("P6 60000 60000 255\n", 0, 2_147_483_648, identifyRefuses: true);
        pnm.Limits_are_checked_before_allocation("P6 100 100 255\n", 30_000, 29_999, identifyRefuses: false);
        pnm.Limits_are_checked_before_allocation("PF\n100 100\n-1.0\n", 0, 119_999, identifyRefuses: false);

        var qoi = new QoiDecodeTests();
        qoi.Limits_are_checked_before_allocation(65_535u, 65_535u, 4, -1, identifyRefuses: true);
        qoi.Limits_are_checked_before_allocation(0x8000_0000u, 1u, 4, -1, identifyRefuses: true);
        qoi.Limits_are_checked_before_allocation(1u, 0xFFFF_FFFFu, 3, -1, identifyRefuses: true);
        qoi.Limits_are_checked_before_allocation(100u, 100u, 4, 39_999, identifyRefuses: false);

        // Icons: the size limits and the entry count past MaxFrames, a frame over the byte limit, and Task 12's
        // overlap test of 1,000 entries on one PNG payload.
        var directory = new IconDirectoryTests();
        directory.Limits_are_checked_before_allocation();
        directory.Overlapping_entries_are_capped_by_the_file_length();
        new IcoDecodeTests().A_frame_over_the_byte_limit_is_refused_before_its_sink_begins();
    }

    [Fact]
    public void A14_IconFramesAreOrderedBestFirst()
    {
        var directory = new IconDirectoryTests();
        directory.Entries_are_listed_in_file_order_with_best_first_frames();
        directory.Equal_entries_keep_directory_order();
        new IcoDecodeTests().Frames_come_best_first_at_their_own_sizes();
    }

    [Fact]
    public void A15_CancellationEndsEveryLoop()
    {
        var rle = new BmpRleTests();
        rle.Cancelling_the_first_pass_stops_within_a_megabyte();
        rle.Cancelling_the_band_walk_stops_within_a_megabyte();
        rle.A_band_walk_counts_from_its_own_start();
        rle.Bands_report_one_checkpoint_each();
        var directory = new IconDirectoryTests();
        directory.The_walk_checks_cancellation_per_entry();
        directory.The_walk_reports_one_checkpoint_per_entry();
        new IcoDecodeTests().Rows_are_delivered_in_bands_and_the_token_is_checked_between_them();
        new TgaDecodeTests().Cancellation_is_checked_per_band_and_per_megabyte();
        new PnmDecodeTests().Cancellation_is_checked_per_band_and_per_megabyte();
        new QoiDecodeTests().Cancellation_is_checked_per_band_and_per_megabyte();

        var bmp = new BmpEncoderTests();
        bmp.Encoding_checks_cancellation_per_band(BmpDepth.Rgb24, false);
        bmp.Encoding_checks_cancellation_per_band(BmpDepth.Argb32, false);
        bmp.Encoding_checks_cancellation_per_band(BmpDepth.Indexed8, false);
        bmp.Encoding_checks_cancellation_per_band(BmpDepth.Indexed8, true);
        bmp.A_cancel_after_the_last_band_writes_nothing();
        var ico = new IcoEncoderTests();
        foreach (var depth in new[] { IconDepth.Argb32, IconDepth.Rgb24, IconDepth.Indexed8 })
            ico.Encoding_checks_cancellation_per_band(depth);
        ico.A_cancelled_token_stops_the_encode_before_a_PNG_entry();
        var tga = new TgaEncoderTests();
        tga.Encoding_checks_cancellation_per_band(TgaKind.Auto, false);
        tga.Encoding_checks_cancellation_per_band(TgaKind.TrueColor16, true);
        tga.Encoding_checks_cancellation_per_band(TgaKind.TrueColor32, true);
        tga.Encoding_checks_cancellation_per_band(TgaKind.Gray8, false);
        tga.Encoding_checks_cancellation_per_band(TgaKind.GrayAlpha16, true);
        tga.Encoding_checks_cancellation_per_band(TgaKind.ColorMapped8, false);
        tga.Encoding_checks_cancellation_per_band(TgaKind.ColorMapped8, true);
        tga.A_cancel_at_the_only_band_writes_nothing();
        var pnm = new PnmEncoderTests();
        foreach (string name in new[] { "pbm", "pbm-plain", "pgm-8", "pgm-16-plain", "ppm-16", "pam-bgra8", "pfm-gray" })
            pnm.Encoding_checks_cancellation_per_band(name);
        pnm.A_cancel_at_the_only_band_writes_nothing();
        var qoi = new QoiEncoderTests();
        qoi.Encoding_checks_cancellation_per_band();
        qoi.A_cancel_at_the_only_band_writes_nothing();
    }

    [Fact]
    public void A16_FailuresAreTyped()
    {
        var cross = new SimpleFormatsCrossTests();
        var rows = new SkippedRows();
        foreach (var row in SimpleFormatsCrossTests.DamagedCases())
            rows.Run(() => cross.Damaged_and_refused_cases_fail_only_with_typed_exceptions(row.Data.Item1, row.Data.Item2));

        var targets = new SimpleDecodeTargetTests(TestContext.Current.TestOutputHelper!);
        foreach (var row in SimpleDecodeTargetTests.SeedsAndDamagedCases())
            rows.Run(() => targets.Seeds_and_damaged_cases_fail_only_as_expected(row.Data.Item1, row.Data.Item2));

        // No corpus file declares a zero size, which the PNM header refuses on a line of its own.
        var pnm = new PnmDecodeTests();
        pnm.Headers_take_comments_and_any_whitespace("zero-width");
        pnm.Headers_take_comments_and_any_whitespace("zero-height");
        rows.SkipIfAny();
    }

    [Fact]
    public void A17_DefaultRegistryDetectsEachFormat()
    {
        var registry = new CodecRegistryResolutionTests();
        foreach (var row in CodecRegistryResolutionTests.Detections)
            registry.Default_registry_detects_the_simple_formats(row.Data.Item1, row.Data.Item2, row.Data.Item3);
    }

    [Fact]
    public void A18_BmpEncodeRoundTrips()
    {
        var encoder = new BmpEncoderTests();
        string[] names =
        [
            "rgb24-opaque",
            "rgb24-drops-alpha",
            "argb32-alpha",
            "argb32-transparent",
            "indexed8-16",
            "indexed4-16",
            "indexed1-2",
            "indexed8-rle-16",
            "indexed4-rle-16",
            "indexed8-257",
            "indexed8-257-wu-diffused",
            "indexed4-257-ordered",
            "indexed1-16",
            "rgb555",
            "rgb565",
        ];
        foreach (string name in names)
            encoder.Each_depth_decodes_back(name);
        encoder.Rle_round_trips_long_runs_and_long_literals(BmpDepth.Indexed4);
        encoder.Rle_round_trips_long_runs_and_long_literals(BmpDepth.Indexed8);

        encoder.Auto_picks_by_alpha_and_headers_follow_the_depth(BmpDepth.Auto, false, false, 40, 24, 0);
        encoder.Auto_picks_by_alpha_and_headers_follow_the_depth(BmpDepth.Auto, true, false, 108, 32, 3);
        encoder.Auto_picks_by_alpha_and_headers_follow_the_depth(BmpDepth.Rgb24, true, false, 40, 24, 0);
        encoder.Auto_picks_by_alpha_and_headers_follow_the_depth(BmpDepth.Rgb555, false, false, 40, 16, 0);
        encoder.Auto_picks_by_alpha_and_headers_follow_the_depth(BmpDepth.Rgb565, false, false, 40, 16, 3);
        encoder.Auto_picks_by_alpha_and_headers_follow_the_depth(BmpDepth.Indexed8, false, false, 40, 8, 0);
        encoder.Auto_picks_by_alpha_and_headers_follow_the_depth(BmpDepth.Indexed4, false, false, 40, 4, 0);
        encoder.Auto_picks_by_alpha_and_headers_follow_the_depth(BmpDepth.Indexed1, false, false, 40, 1, 0);
        encoder.Auto_picks_by_alpha_and_headers_follow_the_depth(BmpDepth.Argb32, false, false, 108, 32, 3);
        encoder.Auto_picks_by_alpha_and_headers_follow_the_depth(BmpDepth.Auto, false, true, 124, 24, 0);
    }

    [Fact]
    public void A19_IconEncodeRoundTrips()
    {
        var encoder = new IcoEncoderTests();
        encoder.Frames_are_written_in_the_order_given();
        encoder.PngThreshold_chooses_the_entry_kind(256, [false, false, false, true]);
        encoder.PngThreshold_chooses_the_entry_kind(48, [false, false, true, true]);
        encoder.PngThreshold_chooses_the_entry_kind(null, [false, false, false, false]);
        encoder.Depths_write_their_masks("argb32");
        encoder.Depths_write_their_masks("rgb24");
        encoder.Depths_write_their_masks("indexed8-256");
        encoder.Cursors_carry_their_hotspots();
    }

    [Fact]
    public void A20_TgaAndPnmEncodeRoundTrip()
    {
        var tga = new TgaEncoderTests();
        foreach (var row in TgaEncoderTests.Kinds())
            tga.Each_kind_decodes_back(row.Data.Item1, row.Data.Item2, row.Data.Item3);

        var pnm = new PnmEncoderTests();
        foreach (var row in PnmEncoderTests.Formats())
            pnm.Each_format_decodes_back(row.Data);
        pnm.Pfm_is_little_endian_and_bottom_up(colour: true);
        pnm.Pfm_is_little_endian_and_bottom_up(colour: false);
        foreach (string name in new[] { "pbm-plain", "pgm-8-plain", "pgm-16-plain", "ppm-8-plain", "ppm-16-plain" })
            pnm.Plain_lines_hold_at_most_70_characters(name, name == "pbm-plain" ? 150 : 33, name == "pbm-plain" ? 3 : 65);
    }

    // generate.py compares every recorded output with qoi_reference --encode; the dispatch of Task 30 repeats it.
    [Fact]
    public void A21_QoiEncodeEqualsTheReference()
    {
        var conformance = new EncodeConformanceTests();
        var rows = new SkippedRows();
        foreach (var row in EncodeConformanceTests.QoiCases())
            rows.Run(() => conformance.Qoi_encodes_to_its_recorded_hash(row.Data));

        var encoder = new QoiEncoderTests();
        encoder.The_chunks_are_the_ones_qoi_h_chooses();
        encoder.Runs_split_at_62_pixels();
        foreach (string name in QoiChunkCases)
            encoder.Small_frames_are_these_chunks(name);
        foreach (string name in new[] { "rgb8", "rgba8", "bgra8" })
        {
            encoder.Encodes_decode_back(7, 3, name);
            encoder.Encodes_decode_back(33, 65, name);
        }
        encoder.Encodes_decode_back(1, 1, "rgb8");
        encoder.Encodes_decode_back(1, 1, "rgba8");
        encoder.Encodes_decode_back(300, 300, "rgba8");
        rows.SkipIfAny();
    }

    [Fact]
    public void A22_EncodeCorporaMatchTheirHashes()
    {
        // Gate 3 reads the decode manifests only, and a pending encode case skips itself.
        foreach (string format in SimpleCorpus.Formats)
        {
            using JsonDocument corpus = JsonDocument.Parse(
                File.ReadAllBytes(SimpleCorpus.Path($"{format}-encode", "encode.json"))
            );
            foreach (JsonElement row in corpus.RootElement.GetProperty("cases").EnumerateArray())
            {
                bool pending = row.TryGetProperty("pending", out JsonElement mark) && mark.ValueKind != JsonValueKind.Null;
                Assert.False(pending, $"{format}-encode/{row.GetProperty("id").GetString()} is pending");
            }
        }

        var conformance = new EncodeConformanceTests();
        var rows = new SkippedRows();
        foreach (var row in EncodeConformanceTests.BmpCases())
            rows.Run(() => conformance.Bmp_encodes_to_its_recorded_hash(row.Data));
        foreach (var row in EncodeConformanceTests.IcoCases())
            rows.Run(() => conformance.Ico_encodes_to_its_recorded_hash(row.Data));
        foreach (var row in EncodeConformanceTests.TgaCases())
            rows.Run(() => conformance.Tga_encodes_to_its_recorded_hash(row.Data));
        foreach (var row in EncodeConformanceTests.PnmCases())
            rows.Run(() => conformance.Pnm_encodes_to_its_recorded_hash(row.Data));
        foreach (var row in EncodeConformanceTests.QoiCases())
            rows.Run(() => conformance.Qoi_encodes_to_its_recorded_hash(row.Data));
        rows.SkipIfAny();
    }

    [Fact]
    public void A23_InvalidOptionsAndFramesAreRefused()
    {
        var bmp = new BmpEncoderTests();
        foreach (string name in new[] { "depth-99", "depth-negative", "quantizer-9", "dither-9" })
            bmp.Options_refuse_undefined_values(name);
        var ico = new IcoEncoderTests();
        foreach (string name in new[] { "depth", "quantizer", "dither", "cursor-depth" })
            ico.Options_refuse_undefined_values(name);
        foreach (int threshold in new[] { 0, 257, -1 })
            ico.A_PngThreshold_outside_1_to_256_is_refused(threshold);
        var tga = new TgaEncoderTests();
        foreach (string name in new[] { "kind-99", "kind-negative", "quantizer-9", "dither-9" })
            tga.Options_refuse_undefined_values(name);
        var pnm = new PnmEncoderTests();
        foreach (int value in new[] { 99, -1, 6 })
            pnm.Options_refuse_an_undefined_format(value);

        RefusedEncodesWriteNothing();
    }

    [Fact]
    public void A24_ParallelDecodesAgree()
    {
        var cross = new SimpleFormatsCrossTests();
        var rows = new SkippedRows();
        foreach (string id in new[] { "bmp", "ico", "cur", "tga", "pnm", "qoi" })
            rows.Run(() => cross.Parallel_decodes_equal_serial_decodes(id));
        rows.SkipIfAny();
    }

    // The 2-second worst-seed bound is the Release Timing theory Worst_seeds_run_under_two_seconds: a wall-clock bound
    // called from here ran on the hosted runners, which exclude Timing, and missed there under the suite's load.
    [Fact]
    public void A25_FuzzTargetsAreRegisteredAndClean()
    {
        var targets = new SimpleDecodeTargetTests(TestContext.Current.TestOutputHelper!);
        foreach (var row in SimpleDecodeTargetTests.Ids())
        {
            targets.Registered_with_their_stores(row.Data);
            targets.Undamaged_seeds_reach_a_decode(row.Data);

            string ledger = VerificationAssets.Path(Path.Combine("fuzz", row.Data, "campaigns.jsonl"));
            bool clean = false;
            foreach (string line in File.ReadAllLines(ledger).Where(line => line.Length > 0))
            {
                using JsonDocument entry = JsonDocument.Parse(line);
                clean |=
                    entry.RootElement.GetProperty("seconds").GetDouble() >= 3660
                    && entry.RootElement.GetProperty("findings").GetInt32() == 0;
            }
            Assert.True(clean, $"{row.Data}: no ledger line of 3,660 seconds or more with no findings");
        }
    }

    [Fact]
    public async Task A26_BenchRowsRunExact() => await new BenchRowsTests().Simple_rows_are_declared_and_run();

    [Fact]
    public void A27_PaletteEnumsAreShared()
    {
        var encode = new EncodeConformanceTests();
        foreach (var row in EncodeConformanceTests.GifCases())
            encode.Gif_encodes_to_its_recorded_hash(row.Data);

        PaletteQuantizer[] quantizers =
        [
            new GifEncoderOptions().Quantizer,
            new BmpEncoderOptions().Quantizer,
            new IcoEncoderOptions().Quantizer,
            new CurEncoderOptions().Quantizer,
            new TgaEncoderOptions().Quantizer,
        ];
        PaletteDither[] dithers =
        [
            new GifEncoderOptions().Dither,
            new BmpEncoderOptions().Dither,
            new IcoEncoderOptions().Dither,
            new CurEncoderOptions().Dither,
            new TgaEncoderOptions().Dither,
        ];
        Assert.All(quantizers, quantizer => Assert.True(Enum.IsDefined(quantizer)));
        Assert.All(dithers, dither => Assert.True(Enum.IsDefined(dither)));
        var core = typeof(PaletteQuantizer).Assembly;
        Assert.Equal("Darkraise.Imaging.Codecs", typeof(PaletteQuantizer).Namespace);
        Assert.Equal("Darkraise.Imaging.Codecs", typeof(PaletteDither).Namespace);
        Assert.Null(core.GetType("Darkraise.Imaging.Codecs.Gif.GifQuantizerKind"));
        Assert.Null(core.GetType("Darkraise.Imaging.Codecs.Gif.GifDither"));
    }

    [Fact]
    public void A28_AotChecksRun()
    {
        // The native runs under --expect v128 and --expect v128,v256 are the CI legs these workflow lines start.
        var registry = new CheckRegistryTests();
        registry.The_module_checks_exist();
        foreach ((string module, string name) in CheckRegistryTests.SimpleChecks)
            registry.Every_check_passes_under_the_jit(module, name);

        var guard = new ModuleGuardTests();
        guard.Every_module_folder_has_a_check();
        guard.Every_codec_in_core_is_checked();

        var workflows = new AotWorkflowTests();
        workflows.Every_leg_expects_every_registered_check("portable-tests.yml", 2);
        workflows.Every_leg_expects_every_registered_check("ci.yml", 2);
        // 116 when this epic merged; later epics add checks, and the workflow legs above expect them all.
        Assert.True(Darkraise.AotTests.CheckRegistry.All.Count >= 116, $"{Darkraise.AotTests.CheckRegistry.All.Count} checks");
    }

    [Fact]
    public void A29_NoProjectNoNativeImportNoWarning()
    {
        // The zero-warning half is the `tools/warnings.sh core` run of the task that filled this fact.
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Darkraise Framework.slnx")))
            root = root.Parent;
        Assert.NotNull(root);
        string[] projects =
        [
            .. Directory
                .EnumerateFiles(Path.Combine(root.FullName, "src"), "*.csproj", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(root.FullName, path).Replace('\\', '/'))
                .Order(StringComparer.Ordinal),
        ];
        Assert.Equal(File.ReadAllLines(Path.Combine(root.FullName, "tools", "gates", "src-projects.txt")), projects);

        new Darkraise.Tests.Portability.CorePortabilityTests().CoreAssembly_DeclaresNoPlatformInvokeMethods();
    }

    [Fact]
    public void A30_PublicApiIsDocumented()
    {
        var docs = new CodecDocumentationTests();
        docs.EveryPublicMember_IsDocumented();
        docs.ReadmeSample_IsTheRunnableMethod("## BMP", "bmp");
        docs.ReadmeSample_IsTheRunnableMethod("## ICO and CUR", "ico");
        docs.ReadmeSample_IsTheRunnableMethod("## TGA", "tga");
        docs.ReadmeSample_IsTheRunnableMethod("## PNM", "pnm");
        docs.ReadmeSample_IsTheRunnableMethod("## QOI", "qoi");
        docs.ReadmeBmpSample();
        docs.ReadmeIcoSample();
        docs.ReadmeTgaSample();
        docs.ReadmePnmSample();
        docs.ReadmeQoiSample();
    }

    [Fact]
    public async Task A31_EngineOpensEachFormat()
    {
        var open = new SimpleFormatsOpenTests();
        foreach (string format in new[] { "bmp", "ico", "cur", "tga", "pnm", "qoi" })
            await open.DocumentManager_opens_each_format(format);
        await open.A_four_image_icon_opens_as_its_largest_image();
        await open.A_cut_bmp_opens_with_a_recovery_warning();
    }

    // The Windows suite itself runs in the `windows=true` dispatch; this holds what it compares to the owner's ruling.
    [Fact]
    public void A32_Win32SuiteAndWicParity()
    {
        string repository = Path.GetFullPath(Path.Combine(VerificationAssets.Locate().Root, "..", "..", ".."));
        const string Windows = "tests/Darkraise.Win32UI.Tests";

        string parity = File.ReadAllText(Path.Combine(repository, Windows, "Imaging", "Formats", "Bmp", "BmpWicParityTests.cs"));
        int start = parity.IndexOf("> DiffersFromWic = new()", StringComparison.Ordinal);
        Assert.True(start >= 0, "BmpWicParityTests has no DiffersFromWic list");
        string list = parity[start..parity.IndexOf("\n    };", start, StringComparison.Ordinal)];
        string[] differing =
        [
            .. list.Split('\n')
                .Where(line => line.StartsWith("        [\"", StringComparison.Ordinal))
                .Select(line => line.Split('"')[1]),
        ];

        using JsonDocument changes = JsonDocument.Parse(
            File.ReadAllBytes(Path.Combine(repository, "tools", "conformance", "bmp_outcome_changes.json"))
        );
        string[] ruled =
        [
            .. changes
                .RootElement.EnumerateArray()
                .Where(change =>
                    change.GetProperty("test").GetString() == "EveryVariantWicAccepts_DecodesAsWicDecodesIt"
                    && change.GetProperty("ruling").GetString() == "new"
                )
                .Select(change => change.GetProperty("variant").GetString()!),
        ];
        Assert.NotEmpty(ruled);
        Assert.Equal(ruled.Order(StringComparer.Ordinal), differing.Order(StringComparer.Ordinal));

        string[] rows =
        [
            .. File.ReadAllLines(Path.Combine(repository, "tests/Darkraise.Tests/Imaging/simple-formats.inventory.md"))
                .Where(line => line.StartsWith($"| `{Windows}/", StringComparison.Ordinal)),
        ];
        Assert.NotEmpty(rows);
        Assert.All(
            rows,
            row => Assert.Contains(row.TrimEnd('|', ' ').Split('|')[^1].Trim(), new[] { "none", "Task 10", "Task 17" })
        );
    }

    [Fact]
    public void A33_QoiPortCarriesItsOrigin()
    {
        const string Port = "Imaging/Codecs/Qoi/QoiCodec.cs";
        using JsonDocument source = JsonDocument.Parse(File.ReadAllBytes(SimpleCorpus.Path("qoi", "source.json")));
        JsonElement pin = Assert.Single(source.RootElement.GetProperty("sources").EnumerateArray());
        string commit = pin.GetProperty("version").GetString()!;
        Assert.Equal("qoi.h", pin.GetProperty("name").GetString());

        var (_, origin, version) = Assert.Single(PortedFileHeaderTests.Ported, row => row.Path == Port);
        Assert.Equal($"https://github.com/phoboslab/qoi/blob/{commit}/qoi.h", origin);
        Assert.Equal(commit, version);
        string repository = Path.GetFullPath(Path.Combine(VerificationAssets.Locate().Root, "..", "..", ".."));
        Assert.Contains($"`src/Darkraise/{Port}`", File.ReadAllText(Path.Combine(repository, "THIRD-PARTY-NOTICES.md")));
        var headers = new PortedFileHeaderTests();
        headers.Every_ported_file_carries_its_origin();
        headers.Every_origin_header_is_complete_and_noticed();
    }

    [Fact]
    public void A34_AFailedEncodeWritesNothing() => RefusedEncodesWriteNothing();

    [Fact]
    public void A35_FormatsHoldIdsExtensionsAndMimeTypes()
    {
        var registry = new CodecRegistryResolutionTests();
        foreach (var row in CodecRegistryResolutionTests.FormatTable)
            registry.Simple_codecs_are_found_by_id_and_extension(row.Data.Item1, row.Data.Item2, row.Data.Item3, row.Data.Item4);
    }

    [Fact]
    public void A36_EncodedBytesFollowTheRleAndFooterRules()
    {
        var bmp = new BmpEncoderTests();
        bmp.Rle_holds_no_delta_and_ends_rows_and_image(BmpDepth.Indexed4);
        bmp.Rle_holds_no_delta_and_ends_rows_and_image(BmpDepth.Indexed8);

        var tga = new TgaEncoderTests();
        tga.Rle_packets_stay_inside_rows();
        TgaKind[] packed = [TgaKind.TrueColor24, TgaKind.TrueColor32, TgaKind.Gray8, TgaKind.GrayAlpha16, TgaKind.ColorMapped8];
        foreach (var kind in packed)
            tga.Rle_mixes_run_and_raw_packets_inside_rows(kind);
        (TgaKind Kind, bool Rle, bool Extension)[] footers =
        [
            (TgaKind.Auto, false, true),
            (TgaKind.Auto, true, true),
            (TgaKind.TrueColor16, false, false),
            (TgaKind.TrueColor24, true, false),
            (TgaKind.TrueColor32, false, true),
            (TgaKind.TrueColor32, true, true),
            (TgaKind.Gray8, true, false),
            (TgaKind.GrayAlpha16, false, true),
            (TgaKind.GrayAlpha16, true, true),
            (TgaKind.ColorMapped8, false, false),
            (TgaKind.ColorMapped8, true, false),
        ];
        foreach (var (kind, runs, extension) in footers)
            tga.Every_file_ends_with_a_footer(kind, runs, extension);
    }

    [Fact]
    public void A37_IconEntrySizesAndRegions()
    {
        var directory = new IconDirectoryTests();
        directory.Sizes_come_from_the_payload("bitmap-16x16-over-24x48", 24, 24);
        directory.Sizes_come_from_the_payload("bitmap-0x0-over-256x512", 256, 256);
        directory.Sizes_come_from_the_payload("png-16x16-over-20x20", 20, 20);
        new IcoDecodeTests().A_region_is_in_the_frames_coordinates();
    }

    [Fact]
    public void A38_NestedPayloadsAreChecked()
    {
        var nested = new BmpNestedTests();
        nested.A_payload_of_another_size_is_malformed();
        nested.The_payload_sink_refuses_another_size_and_a_format_it_cannot_convert();
        nested.The_request_does_not_reach_the_payload();
        nested.A_cut_jpeg_payload_passes_its_warning_through();
        new IcoDecodeTests().A_corrupt_png_entry_fails_its_own_frame();
    }

    private static readonly string[] QoiChunkCases =
    [
        "run-from-the-start",
        "transparent-black-is-in-the-index",
        "differences-wrap",
        "difference-limits",
        "green-difference-limits",
        "alpha-change",
    ];

    private static void RefusedEncodesWriteNothing()
    {
        var bmp = new BmpEncoderTests();
        string[] bmpCases =
        [
            "rle-rgb24",
            "rle-auto",
            "rle-indexed1",
            "rle-rgb555",
            "rle-rgb565",
            "rle-argb32",
            "gray8",
            "empty",
            "two-frames",
        ];
        foreach (string name in bmpCases)
            bmp.Refused_encodes_write_nothing(name);

        var ico = new IcoEncoderTests();
        string[] icoCases =
        [
            "wide",
            "tall",
            "gray8",
            "empty",
            "second-frame-gray8",
            "second-frame-wide",
            "hotspots-short",
            "hotspots-long",
            "hotspot-right",
            "hotspot-below",
            "hotspot-negative",
            "hotspot-second-frame",
            "too-many",
        ];
        foreach (string name in icoCases)
            ico.Refused_encodes_write_nothing(name);

        var tga = new TgaEncoderTests();
        string[] tgaCases =
        [
            "gray8-of-bgra",
            "gray8-of-gray-alpha8",
            "gray-alpha16-of-bgra",
            "gray-alpha16-of-gray8",
            "truecolor16-of-gray8",
            "truecolor24-of-gray8",
            "truecolor32-of-gray-alpha8",
            "mapped-of-gray8",
            "gray16-frame",
            "rgb8-frame",
            "too-wide",
            "empty",
            "two-frames",
        ];
        foreach (string name in tgaCases)
            tga.Refused_encodes_write_nothing(name);

        var pnm = new PnmEncoderTests();
        string[] pnmCases =
        [
            "pgm-of-rgba8",
            "pgm-of-gray-alpha8",
            "pgm-of-rgb8",
            "pgm-of-float",
            "ppm-of-rgba8",
            "ppm-of-bgra8",
            "ppm-of-gray8",
            "ppm-of-float",
            "pam-of-float",
            "pfm-of-rgb8",
            "pfm-of-gray16",
            "pbm-of-sample-7",
            "pbm-plain-of-sample-7",
            "pbm-of-gray16",
            "pbm-of-rgb8",
            "pbm-of-float",
            "plain-pam",
            "plain-pfm",
            "plain-auto-of-rgba8",
            "plain-auto-of-float",
            "bgra16-frame",
            "empty",
            "two-frames",
        ];
        foreach (string name in pnmCases)
            pnm.Refused_encodes_write_nothing(name);

        var qoi = new QoiEncoderTests();
        foreach (string name in new[] { "gray8", "rgba16", "rgba8-premultiplied", "empty", "two-frames" })
            qoi.Refused_encodes_write_nothing(name);
    }

    // A row that skips itself (a file not fetched from Git LFS) must not skip the rows after it: every row runs, and
    // the fact skips only at its end, when no row failed.
    private sealed class SkippedRows
    {
        private const string DynamicSkip = "$XunitDynamicSkip$";
        private readonly List<string> _reasons = [];

        public void Run(Action row)
        {
            try
            {
                row();
            }
            catch (Exception skip) when (skip.Message.StartsWith(DynamicSkip, StringComparison.Ordinal))
            {
                _reasons.Add(skip.Message[DynamicSkip.Length..]);
            }
        }

        public void SkipIfAny()
        {
            if (_reasons.Count > 0)
                Assert.Skip($"{_reasons.Count} rows skipped, the first: {_reasons[0]}");
        }
    }
}
