using Darkraise.Imaging.Tests.Architecture;
using Darkraise.Imaging.Tests.Codecs;
using Xunit;

namespace Darkraise.Imaging.Tests;

// Acceptance tests for the PNG and APNG spec (docs/dforge/specs/2026-12-02-png-apng-design.md), one fact per statement
// (A<n> -> A<n>_...), each calling the tests that prove it; a fact whose task has not landed is skipped with its number.
public sealed class PngApngAcceptanceTests
{
    [Fact(Skip = "Task 11")]
    public void A1_PngCorpusStillDecodes() { }

    [Fact(Skip = "Task 11")]
    public void A2_AnimatedCorpusDecodes() { }

    [Fact(Skip = "Task 11")]
    public void A3_FallbackCorpusDecodes() { }

    [Fact(Skip = "Task 10")]
    public void A4_IdentifyReadsNoFrameData() { }

    [Fact(Skip = "Task 10")]
    public void A5_IdatOutsideAndOneFrame() { }

    [Fact(Skip = "Task 10")]
    public void A6_DisposeBlendHandComputed() { }

    [Fact(Skip = "Task 10")]
    public void A7_FrameSinkAndRegion() { }

    [Fact(Skip = "Task 10")]
    public void A8_LimitsBeforeAllocation() { }

    [Fact(Skip = "Task 10")]
    public void A9_CancellationCheckPoints() { }

    [Fact(Skip = "Task 19")]
    public void A10_RefusalsAndFuzzSeedsTyped() { }

    [Fact(Skip = "Task 15")]
    public void A11_AutomaticFormChoice() { }

    [Fact(Skip = "Task 18")]
    public void A12_EncodeCorpusHashes() { }

    [Fact(Skip = "Task 15")]
    public void A13_EveryFormRoundTrips() { }

    [Fact(Skip = "Task 16")]
    public void A14_EncodeErrorsWriteNothing() { }

    [Fact(Skip = "Task 16")]
    public void A15_AnimationEncode() { }

    [Fact(Skip = "Task 17")]
    public void A16_MetadataEncode() { }

    [Fact(Skip = "Task 16")]
    public void A17_OneFrameWritesNoAnimation() { }

    [Fact(Skip = "Task 10")]
    public void A18_ParallelDecodesEqualSerial() { }

    [Fact]
    public void A19_DefaultDecodeFrames()
    {
        var tests = new DefaultDecodeFramesTests();
        tests.StillCodec_DeliversFrameZeroWithZeroDelay();
        tests.StillCodec_SinkDeclinesFrameZero_ReturnsIdentify();
        tests.MultiFrameCodecWithoutOverride_Throws();
    }

    [Fact(Skip = "Task 19")]
    public void A20_FuzzTarget() { }

    [Fact(Skip = "Task 10")]
    public void A21_ExifOrientation() { }

    [Fact(Skip = "Task 14")]
    public void A22_Win32UiGoldens() { }

    [Fact(Skip = "Task 10")]
    public void A23_BrokenAnimationOpens() { }

    [Fact(Skip = "Task 20")]
    public void A24_BenchRows() { }

    [Fact(Skip = "Task 21")]
    public void A25_NativeAotChecks() { }

    [Fact(Skip = "Task 22")]
    public void A26_NoProjectNoImportNoWarning() { }

    [Fact(Skip = "Task 22")]
    public void A27_DocumentedAndReadmeSample() { }

    [Fact]
    public void A28_PortedBlendHeader()
    {
        var tests = new PortedFileHeaderTests();
        tests.Every_ported_file_carries_its_origin();
        tests.Every_origin_header_is_complete_and_noticed();
    }

    [Fact(Skip = "Task 11")]
    public void A29_IdentifyAgreesWithDecode() { }

    [Fact(Skip = "Task 10")]
    public void A30_FramePastCountThrows() { }

    [Fact(Skip = "Task 14")]
    public void A31_CallerBytesUnchanged() { }

    [Fact]
    public void A32_AnimationInfoEquality()
    {
        var tests = new AnimationInfoTests();
        tests.Equal_DelayListsInDifferentInstances_AreEqualAndHashAlike();
        tests.ImageInfo_AnimationDefaultsToNull();
    }

    [Fact(Skip = "Task 17")]
    public void A33_PreserveMetadataExport() { }
}
