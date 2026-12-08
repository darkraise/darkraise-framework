using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Tests.Architecture;
using Darkraise.Imaging.Tests.Codecs.Gif;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.Imaging.Tests.Formats.Gif;
using Darkraise.Imaging.Tests.Fuzzing;
using Darkraise.Tests.Aot;
using Xunit;

namespace Darkraise.Imaging.Tests;

// Acceptance tests for the GIF codec spec (docs/dforge/specs/2026-12-03-gif-codec-design.md), one fact per statement
// (A<n> -> A<n>_...), each calling the tests that prove it; a fact whose task has not landed is skipped with its number.
public sealed class GifCodecAcceptanceTests
{
    [Fact]
    public void A1_CorpusDecodesLikeLibnsgif()
    {
        new GifManifestGuardTests().Manifest_covers_every_group();
        var conformance = new ConformanceTests();
        foreach (var row in ConformanceTests.Cases())
        {
            var (format, id) = row.Data;
            if (format == "gif")
                conformance.Case(format, id);
        }
    }

    [Fact]
    public void A2_IdentifyAgreesWithDecode() => new GifManifestGuardTests().Identify_agrees_with_decode_on_every_case();

    [Fact]
    public void A3_DisposalsHandComputed()
    {
        var decode = new GifDecodeTests();
        foreach (var row in GifDecodeTests.DisposalPairs())
        {
            var (a, b, transparent) = row.Data;
            decode.Disposal_pairs_hand_computed(a, b, transparent);
        }
        decode.Restore_previous_over_a_cleared_region();
        decode.Restore_previous_on_frame_0_restores_transparent(3);
        decode.Restore_previous_on_frame_0_restores_transparent(4);
    }

    [Fact]
    public void A4_InterlaceMatchesSequential()
    {
        var frames = new GifFrameDecoderTests();
        foreach (var row in GifFrameDecoderTests.Heights)
            frames.Interlaced_equals_sequential(row.Data);
    }

    [Fact]
    public void A5_DamagedFilesRecover()
    {
        var decode = new GifDecodeTests();
        foreach (string name in new[] { "cut-in-frame-3", "invalid-code-frame-2", "unknown-block-after-1", "no-trailer" })
            decode.Damage_recovers(name);
    }

    [Fact]
    public void A6_RefusalsAndVersions()
    {
        new GifDecodeTests().Damage_recovers("only-frame-cut");
        var walk = new GifBlockReaderTests();
        foreach (var row in GifBlockReaderTests.RefusalRows())
        {
            var (name, file, exception) = row.Data;
            walk.Refusals(name, file, exception);
        }
    }

    [Fact]
    public void A7_CodeSizeOutOfRange()
    {
        var frames = new GifFrameDecoderTests();
        foreach (var row in GifFrameDecoderTests.OutOfRangeCodeSizes)
            frames.Code_size_out_of_range_is_corrupt_frame_data(row.Data);
    }

    [Fact]
    public void A8_LimitsBeforeAllocation()
    {
        var walk = new GifBlockReaderTests();
        foreach (string limit in new[] { "frames", "screen-width", "screen-height", "descriptor-pixels" })
            walk.Limits_before_allocation(limit);
        var metadata = new GifMetadataDecodeTests();
        metadata.Metadata_over_the_limit_throws_before_growing("xmp", 2_000, 0);
        metadata.Metadata_over_the_limit_throws_before_growing("icc", 0, 2_000);
        metadata.Metadata_over_the_limit_throws_before_growing("sum", 1_200, 1_200);
        metadata.Second_xmp_is_skipped_without_allocation();
        var decode = new GifDecodeTests();
        decode.Limits_charge_one_copy();
        decode.Limits_refuse_before_the_canvas_is_allocated();
        decode.Limits_refuse_a_canvas_past_one_buffer();
        decode.Limits_charge_only_the_frames_a_decode_reaches();
    }

    [Fact]
    public void A9_CancellationCheckPoints()
    {
        new GifBlockReaderTests().Walk_checks_cancellation();
        new GifMetadataDecodeTests().Metadata_assembly_checks_cancellation();
        new GifFrameDecoderTests().Rows_check_cancellation();
        new GifDecodeTests().Disposal_checks_cancellation();
    }

    [Fact]
    public void A10_FailuresAreTyped()
    {
        var tests = new GifDecodeTargetTests(TestContext.Current.TestOutputHelper!);
        foreach (TheoryDataRow<string> seed in GifDecodeTargetTests.Seeds())
            tests.Seeds_fail_only_as_expected(seed.Data);
        tests.Corpus_cases_fail_only_as_expected();
    }

    [Fact]
    public void A11_FrameDeliveryContract()
    {
        var decode = new GifDecodeTests();
        decode.Frames_deliver_by_the_contract();
        decode.Frame_out_of_range_throws();
    }

