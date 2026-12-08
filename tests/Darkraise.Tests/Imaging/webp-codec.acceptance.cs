using Darkraise.AotTests;
using Darkraise.Imaging.Tests.Architecture;
using Darkraise.Imaging.Tests.Codecs.WebP;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.Imaging.Tests.Fuzzing;
using Darkraise.Tests.Aot;
using Darkraise.Tests.Benchmarks;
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

    [Fact]
    public void A9_CancellationEndsEveryPass()
    {
        new WebPChunkWalkerTests().Walk_checks_cancellation();
        new Vp8LDecoderTests().Checks_cancellation();
        new Vp8LTransformTests().Transform_cancellation();
        new Vp8ReconstructionTests().Macroblock_row_cancellation();
        new WebPAlphaDecoderTests().Unfilter_cancellation();
        new WebPDecodeTests().Composite_cancellation();
        new Vp8LEncoderEntropyTests().Cancellation();
        new Vp8LEncoderTests().Transform_search_cancellation();
        new Vp8EncoderAnalysisTests().Cancellation_per_macroblock_row();
        var coding = new Vp8EncoderTests();
        foreach ((int effort, int passes) in (ReadOnlySpan<(int, int)>)[(0, 3), (2, 3), (4, 2), (6, 2)])
            coding.Coding_pass_cancellation(effort, passes);
        new WebPAnimEncoderTests().Encoder_cancellation();
    }

    [Fact]
    public void A10_FailuresAreTyped()
    {
        var tests = new WebPDecodeTargetTests(TestContext.Current.TestOutputHelper!);
        foreach (TheoryDataRow<string> input in WebPDecodeTargetTests.SeedsAndDamagedCases())
            tests.Seeds_and_damaged_cases_fail_only_as_expected(input.Data);
    }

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

    [Fact]
    public void A13_LoopCountAndDelaysRoundTrip()
    {
        var walker = new WebPChunkWalkerTests();
        var encoder = new WebPAnimEncoderTests();
        foreach ((int loopCount, int delayMs) in (ReadOnlySpan<(int, int)>)[(0, 0), (1, 1), (65_535, 16_777_215)])
        {
            walker.Identify_reports_animation_loop_and_still(loopCount);
            encoder.Loop_and_delays_round_trip(loopCount, delayMs);
        }
    }

    [Fact]
    public async Task A14_MetadataRoundTrips()
    {
        var walk = new WebPMetadataTests();
        walk.Chunks_reported_byte_exact(false);
        walk.Chunks_reported_byte_exact(true);
        foreach (var row in WebPMetadataTests.Orientations())
        {
            var (orientation, little) = row.Data;
            walk.Orientation_from_exif(orientation, little);
        }
        var mux = new WebPMuxWriterTests();
        foreach (var row in WebPMuxWriterTests.Stills())
        {
            var (lossless, lastAlpha) = row.Data;
            mux.Metadata_round_trip(lossless, lastAlpha);
        }
        mux.Orientation_without_exif();
        var registry = new WebPRegistryTests();
        await registry.Export_carries_exif_and_xmp(false);
        await registry.Export_carries_exif_and_xmp(true);
    }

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

    [Fact]
    public void A16_AnimationsEncodeLikeLibwebp()
    {
        var conformance = new EncodeConformanceTests();
        var encoder = new WebPAnimEncoderTests();
        foreach (TheoryDataRow<string> row in WebPAnimEncoderTests.AnimCases())
        {
            conformance.WebP_encodes_to_its_recorded_hash(row.Data);
            encoder.Listing_matches_libwebp(row.Data);
        }
        encoder.All_identical_frames_become_a_still();
        new EncodeConformanceManifestTests().WebP_has_no_pending_case();
    }

    [Fact]
    public void A17_LosslessEncodeIsExact()
    {
        var tests = new Vp8LEncoderTests();
        foreach (TheoryDataRow<int, bool, string> row in Vp8LEncoderTests.RoundTripCases())
            tests.Lossless_round_trip(row.Data.Item1, row.Data.Item2, row.Data.Item3);
        tests.Corpus_uses_every_tool();
    }

    // benchmark.webp is a milestone asset no push fetches; gate 6's corpus=true dispatch runs this.
    [Fact]
    [Trait("Category", "Corpus")]
    public void A18_SizeTargetsOnBenchmarkCorpus() => new WebPSizeTargetTests().Sizes_within_targets();

    [Fact]
    public void A19_SpriteAnimationEncodesSubRectangles() => new WebPAnimEncoderTests().Sprite_animation();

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

    [Fact]
    public void A21_RewrittenBufferEncodesAsPulled() => new WebPAnimEncoderTests().Buffer_rewritten_between_frames();

    // The other legs are the Task 36 dispatches: windows=true, macos=true and the aot=true NativeAOT runs.
    [Fact]
    public void A22_EncodesHashAlikeOnEveryLeg()
    {
        var conformance = new EncodeConformanceTests();
        foreach (TheoryDataRow<string> row in EncodeConformanceTests.WebPCases())
            conformance.WebP_encodes_to_its_recorded_hash(row.Data);
        new CheckRegistryTests().Every_check_passes_under_the_jit("Imaging/Codecs/WebP", "WebP encodes give pinned hashes");
    }

    [Fact]
    public void A23_ParallelDecodesAgree() => new WebPConformanceTests().Parallel_equals_serial();

    [Fact]
    public void A24_FuzzTargetRuns()
    {
        var tests = new WebPDecodeTargetTests(TestContext.Current.TestOutputHelper!);
        tests.Selector_chooses_every_frame_or_one();
        tests.Registered_with_its_store();
        foreach (string row in new[] { "frame count", "animation", "format" })
        {
            tests.Disagreement_is_a_violation(row, 0);
            tests.Disagreement_is_a_violation(row, 1);
        }
        tests.Disagreement_is_a_violation("frame order", 0);
        tests.Disagreement_is_a_violation("later frame", 0);
        tests.Disagreement_is_a_violation("extra frame", 0);
        tests.Disagreement_is_a_violation("missing frame", 0);
        // Last: in a Debug build the timing bound skips the fact.
        foreach (TheoryDataRow<string> seed in WebPDecodeTargetTests.WorstSeeds())
            tests.Worst_seed_runs_under_two_seconds(seed.Data);
    }

    [Fact]
    public Task A25_BenchRowsRun() => new BenchRowsTests().WebP_rows_are_declared_and_run();

    // The native half is darkraise-aot under --expect v128 and, at x86-64-v3, --expect v128,v256 (Task 36's CI). No VP8
    // kernel has a 256-bit twin (Task 14's ruling, register row 18), so the 256-bit clause holds vacuously: the
    // v128,v256 legs run each kernel's 128-bit twin.
    [Fact]
    public void A26_NativeAotChecksRun()
    {
        var registry = new CheckRegistryTests();
        foreach (Check check in CheckRegistry.All.Where(c => c.Module == "Imaging/Codecs/WebP"))
            registry.Every_check_passes_under_the_jit(check.Module, check.Name);
        registry.The_module_checks_exist();
        var modules = new ModuleGuardTests();
        modules.Every_module_folder_has_a_check();
        modules.Every_codec_in_core_is_checked();
        new SimdGuardTests().Every_kernel_has_an_arm_path_two_widths_and_a_check();
    }

    // Zero warnings is the build itself: Darkraise.csproj keeps TreatWarningsAsErrors at latest-recommended.
    [Fact]
    public void A27_NoProjectNoImportNoWarning()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "tools", "gates", "src-projects.txt")))
            root = Path.GetDirectoryName(root)!;
        string[] listed =
        [
            .. File.ReadAllLines(Path.Combine(root, "tools", "gates", "src-projects.txt")).Where(l => l.Length > 0),
        ];
        string[] projects =
        [
            .. Directory
                .GetFiles(Path.Combine(root, "src"), "*.csproj", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
                .Order(StringComparer.Ordinal),
        ];
        Assert.Equal(listed.Order(StringComparer.Ordinal), projects);
        new Darkraise.Tests.Portability.CorePortabilityTests().CoreAssembly_DeclaresNoPlatformInvokeMethods();
        new WebPMathGuardTests().No_forbidden_maths_member();
    }

    [Fact]
    public void A28_PublicApiDocumented()
    {
        var docs = new CodecDocumentationTests();
        docs.EveryPublicMember_IsDocumented();
        docs.ReadmeSample_IsTheRunnableMethod("## WebP", "webp");
        docs.ReadmeWebPSample();
    }

    [Fact]
    public Task A29_DocumentManagerOpensWebP() => new WebPConformanceTests().DocumentManager_opens_webp();

    [Fact]
    public async Task A30_DefaultRegistryHandlesWebP()
    {
        var registry = new WebPRegistryTests();
        registry.Default_registry_ships_webp();
        await registry.Export_carries_exif_and_xmp(false);
        await registry.Export_carries_exif_and_xmp(true);
    }

    [Fact]
    public Task A31_EditorExportListsWebP() => new WebPRegistryTests().Default_registry_encodes_for_the_editor();

    [Fact]
    public void A32_PortedFilesCarryOriginHeaders()
    {
        new WebPOriginHeaderTests().Every_ported_file_has_its_header();
        var headers = new PortedFileHeaderTests();
        headers.Every_ported_file_carries_its_origin();
        headers.Every_origin_header_is_complete_and_noticed();
    }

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

    [Fact]
    public void A34_OldApiIsNotPublic()
    {
        var surface = new WebPPublicSurfaceTests();
        surface.Only_codec_and_options_are_public();
        surface.Changelog_names_the_replacement();
    }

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
