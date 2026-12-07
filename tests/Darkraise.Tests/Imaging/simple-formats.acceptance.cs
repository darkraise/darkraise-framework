using System.Text.Json;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Architecture;
using Darkraise.Imaging.Tests.Codecs.Bmp;
using Darkraise.Imaging.Tests.Codecs.Ico;
using Darkraise.Imaging.Tests.Codecs.Pnm;
using Darkraise.Imaging.Tests.Codecs.Qoi;
using Darkraise.Imaging.Tests.Codecs.Tga;
using Xunit;

namespace Darkraise.Imaging.Tests;

// Acceptance tests for the simple formats spec (docs/dforge/specs/2026-12-07-simple-formats-design.md), one fact per
// statement (A<n> -> A<n>_...), each calling the tests that prove it; a fact whose task has not landed is skipped with
// its number.
public sealed class SimpleFormatsAcceptanceTests
{
    [Fact(Skip = "Task 17")]
    public void A1_CorporaDecodeLikeTheirReferences() { }

    [Fact(Skip = "Task 30")]
    public void A2_SuitesGiveTheirRecordedOutcomes() { }

    [Fact(Skip = "Task 17")]
    public void A3_IdentifyAgreesWithDecode() { }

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

    [Fact(Skip = "Task 20")]
    public void A5_BmpIccProfileRoundTrips()
    {
        var icc = new BmpIccTests();
        icc.An_embedded_profile_is_reported_by_Identify_and_Decode();
        icc.A_profile_over_MaxMetadataBytes_throws_before_it_is_read();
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

    [Fact(Skip = "Task 17")]
    public void A11_DamagedInputRecoversWithWarnings() { }

    [Fact(Skip = "Task 17")]
    public void A12_MalformedInputIsRefused() { }

    [Fact(Skip = "Task 17")]
    public void A13_LimitsRefuseBeforeAllocation() { }

    [Fact]
    public void A14_IconFramesAreOrderedBestFirst()
    {
        var directory = new IconDirectoryTests();
        directory.Entries_are_listed_in_file_order_with_best_first_frames();
        directory.Equal_entries_keep_directory_order();
        new IcoDecodeTests().Frames_come_best_first_at_their_own_sizes();
    }

    [Fact(Skip = "Task 25")]
    public void A15_CancellationEndsEveryLoop() { }

    [Fact(Skip = "Task 26")]
    public void A16_FailuresAreTyped() { }

    [Fact(Skip = "Task 17")]
    public void A17_DefaultRegistryDetectsEachFormat() { }

    [Fact(Skip = "Task 20")]
    public void A18_BmpEncodeRoundTrips() { }

    [Fact(Skip = "Task 21")]
    public void A19_IconEncodeRoundTrips() { }

    [Fact(Skip = "Task 23")]
    public void A20_TgaAndPnmEncodeRoundTrip() { }

    [Fact(Skip = "Task 25")]
    public void A21_QoiEncodeEqualsTheReference() { }

    [Fact(Skip = "Task 25")]
    public void A22_EncodeCorporaMatchTheirHashes() { }

    [Fact(Skip = "Task 25")]
    public void A23_InvalidOptionsAndFramesAreRefused() { }

    [Fact(Skip = "Task 17")]
    public void A24_ParallelDecodesAgree() { }

    [Fact(Skip = "Task 30")]
    public void A25_FuzzTargetsAreRegisteredAndClean() { }

    [Fact(Skip = "Task 27")]
    public void A26_BenchRowsRunExact() { }

    [Fact(Skip = "Task 22")]
    public void A27_PaletteEnumsAreShared() { }

    [Fact(Skip = "Task 28")]
    public void A28_AotChecksRun() { }

    [Fact(Skip = "Task 29")]
    public void A29_NoProjectNoNativeImportNoWarning() { }

    [Fact(Skip = "Task 29")]
    public void A30_PublicApiIsDocumented() { }

    [Fact(Skip = "Task 17")]
    public void A31_EngineOpensEachFormat() { }

    [Fact(Skip = "Task 30")]
    public void A32_Win32SuiteAndWicParity() { }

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

    [Fact(Skip = "Task 25")]
    public void A34_AFailedEncodeWritesNothing() { }

    [Fact(Skip = "Task 17")]
    public void A35_FormatsHoldIdsExtensionsAndMimeTypes() { }

    [Fact(Skip = "Task 25")]
    public void A36_EncodedBytesFollowTheRleAndFooterRules() { }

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
        nested.The_request_does_not_reach_the_payload();
        nested.A_cut_jpeg_payload_passes_its_warning_through();
        new IcoDecodeTests().A_corrupt_png_entry_fails_its_own_frame();
    }
}
