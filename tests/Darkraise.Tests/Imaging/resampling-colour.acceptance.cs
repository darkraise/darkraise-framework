using System.Text.Json;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Tests.Codecs;
using Darkraise.Imaging.Tests.Color;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.Imaging.Tests.Formats;
using Darkraise.Imaging.Tests.Fuzzing;
using Darkraise.Imaging.Tests.Resampling;
using Darkraise.Imaging.Tests.Transforms;
using Xunit;
using IccCase = Darkraise.Imaging.Testing.IccCase;
using IccCorpus = Darkraise.Imaging.Testing.IccCorpus;
using IccLinkTests = Darkraise.Imaging.Tests.Color.Icc.IccLinkTests;
using RenderingIntent = Darkraise.Imaging.Color.RenderingIntent;
using VerificationAssets = Darkraise.Imaging.Testing.VerificationAssets;

namespace Darkraise.Imaging.Tests;

// Acceptance tests for the resampling and colour spec (docs/dforge/specs/2026-12-08-resampling-colour-design.md), one
// fact per statement (A<n> -> A<n>_...), each calling the tests that prove it. The task that completes a statement
// adds its fact.
public sealed class ResamplingColourAcceptanceTests
{
    private static IccCase[] CorpusCases(string idPrefix)
    {
        IccCase[] cases = [.. IccCorpus.Load().Cases.Where(c => c.Id.StartsWith(idPrefix, StringComparison.Ordinal))];
        Assert.NotEmpty(cases);
        return cases;
    }

    // The corpus half runs every compared case; the theory itself reports each case by name.
    [Fact]
    public void A1_TheKernelsMatchTheFormulasAndTheCorpus()
    {
        var kernels = new ResampleKernelTableTests();
        foreach (var row in ResampleKernelTableTests.KernelValues)
            kernels.Kernel_values_match_the_formulas(row.Data.Item1, row.Data.Item2, row.Data.Item3);
        foreach (var filter in ResamplerTests.AllFilters.Where(f => f != ResampleFilter.Nearest))
            kernels.Kernel_values_are_zero_from_the_radius_on(filter);
        kernels.Radii_and_enum_values();

        var corpus = new ResampleConformanceTests();
        foreach (var row in ResampleConformanceTests.ComparedCases())
            corpus.Every_compared_case_matches_the_reference(row.Data);
    }

    [Fact]
    public void A2_AnEqualSizeCopiesAndAConstantStays()
    {
        var resampler = new ResamplerTests();
        resampler.Equal_size_copies_and_constants_stay();
        resampler.Constant_float_images_stay_within_a_relative_1e5();
    }

    [Fact]
    public void A3_TransparentColourDoesNotBleed() => new ResamplerTests().Transparent_red_does_not_bleed();

    [Fact]
    public void A4_ACheckerboardAveragesInStoredAndInLinearLight() => new ResamplerTests().Checkerboard_box();

    [Fact]
    public void A5_TheSinkEqualsResizeUnderEveryChunking() =>
        new ResamplingSinkTests().The_sink_equals_Resize_under_every_chunking();

    [Fact]
    public void A6_TheSinkRentsRowsAndTablesNotImages() => new ResamplingSinkTests().The_rents_are_bounded();

    [Fact]
    public void A7_UnsupportedPixelsAreRefusedAndCancellationStops()
    {
        new ResamplerTests().Refusals();
        new ResamplingSinkTests().The_sink_refuses_in_Begin_and_stops_on_cancellation();
    }

    // The JIT half; the NativeAOT check app runs the two SIMD checks in CI.
    [Fact]
    public void A8_EveryWidthGivesTheScalarBytes()
    {
        var simd = new ResampleSimdTests();
        simd.Each_width_equals_scalar_on_seeded_rows();
        simd.Each_width_equals_scalar_on_the_corpus();

        var registry = new Darkraise.Tests.Aot.CheckRegistryTests();
        registry.Every_check_passes_under_the_jit("Imaging/Resampling", "simd ResamplePasses.Horizontal");
        registry.Every_check_passes_under_the_jit("Imaging/Resampling", "simd ResamplePasses.Vertical");
    }

