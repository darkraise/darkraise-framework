using Darkraise.Imaging.Tests.Codecs.WebP;
using Xunit;

namespace Darkraise.Imaging.Tests;

// Acceptance tests for the WebP codec spec (docs/dforge/specs/2026-12-05-webp-codec-design.md), one fact per statement
// (A<n> -> A<n>_...), each calling the tests that prove it; a fact whose task has not landed is skipped with its number.
public sealed class WebPCodecAcceptanceTests
{
    [Fact(Skip = "Task 16")]
    public void A1_CorpusDecodesLikeLibwebp() { }

    [Fact(Skip = "Task 16")]
    public void A2_SuiteDecodesLikeLibwebp() { }

    [Fact(Skip = "Task 16")]
    public void A3_IdentifyAgreesWithDecode() { }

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

    [Fact(Skip = "Task 16")]
    public void A8_LimitsRefuseBeforeAllocation() { }

    [Fact(Skip = "Task 28")]
    public void A9_CancellationEndsEveryPass() { }

    [Fact(Skip = "Task 33")]
    public void A10_FailuresAreTyped() { }

    [Fact]
    public void A11_FrameSelectionAndRegion() => new WebPDecodeTests().Frame_selection_and_region();

    [Fact(Skip = "Task 16")]
    public void A12_FramePastCountIsOutOfRange() { }

    [Fact(Skip = "Task 28")]
    public void A13_LoopCountAndDelaysRoundTrip() { }

    [Fact(Skip = "Task 30")]
    public void A14_MetadataRoundTrips() { }

    [Fact(Skip = "Task 27")]
    public void A15_StillsEncodeLikeLibwebp() { }

    [Fact(Skip = "Task 28")]
    public void A16_AnimationsEncodeLikeLibwebp() { }

    [Fact(Skip = "Task 23")]
    public void A17_LosslessEncodeIsExact() { }

    [Fact(Skip = "Task 31")]
    public void A18_SizeTargetsOnBenchmarkCorpus() { }

    [Fact(Skip = "Task 28")]
    public void A19_SpriteAnimationEncodesSubRectangles() { }

    [Fact(Skip = "Task 20")]
    public void A20_EncoderOptionsRefuseOutOfRange() { }

    [Fact(Skip = "Task 28")]
    public void A21_RewrittenBufferEncodesAsPulled() { }

    [Fact(Skip = "Task 34")]
    public void A22_EncodesHashAlikeOnEveryLeg() { }

    [Fact(Skip = "Task 16")]
    public void A23_ParallelDecodesAgree() { }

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

    [Fact(Skip = "Task 16")]
    public void A29_DocumentManagerOpensWebP() { }

    [Fact(Skip = "Task 30")]
    public void A30_DefaultRegistryHandlesWebP() { }

    [Fact(Skip = "Task 30")]
    public void A31_EditorExportListsWebP() { }

    [Fact(Skip = "Task 35")]
    public void A32_PortedFilesCarryOriginHeaders() { }

    [Fact(Skip = "Task 27")]
    public void A33_Rgba8EncodesLikeBgra8() { }

    [Fact(Skip = "Task 29")]
    public void A34_OldApiIsNotPublic() { }

    [Fact]
    public void A35_TruncationPointsMatchRecord()
    {
        var decode = new WebPDecodeTests();
        foreach (var row in WebPDecodeTests.TruncationPoints())
            decode.Truncation_points_end_to_end(row.Data);
    }

    [Fact(Skip = "Task 25")]
    public void A36_EveryEffortDecodesLikeLibwebp() { }
}
