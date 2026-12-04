using Darkraise.Imaging.Tests.Codecs.Gif;
using Xunit;

namespace Darkraise.Imaging.Tests;

// Acceptance tests for the GIF codec spec (docs/dforge/specs/2026-12-03-gif-codec-design.md), one fact per statement
// (A<n> -> A<n>_...), each calling the tests that prove it; a fact whose task has not landed is skipped with its number.
public sealed class GifCodecAcceptanceTests
{
    [Fact(Skip = "Task 8")]
    public void A1_CorpusDecodesLikeLibnsgif() { }

    [Fact(Skip = "Task 8")]
    public void A2_IdentifyAgreesWithDecode() { }

    [Fact(Skip = "Task 7")]
    public void A3_DisposalsHandComputed() { }

    [Fact]
    public void A4_InterlaceMatchesSequential()
    {
        var frames = new GifFrameDecoderTests();
        foreach (var row in GifFrameDecoderTests.Heights)
            frames.Interlaced_equals_sequential(row.Data);
    }

    [Fact(Skip = "Task 7")]
    public void A5_DamagedFilesRecover() { }

    [Fact(Skip = "Task 7")]
    public void A6_RefusalsAndVersions() { }

    [Fact]
    public void A7_CodeSizeOutOfRange()
    {
        var frames = new GifFrameDecoderTests();
        foreach (var row in GifFrameDecoderTests.OutOfRangeCodeSizes)
            frames.Code_size_out_of_range_is_corrupt_frame_data(row.Data);
    }

    [Fact(Skip = "Task 7")]
    public void A8_LimitsBeforeAllocation() { }

    [Fact(Skip = "Task 7")]
    public void A9_CancellationCheckPoints() { }

    [Fact(Skip = "Task 19")]
    public void A10_FailuresAreTyped() { }

    [Fact(Skip = "Task 7")]
    public void A11_FrameDeliveryContract() { }

    [Fact(Skip = "Task 8")]
    public void A12_FramePastCountRefused() { }

    [Fact(Skip = "Task 7")]
    public void A13_DelaysAsStored() { }

    [Fact(Skip = "Task 14")]
    public void A14_MetadataRoundTrip() { }

    [Fact(Skip = "Task 13")]
    public void A15_ExactPathRoundTrips() { }

    [Fact(Skip = "Task 12")]
    public void A16_FrameOptimisation() { }

    [Fact(Skip = "Task 11")]
    public void A17_QuantizersAndDithers() { }

    [Trait("Category", "Corpus")]
    [Fact(Skip = "Task 10")]
    public void A18_WuBeatsMedianCut() { }

    [Fact(Skip = "Task 13")]
    public void A19_PaletteModes() { }

    [Fact(Skip = "Task 13")]
    public void A20_OptionsAndFramesRefused() { }

    [Fact(Skip = "Task 9")]
    public void A21_LoopCountWrites() { }

    [Fact(Skip = "Task 16")]
    public void A22_EncodeCorpusHashes() { }

    [Fact(Skip = "Task 8")]
    public void A23_ConcurrentDecodes() { }

    [Trait("Category", "Timing")]
    [Fact(Skip = "Task 19")]
    public void A24_FuzzTarget() { }

    [Fact(Skip = "Task 18")]
    public void A25_BenchRows() { }

    [Fact(Skip = "Task 20")]
    public void A26_NativeAotChecks() { }

    [Fact(Skip = "Task 22")]
    public void A27_NoProjectNoImportNoWarning() { }

    [Fact(Skip = "Task 22")]
    public void A28_DocumentedWithSample() { }

    [Fact(Skip = "Task 8")]
    public void A29_EditorOpensGif() { }

    [Fact(Skip = "Task 21")]
    public void A30_WindowsRouting() { }

    [Fact(Skip = "Task 9")]
    public void A31_EditorExportUnchanged() { }

    [Fact(Skip = "Task 8")]
    public void A32_DisposeToTransparent() { }

    [Fact]
    public void A33_LoopCountMapping()
    {
        var walk = new GifBlockReaderTests();
        foreach (var row in GifBlockReaderTests.LoopRows)
        {
            var (block, count, loopCount) = row.Data;
            walk.Identify_reports_animation_and_loop(block, count, loopCount);
        }
    }

    [Fact(Skip = "Task 13")]
    public void A34_BufferRewrittenBetweenFrames() { }

    [Fact(Skip = "Task 14")]
    public void A35_XmpWithNulRefused() { }

    [Fact(Skip = "Task 12")]
    public void A36_ExactMaxColorsRegion() { }

    [Fact(Skip = "Task 7")]
    public void A37_TruncationPoints() { }

    [Fact(Skip = "Task 10")]
    public void A38_WuOriginHeader() { }

    [Fact(Skip = "Task 12")]
    public void A39_Rgba8AndBgra8() { }
}