    // The unit half: the profiles of every kind and table type are read from the conformance corpus by its theory.
    [Fact]
    public void A9_ParseReadsTheHeaderAndTheTagTypes()
    {
        var parse = new ColorProfileParseTests();
        parse.Parse_reports_the_header();
        parse.Parse_reports_the_intent_and_limits_follow_decode_limits();
        parse.The_one_tag_rule();
        parse.Parse_reads_the_tables_a_profile_shares_once();

        var types = new IccTagTypeTests();
        types.CurveType_with_no_entry_is_the_identity();
        types.CurveType_with_one_entry_is_a_gamma();
        types.CurveType_with_more_entries_is_a_table();
        for (int function = 0; function <= 4; function++)
            types.ParametricCurveType_follows_its_formula(function);
        types.XyzType_decodes_s15Fixed16();
        types.S15Fixed16ArrayType_decodes_its_values();
        types.TextDescriptionType_gives_the_description();
        types.MultiLocalizedUnicodeType_gives_the_description();
        types.Lut8Type_gives_its_grid_and_channels();
        types.Lut16Type_gives_its_grid_and_channels();
        types.LutAToBType_gives_its_grid_and_channels();
        types.LutBToAType_gives_its_grid_and_channels();
        types.LutAToBType_applies_its_matrix_and_its_parametric_curves();

        // The existing reader's assertions, with Read replaced by Parse and the two changes the spec states.
        var reader = new IccProfileReaderTests();
        reader.Srgb_IsAnRgbProfileWhoseCurveDecodesLikeSrgb();
        reader.Primaries_MatchTheBuiltInSrgbMatrix();
        reader.Gray_ReadsItsCurveAndHasNoMatrix();
        reader.Id_IsAContentHash();
        reader.MoreTagsThanTheLimit_IsOverALimit();
        reader.AV2TextDescription_IsRead();
        reader.ATabulatedCurve_InterpolatesItsEntries();
    }

    [Fact]
    public void A10_ParseRefusesWhatItCannotReadAndStaysUnderItsLimits()
    {
        var corpus = new IccConformanceTests();
        foreach (var row in IccConformanceTests.Malformed())
            corpus.Every_malformed_profile_raises_its_exception(row.Data);
        corpus.The_malformed_list_holds_every_class();
        var parse = new ColorProfileParseTests();
        foreach (var row in ColorProfileParseTests.Refusals())
            parse.Parse_refuses(row.Data.Item1, row.Data.Item2);
        parse.Parse_refuses_a_profile_over_the_callers_limits();
        parse.Parse_refuses_a_cancelled_token();
        parse.Parse_bounds_what_overlapping_tags_allocate();
        var types = new IccTagTypeTests();
        types.A_table_that_does_not_fit_or_disagrees_on_channels_is_malformed();
        types.A_table_curve_is_bounded_at_every_input();
    }

    [Fact]
    public void A11_TruncatedAndCorruptedProfilesFailCleanly() =>
        new IccHostileInputTests().Truncations_and_corruptions_fail_cleanly();

    [Fact]
    public void A12_EveryCorpusCaseIsWithinItsToleranceOfLittleCms()
    {
        var corpus = new IccConformanceTests();
        foreach (var row in IccConformanceTests.Cases())
            corpus.Every_case_is_within_its_tolerance(row.Data);
        corpus.The_fast8_classes_are_the_ruled_ones();
        new IccExcludedCaseTests().The_built_in_adobe_rgb_matrix_cases_miss_by_the_written_rounding();
    }

    // The corpus half: one profile pair's cases at each of the four intents, with compensation on and off.
    [Fact]
    public void A13_TheDefaultIsRelativeColorimetricWithCompensation()
    {
        new ColorTransformCreateTests().The_defaults_are_relative_colorimetric_with_compensation();

        IccCase[] cases = CorpusCases("cmyk-lut16-to-builtin-lab-d50-");
        foreach (RenderingIntent intent in Enum.GetValues<RenderingIntent>())
        {
            Assert.Contains(cases, c => c.Intent == intent && c.BlackPointCompensation);
            Assert.Contains(cases, c => c.Intent == intent && !c.BlackPointCompensation);
        }
        var corpus = new IccConformanceTests();
        foreach (IccCase row in cases)
            corpus.Every_case_is_within_its_tolerance(row.Id);
    }

    [Fact]
    public void A14_TransformsAcceptEveryInterleavedFormatAndCarryAlpha()
    {
        var formats = new ColorTransformFormatTests();
        foreach (var row in ColorTransformFormatTests.Formats())
            formats.Every_interleaved_format_is_accepted(row.Data);
        formats.Channel_order_is_honoured();
        formats.Lab_and_xyz_encodings();
        formats.Inverted_cmyk_stores_the_complement();
        formats.Alpha_is_carried();
        formats.A_model_mismatch_names_both();
    }