    [Fact]
    public void A12_FramePastCountRefused()
    {
        var registry = new GifRegistryDecodeTests();
        foreach (var row in GifRegistryDecodeTests.PastCount())
        {
            var (call, frame) = row.Data;
            registry.Frame_at_or_past_count_throws(call, frame);
        }
        registry.Codec_frame_at_or_past_count_throws();
    }

    [Fact]
    public void A13_DelaysAsStored() => new GifDecodeTests().Delays_read_back_as_stored();

    [Fact]
    public async Task A14_MetadataRoundTrip()
    {
        var decode = new GifMetadataDecodeTests();
        decode.Xmp_and_icc_bytes_are_exact("xmp-trailer");
        decode.Xmp_and_icc_bytes_are_exact("xmp-no-trailer");
        decode.Xmp_and_icc_bytes_are_exact("icc");
        var encode = new GifMetadataEncodeTests();
        encode.Icc_and_xmp_round_trip(GifPaletteMode.Local);
        encode.Icc_and_xmp_round_trip(GifPaletteMode.Global);
        await new Darkraise.Imaging.Tests.Formats.ExportServiceGifWebPTests().Gif_preserve_writes_xmp_and_warns_for_exif();
    }

    [Fact]
    public void A15_ExactPathRoundTrips()
    {
        var tests = new GifGlobalPaletteTests();
        foreach (var row in GifGlobalPaletteTests.Options())
        {
            var (quantizer, dither, mode) = row.Data;
            tests.Exact_path_round_trips_in_both_modes(quantizer, dither, mode);
        }
    }

    [Fact]
    public void A16_FrameOptimisation()
    {
        var tests = new GifFrameOptimisationTests();
        tests.Moving_sprite_writes_changed_regions();
        tests.Clearing_frame_uses_disposal_2(true);
        tests.Clearing_frame_uses_disposal_2(false);
        tests.Sprite_on_transparent_canvas_stays_small();
    }

    [Fact]
    public void A17_QuantizersAndDithers()
    {
        var tests = new GifPaletteBuilderTests();
        foreach (var row in GifPaletteBuilderTests.QuantizersAndMaxColors())
        {
            var (kind, maxColors) = row.Data;
            tests.Max_colors_counts_the_transparent_entry(kind, maxColors);
        }
        tests.Dithers_are_deterministic_and_spare_transparency(PaletteDither.FloydSteinberg);
        tests.Dithers_are_deterministic_and_spare_transparency(PaletteDither.Ordered);
    }

    [Trait("Category", "Corpus")]
    [Fact]
    public void A18_WuBeatsMedianCut() => new GifQuantizationQualityTests().Wu_error_is_at_most_median_cut();

    [Fact]
    public void A19_PaletteModes()
    {
        var tests = new GifGlobalPaletteTests();
        tests.Palette_modes_place_their_tables();
        tests.Global_pulls_every_frame_first();
    }

    [Fact]
    public void A20_OptionsAndFramesRefused()
    {
        var options = new GifEncoderOptionsTests();
        foreach (var row in GifEncoderOptionsTests.OutOfRange())
            options.Out_of_range_values_throw(row.Data);
        var codec = new GifCodecTests();
        codec.Encode_RefusesAFrameOfAnotherSize();
        codec.Encode_RefusesOtherFormats();
        codec.Encode_RefusesANegativeOrOversizedDelay();
        new GifFrameOptimisationTests().Bad_frame_3_writes_none_of_it();
        var global = new GifGlobalPaletteTests();
        foreach (string error in new[] { "size", "format", "delay", "empty" })
            global.Global_writes_nothing_on_a_frame_error(error);
    }

    [Fact]
    public void A21_LoopCountWrites()
    {
        var codec = new GifCodecTests();
        codec.LoopCount_writes_the_netscape_count(1, null);
        codec.LoopCount_writes_the_netscape_count(0, 0);
        codec.LoopCount_writes_the_netscape_count(3, 2);
        codec.LoopCount_writes_the_netscape_count(65_536, 65_535);
    }

    [Fact]
    public void A22_EncodeCorpusHashes()
    {
        new EncodeConformanceManifestTests().Gif_encode_manifest_covers_every_group();
        var theory = new EncodeConformanceTests();
        foreach (var row in EncodeConformanceTests.GifCases())
            theory.Gif_encodes_to_its_recorded_hash(row.Data);
    }

    [Fact]
    public void A23_ConcurrentDecodes() => new GifRegistryDecodeTests().Parallel_decodes_equal_serial();

