using Darkraise.Imaging.Tests.Codecs.WebP;
using Darkraise.Imaging.Tests.Conformance;
using Xunit;

namespace Darkraise.Imaging.Tests;

// Acceptance tests for the WebP codec spec (docs/dforge/specs/2026-12-05-webp-codec-design.md), one fact per statement
// (A<n> -> A<n>_...), each calling the tests that prove it; a fact whose task has not landed is skipped with its number.
public sealed class WebPCodecAcceptanceTests
{
    [Fact]
    public void A1_CorpusDecodesLikeLibwebp()
    {
        var guard = new WebPManifestGuardTests();
        foreach (var row in WebPManifestGuardTests.GroupsAndRows())
            guard.Every_group_has_a_case(row.Data);
        guard.Damaged_cases_carry_only_decodable_warnings();
        guard.Frames_rows_carry_delay_ticks();
        new WebPConformanceTests().Manifest_has_no_pending_mark();
        var conformance = new ConformanceTests();
        foreach (var row in ConformanceTests.Cases())
        {
            var (format, id) = row.Data;
            if (format == "webp")
                conformance.Case(format, id);
        }
    }

    // The local half; the corpus=true dispatch of Task 36 runs it on CI.
    [Fact]
    public void A2_SuiteDecodesLikeLibwebp() => new WebPConformanceTests().Suite_local_half();

    [Fact]
    public void A3_IdentifyAgreesWithDecode()
    {
        var tests = new WebPConformanceTests();
        foreach (var row in WebPConformanceTests.DecodeCases())
            tests.Identify_agrees_with_decode(row.Data);
        new WebPChunkWalkerTests().Identify_reads_no_bitstream();
    }

    [Fact]
    public void A4_FiltersAndCompositingHandComputed()
    {
        var alpha = new WebPAlphaDecoderTests();
        foreach (var row in WebPAlphaDecoderTests.Filters())
            alpha.Each_filter_hand_computed(row.Data.Item1, row.Data.Item2);
        var decode = new WebPDecodeTests();
        foreach (var row in WebPDecodeTests.CompositingCases())
            decode.Blend_and_dispose_pairs(row.Data);
    }

    [Fact]
    public void A5_CutInputKeepsDecodedRows() => new WebPDecodeTests().Cut_still_and_animation();

    [Fact]
    public void A6_CorruptFrameDeliversCanvas() => new WebPDecodeTests().Corrupt_later_frame_is_counted();

    [Fact]
    public void A7_MalformedInputIsRefused()
    {
        var decode = new WebPDecodeTests();
        foreach (var row in WebPDecodeTests.Sevens())
            decode.Refusals_and_frame_zero(row.Data);
    }

    [Fact]
    public void A8_LimitsRefuseBeforeAllocation()
    {
        var walker = new WebPChunkWalkerTests();
        walker.Limits_before_allocation();
        walker.Chunks_past_one_buffer_are_refused();
        var metadata = new WebPMetadataTests();
        metadata.Metadata_limit();
        metadata.Duplicates_first_kept();
        new Vp8LDecoderTests().Huffman_group_bound_before_building();
        var decode = new WebPDecodeTests();
        decode.Decode_buffers_charged();
        decode.Full_canvas_frames_under_default_limits();
        decode.Canvas_past_array_max_length();
        new WebPConformanceTests().Unbounded_frame_limit_opens_every_case();
    }

    [Fact(Skip = "Task 28")]
    public void A9_CancellationEndsEveryPass() { }

    [Fact(Skip = "Task 33")]
    public void A10_FailuresAreTyped() { }

    [Fact]
    public void A11_FrameSelectionAndRegion() => new WebPDecodeTests().Frame_selection_and_region();

    [Fact]
    public void A12_FramePastCountIsOutOfRange()
    {
        var tests = new WebPConformanceTests();
        foreach (var row in WebPConformanceTests.PastCount())
        {
            var (call, frame) = row.Data;
            tests.Frame_out_of_range(call, frame);
        }
    }

    [Fact(Skip = "Task 28")]
    public void A13_LoopCountAndDelaysRoundTrip() { }

    [Fact(Skip = "Task 30")]
    public void A14_MetadataRoundTrips() { }

    [Fact]
    public void A15_StillsEncodeLikeLibwebp()
    {
        var conformance = new EncodeConformanceTests();
        foreach (string id in WebPMuxWriterTests.StillCases())
            conformance.WebP_encodes_to_its_recorded_hash(id);
        var lossless = new Vp8LEncoderTests();
        foreach (TheoryDataRow<string> row in Vp8LEncoderTests.StageCases())
            lossless.Transform_stage_matches_libwebp(row.Data);
        var lossy = new Vp8EncoderTests();
        foreach (TheoryDataRow<string> row in Vp8EncoderTests.StageCases())
            lossy.Final_stage_matches_libwebp(row.Data);
        var alpha = new WebPAlphaEncoderTests();
        foreach (TheoryDataRow<string> row in WebPAlphaEncoderTests.AlphaCases())
            alpha.Payload_matches_libwebp(row.Data);
    }