    [Fact]
    public void A15_TableProfilesConvertBothWaysAndAMissingSideIsRefused()
    {
        var corpus = new IccConformanceTests();
        foreach (string pair in new[] { "builtin-srgb-to-cmyk-lut16-", "cmyk-lut16-to-srgb-lcms-", "builtin-srgb-to-gray-v2-" })
        {
            foreach (IccCase row in CorpusCases(pair))
                corpus.Every_case_is_within_its_tolerance(row.Id);
        }
        new ColorTransformCreateTests().Create_throws_for_a_side_without_a_path();
        new IccLinkTests().CanBeSource_and_CanBeTarget_predict_Build();
    }

    [Fact]
    public void A16_DecodeToProfileGivesTheTransformOfThePlainDecode() =>
        new ColorEntryPointTests().DecodeToProfile_equals_the_transform_of_the_plain_decode();

    // The codec module cannot convert colour, because it references nothing of the colour module, and a plain decode
    // of a tagged file returns the stored pixels with the profile. Every fixture's bytes are held by the decode
    // conformance theory (ConformanceTests), which this epic leaves unchanged.
    [Fact]
    public void A17_NothingConvertsColourUnlessAsked()
    {
        new CodecArchitectureAcceptanceTests().The_colour_and_resampling_modules_keep_their_layer();
        new ColorEntryPointTests().A_plain_decode_keeps_the_stored_pixels_and_the_profile();
    }

    // The out overloads' half is A16's test, which asserts the outcome both entry points return.
    [Fact]
    public void A18_TheSinkReportsWhatItDidWithTheSourceProfile()
    {
        var sink = new ColorConvertingSinkTests();
        foreach (var row in ColorConvertingSinkTests.Cases)
            sink.Outcome_follows_the_source_profile(row.Data);
        sink.Strict_profiles_throw();
        sink.The_inner_header_is_the_target_s();
        sink.Untagged_gray_and_lab_pixels_take_their_defaults();
        new ColorEntryPointTests().DecodeToProfile_equals_the_transform_of_the_plain_decode();
    }

    // LittleCMS read the written files to produce the built-ins' cases; the matrix-path ones hold the matrix tolerance.
    [Fact]
    public void A19_BuiltInsWriteStableBytesThatLittleCmsReadsAlike()
    {
        var writer = new ColorProfileWriterTests();
        foreach (string name in ColorProfileWriterTests.BuiltIns)
            writer.A_built_in_is_byte_stable_and_parses_back_to_itself(name);
        writer.A_parsed_profile_returns_its_bytes();

        var corpus = new IccConformanceTests();
        foreach (string name in IccConformanceTests.BuiltIns)
            corpus.The_built_ins_are_the_committed_files(name);
        // Every compared matrix case with a built-in on either side; the excluded ones have their own test.
        var excluded = IccCorpus.Load().Excluded.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        IccCase[] cases =
        [
            .. CorpusCases("")
                .Where(c =>
                    c.Path == "matrix"
                    && !excluded.Contains(c.Id)
                    && (c.Source.Contains("/builtin-") || c.Target.Contains("/builtin-"))
                ),
        ];
        foreach (string name in new[] { "builtin-srgb", "builtin-adobe-rgb", "builtin-display-p3" })
            Assert.Contains(cases, c => c.Target == $"cases/profiles/{name}.icc");
        foreach (IccCase row in cases)
            corpus.Every_case_is_within_its_tolerance(row.Id);
    }

    [Theory]
    [InlineData(ResampleFilter.Box)]
    [InlineData(ResampleFilter.Mitchell)]
    public void A24_TheTileResamplerTakesItsKernelsFromTheSharedTable(ResampleFilter filter)
    {
        var kernels = new ResampleKernelTests();
        kernels.Kernels_come_from_the_shared_table();
        kernels.Box_and_mitchell_resize_a_layer(filter);
    }

    [Fact]
    public void A25_TheColourAndResamplingModulesKeepTheirLayer() =>
        new CodecArchitectureAcceptanceTests().The_colour_and_resampling_modules_keep_their_layer();

