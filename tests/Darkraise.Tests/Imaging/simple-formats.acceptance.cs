using Darkraise.Imaging.Tests.Codecs.Bmp;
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

    [Fact(Skip = "Task 13")]
    public void A6_IconFramesDirectoryAndHotspots() { }

    [Fact(Skip = "Task 13")]
    public void A7_IconAlphaFromMaskOrStoredAlpha() { }

    [Fact(Skip = "Task 14")]
    public void A8_TgaVariantsHandComputed() { }

    [Fact(Skip = "Task 15")]
    public void A9_PnmVariantsHandComputed() { }

    [Fact(Skip = "Task 16")]
    public void A10_QoiChunksHandComputed() { }

    [Fact(Skip = "Task 17")]
    public void A11_DamagedInputRecoversWithWarnings() { }

    [Fact(Skip = "Task 17")]
    public void A12_MalformedInputIsRefused() { }

    [Fact(Skip = "Task 17")]
    public void A13_LimitsRefuseBeforeAllocation() { }

    [Fact(Skip = "Task 13")]
    public void A14_IconFramesAreOrderedBestFirst() { }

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

    [Fact(Skip = "Task 16")]
    public void A33_QoiPortCarriesItsOrigin() { }

    [Fact(Skip = "Task 25")]
    public void A34_AFailedEncodeWritesNothing() { }

    [Fact(Skip = "Task 17")]
    public void A35_FormatsHoldIdsExtensionsAndMimeTypes() { }

    [Fact(Skip = "Task 25")]
    public void A36_EncodedBytesFollowTheRleAndFooterRules() { }

    [Fact(Skip = "Task 13")]
    public void A37_IconEntrySizesAndRegions() { }

    [Fact(Skip = "Task 13")]
    public void A38_NestedPayloadsAreChecked() { }
}