    [Fact(Skip = "Task 28")]
    public void A16_AnimationsEncodeLikeLibwebp() { }

    [Fact]
    public void A17_LosslessEncodeIsExact()
    {
        var tests = new Vp8LEncoderTests();
        foreach (TheoryDataRow<int, bool, string> row in Vp8LEncoderTests.RoundTripCases())
            tests.Lossless_round_trip(row.Data.Item1, row.Data.Item2, row.Data.Item3);
        tests.Corpus_uses_every_tool();
    }

    [Fact(Skip = "Task 31")]
    public void A18_SizeTargetsOnBenchmarkCorpus() { }

    [Fact(Skip = "Task 28")]
    public void A19_SpriteAnimationEncodesSubRectangles() { }

    [Fact]
    public void A20_EncoderOptionsRefuseOutOfRange()
    {
        var options = new WebPEncoderOptionsTests();
        foreach ((string property, int value) in OutOfRange)
            options.Out_of_range_refused(property, value);
        var entry = new WebPEncodeEntryTests();
        foreach (string refusal in Refusals)
            entry.Refusals_write_nothing(refusal);
    }

    private static readonly (string Property, int Value)[] OutOfRange =
    [
        ("Quality", -1),
        ("Quality", 101),
        ("Effort", -1),
        ("Effort", 7),
        ("LoopCount", -1),
        ("LoopCount", 65_536),
        ("MaxKeyframeDistance", -1),
    ];

    private static readonly string[] Refusals =
    [
        "an empty sequence",
        "a second frame of another size",
        "a second frame of another format",
        "a Gray8 frame",
        "a side of 16,384",
        "a delay of -1 ms",
        "a delay of 16,777,216 ms",
    ];

    [Fact(Skip = "Task 28")]
    public void A21_RewrittenBufferEncodesAsPulled() { }

    [Fact(Skip = "Task 34")]
    public void A22_EncodesHashAlikeOnEveryLeg() { }

    [Fact]
    public void A23_ParallelDecodesAgree() => new WebPConformanceTests().Parallel_equals_serial();

    [Fact(Skip = "Task 33")]
    public void A24_FuzzTargetRuns() { }

    [Fact(Skip = "Task 32")]
    public void A25_BenchRowsRun() { }

    [Fact(Skip = "Task 34")]
    public void A26_NativeAotChecksRun() { }

    [Fact(Skip = "Task 35")]
    public void A27_NoProjectNoImportNoWarning() { }

    [Fact(Skip = "Task 35")]
    public void A28_PublicApiDocumented() { }

    [Fact]
    public Task A29_DocumentManagerOpensWebP() => new WebPConformanceTests().DocumentManager_opens_webp();

    [Fact(Skip = "Task 30")]
    public void A30_DefaultRegistryHandlesWebP() { }

    [Fact(Skip = "Task 30")]
    public void A31_EditorExportListsWebP() { }

    [Fact(Skip = "Task 35")]
    public void A32_PortedFilesCarryOriginHeaders() { }

    [Fact]
    public void A33_Rgba8EncodesLikeBgra8()
    {
        var tests = new WebPMuxWriterTests();
        foreach (TheoryDataRow<bool, byte> row in WebPMuxWriterTests.Stills())
            tests.Rgba_equals_bgra(row.Data.Item1, row.Data.Item2);
        var conformance = new EncodeConformanceTests();
        foreach (string id in WebPMuxWriterTests.StillCases().Where(id => id.StartsWith("rgba-bgra-", StringComparison.Ordinal)))
            conformance.WebP_encodes_to_its_recorded_hash(id);
    }

    [Fact(Skip = "Task 29")]
    public void A34_OldApiIsNotPublic() { }

    [Fact]
    public void A35_TruncationPointsMatchRecord()
    {
        var decode = new WebPDecodeTests();
        foreach (var row in WebPDecodeTests.TruncationPoints())
            decode.Truncation_points_end_to_end(row.Data);
    }

    [Fact]
    public void A36_EveryEffortDecodesLikeLibwebp()
    {
        var tests = new WebPEncodeEffortTests();
        foreach (TheoryDataRow<int, bool> row in WebPEncodeEffortTests.EffortCases())
            tests.Every_effort_encodes_and_decodes(row.Data.Item1, row.Data.Item2);
    }
}