    // The target is registered with its store, its seeds reach a transform, and the ledger holds the campaign the
    // epic's last task recorded; fuzz_floor.py's "met" is checked with it.
    [Fact]
    public void A27_TheIccProfileTargetIsRegisteredAndItsSeedsReachATransform()
    {
        var target = new IccProfileTargetTests(TestContext.Current.TestOutputHelper!);
        target.The_target_is_registered_with_its_budgets();
        target.Every_seed_reaches_a_transform_or_a_format_exception();
        target.An_unexpected_exception_is_a_finding();

        string ledger = VerificationAssets.Path(Path.Combine("fuzz", "icc-profile", "campaigns.jsonl"));
        bool clean = false;
        foreach (string line in File.ReadAllLines(ledger).Where(line => line.Length > 0))
        {
            using JsonDocument entry = JsonDocument.Parse(line);
            clean |=
                entry.RootElement.GetProperty("seconds").GetDouble() >= 3660
                && entry.RootElement.GetProperty("findings").GetInt32() == 0;
        }
        Assert.True(clean, "icc-profile: no ledger line of 3,660 seconds or more with no findings");
    }

    // The gate's output at the epic's head before the campaign, as the CI notes record it under their heading.
    [Fact]
    public void A26_BeforeTheCampaignOnlyIccProfileIsBelowItsFloor()
    {
        string notes = Path.Combine(
            Architecture.ResamplingColourDocumentationTests.RepositoryRoot(),
            "docs",
            "dforge",
            "notes",
            "2026-12-09-resampling-colour-ci.md"
        );
        string[] lines = File.ReadAllLines(notes);
        int heading = Array.FindIndex(lines, line => line.Trim() == "## Fuzz floor before the campaign");
        Assert.True(heading >= 0, "the notes have no 'Fuzz floor before the campaign' section");
        int open = Array.FindIndex(lines, heading, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        int close = Array.FindIndex(lines, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] below = [.. lines[(open + 1)..close].Where(line => line.Contains("below floor", StringComparison.Ordinal))];

        Assert.Equal(["icc-profile"], below.Select(line => line.Split(':')[0].Trim()));
    }

    // The six rows are registered in the self compare mode, and results.jsonl keeps a baseline of each from the
    // bench=true dispatch.
    [Fact]
    public void A28_TheSixBenchmarkRowsAreRegisteredInTheSelfMode()
    {
        new Darkraise.Tests.Benchmarks.ResampleColourRowTests().The_six_rows_are_registered();

        string results = Path.Combine(
            Architecture.ResamplingColourDocumentationTests.RepositoryRoot(),
            "tests",
            "Darkraise.Benchmarks",
            "results.jsonl"
        );
        var kept = new HashSet<string>(StringComparer.Ordinal);
        foreach (string line in File.ReadAllLines(results).Where(line => line.Length > 0))
        {
            using JsonDocument entry = JsonDocument.Parse(line);
            foreach (JsonElement row in entry.RootElement.GetProperty("rows").EnumerateArray())
            {
                if (row.TryGetProperty("managedMs", out JsonElement ms) && ms.ValueKind == JsonValueKind.Number)
                    kept.Add(row.GetProperty("id").GetString()!);
            }
        }
        string[] six =
        [
            "resample.lanczos3.down",
            "resample.bicubic.down.linear",
            "resample.mitchell.up",
            "colour.rgb.matrix",
            "colour.cmyk.table",
            "colour.rgb.table16",
        ];
        Assert.All(six, id => Assert.Contains(id, kept));
    }

    // The local half: the checks are registered, pass under the JIT and every workflow leg expects them. The native
    // runs on linux-x64 at both instruction-set builds and in the aot=true legs are the epic's last task.
    [Fact]
    public void A29_TheNativeAotCheckAppHoldsTheResamplingAndColourChecks()
    {
        var registry = new Darkraise.Tests.Aot.CheckRegistryTests();
        registry.The_module_checks_exist();
        foreach ((string module, string name) in Darkraise.Tests.Aot.CheckRegistryTests.ResamplingColourChecks)
            registry.Every_check_passes_under_the_jit(module, name);
        registry.Every_check_passes_under_the_jit("Imaging/Resampling", "simd ResamplePasses.Horizontal");
        registry.Every_check_passes_under_the_jit("Imaging/Resampling", "simd ResamplePasses.Vertical");

        var workflows = new Darkraise.Tests.Aot.AotWorkflowTests();
        workflows.Every_leg_expects_every_registered_check("portable-tests.yml", 2);
        workflows.Every_leg_expects_every_registered_check("ci.yml", 2);
    }

    [Fact]
    public void A30_BothModulesAreDocumentedAndTheReadmeSamplesRun()
    {
        new Architecture.ResamplingColourDocumentationTests().Both_folders_make_cs1591_an_error();
        var readme = new ReadmeResamplingColourTests();
        readme.Resampling_sample();
        readme.Colour_sample();
    }

    // The local half: zero warnings is the core build's own gate (TreatWarningsAsErrors).
    [Fact]
    public void A31_CoreStaysPortableAndPortedFilesAndNoticesNameLittleCms()
    {
        new Darkraise.Tests.Portability.CorePortabilityTests().CoreAssembly_DeclaresNoPlatformInvokeMethods();
        var headers = new Architecture.PortedFileHeaderTests();
        headers.Every_ported_file_carries_its_origin();
        headers.Every_origin_header_is_complete_and_noticed();
        new ReadmeResamplingColourTests().The_records_are_written();
    }
}

// The facts that run the engine. Its saves and exports go through the atomic writer, whose fault injection counts
// writes across the process, so they run in the collection that serialises them.
[Collection("VerificationHooks")]
public sealed class ResamplingColourEngineAcceptanceTests
{
    // The colour half: the engine's transforms on the one reader, and the export bytes recorded before it changed.
    // The pinned theories of TransferCurveTests and the engine's other colour, export and transform tests run as
    // themselves, their assertions untouched.
    [Fact]
    public async Task A21_TheEnginesColourResultsAndSrgbExportBytesAreUnchanged()
    {
        await new ExportBaselineTests().Srgb_export_bytes_are_pinned();
        await new ExportProfileTests().The_other_cases();
        var engine = new ColorEngineTests();
        await engine.GetTransform_SameProfile_IsIdentity();
        await engine.SRgbToAdobe_IsNonIdentity_MapsWhiteToWhite_AlphaUntouched();
        var curves = new TransferCurveTests();
        await curves.ALoadedProfilesCurve_ComesFromItsBytes_NotFromADefault();
        await curves.DisplayP3_UsesTheSRgbCurve_NotAPureGamma();
        await curves.AnIdentityTransform_StillCopiesStraightThrough();
        new IccProfileRegistryTests().ARegisteredProfile_IsUsableAsATransformEndpoint();
        var transforms = new ResampleKernelTests();
        transforms.StraightAlpha_Rotated_HasNoColorBleed();
        transforms.PureScale_SeparableTwoPass_MatchesDirectWithinTolerance();
    }