    [Trait("Category", "Timing")]
    [Fact]
    public void A24_FuzzTarget()
    {
        var tests = new GifDecodeTargetTests(TestContext.Current.TestOutputHelper!);
        tests.Selector_chooses_every_frame_or_one();
        tests.Registered_with_its_store();
        foreach (TheoryDataRow<string> seed in GifDecodeTargetTests.Seeds())
            tests.Worst_seed_runs_under_two_seconds(seed.Data);
    }

    [Fact]
    public Task A25_BenchRows() => new Darkraise.Tests.Benchmarks.BenchRowsTests().Gif_rows_are_declared_and_run();

    // The native half is the darkraise-aot runs of Task 23's CI (--expect v128, and v128,v256 at x86-64-v3).
    [Fact]
    public void A26_NativeAotChecks()
    {
        var registry = new CheckRegistryTests();
        registry.Every_check_passes_under_the_jit("Imaging/Codecs/Gif", "GIF frames decode composited");
        registry.Every_check_passes_under_the_jit("Imaging/Codecs/Gif", "GIF encode round-trips every option");
        registry.Every_check_passes_under_the_jit("Imaging/Codecs/Gif", "opaque palette image encodes");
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
    }

    [Fact]
    public void A28_DocumentedWithSample()
    {
        var docs = new CodecDocumentationTests();
        docs.EveryPublicMember_IsDocumented();
        docs.ReadmeSample_IsTheRunnableMethod("## GIF", "gif");
        docs.ReadmeGifSample();
    }

    [Fact]
    public async Task A29_EditorOpensGif()
    {
        var open = new GifOpenTests();
        await open.Animation_opens_as_frame_zero();
        await open.Corrupt_frame_zero_opens_with_a_warning();
    }

    // The Windows half is Task 23's windows=true dispatch: WicDecodeCodecTests.WindowsCodecs_LoseToAPortableCodec,
    // CodecArchitectureAcceptanceTests and GifWicParityTests.
    [Fact]
    public void A30_WindowsRouting() => new GifRegistryDecodeTests().Default_registry_decodes_and_encodes_gif_through_GifCodec();

    [Fact]
    public Task A31_EditorExportUnchanged() =>
        new Darkraise.Imaging.Tests.Formats.ExportServiceGifWebPTests().Gif_single_frame_export_writes_todays_bytes();

    [Fact]
    public void A32_DisposeToTransparent()
    {
        var deviations = new GifDeviationTests();
        foreach (var row in GifDeviationTests.BackgroundCases)
            deviations.Background_disposal_without_transparency_clears_to_transparent(row.Data);
        foreach (var row in GifDeviationTests.DisposeCases)
            deviations.Disposal_pair_without_transparency(row.Data);
    }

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

    [Fact]
    public void A34_BufferRewrittenBetweenFrames()
    {
        new GifFrameOptimisationTests().Local_mode_copies_the_callers_buffer();
        new GifGlobalPaletteTests().Global_copies_the_callers_buffer();
    }

    [Fact]
    public async Task A35_XmpWithNulRefused()
    {
        var encode = new GifMetadataEncodeTests();
        encode.Xmp_with_a_zero_byte_is_refused(GifPaletteMode.Local);
        encode.Xmp_with_a_zero_byte_is_refused(GifPaletteMode.Global);
        await new Darkraise.Imaging.Tests.Formats.ExportServiceGifWebPTests().Gif_preserve_drops_xmp_with_a_zero_byte();
    }

    [Fact]
    public void A36_ExactMaxColorsRegion() => new GifFrameOptimisationTests().Exactly_max_colours_draws_instead_of_skipping();

    [Fact]
    public void A37_TruncationPoints()
    {
        var walk = new GifBlockReaderTests();
        foreach (
            var (point, frameCount, loopCount) in new[]
            {
                ("graphic-control", 2, 1),
                ("application", 2, 1),
                ("xmp", 2, 1),
                ("comment", 2, 1),
                ("loop-block-inside-17-bytes", 2, 1),
                ("loop-block-after-17-bytes", 2, 4),
                ("local-table", 2, 1),
                ("two-bytes-after-table", 2, 1),
                ("three-bytes-after-table", 3, 1),
                ("data", 3, 1),
            }
        )
            walk.Truncation_points_give_the_closed_list(point, frameCount, loopCount);
        new GifMetadataDecodeTests().Partial_metadata_is_not_kept();
        var decode = new GifDecodeTests();
        foreach (var row in GifDecodeTests.EndPoints())
        {
            var (point, frameCount) = row.Data;
            decode.End_points_agree(point, frameCount);
        }
    }

    [Fact]
    public void A38_WuOriginHeader()
    {
        new PortedFileHeaderTests().Every_ported_file_carries_its_origin();
        new PortedFileHeaderTests().Every_origin_header_is_complete_and_noticed();
    }

    [Fact]
    public void A39_Rgba8AndBgra8() => new GifFrameOptimisationTests().Rgba8_equals_its_Bgra8_twin();
}