    [Fact]
    public async Task A22_PresetsKeepTheirFilterByNameAndTheirExportBytes() =>
        await new ExportPresetStoreTests().Filters_round_trip_by_name();

    // The CMYK file comes from the conformance corpus and is last, so a checkout without it still runs the rest.
    [Fact]
    public async Task A20_NonMatrixProfilesAreConvertedToSrgbOnOpenAndPlace()
    {
        var open = new OpenColourConversionTests();
        await open.A_matrix_profile_is_kept();
        await open.Ignored_profiles_keep_todays_result();
        foreach (var row in OpenColourConversionTests.NonMatrixFiles)
        {
            await open.A_non_matrix_profile_is_converted_on_open(row.Data);
            await open.Place_converts_the_same_way(row.Data);
        }
    }

    // The portable half; TIFF through WIC, the codec that cannot carry a profile, is ExportProfileWindowsTests.
    [Fact]
    public async Task A23_ANonSrgbExportCarriesItsProfileUnderEitherMetadataPolicy()
    {
        var export = new ExportProfileTests();
        foreach (var row in ExportProfileTests.Cases)
        {
            var (format, policy, embedded) = row.Data;
            await export.A_non_srgb_export_carries_its_profile(format, policy, embedded);
        }
        await export.The_other_cases();
        await export.A_profile_too_large_for_the_container_warns_once();
    }

    [Fact]
    public async Task A32_OnlyAMatrixRgbProfileIsAWorkingProfile()
    {
        var gates = new WorkingProfileGateTests();
        await gates.A_table_based_rgb_profile_is_not_a_working_profile();
        await gates.A_dfp_with_a_non_matrix_profile_opens_on_srgb();
        new IccProfileReaderTests().Gray_ReadsItsCurveAndHasNoMatrix();
    }
}
